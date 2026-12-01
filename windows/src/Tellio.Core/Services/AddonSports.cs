using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;

namespace Tellio.Core.Services;

public sealed record AddonSportsHit(
    string Id,
    string AddonName,
    string Title,
    AddonSportsHit.Kind HitKind,
    StremioStream Stream)
{
    public enum Kind { Game, Channel, SportChannel }

    public string DisplayTitle => ListingTitle.Parts(Title).Title;
    public string? Channel => ListingTitle.Parts(Title).Channel;

    public string? StreamLabel
    {
        get
        {
            var listing = GuideText.Phrase(Title);
            List<string> Usable(string? text)
            {
                var list = new List<string>();
                foreach (var line in (text ?? "").Split('\n'))
                {
                    var cleaned = Cleaned(line, AddonName);
                    var phrase = GuideText.Phrase(cleaned);
                    if (string.IsNullOrEmpty(phrase) || phrase == listing
                        || (listing.Contains(phrase, StringComparison.Ordinal) && phrase.Length >= 4)
                        || phrase.StartsWith("tip ", StringComparison.Ordinal))
                        continue;
                    list.Add(cleaned);
                }
                return list;
            }

            var lines = Usable(Stream.Name);
            if (lines.Count == 0) lines = Usable(Stream.Title).Concat(Usable(Stream.Description)).ToList();
            var label = string.Join(" · ", lines.Take(2));
            if (label.Length > 60) label = label[..59] + "…";
            if (QualityLabel is { } q && !GuideText.Normalize(label).Contains(" " + GuideText.Phrase(q) + " ", StringComparison.Ordinal))
                label = string.IsNullOrEmpty(label) ? q : $"{q} · {label}";
            return string.IsNullOrEmpty(label) ? null : label;
        }
    }

    private string? QualityLabel
    {
        get
        {
            int lines = Stream.Resolution;
            if (lines == 0)
            {
                var words = GuideText.Phrase(Title).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                if (words.Overlaps(["4k", "uhd", "2160p"])) lines = 2160;
                else if (words.Overlaps(["fhd", "1080p", "1080"])) lines = 1080;
                else if (words.Overlaps(["hd", "720p"])) lines = 720;
            }
            return lines > 0 ? (lines == 2160 ? "4K" : $"{lines}p") : null;
        }
    }

    private static string Cleaned(string line, string addonName)
    {
        var sb = new StringBuilder();
        foreach (var rune in line.EnumerateRunes())
        {
            var cat = Rune.GetUnicodeCategory(rune);
            bool isEmoji = cat == UnicodeCategory.OtherSymbol && rune.Value >= 0x2100
                || rune.Value is 0xFE0F or 0x200D
                || (rune.Value >= 0x1F000 && rune.Value <= 0x1FFFF);
            if (!isEmoji) sb.Append(rune.ToString());
        }
        var text = sb.ToString();
        if (!string.IsNullOrEmpty(addonName))
            text = text.Replace(addonName, " ", StringComparison.OrdinalIgnoreCase);
        return Regex.Replace(text, @"\s+", " ").Trim(' ', '|', ':', '·', '•', '-', '–', ',');
    }

    public string ChooserLabel(int number) =>
        $"{StreamLabel ?? L10n.Format("Source {0}", number)} · {AddonName}";
}

public sealed record AddonSportsGroup(List<AddonSportsHit> Hits)
{
    public string Id => Hits[0].Id;
    public AddonSportsHit First => Hits[0];
    public string Title => First.DisplayTitle;
    public AddonSportsHit.Kind HitKind => First.HitKind;

    public string Subtitle
    {
        get
        {
            var names = new List<string>();
            foreach (var h in Hits) if (!names.Contains(h.AddonName)) names.Add(h.AddonName);
            var detail = Hits.Count > 1
                ? L10n.Format("{0} sources · {1}", Hits.Count, string.Join(", ", names))
                : string.Join(" · ", new[] { First.StreamLabel, First.AddonName }.Where(s => !string.IsNullOrEmpty(s)));
            return string.Join(" · ", new[] { First.Channel, detail }.Where(s => !string.IsNullOrEmpty(s)));
        }
    }
}

public static class AddonSports
{
    public static readonly TimeSpan AddonTimeout = TimeSpan.FromSeconds(20);
    private const int ConcurrentRequests = 6;

