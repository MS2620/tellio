using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Tellio.Core.Infrastructure;
using Tellio.Core.Storage;

namespace Tellio.Core.Domain;

public enum LiveStreamFormat { [JsonPropertyName("hls")] Hls, [JsonPropertyName("ts")] Ts }
public enum ChannelSwitching { [JsonPropertyName("fast")] Fast, [JsonPropertyName("stable")] Stable }
public enum ChannelSort { [JsonPropertyName("server")] Server, [JsonPropertyName("number")] Number, [JsonPropertyName("name")] Name }
public enum MaxResolution { [JsonPropertyName("any")] Any, [JsonPropertyName("uhd")] Uhd, [JsonPropertyName("fhd")] Fhd, [JsonPropertyName("hd")] Hd }
public enum StreamSort { [JsonPropertyName("addon")] Addon, [JsonPropertyName("quality")] Quality }
public enum SubtitleSize { [JsonPropertyName("small")] Small, [JsonPropertyName("medium")] Medium, [JsonPropertyName("large")] Large }
public enum LiveLayout { [JsonPropertyName("guide")] Guide, [JsonPropertyName("list")] List }
public enum TopShelfExtra { [JsonPropertyName("upcoming")] Upcoming, [JsonPropertyName("myList")] MyList }
public enum BackgroundStyle { [JsonPropertyName("frosted")] Frosted, [JsonPropertyName("dark")] Dark, [JsonPropertyName("ocean")] Ocean, [JsonPropertyName("sunset")] Sunset, [JsonPropertyName("forest")] Forest, [JsonPropertyName("aurora")] Aurora, [JsonPropertyName("rose")] Rose, [JsonPropertyName("black")] Black }
public enum UiModePreference { [JsonPropertyName("desktop")] Desktop, [JsonPropertyName("tenFoot")] TenFoot }

public enum HomeRow
{
    MyList,
    Trending,
    Channels,
    Teams,
    PopularMovies,
    PopularSeries,
    Cinemas,
    AiringToday,
    TopRated
}

public static class OptionLabels
{
    public static string Label(this LiveStreamFormat f) => f == LiveStreamFormat.Hls ? "HLS (.m3u8)" : "MPEG-TS (.ts)";
    public static string FileExtension(this LiveStreamFormat f) => f == LiveStreamFormat.Hls ? "m3u8" : "ts";

    public static string Label(this ChannelSwitching c) => c == ChannelSwitching.Fast
        ? L10n.T("Fast (quicker zapping)")
        : L10n.T("Stable (bigger buffer)");

    public static string Label(this ChannelSort s) => s switch
    {
        ChannelSort.Server => L10n.T("Provider order"),
        ChannelSort.Number => L10n.T("Channel number"),
        ChannelSort.Name => L10n.T("Name (A–Z)"),
        _ => s.ToString()
    };

    public static string Label(this MaxResolution r) => r switch
    {
        MaxResolution.Any => L10n.T("No limit"),
        MaxResolution.Uhd => "4K",
        MaxResolution.Fhd => "1080p",
        MaxResolution.Hd => "720p",
        _ => r.ToString()
    };

    public static int MaxLines(this MaxResolution r) => r switch
    {
        MaxResolution.Any => int.MaxValue,
        MaxResolution.Uhd => 2160,
        MaxResolution.Fhd => 1080,
        MaxResolution.Hd => 720,
        _ => int.MaxValue
    };

    public static string Label(this StreamSort s) => s == StreamSort.Addon
        ? L10n.T("Addon order")
        : L10n.T("Best quality first");

    public static string Label(this SubtitleSize s) => s switch
    {
        SubtitleSize.Small => L10n.T("Small"),
        SubtitleSize.Medium => L10n.T("Medium"),
        SubtitleSize.Large => L10n.T("Large"),
        _ => s.ToString()
    };

    public static double FontPoints(this SubtitleSize s) => s switch
    {
        SubtitleSize.Small => 34,
        SubtitleSize.Medium => 44,
        SubtitleSize.Large => 56,
        _ => 44
    };

