using System.ComponentModel;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;
using Tellio.Core.Storage;

namespace Tellio.Core.Backup;

public sealed record BackupPayload
{
    public int Version { get; init; } = 1;
    public DateTimeOffset Created { get; init; } = DateTimeOffset.UtcNow;
    public string TmdbToken { get; init; } = "";
    public XtreamAccount Xtream { get; init; } = new();
    public List<AddonEntry> Addons { get; init; } = [];
    public byte[] Preferences { get; init; } = [];
    public WatchHistory.Snapshot WatchHistory { get; init; } = new();
    public List<ProgrammeReminder> Reminders { get; init; } = [];
    public TraktSync.Backup? Trakt { get; init; }
    [JsonPropertyName("parentalPIN")]
    public string? ParentalPIN { get; init; }
    public List<XtreamAccount>? XtreamAccounts { get; init; }
    public List<MatchReminder>? MatchReminders { get; init; }
}

public sealed class BackupException(BackupException.Reason kind, int? statusCode = null)
    : Exception(FormatMessage(kind, statusCode))
{
    public enum Reason { NoServer, WrongPassword, NotFound, CantDecrypt, Server }
    public Reason Kind { get; } = kind;
    public int? StatusCode { get; } = statusCode;

    private static string FormatMessage(Reason kind, int? code) => kind switch
    {
        Reason.NoServer => L10n.T("Add your backup server and password first."),
        Reason.WrongPassword => L10n.T("The server rejected the password."),
        Reason.NotFound => L10n.T("No backup with that code (they're kept for 30 days)."),
        Reason.CantDecrypt => L10n.T("That code doesn't open this backup. Check the code and the server password."),
        Reason.Server => L10n.Format("The backup server answered {0}.", code ?? 0),
        _ => "Backup error"
    };
}

/// <summary>
/// Encrypts and decrypts Tellio backups using the exact same AES-256-GCM + HKDF-SHA256
/// binary format as Backup.swift, allowing seamless Apple TV <-> Windows backup restore.
/// </summary>
public sealed class BackupService : INotifyPropertyChanged
{
    public static BackupService Shared { get; } = new();

    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public event PropertyChangedEventHandler? PropertyChanged;

    private string _serverUrl;
    private string _password;
    private string? _lastCode;
    private DateTimeOffset? _lastDate;

    private BackupService()
    {
        _serverUrl = TellioStore.Secrets.GetString("backupServer") ?? "";
        _password = TellioStore.Secrets.GetString("backupPassword") ?? "";
        _lastCode = TellioStore.State.GetString("backupLastCode");
        var dateBytes = TellioStore.State.GetBytes("backupLastDate");
        if (dateBytes is not null)
        {
            try { _lastDate = JsonSerializer.Deserialize<DateTimeOffset>(dateBytes, TellioJson.Default); }
            catch { }
        }
    }

    public string ServerUrl
    {
        get => _serverUrl;
        set
        {
            if (_serverUrl == value) return;
            _serverUrl = value;
            TellioStore.Secrets.SetString("backupServer", value);
            Notify(nameof(ServerUrl));
            Notify(nameof(IsConfigured));
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (_password == value) return;
            _password = value;
            TellioStore.Secrets.SetString("backupPassword", value);
            Notify(nameof(Password));
            Notify(nameof(IsConfigured));
        }
    }

    public string? LastCode
    {
        get => _lastCode;
        private set { _lastCode = value; Notify(nameof(LastCode)); }
    }

    public DateTimeOffset? LastDate
    {
        get => _lastDate;
        private set { _lastDate = value; Notify(nameof(LastDate)); }
    }

    public bool IsConfigured => BaseUri is not null && !string.IsNullOrEmpty(_password);

    private Uri? BaseUri
    {
        get
        {
            var text = _serverUrl.Trim();
            if (string.IsNullOrEmpty(text)) return null;
            if (!text.StartsWith("http", StringComparison.OrdinalIgnoreCase)) text = "https://" + text;
            text = text.TrimEnd('/');
            return Uri.TryCreate(text, UriKind.Absolute, out var uri) ? uri : null;
        }
    }

