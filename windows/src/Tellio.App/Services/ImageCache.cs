using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using Tellio.Core.Infrastructure;
using Tellio.Core.Storage;

namespace Tellio.App.Services;

public static class ImageCache
{
    private static readonly ConcurrentDictionary<string, Bitmap> Memory = new();
    private static readonly SemaphoreSlim Concurrency = new(8);
    private static string DiskDir => Path.Combine(TellioStore.State.CacheDirectory, "images");

    public static async Task<Bitmap?> LoadAsync(string? url, int decodeWidth = 400, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var cacheKey = $"{decodeWidth}|{url}";
        if (Memory.TryGetValue(cacheKey, out var cached)) return cached;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;

        await Concurrency.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Memory.TryGetValue(cacheKey, out cached)) return cached;

            var file = DiskPath(cacheKey);
            byte[]? bytes = null;
            if (File.Exists(file))
            {
                try { bytes = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false); }
                catch { }
            }

            if (bytes is null)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                try
                {
                    Directory.CreateDirectory(DiskDir);
                    await File.WriteAllBytesAsync(file, bytes, ct).ConfigureAwait(false);
                }
                catch { }
            }

            using var ms = new MemoryStream(bytes);
            var bmp = decodeWidth > 0 ? Bitmap.DecodeToWidth(ms, decodeWidth) : new Bitmap(ms);
            if (Memory.Count > 350) Memory.Clear();
            Memory[cacheKey] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
        finally
        {
            Concurrency.Release();
        }
    }

    private static string DiskPath(string key)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(DiskDir, hash[..24] + ".img");
    }
}