    public static string Label(this LiveLayout l) => l == LiveLayout.Guide ? L10n.T("Guide") : L10n.T("List");

    public static string Label(this BackgroundStyle b) => b switch
    {
        BackgroundStyle.Frosted => L10n.T("Frosted"),
        BackgroundStyle.Dark => L10n.T("Dark"),
        BackgroundStyle.Ocean => L10n.T("Ocean"),
        BackgroundStyle.Sunset => L10n.T("Sunset"),
        BackgroundStyle.Forest => L10n.T("Forest"),
        BackgroundStyle.Aurora => L10n.T("Aurora"),
        BackgroundStyle.Rose => L10n.T("Rosé"),
        BackgroundStyle.Black => L10n.T("Black"),
        _ => b.ToString()
    };

    public static string WireValue(this HomeRow row) => row switch
    {
        HomeRow.MyList => "myList",
        HomeRow.Trending => "trending",
        HomeRow.Channels => "channels",
        HomeRow.Teams => "teams",
        HomeRow.PopularMovies => "popularMovies",
        HomeRow.PopularSeries => "popularSeries",
        HomeRow.Cinemas => "cinemas",
        HomeRow.AiringToday => "airingToday",
        HomeRow.TopRated => "topRated",
        _ => "myList"
    };

    public static HomeRow? ParseHomeRow(string raw) => raw switch
    {
        "myList" => HomeRow.MyList,
        "trending" => HomeRow.Trending,
        "channels" => HomeRow.Channels,
        "teams" => HomeRow.Teams,
        "popularMovies" => HomeRow.PopularMovies,
        "popularSeries" => HomeRow.PopularSeries,
        "cinemas" => HomeRow.Cinemas,
        "airingToday" => HomeRow.AiringToday,
        "topRated" => HomeRow.TopRated,
        _ => null
    };

    public static string Title(this HomeRow row) => row switch
    {
        HomeRow.MyList => L10n.T("My List"),
        HomeRow.Trending => L10n.T("Trending Now"),
        HomeRow.Channels => L10n.T("Favourite Channels"),
        HomeRow.Teams => L10n.T("My Teams"),
        HomeRow.PopularMovies => L10n.T("Popular Movies"),
        HomeRow.PopularSeries => L10n.T("Popular Series"),
        HomeRow.Cinemas => L10n.T("New in Cinemas"),
        HomeRow.AiringToday => L10n.T("Airing Today"),
        HomeRow.TopRated => L10n.T("Top Rated Movies"),
        _ => row.ToString()
    };
}

public sealed record ChannelFolder
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    [JsonPropertyName("channelIDs")]
    public List<long> ChannelIDs { get; init; } = [];
}

public sealed record LiveAccountState
{
    [JsonPropertyName("favouriteChannelIDs")]
    public HashSet<long> FavouriteChannelIDs { get; init; } = [];
    [JsonPropertyName("recentChannelIDs")]
    public List<long> RecentChannelIDs { get; init; } = [];
    [JsonPropertyName("lastCategoryID")]
    public string? LastCategoryID { get; init; }
    [JsonPropertyName("hiddenChannelIDs")]
    public HashSet<long> HiddenChannelIDs { get; init; } = [];
    [JsonPropertyName("hiddenCategoryIDs")]
    public HashSet<string> HiddenCategoryIDs { get; init; } = [];
    [JsonPropertyName("lockedCategoryIDs")]
    public HashSet<string> LockedCategoryIDs { get; init; } = [];
    public List<ChannelFolder> Folders { get; init; } = [];
    [JsonPropertyName("qualitySortCategoryIDs")]
    public HashSet<string> QualitySortCategoryIDs { get; init; } = [];
    public Dictionary<long, string> ChannelNames { get; init; } = [];
}

public sealed record Preferences
{
    private const string StorageKey = "preferences.v1";

    // Content
    public string CatalogueLanguage { get; set; } = "";
    public string TmdbRegion { get; set; } = "GB";

