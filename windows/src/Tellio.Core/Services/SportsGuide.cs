using System.ComponentModel;
using System.Globalization;
using System.Text;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Storage;

namespace Tellio.Core.Services;

public static class GuideText
{
    private static readonly string[] VersusTokens =
        [" v ", " v. ", " vs ", " vs. ", " x ", " - ", " – ", " — ", " @ "];

    public static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(decomposed.Length + 2);
        sb.Append(' ');
        bool lastWasSpace = true;

        foreach (var rune in decomposed.EnumerateRunes())
        {
            var cat = Rune.GetUnicodeCategory(rune);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
                continue;

            if (Rune.IsLetterOrDigit(rune))
            {
                sb.Append(Rune.ToLowerInvariant(rune).ToString());
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }
        if (!lastWasSpace) sb.Append(' ');
        return sb.ToString();
    }

    public static string Phrase(string text) => Normalize(text).Trim();

    public static bool HasVersus(string raw)
    {
        var lower = " " + raw.ToLowerInvariant() + " ";
        return VersusTokens.Any(lower.Contains);
    }
}

public sealed class KeywordSet
{
    private readonly HashSet<string> _single = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _phrases = new(StringComparer.Ordinal);

    public KeywordSet(IEnumerable<string> words)
    {
        foreach (var word in words)
        {
            var phrase = GuideText.Phrase(word);
            if (phrase.Length < 2) continue;
            var parts = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1)
            {
                _single.Add(phrase);
            }
            else if (parts.Length > 1)
            {
                var first = parts[0];
                var padded = " " + phrase + " ";
                if (!_phrases.TryGetValue(first, out var list))
                    _phrases[first] = list = [];
                if (!list.Contains(padded)) list.Add(padded);
            }
        }
    }

    public bool IsEmpty => _single.Count == 0 && _phrases.Count == 0;

    public bool Matches(string normalizedText)
    {
        foreach (var key in normalizedText.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (_single.Contains(key)) return true;
            if (_phrases.TryGetValue(key, out var list) && list.Any(p => normalizedText.Contains(p, StringComparison.Ordinal)))
                return true;
        }
        return false;
    }

    public string Signature =>
        string.Join("|", _single.OrderBy(x => x, StringComparer.Ordinal)
            .Concat(_phrases.Values.SelectMany(v => v).OrderBy(x => x, StringComparer.Ordinal)));
}

public static class TeamNames
{
    private static readonly HashSet<string> Affixes =
    [
        "fc", "afc", "cf", "sc", "ac", "as", "ss", "cd", "ud", "sd", "fk", "sk", "bk", "sv", "rcd", "ca", "club", "cp",
        "sl", "rc", "us", "if", "ik",
    ];

    private static readonly HashSet<string> GenericLast =
    [
        "united", "city", "town", "county", "rovers", "wanderers", "athletic", "albion", "hotspur",
    ];

    private static readonly HashSet<string> Ambiguous = ["manchester", "sheffield", "bristol", "nottingham"];

    private static readonly HashSet<string> TooGeneric =
    [
        "united", "city", "town", "real", "club", "team", "national", "sport", "the", "de", "fc",
    ];

    private static readonly Dictionary<string, string[]> Clubs = new()
    {
        ["manchester united"] = ["man utd", "man united"],
        ["manchester city"] = ["man city"],
        ["tottenham hotspur"] = ["spurs", "tottenham"],
        ["wolverhampton wanderers"] = ["wolves"],
        ["brighton hove albion"] = ["brighton"],
        ["nottingham forest"] = ["nottm forest", "notts forest"],
        ["west ham united"] = ["west ham"],
        ["bayern munich"] = ["bayern", "bayern munchen", "bayern munique", "bayern de munich", "bayern monaco"],
        ["inter milan"] = ["inter", "internazionale", "inter de milao", "inter de milan"],
        ["internazionale"] = ["inter", "inter milan"],
        ["ac milan"] = ["milan"],
        ["juventus"] = ["juve"],
        ["atletico madrid"] = ["atletico", "atletico de madrid", "atletico madrid"],
        ["paris saint germain"] = ["psg", "paris sg", "paris"],
        ["borussia dortmund"] = ["dortmund", "bvb"],
        ["borussia monchengladbach"] = ["gladbach", "monchengladbach"],
        ["bayer leverkusen"] = ["leverkusen"],
        ["rb leipzig"] = ["leipzig"],
        ["sporting cp"] = ["sporting", "sporting lisbon", "sporting clube de portugal"],
        ["porto"] = ["fc porto"],
        ["benfica"] = ["sl benfica"],
        ["red star belgrade"] = ["crvena zvezda", "estrela vermelha"],
        ["olympique marseille"] = ["marseille", "om"],
        ["olympique lyonnais"] = ["lyon", "ol"],
        ["napoli"] = ["ssc napoli"],
        ["celtic"] = ["celtic fc"],
    };

    private static readonly Dictionary<string, string[]> HomeNations = new()
    {
        ["england"] = ["england", "inglaterra", "angleterre", "inghilterra", "engeland", "anglia", "ingiltere"],
        ["scotland"] = ["scotland", "escocia", "ecosse", "schottland", "scozia", "schotland", "szkocja", "iskocya"],
        ["wales"] = ["wales", "pais de gales", "gales", "pays de galles", "galles", "walia", "galler"],
        ["northern ireland"] = ["northern ireland", "irlanda do norte", "irlanda del norte", "irlande du nord",
                                "nordirland", "irlanda del nord", "noord ierland", "irlandia polnocna", "kuzey irlanda"],
    };

