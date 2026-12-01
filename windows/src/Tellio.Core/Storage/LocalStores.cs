using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tellio.Core.Infrastructure;

namespace Tellio.Core.Storage;

public interface ISecretStore
{
    byte[]? GetBytes(string key);
    void SetBytes(string key, byte[]? data);
    string? GetString(string key);
    void SetString(string key, string? value);
    T? GetCodable<T>(string key);
    void SetCodable<T>(string key, T? value);
}

public interface IStateStore
{
    byte[]? GetBytes(string key);
    void SetBytes(string key, byte[]? data);
    string? GetString(string key);
    void SetString(string key, string? value);
    bool Contains(string key);
    void Remove(string key);
    string CacheDirectory { get; }
}

/// <summary>
/// Replaces Apple Keychain with Windows DPAPI-protected JSON blob in %LocalAppData%\Tellio\secrets.dat.
/// </summary>
public sealed class WindowsSecretStore : ISecretStore
{
    private readonly string _filePath;
    private readonly object _lock = new();
    private Dictionary<string, string> _cache;

    public WindowsSecretStore(string? directory = null)
    {
        var dir = directory ?? TellioPaths.AppDataDirectory;
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "secrets.dat");
        _cache = LoadInternal();
    }

    public byte[]? GetBytes(string key)
    {
        lock (_lock)
        {
            return _cache.TryGetValue(key, out var b64) ? Convert.FromBase64String(b64) : null;
        }
    }

    public void SetBytes(string key, byte[]? data)
    {
        lock (_lock)
        {
            if (data is null || data.Length == 0)
            {
                if (!_cache.Remove(key)) return;
            }
            else
            {
                _cache[key] = Convert.ToBase64String(data);
            }
            SaveInternal();
        }
    }

    public string? GetString(string key)
    {
        var bytes = GetBytes(key);
        return bytes is null ? null : Encoding.UTF8.GetString(bytes);
    }

    public void SetString(string key, string? value)
    {
        SetBytes(key, string.IsNullOrEmpty(value) ? null : Encoding.UTF8.GetBytes(value));
    }

    public T? GetCodable<T>(string key)
    {
        var bytes = GetBytes(key);
        if (bytes is null) return default;
        try
        {
            return JsonSerializer.Deserialize<T>(bytes, TellioJson.Default);
        }
        catch
        {
            return default;
        }
    }

    public void SetCodable<T>(string key, T? value)
    {
        if (value is null)
        {
            SetBytes(key, null);
            return;
        }
        SetBytes(key, JsonSerializer.SerializeToUtf8Bytes(value, TellioJson.Default));
    }

    private Dictionary<string, string> LoadInternal()
    {
        try
        {
            if (!File.Exists(_filePath)) return new(StringComparer.Ordinal);
            byte[] raw = File.ReadAllBytes(_filePath);
            byte[] plain = OperatingSystem.IsWindows()
                ? ProtectedData.Unprotect(raw, Entropy, DataProtectionScope.CurrentUser)
                : raw;
            return JsonSerializer.Deserialize<Dictionary<string, string>>(plain) ?? new(StringComparer.Ordinal);
        }
        catch
        {
            return new(StringComparer.Ordinal);
        }
    }

    private void SaveInternal()
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(_cache);
        byte[] protectedBytes = OperatingSystem.IsWindows()
            ? ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser)
            : plain;
        var tmp = _filePath + ".tmp";
        File.WriteAllBytes(tmp, protectedBytes);
        File.Move(tmp, _filePath, overwrite: true);
    }

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("com.mauro.tellio.win.dpapi.v1");
}

/// <summary>
/// Replaces UserDefaults with atomic JSON state in %LocalAppData%\Tellio\state.json.
/// </summary>
public sealed class LocalStateStore : IStateStore
{
    private readonly string _filePath;
    private readonly object _lock = new();
    private Dictionary<string, string> _entries;

    public string CacheDirectory { get; }

    public LocalStateStore(string? directory = null, string? cacheDirectory = null)
    {
        var dir = directory ?? TellioPaths.AppDataDirectory;
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "state.json");
        CacheDirectory = cacheDirectory ?? Path.Combine(dir, "Cache");
        Directory.CreateDirectory(CacheDirectory);
        _entries = LoadInternal();
    }

    public byte[]? GetBytes(string key)
    {
        lock (_lock)
        {
            return _entries.TryGetValue(key, out var b64) ? Convert.FromBase64String(b64) : null;
        }
    }

    public void SetBytes(string key, byte[]? data)
    {
        lock (_lock)
        {
            if (data is null) _entries.Remove(key);
            else _entries[key] = Convert.ToBase64String(data);
            SaveInternal();
        }
    }

    public string? GetString(string key)
    {
        var bytes = GetBytes(key);
        return bytes is null ? null : Encoding.UTF8.GetString(bytes);
    }

    public void SetString(string key, string? value)
    {
        SetBytes(key, value is null ? null : Encoding.UTF8.GetBytes(value));
    }

    public bool Contains(string key)
    {
        lock (_lock) return _entries.ContainsKey(key);
    }

    public void Remove(string key)
    {
        lock (_lock)
        {
            if (_entries.Remove(key)) SaveInternal();
        }
    }

    private Dictionary<string, string> LoadInternal()
    {
        try
        {
            if (!File.Exists(_filePath)) return new(StringComparer.Ordinal);
            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new(StringComparer.Ordinal);
        }
        catch
        {
            return new(StringComparer.Ordinal);
        }
    }

    private void SaveInternal()
    {
        var json = JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true });
        var tmp = _filePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, _filePath, overwrite: true);
    }
}

public static class TellioPaths
{
    public static string AppDataDirectory
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("TELLIO_DATA_DIR");
            return !string.IsNullOrWhiteSpace(env)
                ? env.Trim()
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tellio");
        }
    }
}

public static class TellioStore
{
    public static ISecretStore Secrets { get; set; } = new WindowsSecretStore();
    public static IStateStore State { get; set; } = new LocalStateStore();
}
