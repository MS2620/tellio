using System.ComponentModel;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Storage;

namespace Tellio.Core.Services;

public sealed record TraktTokens(string AccessToken, string RefreshToken, int ExpiresIn, int CreatedAt)
{
    [JsonIgnore]
    public DateTimeOffset ExpiresAt => DateTimeOffset.FromUnixTimeSeconds(CreatedAt + ExpiresIn);
}

public sealed record TraktDeviceCode(
    string DeviceCode,
    string UserCode,
    string VerificationUrl,
    int ExpiresIn,
    int Interval,
    string CodeVerifier = "");

public sealed record TraktIDs(int? Trakt, int? Tmdb, string? Imdb);
public sealed record TraktMovie(string? Title, TraktIDs Ids, int? Runtime);
public sealed record TraktShow(string? Title, TraktIDs Ids);
public sealed record TraktEpisode(int Season, int Number, string? Title, int? Runtime);
public sealed record TraktPlayback(double Progress, string? PausedAt, string Type, TraktMovie? Movie, TraktEpisode? Episode, TraktShow? Show);

public abstract record TraktPoll
{
    public sealed record Approved(TraktTokens Tokens) : TraktPoll;
    public sealed record Pending : TraktPoll;
    public sealed record SlowDown : TraktPoll;
    public sealed record Expired : TraktPoll;
    public sealed record Denied : TraktPoll;
    public sealed record Failed(string Message) : TraktPoll;
}

public sealed class TraktClient(string clientId, string clientSecret, string? accessToken = null)
{
    private const string Base = "https://api.trakt.tv";
    private const string Redirect = "urn:ietf:wg:oauth:2.0:oob";
    private static readonly string[] OAuthHosts = ["https://auth.trakt.tv", "https://api.trakt.tv"];

    private static string OAuthBase
    {
        get => TellioStore.State.GetString("traktOAuthHost") ?? OAuthHosts[0];
        set => TellioStore.State.SetString("traktOAuthHost", value);
    }

    private HttpRequestMessage CreateRequest(string path, HttpMethod method, object? body = null, string baseUrl = Base)
    {
        var req = new HttpRequestMessage(method, baseUrl + path);
        req.Headers.Add("trakt-api-version", "2");
        req.Headers.Add("trakt-api-key", clientId);
        if (!string.IsNullOrEmpty(accessToken))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (body is not null)
        {
            var json = JsonSerializer.Serialize(body);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }
        return req;
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct = default)
    {
        using var req = CreateRequest(path, HttpMethod.Get);
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(bytes, TellioJson.SnakeCase)!;
    }

    private async Task SendAsync(string path, object body, CancellationToken ct = default)
    {
        using var req = CreateRequest(path, HttpMethod.Post, body);
        await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
    }

    public async Task<TraktDeviceCode> DeviceCodeAsync(CancellationToken ct = default)
    {
        var verifier = PKCE.Verifier();
        var body = new Dictionary<string, object>
        {
            ["client_id"] = clientId,
            ["code_challenge"] = PKCE.Challenge(verifier),
            ["code_challenge_method"] = "S256"
        };

        var current = OAuthBase;
        var hosts = new[] { current }.Concat(OAuthHosts.Where(h => h != current));
        Exception? last = null;
        foreach (var host in hosts)
        {
            try
            {
                using var req = CreateRequest("/oauth/device/code", HttpMethod.Post, body, host);
                var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
                var code = JsonSerializer.Deserialize<TraktDeviceCode>(bytes, TellioJson.SnakeCase)! with { CodeVerifier = verifier };
                OAuthBase = host;
                return code;
            }
            catch (Exception ex)
            {
                last = ex;
            }
        }
        throw last ?? new HttpRequestException("Could not connect to Trakt");
    }

    private Dictionary<string, object> WithSecret(Dictionary<string, object> body)
    {
        if (!string.IsNullOrEmpty(clientSecret)) body["client_secret"] = clientSecret;
        return body;
    }

