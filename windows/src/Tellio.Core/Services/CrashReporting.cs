using System.Text.RegularExpressions;
using Sentry;
using Tellio.Core.Infrastructure;

namespace Tellio.Core.Services;

public static partial class CrashReporting
{
    private static IDisposable? _sentryHandle;

    public static string Dsn => BuildMetadata.SentryDsn;
    public static bool IsAvailable => Dsn.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"[a-zA-Z][a-zA-Z0-9+.-]*://\S+")]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"\b\d{1,3}(\.\d{1,3}){3}(:\d+)?\b")]
    private static partial Regex IpRegex();

    [GeneratedRegex(@"\b(user(name)?|pass(word)?|token|key)\s*[=:]\s*\S+", RegexOptions.IgnoreCase)]
    private static partial Regex CredentialRegex();

    public static void Apply(bool enabled)
    {
        if (!IsAvailable) return;
        if (enabled)
        {
            if (_sentryHandle is not null) return;
            _sentryHandle = SentrySdk.Init(options =>
            {
                options.Dsn = Dsn;
                options.Debug = false;
                options.SendDefaultPii = false;
                options.MaxBreadcrumbs = 0;
                options.DisableSystemDiagnosticsMetricsIntegration();
                options.SetBeforeBreadcrumb(_ => null);
                options.SetBeforeSend((ev, _) => Scrub(ev));
            });
        }
        else if (_sentryHandle is not null)
        {
            _sentryHandle.Dispose();
            _sentryHandle = null;
        }
    }

    private static SentryEvent? Scrub(SentryEvent ev)
    {
        ev.User = new SentryUser();
        ev.Request = new SentryRequest();
        ev.ServerName = null;
        if (ev.Message?.Message is { } msg)
        {
            ev.Message = new SentryMessage { Formatted = Clean(msg) };
        }
        if (ev.SentryExceptions is not null)
        {
            foreach (var ex in ev.SentryExceptions)
            {
                if (ex.Value is not null) ex.Value = Clean(ex.Value);
            }
        }
        return ev;
    }

    public static string Clean(string text)
    {
        text = UrlRegex().Replace(text, "[link]");
        text = IpRegex().Replace(text, "[address]");
        text = CredentialRegex().Replace(text, "$1=[removed]");
        return text;
    }
}
