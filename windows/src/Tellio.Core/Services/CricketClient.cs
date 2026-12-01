using System.Globalization;
using System.Text.Json;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;

namespace Tellio.Core.Services;

public sealed class CricketClient
{
    public const string ScorePath = "cricket";
    public const string InternationalSlug = "international";

    public static readonly IReadOnlyList<(string Id, string Name)> Nations =
    [
        ("1", "England"), ("2", "Australia"), ("6", "India"), ("7", "Pakistan"),
        ("3", "South Africa"), ("5", "New Zealand"), ("4", "West Indies"), ("8", "Sri Lanka"),
        ("25", "Bangladesh"), ("40", "Afghanistan"), ("29", "Ireland"), ("9", "Zimbabwe"),
        ("30", "Scotland"), ("15", "Netherlands"),
    ];

    public static string Logo(string teamId) => $"https://a.espncdn.com/i/teamlogos/cricket/500/{teamId}.png";

    public async Task<List<Fixture>> FixturesAsync(IReadOnlyList<FavouriteTeam> teams, int days, CancellationToken ct = default)
    {
        if (teams.Count == 0) return [];
        var today = DateTimeOffset.Now.Date;
        var tasks = Enumerable.Range(0, Math.Max(days, 1))
            .Select(offset => CricketFeed.Shared.LeaguesAsync(new DateTimeOffset(today.AddDays(offset), DateTimeOffset.Now.Offset), ct: ct));

        var allDays = await Task.WhenAll(tasks).ConfigureAwait(false);
        var found = new Dictionary<string, Fixture>();
        foreach (var leagues in allDays)
        {
            foreach (var league in leagues)
            {
                foreach (var ev in league.Games)
                {
                    if (BuildFixture(ev, league, teams) is { } f) found[f.Id] = f;
                }
            }
        }
        var from = DateTimeOffset.UtcNow.AddHours(-5);
        var until = DateTimeOffset.UtcNow.AddDays(days);
        return found.Values.Where(f => f.LastsUntil > from && f.Date <= until).OrderBy(f => f.Date).ToList();
    }

    public async Task<List<SportLeague>> LeaguesAsync(CancellationToken ct = default)
    {
        var names = new Dictionary<string, string>();
        foreach (var l in await UpcomingLeaguesAsync(ct).ConfigureAwait(false))
            names[l.Id] = l.Name ?? l.Id;

        var comps = names.Select(kv => new SportLeague("cricket", kv.Key, kv.Value))
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return [new SportLeague("cricket", InternationalSlug, L10n.T("International teams")), .. comps];
    }

