using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;

namespace Tellio.Core.Services;

public static class SportsCatalog
{
    public static readonly IReadOnlyList<SportLeague> Rugby =
    [
        new("rugby", "180659", "Six Nations"),
        new("rugby", "267979", "Premiership Rugby"),
        new("rugby", "270557", "United Rugby Championship"),
        new("rugby", "271937", "European Rugby Champions Cup"),
        new("rugby", "272073", "European Rugby Challenge Cup"),
        new("rugby", "270559", "French Top 14"),
        new("rugby", "244293", "The Rugby Championship"),
        new("rugby", "242041", "Super Rugby Pacific"),
        new("rugby", "289234", "International Test Matches"),
        new("rugby", "164205", "Rugby World Cup"),
    ];

    public static readonly IReadOnlyList<SportLeague> RugbyLeague = [SuperLeagueClient.League];

    public static readonly IReadOnlyList<SportLeague> Us =
    [
        new("football", "nfl", "NFL"),
        new("basketball", "nba", "NBA"),
        new("hockey", "nhl", "NHL"),
        new("baseball", "mlb", "MLB"),
    ];

    public static readonly IReadOnlyList<string> FootballPriority =
    [
        "eng.1", "sco.1", "uefa.champions", "uefa.europa", "uefa.europa.conf",
        "eng.2", "eng.3", "eng.4", "sco.2", "eng.fa", "eng.league_cup",
        "esp.1", "ger.1", "ita.1", "fra.1", "por.1", "ned.1", "usa.1",
    ];

    public static bool CanFollowCompetition(FavouriteCompetition comp) =>
        !string.IsNullOrEmpty(comp.Sport) && !string.IsNullOrEmpty(comp.League);

    public static bool CanFollowLeague(SportLeague league) =>
        league.Sport is not ("cricket" or "f1" or SuperLeagueClient.Sport);
}

public static class SportsDate
{
    private static readonly string[] Formats =
    [
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd'T'HH:mm:ss.fffK",
        "yyyy-MM-dd'T'HH:mm:ss'Z'",
        "yyyy-MM-dd'T'HH:mm'Z'"
    ];

    public static DateTimeOffset? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (DateTimeOffset.TryParseExact(raw.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var exact))
            return exact;
        if (DateTimeOffset.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            return parsed;
        return null;
    }

    public static string DayParameter(DateTimeOffset date) =>
        date.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    public static string RangeParameter(DateTimeOffset start, DateTimeOffset end) =>
        $"{DayParameter(start)}-{DayParameter(end)}";

    public static string RangeParameter(int days)
    {
        var start = DateTimeOffset.UtcNow;
        var end = start.AddDays(days);
        return RangeParameter(start, end);
    }
}

public sealed record ESPNTeam
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string? ShortDisplayName { get; init; }
    public string? Location { get; init; }
    public string? LogoUrl { get; init; }
    public string? Color { get; init; }
    public string? Abbreviation { get; init; }

    public List<string> Keywords
    {
        get
        {
            var words = new[] { DisplayName, ShortDisplayName, Location }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!.ToLowerInvariant())
                .ToList();
            var cleaned = words.Select(name => name
                .Replace(" afc", "")
                .Replace(" fc", "")
                .Replace("fc ", "")
                .Replace(" cf", "")
                .Trim()).ToList();
            return words.Concat(cleaned).Where(w => w.Length >= 4).Distinct().ToList();
        }
    }
}

public sealed record TeamSearchResult(
    string Sport,
    string League,
    string TeamID,
    string Name,
    string? Logo,
    string? Color)
{
    public string Id => $"{Sport}/{TeamID}";
}

public sealed class ESPNClient
{
    private const string Base = "https://site.api.espn.com/apis/site/v2";

    public static readonly HashSet<string> SupportedSports =
        ["soccer", "football", "basketball", "hockey", "baseball", "rugby", "cricket"];