    // Playback
    public string AudioLanguage { get; set; } = "en";
    public bool AutoSubtitles { get; set; } = false;
    public string SubtitleLanguage { get; set; } = "en";
    public SubtitleSize SubtitleSize { get; set; } = SubtitleSize.Medium;
    public int SeekBackSeconds { get; set; } = 10;
    public int SeekForwardSeconds { get; set; } = 30;
    public bool MatchContent { get; set; } = true;
    public bool UpscaleLowResolution { get; set; } = false;
    public bool DialogueBoost { get; set; } = false;
    public bool NightMode { get; set; } = false;

    // Streams
    public MaxResolution MaxResolution { get; set; } = MaxResolution.Any;
    public StreamSort StreamSort { get; set; } = StreamSort.Quality;
    public bool AutoPlayFirstStream { get; set; } = false;

    // My List
    public List<TMDBItem> MyList { get; set; } = [];

    // Sports
    public List<FavouriteTeam> FavouriteTeams { get; set; } = [];
    public List<FavouriteCompetition> FavouriteCompetitions { get; set; } = [];
    public int SportsDaysAhead { get; set; } = 14;
    public bool RemindTeamMatches { get; set; } = false;

    // Reminders
    public int ReminderLeadMinutes { get; set; } = 0;

    // Calendar
    public int CalendarEpisodesPerSeries { get; set; } = 2;
    public int CalendarDaysAhead { get; set; } = 90;

    // Home screen
    public List<string> HomeRows { get; set; } = Enum.GetValues<HomeRow>().Select(r => r.WireValue()).ToList();
    public HashSet<string> HiddenHomeRows { get; set; } = [];
    public TopShelfExtra TopShelfExtra { get; set; } = TopShelfExtra.Upcoming;

    // Appearance
    public BackgroundStyle BackgroundStyle { get; set; } = BackgroundStyle.Frosted;

    // Search
    public List<string> RecentSearches { get; set; } = [];

    // Live TV
    public LiveStreamFormat LiveFormat { get; set; } = LiveStreamFormat.Hls;
    public ChannelSwitching ChannelSwitching { get; set; } = ChannelSwitching.Fast;
    public int TimeshiftMinutes { get; set; } = 0;
    public bool MatchContentLive { get; set; } = false;
    [JsonPropertyName("showEPG")]
    public bool ShowEPG { get; set; } = true;
    public ChannelSort ChannelSort { get; set; } = ChannelSort.Server;
    public bool FavouritesFirst { get; set; } = true;
    public bool RememberLastCategory { get; set; } = true;
    [JsonPropertyName("iptvUserAgent")]
    public string IptvUserAgent { get; set; } = "";
    [JsonPropertyName("hiddenCategoryIDs")]
    public HashSet<string> HiddenCategoryIDs { get; set; } = [];

    // Parental controls
    public bool ParentalControlsOn { get; set; } = false;
    [JsonPropertyName("lockedCategoryIDs")]
    public HashSet<string> LockedCategoryIDs { get; set; } = [];
    [JsonPropertyName("lockedAddonIDs")]
    public HashSet<string> LockedAddonIDs { get; set; } = [];
    public bool HideLockedGroups { get; set; } = false;
    public int UnlockMinutes { get; set; } = 15;

    // Trakt
    public bool TraktProgress { get; set; } = true;
    public bool TraktHistory { get; set; } = true;
    public bool TraktWatchlist { get; set; } = true;
    public bool TraktScrobble { get; set; } = true;

