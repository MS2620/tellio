using System.Text.RegularExpressions;

namespace Tellio.Core.Domain;

public static partial class QualitySort
{
    private const string Separator = "#quality=";

    public static HashSet<string> ActiveCategoryIDs { get; set; } = [];
    public static Dictionary<long, string> ActiveCustomNames { get; set; } = [];

    [GeneratedRegex(@"^\s*\|?\s*([A-Za-z]{2,3})\s*[|:]")]
    private static partial Regex CountryTagRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(4K|UHD|FHD|HD\+|HD|SD|HEVC)(?![A-Za-z0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex QualityWordRegex();

    [GeneratedRegex(@"\(\s*\)|\[\s*\]")]
    private static partial Regex EmptyBracketsRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"^\s*\|?\s*[A-Z]{2,3}\s*\|\s*")]
    private static partial Regex GenericTagPrefixRegex();

    public static string FolderId(string category, ChannelQuality quality) =>
        $"{category}{Separator}{quality.WireValue()}";

    public static (string Category, ChannelQuality Quality)? ParseFolderId(string id)
    {
        int idx = id.IndexOf(Separator, StringComparison.Ordinal);
        if (idx < 0) return null;
        var cat = id[..idx];
        var rawQ = id[(idx + Separator.Length)..];
        return rawQ switch
        {
            "uhd" => (cat, ChannelQuality.Uhd),
            "fhd" => (cat, ChannelQuality.Fhd),
            "hd" => (cat, ChannelQuality.Hd),
            "sd" => (cat, ChannelQuality.Sd),
            _ => null
        };
    }

    public static string BaseCategory(string id) => ParseFolderId(id)?.Category ?? id;

    public static string? Joined(params string?[] parts)
    {
        var nonEmpty = parts.Where(p => !string.IsNullOrEmpty(p)).ToArray();
        return nonEmpty.Length == 0 ? null : string.Join(" · ", nonEmpty);
    }

    public static string? CountryTagOfGroup(string name)
    {
        var match = CountryTagRegex().Match(name);
        return match.Success ? match.Groups[1].Value : null;
    }

    public static (string Name, ChannelQuality Quality, bool Hevc) Tidy(string name, string? groupTag)
    {
        var text = name;
        if (!string.IsNullOrEmpty(groupTag))
        {
            var escaped = Regex.Escape(groupTag);
            text = Regex.Replace(text, $@"^\s*\|?\s*{escaped}\s*[|:]\s*", "", RegexOptions.IgnoreCase);
        }
        else
        {
            text = GenericTagPrefixRegex().Replace(text, "");
        }

        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in QualityWordRegex().Matches(text))
        {
            found.Add(m.Groups[1].Value.ToUpperInvariant());
        }

        ChannelQuality quality;
        if (found.Contains("4K") || found.Contains("UHD")) quality = ChannelQuality.Uhd;
        else if (found.Contains("FHD")) quality = ChannelQuality.Fhd;
        else if (found.Contains("HD") || found.Contains("HD+")) quality = ChannelQuality.Hd;
        else quality = ChannelQuality.Sd;

        text = QualityWordRegex().Replace(text, "");
        text = EmptyBracketsRegex().Replace(text, "");
        text = MultiSpaceRegex().Replace(text, " ");
        text = text.Trim(' ', '|', ':', '-', '–', '_', '/');
        if (string.IsNullOrEmpty(text)) text = name.Trim();