    private async Task<JsonDocument> FetchDocAsync(string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Base + path);
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        return JsonDocument.Parse(bytes);
    }

    public async Task<List<SportLeague>> FootballLeaguesAsync(CancellationToken ct = default)
    {
        using var doc = await FetchDocAsync("/leagues/dropdown?sport=soccer&limit=500", ct).ConfigureAwait(false);
        var seen = new HashSet<string>();
        var list = new List<SportLeague>();
        if (doc.RootElement.TryGetProperty("leagues", out var leaguesEl) && leaguesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in leaguesEl.EnumerateArray())
            {
                var slug = l.TryGetProperty("slug", out var sEl) ? sEl.GetString() : null;
                var name = l.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                if (!string.IsNullOrEmpty(slug) && !string.IsNullOrEmpty(name) && seen.Add(slug))
                    list.Add(new SportLeague("soccer", slug, name));
            }
        }
        var priority = SportsCatalog.FootballPriority.ToList();
        list.Sort((a, b) =>
        {
            int ia = priority.IndexOf(a.Slug); if (ia < 0) ia = int.MaxValue;
            int ib = priority.IndexOf(b.Slug); if (ib < 0) ib = int.MaxValue;
            return ia != ib ? ia.CompareTo(ib) : string.Compare(a.Name, b.Name, L10n.DisplayCulture, CompareOptions.IgnoreCase);
        });
        return list;
    }

    public async Task<List<ESPNTeam>> TeamsAsync(SportLeague league, CancellationToken ct = default)
    {
        if (league.Sport == "cricket") return await new CricketClient().TeamsAsync(league, ct).ConfigureAwait(false);
        if (league.Sport == SuperLeagueClient.Sport) return await new SuperLeagueClient().TeamsAsync(ct).ConfigureAwait(false);

        using var doc = await FetchDocAsync($"/sports/{league.Sport}/{league.Slug}/teams?limit=500", ct).ConfigureAwait(false);
        var teams = new List<ESPNTeam>();
        if (doc.RootElement.TryGetProperty("sports", out var sports) && sports.GetArrayLength() > 0
            && sports[0].TryGetProperty("leagues", out var leagues) && leagues.GetArrayLength() > 0
            && leagues[0].TryGetProperty("teams", out var wrappers))
        {
            foreach (var w in wrappers.EnumerateArray())
            {
                if (w.TryGetProperty("team", out var tEl) && ParseTeam(tEl) is { } team)
                    teams.Add(team);
            }
        }
        teams.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, L10n.DisplayCulture, CompareOptions.IgnoreCase));
        return teams;
    }

    public async Task<List<TeamSearchResult>> SearchTeamsAsync(string query, CancellationToken ct = default)
    {
        var url = $"https://site.web.api.espn.com/apis/common/v3/search?query={Uri.EscapeDataString(query)}&type=team&limit=30";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(bytes);

        var seen = new HashSet<string>();
        var list = new List<TeamSearchResult>();
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return list;

        foreach (var item in items.EnumerateArray())
        {
            var id = FlexStr(item, "id");
            var name = FlexStr(item, "displayName");
            var sport = FlexStr(item, "sport");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name) || string.IsNullOrEmpty(sport)
                || !SupportedSports.Contains(sport)) continue;

            var league = FlexStr(item, "defaultLeagueSlug") ?? FlexStr(item, "league") ?? "";
            if (string.IsNullOrEmpty(league) && sport is not ("soccer" or "rugby" or "cricket")) continue;

            string? logo = null;
            if (item.TryGetProperty("logos", out var logos) && logos.ValueKind == JsonValueKind.Array)
            {
                foreach (var l in logos.EnumerateArray())
                {
                    if (l.TryGetProperty("href", out var href) && href.ValueKind == JsonValueKind.String)
                    {
                        logo = href.GetString();
                        if (!string.IsNullOrEmpty(logo)) break;
                    }
                }
            }
            var color = FlexStr(item, "color");
            var res = new TeamSearchResult(sport, league, id, name, logo, color);
            if (seen.Add(res.Id)) list.Add(res);
        }
        return list;
    }

    public async Task<List<Fixture>> UpcomingFixturesAsync(FavouriteTeam team, int days, CancellationToken ct = default)
    {
        var league = $"/sports/{team.Sport}/{team.League}";
        var paths = new List<string>();
        if (team.Sport == "soccer")
        {
            paths.Add($"/sports/soccer/all/teams/{team.TeamID}/schedule?fixture=true");
            if (!string.IsNullOrEmpty(team.League))
                paths.Add($"{league}/teams/{team.TeamID}/schedule?fixture=true");
        }
        else
        {
            paths.Add($"{league}/teams/{team.TeamID}/schedule");
            paths.Add($"{league}/scoreboard?dates={SportsDate.RangeParameter(days)}&limit=300");
        }

        foreach (var path in paths)
        {
            try
            {
                using var doc = await FetchDocAsync(path, ct).ConfigureAwait(false);
                if (!doc.RootElement.TryGetProperty("events", out var events)) continue;
                var list = new List<Fixture>();
                foreach (var ev in events.EnumerateArray())
                {
                    if (ParseFixture(ev, [team], null, team.League) is { } f) list.Add(f);
                }
                var windowed = Window(list, days);
                if (windowed.Count > 0) return windowed;
            }
            catch { }
        }
        return [];
    }

    public async Task<List<Fixture>> RugbyFixturesAsync(IReadOnlyList<FavouriteTeam> teams, int days, CancellationToken ct = default)
    {
        if (teams.Count == 0) return [];
        var tasks = SportsCatalog.Rugby.Select(async league =>
        {
            var basePath = $"/sports/rugby/{league.Slug}/scoreboard";
            foreach (var path in new[] { $"{basePath}?dates={SportsDate.RangeParameter(days)}&limit=200", basePath })
            {
                try
                {
                    using var doc = await FetchDocAsync(path, ct).ConfigureAwait(false);
                    if (!doc.RootElement.TryGetProperty("events", out var events) || events.GetArrayLength() == 0) continue;
                    var list = new List<Fixture>();
                    foreach (var ev in events.EnumerateArray())
                    {
                        if (ParseFixture(ev, teams, league.Name, league.Slug) is { } f) list.Add(f);
                    }
                    return list;
                }
                catch { }
            }
            return new List<Fixture>();
        });
        var parts = await Task.WhenAll(tasks).ConfigureAwait(false);
        return Window(parts.SelectMany(p => p), days);
    }

    public static List<Fixture> Window(IEnumerable<Fixture> fixtures, int days)
    {
        var from = DateTimeOffset.UtcNow.AddHours(-5);
        var until = DateTimeOffset.UtcNow.AddDays(days);
        return fixtures.Where(f => f.LastsUntil > from && f.Date <= until).OrderBy(f => f.Date).ToList();
    }

    public async Task<List<Fixture>> TodaysGamesAsync(FavouriteCompetition followed, IReadOnlyList<FavouriteTeam> teams, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var todayLocal = DateTimeOffset.Now.Date;
        var dayParams = new[] { -1, 0, 1 }.Select(d => SportsDate.DayParameter(now.AddDays(d))).Distinct().ToList();

        var eventsById = new Dictionary<string, JsonElement>();
        var tasks = dayParams.Select(async day =>
        {
            try
            {
                var doc = await FetchDocAsync($"/sports/{followed.Sport}/{followed.League}/scoreboard?dates={day}&limit=200", ct).ConfigureAwait(false);
                return doc;
            }
            catch { return null; }
        });

        var docs = await Task.WhenAll(tasks).ConfigureAwait(false);
        var underWaySince = now.AddHours(-4);
        var result = new Dictionary<string, Fixture>();

        foreach (var doc in docs)
        {
            if (doc is null) continue;
            using (doc)
            {
                if (!doc.RootElement.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array) continue;
                foreach (var ev in events.EnumerateArray())
                {
                    var evId = FlexStr(ev, "id") ?? "";
                    if (string.IsNullOrEmpty(evId) || result.ContainsKey(evId)) continue;

                    var ids = new HashSet<string>();
                    if (ev.TryGetProperty("competitions", out var comps) && comps.GetArrayLength() > 0
                        && comps[0].TryGetProperty("competitors", out var competitors))
                    {
                        foreach (var comp in competitors.EnumerateArray())
                        {
                            if (comp.TryGetProperty("team", out var tEl) && FlexStr(tEl, "id") is { } tid)
                                ids.Add(tid);
                        }
                    }

                    var playing = teams.Where(t => t.Sport == followed.Sport && ids.Contains(t.TeamID)).ToList();
                    if (ParseFixture(ev, followed.Sport, followed.Name, followed.League, playing) is not { } fixture) continue;
                    bool onNow = fixture.Date <= now && fixture.Date > underWaySince && fixture.Score?.Phase != FixtureScore.PhaseKind.Finished;
                    if (fixture.Date.ToLocalTime().Date == todayLocal || onNow)
                        result[evId] = fixture;
                }
            }
        }

        return result.Values.OrderBy(f => f.Date).ThenBy(f => f.Id, StringComparer.Ordinal).ToList();
    }

    public async Task<Dictionary<string, FixtureScore>> LiveScoresAsync(IReadOnlyList<Fixture> fixtures, CancellationToken ct = default)
    {
        var groups = new Dictionary<string, List<Fixture>>();
        foreach (var f in fixtures)
        {
            if (f.ScoreboardPath == CricketClient.ScorePath || f.ScoreboardPath is null || f.EventID is null) continue;
            if (!groups.TryGetValue(f.ScoreboardPath, out var list)) groups[f.ScoreboardPath] = list = [];
            list.Add(f);
        }

        var cricketFixtures = fixtures.Where(f => f.ScoreboardPath == CricketClient.ScorePath).ToList();
        var result = await new CricketClient().LiveScoresAsync(cricketFixtures, ct).ConfigureAwait(false);

        var tasks = groups.Select(async kv =>
        {
            var path = kv.Key;
            var list = kv.Value;
            var first = list.Min(f => f.Date).AddDays(-1);
            var last = list.Max(f => f.Date).AddDays(1);
            var range = SportsDate.RangeParameter(first, last);
            var found = new Dictionary<string, FixtureScore>();
            try
            {
                using var doc = await FetchDocAsync($"{path}?dates={range}&limit=300", ct).ConfigureAwait(false);
                if (doc.RootElement.TryGetProperty("events", out var events))
                {
                    foreach (var ev in events.EnumerateArray())
                    {
                        var eid = FlexStr(ev, "id");
                        var fixture = list.FirstOrDefault(f => f.EventID == eid);
                        if (fixture is not null && ParseScore(ev) is { } score)
                            found[fixture.Id] = score;
                    }
                }
            }
            catch { }
            return found;
        });

        foreach (var part in await Task.WhenAll(tasks).ConfigureAwait(false))
        {
            foreach (var (k, v) in part) result[k] = v;
        }
        return result;
    }

    private static Fixture? ParseFixture(JsonElement ev, IReadOnlyList<FavouriteTeam> teams, string? fallbackComp, string? leagueSlug)
    {
        if (!ev.TryGetProperty("competitions", out var comps) || comps.GetArrayLength() == 0) return null;
        if (!comps[0].TryGetProperty("competitors", out var competitors)) return null;

        var ids = new HashSet<string>();
        foreach (var c in competitors.EnumerateArray())
        {
            if (c.TryGetProperty("team", out var tEl) && FlexStr(tEl, "id") is { } tid) ids.Add(tid);
        }
        var playing = teams.Where(t => ids.Contains(t.TeamID)).ToList();
        if (playing.Count == 0) return null;
        var first = playing[0];
        return ParseFixture(ev, first.Sport, fallbackComp ?? first.LeagueName, leagueSlug, playing);
    }

    private static Fixture? ParseFixture(JsonElement ev, string sport, string fallbackComp, string? leagueSlug, IReadOnlyList<FavouriteTeam> playing)
    {
        if (!ev.TryGetProperty("competitions", out var comps) || comps.GetArrayLength() == 0) return null;
        var comp = comps[0];
        if (!comp.TryGetProperty("competitors", out var competitors) || competitors.GetArrayLength() == 0) return null;
        if (SportsDate.Parse(FlexStr(ev, "date")) is not { } date) return null;

        string? statusName = null;
        if (comp.TryGetProperty("status", out var statusEl) && statusEl.TryGetProperty("type", out var typeEl))
            statusName = FlexStr(typeEl, "name");
        if (statusName is not null && (statusName.Contains("POSTPONED") || statusName.Contains("CANCELED") || statusName.Contains("CANCELLED")))
            return null;

        Fixture.Side? MakeSide(ESPNTeam? team)
        {
            if (team is null) return null;
            var followed = playing.FirstOrDefault(p => p.TeamID == team.Id);
            return new Fixture.Side
            {
                Id = team.Id,
                Name = team.DisplayName,
                Logo = team.LogoUrl ?? followed?.Logo,
                Color = team.Color ?? followed?.Color,
                Aliases = team.ShortDisplayName is not null ? [team.ShortDisplayName] : [],
                Code = team.Abbreviation
            };
        }

        JsonElement? homeComp = null, awayComp = null;
        foreach (var c in competitors.EnumerateArray())
        {
            var ha = FlexStr(c, "homeAway");
            if (ha == "home" && homeComp is null) homeComp = c;
            else if (ha == "away" && awayComp is null) awayComp = c;
        }
        homeComp ??= competitors[0];
        awayComp ??= competitors[competitors.GetArrayLength() - 1];

        var homeTeam = homeComp.Value.TryGetProperty("team", out var ht) ? ParseTeam(ht) : null;
        var awayTeam = awayComp.Value.TryGetProperty("team", out var at) ? ParseTeam(at) : null;
        var home = MakeSide(homeTeam);
        var away = MakeSide(awayTeam);

        var broadcasts = new List<string>();
        if (comp.TryGetProperty("broadcasts", out var bArr) && bArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var b in bArr.EnumerateArray())
            {
                if (b.TryGetProperty("media", out var m) && FlexStr(m, "shortName") is { } sn) broadcasts.Add(sn);
                if (b.TryGetProperty("names", out var names) && names.ValueKind == JsonValueKind.Array)
                {
                    foreach (var n in names.EnumerateArray())
                        if (n.ValueKind == JsonValueKind.String && n.GetString() is { } ns) broadcasts.Add(ns);
                }
            }
        }

        string? venue = comp.TryGetProperty("venue", out var vEl) ? FlexStr(vEl, "fullName") : null;
        string? leagueName = null, evSlug = null;
        if (ev.TryGetProperty("league", out var lEl))
        {
            leagueName = FlexStr(lEl, "name");
            evSlug = FlexStr(lEl, "slug");
        }

        var title = string.Join(" v ", new[] { home?.Name, away?.Name }.Where(s => !string.IsNullOrEmpty(s)));
        var slug = evSlug ?? leagueSlug;
        var sbPath = !string.IsNullOrEmpty(slug) && slug != "all" ? $"/sports/{sport}/{slug}/scoreboard" : null;
        var id = FlexStr(ev, "id") ?? Guid.NewGuid().ToString();

        return new Fixture
        {
            Id = $"{sport}-{id}",
            Date = date,
            Competition = leagueName ?? fallbackComp,
            Title = string.IsNullOrEmpty(title) ? (FlexStr(ev, "name") ?? "Match") : title,
            Home = home,
            Away = away,
            Subtitle = venue,
            Broadcasts = broadcasts.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList(),
            Keywords = (homeTeam?.Keywords ?? []).Concat(awayTeam?.Keywords ?? []).Distinct().ToList(),
            Followed = playing.Select(p => p.Name).ToList(),
            Score = ParseScore(ev),
            EventID = id,
            ScoreboardPath = sbPath
        };
    }

    private static FixtureScore? ParseScore(JsonElement ev)
    {
        if (!ev.TryGetProperty("competitions", out var comps) || comps.GetArrayLength() == 0) return null;
        var comp = comps[0];
        if (!comp.TryGetProperty("status", out var statusEl) || !statusEl.TryGetProperty("type", out var typeEl)) return null;
        if (!comp.TryGetProperty("competitors", out var competitors) || competitors.GetArrayLength() == 0) return null;

        static string? CompScore(JsonElement c)
        {
            if (!c.TryGetProperty("score", out var s)) return null;
            if (s.ValueKind == JsonValueKind.String) return s.GetString();
            if (s.ValueKind == JsonValueKind.Object)
            {
                if (FlexStr(s, "displayValue") is { } dv) return dv;
                if (s.TryGetProperty("value", out var v) && v.TryGetDouble(out double d)) return ((int)d).ToString();
            }
            return null;
        }

        JsonElement? home = null, away = null;
        foreach (var c in competitors.EnumerateArray())
        {
            var ha = FlexStr(c, "homeAway");
            if (ha == "home" && home is null) home = c;
            else if (ha == "away" && away is null) away = c;
        }
        home ??= competitors[0];
        away ??= competitors[competitors.GetArrayLength() - 1];

        var homeScore = CompScore(home.Value) ?? "0";
        var awayScore = CompScore(away.Value) ?? "0";
        var state = FlexStr(typeEl, "state");
        var name = FlexStr(typeEl, "name") ?? "";
        var completed = typeEl.TryGetProperty("completed", out var compEl) && compEl.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? compEl.GetBoolean()
            : (bool?)null;

        if (state == "in")
        {
            if (name.Contains("HALFTIME"))
                return new FixtureScore(FixtureScore.PhaseKind.HalfTime, homeScore, awayScore, "HT", "Half-time");
            var clock = FlexStr(typeEl, "shortDetail") ?? FlexStr(statusEl, "displayClock") ?? "LIVE";
            return new FixtureScore(FixtureScore.PhaseKind.Live, homeScore, awayScore, clock, FlexStr(typeEl, "description"));
        }
        if (state == "post")
        {
            if (completed == false || CompScore(home.Value) is null) return null;
            return new FixtureScore(FixtureScore.PhaseKind.Finished, homeScore, awayScore, FlexStr(typeEl, "shortDetail") ?? "FT", "Full time");
        }
        return null;
    }

    private static ESPNTeam? ParseTeam(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        var id = FlexStr(el, "id") ?? "";
        var displayName = FlexStr(el, "displayName") ?? FlexStr(el, "name") ?? "Team";
        string? logoUrl = null;
        if (el.TryGetProperty("logos", out var logos) && logos.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in logos.EnumerateArray())
            {
                if (FlexStr(l, "href") is { Length: > 0 } href) { logoUrl = href; break; }
            }
        }
        logoUrl ??= FlexStr(el, "logo");
        return new ESPNTeam
        {
            Id = id,
            DisplayName = displayName,
            ShortDisplayName = FlexStr(el, "shortDisplayName"),
            Location = FlexStr(el, "location"),
            LogoUrl = logoUrl,
            Color = FlexStr(el, "color"),
            Abbreviation = FlexStr(el, "abbreviation")
        };
    }

    private static string? FlexStr(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var val) || val.ValueKind == JsonValueKind.Null)
            return null;
        return val.ValueKind == JsonValueKind.String ? val.GetString() : val.ToString();
    }
}

