using System.IO.Compression;
using System.Text;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Storage;

namespace Tellio.Core.Services;

public sealed record M3UEntry(
    long Id,
    int? Number,
    string Name,
    string? Logo,
    string Group,
    string? GuideID,
    Uri Url);

public sealed class M3UPlaylist
{
    public List<M3UEntry> Entries { get; } = [];
    public List<string> Groups { get; } = [];
    public Uri? GuideUrl { get; set; }

    public static M3UPlaylist Parse(string text)
    {
        var playlist = new M3UPlaylist();
        var seenGroups = new HashSet<string>(StringComparer.Ordinal);
        var seenIds = new HashSet<long>();
        (string Name, Dictionary<string, string> Attributes, string? Group)? pending = null;
        int index = 0;

        foreach (var rawLine in text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith("#EXTM3U", StringComparison.Ordinal))
            {
                var attrs = Attributes(line);
                if ((attrs.TryGetValue("url-tvg", out var guide) || attrs.TryGetValue("x-tvg-url", out guide))
                    && !string.IsNullOrEmpty(guide))
                {
                    var first = guide.Split(',')[0].Trim();
                    if (Uri.TryCreate(first, UriKind.Absolute, out var guideUri))
                        playlist.GuideUrl = guideUri;
                }
            }
            else if (line.StartsWith("#EXTINF", StringComparison.Ordinal))
            {
                int comma = NameSeparator(line);
                var head = comma >= 0 ? line[..comma] : line;
                var name = comma >= 0 ? line[(comma + 1)..].Trim() : "";
                pending = (name, Attributes(head), null);
            }
            else if (line.StartsWith("#EXTGRP:", StringComparison.Ordinal))
            {
                if (pending is { } p)
                    pending = (p.Name, p.Attributes, line["#EXTGRP:".Length..].Trim());
            }
            else if (line.StartsWith('#'))
            {
                continue;
            }
            else if (pending is { } info)
            {
                pending = null;
                if (!Uri.TryCreate(line, UriKind.Absolute, out var uri) || !IsLive(uri)) continue;
                index++;
                var attrs = info.Attributes;
                var group = attrs.GetValueOrDefault("group-title") ?? info.Group ?? "";
                if (string.IsNullOrEmpty(group)) group = L10n.T("Other");
                var name = string.IsNullOrEmpty(info.Name) ? (attrs.GetValueOrDefault("tvg-name") ?? line) : info.Name;
                long id = StableId(line);
                if (!seenIds.Add(id)) continue;
                if (seenGroups.Add(group)) playlist.Groups.Add(group);
                var logo = attrs.TryGetValue("tvg-logo", out var l) && !string.IsNullOrEmpty(l) ? l : null;
                var guideId = (attrs.GetValueOrDefault("tvg-id") ?? "").Trim();
                int? chNo = attrs.TryGetValue("tvg-chno", out var rawNo) && int.TryParse(rawNo, out int n) ? n : index;
                playlist.Entries.Add(new M3UEntry(
                    id,
                    chNo,
                    name,
                    logo,
                    group,
                    string.IsNullOrEmpty(guideId) ? null : guideId,
                    uri));
            }
        }
        return playlist;
    }

    private static readonly HashSet<string> VodExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".avi", ".mov", ".m4v", ".wmv" };

    private static bool IsLive(Uri url)
    {
        var path = url.AbsolutePath.ToLowerInvariant();
        if (path.Contains("/movie/") || path.Contains("/series/")) return false;
        return !VodExtensions.Contains(Path.GetExtension(path));
    }

    private static int NameSeparator(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"') quoted = !quoted;
            if (c == ',' && !quoted) return i;
        }
        return -1;
    }

    private static Dictionary<string, string> Attributes(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int pos = 0;
        while (pos < text.Length)
        {
            int eq = text.IndexOf("=\"", pos, StringComparison.Ordinal);
            if (eq < 0) break;
            var before = text[pos..eq];
            int splitIdx = before.LastIndexOfAny([' ', '\t', ':']);
            var key = (splitIdx >= 0 ? before[(splitIdx + 1)..] : before).Trim();
            int valStart = eq + 2;
            int close = text.IndexOf('"', valStart);
            if (close < 0) break;
            if (!string.IsNullOrEmpty(key))
                result[key.ToLowerInvariant()] = text[valStart..close];
            pos = close + 1;
        }
        return result;
    }

    /// <summary>
    /// FNV-1a 64-bit stable ID matching M3U.swift's stableID().
    /// </summary>
    public static long StableId(string text)
    {
        ulong hash = 0xcbf29ce484222325;
        foreach (byte b in Encoding.UTF8.GetBytes(text))
        {
            hash ^= b;
            hash *= 0x100000001b3;
        }
        return (long)(hash % 9_000_000_000_000UL) + 1;
    }
}