    public async Task<TraktPoll> PollAsync(TraktDeviceCode code, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object>
        {
            ["code"] = code.DeviceCode,
            ["client_id"] = clientId
        };
        if (!string.IsNullOrEmpty(code.CodeVerifier)) body["code_verifier"] = code.CodeVerifier;

        try
        {
            using var req = CreateRequest("/oauth/device/token", HttpMethod.Post, WithSecret(body), OAuthBase);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(25));
            using var resp = await HttpExtensions.SharedHttp.SendAsync(req, cts.Token).ConfigureAwait(false);
            int status = (int)resp.StatusCode;
            var data = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);

            return status switch
            {
                200 => JsonSerializer.Deserialize<TraktTokens>(data, TellioJson.SnakeCase) is { } tokens
                    ? new TraktPoll.Approved(tokens)
                    : new TraktPoll.Failed(L10n.T("Trakt sent an answer Tellio couldn't read.")),
                400 => new TraktPoll.Pending(),
                429 => new TraktPoll.SlowDown(),
                401 or 403 or 404 => new TraktPoll.Failed(L10n.T("Trakt didn't accept this sign-in. Check the Trakt app's client ID.")),
                409 => new TraktPoll.Failed(L10n.T("That code was already used. Start again.")),
                410 => new TraktPoll.Expired(),
                418 => new TraktPoll.Denied(),
                _ => new TraktPoll.Failed(L10n.Format("Trakt answered {0}.", status))
            };
        }
        catch
        {
            return new TraktPoll.Pending();
        }
    }

    public async Task<TraktTokens> RefreshAsync(TraktTokens tokens, CancellationToken ct = default)
    {
        var body = WithSecret(new Dictionary<string, object>
        {
            ["refresh_token"] = tokens.RefreshToken,
            ["client_id"] = clientId,
            ["redirect_uri"] = Redirect,
            ["grant_type"] = "refresh_token"
        });
        using var req = CreateRequest("/oauth/token", HttpMethod.Post, body, OAuthBase);
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<TraktTokens>(bytes, TellioJson.SnakeCase)!;
    }

    private sealed record UserSettings(UserSettings.UserInfo User)
    {
        public sealed record UserInfo(string Username);
    }

    public async Task<string> UsernameAsync(CancellationToken ct = default)
    {
        var settings = await GetAsync<UserSettings>("/users/settings", ct).ConfigureAwait(false);
        return settings.User.Username;
    }

    public Task<List<TraktPlayback>> PlaybackAsync(CancellationToken ct = default) =>
        GetAsync<List<TraktPlayback>>("/sync/playback?extended=full", ct);

    private sealed record WatchedMovie(TraktMovie Movie);
    private sealed record WatchedShow(TraktShow Show, List<WatchedShow.Season>? Seasons)
    {
        public sealed record Season(int Number, List<Season.Episode>? Episodes)
        {
            public sealed record Episode(int Number);
        }
    }

    public async Task<HashSet<string>> WatchedKeysAsync(CancellationToken ct = default)
    {
        var movies = await GetAsync<List<WatchedMovie>>("/sync/watched/movies", ct).ConfigureAwait(false);
        var shows = await GetAsync<List<WatchedShow>>("/sync/watched/shows", ct).ConfigureAwait(false);
        var keys = new HashSet<string>();
        foreach (var item in movies)
        {
            if (item.Movie.Ids.Tmdb is { } tmdb) keys.Add($"movie-{tmdb}");
        }
        foreach (var item in shows)
        {
            if (item.Show.Ids.Tmdb is not { } tmdb) continue;
            foreach (var s in item.Seasons ?? [])
            {
                if (s.Number <= 0) continue;
                foreach (var ep in s.Episodes ?? [])
                    keys.Add($"tv-{tmdb}:{s.Number}:{ep.Number}");
            }
        }
        return keys;
    }

    private sealed record ListItem(string Type, TraktMovie? Movie, TraktShow? Show);

    public async Task<List<(MediaType Kind, int Id)>> WatchlistAsync(CancellationToken ct = default)
    {
        var movies = await GetAsync<List<ListItem>>("/sync/watchlist/movies", ct).ConfigureAwait(false);
        var shows = await GetAsync<List<ListItem>>("/sync/watchlist/shows", ct).ConfigureAwait(false);
        var result = new List<(MediaType, int)>();
        foreach (var m in movies) if (m.Movie?.Ids.Tmdb is { } id) result.Add((MediaType.Movie, id));
        foreach (var s in shows) if (s.Show?.Ids.Tmdb is { } id) result.Add((MediaType.Tv, id));
        return result;
    }

    public Task SetHistoryAsync(bool added, List<int> movies, List<(int Show, int Season, int Episode)> episodes, List<int>? shows = null, CancellationToken ct = default)
    {
        var byShow = new Dictionary<int, Dictionary<int, List<int>>>();
        foreach (var (show, season, episode) in episodes)
        {
            if (!byShow.TryGetValue(show, out var seasons)) byShow[show] = seasons = [];
            if (!seasons.TryGetValue(season, out var eps)) seasons[season] = eps = [];
            eps.Add(episode);
        }
        var showBodies = new List<object>();
        foreach (var (show, seasons) in byShow)
        {
            var seasonBodies = seasons.Select(kv => new
            {
                number = kv.Key,
                episodes = kv.Value.Select(n => new { number = n }).ToList()
            }).ToList();
            showBodies.Add(new { ids = new { tmdb = show }, seasons = seasonBodies });
        }
        foreach (var show in shows ?? []) showBodies.Add(new { ids = new { tmdb = show } });
        var movieBodies = movies.Select(id => new { ids = new { tmdb = id } }).ToList();
        return SendAsync(added ? "/sync/history" : "/sync/history/remove", new { movies = movieBodies, shows = showBodies }, ct);
    }

    public Task SetWatchlistAsync(bool added, MediaType kind, int tmdbId, CancellationToken ct = default)
    {
        var entry = new[] { new { ids = new { tmdb = tmdbId } } };
        object body = kind == MediaType.Movie ? new { movies = entry } : new { shows = entry };
        return SendAsync(added ? "/sync/watchlist" : "/sync/watchlist/remove", body, ct);
    }

    public Task ScrobbleAsync(string action, WatchContext context, double progress, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object> { ["progress"] = Math.Clamp(progress, 0, 100) };
        if (context.Season.HasValue && context.Episode.HasValue)
        {
            body["show"] = new { ids = new { tmdb = context.Item.Id } };
            body["episode"] = new { season = context.Season.Value, number = context.Episode.Value };
        }
        else
        {
            body["movie"] = new { ids = new { tmdb = context.Item.Id } };
        }
        return SendAsync($"/scrobble/{action}", body, ct);
    }
}