public static class SportsLoader
{
    public static async Task<List<(FavouriteCompetition Competition, List<Fixture> Fixtures)>> TodayAsync(
        IReadOnlyList<FavouriteCompetition> competitions,
        IReadOnlyList<FavouriteTeam> teams,
        CancellationToken ct = default)
    {
        if (competitions.Count == 0) return [];
        var espn = new ESPNClient();
        var tasks = competitions.Select(async comp => (comp, await espn.TodaysGamesAsync(comp, teams, ct).ConfigureAwait(false)));
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        LiveScores.Shared.Track(results.SelectMany(r => r.Item2).ToList());
        return results.Where(r => r.Item2.Count > 0).ToList();
    }

    public static async Task<List<Fixture>> UpcomingAsync(IReadOnlyList<FavouriteTeam> teams, int days, CancellationToken ct = default)
    {
        if (teams.Count == 0) return [];
        var espn = new ESPNClient();
        var rugby = teams.Where(t => t.Sport == "rugby").ToList();
        var cricket = teams.Where(t => t.Sport == "cricket").ToList();
        var rugbyLeague = teams.Where(t => t.Sport == SuperLeagueClient.Sport).ToList();
        var f1Names = teams.Where(t => t.IsF1).Select(t => t.Name).ToList();

        var tasks = new List<Task<List<Fixture>>>();
        foreach (var t in teams.Where(t => !t.IsF1 && t.Sport is not ("rugby" or "cricket" or SuperLeagueClient.Sport)))
            tasks.Add(espn.UpcomingFixturesAsync(t, days, ct));

        if (rugby.Count > 0) tasks.Add(espn.RugbyFixturesAsync(rugby, days, ct));
        if (cricket.Count > 0) tasks.Add(new CricketClient().FixturesAsync(cricket, days, ct));
        if (rugbyLeague.Count > 0) tasks.Add(new SuperLeagueClient().FixturesAsync(rugbyLeague, days, ct));
        if (f1Names.Count > 0)
        {
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    var race = await new F1Client().NextRaceAsync(f1Names, ct).ConfigureAwait(false);
                    if (race is null) return new List<Fixture>();
                    var starts = race.Sessions.FirstOrDefault()?.Date ?? race.Date;
                    return starts <= DateTimeOffset.UtcNow.AddDays(days) ? [race] : new List<Fixture>();
                }
                catch { return new List<Fixture>(); }
            }, ct));
        }

        var found = (await Task.WhenAll(tasks).ConfigureAwait(false)).SelectMany(x => x).ToList();
        var merged = new Dictionary<string, Fixture>();
        foreach (var f in found)
        {
            if (merged.TryGetValue(f.Id, out var existing))
            {
                existing.Followed = existing.Followed.Concat(f.Followed).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                merged[f.Id] = existing;
            }
            else
            {
                merged[f.Id] = f;
            }
        }

        var followedNames = teams.Select(t => t.Name).ToHashSet();
        foreach (var f in LiveScores.Shared.RecentFixtures(merged.Keys.ToHashSet()))
        {
            if (followedNames.Overlaps(f.Followed)) merged[f.Id] = f;
        }

        var sorted = merged.Values.OrderBy(f => f.Date).ThenBy(f => f.Id, StringComparer.Ordinal).ToList();
        LiveScores.Shared.Track(sorted);
        ReminderStore.Shared.FixturesLoaded(sorted, followedNames);
        return sorted;
    }
}