    public static List<AddonSportsGroup> Grouped(IReadOnlyList<AddonSportsHit> hits)
    {
        static string Key(AddonSportsHit h) =>
            GuideText.Phrase(h.DisplayTitle) + "|" + GuideText.Phrase(h.Channel ?? "");

        var groups = new List<List<AddonSportsHit>>();
        foreach (var hit in hits)
        {
            var hk = Key(hit);
            int idx = groups.FindIndex(g => g[0].HitKind == hit.HitKind && Key(g[0]) == hk);
            if (idx >= 0) groups[idx].Add(hit);
            else groups.Add([hit]);
        }
        return groups.Select(g => new AddonSportsGroup(g)).ToList();
    }

    public static (List<AddonSportsGroup> Matches, List<AddonSportsGroup> Maybe) Sections(IReadOnlyList<AddonSportsHit> hits)
    {
        var matches = Grouped(hits.Where(h => h.HitKind != AddonSportsHit.Kind.SportChannel).ToList());
        var maybe = matches.Count == 0
            ? Grouped(hits.Where(h => h.HitKind == AddonSportsHit.Kind.SportChannel).ToList())
            : [];
        return (matches, maybe);
    }

    public static async Task SearchAsync(
        Fixture fixture,
        IReadOnlyList<AddonEntry> addons,
        IReadOnlyList<string> channelNames,
        Action<List<AddonSportsHit>, int> progress,
        CancellationToken ct = default)
    {
        var teams = TeamSides(fixture);
        var channels = fixture.Broadcasts.Concat(channelNames)
            .Select(GuideText.Phrase)
            .Where(s => s.Length >= 3)
            .Distinct()
            .ToList();

        var searched = addons
            .Select(a => Uri.TryCreate(a.ManifestURL, UriKind.Absolute, out var u) ? (Addon: a, Url: u) : default)
            .Where(x => x.Url is not null)
            .ToList();

        if ((teams.Count == 0 && channels.Count == 0) || searched.Count == 0)
        {
            progress([], 0);
            return;
        }

        var allHits = new List<AddonSportsHit>();
        int remaining = searched.Count;
        var lockObj = new object();

        var tasks = searched.Select(async item =>
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(AddonTimeout);
            List<AddonSportsHit> found;
            try
            {
                found = await SearchAddonAsync(item.Addon, item.Url!, fixture, teams, channels, timeoutCts.Token).ConfigureAwait(false);
            }
            catch
            {
                found = [];
            }

            lock (lockObj)
            {
                allHits.AddRange(found);
                remaining--;
                progress(Sorted(allHits, addons), remaining);
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public static List<AddonSportsHit> Merged(IReadOnlyList<AddonSportsHit> hits, IReadOnlyList<AddonSportsHit> earlier)
    {
        var ids = hits.Select(h => h.Id).ToHashSet();
        return hits.Concat(earlier.Where(e => !ids.Contains(e.Id))).ToList();
    }

    private static List<AddonSportsHit> Sorted(List<AddonSportsHit> hits, IReadOnlyList<AddonEntry> addons)
    {
        var order = new Dictionary<string, int>();
        for (int i = 0; i < addons.Count; i++) order.TryAdd(addons[i].Name, i);
        static int Rank(AddonSportsHit.Kind k) => k switch
        {
            AddonSportsHit.Kind.Game => 0,
            AddonSportsHit.Kind.Channel => 1,
            _ => 2
        };

        return hits.OrderBy(h => Rank(h.HitKind)).ThenBy(h => order.GetValueOrDefault(h.AddonName, 0)).ToList();
    }

    private static async Task<List<StremioMeta>[]> FetchBatchedAsync(List<Func<Task<List<StremioMeta>>>> requests, CancellationToken ct)
    {
        var results = new List<StremioMeta>[requests.Count];
        for (int start = 0; start < requests.Count && !ct.IsCancellationRequested; start += ConcurrentRequests)
        {
            int count = Math.Min(ConcurrentRequests, requests.Count - start);
            var batchTasks = Enumerable.Range(start, count).Select(async idx =>
            {
                results[idx] = await requests[idx]().ConfigureAwait(false);
            });
            await Task.WhenAll(batchTasks).ConfigureAwait(false);
        }
        for (int i = 0; i < results.Length; i++) results[i] ??= [];
        return results;
    }

    public static async Task<bool> HasLiveCataloguesAsync(IReadOnlyList<AddonEntry> addons, CancellationToken ct = default)
    {
        foreach (var addon in addons)
        {
            if (!Uri.TryCreate(addon.ManifestURL, UriKind.Absolute, out var uri)) continue;
            var manifest = await AddonManifests.Shared.GetManifestAsync(uri, ct).ConfigureAwait(false);
            if (manifest is not null && LiveCatalogues(manifest).Count > 0) return true;
        }
        return false;
    }

    private static async Task<List<AddonSportsHit>> SearchAddonAsync(
        AddonEntry addon,
        Uri url,
        Fixture fixture,
        List<(ListingMatcher.Team Home, ListingMatcher.Team Away)> teams,
        List<string> channels,
        CancellationToken ct)
    {
        var manifest = await AddonManifests.Shared.GetManifestAsync(url, ct).ConfigureAwait(false);
        if (manifest is null) return [];
        var catalogues = LiveCatalogues(manifest);
        if (catalogues.Count == 0) return [];
        var client = new StremioAddonClient(url);

        var names = teams.SelectMany(t => new[] { t.Home.Names.FirstOrDefault(), t.Away.Names.FirstOrDefault() })
            .Where(s => s is not null).Cast<string>();
        var queries = names.Concat(channels.Take(4)).Distinct().ToList();

        var requests = new List<Func<Task<List<StremioMeta>>>>();
        var whole = new Dictionary<int, string>();
        foreach (var cat in catalogues)
        {
            if (cat.SupportsSearch)
            {
                foreach (var q in queries)
                    requests.Add(async () => { try { return await client.CatalogAsync(cat.Type, cat.Id, q, ct).ConfigureAwait(false); } catch { return []; } });
            }
            if (!cat.NeedsExtra)
            {
                whole[requests.Count] = $"{cat.Type}|{cat.Id}";
                requests.Add(async () => { try { return await client.CatalogAsync(cat.Type, cat.Id, null, ct).ConfigureAwait(false); } catch { return []; } });
            }
        }

        var results = await FetchBatchedAsync(requests, ct).ConfigureAwait(false);
        if (ct.IsCancellationRequested) return [];

        var found = new Dictionary<string, (StremioMeta Meta, AddonSportsHit.Kind Kind)>();
        var listed = new Dictionary<string, List<StremioMeta>>();
        for (int i = 0; i < results.Length; i++)
        {
            if (whole.TryGetValue(i, out var wid)) listed[wid] = results[i];
            foreach (var meta in results[i])
            {
                if (!found.ContainsKey(meta.Id) && Match(meta, teams, channels) is { } k)
                    found[meta.Id] = (meta, k);
            }
        }

        found = NarrowGames(found, fixture);

        var sportLists = catalogues.Where(c => IsForSport(fixture, c) && !c.NeedsExtra).ToList();
        var broadcasterWords = fixture.Broadcasts
            .Select(b => GuideText.Phrase(b).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault())
            .Where(w => w is { Length: >= 3 })
            .Cast<string>()
            .ToHashSet();

        var candidates = new List<StremioMeta>();
        foreach (var cat in sportLists)
        {
            if (!listed.TryGetValue($"{cat.Type}|{cat.Id}", out var metas)) continue;
            foreach (var meta in metas)
            {
                var name = meta.Name ?? "";
                var text = GuideText.Normalize(name);
                if (found.ContainsKey(meta.Id) || GuideText.HasVersus(name) || text.Contains(" news ")
                    || candidates.Any(c => c.Id == meta.Id))
                    continue;
                candidates.Add(meta);
            }
        }

        bool ByBroadcaster(StremioMeta m)
        {
            var t = GuideText.Normalize(m.Name ?? "");
            return broadcasterWords.Any(w => t.Contains(" " + w + " ", StringComparison.Ordinal));
        }
        var ordered = candidates.Where(ByBroadcaster).Concat(candidates.Where(m => !ByBroadcaster(m))).Take(6);
        foreach (var m in ordered) found[m.Id] = (m, AddonSportsHit.Kind.SportChannel);

        var streamTasks = found.Take(12).Select(async kv =>
        {
            try
            {
                var streams = await client.StreamsAsync(kv.Value.Meta.Type ?? "tv", kv.Key, ct).ConfigureAwait(false);
                return streams.Select((s, idx) => s.PlayableUrl is null ? null
                    : new AddonSportsHit($"{addon.ManifestURL}|{kv.Key}|{idx}", addon.Name, kv.Value.Meta.Name ?? kv.Key, kv.Value.Kind, s))
                    .Where(h => h is not null).Cast<AddonSportsHit>().ToList();
            }
            catch { return []; }
        });
        return (await Task.WhenAll(streamTasks).ConfigureAwait(false)).SelectMany(x => x).ToList();
    }

    private static List<AddonCatalogue> LiveCatalogues(AddonManifest manifest) =>
        (manifest.Catalogs ?? []).Where(c =>
            c.Type.ToLowerInvariant() is not ("movie" or "series" or "anime")
            && (c.SupportsSearch || !c.NeedsExtra)).ToList();

    private static Dictionary<string, (StremioMeta Meta, AddonSportsHit.Kind Kind)> NarrowGames(
        Dictionary<string, (StremioMeta Meta, AddonSportsHit.Kind Kind)> found,
        Fixture fixture)
    {
        var games = found.Where(kv => kv.Value.Kind == AddonSportsHit.Kind.Game).ToList();
        if (games.Count == 0) return found;
        var from = fixture.Date.AddHours(-12);
        var until = fixture.LastsUntil.AddHours(12);
        var now = DateTimeOffset.UtcNow;
        bool onNow = now >= from && now <= until;

        var dated = new List<(string Id, DateTimeOffset? Date, bool Live)>();
        foreach (var (id, entry) in games)
        {
            var text = (entry.Meta.Name ?? "") + " " + (entry.Meta.Description ?? "");
            var foundDate = ListingDates.Find(text, fixture.Date);
            var date = foundDate?.Date;
            var slack = foundDate?.Precise == false ? TimeSpan.FromHours(24) : TimeSpan.Zero;
            if (date.HasValue && (date.Value < from - slack || date.Value > until + slack)) continue;
            bool isLiveNow = text.Contains("live now", StringComparison.OrdinalIgnoreCase);
            if (!date.HasValue && !onNow && isLiveNow) continue;
            dated.Add((id, date, onNow && isLiveNow));
        }

        HashSet<string> keep;
        if (dated.Any(d => d.Live))
            keep = dated.Where(d => d.Live).Select(d => d.Id).ToHashSet();
        else if (dated.Any(d => d.Date.HasValue))
        {
            var soonest = dated.Where(d => d.Date.HasValue).Min(d => d.Date!.Value);
            keep = dated.Where(d => !d.Date.HasValue || d.Date.Value == soonest).Select(d => d.Id).ToHashSet();
        }
        else
            keep = dated.Select(d => d.Id).ToHashSet();

        return found.Where(kv => kv.Value.Kind != AddonSportsHit.Kind.Game || keep.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    private static bool IsForSport(Fixture fixture, AddonCatalogue cat)
    {
        var sport = fixture.Id.Split('-').FirstOrDefault() ?? "";
        string[] words = sport switch
        {
            "soccer" => ["football", "soccer"],
            "cricket" => ["cricket"],
            "rugby" or SuperLeagueClient.Sport => ["rugby"],
            "football" => ["american football", "nfl"],
            "basketball" => ["basketball", "nba"],
            "hockey" => ["hockey", "nhl"],
            "baseball" => ["baseball", "mlb"],
            "f1" => ["motor", "f1", "formula"],
            _ => []
        };
        if (words.Length == 0) return false;
        var text = GuideText.Normalize((cat.Name ?? "") + " " + cat.Id.Replace("_", " "));
        if (sport == "soccer" && text.Contains(" american ", StringComparison.Ordinal)) return false;
        return words.Any(w => text.Contains(" " + w + " ", StringComparison.Ordinal));
    }

    private static List<(ListingMatcher.Team Home, ListingMatcher.Team Away)> TeamSides(Fixture fixture)
    {
        ListingMatcher.Team? MakeTeam(Fixture.Side? side)
        {
            if (side is null) return null;
            var full = GuideText.Phrase(side.Name);
            var others = TeamNames.Aliases(side.Name, side.Aliases).Where(a => a != full).OrderByDescending(a => a.Length);
            var names = new[] { full }.Concat(others).Where(n => n.Length >= 3).ToList();
            return names.Count == 0 ? null : new ListingMatcher.Team(names, side.Code);
        }
        var h = MakeTeam(fixture.Home);
        var a = MakeTeam(fixture.Away);
        return h is not null && a is not null ? [(h, a)] : [];
    }

    private static AddonSportsHit.Kind? Match(
        StremioMeta meta,
        List<(ListingMatcher.Team Home, ListingMatcher.Team Away)> teams,
        List<string> channels)
    {
        var name = meta.Name ?? "";
        var text = GuideText.Normalize(name + " " + (meta.Description ?? ""));
        bool Has(string phrase) => text.Contains(" " + phrase + " ", StringComparison.Ordinal);

        foreach (var (home, away) in teams)
        {
            if (home.Names.Any(Has) && away.Names.Any(Has)) return AddonSportsHit.Kind.Game;
        }
        foreach (var (home, away) in teams)
        {
            if (ListingMatcher.IsMatch(name, home, away)) return AddonSportsHit.Kind.Game;
        }
        var title = GuideText.Phrase(name);
        foreach (var ch in channels)
        {
            if (title == ch || GuideText.Normalize(name).Contains(" " + ch + " ", StringComparison.Ordinal))
                return AddonSportsHit.Kind.Channel;
        }
        return null;
    }
}