    private static readonly Dictionary<string, string> EnglishSynonyms = new()
    {
        ["usa"] = "US", ["united states"] = "US", ["south korea"] = "KR", ["korea republic"] = "KR", ["north korea"] = "KP",
        ["ivory coast"] = "CI", ["cote d ivoire"] = "CI", ["czech republic"] = "CZ", ["czechia"] = "CZ", ["turkey"] = "TR",
        ["turkiye"] = "TR", ["republic of ireland"] = "IE", ["ireland"] = "IE", ["bosnia herzegovina"] = "BA",
        ["bosnia and herzegovina"] = "BA", ["dr congo"] = "CD", ["cape verde"] = "CV", ["cape verde islands"] = "CV",
        ["north macedonia"] = "MK", ["russia"] = "RU", ["iran"] = "IR", ["china pr"] = "CN", ["china"] = "CN",
        ["chinese taipei"] = "TW", ["curacao"] = "CW", ["the gambia"] = "GM", ["gambia"] = "GM",
    };

    private static readonly Dictionary<string, string[]> ExtraCountryTranslations = new()
    {
        ["PT"] = ["portugal", "portugalia", "portogallo"],
        ["ES"] = ["spain", "espanha", "espana", "espagne", "spanien", "spagna", "spanje", "hiszpania", "ispanya"],
        ["FR"] = ["france", "franca", "francia", "frankreich", "frankrijk", "francja", "fransa"],
        ["DE"] = ["germany", "alemanha", "alemania", "allemagne", "deutschland", "germania", "duitsland", "niemcy", "almanya"],
        ["IT"] = ["italy", "italia", "italie", "italien", "wlochy", "italya"],
        ["NL"] = ["netherlands", "holland", "paises baixos", "holanda", "holandia", "pays bas", "niederlande", "olanda", "nederland"],
        ["BE"] = ["belgium", "belgica", "belgique", "belgien", "belgio", "belgie", "belgia"],
        ["BR"] = ["brazil", "brasil", "bresil", "brasilien", "brasile", "brazylia"],
        ["AR"] = ["argentina", "argentine", "argentinien", "argentyna"],
        ["US"] = ["united states", "usa", "estados unidos", "etats unis", "stany zjednoczone"],
        ["DK"] = ["denmark", "dinamarca", "danemark", "danemark", "dania"],
        ["PL"] = ["poland", "polonia", "pologne", "polen", "polska"],
        ["CH"] = ["switzerland", "suica", "suiza", "suisse", "schweiz", "svizzera", "szwajcaria"],
        ["HR"] = ["croatia", "croacia", "croatie", "kroatien", "croazia", "hrvatska", "chorwacja"],
        ["AT"] = ["austria", "autriche", "osterreich"],
        ["TR"] = ["turkey", "turkiye", "turquia", "turquie", "turkei", "turchia", "turcja"],
    };

    private static readonly Dictionary<string, string> RegionIndex = BuildRegionIndex();
    private static readonly Dictionary<string, List<string>> NativeCountryNamesByCode = BuildNativeNames();

    private static Dictionary<string, string> BuildRegionIndex()
    {
        var map = new Dictionary<string, string>();
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try
            {
                var region = new RegionInfo(culture.Name);
                if (region.TwoLetterISORegionName.Length != 2) continue;
                var phrase = GuideText.Phrase(region.EnglishName);
                if (!string.IsNullOrEmpty(phrase)) map[phrase] = region.TwoLetterISORegionName;
            }
            catch { }
        }
        foreach (var (name, code) in EnglishSynonyms) map[name] = code;
        return map;
    }

    private static Dictionary<string, List<string>> BuildNativeNames()
    {
        var map = new Dictionary<string, List<string>>();
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try
            {
                var region = new RegionInfo(culture.Name);
                var code = region.TwoLetterISORegionName;
                if (code.Length != 2) continue;
                if (!map.TryGetValue(code, out var list)) map[code] = list = [];
                void Add(string s)
                {
                    var p = GuideText.Phrase(s);
                    if (!string.IsNullOrEmpty(p) && !list.Contains(p)) list.Add(p);
                }
                Add(region.EnglishName);
                Add(region.NativeName);
            }
            catch { }
        }
        foreach (var (code, extras) in ExtraCountryTranslations)
        {
            if (!map.TryGetValue(code, out var list)) map[code] = list = [];
            foreach (var ex in extras)
            {
                var p = GuideText.Phrase(ex);
                if (!list.Contains(p)) list.Add(p);
            }
        }
        return map;
    }

    public static string? RegionCode(string name)
    {
        var key = GuideText.Phrase(name);
        return key switch
        {
            "england" or "scotland" or "wales" or "northern ireland" => "GB",
            _ => RegionIndex.GetValueOrDefault(key)
        };
    }

    public static List<string> CountryNames(string name)
    {
        var key = GuideText.Phrase(name);
        if (HomeNations.TryGetValue(key, out var home)) return [.. home];
        if (!RegionIndex.TryGetValue(key, out var code)) return [];
        return NativeCountryNamesByCode.TryGetValue(code, out var list) ? [.. list] : [];
    }

    public static List<string> CoreWords(string phrase) =>
        phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !Affixes.Contains(w)).ToList();

    public static bool IsTooVague(string phrase) => Ambiguous.Contains(phrase) || TooGeneric.Contains(phrase);

    public static List<string> Aliases(string name, IEnumerable<string>? extra = null)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        void Add(string phrase)
        {
            if (phrase.Length >= 3 && !TooGeneric.Contains(phrase)) result.Add(phrase);
        }

        foreach (var raw in new[] { name }.Concat(extra ?? []))
        {
            var phrase = GuideText.Phrase(raw);
            if (string.IsNullOrEmpty(phrase)) continue;
            Add(phrase);
            var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var core = words.Where(w => !Affixes.Contains(w) && !int.TryParse(w, out _)).ToList();
            var coreName = string.Join(" ", core);
            if (core.Count > 0 && core.Count < words.Length) Add(coreName);
            if (core.Count >= 2 && GenericLast.Contains(core[^1]))
            {
                var shorter = string.Join(" ", core.Take(core.Count - 1));
                if (!Ambiguous.Contains(shorter)) Add(shorter);
            }
            foreach (var known in new[] { phrase, coreName })
            {
                if (Clubs.TryGetValue(known, out var clubAliases))
                    foreach (var a in clubAliases) Add(a);
            }
        }
        foreach (var c in CountryNames(name)) Add(GuideText.Phrase(c));
        return result.ToList();
    }
}