public sealed class M3UPlaylists
{
    public static M3UPlaylists Shared { get; } = new();

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<string, (DateTimeOffset Date, M3UPlaylist Value)> _cache = new();
    private readonly Dictionary<string, Task<M3UPlaylist>> _loading = new();

    public async Task<M3UPlaylist> GetPlaylistAsync(XtreamAccount account, Dictionary<string, string> headers, CancellationToken ct = default)
    {
        var key = account.PlaylistURL;
        Task<M3UPlaylist> task;

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cache.TryGetValue(key, out var cached) && DateTimeOffset.UtcNow - cached.Date < TimeSpan.FromMinutes(10))
                return cached.Value;
            if (!_loading.TryGetValue(key, out task!))
            {
                task = DownloadAndParseAsync(key, headers, ct);
                _loading[key] = task;
            }
        }
        finally { _lock.Release(); }

        try
        {
            var playlist = await task.ConfigureAwait(false);
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                _cache[key] = (DateTimeOffset.UtcNow, playlist);
                _loading.Remove(key);
            }
            finally { _lock.Release(); }
            M3ULinks.Shared.Store(playlist, key);
            return playlist;
        }
        catch
        {
            await _lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try { _loading.Remove(key); }
            finally { _lock.Release(); }
            throw;
        }
    }

    private static async Task<M3UPlaylist> DownloadAndParseAsync(string key, Dictionary<string, string> headers, CancellationToken ct)
    {
        if (!Uri.TryCreate(key.Trim(), UriKind.Absolute, out var uri))
            throw new UriFormatException("Invalid playlist URL");
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        foreach (var (name, val) in headers) req.Headers.TryAddWithoutValidation(name, val);
        var text = await HttpExtensions.SharedHttp.FetchStringAsync(req, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        if (!text.Contains("#EXTINF", StringComparison.Ordinal))
            throw new InvalidDataException(L10n.T("That link isn't an M3U playlist."));
        return M3UPlaylist.Parse(text);
    }
}

public sealed class M3ULinks
{
    public static M3ULinks Shared { get; } = new();

    private readonly object _lock = new();
    private readonly Dictionary<string, Dictionary<long, M3UEntry>> _links = new();

    public void Store(M3UPlaylist playlist, string key)
    {
        var byId = new Dictionary<long, M3UEntry>();
        foreach (var e in playlist.Entries) byId.TryAdd(e.Id, e);
        lock (_lock) _links[key] = byId;
    }

    public M3UEntry? GetEntry(long id, string key)
    {
        lock (_lock)
        {
            return _links.TryGetValue(key, out var map) && map.TryGetValue(id, out var e) ? e : null;
        }
    }
}

public sealed class M3UGuide
{
    public static M3UGuide Shared { get; } = new();

    private readonly SemaphoreSlim _lock = new(1, 1);
    private (string Key, DateTimeOffset Date, Dictionary<string, List<XtreamEPGEntry>> Value)? _loaded;
    private (string Key, Task<Dictionary<string, List<XtreamEPGEntry>>> Task)? _loading;
    private (string Key, DateTimeOffset Date)? _lastFailure;
    private int _refreshHours = 6;
    private readonly DateTimeOffset _launch = DateTimeOffset.UtcNow;

    private static string Folder => Path.Combine(TellioStore.State.CacheDirectory, "m3u-guide");