public sealed record F1Constructor(string Id, string Name);

public sealed class F1Client
{
    private const string Base = "https://api.jolpi.ca/ergast/f1";

    private sealed record Response([property: JsonPropertyName("MRData")] MRDataModel Data);
    private sealed record MRDataModel(
        [property: JsonPropertyName("RaceTable")] RaceTableModel? RaceTable,
        [property: JsonPropertyName("ConstructorTable")] ConstructorTableModel? ConstructorTable);
    private sealed record RaceTableModel([property: JsonPropertyName("Races")] List<RaceModel> Races);
    private sealed record ConstructorTableModel([property: JsonPropertyName("Constructors")] List<ConstructorTableModel.ConstructorModel> Constructors)
    {
        public sealed record ConstructorModel([property: JsonPropertyName("constructorId")] string ConstructorId, [property: JsonPropertyName("name")] string Name);
    }
    private sealed record SessionTime([property: JsonPropertyName("date")] string Date, [property: JsonPropertyName("time")] string? Time);
    private sealed record RaceModel(
        [property: JsonPropertyName("season")] string Season,
        [property: JsonPropertyName("round")] string Round,
        [property: JsonPropertyName("raceName")] string RaceName,
        [property: JsonPropertyName("Circuit")] RaceModel.CircuitModel? Circuit,
        [property: JsonPropertyName("date")] string Date,
        [property: JsonPropertyName("time")] string? Time,
        [property: JsonPropertyName("FirstPractice")] SessionTime? FirstPractice,
        [property: JsonPropertyName("SecondPractice")] SessionTime? SecondPractice,
        [property: JsonPropertyName("ThirdPractice")] SessionTime? ThirdPractice,
        [property: JsonPropertyName("SprintQualifying")] SessionTime? SprintQualifying,
        [property: JsonPropertyName("Sprint")] SessionTime? Sprint,
        [property: JsonPropertyName("Qualifying")] SessionTime? Qualifying)
    {
        public sealed record CircuitModel(
            [property: JsonPropertyName("circuitName")] string? CircuitName,
            [property: JsonPropertyName("Location")] CircuitModel.LocationModel? Location)
        {
            public sealed record LocationModel([property: JsonPropertyName("locality")] string? Locality, [property: JsonPropertyName("country")] string? Country);
        }
    }

