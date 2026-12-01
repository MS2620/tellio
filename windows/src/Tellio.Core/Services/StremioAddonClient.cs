using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;

namespace Tellio.Core.Services;

public sealed record AddonManifest(
    string Id,
    string Name,
    string? Version,
    string? Description,
    List<string>? Types,
    List<AddonCatalogue>? Catalogs);

public sealed record AddonCatalogue(
    string Type,
    string Id,
    string? Name,
    List<AddonCatalogue.ExtraItem>? Extra,
    List<string>? ExtraSupported,
    List<string>? ExtraRequired)
{
    public sealed record ExtraItem(string Name, bool? IsRequired);

    [JsonIgnore]
    public bool SupportsSearch =>
        (Extra ?? []).Any(e => e.Name == "search") || (ExtraSupported ?? []).Contains("search");

    [JsonIgnore]
    public bool NeedsExtra =>
        (Extra ?? []).Any(e => e.IsRequired == true) || (ExtraRequired is { Count: > 0 });
}

public sealed record StremioMeta(string Id, string? Type, string? Name, string? Description);

public sealed record StremioStream(
    string? Name,
    string? Title,
    string? Description,
    string? Url,
    string? InfoHash,
    StremioStream.BehaviorHintsModel? BehaviorHints)
{
    public sealed record BehaviorHintsModel(BehaviorHintsModel.ProxyHeadersModel? ProxyHeaders)
    {
        public sealed record ProxyHeadersModel(Dictionary<string, string>? Request);
    }

    [JsonIgnore]
    public Dictionary<string, string> RequestHeaders => BehaviorHints?.ProxyHeaders?.Request ?? [];

    [JsonIgnore]
    public Uri? PlayableUrl
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Url)) return null;
            if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri)) return null;
            var scheme = uri.Scheme.ToLowerInvariant();
            return scheme is "http" or "https" ? uri : null;
        }
    }

    [JsonIgnore]
    public string Headline => (Name ?? "Stream").Replace("\n", " · ");

    [JsonIgnore]
    public int Resolution
    {
        get
        {
            var details = string.Join(" ", new[] { Title, Description }.Where(s => !string.IsNullOrEmpty(s)));
            foreach (var source in new[] { Name ?? "", details })
            {
                if (DetectResolution(source) is { } found) return found;
            }
            return 0;
        }
    }

    public static int? DetectResolution(string text)
    {
        var plain = text.Normalize(NormalizationForm.FormKD).ToLowerInvariant();
        var words = new HashSet<string>(
            SplitAlphaNum(plain),
            StringComparer.Ordinal);
        bool Has(params string[] labels) => labels.Any(words.Contains);

        if (Has("2160p", "2160", "4k", "uhd", "2160i")) return 2160;
        if (Has("1440p", "1440", "2k", "qhd")) return 1440;
        if (Has("1080p", "1080", "1080i", "fhd")) return 1080;
        if (Has("720p", "720", "hd")) return 720;
        if (Has("576p", "576", "480p", "480", "sd")) return 480;
        return null;
    }

    private static IEnumerable<string> SplitAlphaNum(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0)
            {
                yield return sb.ToString();
                sb.Clear();
            }
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    [JsonIgnore]
    public string Detail => (Title ?? Description ?? "").Replace("\n", "  ");
}

public sealed record StremioSubtitle(string? Id, string Url, string? Lang);

public sealed record AddonSubtitle(string Id, string AddonName, Uri Url, string Language, string LanguageName);

public sealed record FoundStream(Guid Id, string AddonName, StremioStream Stream)
{
    public FoundStream(string addonName, StremioStream stream) : this(Guid.NewGuid(), addonName, stream) { }
}

public sealed class StremioAddonClient(Uri manifestUrl)
{
    public Uri ManifestUrl { get; } = manifestUrl;

    private string Base => ManifestUrl.AbsoluteUri[..^"/manifest.json".Length];

