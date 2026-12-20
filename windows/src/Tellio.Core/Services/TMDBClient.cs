using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;

namespace Tellio.Core.Services;

public sealed record TMDBPage<T>(List<T> Results);

public sealed record TMDBExternalIDs(string? ImdbId);

public sealed record TVDetails(List<TVSeasonSummary> Seasons);

public sealed record TVSeasonSummary(int Id, int SeasonNumber, string? Name, int? EpisodeCount);

public sealed record TVSeason(List<TVEpisode> Episodes);

public sealed record TVEpisode(
    int Id,
    int EpisodeNumber,
    int SeasonNumber,
    string? Name,
    string? Overview,
    string? StillPath,
    int? Runtime,
    string? AirDate)
{
    [JsonIgnore]
    public string? StillUrl => string.IsNullOrEmpty(StillPath) ? null : $"https://image.tmdb.org/t/p/w500{StillPath}";
}

public sealed record TMDBDetails(
    List<TMDBDetails.Genre>? Genres,
    int? Runtime,
    List<int>? EpisodeRunTime,
    int? NumberOfSeasons,
    string? Tagline,
    List<TVSeasonSummary>? Seasons,
    TMDBExternalIDs? ExternalIds,
    TMDBDetails.CreditsBlock? Credits,
    TMDBPage<TMDBItem>? Recommendations,
    TVEpisode? NextEpisodeToAir,
    TVEpisode? LastEpisodeToAir,
    string? Status)
{
    public sealed record Genre(int Id, string Name);
    public sealed record CastMember(string Name);
    public sealed record CreditsBlock(List<CastMember> Cast);
}

public sealed class TMDBClient(string token, string language = "", string region = "")
{
    public string Token { get; } = token;
    public string Language { get; } = language;
    public string Region { get; } = region;

    private async Task<T> GetAsync<T>(string path, Dictionary<string, string>? query = null, CancellationToken ct = default)
    {
        var q = query is null ? new Dictionary<string, string>() : new Dictionary<string, string>(query);
        if (!string.IsNullOrEmpty(Language) && !q.ContainsKey("language")) q["language"] = Language;
        if (!string.IsNullOrEmpty(Region) && !q.ContainsKey("region")) q["region"] = Region;

        var url = $"https://api.themoviedb.org/3/{path}";
        if (q.Count > 0)
        {
            var qs = string.Join("&", q.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
            url += "?" + qs;
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, ct: ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(bytes, TellioJson.SnakeCase)
            ?? throw new JsonException($"Failed to decode TMDB response for {path}");
    }

    private sealed record AuthReply(bool? Success);

    public async Task<bool> ValidateAsync(CancellationToken ct = default)
    {
        var reply = await GetAsync<AuthReply>("authentication", ct: ct).ConfigureAwait(false);
        return reply.Success ?? false;
    }

    public async Task<List<TMDBItem>> TrendingAsync(MediaType type, CancellationToken ct = default)
    {
        var kind = type == MediaType.Movie ? "movie" : "tv";
        var page = await GetAsync<TMDBPage<TMDBItem>>($"trending/{kind}/week", ct: ct).ConfigureAwait(false);
        return page.Results.Select(i => i with { MediaType = kind }).ToList();
    }

    public async Task<List<TMDBItem>> TrendingAllAsync(CancellationToken ct = default)
    {
        var page = await GetAsync<TMDBPage<TMDBItem>>("trending/all/week", ct: ct).ConfigureAwait(false);
        return page.Results.Where(i => i.MediaType is "movie" or "tv").ToList();
    }

    public async Task<List<TMDBItem>> PopularAsync(MediaType type, CancellationToken ct = default)
    {
        var kind = type == MediaType.Movie ? "movie" : "tv";
        var page = await GetAsync<TMDBPage<TMDBItem>>($"{kind}/popular", ct: ct).ConfigureAwait(false);
        return page.Results.Select(i => i with { MediaType = kind }).ToList();
    }

    public async Task<List<TMDBItem>> ListAsync(string path, MediaType type, Dictionary<string, string>? query = null, CancellationToken ct = default)
    {
        var kind = type == MediaType.Movie ? "movie" : "tv";
        var page = await GetAsync<TMDBPage<TMDBItem>>(path, query, ct).ConfigureAwait(false);
        return page.Results.Select(i => i with { MediaType = kind }).ToList();
    }

    public Task<List<TMDBItem>> DiscoverAsync(MediaType type, int genre, CancellationToken ct = default) =>
        DiscoverAsync(type, [genre], ct);

    // TMDB's Kids genre is TV-only. For films, require both Family and Animation.
    public Task<List<TMDBItem>> ChildrenAsync(MediaType type, CancellationToken ct = default) =>
        DiscoverAsync(type, type == MediaType.Movie ? [10751, 16] : [10762], ct);

    private Task<List<TMDBItem>> DiscoverAsync(MediaType type, int[] genres, CancellationToken ct)
    {
        var kind = type == MediaType.Movie ? "movie" : "tv";
        return ListAsync($"discover/{kind}", type, new Dictionary<string, string>
        {
            ["with_genres"] = string.Join(",", genres),
            ["sort_by"] = "popularity.desc",
            ["include_adult"] = "false",
        }, ct);
    }

    public async Task<List<TMDBItem>> SearchAsync(string query, CancellationToken ct = default)
    {
        var page = await GetAsync<TMDBPage<TMDBItem>>("search/multi", new Dictionary<string, string> { ["query"] = query }, ct).ConfigureAwait(false);
        return page.Results.Where(i => i.MediaType is "movie" or "tv").ToList();
    }

    public Task<TMDBDetails> DetailsAsync(TMDBItem item, CancellationToken ct = default) =>
        GetAsync<TMDBDetails>($"{item.KindWire}/{item.Id}",
            new Dictionary<string, string> { ["append_to_response"] = "external_ids,credits,recommendations" }, ct);

    public Task<TMDBDetails> TvDetailsAsync(int id, CancellationToken ct = default) =>
        GetAsync<TMDBDetails>($"tv/{id}", ct: ct);

    public async Task<string?> ImdbIdAsync(TMDBItem item, CancellationToken ct = default)
    {
        var ids = await GetAsync<TMDBExternalIDs>($"{item.KindWire}/{item.Id}/external_ids", ct: ct).ConfigureAwait(false);
        return ids.ImdbId;
    }

    public async Task<List<TVSeasonSummary>> SeasonsAsync(int tvId, CancellationToken ct = default)
    {
        var details = await GetAsync<TVDetails>($"tv/{tvId}", ct: ct).ConfigureAwait(false);
        return details.Seasons.Where(s => s.SeasonNumber > 0).ToList();
    }

    public async Task<TMDBItem> ItemAsync(MediaType kind, int id, CancellationToken ct = default)
    {
        var wire = kind == MediaType.Movie ? "movie" : "tv";
        var item = await GetAsync<TMDBItem>($"{wire}/{id}", ct: ct).ConfigureAwait(false);
        return item with { MediaType = wire };
    }

    public async Task<List<TVEpisode>> EpisodesAsync(int tvId, int season, CancellationToken ct = default)
    {
        var s = await GetAsync<TVSeason>($"tv/{tvId}/season/{season}", ct: ct).ConfigureAwait(false);
        return s.Episodes;
    }
}
