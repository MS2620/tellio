using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Storage;

namespace Tellio.Core.Services;

public sealed record XtreamAccountInfo(
    bool SignedIn,
    string Status,
    DateTimeOffset? Expires = null,
    int? ActiveConnections = null,
    int? MaxConnections = null)
{
    public bool IsActive => SignedIn && Status.Equals("active", StringComparison.OrdinalIgnoreCase);

    public string? ConnectionsText => MaxConnections.HasValue
        ? L10n.Format("{0} of {1} in use", ActiveConnections ?? 0, MaxConnections.Value)
        : null;
}

public sealed class XtreamClient(XtreamAccount account, string userAgent = "")
{
    public XtreamAccount Account { get; } = account;
    public string UserAgent { get; } = userAgent;

    public Dictionary<string, string> RequestHeaders =>
        string.IsNullOrEmpty(UserAgent) ? [] : new() { ["User-Agent"] = UserAgent };

    private sealed record RawCategory(
        [property: JsonPropertyName("category_id"), JsonConverter(typeof(FlexibleStringConverter))] string? CategoryId,
        [property: JsonPropertyName("category_name")] string? CategoryName);

    private sealed record RawChannel(
        [property: JsonPropertyName("stream_id"), JsonConverter(typeof(FlexibleIntConverter))] int? StreamId,
        [property: JsonPropertyName("num"), JsonConverter(typeof(FlexibleIntConverter))] int? Num,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("stream_icon")] string? StreamIcon,
        [property: JsonPropertyName("category_id"), JsonConverter(typeof(FlexibleStringConverter))] string? CategoryId,
        [property: JsonPropertyName("epg_channel_id"), JsonConverter(typeof(FlexibleStringConverter))] string? EpgChannelId);

    private sealed record RawEpgEntry(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("start_timestamp"), JsonConverter(typeof(FlexibleIntConverter))] int? StartTimestamp,
        [property: JsonPropertyName("stop_timestamp"), JsonConverter(typeof(FlexibleIntConverter))] int? StopTimestamp);

    private sealed record ShortEpgResponse([property: JsonPropertyName("epg_listings")] List<RawEpgEntry>? EpgListings);

    private sealed record RawVod(
        [property: JsonPropertyName("stream_id"), JsonConverter(typeof(FlexibleIntConverter))] int? StreamId,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("stream_icon")] string? StreamIcon,
        [property: JsonPropertyName("container_extension")] string? ContainerExtension,
        [property: JsonPropertyName("added"), JsonConverter(typeof(FlexibleIntConverter))] int? Added);

    private sealed record RawSeries(
        [property: JsonPropertyName("series_id"), JsonConverter(typeof(FlexibleIntConverter))] int? SeriesId,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("cover")] string? Cover,
        [property: JsonPropertyName("plot")] string? Plot,
        [property: JsonPropertyName("last_modified"), JsonConverter(typeof(FlexibleIntConverter))] int? LastModified);

    private async Task<byte[]> ApiAsync(string? action, Dictionary<string, string>? extra = null, CancellationToken ct = default)
    {
        var query = new List<string>
        {
            $"username={Uri.EscapeDataString(Account.Username)}",
            $"password={Uri.EscapeDataString(Account.Password)}"
        };
        if (action is not null) query.Add($"action={Uri.EscapeDataString(action)}");
        if (extra is not null)
        {
            foreach (var (k, v) in extra)
                query.Add($"{Uri.EscapeDataString(k)}={Uri.EscapeDataString(v)}");
        }
        var url = $"{Account.NormalizedServer}/player_api.php?{string.Join("&", query)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (k, v) in RequestHeaders) req.Headers.TryAddWithoutValidation(k, v);
        return await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
    }

    public async Task<XtreamAccountInfo> AccountInfoAsync(CancellationToken ct = default)
    {
        if (Account.IsM3U)
        {
            var playlist = await M3UAsync(ct).ConfigureAwait(false);
            return new XtreamAccountInfo(
                playlist.Entries.Count > 0,
                playlist.Entries.Count == 0 ? L10n.T("No channels") : "Active");
        }

        var data = await ApiAsync(null, ct: ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(data);
        if (!doc.RootElement.TryGetProperty("user_info", out var user) || user.ValueKind != JsonValueKind.Object)
            return new XtreamAccountInfo(false, L10n.T("Login failed"));

        string? Text(string key)
        {
            if (!user.TryGetProperty(key, out var val) || val.ValueKind == JsonValueKind.Null) return null;
            return val.ValueKind == JsonValueKind.String ? val.GetString() : val.ToString();
        }

        if (Text("auth") != "1")
            return new XtreamAccountInfo(false, L10n.T("Login failed"));

        DateTimeOffset? expires = long.TryParse(Text("exp_date"), out long expSec)
            ? DateTimeOffset.FromUnixTimeSeconds(expSec)
            : null;
        int? activeCons = int.TryParse(Text("active_cons"), out int ac) ? ac : null;
        int? maxCons = int.TryParse(Text("max_connections"), out int mc) ? mc : null;

        return new XtreamAccountInfo(true, Text("status") ?? "Active", expires, activeCons, maxCons);
    }

    public async Task<string> AuthenticateAsync(CancellationToken ct = default)
    {
        var info = await AccountInfoAsync(ct).ConfigureAwait(false);
        if (!info.SignedIn) return info.Status;
        var status = info.Status;
        if (info.Expires.HasValue)
        {
            var dateStr = info.Expires.Value.ToLocalTime().ToString("d MMM yyyy", L10n.DisplayCulture);
            status += " · " + L10n.Format("expires {0}", dateStr);
        }
        return status;
    }

    public async Task<List<XtreamCategory>> LiveCategoriesAsync(CancellationToken ct = default)
    {
        if (Account.IsM3U)
        {
            var pl = await M3UAsync(ct).ConfigureAwait(false);
            return pl.Groups.Select(g => new XtreamCategory(g, g)).ToList();
        }
        var data = await ApiAsync("get_live_categories", ct: ct).ConfigureAwait(false);
        var raw = JsonSerializer.Deserialize<List<RawCategory>>(data) ?? [];
        return raw.Select(r => new XtreamCategory(r.CategoryId ?? "", r.CategoryName ?? "Unknown")).ToList();
    }

    public async Task<List<XtreamChannel>> LiveStreamsAsync(string? categoryId, CancellationToken ct = default)
    {
        if (Account.IsM3U)
        {
            var pl = await M3UAsync(ct).ConfigureAwait(false);
            return pl.Entries
                .Where(e => categoryId is null || e.Group == categoryId)
                .Select(e => new XtreamChannel
                {
                    Id = e.Id,
                    Number = e.Number,
                    Name = e.Name,
                    Icon = e.Logo,
                    CategoryID = e.Group,
                    EpgChannelID = e.GuideID
                }).ToList();
        }
        var extra = categoryId is not null ? new Dictionary<string, string> { ["category_id"] = categoryId } : null;
        var data = await ApiAsync("get_live_streams", extra, ct).ConfigureAwait(false);
        var raw = JsonSerializer.Deserialize<List<RawChannel>>(data) ?? [];
        return raw.Select(r =>
        {
            var epg = r.EpgChannelId?.Trim();
            return new XtreamChannel
            {
                Id = r.StreamId ?? -1,
                Number = r.Num,
                Name = r.Name ?? "Channel",
                Icon = string.IsNullOrEmpty(r.StreamIcon) ? null : r.StreamIcon,
                CategoryID = r.CategoryId,
                EpgChannelID = string.IsNullOrEmpty(epg) ? null : epg
            };
        }).ToList();
    }

    public async Task<List<XtreamEPGEntry>> ShortEPGAsync(long streamId, int limit = 4, CancellationToken ct = default)
    {
        if (Account.IsM3U)
        {
            var now = DateTimeOffset.UtcNow;
            var entries = await M3UListingsAsync(streamId, ct).ConfigureAwait(false);
            return entries.Where(e => (e.End ?? DateTimeOffset.MinValue) > now).Take(limit).ToList();
        }
        var data = await ApiAsync("get_short_epg", new() { ["stream_id"] = streamId.ToString(), ["limit"] = limit.ToString() }, ct).ConfigureAwait(false);
        return DecodeEPG(data);
    }

    public async Task<List<XtreamEPGEntry>> FullEPGAsync(long streamId, CancellationToken ct = default) =>
        DecodeEPG(await FullEPGDataAsync(streamId, ct).ConfigureAwait(false));

    public Task<byte[]> FullEPGDataAsync(long streamId, CancellationToken ct = default) =>
        ApiAsync("get_simple_data_table", new() { ["stream_id"] = streamId.ToString() }, ct);

    public static List<XtreamEPGEntry> DecodeEPG(byte[] data)
    {
        var resp = JsonSerializer.Deserialize<ShortEpgResponse>(data);
        if (resp?.EpgListings is null) return [];
        return resp.EpgListings.Select(r => new XtreamEPGEntry(
            DecodeBase64(r.Title ?? ""),
            DecodeBase64(r.Description ?? ""),
            r.StartTimestamp.HasValue ? DateTimeOffset.FromUnixTimeSeconds(r.StartTimestamp.Value) : null,
            r.StopTimestamp.HasValue ? DateTimeOffset.FromUnixTimeSeconds(r.StopTimestamp.Value) : null)).ToList();
    }

    private static string DecodeBase64(string raw)
    {
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(raw));
        }
        catch
        {
            return raw;
        }
    }

    public async Task<List<XtreamVOD>> VodStreamsAsync(CancellationToken ct = default)
    {
        if (Account.IsM3U) return [];
        var data = await ApiAsync("get_vod_streams", ct: ct).ConfigureAwait(false);
        var raw = JsonSerializer.Deserialize<List<RawVod>>(data) ?? [];
        return raw.Select(r => new XtreamVOD(
            r.StreamId ?? -1,
            r.Name ?? "Movie",
            string.IsNullOrEmpty(r.StreamIcon) ? null : r.StreamIcon,
            string.IsNullOrEmpty(r.ContainerExtension) ? "mp4" : r.ContainerExtension,
            r.Added ?? 0)).ToList();
    }

    public async Task<List<XtreamSeries>> SeriesListAsync(CancellationToken ct = default)
    {
        if (Account.IsM3U) return [];
        var data = await ApiAsync("get_series", ct: ct).ConfigureAwait(false);
        var raw = JsonSerializer.Deserialize<List<RawSeries>>(data) ?? [];
        return raw.Select(r => new XtreamSeries(
            r.SeriesId ?? -1,
            r.Name ?? "Series",
            string.IsNullOrEmpty(r.Cover) ? null : r.Cover,
            r.Plot,
            r.LastModified ?? 0)).ToList();
    }

    public async Task<List<XtreamEpisode>> SeriesEpisodesAsync(int seriesId, CancellationToken ct = default)
    {
        var data = await ApiAsync("get_series_info", new() { ["series_id"] = seriesId.ToString() }, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(data);
        if (!doc.RootElement.TryGetProperty("episodes", out var epsEl)) return [];

        var groups = new List<JsonElement>();
        if (epsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in epsEl.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Array) groups.Add(prop.Value);
            }
        }
        else if (epsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in epsEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Array) groups.Add(item);
            }
        }

        static string? Text(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out var v) || v.ValueKind == JsonValueKind.Null) return null;
            return v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString();
        }
        static int? Num(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out var v) || v.ValueKind == JsonValueKind.Null) return null;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)) return i;
            return v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out int s) ? s : null;
        }

        var result = new List<XtreamEpisode>();
        foreach (var group in groups)
        {
            foreach (var item in group.EnumerateArray())
            {
                var id = Text(item, "id");
                if (string.IsNullOrEmpty(id)) continue;
                var ext = Text(item, "container_extension") ?? "";
                string? plot = null, image = null;
                if (item.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object)
                {
                    plot = Text(info, "plot");
                    image = Text(info, "movie_image");
                }
                result.Add(new XtreamEpisode(
                    id,
                    Num(item, "season") ?? 0,
                    Num(item, "episode_num") ?? 0,
                    Text(item, "title") ?? "Episode",
                    string.IsNullOrEmpty(ext) ? "mp4" : ext,
                    plot,
                    image));
            }
        }
        return result.OrderBy(e => e.Season).ThenBy(e => e.Number).ToList();
    }

    public Uri? MovieUrl(XtreamVOD movie)
    {
        var user = UrlEncoding.FormEncode(Account.Username);
        var pass = UrlEncoding.FormEncode(Account.Password);
        return Uri.TryCreate($"{Account.NormalizedServer}/movie/{user}/{pass}/{movie.Id}.{movie.FileExtension}", UriKind.Absolute, out var u) ? u : null;
    }

    public Uri? EpisodeUrl(XtreamEpisode episode)
    {
        var user = UrlEncoding.FormEncode(Account.Username);
        var pass = UrlEncoding.FormEncode(Account.Password);
        return Uri.TryCreate($"{Account.NormalizedServer}/series/{user}/{pass}/{episode.Id}.{episode.FileExtension}", UriKind.Absolute, out var u) ? u : null;
    }

    public Uri? XmltvUrl
    {
        get
        {
            var user = Uri.EscapeDataString(Account.Username);
            var pass = Uri.EscapeDataString(Account.Password);
            return Uri.TryCreate($"{Account.NormalizedServer}/xmltv.php?username={user}&password={pass}", UriKind.Absolute, out var u) ? u : null;
        }
    }

    public Uri? LiveUrl(XtreamChannel channel, LiveStreamFormat format = LiveStreamFormat.Hls)
    {
        if (Account.IsM3U) return M3ULinks.Shared.GetEntry(channel.Id, Account.PlaylistURL)?.Url;
        var user = UrlEncoding.FormEncode(Account.Username);
        var pass = UrlEncoding.FormEncode(Account.Password);
        return Uri.TryCreate($"{Account.NormalizedServer}/live/{user}/{pass}/{channel.Id}.{format.FileExtension()}", UriKind.Absolute, out var u) ? u : null;
    }

    public Task<M3UPlaylist> M3UAsync(CancellationToken ct = default) =>
        M3UPlaylists.Shared.GetPlaylistAsync(Account, RequestHeaders, ct);

    public async Task<Uri?> M3UGuideUrlAsync(CancellationToken ct = default)
    {
        var typed = Account.GuideURL.Trim();
        if (!string.IsNullOrEmpty(typed))
            return Uri.TryCreate(typed, UriKind.Absolute, out var u) ? u : null;
        try { return (await M3UAsync(ct).ConfigureAwait(false)).GuideUrl; }
        catch { return null; }
    }

    public async Task<List<XtreamEPGEntry>> M3UListingsAsync(long streamId, CancellationToken ct = default)
    {
        if (M3ULinks.Shared.GetEntry(streamId, Account.PlaylistURL) is null)
        {
            try { await M3UAsync(ct).ConfigureAwait(false); } catch { }
        }
        var guideId = M3ULinks.Shared.GetEntry(streamId, Account.PlaylistURL)?.GuideID;
        if (string.IsNullOrEmpty(guideId)) return [];
        return await M3UGuide.Shared.EntriesAsync(this, guideId, ct).ConfigureAwait(false);
    }
}

