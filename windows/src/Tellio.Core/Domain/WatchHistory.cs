using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;
using Tellio.Core.Storage;

namespace Tellio.Core.Domain;

public sealed record WatchContext
{
    public TMDBItem Item { get; init; } = new();
    [JsonPropertyName("imdbID")]
    public string ImdbID { get; init; } = "";
    public int? Season { get; init; }
    public int? Episode { get; init; }
    public string? EpisodeName { get; init; }

    [JsonIgnore]
    public string Key => WatchHistory.MakeKey(Item, Season, Episode);

    [JsonIgnore]
    public string StremioType => Item.Kind == MediaType.Movie ? "movie" : "series";

    [JsonIgnore]
    public string StremioID => Season.HasValue && Episode.HasValue ? $"{ImdbID}:{Season}:{Episode}" : ImdbID;
}

public sealed record WatchEntry
{
    public WatchContext Context { get; init; } = new();
    public double Position { get; set; }
    public double Duration { get; set; }
    public DateTimeOffset Updated { get; set; }
    public bool Watched { get; set; }

    [JsonIgnore]
    public string Id => Context.Key;
    [JsonIgnore]
    public TMDBItem Item => Context.Item;
    [JsonIgnore]
    public double Remaining => Math.Max(Duration - Position, 0);
    [JsonIgnore]
    public double Fraction => Duration > 0 ? Math.Min(Position / Duration, 1) : 0;
    [JsonIgnore]
    public bool IsResumable => Position >= WatchHistory.MinimumProgress && Fraction < WatchHistory.WatchedFraction;

    [JsonIgnore]
    public string TimeLeftLabel
    {
        get
        {
            int minutes = Math.Max((int)Math.Round(Remaining / 60), 1);
            return minutes >= 60
                ? L10n.Format("{0} h {1} min left", minutes / 60, minutes % 60)
                : L10n.Format("{0} min left", minutes);
        }
    }

    [JsonIgnore]
    public string? EpisodeLabel =>
        Context.Season.HasValue && Context.Episode.HasValue
            ? $"S{Context.Season} · E{Context.Episode}"
            : null;
}

public sealed class WatchHistory : INotifyPropertyChanged
{
    public static WatchHistory Shared { get; } = new();

    public const double MinimumProgress = 120;
    public const double WatchedFraction = 0.9;
    private const int MaxEntries = 600;

    private const string EntriesKey = "watchHistory.entries";
    private const string SeriesKey = "watchHistory.series";
    private const string DismissedKey = "watchHistory.dismissedNextUp";
    private const string ExternalKey = "watchHistory.externalWatched";

    public event PropertyChangedEventHandler? PropertyChanged;

    public Dictionary<string, WatchEntry> Entries { get; private set; } = new();
    public HashSet<string> WatchedSeries { get; private set; } = [];
    public HashSet<string> ExternalWatched { get; private set; } = [];
    public HashSet<string> DismissedNextUp { get; private set; } = [];

    private WatchHistory()
    {
        Load();
    }

    private void Load()
    {
        var entriesBytes = TellioStore.State.GetBytes(EntriesKey);
        if (entriesBytes is not null)
        {
            try
            {
                var list = JsonSerializer.Deserialize<List<WatchEntry>>(entriesBytes, TellioJson.Default) ?? [];
                foreach (var entry in list)
                {
                    if (!Entries.TryGetValue(entry.Id, out var existing) || entry.Updated > existing.Updated)
                        Entries[entry.Id] = entry;
                }
            }
            catch { }
        }
        WatchedSeries = LoadSet(SeriesKey);
        DismissedNextUp = LoadSet(DismissedKey);
        ExternalWatched = LoadSet(ExternalKey);
    }