public sealed class TraktSync : INotifyPropertyChanged
{
    public static TraktSync Shared { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    private string _clientId;
    private string _clientSecret;
    private TraktTokens? _tokens;
    private string? _username;
    private DateTimeOffset? _lastSync;
    private bool _syncing;
    private string? _lastError;
    private AppSettings? _settings;
    private readonly Dictionary<string, TMDBItem> _itemCache = new();

    private TraktSync()
    {
        _clientId = TellioStore.Secrets.GetString("traktClientID") ?? "";
        _clientSecret = TellioStore.Secrets.GetString("traktClientSecret") ?? "";
        _tokens = TellioStore.Secrets.GetCodable<TraktTokens>("traktTokens");
        _username = TellioStore.State.GetString("traktUsername");
    }

    public static string BuiltInClientId => BuildMetadata.TraktClientId;

    public string ClientId
    {
        get => _clientId;
        set
        {
            if (_clientId == value) return;
            _clientId = value;
            TellioStore.Secrets.SetString("traktClientID", value);
            Notify(nameof(ClientId));
            Notify(nameof(UsingOwnApp));
            Notify(nameof(HasApp));
        }
    }

    public string ClientSecret
    {
        get => _clientSecret;
        set
        {
            if (_clientSecret == value) return;
            _clientSecret = value;
            TellioStore.Secrets.SetString("traktClientSecret", value);
            Notify(nameof(ClientSecret));
        }
    }

    public TraktTokens? Tokens
    {
        get => _tokens;
        private set
        {
            _tokens = value;
            TellioStore.Secrets.SetCodable("traktTokens", value);
            Notify(nameof(Tokens));
            Notify(nameof(IsSignedIn));
        }
    }

    public string? Username
    {
        get => _username;
        private set { _username = value; Notify(nameof(Username)); }
    }

    public DateTimeOffset? LastSync
    {
        get => _lastSync;
        private set { _lastSync = value; Notify(nameof(LastSync)); }
    }

    public bool Syncing
    {
        get => _syncing;
        private set { _syncing = value; Notify(nameof(Syncing)); }
    }

    public string? LastError
    {
        get => _lastError;
        private set { _lastError = value; Notify(nameof(LastError)); }
    }

    public bool UsingOwnApp => !string.IsNullOrEmpty(_clientId);
    public bool HasBuiltInApp => !string.IsNullOrEmpty(BuiltInClientId);
    private string ActiveClientId => UsingOwnApp ? _clientId : BuiltInClientId;
    private string ActiveSecret => UsingOwnApp ? _clientSecret : "";
    private TraktClient Api => new(ActiveClientId, ActiveSecret);
    public bool HasApp => !string.IsNullOrEmpty(ActiveClientId);
    public bool IsSignedIn => _tokens is not null;

    public void Attach(AppSettings settings) => _settings = settings;

    public Task<TraktDeviceCode> StartSignInAsync(CancellationToken ct = default) => Api.DeviceCodeAsync(ct);

    public async Task<TraktPoll> PollAsync(TraktDeviceCode code, CancellationToken ct = default)
    {
        var result = await Api.PollAsync(code, ct).ConfigureAwait(false);
        if (result is TraktPoll.Approved approved)
        {
            Tokens = approved.Tokens;
            try
            {
                Username = await new TraktClient(ActiveClientId, ActiveSecret, approved.Tokens.AccessToken).UsernameAsync(ct).ConfigureAwait(false);
                TellioStore.State.SetString("traktUsername", Username);
            }
            catch { }
            await SyncAsync(ct).ConfigureAwait(false);
        }
        return result;
    }

    public sealed record Backup
    {
        [JsonPropertyName("clientID")]
        public string ClientID { get; init; } = "";
        public string ClientSecret { get; init; } = "";
        public TraktTokens? Tokens { get; init; }
        public string? Username { get; init; }
    }

    public Backup CreateBackup() => new()
    {
        ClientID = ClientId,
        ClientSecret = ClientSecret,
        Tokens = Tokens,
        Username = Username
    };

    public void Restore(Backup backup)
    {
        ClientId = backup.ClientID;
        ClientSecret = backup.ClientSecret;
        Tokens = backup.Tokens;
        Username = backup.Username;
        TellioStore.State.SetString("traktUsername", backup.Username);
    }

    public void SignOut()
    {
        Tokens = null;
        Username = null;
        LastSync = null;
        TellioStore.State.Remove("traktUsername");
        WatchHistory.Shared.SetExternalWatched([]);
    }

    private async Task<TraktClient?> GetClientAsync(CancellationToken ct)
    {
        if (!HasApp || _tokens is not { } tokens) return null;
        if (tokens.ExpiresAt < DateTimeOffset.UtcNow.AddDays(1))
        {
            try
            {
                var fresh = await Api.RefreshAsync(tokens, ct).ConfigureAwait(false);
                Tokens = fresh;
                tokens = fresh;
            }
            catch
            {
                LastError = L10n.T("Trakt sign-in expired. Sign in again.");
                return null;
            }
        }
        return new TraktClient(ActiveClientId, ActiveSecret, tokens.AccessToken);
    }

    public async Task RunAsync(Action<Action> dispatchToUi, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (IsSignedIn) await SyncAsync(ct).ConfigureAwait(false);
            try { await Task.Delay(TimeSpan.FromMinutes(10), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task SyncAsync(CancellationToken ct = default)
    {
        if (Syncing || _settings?.Prefs is not { } prefs) return;
        var client = await GetClientAsync(ct).ConfigureAwait(false);
        if (client is null) return;

        Syncing = true;
        LastError = null;
        try
        {
            if (prefs.TraktHistory)
            {
                var keys = await client.WatchedKeysAsync(ct).ConfigureAwait(false);
                WatchHistory.Shared.SetExternalWatched(keys);
                await PushLocalWatchedAsync(client, keys, ct).ConfigureAwait(false);
            }
            if (prefs.TraktProgress)
            {
                await PullProgressAsync(client, ct).ConfigureAwait(false);
            }
            if (prefs.TraktWatchlist)
            {
                await SyncWatchlistAsync(client, ct).ConfigureAwait(false);
            }
            LastSync = DateTimeOffset.UtcNow;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            Syncing = false;
        }
    }

    private async Task PushLocalWatchedAsync(TraktClient client, HashSet<string> known, CancellationToken ct)
    {
        var local = WatchHistory.Shared.Entries.Values.Where(e => e.Watched && !known.Contains(e.Id)).ToList();
        var movies = local.Where(e => !e.Context.Season.HasValue).Select(e => e.Item.Id).ToList();
        var episodes = local
            .Where(e => e.Context.Season.HasValue && e.Context.Episode.HasValue)
            .Select(e => (e.Item.Id, e.Context.Season!.Value, e.Context.Episode!.Value))
            .ToList();
        if (movies.Count == 0 && episodes.Count == 0) return;
        await client.SetHistoryAsync(true, movies, episodes, ct: ct).ConfigureAwait(false);
        var updated = new HashSet<string>(known);
        foreach (var e in local) updated.Add(e.Id);
        WatchHistory.Shared.SetExternalWatched(updated);
    }

    private async Task PullProgressAsync(TraktClient client, CancellationToken ct)
    {
        var items = await client.PlaybackAsync(ct).ConfigureAwait(false);
        foreach (var playback in items.Take(30))
        {
            var paused = playback.PausedAt is not null ? (SportsDate.Parse(playback.PausedAt) ?? DateTimeOffset.UtcNow) : DateTimeOffset.UtcNow;
            if (playback.Movie is { Ids: { Tmdb: { } tmdb, Imdb: { } imdb } } movie
                && await LookUpAsync(MediaType.Movie, tmdb, ct).ConfigureAwait(false) is { } item)
            {
                double duration = (movie.Runtime > 0 ? movie.Runtime.Value : 110) * 60.0;
                WatchHistory.Shared.MergeRemote(new WatchContext { Item = item, ImdbID = imdb },
                    duration * playback.Progress / 100.0, duration, paused);
            }
            else if (playback.Show is { Ids: { Tmdb: { } stmdb, Imdb: { } simdb } } && playback.Episode is { } ep
                     && await LookUpAsync(MediaType.Tv, stmdb, ct).ConfigureAwait(false) is { } showItem)
            {
                double duration = (ep.Runtime > 0 ? ep.Runtime.Value : 45) * 60.0;
                var ctx = new WatchContext
                {
                    Item = showItem,
                    ImdbID = simdb,
                    Season = ep.Season,
                    Episode = ep.Number,
                    EpisodeName = ep.Title
                };
                WatchHistory.Shared.MergeRemote(ctx, duration * playback.Progress / 100.0, duration, paused);
            }
        }
    }

    private async Task SyncWatchlistAsync(TraktClient client, CancellationToken ct)
    {
        if (_settings is null) return;
        var remote = await client.WatchlistAsync(ct).ConfigureAwait(false);
        var remoteKeys = remote.Select(x => $"{(x.Kind == MediaType.Movie ? "movie" : "tv")}-{x.Id}").ToHashSet();

        foreach (var item in _settings.Prefs.MyList)
        {
            if (!remoteKeys.Contains(item.Uid))
                await client.SetWatchlistAsync(true, item.Kind, item.Id, ct).ConfigureAwait(false);
        }

        var localKeys = _settings.Prefs.MyList.Select(x => x.Uid).ToHashSet();
        var toAdd = new List<TMDBItem>();
        foreach (var (kind, id) in remote)
        {
            var wire = kind == MediaType.Movie ? "movie" : "tv";
            if (!localKeys.Contains($"{wire}-{id}") && await LookUpAsync(kind, id, ct).ConfigureAwait(false) is { } found)
                toAdd.Add(found);
        }
        if (toAdd.Count > 0)
        {
            _settings.UpdatePrefs(p => p.MyList.AddRange(toAdd));
        }
    }

    private async Task<TMDBItem?> LookUpAsync(MediaType kind, int id, CancellationToken ct)
    {
        var key = $"{(kind == MediaType.Movie ? "movie" : "tv")}-{id}";
        if (_itemCache.TryGetValue(key, out var cached)) return cached;
        if (_settings is null || string.IsNullOrEmpty(_settings.TmdbToken)) return null;
        try
        {
            var item = await _settings.Tmdb.ItemAsync(kind, id, ct).ConfigureAwait(false);
            _itemCache[key] = item;
            return item;
        }
        catch
        {
            return null;
        }
    }

    public void HistoryChanged(IReadOnlyList<WatchContext> contexts, bool watched)
    {
        if (_settings?.Prefs.TraktHistory != true || !IsSignedIn || contexts.Count == 0) return;
        _ = Task.Run(async () =>
        {
            var client = await GetClientAsync(CancellationToken.None).ConfigureAwait(false);
            if (client is null) return;
            var movies = contexts.Where(c => !c.Season.HasValue).Select(c => c.Item.Id).ToList();
            var episodes = contexts.Where(c => c.Season.HasValue && c.Episode.HasValue)
                .Select(c => (c.Item.Id, c.Season!.Value, c.Episode!.Value)).ToList();
            try { await client.SetHistoryAsync(watched, movies, episodes).ConfigureAwait(false); } catch { }
        });
    }

    public void SeriesChanged(TMDBItem item, bool watched)
    {
        if (_settings?.Prefs.TraktHistory != true || !IsSignedIn) return;
        _ = Task.Run(async () =>
        {
            var client = await GetClientAsync(CancellationToken.None).ConfigureAwait(false);
            if (client is null) return;
            try { await client.SetHistoryAsync(watched, [], [], [item.Id]).ConfigureAwait(false); } catch { }
        });
    }

    public void PlaybackFinished(WatchContext context)
    {
        if (_settings?.Prefs.TraktScrobble == true) return;
        HistoryChanged([context], true);
    }

    public void WatchlistChanged(TMDBItem item, bool added)
    {
        if (_settings?.Prefs.TraktWatchlist != true || !IsSignedIn) return;
        _ = Task.Run(async () =>
        {
            var client = await GetClientAsync(CancellationToken.None).ConfigureAwait(false);
            if (client is null) return;
            try { await client.SetWatchlistAsync(added, item.Kind, item.Id).ConfigureAwait(false); } catch { }
        });
    }

    public void Scrobble(string action, WatchContext context, double progress)
    {
        if (_settings?.Prefs.TraktScrobble != true || !IsSignedIn) return;
        _ = Task.Run(async () =>
        {
            var client = await GetClientAsync(CancellationToken.None).ConfigureAwait(false);
            if (client is null) return;
            try { await client.ScrobbleAsync(action, context, progress).ConfigureAwait(false); } catch { }
        });
    }

    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static class PKCE
{
    private const string Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";

    public static string Verifier() =>
        new(Enumerable.Range(0, 64).Select(_ => Chars[RandomNumberGenerator.GetInt32(Chars.Length)]).ToArray());

    public static string Challenge(string verifier)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(verifier));
        return Convert.ToBase64String(hash)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }
}
