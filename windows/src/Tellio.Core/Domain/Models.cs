using System.Text.Json.Serialization;
using Tellio.Core.Infrastructure;

namespace Tellio.Core.Domain;

public enum MediaType
{
    [JsonPropertyName("movie")] Movie,
    [JsonPropertyName("tv")] Tv
}

public sealed record TMDBItem
{
    public int Id { get; init; }
    public string? Title { get; init; }
    public string? Name { get; init; }
    public string? Overview { get; init; }
    public string? PosterPath { get; init; }
    public string? BackdropPath { get; init; }
    public string? ReleaseDate { get; init; }
    public string? FirstAirDate { get; init; }
    public double? VoteAverage { get; init; }
    public List<int>? GenreIds { get; init; }
    public string? MediaType { get; set; }

    [JsonIgnore]
    public MediaType Kind => MediaType switch
    {
        "movie" => Domain.MediaType.Movie,
        "tv" => Domain.MediaType.Tv,
        _ => Title is not null ? Domain.MediaType.Movie : Domain.MediaType.Tv,
    };

    [JsonIgnore]
    public string KindWire => Kind == Domain.MediaType.Movie ? "movie" : "tv";

    [JsonIgnore]
    public string Uid => $"{KindWire}-{Id}";

    [JsonIgnore]
    public string DisplayTitle => Title ?? Name ?? L10n.T("Untitled");

    [JsonIgnore]
    public string? Year
    {
        get
        {
            var raw = ReleaseDate ?? FirstAirDate;
            return raw is { Length: >= 4 } ? raw[..4] : null;
        }
    }

    [JsonIgnore]
    public string? PosterUrl => string.IsNullOrEmpty(PosterPath) ? null : $"https://image.tmdb.org/t/p/w342{PosterPath}";

    [JsonIgnore]
    public string? BackdropUrl => string.IsNullOrEmpty(BackdropPath) ? null : $"https://image.tmdb.org/t/p/w1280{BackdropPath}";

    [JsonIgnore]
    public string? Rating => VoteAverage is > 0 ? VoteAverage.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : null;

    [JsonIgnore]
    public IReadOnlyList<string> GenreNames =>
        (GenreIds ?? [])
        .Select(id => TMDBGenres.Names.TryGetValue(id, out var g) ? L10n.T(g) : null)
        .Where(g => g is not null)
        .Cast<string>()
        .Take(2)
        .ToList();
}

public static class TMDBGenres
{
    public static readonly IReadOnlyDictionary<int, string> Names = new Dictionary<int, string>
    {
        [28] = "Action",
        [12] = "Adventure",
        [16] = "Animation",
        [35] = "Comedy",
        [80] = "Crime",
        [99] = "Documentary",
        [18] = "Drama",
        [10751] = "Family",
        [14] = "Fantasy",
        [36] = "History",
        [27] = "Horror",
        [10402] = "Music",
        [9648] = "Mystery",
        [10749] = "Romance",
        [878] = "Sci-Fi",
        [10770] = "TV Movie",
        [53] = "Thriller",
        [10752] = "War",
        [37] = "Western",
        [10759] = "Action & Adventure",
        [10762] = "Kids",
        [10763] = "News",
        [10764] = "Reality",
        [10765] = "Sci-Fi & Fantasy",
        [10766] = "Soap",
        [10767] = "Talk",
        [10768] = "War & Politics",
    };
}

public sealed record XtreamAccount
{
    public string Id { get; init; } = Guid.NewGuid().ToString();
    public string Server { get; init; } = "";
    public string Username { get; init; } = "";
    public string Password { get; init; } = "";
    public string Name { get; init; } = "";
    [JsonPropertyName("playlistURL")]
    public string PlaylistURL { get; init; } = "";
    [JsonPropertyName("guideURL")]
    public string GuideURL { get; init; } = "";

    [JsonIgnore]
    public bool IsM3U => !string.IsNullOrWhiteSpace(PlaylistURL);

    [JsonIgnore]
    public bool IsConfigured => IsM3U || (!string.IsNullOrEmpty(Server) && !string.IsNullOrEmpty(Username) && !string.IsNullOrEmpty(Password));

    [JsonIgnore]
    public string NormalizedServer
    {
        get
        {
            var s = Server.Trim();
            if (!s.StartsWith("http", StringComparison.OrdinalIgnoreCase)) s = "http://" + s;
            return s.TrimEnd('/');
        }
    }

    [JsonIgnore]
    public string Host
    {
        get
        {
            var raw = IsM3U ? PlaylistURL.Trim() : NormalizedServer;
            return Uri.TryCreate(raw, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)
                ? uri.Host
                : (IsM3U ? PlaylistURL : Server);
        }
    }

    [JsonIgnore]
    public string CacheKey => IsM3U ? $"m3u|{PlaylistURL}" : $"{NormalizedServer}|{Username}";

    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            var trimmed = Name.Trim();
            return string.IsNullOrEmpty(trimmed) ? Host : trimmed;
        }
    }
}

public enum AddonUse
{
    [JsonPropertyName("movies")] Movies,
    [JsonPropertyName("series")] Series,
    [JsonPropertyName("live")] Live
}

