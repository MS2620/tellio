using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;

namespace Tellio.Core.Services;

public sealed record StandingRow(
    string Id,
    int Rank,
    string Name,
    string? Logo = null,
    string? Detail = null,
    string? Played = null,
    string? Difference = null,
    string Points = "—",
    bool IsFollowed = false);

public sealed record StandingTable(
    string Id,
    string Title,
    List<StandingRow> Rows,
    bool ShowsPlayedAndDifference = true);

public sealed record StandingTab(
    string Id,
    string Title,
    List<StandingTable> Tables);

public sealed class StandingsClient
{
    private const string Espn = "https://site.api.espn.com/apis/v2/sports";
    private const string Jolpica = "https://api.jolpi.ca/ergast/f1";

    private sealed record ESPNStandingsResponse(
        string? Name,
        List<ESPNStandingsResponse.Group>? Children,
        ESPNStandingsResponse.StandingsBlock? Standings)
    {
        public sealed record Group(string? Name, StandingsBlock? Standings, List<Group>? Children);
        public sealed record StandingsBlock(List<Entry>? Entries);
        public sealed record Entry(Entry.TeamInfo? Team, List<Entry.Stat>? Stats)
        {
            public sealed record TeamInfo(string? Id, string? DisplayName, List<TeamInfo.Logo>? Logos)
            {
                public sealed record Logo(string? Href);
            }
            public sealed record Stat(string? Name, string? DisplayValue, double? Value);
        }
    }

    public async Task<List<StandingTab>> TabsAsync(IReadOnlyList<FavouriteTeam> teams, CancellationToken ct = default)
    {
        var seen = new HashSet<string>();
        var leagues = new List<FavouriteTeam>();
        foreach (var team in teams)
        {
            if (team.IsF1 || team.Sport is "cricket" or SuperLeagueClient.Sport) continue;
            var key = $"{team.Sport}/{team.League}";
            if (seen.Add(key)) leagues.Add(team);
        }

        var followedIds = teams.Select(t => t.TeamID).ToHashSet();
        var tabs = new List<StandingTab>();
        foreach (var league in leagues)
        {
            try
            {
                var tab = await EspnTabAsync(league.Sport, league.League, league.LeagueName, followedIds, ct).ConfigureAwait(false);
                if (tab is not null) tabs.Add(tab);
            }
            catch { }
        }

        var constructors = teams.Where(t => t.IsF1).Select(t => t.Name).ToList();
        if (constructors.Count > 0)
            tabs.AddRange(await F1TabsAsync(constructors, ct).ConfigureAwait(false));

        return tabs;
    }

    private async Task<StandingTab?> EspnTabAsync(string sport, string league, string title, HashSet<string> followed, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Espn}/{sport}/{league}/standings");
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        var response = JsonSerializer.Deserialize<ESPNStandingsResponse>(bytes, TellioJson.Default);
        if (response is null) return null;

        var tables = new List<StandingTable>();
        void Collect(ESPNStandingsResponse.Group group)
        {
            if (group.Standings?.Entries is { Count: > 0 } entries)
                tables.Add(BuildTable($"{league}-{tables.Count}", group.Name ?? title, entries, followed));
            if (group.Children is not null)
            {
                foreach (var child in group.Children) Collect(child);
            }
        }

        if (response.Children is not null)
        {
            foreach (var child in response.Children) Collect(child);
        }
        if (tables.Count == 0 && response.Standings?.Entries is { Count: > 0 } rootEntries)
            tables.Add(BuildTable(league, title, rootEntries, followed));