    private async Task<MRDataModel> FetchAsync(string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Base + path);
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<Response>(bytes)!.Data;
    }

    public async Task<List<F1Constructor>> ConstructorsAsync(CancellationToken ct = default)
    {
        var data = await FetchAsync("/current/constructors.json", ct).ConfigureAwait(false);
        return (data.ConstructorTable?.Constructors ?? []).Select(c => new F1Constructor(c.ConstructorId, c.Name)).ToList();
    }

    private static DateTimeOffset? ParseSessionDate(string date, string? time) =>
        SportsDate.Parse($"{date}T{time ?? "12:00:00Z"}");

    public async Task<Fixture?> NextRaceAsync(IReadOnlyList<string> followed, CancellationToken ct = default)
    {
        var data = await FetchAsync("/current.json", ct).ConfigureAwait(false);
        var cutoff = DateTimeOffset.UtcNow.AddHours(-3);
        var race = data.RaceTable?.Races.FirstOrDefault(r => (ParseSessionDate(r.Date, r.Time) ?? DateTimeOffset.MinValue) > cutoff);
        if (race is null || ParseSessionDate(race.Date, race.Time) is not { } raceDate) return null;

        var sessions = new List<Fixture.Session>();
        void Add(string name, SessionTime? st)
        {
            if (st is not null && ParseSessionDate(st.Date, st.Time) is { } d)
                sessions.Add(new Fixture.Session(name, d));
        }

        Add(L10n.T("Practice 1"), race.FirstPractice);
        Add(L10n.T("Practice 2"), race.SecondPractice);
        Add(L10n.T("Practice 3"), race.ThirdPractice);
        Add(L10n.T("Sprint Qualifying"), race.SprintQualifying);
        Add(L10n.T("Sprint"), race.Sprint);
        Add(L10n.T("Qualifying"), race.Qualifying);
        sessions.Add(new Fixture.Session(L10n.T("Race"), raceDate));
        sessions.Sort((a, b) => a.Date.CompareTo(b.Date));

        var locality = race.Circuit?.Location?.Locality;
        var place = string.Join(", ", new[] { race.Circuit?.CircuitName, locality, race.Circuit?.Location?.Country }.Where(s => !string.IsNullOrEmpty(s)));
        var keywords = new List<string> { "formula 1", "formula one", "f1", "grand prix", race.RaceName.ToLowerInvariant() };
        if (!string.IsNullOrEmpty(locality) && locality.Length >= 4) keywords.Add(locality.ToLowerInvariant());

        return new Fixture
        {
            Id = $"f1-{race.Season}-{race.Round}",
            Date = raceDate,
            Competition = $"Formula 1 · Round {race.Round}",
            Title = race.RaceName,
            Subtitle = string.IsNullOrEmpty(place) ? null : place,
            Sessions = sessions,
            Keywords = keywords,
            Followed = followed.ToList()
        };
    }
}