    public async Task<bool> CheckServerAsync(CancellationToken ct = default)
    {
        if (BaseUri is not { } baseUri) return false;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri($"{baseUri}/health"));
            var text = await HttpExtensions.SharedHttp.FetchStringAsync(req, TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            return text.Trim() == "ok";
        }
        catch
        {
            return false;
        }
    }

    public async Task<string> BackUpAsync(AppSettings settings, CancellationToken ct = default)
    {
        if (BaseUri is not { } baseUri || string.IsNullOrEmpty(_password))
            throw new BackupException(BackupException.Reason.NoServer);

        var payload = new BackupPayload
        {
            TmdbToken = settings.OwnTmdbToken,
            Xtream = settings.Xtream,
            Addons = settings.Addons,
            Preferences = settings.Prefs.Encode(),
            WatchHistory = WatchHistory.Shared.CreateSnapshot(),
            Reminders = ReminderStore.Shared.AllReminders.ToList(),
            Trakt = TraktSync.Shared.HasApp ? TraktSync.Shared.CreateBackup() : null,
            ParentalPIN = ParentalLock.Shared.StoredPin,
            XtreamAccounts = settings.XtreamAccounts,
            MatchReminders = ReminderStore.Shared.Matches.ToList()
        };

        var code = GenerateCode();
        var body = Seal(payload, code, _password);

        using var req = new HttpRequestMessage(HttpMethod.Put, new Uri($"{baseUri}/backups/{code}"));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _password);
        req.Content = new ByteArrayContent(body);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        await SendAsync(req, ct).ConfigureAwait(false);

        LastCode = code;
        LastDate = DateTimeOffset.UtcNow;
        TellioStore.State.SetString("backupLastCode", code);
        TellioStore.State.SetBytes("backupLastDate", JsonSerializer.SerializeToUtf8Bytes(LastDate.Value, TellioJson.Default));
        return code;
    }

    public async Task RestoreAsync(string rawCode, AppSettings settings, CancellationToken ct = default)
    {
        if (BaseUri is not { } baseUri || string.IsNullOrEmpty(_password))
            throw new BackupException(BackupException.Reason.NoServer);

        var code = new string(rawCode.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        using var req = new HttpRequestMessage(HttpMethod.Get, new Uri($"{baseUri}/backups/{code}"));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _password);
        var data = await SendAsync(req, ct).ConfigureAwait(false);

        var payload = Open(data, code, _password) ?? throw new BackupException(BackupException.Reason.CantDecrypt);

        settings.TmdbToken = payload.TmdbToken;
        settings.XtreamAccounts = payload.XtreamAccounts
            ?? (payload.Xtream.IsConfigured ? [payload.Xtream] : []);
        settings.Xtream = payload.Xtream;
        ReminderStore.ActiveAccountID = payload.Xtream.IsConfigured ? payload.Xtream.Id : null;
        settings.Addons = payload.Addons;
        if (Preferences.Decode(payload.Preferences) is { } prefs)
        {
            prefs.SetupDone = true;
            settings.Prefs = prefs;
        }
        WatchHistory.Shared.Restore(payload.WatchHistory);
        ReminderStore.Shared.Restore(payload.Reminders);
        if (payload.MatchReminders is not null) ReminderStore.Shared.RestoreMatches(payload.MatchReminders);
        if (payload.Trakt is not null) TraktSync.Shared.Restore(payload.Trakt);
        ParentalLock.Shared.SetPin(payload.ParentalPIN);
    }

    public static string GenerateCode() =>
        new(Enumerable.Range(0, 8).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());

    /// <summary>
    ///Produces CryptoKit AES.GCM.SealedBox.combined format: nonce(12) || ciphertext || tag(16).
    /// </summary>
    public static byte[] Seal(BackupPayload payload, string code, string password)
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(payload, TellioJson.Default);
        byte[] key = DeriveKey(code, password);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] ciphertext = new byte[plain.Length];
        byte[] tag = new byte[TagSize];

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, ciphertext, tag);

        byte[] combined = new byte[NonceSize + ciphertext.Length + TagSize];
        Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
        Buffer.BlockCopy(ciphertext, 0, combined, NonceSize, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, combined, NonceSize + ciphertext.Length, TagSize);
        return combined;
    }

    public static BackupPayload? Open(byte[] combined, string code, string password)
    {
        if (combined.Length < NonceSize + TagSize) return null;
        try
        {
            byte[] key = DeriveKey(code, password);
            ReadOnlySpan<byte> span = combined;
            var nonce = span[..NonceSize];
            int cipherLen = span.Length - NonceSize - TagSize;
            var ciphertext = span.Slice(NonceSize, cipherLen);
            var tag = span.Slice(NonceSize + cipherLen, TagSize);
            byte[] plain = new byte[cipherLen];

            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plain);
            return JsonSerializer.Deserialize<BackupPayload>(plain, TellioJson.Default);
        }
        catch
        {
            return null;
        }
    }

    private static byte[] DeriveKey(string code, string password)
    {
        byte[] ikm = Encoding.UTF8.GetBytes($"{code}:{password}");
        byte[] salt = Encoding.UTF8.GetBytes("Tellio backup v1");
        byte[] info = Encoding.UTF8.GetBytes("tellio");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, salt, info);
    }

    private static async Task<byte[]> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        using var resp = await HttpExtensions.SharedHttp.SendAsync(req, cts.Token).ConfigureAwait(false);
        int status = (int)resp.StatusCode;
        var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
        if (status is >= 200 and < 300) return bytes;
        throw status switch
        {
            401 => new BackupException(BackupException.Reason.WrongPassword),
            404 => new BackupException(BackupException.Reason.NotFound),
            _ => new BackupException(BackupException.Reason.Server, status)
        };
    }

    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
