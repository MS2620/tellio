using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Tellio.Core.Infrastructure;

namespace Tellio.Core.Services;

public static class FeedbackService
{
    public enum Kind { Problem, Idea, Other }

    public static string Label(Kind kind) => kind switch
    {
        Kind.Problem => L10n.T("Problem"),
        Kind.Idea => L10n.T("Idea"),
        Kind.Other => L10n.T("Something else"),
        _ => kind.ToString()
    };

    public static string WireValue(Kind kind) => kind switch
    {
        Kind.Problem => "problem",
        Kind.Idea => "idea",
        Kind.Other => "other",
        _ => "other"
    };

    public static string? BaseUrl
    {
        get
        {
            var text = BuildMetadata.FeedbackUrl;
            return text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? text.TrimEnd('/') : null;
        }
    }

    public static bool IsAvailable => BaseUrl is not null;

    public static string DeviceDetails =>
        $"Windows {Environment.OSVersion.Version} ({RuntimeInformation.OSArchitecture}) · Tellio build {BuildMetadata.CurrentBuild}";

    public static async Task<int> SendAsync(Kind kind, string message, string contact, bool includeDevice, CancellationToken ct = default)
    {
        if (BaseUrl is not { } baseUrl)
            throw new InvalidOperationException(L10n.T("Feedback isn't available in this build."));

        var payload = new Dictionary<string, string>
        {
            ["kind"] = WireValue(kind),
            ["message"] = message,
            ["build"] = BuildMetadata.CurrentBuild.ToString()
        };
        if (!string.IsNullOrEmpty(contact)) payload["contact"] = contact;
        if (includeDevice) payload["device"] = DeviceDetails;

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/feedback")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        byte[] data;
        int status;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            using var resp = await HttpExtensions.SharedHttp.SendAsync(req, cts.Token).ConfigureAwait(false);
            status = (int)resp.StatusCode;
            data = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
        }
        catch
        {
            throw new Exception(L10n.T("Couldn't reach the feedback service. Check your connection and try again."));
        }

        string? error = null;
        int? number = null;
        try
        {
            using var doc = JsonDocument.Parse(data);
            if (doc.RootElement.TryGetProperty("number", out var numEl) && numEl.TryGetInt32(out int n)) number = n;
            if (doc.RootElement.TryGetProperty("error", out var errEl)) error = errEl.GetString();
        }
        catch { }

        if (status == 201 && number.HasValue) return number.Value;
        throw new Exception(error ?? L10n.T("Couldn't send it right now. Please try again later."));
    }
}