public static class CompetitionNames
{
    private static readonly (string[] Keys, string[] Names)[] Table =
    [
        (["nations league"], ["nations league", "liga das nacoes", "liga de las naciones", "ligue des nations", "nations league", "liga delle nazioni", "liga narodow", "uluslar ligi"]),
        (["champions league"], ["champions league", "liga dos campeoes", "liga de campeones", "ligue des champions", "champions"]),
        (["europa league"], ["europa league", "liga europa", "ligue europa"]),
        (["conference league"], ["conference league", "liga conferencia", "conference"]),
        (["premier league"], ["premier league", "liga inglesa"]),
        (["laliga", "la liga"], ["laliga", "la liga", "liga espanhola", "liga espanola", "liga ea sports"]),
        (["serie a"], ["serie a", "liga italiana"]),
        (["bundesliga"], ["bundesliga", "liga alema"]),
        (["ligue 1"], ["ligue 1", "liga francesa"]),
        (["primeira liga", "liga portugal"], ["liga portugal", "primeira liga", "i liga", "liga betclic"]),
        (["eredivisie"], ["eredivisie"]),
        (["scottish premiership", "premiership"], ["premiership", "spfl"]),
        (["world cup"], ["world cup", "mundial", "copa do mundo", "copa mundial", "coupe du monde", "weltmeisterschaft", "wm", "coppa del mondo"]),
        (["qualifying", "qualifiers"], ["qualifying", "qualifiers", "qualificacao", "apuramento", "eliminatorias", "clasificacion", "qualifications", "qualifikation", "qualificazioni"]),
        (["euro", "european championship"], ["euro", "europeu", "eurocopa"]),
        (["fa cup"], ["fa cup", "taca de inglaterra"]),
        (["league cup", "carabao", "efl cup"], ["carabao cup", "league cup", "efl cup", "taca da liga inglesa"]),
        (["copa del rey"], ["copa del rey", "taca do rei"]),
        (["taca de portugal", "portuguese cup"], ["taca de portugal"]),
        (["dfb pokal"], ["dfb pokal", "taca da alemanha"]),
        (["coppa italia"], ["coppa italia", "taca de italia"]),
        (["six nations"], ["six nations", "6 nations", "seis nacoes", "seis naciones", "six nations", "tournoi des six nations", "sei nazioni"]),
        (["champions cup"], ["champions cup"]),
        (["nfl"], ["nfl"]), (["nba"], ["nba"]), (["nhl"], ["nhl"]), (["mlb"], ["mlb"]),
    ];

    public static List<string> Aliases(string competition)
    {
        var padded = GuideText.Normalize(competition);
        var result = new List<string>();
        foreach (var (keys, names) in Table)
        {
            if (keys.Any(k => padded.Contains(" " + k + " ", StringComparison.Ordinal)))
                result.AddRange(names);
        }
        return result;
    }
}

public sealed class FixtureMatcher
{
    public const int Threshold = 50;

    private static readonly string[] RaceWords =
        ["formula 1", "formula one", "f1", "formule 1", "formel 1", "grand prix", "grande premio", "gran premio", "gran premi"];
    private static readonly string[] SessionWords =
        ["race", "corrida", "carrera", "course", "rennen", "gara", "qualifying", "qualificacao", "clasificacion", "qualifications", "qualifiche", "sprint", "practice", "treinos", "libres", "training", "libere"];
    private static readonly string[] LiveWords =
        ["live", "direto", "directo", "en directo", "en vivo", "ao vivo", "en direct", "diretta", "in diretta", "direkt"];

    private static readonly KeywordSet Race = new(RaceWords);
    private static readonly KeywordSet Session = new(SessionWords);
    private static readonly KeywordSet Live = new(LiveWords);

    private readonly KeywordSet _home;
    private readonly KeywordSet _away;
    private readonly KeywordSet _competition;
    private readonly KeywordSet _place;
    private readonly bool _isRace;