public sealed record AddonEntry
{
    [JsonPropertyName("manifestURL")]
    public string ManifestURL { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public HashSet<AddonUse>? ChosenUses { get; init; }
    public HashSet<AddonUse>? DetectedUses { get; init; }

    [JsonIgnore]
    public string Id => ManifestURL;

    [JsonIgnore]
    public HashSet<AddonUse> Uses => ChosenUses ?? DetectedUses ?? [AddonUse.Movies, AddonUse.Series, AddonUse.Live];

    public bool IsUsed(AddonUse use) => Enabled && Uses.Contains(use);

    public static string UseLabel(AddonUse use) => use switch
    {
        AddonUse.Movies => L10n.T("Movies"),
        AddonUse.Series => L10n.T("Series"),
        AddonUse.Live => L10n.T("Sports & live TV"),
        _ => use.ToString()
    };
}

public sealed record FavouriteTeam
{
    public string Sport { get; init; } = "";
    public string League { get; init; } = "";
    public string LeagueName { get; init; } = "";
    [JsonPropertyName("teamID")]
    public string TeamID { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Logo { get; init; }
    public string? Color { get; init; }

    [JsonIgnore]
    public string Id => $"{Sport}/{League}/{TeamID}";

    [JsonIgnore]
    public bool IsF1 => Sport == "f1";
}

public sealed record FavouriteCompetition
{
    public string Sport { get; init; } = "";
    public string League { get; init; } = "";
    public string Name { get; init; } = "";

    [JsonIgnore]
    public string Id => $"{Sport}/{League}";
}

public sealed record SportLeague(string Sport, string Slug, string Name)
{
    public string Id => $"{Sport}/{Slug}";
}

public sealed record FixtureScore(
    FixtureScore.PhaseKind Phase,
    string Home,
    string Away,
    string Clock,
    string? Period = null)
{
    public enum PhaseKind { Live, HalfTime, Finished }
    public string Line => $"{Home} – {Away}";
}

public sealed record Fixture
{
    public sealed record Side
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public string? Logo { get; init; }
        public string? Color { get; init; }
        public List<string> Aliases { get; init; } = [];
        public string? Code { get; init; }
    }

    public sealed record Session(string Name, DateTimeOffset Date);

    public string Id { get; init; } = "";
    public DateTimeOffset Date { get; init; }
    public string Competition { get; init; } = "";
    public string Title { get; init; } = "";
    public Side? Home { get; init; }
    public Side? Away { get; init; }
    public string? Subtitle { get; init; }
    public List<string> Broadcasts { get; init; } = [];
    public List<Session> Sessions { get; init; } = [];
    public List<string> Keywords { get; init; } = [];
    public List<string> Followed { get; set; } = [];
    [JsonIgnore]
    public FixtureScore? Score { get; set; }
    [JsonPropertyName("eventID")]
    public string? EventID { get; init; }
    public string? ScoreboardPath { get; init; }
    public DateTimeOffset? EndDate { get; set; }

    [JsonIgnore]
    public bool IsRace => Sessions.Count > 0;

    [JsonIgnore]
    public DateTimeOffset LastsUntil => EndDate.HasValue && EndDate.Value > Date ? EndDate.Value : Date;

    [JsonIgnore]
    public DateTimeOffset GuideTime
    {
        get
        {
            var soon = DateTimeOffset.UtcNow.AddHours(-2);
            return Sessions.FirstOrDefault(s => s.Date > soon)?.Date ?? Date;
        }
    }
}

public enum ChannelQuality
{
    [JsonPropertyName("uhd")] Uhd,
    [JsonPropertyName("fhd")] Fhd,
    [JsonPropertyName("hd")] Hd,
    [JsonPropertyName("sd")] Sd
}

public static class ChannelQualityExtensions
{
    public static string Label(this ChannelQuality q) => q switch
    {
        ChannelQuality.Uhd => "4K",
        ChannelQuality.Fhd => "FHD",
        ChannelQuality.Hd => "HD",
        ChannelQuality.Sd => "SD",
        _ => "SD"
    };

    public static string WireValue(this ChannelQuality q) => q switch
    {
        ChannelQuality.Uhd => "uhd",
        ChannelQuality.Fhd => "fhd",
        ChannelQuality.Hd => "hd",
        ChannelQuality.Sd => "sd",
        _ => "sd"
    };
}

public sealed record XtreamCategory(string Id, string Name);

public sealed record XtreamChannel
{
    public long Id { get; init; }
    public int? Number { get; init; }
    public string Name { get; set; } = "";
    public string? Icon { get; init; }
    public string? CategoryID { get; init; }
    public string? EpgChannelID { get; init; }

    public string? OriginalName { get; set; }
    public ChannelQuality? Quality { get; set; }
    public string? FolderGroupID { get; set; }
    public string? FolderName { get; set; }
    public string? GuideKey { get; set; }

    public string ProviderName => OriginalName ?? Name;
}

public sealed record XtreamEPGEntry(string Title, string Description, DateTimeOffset? Start, DateTimeOffset? End);

public sealed record XtreamVOD(int Id, string Name, string? Icon, string FileExtension, int Added);

public sealed record XtreamSeries(int Id, string Name, string? Cover, string? Plot, int LastModified);

public sealed record XtreamEpisode(string Id, int Season, int Number, string Title, string FileExtension, string? Plot, string? Image);