    public async Task<List<ESPNTeam>> TeamsAsync(SportLeague league, CancellationToken ct = default)
    {
        if (league.Slug == InternationalSlug)
        {
            return Nations.Select(n => new ESPNTeam { Id = n.Id, DisplayName = n.Name, LogoUrl = Logo(n.Id) }).ToList();
        }
        var teams = new Dictionary<string, ESPNTeam>();
        foreach (var found in (await UpcomingLeaguesAsync(ct).ConfigureAwait(false)).Where(l => l.Id == league.Slug))
        {
            foreach (var ev in found.Games)
            {
                foreach (var side in ev.Competitors ?? [])
                {
                    var name = side.DisplayName ?? side.Name;
                    if (string.IsNullOrEmpty(name)) continue;
                    teams[side.Id] = new ESPNTeam { Id = side.Id, DisplayName = name, LogoUrl = side.Logo ?? Logo(side.Id) };
                }
            }
        }
        return teams.Values.OrderBy(t => t.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private Task<List<CricketLeague>> UpcomingLeaguesAsync(CancellationToken ct)
    {
        var today = DateTimeOffset.Now.Date;
        var tasks = Enumerable.Range(0, 30)
            .Select(offset => CricketFeed.Shared.LeaguesAsync(new DateTimeOffset(today.AddDays(offset), DateTimeOffset.Now.Offset), ct: ct));
        return Task.WhenAll(tasks).ContinueWith(t => t.Result.SelectMany(x => x).ToList(), ct);
    }

    public async Task<Dictionary<string, FixtureScore>> LiveScoresAsync(IReadOnlyList<Fixture> fixtures, CancellationToken ct = default)
    {
        var ids = new Dictionary<string, string>();
        foreach (var f in fixtures)
        {
            if (f.EventID is not null) ids.TryAdd(f.EventID, f.Id);
        }
        if (ids.Count == 0) return [];
        var result = new Dictionary<string, FixtureScore>();
        foreach (var league in await CricketFeed.Shared.LeaguesAsync(DateTimeOffset.Now, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false))
        {
            foreach (var ev in league.Games)
            {
                if (ids.TryGetValue(ev.Id, out var fid) && Score(ev) is { } score)
                    result[fid] = score;
            }
        }
        return result;
    }

    private static Fixture? BuildFixture(CricketEvent ev, CricketLeague league, IReadOnlyList<FavouriteTeam> teams)
    {
        if (ev.Competitors is null || SportsDate.Parse(ev.Date) is not { } date) return null;
        var playing = teams.Where(t => ev.Competitors.Any(c => c.Id == t.TeamID)).ToList();
        if (playing.Count == 0) return null;
        var state = ev.State;
        var status = (ev.FullStatus?.Type?.Description ?? "").ToLowerInvariant();
        if (state != "in" && (status.Contains("abandon") || status.Contains("cancel") || status.Contains("postpone"))) return null;

        Fixture.Side? MakeSide(CricketEvent.Competitor? comp)
        {
            if (comp is null) return null;
            var name = comp.DisplayName ?? comp.Name;
            if (string.IsNullOrEmpty(name)) return null;
            var followed = playing.FirstOrDefault(p => p.TeamID == comp.Id);
            return new Fixture.Side { Id = comp.Id, Name = name, Logo = comp.Logo ?? followed?.Logo ?? Logo(comp.Id), Color = followed?.Color };
        }

        var home = MakeSide(ev.Home);
        var away = MakeSide(ev.Away);
        var keywords = new[] { home?.Name, away?.Name }.Where(n => !string.IsNullOrEmpty(n)).Select(n => n!.ToLowerInvariant()).Where(n => n.Length >= 4).ToList();
        var title = string.Join(" v ", new[] { home?.Name, away?.Name }.Where(s => !string.IsNullOrEmpty(s)));
        var subtitle = string.Join(" · ", new[] { ev.Title, ev.Location }.Where(s => !string.IsNullOrEmpty(s)));

        return new Fixture
        {
            Id = $"cricket-{ev.Id}",
            Date = date,
            Competition = league.Name ?? L10n.T("Cricket"),
            Title = string.IsNullOrEmpty(title) ? (ev.Name ?? "Match") : title,
            Home = home,
            Away = away,
            Subtitle = string.IsNullOrEmpty(subtitle) ? null : subtitle,
            Keywords = keywords,
            Followed = playing.Select(p => p.Name).ToList(),
            Score = Score(ev),
            EventID = ev.Id,
            ScoreboardPath = ScorePath,
            EndDate = state != "post" ? SportsDate.Parse(ev.EndDate) : null
        };
    }

    public static FixtureScore? Score(CricketEvent ev)
    {
        var home = Runs(ev.Home?.Score);
        var away = Runs(ev.Away?.Score);
        var summary = ev.FullStatus?.Summary ?? ev.Summary;
        return ev.State switch
        {
            "in" => new FixtureScore(FixtureScore.PhaseKind.Live, home, away, ev.FullStatus?.Type?.Description ?? L10n.T("LIVE"), summary),
            "post" => new FixtureScore(FixtureScore.PhaseKind.Finished, home, away, L10n.T("Result"), summary),
            _ => null
        };
    }

    private static string Runs(string? score)
    {
        var text = score?.Trim();
        if (string.IsNullOrEmpty(text)) return "–";
        int idx = text.IndexOf('(');
        return (idx >= 0 ? text[..idx] : text).Trim();
    }
}

public sealed class CricketFeed
{
    public static CricketFeed Shared { get; } = new();
    private const string Url = "https://site.web.api.espn.com/apis/v2/scoreboard/header?sport=cricket";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<string, (DateTimeOffset Fetched, List<CricketLeague> Leagues)> _days = new();
    private readonly Dictionary<string, Task<List<CricketLeague>>> _loading = new();

    public async Task<List<CricketLeague>> LeaguesAsync(DateTimeOffset date, TimeSpan? maxAge = null, CancellationToken ct = default)
    {
        var key = date.ToLocalTime().ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        bool isToday = date.ToLocalTime().Date == DateTimeOffset.Now.Date;
        var age = maxAge ?? (isToday ? TimeSpan.FromMinutes(2) : TimeSpan.FromHours(3));

        Task<List<CricketLeague>> task;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_days.TryGetValue(key, out var cached) && DateTimeOffset.UtcNow - cached.Fetched < age)
                return cached.Leagues;
            if (!_loading.TryGetValue(key, out task!))
            {
                task = FetchDayAsync(key, ct);
                _loading[key] = task;
            }
        }
        finally { _lock.Release(); }

        var leagues = await task.ConfigureAwait(false);
        await _lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            _loading.Remove(key);
            _days[key] = (DateTimeOffset.UtcNow, leagues);
        }
        finally { _lock.Release(); }
        return leagues;
    }

    private static async Task<List<CricketLeague>> FetchDayAsync(string day, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{Url}&dates={day}");
            var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(bytes);
            var leagues = new List<CricketLeague>();
            if (!doc.RootElement.TryGetProperty("sports", out var sports) || sports.ValueKind != JsonValueKind.Array)
                return leagues;

            foreach (var sp in sports.EnumerateArray())
            {
                if (!sp.TryGetProperty("leagues", out var lArr) || lArr.ValueKind != JsonValueKind.Array) continue;
                foreach (var lEl in lArr.EnumerateArray())
                {
                    try
                    {
                        var league = lEl.Deserialize<CricketLeague>(TellioJson.Default);
                        if (league is not null) leagues.Add(league);
                    }
                    catch { }
                }
            }
            return leagues;
        }
        catch
        {
            return [];
        }
    }
}

