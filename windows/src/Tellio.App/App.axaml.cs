using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;
using Tellio.Player;

namespace Tellio.App;

public sealed class App : Application
{
    public static AppSettings Settings { get; private set; } = null!;
    public static PlayerEngineHolder PlayerHolder { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        AppLanguage.RefreshAtLaunch();
        L10n.LoadCatalog(AppLanguage.AtLaunch, code =>
        {
            var uri = new Uri($"avares://Tellio/Assets/Locales/{code}.json");
            return AssetLoader.Exists(uri) ? AssetLoader.Open(uri) : null;
        });

        var prefs = Preferences.Load();
        CrashReporting.Apply(prefs.CrashReports);

        Settings = new AppSettings();
        PlayerHolder = new PlayerEngineHolder();
        TraktSync.Shared.Attach(Settings);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new Views.MainWindow(Settings, PlayerHolder);
            desktop.Exit += (_, _) => PlayerHolder.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
