using System.Reflection;
using System.Text;

namespace Tellio.Core.Infrastructure;

public static class BuildMetadata
{
    private static readonly Dictionary<string, string> Metadata = typeof(BuildMetadata).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Where(a => !string.IsNullOrWhiteSpace(a.Key))
        .ToDictionary(a => a.Key, a => a.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Must match TOKEN_MASK in .github/workflows/build.yml and AppSettings.swift.
    /// </summary>
    private static readonly byte[] TokenMask = Encoding.UTF8.GetBytes("T3ll10-sh3lf-m4sk-2026");

    public static string MarketingVersion => Get("TellioMarketingVersion", "0.1.0");

    public static int CurrentBuild => int.TryParse(Get("TellioBuildNumber", "0"), out int n) ? n : 0;

    public static string VersionDisplay => $"{MarketingVersion} ({CurrentBuild})";

    public static string TraktClientId => Get("TraktClientID").Trim();

    public static string SentryDsn => Get("SentryDSN").Trim();

    public static string FeedbackUrl => Get("FeedbackURL").Trim();

    public static string LibraryVersions => Get("LibraryVersions").Trim();

    public static string BuiltInTmdbToken => UnscrambleToken(Get("TMDBToken").Trim());

    public static string UnscrambleToken(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith("$(", StringComparison.Ordinal))
            return string.Empty;
        if (!value.StartsWith("x1:", StringComparison.Ordinal))
            return value;
        try
        {
            byte[] data = Convert.FromBase64String(value[3..]);
            for (int i = 0; i < data.Length; i++)
                data[i] ^= TokenMask[i % TokenMask.Length];
            return Encoding.UTF8.GetString(data);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string Get(string key, string fallback = "") =>
        Metadata.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val) ? val : fallback;
}
