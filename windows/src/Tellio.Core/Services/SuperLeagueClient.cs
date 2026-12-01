using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Storage;

namespace Tellio.Core.Services;

public sealed class SuperLeagueClient
{
    public const string Sport = "rugbyleague";
    public const string LeagueID = "4415";
    public static readonly SportLeague League = new(Sport, LeagueID, "Super League");

    public static readonly string[] Clubs =
    [
        "Bradford Bulls", "Castleford Tigers", "Catalans Dragons", "Huddersfield Giants", "Hull FC",
        "Hull Kingston Rovers", "Leeds Rhinos", "Leigh Leopards", "St Helens", "Toulouse Olympique",
        "Wakefield Trinity", "Warrington Wolves", "Wigan Warriors", "York Knights",
    ];

    private sealed record TeamsResponse([property: JsonPropertyName("teams")] List<TeamsResponse.TeamModel>? Teams)
    {
        public sealed record TeamModel(
            [property: JsonPropertyName("idTeam")] string IdTeam,
            [property: JsonPropertyName("strTeam")] string StrTeam,
            [property: JsonPropertyName("strTeamShort")] string? StrTeamShort,
            [property: JsonPropertyName("strBadge")] string? StrBadge,
            [property: JsonPropertyName("strColour1")] string? StrColour1,
            [property: JsonPropertyName("idLeague")] string? IdLeague);
    }

    private sealed record EventsResponse([property: JsonPropertyName("events")] List<EventModel>? Events);