public sealed record CricketLeague(string Id, string? Name, List<JsonElement>? Events)
{
    public List<CricketEvent> Games
    {
        get
        {
            var list = new List<CricketEvent>();
            foreach (var el in Events ?? [])
            {
                try
                {
                    var ev = el.Deserialize<CricketEvent>(TellioJson.Default);
                    if (ev is not null) list.Add(ev);
                }
                catch { }
            }
            return list;
        }
    }
}

public sealed record CricketEvent(
    string Id,
    string Date,
    string? EndDate,
    string? Name,
    string? Title,
    string? Location,
    string? Status,
    string? Summary,
    CricketEvent.FullStatusModel? FullStatus,
    List<CricketEvent.Competitor>? Competitors)
{
    public sealed record Competitor(string Id, string? DisplayName, string? Name, string? Logo, string? HomeAway, string? Score);
    public sealed record FullStatusModel(FullStatusModel.Kind? Type, string? Summary)
    {
        public sealed record Kind(string? State, string? Description);
    }

    public string State => FullStatus?.Type?.State ?? Status ?? "pre";
    public Competitor? Home => Competitors?.FirstOrDefault(c => c.HomeAway == "home") ?? Competitors?.FirstOrDefault();
    public Competitor? Away => Competitors?.FirstOrDefault(c => c.HomeAway == "away") ?? Competitors?.LastOrDefault();
}