public sealed class XtreamCache
{
    public static XtreamCache Shared { get; } = new();

    private readonly SemaphoreSlim _lock = new(1, 1);
    private (string Key, DateTimeOffset Date, List<XtreamChannel> Value)? _streams;
    private (string Key, DateTimeOffset Date, List<XtreamCategory> Value)? _categories;
    private (string Key, HashSet<string> Chosen, Dictionary<long, string> Names, int Count, DateTimeOffset Date, List<XtreamChannel> Value)? _tidied;
    private Dictionary<long, List<long>> _guideTwins = [];
    private readonly Dictionary<string, (DateTimeOffset Date, List<XtreamEPGEntry> Value)> _guides = [];
    private readonly Dictionary<string, DateTimeOffset> _failures = [];
    private (string Key, List<XtreamVOD> Value)? _movieCache;
    private (string Key, List<XtreamSeries> Value)? _seriesCache;

    private int _refreshHours = 6;
    private readonly DateTimeOffset _launch = DateTimeOffset.UtcNow;
    private static readonly TimeSpan ListLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan FailureLifetime = TimeSpan.FromMinutes(5);

    private static string GuideFolder => Path.Combine(TellioStore.State.CacheDirectory, "guide");

    public void Configure(int refreshHours) => _refreshHours = refreshHours;