    public FixtureMatcher(Fixture fixture)
    {
        _isRace = fixture.IsRace;
        _home = new KeywordSet(fixture.Home is { } h ? TeamNames.Aliases(h.Name, h.Aliases) : []);
        _away = new KeywordSet(fixture.Away is { } a ? TeamNames.Aliases(a.Name, a.Aliases) : []);
        _competition = new KeywordSet(CompetitionNames.Aliases(fixture.Competition));
        var racePhrases = RaceWords.Select(GuideText.Phrase).ToHashSet();
        var places = fixture.Keywords
            .Select(k => GuideText.Phrase(k).Replace("grand prix", "").Trim())
            .Where(p => p.Length >= 3 && !racePhrases.Contains(p));
        _place = new KeywordSet(places);
    }

    public (int Score, bool BothTeams) Score(string normalized, string title)
    {
        bool isLive = Live.Matches(normalized);
        if (_isRace)
        {
            if (!Race.Matches(normalized)) return (0, false);
            int raceScore = 50;
            if (_place.Matches(normalized)) raceScore += 30;
            if (Session.Matches(normalized)) raceScore += 10;
            if (isLive) raceScore += 5;
            return (raceScore, false);
        }

        bool homeHit = _home.Matches(normalized);
        bool awayHit = _away.Matches(normalized);
        if (!homeHit && !awayHit) return (0, false);

        bool compHit = _competition.Matches(normalized);
        int score;
        if (homeHit && awayHit) score = 100;
        else if (compHit || GuideText.HasVersus(title)) score = 50;
        else return (0, false);

        if (compHit) score += 15;
        if (isLive) score += 10;
        return (score, homeHit && awayHit);
    }

    public static KeywordSet IndexKeywords(IReadOnlyList<FavouriteTeam> teams, bool race = false)
    {
        var words = new List<string>();
        if (race) words.AddRange(RaceWords);
        foreach (var t in teams)
        {
            if (t.IsF1) words.AddRange(RaceWords);
            else words.AddRange(TeamNames.Aliases(t.Name));
        }
        return new KeywordSet(words);
    }
}

public sealed record GuideProgramme(string Channel, DateTimeOffset Start, DateTimeOffset End, string Title, string Description, string Text);

public sealed record GuideIndex(List<GuideProgramme> Programmes, DateTimeOffset? CoverageEnd, int TotalListings);

public sealed class GuideException(GuideException.Kind errorKind)
    : Exception(errorKind == Kind.Compressed ? L10n.T("the guide file is compressed") : L10n.T("the guide file has no listings"))
{
    public enum Kind { Compressed, Empty }
    public Kind ErrorKind { get; } = errorKind;
}

public sealed class SportsGuide
{
    public static SportsGuide Shared { get; } = new();

    private readonly SemaphoreSlim _lock = new(1, 1);
    private (string Key, GuideIndex Value)? _cached;
    private (string Account, DateTimeOffset Date)? _lastFailure;
    private int _refreshHours = 6;
    private readonly DateTimeOffset _launch = DateTimeOffset.UtcNow;

    private static string Folder => Path.Combine(TellioStore.State.CacheDirectory, "xmltv");

    public void Configure(int refreshHours) => _refreshHours = refreshHours;

    public void Clear()
    {
        _cached = null;
        _lastFailure = null;
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); } catch { }
    }

    private static string FileFor(string account)
    {
        ulong hash = 5381;
        foreach (byte b in Encoding.UTF8.GetBytes(account)) hash = (hash * 33) + b;
        return Path.Combine(Folder, $"{hash}.xml");
    }

    private bool IsFresh(DateTimeOffset date)
    {
        if (_refreshHours < 0) return true;
        if (_refreshHours == 0) return date >= _launch;
        return DateTimeOffset.UtcNow - date < TimeSpan.FromHours(_refreshHours);
    }

    public async Task<GuideIndex> IndexAsync(XtreamClient client, KeywordSet keywords, bool force = false, CancellationToken ct = default)
    {
        var account = client.Account.CacheKey;
        var file = FileFor(account);

        DateTimeOffset? saved = File.Exists(file) ? new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero) : null;
        if (force || saved is null || !IsFresh(saved.Value))
        {
            bool recentlyFailed = _lastFailure is { } lf && lf.Account == account && DateTimeOffset.UtcNow - lf.Date < TimeSpan.FromMinutes(10);
            if (force || !recentlyFailed)
            {
                try
                {
                    var link = client.Account.IsM3U ? await client.M3UGuideUrlAsync(ct).ConfigureAwait(false) : client.XmltvUrl;
                    if (link is null) throw new UriFormatException("Missing guide URL");
                    await GuideDownload.FetchAsync(link, client.RequestHeaders, file, ct).ConfigureAwait(false);
                    saved = new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
                    _lastFailure = null;
                }
                catch
                {
                    _lastFailure = (account, DateTimeOffset.UtcNow);
                    if (saved is null) throw;
                }
            }
            else if (saved is null)
            {
                throw new IOException("Guide unavailable");
            }
        }

        var key = $"{account}|{saved!.Value.ToUnixTimeSeconds()}|{keywords.Signature}";
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try { if (_cached is { } c && c.Key == key) return c.Value; }
        finally { _lock.Release(); }

        var value = await Task.Run(() => XMLTVReader.Read(file, keywords), ct).ConfigureAwait(false);
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try { _cached = (key, value); }
        finally { _lock.Release(); }
        return value;
    }
}

