using System.Globalization;
using System.Text.RegularExpressions;

namespace Tellio.Core.Services;

public static partial class ListingMatcher
{
    public sealed record Team
    {
        public IReadOnlyList<string> Names { get; }
        public string? Code { get; }

        public Team(IEnumerable<string> names, string? code)
        {
            Names = names.ToList();
            var phrased = code is null ? null : GuideText.Phrase(code);
            Code = phrased is { Length: >= 2 } ? phrased : null;
        }
    }

    public const double Threshold = 0.75;

    private static readonly Dictionary<string, string> ShortForms = new()
    {
        ["utd"] = "united",
        ["st"] = "saint",
        ["ste"] = "sainte",
        ["intl"] = "international"
    };

    private static readonly HashSet<string> Fillers = ["and", "the"];
    private static readonly HashSet<string> Noise =
        ["live", "now", "hd", "fhd", "uhd", "4k", "sd", "en", "vivo", "directo", "today", "tonight"];

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]|\{[^}]*\}")]
    private static partial Regex BracketedStripRegex();

    [GeneratedRegex(@"\s[-–—]+\s")]
    private static partial Regex DashSeparatorRegex();

    public static bool IsMatch(string title, Team home, Team away) =>
        SidePairs(title).Any(pair =>
            (Score(pair.Left, home) >= Threshold && Score(pair.Right, away) >= Threshold)
            || (Score(pair.Left, away) >= Threshold && Score(pair.Right, home) >= Threshold));

    public static List<(string Left, string Right)> SidePairs(string title)
    {
        var text = " " + (ListingTitle.BracketedGame(title) ?? title) + " ";
        text = BracketedStripRegex().Replace(text, " ");
        text = ListingDates.RemovingDates(text);
        var parts = text.Split(['|', '·', '•']);
        text = parts.FirstOrDefault(GuideText.HasVersus) ?? text;
        int colon = text.LastIndexOf(':');
        if (colon >= 0 && GuideText.HasVersus(text[colon..]))
            text = text[(colon + 1)..];
        text = " " + text + " ";

        foreach (var strong in new[] { " vs. ", " vs ", " v. ", " v ", " x ", " @ " })
        {
            int idx = text.IndexOf(strong, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) continue;
            var left = SplitAtDashes(text[..idx]).LastOrDefault() ?? "";
            var right = SplitAtDashes(text[(idx + strong.Length)..]).FirstOrDefault() ?? "";
            return [(Clean(left), Clean(right))];
        }

        var pieces = SplitAtDashes(text).Select(Clean).Where(s => !string.IsNullOrEmpty(s)).ToList();
        if (pieces.Count < 2) return [];
        var result = new List<(string, string)>();
        for (int i = 0; i < pieces.Count - 1; i++)
            result.Add((pieces[i], pieces[i + 1]));
        return result;
    }

    private static string[] SplitAtDashes(string text) =>
        DashSeparatorRegex().Replace(text, "\u0001").Split('\u0001');

    private static string Clean(string side) =>
        string.Join(" ", GuideText.Phrase(side).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !Noise.Contains(w)));

    public static double Score(string side, Team team)
    {
        if (string.IsNullOrEmpty(side)) return 0;
        if (team.Code is not null && side == team.Code) return 1;
        if (TeamNames.IsTooVague(side)) return 0;
        return team.Names.Select(n => Similarity(side, n)).DefaultIfEmpty(0).Max();
    }

    public static double Similarity(string side, string name)
    {
        var sideWords = Words(side);
        var nameWords = Words(name);
        if (sideWords.Count == 0 || nameWords.Count == 0) return 0;
        var unused = new List<string>(nameWords);
        foreach (var word in sideWords)
        {
            int idx = unused.FindIndex(u => Close(word, u));
            if (idx < 0) return 0;
            unused.RemoveAt(idx);
        }
        double covered = (double)(nameWords.Count - unused.Count) / nameWords.Count;
        return covered >= 0.5 ? 0.75 + 0.25 * covered : covered;
    }

    private static List<string> Words(string phrase) =>
        TeamNames.CoreWords(phrase).Where(w => !Fillers.Contains(w)).Select(w => ShortForms.GetValueOrDefault(w, w)).ToList();

    private static bool Close(string a, string b)
    {
        if (a == b) return true;
        if (Math.Min(a.Length, b.Length) < 6 || Math.Abs(a.Length - b.Length) > 1) return false;
        return EditDistance(a, b, 1) <= 1;
    }

    private static int EditDistance(string a, string b, int limit)
    {
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            var curr = new int[b.Length + 1];
            curr[0] = i;
            int rowMin = curr[0];
            for (int j = 1; j <= b.Length; j++)
            {
                curr[j] = Math.Min(Math.Min(prev[j] + 1, curr[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (curr[j] < rowMin) rowMin = curr[j];
            }
            if (rowMin > limit) return limit + 1;
            prev = curr;
        }
        return prev[b.Length];
    }
}

public static partial class ListingTitle
{
    [GeneratedRegex(@"\[([^\]]*)\]|\(([^)]*)\)|\{([^}]*)\}")]
    private static partial Regex BracketRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRegex();

    private static readonly Regex[] LeadingPatterns =
    [
        new(@"^\s*[A-Za-z]{2,3}\s*[|:]\s*", RegexOptions.Compiled),
        new(@"^\s*[\(\[][^\)\]]{1,12}[\)\]]\s*:?\s*", RegexOptions.Compiled),
        new(@"^\s*[|:·•\-–]\s*", RegexOptions.Compiled),
    ];

    public static string? BracketedGame(string title)
    {
        foreach (Match m in BracketRegex().Matches(title))
        {
            for (int g = 1; g <= 3; g++)
            {
                if (!m.Groups[g].Success) continue;
                var inside = m.Groups[g].Value.Trim();
                if (GuideText.HasVersus(inside)) return inside;
            }
        }
        return null;
    }

    public static (string Title, string? Channel) Parts(string title)
    {
        if (BracketedGame(title) is not { } game) return (Tidy(title), null);
        var rest = title
            .Replace("[" + game + "]", " ")
            .Replace("(" + game + ")", " ")
            .Replace("{" + game + "}", " ");
        var channel = Tidy(rest);
        return (Tidy(game), string.IsNullOrEmpty(channel) ? null : channel);
    }

    public static string Tidy(string text)
    {
        var result = text;
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var p in LeadingPatterns)
            {
                var next = p.Replace(result, "");
                if (next != result && !string.IsNullOrWhiteSpace(next))
                {
                    result = next;
                    changed = true;
                }
            }
        }
        return SpaceRegex().Replace(result, " ").Trim(' ', '|', ':', '·', '•', '-', '–');
    }
}