    public async Task<Dictionary<long, List<XtreamEPGEntry>>> CachedListingsAsync(XtreamClient client)
    {
        var prefix = client.Account.CacheKey + "|";
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            var result = new Dictionary<long, List<XtreamEPGEntry>>();
            foreach (var (k, v) in _guides)
            {
                if (k.StartsWith(prefix, StringComparison.Ordinal) && long.TryParse(k.AsSpan(prefix.Length), out long id))
                    result[id] = v.Value;
            }
            return result;
        }
        finally { _lock.Release(); }
    }

    public async Task<List<XtreamChannel>> LiveStreamsAsync(XtreamClient client, CancellationToken ct = default)
    {
        var raw = await RawLiveStreamsAsync(client, ct).ConfigureAwait(false);
        var chosen = new HashSet<string>(QualitySort.ActiveCategoryIDs);
        var names = new Dictionary<long, string>(QualitySort.ActiveCustomNames);

        if (chosen.Count == 0 && names.Count == 0)
        {
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try { _guideTwins = []; }
            finally { _lock.Release(); }
            return raw;
        }

        var key = client.Account.CacheKey;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_tidied is { } t && t.Key == key && t.Chosen.SetEquals(chosen)
                && t.Names.Count == names.Count && t.Names.All(kv => names.TryGetValue(kv.Key, out var nv) && nv == kv.Value)
                && t.Count == raw.Count && t.Date >= (_streams?.Date ?? DateTimeOffset.MinValue))
            {
                return t.Value;
            }
        }
        finally { _lock.Release(); }

        List<XtreamCategory> categories = [];
        try { categories = await LiveCategoriesAsync(client, ct).ConfigureAwait(false); } catch { }
        var value = QualitySort.Apply(raw, chosen, names, categories);
        var twins = QualitySort.GuideTwins(value);

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _tidied = (key, chosen, names, raw.Count, DateTimeOffset.UtcNow, value);
            _guideTwins = twins;
        }
        finally { _lock.Release(); }

        return value;
    }

    public async Task<List<XtreamEPGEntry>> GuideAsync(XtreamClient client, long streamId, CancellationToken ct = default)
    {
        var own = await FullEPGAsync(client, streamId, ct).ConfigureAwait(false);
        if (IsCurrent(own)) return own;

        List<long>? twins;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try { _guideTwins.TryGetValue(streamId, out twins); }
        finally { _lock.Release(); }

        if (twins is null) return own;
        foreach (var twin in twins)
        {
            var entries = await FullEPGAsync(client, twin, ct).ConfigureAwait(false);
            if (IsCurrent(entries)) return entries;
        }
        return own;
    }

    private static bool IsCurrent(List<XtreamEPGEntry> entries)
    {
        var from = DateTimeOffset.UtcNow.AddHours(-1);
        return entries.Any(e => (e.End ?? DateTimeOffset.MinValue) > from);
    }

    public async Task<List<XtreamChannel>> RawLiveStreamsAsync(XtreamClient client, CancellationToken ct = default)
    {
        var key = client.Account.CacheKey;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_streams is { } s && s.Key == key && DateTimeOffset.UtcNow - s.Date < ListLifetime)
                return s.Value;
        }
        finally { _lock.Release(); }

        var value = await client.LiveStreamsAsync(null, ct).ConfigureAwait(false);
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try { _streams = (key, DateTimeOffset.UtcNow, value); }
        finally { _lock.Release(); }
        return value;
    }

    public async Task<List<XtreamCategory>> LiveCategoriesAsync(XtreamClient client, CancellationToken ct = default)
    {
        var key = client.Account.CacheKey;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_categories is { } c && c.Key == key && DateTimeOffset.UtcNow - c.Date < ListLifetime)
                return c.Value;
        }
        finally { _lock.Release(); }

        var value = await client.LiveCategoriesAsync(ct).ConfigureAwait(false);
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try { _categories = (key, DateTimeOffset.UtcNow, value); }
        finally { _lock.Release(); }
        return value;
    }

    private bool IsFresh(DateTimeOffset date)
    {
        if (_refreshHours < 0) return true;
        if (_refreshHours == 0) return date >= _launch;
        return DateTimeOffset.UtcNow - date < TimeSpan.FromHours(_refreshHours);
    }

    private static string GuideFile(string cacheKey)
    {
        ulong hash = 5381;
        foreach (byte b in Encoding.UTF8.GetBytes(cacheKey))
            hash = (hash * 33) + b;
        return Path.Combine(GuideFolder, $"{hash}.json");
    }

    public async Task<List<XtreamEPGEntry>> FullEPGAsync(XtreamClient client, long streamId, CancellationToken ct = default)
    {
        var cacheKey = $"{client.Account.CacheKey}|{streamId}";
        if (client.Account.IsM3U)
        {
            var m3uEntries = await client.M3UListingsAsync(streamId, ct).ConfigureAwait(false);
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try { _guides[cacheKey] = (DateTimeOffset.UtcNow, m3uEntries); }
            finally { _lock.Release(); }
            return m3uEntries;
        }

        List<XtreamEPGEntry>? memorySaved = null;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_guides.TryGetValue(cacheKey, out var cached))
            {
                if (IsFresh(cached.Date)) return cached.Value;
                memorySaved = cached.Value;
            }
        }
        finally { _lock.Release(); }

        var file = GuideFile(cacheKey);
        List<XtreamEPGEntry>? diskSaved = null;
        if (File.Exists(file))
        {
            try
            {
                var modified = new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
                var data = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
                var entries = XtreamClient.DecodeEPG(data);
                if (IsFresh(modified))
                {
                    await _lock.WaitAsync(ct).ConfigureAwait(false);
                    try { _guides[cacheKey] = (modified, entries); }
                    finally { _lock.Release(); }
                    return entries;
                }
                diskSaved = entries;
            }
            catch { }
        }

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_failures.TryGetValue(cacheKey, out var failed) && DateTimeOffset.UtcNow - failed < FailureLifetime)
                return memorySaved ?? diskSaved ?? [];
        }
        finally { _lock.Release(); }

        try
        {
            var data = await client.FullEPGDataAsync(streamId, ct).ConfigureAwait(false);
            var entries = XtreamClient.DecodeEPG(data);
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                _guides[cacheKey] = (DateTimeOffset.UtcNow, entries);
                _failures.Remove(cacheKey);
            }
            finally { _lock.Release(); }
            Directory.CreateDirectory(GuideFolder);
            await File.WriteAllBytesAsync(file, data, ct).ConfigureAwait(false);
            return entries;
        }
        catch
        {
            await _lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try { _failures[cacheKey] = DateTimeOffset.UtcNow; }
            finally { _lock.Release(); }
            return memorySaved ?? diskSaved ?? [];
        }
    }

    public async Task ClearGuideAsync()
    {
        M3UGuide.Shared.Clear();
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            _guides.Clear();
            _failures.Clear();
        }
        finally { _lock.Release(); }
        try { if (Directory.Exists(GuideFolder)) Directory.Delete(GuideFolder, true); } catch { }
    }

    public async Task<List<XtreamVOD>> RecentMoviesAsync(XtreamClient client, int limit = 40, CancellationToken ct = default)
    {
        var key = client.Account.CacheKey;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try { if (_movieCache is { } m && m.Key == key) return m.Value; }
        finally { _lock.Release(); }

        var all = await client.VodStreamsAsync(ct).ConfigureAwait(false);
        var value = all.OrderByDescending(v => v.Added).Take(limit).ToList();
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try { _movieCache = (key, value); }
        finally { _lock.Release(); }
        return value;
    }

    public async Task<List<XtreamSeries>> RecentSeriesAsync(XtreamClient client, int limit = 40, CancellationToken ct = default)
    {
        var key = client.Account.CacheKey;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try { if (_seriesCache is { } s && s.Key == key) return s.Value; }
        finally { _lock.Release(); }

        var all = await client.SeriesListAsync(ct).ConfigureAwait(false);
        var value = all.OrderByDescending(s => s.LastModified).Take(limit).ToList();
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try { _seriesCache = (key, value); }
        finally { _lock.Release(); }
        return value;
    }
}