    public void Configure(int refreshHours) => _refreshHours = refreshHours;

    public void Clear()
    {
        _loaded = null;
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); }
        catch { }
    }

    private bool IsFresh(DateTimeOffset date)
    {
        if (_refreshHours < 0) return true;
        if (_refreshHours == 0) return date >= _launch;
        return DateTimeOffset.UtcNow - date < TimeSpan.FromHours(_refreshHours);
    }

    public async Task<List<XtreamEPGEntry>> EntriesAsync(XtreamClient client, string guideId, CancellationToken ct = default)
    {
        var all = await GetListingsAsync(client, ct).ConfigureAwait(false);
        return all.TryGetValue(guideId.ToLowerInvariant(), out var list) ? list : [];
    }

    private async Task<Dictionary<string, List<XtreamEPGEntry>>> GetListingsAsync(XtreamClient client, CancellationToken ct)
    {
        var url = await client.M3UGuideUrlAsync(ct).ConfigureAwait(false);
        if (url is null) return new();
        var key = url.AbsoluteUri;

        Task<Dictionary<string, List<XtreamEPGEntry>>> task;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_loaded is { } l && l.Key == key && IsFresh(l.Date)) return l.Value;
            if (_loading is { } cur && cur.Key == key)
            {
                task = cur.Task;
            }
            else
            {
                var file = Path.Combine(Folder, $"{M3UPlaylist.StableId(key)}.xml");
                DateTimeOffset? saved = File.Exists(file) ? new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero) : null;
                bool recentlyFailed = _lastFailure is { } lf && lf.Key == key && DateTimeOffset.UtcNow - lf.Date < TimeSpan.FromMinutes(10);
                bool needsDownload = saved is null || !IsFresh(saved.Value);
                var headers = client.RequestHeaders;

                task = Task.Run(async () =>
                {
                    if (needsDownload && !recentlyFailed)
                    {
                        try { await GuideDownload.FetchAsync(url, headers, file, ct).ConfigureAwait(false); }
                        catch { }
                    }
                    try { return File.Exists(file) ? XMLTVReader.ReadAll(file) : new(); }
                    catch { return new(); }
                }, ct);
                _loading = (key, task);
            }
        }
        finally { _lock.Release(); }

        var value = await task.ConfigureAwait(false);
        await _lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            _loading = null;
            if (value.Count == 0) _lastFailure = (key, DateTimeOffset.UtcNow);
            else _loaded = (key, DateTimeOffset.UtcNow, value);
        }
        finally { _lock.Release(); }
        return value;
    }
}

public static class GuideDownload
{
    public static async Task FetchAsync(Uri url, Dictionary<string, string> headers, string destinationFile, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(90));
        using var resp = await HttpExtensions.SharedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new HttpStatusException((int)resp.StatusCode, "");

        var dir = Path.GetDirectoryName(destinationFile)!;
        Directory.CreateDirectory(dir);
        var tempFile = destinationFile + ".download.tmp";
        await using (var net = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false))
        await using (var fs = File.Create(tempFile))
        {
            await net.CopyToAsync(fs, cts.Token).ConfigureAwait(false);
        }

        if (IsGzipCompressed(tempFile))
        {
            var unpackedTemp = destinationFile + ".xml.tmp";
            try
            {
                await using var input = File.OpenRead(tempFile);
                await using var gz = new GZipStream(input, CompressionMode.Decompress);
                await using var output = File.Create(unpackedTemp);
                await gz.CopyToAsync(output, cts.Token).ConfigureAwait(false);
            }
            finally
            {
                try { File.Delete(tempFile); } catch { }
            }
            File.Move(unpackedTemp, destinationFile, overwrite: true);
        }
        else
        {
            File.Move(tempFile, destinationFile, overwrite: true);
        }
    }

    public static bool IsGzipCompressed(string filePath)
    {
        try
        {
            Span<byte> header = stackalloc byte[2];
            using var fs = File.OpenRead(filePath);
            return fs.Read(header) == 2 && header[0] == 0x1F && header[1] == 0x8B;
        }
        catch
        {
            return false;
        }
    }
}
