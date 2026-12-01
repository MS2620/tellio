using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;

namespace Tellio.App.Models;

public sealed record LiveContext(IReadOnlyList<XtreamChannel> Channels, int Index)
{
    public XtreamChannel Channel => Channels[Index];
}

public sealed record PlaybackRequest
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Uri Url { get; init; }
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public string? Overview { get; init; }
    public string? ArtworkUrl { get; init; }
    public string? SourceName { get; init; }
    public bool IsLive { get; init; }
    public Dictionary<string, string> HttpHeaders { get; init; } = [];
    public LiveContext? Live { get; init; }
    public WatchContext? Watch { get; init; }
    /// <summary>Open in the full player even when live channels are set to use the mini player.</summary>
    public bool FullPlayer { get; init; }

    public static PlaybackRequest LiveChannel(XtreamChannel channel, IReadOnlyList<XtreamChannel> list, string? groupName, AppSettings settings)
    {
        var client = settings.XtreamClient;
        var url = client.LiveUrl(channel, settings.Prefs.LiveFormat) ?? new Uri("about:blank");
        int idx = -1;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Id == channel.Id) { idx = i; break; }
        }
        var channels = idx >= 0 ? list : [channel];
        if (idx < 0) idx = 0;

        return new PlaybackRequest
        {
            Url = url,
            Title = channel.Name,
            ArtworkUrl = channel.Icon,
            SourceName = groupName,
            IsLive = true,
            HttpHeaders = client.RequestHeaders,
            Live = new LiveContext(channels, idx)
        };
    }
}

public sealed record StreamTarget
{
    public required string Type { get; init; }
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Subtitle { get; init; }
    public string? Overview { get; init; }
    public string? Kicker { get; init; }
    public string? Detail { get; init; }
    public string? PosterUrl { get; init; }
    public string? BackdropUrl { get; init; }
    public WatchContext? Watch { get; init; }

    public static StreamTarget Episode(TMDBItem item, string imdbId, int season, int episode, string? name, string? overview) => new()
    {
        Type = "series",
        Id = $"{imdbId}:{season}:{episode}",
        Title = item.DisplayTitle,
        Subtitle = $"S{season}E{episode} · {name ?? L10n.Format("Episode {0}", episode)}",
        Overview = overview,
        Kicker = L10n.Format("SEASON {0} · EPISODE {1}", season, episode),
        Detail = name,
        PosterUrl = item.PosterUrl,
        BackdropUrl = item.BackdropUrl,
        Watch = new WatchContext
        {
            Item = item,
            ImdbID = imdbId,
            Season = season,
            Episode = episode,
            EpisodeName = name
        }
    };

    public static StreamTarget Movie(TMDBItem item, string imdbId) => new()
    {
        Type = "movie",
        Id = imdbId,
        Title = item.DisplayTitle,
        Subtitle = item.Year,
        Overview = item.Overview,
        Kicker = L10n.T("MOVIE"),
        Detail = item.Year,
        PosterUrl = item.PosterUrl,
        BackdropUrl = item.BackdropUrl,
        Watch = new WatchContext { Item = item, ImdbID = imdbId }
    };
}