        return (text, quality, found.Contains("HEVC"));
    }

    public static string BaseGroupName(string name)
    {
        var text = QualityWordRegex().Replace(name, "");
        text = EmptyBracketsRegex().Replace(text, "");
        text = MultiSpaceRegex().Replace(text, " ");
        text = text.Trim(' ', '|', ':', '-', '–', '_', '/');
        return string.IsNullOrEmpty(text) ? name : text;
    }

    public static List<(List<string> Ids, string Name)> TwinGroups(IEnumerable<XtreamCategory> categories)
    {
        var order = new List<string>();
        var byKey = new Dictionary<string, (List<string> Ids, string Name)>();
        foreach (var category in categories)
        {
            var name = BaseGroupName(category.Name);
            var key = name.ToLowerInvariant();
            if (!byKey.TryGetValue(key, out var tuple))
            {
                order.Add(key);
                tuple = ([], name);
                byKey[key] = tuple;
            }
            tuple.Ids.Add(category.Id);
        }
        return order.Select(k => byKey[k]).ToList();
    }

    public static Dictionary<string, (string Lead, string Name)> MergedGroups(
        IEnumerable<XtreamCategory> categories,
        ISet<string> chosen)
    {
        var result = new Dictionary<string, (string Lead, string Name)>();
        foreach (var twins in TwinGroups(categories))
        {
            var picked = twins.Ids.Where(chosen.Contains).ToList();
            if (picked.Count == 0) continue;
            var lead = picked[0];
            foreach (var id in picked) result[id] = (lead, twins.Name);
        }
        return result;
    }

    public static List<XtreamChannel> Apply(
        IReadOnlyList<XtreamChannel> channels,
        ISet<string> chosen,
        IReadOnlyDictionary<long, string> customNames,
        IReadOnlyList<XtreamCategory> categories)
    {
        if (chosen.Count == 0 && customNames.Count == 0) return [.. channels];

        var groupNames = new Dictionary<string, string>();
        foreach (var c in categories) groupNames.TryAdd(c.Id, c.Name);

        var merged = MergedGroups(categories, chosen);
        var tags = new Dictionary<string, string?>();
        var hevc = new HashSet<long>();
        var result = new List<XtreamChannel>(channels.Count);

        foreach (var channel in channels)
        {
            if (channel.CategoryID is null || !merged.TryGetValue(channel.CategoryID, out var group))
            {
                result.Add(channel);
                continue;
            }
            if (!tags.TryGetValue(channel.CategoryID, out var tag))
            {
                tag = groupNames.TryGetValue(channel.CategoryID, out var gn) ? CountryTagOfGroup(gn) : null;
                tags[channel.CategoryID] = tag;
            }
            var tidied = Tidy(channel.ProviderName, tag);
            var copy = channel with
            {
                OriginalName = channel.ProviderName,
                Name = tidied.Name,
                Quality = tidied.Quality,
                FolderGroupID = group.Lead,
                FolderName = $"{group.Name} {tidied.Quality.Label()}",
                GuideKey = $"{(tag ?? "").ToLowerInvariant()}|{tidied.Name.ToLowerInvariant()}"
            };
            if (tidied.Hevc) hevc.Add(channel.Id);
            result.Add(copy);
        }

        if (hevc.Count > 0)
        {
            var perFolder = new Dictionary<string, int>();
            foreach (var ch in result)
            {
                if (ch.FolderGroupID is null) continue;
                var slot = FolderSlot(ch);
                perFolder[slot] = perFolder.GetValueOrDefault(slot) + 1;
            }
            for (int i = 0; i < result.Count; i++)
            {
                if (hevc.Contains(result[i].Id) && perFolder.GetValueOrDefault(FolderSlot(result[i])) > 1)
                {
                    result[i] = result[i] with { Name = result[i].Name + " · HEVC" };
                }
            }
        }

        if (customNames.Count > 0)
        {
            for (int i = 0; i < result.Count; i++)
            {
                if (!customNames.TryGetValue(result[i].Id, out var custom)) continue;
                result[i] = result[i] with
                {
                    OriginalName = result[i].OriginalName ?? result[i].Name,
                    Name = custom
                };
            }
        }

        return result;
    }

    private static string FolderSlot(XtreamChannel ch) =>
        $"{ch.FolderGroupID ?? ""}|{ch.Quality?.WireValue() ?? ""}|{ch.Name.ToLowerInvariant()}";

    public static Dictionary<long, List<long>> GuideTwins(IEnumerable<XtreamChannel> channels)
    {
        var byKey = new Dictionary<string, List<long>>();
        foreach (var ch in channels)
        {
            if (ch.GuideKey is null) continue;
            if (!byKey.TryGetValue(ch.GuideKey, out var list))
            {
                list = [];
                byKey[ch.GuideKey] = list;
            }
            list.Add(ch.Id);
        }
        var result = new Dictionary<long, List<long>>();
        foreach (var ids in byKey.Values)
        {
            if (ids.Count <= 1) continue;
            foreach (var id in ids)
                result[id] = ids.Where(x => x != id).ToList();
        }
        return result;
    }

    public static List<XtreamChannel> ApplyCustomNames(IReadOnlyList<XtreamChannel> channels)
    {
        var names = ActiveCustomNames;
        if (names.Count == 0) return [.. channels];
        return channels.Select(ch => names.TryGetValue(ch.Id, out var custom)
            ? ch with { OriginalName = ch.ProviderName, Name = custom }
            : ch).ToList();
    }
}
