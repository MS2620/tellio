using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Infrastructure;
using Tellio.Core.Storage;

namespace Tellio.Core.Services;

public sealed class UpdateChecker : INotifyPropertyChanged
{
    public static UpdateChecker Shared { get; } = new();

    public sealed record Release(int Build, string Title, string Notes, string? HtmlUrl, string? DownloadUrl);

    private sealed record GitHubAsset(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("browser_download_url")] string BrowserDownloadUrl);

    private sealed record GitHubRelease(
        [property: JsonPropertyName("tag_name")] string TagName,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("body")] string? Body,
        [property: JsonPropertyName("html_url")] string? HtmlUrl,
        [property: JsonPropertyName("draft")] bool? Draft,
        [property: JsonPropertyName("assets")] List<GitHubAsset>? Assets);

    private const string ReleasesUrl = "https://api.github.com/repos/MS2620/tellio/releases?per_page=40";
    private const string DismissedKey = "updateCardDismissedBuild";

    public event PropertyChangedEventHandler? PropertyChanged;

    private Release? _latest;
    private bool _showCard;

    public Release? Latest
    {
        get => _latest;
        private set
        {
            _latest = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Latest)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UpdateAvailable)));
        }
    }

    public bool ShowCard
    {
        get => _showCard;
        set
        {
            if (_showCard == value) return;
            _showCard = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowCard)));
        }
    }

    public static int CurrentBuild => BuildMetadata.CurrentBuild;

    public bool UpdateAvailable => (Latest?.Build ?? 0) > CurrentBuild;

    public async Task CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, ReleasesUrl);
            req.Headers.Add("Accept", "application/vnd.github+json");
            req.Headers.Add("User-Agent", "Tellio-Windows");
            var bytes = await HttpExtensions.SharedHttp.FetchBytesAsync(req, TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            var releases = JsonSerializer.Deserialize<List<GitHubRelease>>(bytes, TellioJson.Default);
            if (releases is null) return;

            var builds = new List<Release>();
            foreach (var r in releases)
            {
                if (r.Draft == true) continue;
                int? number = null;
                if (r.TagName.StartsWith("win-build-", StringComparison.Ordinal)
                    && int.TryParse(r.TagName.AsSpan("win-build-".Length), out int wn))
                {
                    number = wn;
                }
                if (!number.HasValue) continue;
                var winAsset = r.Assets?.FirstOrDefault(a =>
                    a.Name.Contains("Windows", StringComparison.OrdinalIgnoreCase) &&
                    (a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)));
                builds.Add(new Release(
                    number.Value,
                    r.Name ?? L10n.Format("Tellio build {0}", number.Value),
                    r.Body ?? "",
                    r.HtmlUrl,
                    winAsset?.BrowserDownloadUrl));
            }

            var newest = builds.OrderByDescending(b => b.Build).FirstOrDefault();
            if (newest is null) return;
            Latest = newest;

            int dismissed = int.TryParse(TellioStore.State.GetString(DismissedKey), out int d) ? d : 0;
            if (CurrentBuild > 0 && newest.Build > CurrentBuild && dismissed != newest.Build)
                ShowCard = true;
        }
        catch
        {
        }
    }

    public void DismissCard()
    {
        ShowCard = false;
        if (Latest is not null)
            TellioStore.State.SetString(DismissedKey, Latest.Build.ToString());
    }
}