    private sealed record EventModel(
        [property: JsonPropertyName("idEvent")] string IdEvent,
        [property: JsonPropertyName("strEvent")] string? StrEvent,
        [property: JsonPropertyName("strTimestamp")] string? StrTimestamp,
        [property: JsonPropertyName("dateEvent")] string? DateEvent,
        [property: JsonPropertyName("strTime")] string? StrTime,
        [property: JsonPropertyName("idHomeTeam")] string? IdHomeTeam,
        [property: JsonPropertyName("idAwayTeam")] string? IdAwayTeam,
        [property: JsonPropertyName("strHomeTeam")] string? StrHomeTeam,
        [property: JsonPropertyName("strAwayTeam")] string? StrAwayTeam,
        [property: JsonPropertyName("strHomeTeamBadge")] string? StrHomeTeamBadge,
        [property: JsonPropertyName("strAwayTeamBadge")] string? StrAwayTeamBadge,
        [property: JsonPropertyName("intHomeScore")] string? IntHomeScore,
        [property: JsonPropertyName("intAwayScore")] string? IntAwayScore,
        [property: JsonPropertyName("strStatus")] string? StrStatus,
        [property: JsonPropertyName("strVenue")] string? StrVenue,
        [property: JsonPropertyName("strTVStation")] string? StrTVStation)
    {
        public DateTimeOffset? ParsedDate
        {
            get
            {
                if (!string.IsNullOrEmpty(StrTimestamp) && StrTimestamp.Length >= 19
                    && DateTime.TryParseExact(StrTimestamp[..19], "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
                    return new DateTimeOffset(dt, TimeSpan.Zero);
                if (string.IsNullOrEmpty(DateEvent)) return null;
                var time = StrTime is { Length: >= 8 } ? StrTime[..8] : "00:00:00";
                return DateTime.TryParseExact($"{DateEvent}T{time}", "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt2)
                    ? new DateTimeOffset(dt2, TimeSpan.Zero)
                    : null;
            }
        }
    }

    public async Task<List<ESPNTeam>> TeamsAsync(CancellationToken ct = default)
    {
        var resp = await SportsDBCache.Shared.GetAsync<TeamsResponse>("search_all_teams.php?l=English_Rugby_League_Super_League", TimeSpan.FromDays(7), ct).ConfigureAwait(false);
        var found = (resp.Teams ?? []).Where(t => t.IdLeague is null || t.IdLeague == LeagueID).ToList();
        var listed = found.Select(t => Simplified(t.StrTeam)).ToHashSet();

        foreach (var club in Clubs)
        {
            if (listed.Contains(Simplified(club))) continue;
            try
            {
                var r = await SportsDBCache.Shared.GetAsync<TeamsResponse>($"searchteams.php?t={Uri.EscapeDataString(club)}", TimeSpan.FromDays(7), ct).ConfigureAwait(false);
                var match = r.Teams?.FirstOrDefault(t => t.IdLeague == LeagueID);
                if (match is not null) found.Add(match);
            }
            catch { }
        }

        var seen = new HashSet<string>();
        return found
            .Where(t => seen.Add(t.IdTeam))
            .Select(t => new ESPNTeam
            {
                Id = t.IdTeam,
                DisplayName = t.StrTeam,
                ShortDisplayName = t.StrTeamShort,
                LogoUrl = t.StrBadge,
                Color = t.StrColour1?.Replace("#", "")
            })
            .OrderBy(t => t.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string Simplified(string name) =>
        new(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    public async Task<List<Fixture>> FixturesAsync(IReadOnlyList<FavouriteTeam> teams, int days, CancellationToken ct = default)
    {
        if (teams.Count == 0) return [];
        var events = new Dictionary<string, EventModel>();
        foreach (var team in teams)
        {
            try
            {
                var next = await SportsDBCache.Shared.GetAsync<EventsResponse>($"eventsnext.php?id={team.TeamID}", TimeSpan.FromHours(6), ct).ConfigureAwait(false);
                foreach (var e in next.Events ?? []) events[e.IdEvent] = e;
            }
            catch { }
        }
        int year = DateTimeOffset.UtcNow.Year;
        foreach (var season in new[] { year, year + 1 })
        {
            try
            {
                var list = await SportsDBCache.Shared.GetAsync<EventsResponse>($"eventsseason.php?id={LeagueID}&s={season}", TimeSpan.FromHours(12), ct).ConfigureAwait(false);
                foreach (var e in list.Events ?? []) events[e.IdEvent] = e;
            }
            catch { }
        }
        return ESPNClient.Window(events.Values.Select(e => BuildFixture(e, teams)).Where(f => f is not null).Cast<Fixture>(), days);
    }

    private static Fixture? BuildFixture(EventModel ev, IReadOnlyList<FavouriteTeam> teams)
    {
        var playing = teams.Where(t => t.TeamID == ev.IdHomeTeam || t.TeamID == ev.IdAwayTeam).ToList();
        if (playing.Count == 0 || ev.ParsedDate is not { } date) return null;
        var status = (ev.StrStatus ?? "").ToLowerInvariant();
        if (status.Contains("postponed") || status.Contains("cancel")) return null;

        Fixture.Side? MakeSide(string? id, string? name, string? badge)
        {
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) return null;
            var followed = playing.FirstOrDefault(p => p.TeamID == id);
            return new Fixture.Side { Id = id, Name = name, Logo = badge ?? followed?.Logo, Color = followed?.Color };
        }

        var home = MakeSide(ev.IdHomeTeam, ev.StrHomeTeam, ev.StrHomeTeamBadge);
        var away = MakeSide(ev.IdAwayTeam, ev.StrAwayTeam, ev.StrAwayTeamBadge);

        FixtureScore? score = null;
        if (ev.IntHomeScore is not null && ev.IntAwayScore is not null
            && (status.Contains("finished") || status is "ft" or "aet"))
        {
            score = new FixtureScore(FixtureScore.PhaseKind.Finished, ev.IntHomeScore, ev.IntAwayScore, "FT", L10n.T("Full time"));
        }

        var names = new[] { home?.Name, away?.Name }.Where(n => !string.IsNullOrEmpty(n)).Cast<string>().ToList();
        return new Fixture
        {
            Id = $"{Sport}-{ev.IdEvent}",
            Date = date,
            Competition = League.Name,
            Title = names.Count == 0 ? (ev.StrEvent ?? "Match") : string.Join(" v ", names),
            Home = home,
            Away = away,
            Subtitle = ev.StrVenue,
            Broadcasts = (ev.StrTVStation ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            Keywords = names.Select(n => n.ToLowerInvariant()).Where(n => n.Length >= 4).ToList(),
            Followed = playing.Select(p => p.Name).ToList(),
            Score = score,
            EventID = ev.IdEvent
        };
    }
}

public sealed class SportsDBCache
{
    public static SportsDBCache Shared { get; } = new();
    private const string Base = "https://www.thesportsdb.com/api/v1/json/123/";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<string, (DateTimeOffset Fetched, byte[] Data)> _memory = new();

    public async Task<T> GetAsync<T>(string path, TimeSpan maxAge, CancellationToken ct = default)
    {
        (DateTimeOffset Fetched, byte[] Data)? saved = null;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_memory.TryGetValue(path, out var m)) saved = m;
        }
        finally { _lock.Release(); }
        saved ??= LoadFromDisk(path);

        if (saved is { } s && DateTimeOffset.UtcNow - s.Fetched < maxAge)
            return JsonSerializer.Deserialize<T>(s.Data)!;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Base + path);
            var data = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            var decoded = JsonSerializer.Deserialize<T>(data)!;
            await _lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try { _memory[path] = (DateTimeOffset.UtcNow, data); }
            finally { _lock.Release(); }
            SaveToDisk(path, data);
            return decoded;
        }
        catch
        {
            if (saved is { } stale && JsonSerializer.Deserialize<T>(stale.Data) is { } fallback) return fallback;
            throw;
        }
    }

    private static string CacheFile(string path)
    {
        var clean = new string(path.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        return Path.Combine(TellioStore.State.CacheDirectory, $"sportsdb-{clean}.json");
    }

    private static (DateTimeOffset, byte[])? LoadFromDisk(string path)
    {
        var file = CacheFile(path);
        if (!File.Exists(file)) return null;
        try
        {
            return (new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero), File.ReadAllBytes(file));
        }
        catch { return null; }
    }

    private static void SaveToDisk(string path, byte[] data)
    {
        try
        {
            Directory.CreateDirectory(TellioStore.State.CacheDirectory);
            File.WriteAllBytes(CacheFile(path), data);
        }
        catch { }
    }
}