    private static HashSet<string> LoadSet(string key)
    {
        var bytes = TellioStore.State.GetBytes(key);
        if (bytes is null) return [];
        try
        {
            return JsonSerializer.Deserialize<HashSet<string>>(bytes, TellioJson.Default) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static string MakeKey(TMDBItem item, int? season, int? episode) =>
        season.HasValue && episode.HasValue ? $"{item.Uid}:{season}:{episode}" : item.Uid;

    public WatchEntry? GetEntry(WatchContext context) => Entries.GetValueOrDefault(context.Key);

    public WatchEntry? GetEntry(TMDBItem item, int? season = null, int? episode = null) =>
        Entries.GetValueOrDefault(MakeKey(item, season, episode));

    public bool IsWatched(TMDBItem item)
    {
        if (item.Kind == MediaType.Movie)
        {
            if (GetEntry(item) is { } entry) return entry.Watched;
            return ExternalWatched.Contains(item.Uid);
        }
        return WatchedSeries.Contains(item.Uid);
    }

    public bool IsWatched(TMDBItem item, int season, int episode)
    {
        if (GetEntry(item, season, episode) is { } entry) return entry.Watched;
        return ExternalWatched.Contains(MakeKey(item, season, episode));
    }

    public WatchEntry? LatestEpisode(TMDBItem item) =>
        Entries.Values
            .Where(e => e.Item.Uid == item.Uid && e.Context.Season.HasValue)
            .OrderByDescending(e => e.Updated)
            .FirstOrDefault();

    public IReadOnlyList<WatchEntry> LatestPerTitle
    {
        get
        {
            var latest = new Dictionary<string, WatchEntry>();
            foreach (var entry in Entries.Values)
            {
                if (!latest.TryGetValue(entry.Item.Uid, out var existing) || entry.Updated > existing.Updated)
                    latest[entry.Item.Uid] = entry;
            }
            return latest.Values.OrderByDescending(e => e.Updated).ToList();
        }
    }

    public void Record(WatchContext context, double position, double duration)
    {
        if (duration <= 0 || !double.IsFinite(position) || !double.IsFinite(duration)) return;

        if (!Entries.TryGetValue(context.Key, out var entry))
        {
            entry = new WatchEntry { Context = context, Position = 0, Duration = duration, Updated = DateTimeOffset.UtcNow, Watched = false };
        }

        if (position / duration >= WatchedFraction)
        {
            if (!entry.Watched || entry.Position > 0) TraktSync.Shared.PlaybackFinished(context);
            entry.Watched = true;
            entry.Position = 0;
        }
        else if (position >= MinimumProgress)
        {
            entry.Position = position;
        }
        else if (!Entries.ContainsKey(context.Key))
        {
            return;
        }

        entry = entry with { Context = context, Duration = duration, Updated = DateTimeOffset.UtcNow };
        Entries[context.Key] = entry;
        DismissedNextUp.Remove(context.Item.Uid);
        Save();
    }

    public void SetWatched(bool watched, WatchContext context)
    {
        TraktSync.Shared.HistoryChanged([context], watched);
        var entry = Entries.TryGetValue(context.Key, out var existing)
            ? existing with { Watched = watched, Position = 0, Updated = DateTimeOffset.UtcNow }
            : new WatchEntry { Context = context, Position = 0, Duration = 0, Updated = DateTimeOffset.UtcNow, Watched = watched };
        Entries[context.Key] = entry;
        Save();
    }

    public void SetWatched(bool watched, TMDBItem item, string imdbId, IReadOnlyList<TVEpisode> episodes)
    {
        var contexts = episodes.Select(e => new WatchContext
        {
            Item = item,
            ImdbID = imdbId,
            Season = e.SeasonNumber,
            Episode = e.EpisodeNumber,
            EpisodeName = e.Name
        }).ToList();

        TraktSync.Shared.HistoryChanged(contexts, watched);
        foreach (var ctx in contexts)
        {
            var entry = Entries.TryGetValue(ctx.Key, out var existing)
                ? existing with { Watched = watched, Position = 0 }
                : new WatchEntry { Context = ctx, Position = 0, Duration = 0, Updated = DateTimeOffset.UtcNow, Watched = watched };
            Entries[ctx.Key] = entry;
        }
        Save();
    }

    public void SetSeriesWatched(bool watched, TMDBItem item)
    {
        TraktSync.Shared.SeriesChanged(item, watched);
        if (watched) WatchedSeries.Add(item.Uid);
        else WatchedSeries.Remove(item.Uid);
        Save();
    }

    public sealed record Snapshot
    {
        public List<WatchEntry> Entries { get; init; } = [];
        public List<string> WatchedSeries { get; init; } = [];
        public List<string> DismissedNextUp { get; init; } = [];
    }

    public Snapshot CreateSnapshot() => new()
    {
        Entries = Entries.Values.ToList(),
        WatchedSeries = WatchedSeries.ToList(),
        DismissedNextUp = DismissedNextUp.ToList()
    };

    public void Restore(Snapshot snapshot)
    {
        var next = new Dictionary<string, WatchEntry>();
        foreach (var entry in snapshot.Entries)
        {
            if (!next.TryGetValue(entry.Id, out var existing) || entry.Updated > existing.Updated)
                next[entry.Id] = entry;
        }
        Entries = next;
        WatchedSeries = [.. snapshot.WatchedSeries];
        DismissedNextUp = [.. snapshot.DismissedNextUp];
        Save();
    }

    public void SetExternalWatched(HashSet<string> keys)
    {
        ExternalWatched = keys;
        Save();
    }

    public void MergeRemote(WatchContext context, double position, double duration, DateTimeOffset updated)
    {
        if (duration <= 0 || position < MinimumProgress || position / duration >= WatchedFraction) return;
        if (Entries.TryGetValue(context.Key, out var existing) && existing.Updated >= updated) return;
        Entries[context.Key] = new WatchEntry
        {
            Context = context,
            Position = position,
            Duration = duration,
            Updated = updated,
            Watched = false
        };
        Save();
    }

    public void Remove(TMDBItem item)
    {
        Entries = Entries
            .Where(kv => kv.Value.Item.Uid != item.Uid || kv.Value.Watched)
            .ToDictionary(kv => kv.Key, kv => kv.Value.Item.Uid == item.Uid ? kv.Value with { Position = 0 } : kv.Value);
        DismissedNextUp.Add(item.Uid);
        Save();
    }

    private void Save()
    {
        if (Entries.Count > MaxEntries)
        {
            Entries = Entries.Values
                .OrderByDescending(e => e.Updated)
                .Take(MaxEntries)
                .ToDictionary(e => e.Id, e => e);
        }
        TellioStore.State.SetBytes(EntriesKey, JsonSerializer.SerializeToUtf8Bytes(Entries.Values.ToList(), TellioJson.Default));
        TellioStore.State.SetBytes(SeriesKey, JsonSerializer.SerializeToUtf8Bytes(WatchedSeries.ToList(), TellioJson.Default));
        TellioStore.State.SetBytes(DismissedKey, JsonSerializer.SerializeToUtf8Bytes(DismissedNextUp.ToList(), TellioJson.Default));
        TellioStore.State.SetBytes(ExternalKey, JsonSerializer.SerializeToUtf8Bytes(ExternalWatched.ToList(), TellioJson.Default));
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Entries)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WatchedSeries)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExternalWatched)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LatestPerTitle)));
    }
}