public static partial class ListingDates
{
    public sealed record Found(DateTimeOffset Date, bool Precise);

    private static readonly string[] Months =
        ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    private const string MonthPattern = @"(?:jan|feb|mar|apr|may|jun|jul|aug|sep|sept|oct|nov|dec)[a-z]*\.?";
    private const string TimePattern = @"(?:\s*(?:·|,|at|-|–)?\s*(\d{1,2})[:.h](\d{2}))?";
    private const string ZonePattern = @"(?:\s*(utc|gmt|z\b))?";

    private static readonly (Regex Regex, int Day, int Month, int Year, bool MonthName)[] Patterns =
    [
        (new(@"\b(\d{4})-(\d{1,2})-(\d{1,2})(?:[t\s]+(\d{1,2}):(\d{2}))?" + ZonePattern, RegexOptions.IgnoreCase | RegexOptions.Compiled), 3, 2, 1, false),
        (new(@"\b(?:[a-z]{3,9},?\s+)?(\d{1,2})(?:st|nd|rd|th)?\s+(" + MonthPattern + @")(?:\s+(\d{4}))?" + TimePattern + ZonePattern, RegexOptions.IgnoreCase | RegexOptions.Compiled), 1, 2, 3, true),
        (new(@"\b(" + MonthPattern + @")\s+(\d{1,2})(?:st|nd|rd|th)?(?:,?\s+(\d{4}))?" + TimePattern + ZonePattern, RegexOptions.IgnoreCase | RegexOptions.Compiled), 2, 1, 3, true),
        (new(@"\b(\d{1,2})[/.](\d{1,2})(?:[/.](\d{2,4}))?\.?(?!\d)" + TimePattern + ZonePattern, RegexOptions.IgnoreCase | RegexOptions.Compiled), 1, 2, 3, false),
    ];