    [JsonPropertyName("favouriteChannelIDs")]
    public HashSet<long> FavouriteChannelIDs { get; set; } = [];
    [JsonPropertyName("recentChannelIDs")]
    public List<long> RecentChannelIDs { get; set; } = [];
    [JsonPropertyName("lastCategoryID")]
    public string? LastCategoryID { get; set; }
    public LiveLayout LiveLayout { get; set; } = LiveLayout.Guide;
    public int GuideHours { get; set; } = 2;
    public bool GuidePreview { get; set; } = true;
    public bool ShowChannelNumbers { get; set; } = false;
    [JsonPropertyName("hiddenChannelIDs")]
    public HashSet<long> HiddenChannelIDs { get; set; } = [];
    public List<ChannelFolder> Folders { get; set; } = [];
    [JsonPropertyName("qualitySortCategoryIDs")]
    public HashSet<string> QualitySortCategoryIDs { get; set; } = [];
    public Dictionary<long, string> ChannelNames { get; set; } = [];
    public int EpgRefreshHours { get; set; } = 6;
    public bool ShowProviderMovies { get; set; } = false;
    public bool ShowProviderSeries { get; set; } = false;

    public bool SetupDone { get; set; } = false;
    public bool CrashReports { get; set; } = true;
    public Dictionary<string, LiveAccountState> LiveAccountStates { get; set; } = [];

    // Windows-specific preferences (safely ignored by Apple TV JSONDecoder)
    public UiModePreference WindowsUiMode { get; set; } = UiModePreference.Desktop; // TV mode was removed; kept so older backups still load
    /// <summary>mpv hwdec: "auto-safe" (graphics card when it's reliable), "d3d11va" or "no" (software).</summary>
    public string WindowsHwdec { get; set; } = "auto-safe";
    /// <summary>mpv tone-mapping curve for HDR video on this SDR surface: "auto", "spline", "bt.2390", "reinhard" or "clip".</summary>
    public string WindowsToneMapping { get; set; } = "auto";
    /// <summary>Resample video to the display's refresh rate with frame blending, to stop judder.</summary>
    public bool WindowsSmoothMotion { get; set; } = false;
    /// <summary>Send Dolby / DTS bitstreams to an external receiver instead of decoding them.</summary>
    public bool WindowsAudioPassthrough { get; set; } = false;
    /// <summary>Open live channels in the always-on-top mini player instead of full screen.</summary>
    public bool WindowsMiniPlayerForLive { get; set; } = false;

    [JsonIgnore]
    public LiveAccountState LiveState => new()
    {
        FavouriteChannelIDs = [.. FavouriteChannelIDs],
        RecentChannelIDs = [.. RecentChannelIDs],
        LastCategoryID = LastCategoryID,
        HiddenChannelIDs = [.. HiddenChannelIDs],
        HiddenCategoryIDs = [.. HiddenCategoryIDs],
        LockedCategoryIDs = [.. LockedCategoryIDs],
        Folders = [.. Folders],
        QualitySortCategoryIDs = [.. QualitySortCategoryIDs],
        ChannelNames = new Dictionary<long, string>(ChannelNames),
    };

    public void RestoreLiveState(LiveAccountState state)
    {
        FavouriteChannelIDs = [.. state.FavouriteChannelIDs];
        RecentChannelIDs = [.. state.RecentChannelIDs];
        LastCategoryID = state.LastCategoryID;
        HiddenChannelIDs = [.. state.HiddenChannelIDs];
        HiddenCategoryIDs = [.. state.HiddenCategoryIDs];
        LockedCategoryIDs = [.. state.LockedCategoryIDs];
        Folders = [.. state.Folders];
        QualitySortCategoryIDs = [.. state.QualitySortCategoryIDs];
        ChannelNames = new Dictionary<long, string>(state.ChannelNames);
    }

    [JsonIgnore]
    public string CatalogueLanguageInUse =>
        string.IsNullOrEmpty(CatalogueLanguage) ? L10n.CatalogueLanguageForApp : CatalogueLanguage;

    public static bool HasSaved => TellioStore.State.Contains(StorageKey);

    public static Preferences Load()
    {
        var data = TellioStore.State.GetBytes(StorageKey);
        return data is null ? new Preferences() : (Decode(data) ?? new Preferences());
    }