        if (tables.Count == 0) return null;
        tables.Sort((a, b) =>
        {
            bool fa = a.Rows.Any(r => r.IsFollowed), fb = b.Rows.Any(r => r.IsFollowed);
            return fa == fb ? 0 : (fa ? -1 : 1);
        });
        return new StandingTab($"{sport}/{league}", title, tables);
    }

    private static StandingTable BuildTable(string id, string title, List<ESPNStandingsResponse.Entry> entries, HashSet<string> followed)
    {
        var rows = entries.Select((entry, idx) =>
        {
            string? Stat(string name)
            {
                var v = entry.Stats?.FirstOrDefault(s => s.Name == name)?.DisplayValue;
                return string.IsNullOrEmpty(v) ? null : v;
            }
            int rank = int.TryParse(Stat("rank"), out int r) ? r : idx + 1;
            return new StandingRow(
                entry.Team?.Id ?? idx.ToString(),
                rank,
                entry.Team?.DisplayName ?? "—",
                entry.Team?.Logos?.FirstOrDefault()?.Href,
                null,
                Stat("gamesPlayed"),
                Stat("pointDifferential"),
                Stat("points") ?? Stat("wins") ?? "—",
                entry.Team?.Id is { } tid && followed.Contains(tid));
        }).OrderBy(r => r.Rank).ToList();

        return new StandingTable(id, title, rows);
    }

    private sealed record Envelope([property: JsonPropertyName("MRData")] JolpicaData MRData);
    private sealed record JolpicaData([property: JsonPropertyName("StandingsTable")] JolpicaData.Table StandingsTable)
    {
        public sealed record Table([property: JsonPropertyName("StandingsLists")] List<Table.ListModel> StandingsLists)
        {
            public sealed record ListModel(
                [property: JsonPropertyName("DriverStandings")] List<ListModel.DriverStanding>? DriverStandings,
                [property: JsonPropertyName("ConstructorStandings")] List<ListModel.ConstructorStanding>? ConstructorStandings)
            {
                public sealed record DriverStanding(
                    [property: JsonPropertyName("position")] string? Position,
                    [property: JsonPropertyName("points")] string Points,
                    [property: JsonPropertyName("wins")] string? Wins,
                    [property: JsonPropertyName("Driver")] DriverStanding.DriverInfo Driver,
                    [property: JsonPropertyName("Constructors")] List<DriverStanding.ConstructorName>? Constructors)
                {
                    public sealed record DriverInfo(
                        [property: JsonPropertyName("driverId")] string DriverId,
                        [property: JsonPropertyName("givenName")] string GivenName,
                        [property: JsonPropertyName("familyName")] string FamilyName);
                    public sealed record ConstructorName([property: JsonPropertyName("name")] string Name);
                }

                public sealed record ConstructorStanding(
                    [property: JsonPropertyName("position")] string? Position,
                    [property: JsonPropertyName("points")] string Points,
                    [property: JsonPropertyName("wins")] string? Wins,
                    [property: JsonPropertyName("Constructor")] ConstructorStanding.ConstructorInfo Constructor)
                {
                    public sealed record ConstructorInfo(
                        [property: JsonPropertyName("constructorId")] string ConstructorId,
                        [property: JsonPropertyName("name")] string Name);
                }
            }
        }
    }

    private static async Task<JolpicaData.Table.ListModel?> FetchF1Async(string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Jolpica + path);
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<Envelope>(bytes)?.MRData.StandingsTable.StandingsLists.FirstOrDefault();
    }

    private static async Task<List<StandingTab>> F1TabsAsync(List<string> followed, CancellationToken ct)
    {
        bool Matches(string name) =>
            followed.Any(f => f.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(f, StringComparison.OrdinalIgnoreCase));

        var tabs = new List<StandingTab>();
        try
        {
            if (await FetchF1Async("/current/driverStandings.json", ct).ConfigureAwait(false) is { DriverStandings: { } ds })
            {
                var rows = ds.Select((s, idx) => new StandingRow(
                    s.Driver.DriverId,
                    int.TryParse(s.Position, out int p) ? p : idx + 1,
                    $"{s.Driver.GivenName} {s.Driver.FamilyName}",
                    Detail: s.Constructors?.FirstOrDefault()?.Name,
                    Played: s.Wins is not null ? $"{s.Wins} wins" : null,
                    Points: s.Points,
                    IsFollowed: s.Constructors?.Any(c => Matches(c.Name)) ?? false)).ToList();
                tabs.Add(new StandingTab("f1-drivers", L10n.T("F1 Drivers"),
                    [new StandingTable("f1-drivers", L10n.T("Drivers' championship"), rows, ShowsPlayedAndDifference: false)]));
            }
        }
        catch { }

        try
        {
            if (await FetchF1Async("/current/constructorStandings.json", ct).ConfigureAwait(false) is { ConstructorStandings: { } cs })
            {
                var rows = cs.Select((s, idx) => new StandingRow(
                    s.Constructor.ConstructorId,
                    int.TryParse(s.Position, out int p) ? p : idx + 1,
                    s.Constructor.Name,
                    Played: s.Wins is not null ? $"{s.Wins} wins" : null,
                    Points: s.Points,
                    IsFollowed: Matches(s.Constructor.Name))).ToList();
                tabs.Add(new StandingTab("f1-constructors", L10n.T("F1 Constructors"),
                    [new StandingTable("f1-constructors", L10n.T("Constructors' championship"), rows, ShowsPlayedAndDifference: false)]));
            }
        }
        catch { }

        return tabs;
    }
}