public static class XMLTVDate
{
    public static DateTimeOffset? Parse(string raw)
    {
        if (string.IsNullOrEmpty(raw) || raw.Length < 12) return null;
        int? Num(int start, int len)
        {
            if (start + len > raw.Length) return null;
            int v = 0;
            for (int i = start; i < start + len; i++)
            {
                char c = raw[i];
                if (c < '0' || c > '9') return null;
                v = v * 10 + (c - '0');
            }
            return v;
        }
        if (Num(0, 4) is not { } year || Num(4, 2) is not { } month || Num(6, 2) is not { } day
            || Num(8, 2) is not { } hour || Num(10, 2) is not { } minute
            || month < 1 || month > 12 || day < 1 || day > 31)
            return null;
        int second = Num(12, 2) ?? 0;
        int offsetSec = 0;
        int signIdx = raw.IndexOfAny(['+', '-'], 12);
        if (signIdx >= 12 && Num(signIdx + 1, 2) is { } oh && Num(signIdx + 3, 2) is { } om)
        {
            offsetSec = (oh * 3600 + om * 60) * (raw[signIdx] == '-' ? -1 : 1);
        }
        try
        {
            var dt = new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.FromSeconds(offsetSec));
            return dt.ToUniversalTime();
        }
        catch { return null; }
    }
}

public static class XMLTVReader
{
    private const string OpenTag = "<programme";
    private const string CloseTag = "</programme>";

    public static GuideIndex Read(string filePath, KeywordSet keywords)
    {
        using var fs = File.OpenRead(filePath);
        Span<byte> peek = stackalloc byte[2];
        if (fs.Read(peek) == 2 && peek[0] == 0x1F && peek[1] == 0x8B)
            throw new GuideException(GuideException.Kind.Compressed);
        fs.Position = 0;

        var windowStart = DateTimeOffset.UtcNow.AddHours(-6);
        var windowEnd = DateTimeOffset.UtcNow.AddDays(21);
        var programmes = new List<GuideProgramme>();
        DateTimeOffset? latestEnd = null;
        int listings = 0;

        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
        var buffer = new StringBuilder();
        char[] chunk = new char[1 << 18];

        while (true)
        {
            int read = reader.Read(chunk, 0, chunk.Length);
            if (read > 0) buffer.Append(chunk, 0, read);

            var current = buffer.ToString();
            int searchFrom = 0;
            while (true)
            {
                int start = current.IndexOf(OpenTag, searchFrom, StringComparison.Ordinal);
                if (start < 0) break;
                int end = current.IndexOf(CloseTag, start + OpenTag.Length, StringComparison.Ordinal);
                if (end < 0) break;

                var block = current.AsSpan(start + OpenTag.Length, end - (start + OpenTag.Length));
                ProcessBlock(block, keywords, windowStart, windowEnd, programmes, ref latestEnd, ref listings);
                searchFrom = end + CloseTag.Length;
            }

            buffer.Clear();
            int leftover = current.IndexOf(OpenTag, searchFrom, StringComparison.Ordinal);
            if (leftover >= 0) buffer.Append(current, leftover, current.Length - leftover);
            else if (current.Length - searchFrom > 0)
            {
                int tail = Math.Min(OpenTag.Length, current.Length - searchFrom);
                buffer.Append(current, current.Length - tail, tail);
            }

            if (read == 0) break;
        }

        if (listings == 0) throw new GuideException(GuideException.Kind.Empty);
        return new GuideIndex(programmes, latestEnd, listings);
    }

    public static Dictionary<string, List<XtreamEPGEntry>> ReadAll(string filePath)
    {
        var windowStart = DateTimeOffset.UtcNow.AddHours(-6);
        var windowEnd = DateTimeOffset.UtcNow.AddDays(7);
        var result = new Dictionary<string, List<XtreamEPGEntry>>();

        using var reader = new StreamReader(filePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
        var buffer = new StringBuilder();
        char[] chunk = new char[1 << 18];

        while (true)
        {
            int read = reader.Read(chunk, 0, chunk.Length);
            if (read > 0) buffer.Append(chunk, 0, read);

            var current = buffer.ToString();
            int searchFrom = 0;
            while (true)
            {
                int start = current.IndexOf(OpenTag, searchFrom, StringComparison.Ordinal);
                if (start < 0) break;
                int end = current.IndexOf(CloseTag, start + OpenTag.Length, StringComparison.Ordinal);
                if (end < 0) break;

                var block = current.AsSpan(start + OpenTag.Length, end - (start + OpenTag.Length));
                searchFrom = end + CloseTag.Length;

                int tagEnd = block.IndexOf('>');
                if (tagEnd < 0) continue;
                var attrs = block[..tagEnd];
                var channel = Attribute("channel", attrs).Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(channel)) continue;
                var stop = XMLTVDate.Parse(Attribute("stop", attrs));
                var begin = XMLTVDate.Parse(Attribute("start", attrs));
                if (!stop.HasValue || stop.Value <= windowStart || !begin.HasValue || begin.Value >= windowEnd) continue;

                var body = block[(tagEnd + 1)..];
                var desc = Element("desc", body);
                if (desc.Length > 600) desc = desc[..600];
                if (!result.TryGetValue(channel, out var list)) result[channel] = list = [];
                list.Add(new XtreamEPGEntry(Element("title", body), desc, begin, stop));
            }

            buffer.Clear();
            int leftover = current.IndexOf(OpenTag, searchFrom, StringComparison.Ordinal);
            if (leftover >= 0) buffer.Append(current, leftover, current.Length - leftover);
            else if (current.Length - searchFrom > 0)
            {
                int tail = Math.Min(OpenTag.Length, current.Length - searchFrom);
                buffer.Append(current, current.Length - tail, tail);
            }

            if (read == 0) break;
        }

        foreach (var list in result.Values)
            list.Sort((a, b) => (a.Start ?? DateTimeOffset.MinValue).CompareTo(b.Start ?? DateTimeOffset.MinValue));
        return result;
    }