    public static Uri? Normalize(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith("stremio://", StringComparison.OrdinalIgnoreCase))
            s = "https://" + s["stremio://".Length..];
        if (!s.EndsWith("/manifest.json", StringComparison.Ordinal))
        {
            s = s.TrimEnd('/') + "/manifest.json";
        }
        return Uri.TryCreate(s, UriKind.Absolute, out var uri) ? uri : null;
    }

    public async Task<AddonManifest> GetManifestAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, ManifestUrl);
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, ct: ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
        var version = root.TryGetProperty("version", out var vEl) ? vEl.GetString() : null;
        var desc = root.TryGetProperty("description", out var dEl) ? dEl.GetString() : null;
        var types = root.TryGetProperty("types", out var tEl) && tEl.ValueKind == JsonValueKind.Array
            ? tEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : null;
        List<AddonCatalogue>? catalogs = null;
        if (root.TryGetProperty("catalogs", out var cEl) && cEl.ValueKind == JsonValueKind.Array)
        {
            catalogs = [];
            foreach (var item in cEl.EnumerateArray())
            {
                try
                {
                    var cat = item.Deserialize<AddonCatalogue>(TellioJson.Default);
                    if (cat is not null) catalogs.Add(cat);
                }
                catch { }
            }
        }
        return new AddonManifest(id, name, version, desc, types, catalogs);
    }

    private sealed record StreamResponse(List<StremioStream>? Streams);
    private sealed record SubtitlesResponse(List<StremioSubtitle>? Subtitles);

    public async Task<List<StremioStream>> StreamsAsync(string type, string id, CancellationToken ct = default)
    {
        var url = $"{Base}/stream/{type}/{UrlEncoding.PathEncode(id)}.json";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        var resp = JsonSerializer.Deserialize<StreamResponse>(bytes, TellioJson.Default);
        return resp?.Streams ?? [];
    }

    public async Task<List<StremioMeta>> CatalogAsync(string type, string id, string? search, CancellationToken ct = default)
    {
        var path = $"{Base}/catalog/{UrlEncoding.PathEncode(type)}/{UrlEncoding.PathEncode(id)}";
        if (search is not null) path += $"/search={UrlEncoding.PathEncode(search)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, path + ".json");
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(bytes);
        if (!doc.RootElement.TryGetProperty("metas", out var metasEl) || metasEl.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<StremioMeta>();
        foreach (var m in metasEl.EnumerateArray())
        {
            try
            {
                var meta = m.Deserialize<StremioMeta>(TellioJson.Default);
                if (meta is not null && !string.IsNullOrEmpty(meta.Id)) list.Add(meta);
            }
            catch { }
        }
        return list;
    }

    public async Task<List<StremioSubtitle>> SubtitlesAsync(string type, string id, CancellationToken ct = default)
    {
        var url = $"{Base}/subtitles/{type}/{id}.json";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
        var resp = JsonSerializer.Deserialize<SubtitlesResponse>(bytes, TellioJson.Default);
        return resp?.Subtitles ?? [];
    }

    public static async Task<List<AddonSubtitle>> SubtitlesAsync(
        IReadOnlyList<AddonEntry> addons,
        string type,
        string id,
        string preferredLanguage,
        CancellationToken ct = default)
    {
        var tasks = addons.Select(async addon =>
        {
            if (!Uri.TryCreate(addon.ManifestURL, UriKind.Absolute, out var manifest))
                return [];
            List<StremioSubtitle> list;
            try
            {
                list = await new StremioAddonClient(manifest).SubtitlesAsync(type, id, ct).ConfigureAwait(false);
            }
            catch
            {
                return [];
            }

            var mapped = new List<AddonSubtitle>();
            for (int i = 0; i < list.Count; i++)
            {
                var sub = list[i];
                if (!Uri.TryCreate(sub.Url, UriKind.Absolute, out var subUri)) continue;
                var code = sub.Lang ?? "und";
                mapped.Add(new AddonSubtitle(
                    $"{addon.ManifestURL}#{sub.Id ?? i.ToString()}",
                    addon.Name,
                    subUri,
                    code,
                    LanguageName(code)));
            }
            return mapped;
        });

        var chunks = await Task.WhenAll(tasks).ConfigureAwait(false);
        var found = chunks.SelectMany(c => c).ToList();
        var preferred = LanguageName(preferredLanguage);

        found.Sort((a, b) =>
        {
            bool pa = a.LanguageName == preferred, pb = b.LanguageName == preferred;
            if (pa != pb) return pa ? -1 : 1;
            return string.Compare(a.LanguageName, b.LanguageName, L10n.DisplayCulture, CompareOptions.IgnoreCase);
        });
        return found;
    }

    private static readonly Dictionary<string, string> Iso639_2Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eng"] = "en", ["por"] = "pt", ["pob"] = "pt-BR", ["spa"] = "es",
        ["fre"] = "fr", ["fra"] = "fr", ["ger"] = "de", ["deu"] = "de",
        ["ita"] = "it", ["dut"] = "nl", ["nld"] = "nl", ["pol"] = "pl",
        ["rum"] = "ro", ["ron"] = "ro", ["gre"] = "el", ["ell"] = "el",
        ["chi"] = "zh", ["zho"] = "zh", ["cze"] = "cs", ["ces"] = "cs",
    };

    public static string LanguageName(string code)
    {
        if (Iso639_2Map.TryGetValue(code, out var mapped))
            return L10n.LanguageName(mapped);
        try
        {
            var c = CultureInfo.GetCultureInfo(code);
            if (!c.DisplayName.StartsWith("Unknown", StringComparison.OrdinalIgnoreCase))
                return L10n.LanguageName(code);
        }
        catch { }
        return code.ToUpperInvariant();
    }
}

public sealed class AddonManifests
{
    public static AddonManifests Shared { get; } = new();

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<string, (DateTimeOffset Date, AddonManifest Value)> _cache = new();

    public async Task<AddonManifest?> GetManifestAsync(Uri url, CancellationToken ct = default)
    {
        var key = url.AbsoluteUri;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cache.TryGetValue(key, out var cached) && DateTimeOffset.UtcNow - cached.Date < TimeSpan.FromHours(1))
                return cached.Value;
        }
        finally { _lock.Release(); }

        try
        {
            var manifest = await new StremioAddonClient(url).GetManifestAsync(ct).ConfigureAwait(false);
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try { _cache[key] = (DateTimeOffset.UtcNow, manifest); }
            finally { _lock.Release(); }
            return manifest;
        }
        catch
        {
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try { return _cache.TryGetValue(key, out var cached) ? cached.Value : null; }
            finally { _lock.Release(); }
        }
    }
}