    public static Preferences? Decode(byte[] data)
    {
        try
        {
            if (JsonNode.Parse(data) is not JsonObject saved) return null;
            var defaultsBytes = JsonSerializer.SerializeToUtf8Bytes(new Preferences(), TellioJson.Default);
            if (JsonNode.Parse(defaultsBytes) is not JsonObject merged) return null;

            // Legacy migration from Preferences.swift: tmdbLanguage -> catalogueLanguage
            if (saved["catalogueLanguage"] is null && saved["tmdbLanguage"]?.GetValue<string>() is { } old && old != "en-GB")
            {
                saved["catalogueLanguage"] = old;
            }

            foreach (var prop in saved)
            {
                merged[prop.Key] = prop.Value?.DeepClone();
            }

            return merged.Deserialize<Preferences>(TellioJson.Default);
        }
        catch
        {
            return null;
        }
    }

    public byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this, TellioJson.Default);

    public void Save()
    {
        TellioStore.State.SetBytes(StorageKey, Encode());
    }

    public Preferences DeepCopy() => Decode(Encode()) ?? new Preferences();
}

public sealed record Choice(string Code, string Name);

public static class LanguageOptions
{
    private static readonly string[] AudioCodes = ["en", "pt", "es", "fr", "de", "it", "nl", "pl", "tr", "ar", "hi", "ja", "ko", "zh"];
    private static readonly string[] TmdbCodes = ["en-GB", "en-US", "pt-PT", "pt-BR", "es-ES", "fr-FR", "de-DE", "it-IT", "nl-NL", "pl-PL"];
    private static readonly string[] RegionCodes = ["GB", "IE", "US", "PT", "BR", "ES", "FR", "DE", "IT", "NL"];

    public static IReadOnlyList<Choice> Audio => AudioCodes.Select(c => new Choice(c, L10n.LanguageName(c))).ToList();
    public static IReadOnlyList<Choice> Tmdb => TmdbCodes.Select(c => new Choice(c, L10n.LanguageName(c))).ToList();
    public static IReadOnlyList<Choice> Regions => RegionCodes.Select(c => new Choice(c, L10n.RegionName(c))).ToList();

    public static IReadOnlyList<(string Code, string Name)> Catalogue =>
        [("", L10n.T("Same as Tellio")), .. Tmdb.Select(t => (t.Code, t.Name))];
}

public static class DayFormat
{
    public static DateTimeOffset? ParseDay(string? str)
    {
        if (string.IsNullOrWhiteSpace(str)) return null;
        if (DateTime.TryParseExact(str.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt))
        {
            return new DateTimeOffset(dt);
        }
        return null;
    }

    public static string Label(DateTimeOffset date)
    {
        var local = date.ToLocalTime().Date;
        var today = DateTimeOffset.Now.Date;
        if (local == today) return L10n.T("Today");
        if (local == today.AddDays(1)) return L10n.T("Tomorrow");
        if (local == today.AddDays(-1)) return L10n.T("Yesterday");
        return date.ToLocalTime().ToString("dddd d MMMM", L10n.DisplayCulture);
    }

    public static string Time(DateTimeOffset date) =>
        date.ToLocalTime().ToString("t", L10n.DisplayCulture);
}

public static class AppLanguage
{
    private const string Key = "appLanguage";

    public static string Chosen
    {
        get => TellioStore.State.GetString(Key) ?? "";
        set => TellioStore.State.SetString(Key, value);
    }

    public static string AtLaunch { get; private set; } = Chosen;

    public static void RefreshAtLaunch() => AtLaunch = Chosen;

    public static IReadOnlyList<(string Code, string Name)> Options
    {
        get
        {
            var list = new List<(string, string)> { ("", L10n.T("win.language.system")) };
            foreach (var code in L10n.SupportedLanguages)
            {
                try
                {
                    var culture = CultureInfo.GetCultureInfo(code);
                    var name = culture.NativeName;
                    var cap = char.ToUpper(name[0], culture) + name[1..];
                    list.Add((code, cap));
                }
                catch
                {
                    list.Add((code, code));
                }
            }
            return list;
        }
    }
}