    private static void ProcessBlock(
        ReadOnlySpan<char> block,
        KeywordSet keywords,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        List<GuideProgramme> programmes,
        ref DateTimeOffset? latestEnd,
        ref int listings)
    {
        int tagEnd = block.IndexOf('>');
        if (tagEnd < 0) return;
        var attrs = block[..tagEnd];
        if (XMLTVDate.Parse(Attribute("stop", attrs)) is not { } end) return;
        listings++;
        if (latestEnd is null || end > latestEnd.Value) latestEnd = end;

        var channel = Attribute("channel", attrs).Trim().ToLowerInvariant();
        if (end <= windowStart || string.IsNullOrEmpty(channel)) return;
        if (XMLTVDate.Parse(Attribute("start", attrs)) is not { } start || start >= windowEnd) return;

        var body = block[(tagEnd + 1)..];
        var title = Element("title", body);
        var subTitle = Element("sub-title", body);
        var desc = Element("desc", body);
        if (desc.Length > 400) desc = desc[..400];
        var text = GuideText.Normalize($"{title} {subTitle} {desc}");
        if (!keywords.Matches(text)) return;
        programmes.Add(new GuideProgramme(channel, start, end, title, desc, text));
    }

    private static string Attribute(string name, ReadOnlySpan<char> tag)
    {
        foreach (char quote in new[] { '"', '\'' })
        {
            foreach (var prefix in new[] { " ", "\n", "\t" })
            {
                var needle = $"{prefix}{name}={quote}";
                int idx = tag.IndexOf(needle, StringComparison.Ordinal);
                if (idx < 0) continue;
                var rest = tag[(idx + needle.Length)..];
                int close = rest.IndexOf(quote);
                if (close >= 0) return DecodeEntities(rest[..close].ToString());
            }
        }
        return "";
    }

    private static string Element(string name, ReadOnlySpan<char> body)
    {
        var openNeedle = "<" + name;
        int open = body.IndexOf(openNeedle, StringComparison.Ordinal);
        if (open < 0) return "";
        var after = body[(open + openNeedle.Length)..];
        if (after.Length == 0 || after[0] is not ('>' or ' ' or '\t' or '\n' or '/')) return "";
        int tagEnd = after.IndexOf('>');
        if (tagEnd < 0 || (tagEnd > 0 && after[tagEnd - 1] == '/')) return "";
        var content = after[(tagEnd + 1)..];
        int close = content.IndexOf("</" + name, StringComparison.Ordinal);
        if (close < 0) return "";
        var text = content[..close].ToString();
        if (text.StartsWith("<![CDATA[", StringComparison.Ordinal))
        {
            text = text["<![CDATA[".Length..];
            if (text.EndsWith("]]>", StringComparison.Ordinal)) text = text[..^3];
            return text.Trim();
        }
        return DecodeEntities(text).Trim();
    }

    private static string DecodeEntities(string text)
    {
        if (!text.Contains('&')) return text;
        return System.Net.WebUtility.HtmlDecode(text);
    }
}

public sealed record ChannelMatch(XtreamChannel Channel, XtreamEPGEntry Programme, int Score, bool BothTeams = false)
{
    public long Id => Channel.Id;
}

public sealed record ChannelSearch(List<ChannelMatch> Matches, DateTimeOffset? GuideEnds = null, string? Details = null);

public sealed class ChannelSearchStore : INotifyPropertyChanged
{
    public static ChannelSearchStore Shared { get; } = new();

    public sealed record Entry(ChannelSearch Result, bool Searching = true, int Checked = 0, int Total = 0)
    {
        public DateTimeOffset Started { get; init; } = DateTimeOffset.UtcNow;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private readonly Dictionary<string, Entry> _entries = new();
    private readonly Dictionary<string, CancellationTokenSource> _tasks = new();
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public Entry? GetEntry(string fixtureId) => _entries.GetValueOrDefault(fixtureId);

    public void Start(Fixture fixture, AppSettings settings, bool force, Action<Action> dispatchToUi)
    {
        var key = fixture.Id;
        if (!force && _entries.TryGetValue(key, out var existing)
            && (existing.Searching || DateTimeOffset.UtcNow - existing.Started < Lifetime))
            return;

        if (_tasks.TryGetValue(key, out var prevCts)) prevCts.Cancel();
        var cts = new CancellationTokenSource();
        _tasks[key] = cts;
        _entries[key] = new Entry(new ChannelSearch([])) { Started = DateTimeOffset.UtcNow };
        Notify();

        var prefs = settings.Prefs;
        var preferred = new HashSet<long>(prefs.FavouriteChannelIDs);
        foreach (var folder in prefs.Folders)
            foreach (var id in folder.ChannelIDs) preferred.Add(id);

        var client = settings.XtreamClient;
        var teams = prefs.FavouriteTeams.ToList();
        var hiddenCategories = prefs.HiddenCategoryIDs.ToHashSet();
        var hiddenChannels = prefs.HiddenChannelIDs.ToHashSet();

        _ = Task.Run(async () =>
        {
            var result = await ChannelFinder.SearchAsync(
                fixture, client, teams, hiddenCategories, hiddenChannels, preferred, force,
                (matches, chk, total) => dispatchToUi(() =>
                {
                    if (cts.IsCancellationRequested) return;
                    if (_entries.TryGetValue(key, out var cur) && cur.Searching)
                    {
                        _entries[key] = cur with { Result = cur.Result with { Matches = matches }, Checked = chk, Total = total };
                        Notify();
                    }
                }),
                cts.Token).ConfigureAwait(false);

            dispatchToUi(() =>
            {
                if (cts.IsCancellationRequested) return;
                if (_entries.TryGetValue(key, out var cur))
                {
                    _entries[key] = cur with { Result = result, Searching = false };
                    Notify();
                }
                _tasks.Remove(key);
            });
        }, cts.Token);
    }

    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(GetEntry)));
}