    [GeneratedRegex(@"\b\d{1,2}[:.h]\d{2}\b\s*(?:utc|gmt|[ap]m)?", RegexOptions.IgnoreCase)]
    private static partial Regex BareTimeRegex();

    public static Found? Find(string text, DateTimeOffset near, DateTimeOffset? now = null)
    {
        var currentNow = now ?? DateTimeOffset.UtcNow;
        foreach (var pat in Patterns)
        {
            var m = pat.Regex.Match(text);
            if (!m.Success) continue;

            string? Group(int idx) => idx > 0 && idx < m.Groups.Count && m.Groups[idx].Success ? m.Groups[idx].Value : null;

            int? day = int.TryParse(Group(pat.Day), out int d) ? d : null;
            int? month;
            if (pat.MonthName)
            {
                var name = (Group(pat.Month) ?? "").ToLowerInvariant();
                var pfx = name.Length >= 3 ? name[..3] : name;
                int mIdx = Array.IndexOf(Months, pfx);
                month = mIdx >= 0 ? mIdx + 1 : null;
            }
            else
            {
                month = int.TryParse(Group(pat.Month), out int mn) ? mn : null;
            }

            if (!pat.MonthName && pat.Year != 1 && day.HasValue && month.HasValue && month > 12 && day <= 12)
                (day, month) = (month, day);

            if (!day.HasValue || !month.HasValue || day < 1 || day > 31 || month < 1 || month > 12) continue;

            int extra = m.Groups.Count;
            int? hour = int.TryParse(Group(extra - 3), out int h) ? h : null;
            int? minute = int.TryParse(Group(extra - 2), out int min) ? min : null;
            bool zoned = Group(extra - 1) is not null;

            int? year = int.TryParse(Group(pat.Year), out int y) ? y : null;
            if (year is < 100) year += 2000;
            if (!year.HasValue)
            {
                int refYear = near.UtcDateTime.Year;
                year = new[] { refYear - 1, refYear, refYear + 1 }
                    .OrderBy(cand => MakeUtc(cand, month.Value, day.Value, 12, 0) is { } dt
                        ? Math.Abs((dt - near).TotalSeconds)
                        : double.PositiveInfinity)
                    .First();
            }

            if (MakeUtc(year.Value, month.Value, day.Value, hour ?? 12, minute ?? 0) is not { } found) continue;
            bool writtenInUtc = pat.MonthName && Group(pat.Year) is not null;
            return new Found(found, hour.HasValue && (zoned || writtenInUtc));
        }

        var lower = text.ToLowerInvariant();
        foreach (var (word, offset) in new[] { ("today", 0), ("tonight", 0), ("tomorrow", 1) })
        {
            if (!lower.Contains(word, StringComparison.Ordinal)) continue;
            var day = new DateTimeOffset(currentNow.UtcDateTime.Date.AddDays(offset), TimeSpan.Zero);
            return new Found(day.AddHours(12), false);
        }
        return null;
    }

    public static string RemovingDates(string text)
    {
        var result = text;
        foreach (var pat in Patterns) result = pat.Regex.Replace(result, " ");
        return BareTimeRegex().Replace(result, " ");
    }

    private static DateTimeOffset? MakeUtc(int year, int month, int day, int hour, int minute)
    {
        try
        {
            return new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero);
        }
        catch { return null; }
    }
}