public static class ChannelFinder
{
    private static readonly string[] SportWords =
    [
        "sport", "f1", "formula", "football", "soccer", "futebol", "futbol", "rugby", "nfl", "nba", "nhl", "mlb",
        "premier", "dazn", "tnt", "espn", "bein", "eleven", "viaplay", "arena", "golf",
        "racing", "motor", "laliga", "serie a", "bundesliga", "ligue", "uefa", "ppv", "event",
    ];

    private static bool IsOnAir(DateTimeOffset begins, DateTimeOffset ends, DateTimeOffset start) =>
        begins <= start.AddMinutes(20) && ends >= start.AddMinutes(5);

    public static async Task<ChannelSearch> SearchAsync(
        Fixture fixture,
        XtreamClient client,
        IReadOnlyList<FavouriteTeam> teams,
        ISet<string> hiddenCategories,
        ISet<long> hiddenChannels,
        ISet<long> preferred,
        bool force = false,
        Action<List<ChannelMatch>, int, int>? progress = null,
        CancellationToken ct = default)
    {
        List<XtreamChannel> all;
        try
        {
            all = await XtreamCache.Shared.LiveStreamsAsync(client, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new ChannelSearch([], Details: L10n.Format("Couldn't load your channel list: {0}", ex.Message));
        }

        var streams = all.Where(ch =>
            !hiddenChannels.Contains(ch.Id) && (ch.CategoryID is null || !hiddenCategories.Contains(ch.CategoryID))).ToList();
        var matcher = new FixtureMatcher(fixture);
        var start = fixture.GuideTime;
        var keywords = FixtureMatcher.IndexKeywords(teams, fixture.isRaceProxy());

        var notes = new List<string>();
        DateTimeOffset? guideEnds = null;

        try
        {
            var guide = await SportsGuide.Shared.IndexAsync(client, keywords, force, ct).ConfigureAwait(false);
            guideEnds = guide.CoverageEnd;
            var byGuideId = new Dictionary<string, List<XtreamChannel>>();
            foreach (var ch in streams)
            {
                if (ch.EpgChannelID is { } gid)
                {
                    var lk = gid.ToLowerInvariant();
                    if (!byGuideId.TryGetValue(lk, out var list)) byGuideId[lk] = list = [];
                    list.Add(ch);
                }
            }

            var best = new Dictionary<long, ChannelMatch>();
            int onAir = 0;
            foreach (var prog in guide.Programmes)
            {
                if (!IsOnAir(prog.Start, prog.End, start)) continue;
                onAir++;
                if (!byGuideId.TryGetValue(prog.Channel, out var chs)) continue;
                var (score, both) = matcher.Score(prog.Text, prog.Title);
                if (score < FixtureMatcher.Threshold) continue;
                var entry = new XtreamEPGEntry(prog.Title, prog.Description, prog.Start, prog.End);
                foreach (var ch in chs)
                {
                    if (!best.TryGetValue(ch.Id, out var prev) || score > prev.Score)
                        best[ch.Id] = new ChannelMatch(ch, entry, score, both);
                }
            }

            if (best.Count > 0)
            {
                return new ChannelSearch(Rank(best.Values.ToList(), preferred), guideEnds, L10n.T("Found in the full TV guide."));
            }
            notes.Add(L10n.Format("Full guide: {0} listings, {1} about your teams, {2} on at that time, {3} channels linked to it.",
                guide.TotalListings, guide.Programmes.Count, onAir, byGuideId.Count));
        }
        catch (Exception ex)
        {
            notes.Add(L10n.Format("Full guide unavailable ({0}).", ex.Message));
        }

        var (matches, searched) = await SearchChannelByChannelAsync(streams, client, fixture, matcher, start, preferred, progress, ct).ConfigureAwait(false);
        notes.Add(L10n.Format("Checked {0} channels one by one.", searched));
        return new ChannelSearch(matches, guideEnds, string.Join(" ", notes));
    }

    private static bool isRaceProxy(this Fixture f) => f.IsRace;

    private static List<ChannelMatch> Rank(List<ChannelMatch> matches, ISet<long> preferred)
    {
        static bool IsHD(XtreamChannel ch)
        {
            var n = ch.ProviderName.ToLowerInvariant();
            return n.Contains("hd") || n.Contains("fhd") || n.Contains("4k") || n.Contains("uhd");
        }

        matches.Sort((a, b) =>
        {
            if (a.Score != b.Score) return b.Score.CompareTo(a.Score);
            bool pa = preferred.Contains(a.Channel.Id), pb = preferred.Contains(b.Channel.Id);
            if (pa != pb) return pa ? -1 : 1;
            bool ha = IsHD(a.Channel), hb = IsHD(b.Channel);
            if (ha != hb) return ha ? -1 : 1;
            return string.Compare(a.Channel.Name, b.Channel.Name, L10n.DisplayCulture, CompareOptions.IgnoreCase);
        });
        return matches.Take(30).ToList();
    }

    public static async Task<List<XtreamChannel>> SportsChannelsAsync(
        XtreamClient client,
        ISet<string> hiddenCategories,
        ISet<long> hiddenChannels,
        CancellationToken ct = default)
    {
        List<XtreamChannel> all;
        try { all = await XtreamCache.Shared.LiveStreamsAsync(client, ct).ConfigureAwait(false); }
        catch { return []; }

        List<XtreamCategory> categories;
        try { categories = await XtreamCache.Shared.LiveCategoriesAsync(client, ct).ConfigureAwait(false); }
        catch { categories = []; }

        var sportCategories = categories
            .Where(c => SportWords.Any(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Select(c => c.Id)
            .ToHashSet();

        return all
            .Where(ch =>
            {
                if (hiddenChannels.Contains(ch.Id)) return false;
                if (ch.CategoryID is { } cat)
                {
                    if (hiddenCategories.Contains(cat)) return false;
                    if (sportCategories.Contains(cat)) return true;
                }
                return SportWords.Any(w => ch.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
            })
            .OrderBy(ch => ch.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static async Task<(List<ChannelMatch>, int)> SearchChannelByChannelAsync(
        List<XtreamChannel> streams,
        XtreamClient client,
        Fixture fixture,
        FixtureMatcher matcher,
        DateTimeOffset start,
        ISet<long> preferred,
        Action<List<ChannelMatch>, int, int>? progress,
        CancellationToken ct)
    {
        List<XtreamCategory> categories;
        try { categories = await XtreamCache.Shared.LiveCategoriesAsync(client, ct).ConfigureAwait(false); }
        catch { categories = []; }

        var sportCategories = categories
            .Where(c => SportWords.Any(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Select(c => c.Id)
            .ToHashSet();

        var countryNames = new List<string>();
        var countryCodes = new List<string>();
        foreach (var side in new[] { fixture.Home, fixture.Away }.Where(s => s is not null))
        {
            if (TeamNames.RegionCode(side!.Name) is { } code)
            {
                countryCodes.Add(code.ToLowerInvariant());
                countryNames.AddRange(TeamNames.CountryNames(side.Name).Select(GuideText.Phrase));
            }
        }
        var countryKeys = new KeywordSet(countryNames);
        var countryCategories = categories
            .Where(c => countryKeys.Matches(GuideText.Normalize(c.Name)))
            .Select(c => c.Id)
            .ToHashSet();

        bool IsFromCountry(XtreamChannel ch)
        {
            if (ch.CategoryID is { } cat && countryCategories.Contains(cat)) return true;
            var n = ch.ProviderName.ToLowerInvariant();
            return countryCodes.Any(code =>
                n.StartsWith(code + "|") || n.StartsWith(code + " |") || n.StartsWith(code + ":")
                || n.StartsWith(code + " ") || n.StartsWith("[" + code + "]"));
        }

        bool IsSports(XtreamChannel ch)
        {
            if (ch.CategoryID is { } cat && sportCategories.Contains(cat)) return true;
            return SportWords.Any(w => ch.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
        }

        var first = streams.Where(s => preferred.Contains(s.Id));
        var country = streams.Where(s => !preferred.Contains(s.Id) && IsFromCountry(s));
        var sports = streams.Where(s => !preferred.Contains(s.Id) && !IsFromCountry(s) && IsSports(s));
        var candidates = first.Concat(country).Concat(sports).Take(500).ToList();

        var results = new List<ChannelMatch>();
        int checkedCount = 0;
        int total = candidates.Count;
        progress?.Invoke([], 0, total);

        using var sem = new SemaphoreSlim(16);
        var lockObj = new object();
        var tasks = candidates.Select(async ch =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var match = await MatchChannelAsync(ch, start, matcher, client, ct).ConfigureAwait(false);
                lock (lockObj)
                {
                    checkedCount++;
                    if (match is not null) results.Add(match);
                    if (match is not null || checkedCount % 10 == 0 || checkedCount == total)
                        progress?.Invoke(Rank([.. results], preferred), checkedCount, total);
                }
            }
            finally { sem.Release(); }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return (Rank(results, preferred), total);
    }

    private static async Task<ChannelMatch?> MatchChannelAsync(
        XtreamChannel channel,
        DateTimeOffset start,
        FixtureMatcher matcher,
        XtreamClient client,
        CancellationToken ct)
    {
        var guide = await XtreamCache.Shared.GuideAsync(client, channel.Id, ct).ConfigureAwait(false);
        ChannelMatch? best = null;
        foreach (var entry in guide)
        {
            if (entry.Start is not { } begins || entry.End is not { } ends || !IsOnAir(begins, ends, start)) continue;
            var text = GuideText.Normalize(entry.Title + " " + entry.Description);
            var (score, both) = matcher.Score(text, entry.Title);
            if (score >= FixtureMatcher.Threshold && score > (best?.Score ?? 0))
                best = new ChannelMatch(channel, entry, score, both);
        }
        return best;
    }
}
