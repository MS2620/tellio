using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellio.App.Services;
using Tellio.App.Themes;
using Tellio.Core.Backup;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;

namespace Tellio.App.Views;

/// <summary>
/// Two-pane Settings like Windows Settings: categories on the left, the chosen page on the right.
/// Deeper pages (an IPTV account, Teams) still open full width with a Back link.
/// </summary>
public sealed class SettingsView : Grid
{
    private sealed record Category(string Id, string Label, string Icon, Func<Control> Build, bool NeedsUnlock = true);

    private readonly NavigationCoordinator _nav;
    private readonly StackPanel _categories = new() { Spacing = 2 };
    private readonly Border _pane = new();
    private readonly List<Category> _list;
    private string _selected = "connections";
    private bool _unlockedSession;

    public SettingsView(NavigationCoordinator nav)
    {
        _nav = nav;
        _list =
        [
            new("connections", L10n.T("Connections"), Icons.Link, () => new ConnectionsView(_nav)),
            new("backup", L10n.T("Backup & restore"), Icons.Folder, () => new BackupView(_nav)),
            new("live", L10n.T("Live TV & Guide"), Icons.Live, () => new LiveTVSettingsView(_nav)),
            new("content", L10n.T("Content"), Icons.Folder, () => new ContentSettingsView(_nav)),
            new("streams", L10n.T("Streams"), Icons.Film, () => new StreamSettingsView(_nav)),
            new("playback", L10n.T("Playback"), Icons.Play, () => new PlayerSettingsView(_nav)),
            new("subtitles", L10n.T("Subtitles"), Icons.Captions, () => new SubtitleSettingsView(_nav)),
            new("home", L10n.T("Home screen"), Icons.Home, () => new HomeScreenSettingsView(_nav)),
            new("appearance", L10n.T("Appearance"), Icons.Star, () => new AppearanceSettingsView(_nav)),
            new("sports", L10n.T("Sports"), Icons.Sports, () => new SportsSettingsView(_nav)),
            new("language", L10n.T("Language"), Icons.Globe, () => new LanguageSettingsView(_nav)),
            new("parental", L10n.T("Parental controls"), Icons.Lock, () => new ParentalSettingsView(_nav)),
            new("about", L10n.T("About"), Icons.Info, () => new AboutSettingsView(_nav), NeedsUnlock: false),
        ];

        ColumnDefinitions = new ColumnDefinitions("270,*");

        var restoreCard = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Content = new Border
            {
                Padding = new Thickness(14),
                CornerRadius = new CornerRadius(12),
                Background = Brushes.White,
                Child = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                    ColumnSpacing = 12,
                    Children =
                    {
                        new Border
                        {
                            Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = TellioColors.InkBrush,
                            Child = Icons.Make(Icons.Refresh, 18)
                        },
                        new StackPanel
                        {
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                new TextBlock { Text = L10n.T("Bring your setup"), FontSize = 14, FontWeight = FontWeight.ExtraBold, Foreground = TellioColors.InkBrush },
                                new TextBlock { Text = L10n.T("Restore with a backup code"), FontSize = 12, Foreground = TellioColors.InkBrush, Opacity = 0.7 }
                            }
                        }.WithGridColumn(1)
                    }
                }
            }
        };
        restoreCard.Click += (_, _) => Select("backup");

        var left = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(24, 24, 12, 24),
            Children =
            {
                new TextBlock { Text = L10n.T("Settings"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White, Margin = new Thickness(4, 0, 0, 12) },
                restoreCard,
                new Border { Height = 10 },
                _categories
            }
        };
        Children.Add(new ScrollViewer { Content = left });
        Children.Add(_pane.WithGridColumn(1));

        App.Settings.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(RenderCategories);
        AttachedToVisualTree += (_, _) => { RenderCategories(); ShowPane(); };
    }

    public void Select(string id)
    {
        _selected = id;
        RenderCategories();
        ShowPane();
    }

    private void RenderCategories()
    {
        _categories.Children.Clear();
        foreach (var c in _list)
        {
            bool on = c.Id == _selected;
            var fg = on ? Brushes.White : TellioColors.MutedWhiteBrush;
            var body = new Border
            {
                Height = 38,
                Padding = new Thickness(12, 0),
                CornerRadius = new CornerRadius(8),
                Background = on ? TellioColors.SelectedBrush : Brushes.Transparent,
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        Icons.Make(c.Icon, 16, fg),
                        new TextBlock { Text = c.Label, FontSize = 14, FontWeight = on ? FontWeight.Bold : FontWeight.SemiBold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = body,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
            };
            var id = c.Id;
            btn.Click += (_, _) => Select(id);
            btn.PointerEntered += (_, _) => { if (!on) body.Background = TellioColors.HoverBrush; };
            btn.PointerExited += (_, _) => { if (!on) body.Background = Brushes.Transparent; };
            _categories.Children.Add(btn);
        }
    }

    private void ShowPane()
    {
        var cat = _list.FirstOrDefault(c => c.Id == _selected) ?? _list[0];
        if (cat.NeedsUnlock && !_unlockedSession && ParentalLock.Shared.SettingsNeedPin(App.Settings.Prefs))
        {
            _pane.Child = new StackPanel
            {
                Spacing = 14,
                Margin = new Thickness(32, 24),
                MaxWidth = 560,
                HorizontalAlignment = HorizontalAlignment.Left,
                Children =
                {
                    new TextBlock { Text = cat.Label, FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White },
                    new TextBlock { Text = L10n.T("Enter your parental PIN to change settings."), FontSize = 15, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap },
                    TellioUI.PillButton(L10n.T("Unlock"), Icons.Lock, selected: true, onClick: () =>
                        TellioModals.PromptPin(_nav, L10n.T("Enter PIN"), () => { _unlockedSession = true; ShowPane(); }))
                }
            };
            return;
        }
        _pane.Child = cat.Build();
    }

    public static void OpenBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}

/// <summary>Version, updates, feedback, crash reports and acknowledgements.</summary>
public sealed class AboutSettingsView : Grid
{
    public AboutSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 10, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });

        void Render()
        {
            stack.Children.Clear();
            var prefs = App.Settings.Prefs;
            stack.Children.Add(new TextBlock { Text = L10n.T("About"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 8) });

            var updateLabel = UpdateChecker.Shared.UpdateAvailable
                ? L10n.Format("Build {0} available", UpdateChecker.Shared.Latest?.Build ?? 0)
                : (UpdateChecker.Shared.Latest is null ? L10n.T("Checking…") : L10n.T("Up to date"));
            stack.Children.Add(TellioUI.SettingCard(L10n.T("Version"), L10n.T("win.player.engine"), new TextBlock { Text = BuildMetadata.VersionDisplay, FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Brushes.White }));
            stack.Children.Add(TellioUI.SettingCard(L10n.T("Updates"), updateLabel, TellioUI.PillButton(UpdateChecker.Shared.UpdateAvailable ? L10n.T("Download") : L10n.T("Check now"), Icons.Refresh, selected: UpdateChecker.Shared.UpdateAvailable, onClick: () =>
            {
                if (UpdateChecker.Shared.UpdateAvailable && UpdateChecker.Shared.Latest?.HtmlUrl is { } url) SettingsView.OpenBrowser(url);
                else _ = UpdateChecker.Shared.CheckAsync();
            })));
            stack.Children.Add(TellioUI.SettingCard(L10n.T("Send feedback"),
                FeedbackService.IsAvailable ? L10n.T("Report a problem or suggest an idea") : L10n.T("Not in this build"),
                TellioUI.PillButton(L10n.T("Open"), Icons.ChevronRight, onClick: () => nav.Push(new FeedbackView(nav)))));
            stack.Children.Add(TellioUI.SettingCard(L10n.T("Send crash reports"),
                CrashReporting.IsAvailable ? L10n.T("Anonymous; no logins, links or watch history") : L10n.T("Not in this build"),
                TellioUI.Toggle(prefs.CrashReports, on =>
                {
                    App.Settings.UpdatePrefs(p => p.CrashReports = on);
                    CrashReporting.Apply(on);
                })));
            stack.Children.Add(TellioUI.SettingCard(L10n.T("Acknowledgements"), L10n.T("Open-source software in Tellio"),
                TellioUI.PillButton(L10n.T("Open"), Icons.ChevronRight, onClick: () => nav.Push(new AcknowledgementsView(nav)))));
        }

        UpdateChecker.Shared.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(Render);
        Render();
    }
}

public sealed class ConnectionsView : Grid
{
    private readonly NavigationCoordinator _nav;
    private readonly StackPanel _stack = new() { Spacing = 22, Margin = new Thickness(32, 24, 32, 60), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };

    public ConnectionsView(NavigationCoordinator nav)
    {
        _nav = nav;
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(_stack) });
        App.Settings.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(Render);
        TraktSync.Shared.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(Render);
        Render();
    }

    private void Render()
    {
        _stack.Children.Clear();
        _stack.Children.Add(TellioUI.BackLink(_nav));
        _stack.Children.Add(new TextBlock { Text = L10n.T("Connections"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });

        // TMDB
        var tmdbPanel = new StackPanel { Spacing = 4 };
        tmdbPanel.Children.Add(TellioUI.ListRowButton(
            L10n.T("TMDB API Read Access Token"),
            App.Settings.UsingBuiltInTmdb ? L10n.T("Using built-in token") : null,
            Icons.Link,
            trailing: string.IsNullOrEmpty(App.Settings.OwnTmdbToken) ? L10n.T("Default") : "••••••",
            onClick: () => TellioModals.PromptText(_nav, L10n.T("TMDB Token"), App.Settings.OwnTmdbToken, secure: true, allowsEmpty: true,
                onSave: tok => App.Settings.TmdbToken = tok)));
        _stack.Children.Add(TellioUI.GlassPanel("TMDB", tmdbPanel));

        // IPTV Accounts
        var iptvPanel = new StackPanel { Spacing = 4 };
        foreach (var acc in App.Settings.XtreamAccounts)
        {
            bool active = acc.Id == App.Settings.Xtream.Id;
            iptvPanel.Children.Add(TellioUI.ListRowButton(
                acc.DisplayName,
                acc.IsM3U ? "M3U Playlist" : $"{acc.Username} · {acc.Host}",
                Icons.Live,
                trailing: active ? L10n.T("Active") : L10n.T("Switch"),
                selected: active,
                trailingIcon: Icons.ChevronRight,
                onClick: () => _nav.Push(new EditIptvAccountView(_nav, acc))));
        }
        iptvPanel.Children.Add(TellioUI.ListRowButton(L10n.T("Add Xtream account"), icon: Icons.Plus,
            onClick: () => _nav.Push(new EditIptvAccountView(_nav, new XtreamAccount()))));
        iptvPanel.Children.Add(TellioUI.ListRowButton(L10n.T("Add M3U playlist"), icon: Icons.Plus,
            onClick: () => _nav.Push(new EditIptvAccountView(_nav, new XtreamAccount(), isM3uMode: true))));
        _stack.Children.Add(TellioUI.GlassPanel(L10n.T("Live TV (IPTV)"), iptvPanel));

        // Addons: each opens its own page (status, uses, order, rename, remove), like the Apple TV app
        var addonsPanel = new StackPanel { Spacing = 4 };
        foreach (var addon in App.Settings.Addons)
        {
            var id = addon.Id;
            addonsPanel.Children.Add(TellioUI.ListRowButton(
                addon.Name,
                addon.Enabled ? string.Join(", ", addon.Uses.Select(AddonEntry.UseLabel)) : L10n.T("Off"),
                Icons.Film,
                trailing: addon.Enabled ? null : L10n.T("Off"),
                trailingIcon: Icons.ChevronRight,
                dimmed: !addon.Enabled,
                onClick: () => _nav.Push(new AddonDetailView(_nav, id))));
        }
        addonsPanel.Children.Add(TellioUI.ListRowButton(L10n.T("Add addon"), icon: Icons.Plus,
            onClick: () => _nav.Push(new AddAddonView(_nav))));
        _stack.Children.Add(TellioUI.GlassPanel(L10n.T("Stremio addons"), addonsPanel));
        _stack.Children.Add(new TextBlock { Text = L10n.T("Movies and series play from your Stremio addons. Streams are tried in the order the addons are listed here."), FontSize = 12, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, -12, 0, 0) });

        // Trakt
        var traktPanel = new StackPanel { Spacing = 4 };
        if (TraktSync.Shared.IsSignedIn)
        {
            traktPanel.Children.Add(TellioUI.ListRowButton(L10n.T("Signed in"), TraktSync.Shared.Username, Icons.Check,
                trailing: TraktSync.Shared.Syncing ? L10n.T("Syncing…") : L10n.T("Sync now"),
                onClick: () => _ = TraktSync.Shared.SyncAsync()));
            traktPanel.Children.Add(TellioUI.ListRowButton(L10n.T("Sign out"), icon: Icons.Trash, destructive: true,
                onClick: () => TraktSync.Shared.SignOut()));
        }
        else
        {
            traktPanel.Children.Add(TellioUI.ListRowButton(L10n.T("Sign in with Trakt"), icon: Icons.Link,
                trailing: TraktSync.Shared.HasApp ? null : L10n.T("Add Client ID"),
                onClick: () =>
                {
                    if (!TraktSync.Shared.HasApp)
                        TellioModals.PromptText(_nav, "Trakt Client ID", TraktSync.Shared.ClientId, onSave: id => TraktSync.Shared.ClientId = id);
                    else
                        _ = StartTraktSignInAsync();
                }));
        }
        _stack.Children.Add(TellioUI.GlassPanel("Trakt", traktPanel));
    }

    private async Task StartTraktSignInAsync()
    {
        try
        {
            var code = await TraktSync.Shared.StartSignInAsync().ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                SettingsView.OpenBrowser(code.VerificationUrl);
                TellioModals.PromptConfirm(_nav, L10n.T("Trakt sign-in"),
                    $"Go to {code.VerificationUrl} and enter code:\n\n{code.UserCode}",
                    L10n.T("Close"), () => { });
            });
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(code.Interval, 3))).ConfigureAwait(false);
                var poll = await TraktSync.Shared.PollAsync(code).ConfigureAwait(false);
                if (poll is TraktPoll.Approved or TraktPoll.Expired or TraktPoll.Denied)
                {
                    Dispatcher.UIThread.Post(() => _nav.CloseModal());
                    break;
                }
            }
        }
        catch { }
    }
}

/// <summary>One addon: whether it's reachable, what it offers, what Tellio uses it for, its order, rename and remove.</summary>
public sealed class AddonDetailView : Grid
{
    private readonly NavigationCoordinator _nav;
    private readonly string _addonId;
    private readonly StackPanel _stack = new() { Spacing = 10, Margin = new Thickness(32, 24, 32, 60) };
    private AddonManifest? _manifest;
    private string _state = L10n.T("Checking…");
    private bool? _ok;

    public AddonDetailView(NavigationCoordinator nav, string addonId)
    {
        _nav = nav;
        _addonId = addonId;
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(_stack, 820) });
        App.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.Addons)) Dispatcher.UIThread.Post(Render);
        };
        AttachedToVisualTree += (_, _) => _ = CheckAsync();
        Render();
    }

    private AddonEntry? Addon => App.Settings.Addons.FirstOrDefault(a => a.Id == _addonId);
    private int Index => App.Settings.Addons.FindIndex(a => a.Id == _addonId);

    private async Task CheckAsync()
    {
        if (Addon is not { } addon || !Uri.TryCreate(addon.ManifestURL, UriKind.Absolute, out var uri)) return;
        try
        {
            var manifest = await new StremioAddonClient(uri).GetManifestAsync().ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                _manifest = manifest;
                _ok = true;
                _state = L10n.T("Working");
                App.Settings.NoteManifest(manifest, addon.Id);
                Render();
            });
        }
        catch
        {
            Dispatcher.UIThread.Post(() => { _ok = false; _state = L10n.T("Can't reach the addon"); Render(); });
        }
    }

    private void Update(Func<AddonEntry, AddonEntry> change)
    {
        App.Settings.Addons = App.Settings.Addons.Select(a => a.Id == _addonId ? change(a) : a).ToList();
    }

    private void Render()
    {
        _stack.Children.Clear();
        _stack.Children.Add(TellioUI.BackLink(_nav));
        if (Addon is not { } addon)
        {
            _stack.Children.Add(new TextBlock { Text = L10n.T("This addon has been removed."), FontSize = 15, Foreground = TellioColors.MutedWhiteBrush });
            return;
        }

        // Header: name and whether it's working
        var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center,
            Background = _ok switch { true => TellioColors.GoodBrush, false => TellioColors.DangerBrush, _ => TellioColors.SubtleWhiteBrush } };
        _stack.Children.Add(new TextBlock { Text = addon.Name, FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        _stack.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 0, 0, 6),
            Children = { dot, new TextBlock { Text = addon.Enabled ? _state : L10n.T("Off"), FontSize = 14, Foreground = TellioColors.MutedWhiteBrush } }
        });

        // About
        _stack.Children.Add(TellioUI.GroupLabel(L10n.T("About")));
        string address = Uri.TryCreate(addon.ManifestURL, UriKind.Absolute, out var u) ? u.Host : addon.ManifestURL;
        string provides = string.Join(", ", (_manifest?.Types ?? []).Select(TypeName));
        var about = new StackPanel { Spacing = 8 };
        about.Children.Add(InfoLine(L10n.T("Version"), _manifest?.Version ?? "—"));
        about.Children.Add(InfoLine(L10n.T("Provides"), provides.Length > 0 ? provides : "—"));
        about.Children.Add(InfoLine(L10n.T("Address"), address));
        if (!string.IsNullOrWhiteSpace(_manifest?.Description))
            about.Children.Add(new TextBlock { Text = _manifest.Description, FontSize = 13, LineHeight = 19, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) });
        _stack.Children.Add(new Border
        {
            Padding = new Thickness(18, 14),
            CornerRadius = new CornerRadius(10),
            Background = TellioColors.GlassBrush,
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(1),
            Child = about
        });

        // Use
        _stack.Children.Add(TellioUI.GroupLabel(L10n.T("Use")));
        _stack.Children.Add(TellioUI.SettingCard(L10n.T("Use this addon"),
            addon.Enabled ? null : L10n.T("Switched off: it isn't searched for anything, and keeps its settings for when you switch it back on."),
            TellioUI.Toggle(addon.Enabled, on => Update(a => a with { Enabled = on }))));
        if (addon.Enabled)
        {
            foreach (var use in Enum.GetValues<AddonUse>())
            {
                var u2 = use;
                _stack.Children.Add(TellioUI.SettingCard(AddonEntry.UseLabel(use), null,
                    TellioUI.Toggle(addon.Uses.Contains(use), on => Update(a =>
                    {
                        // Ticking or unticking a kind turns the automatic choice into the user's own.
                        var uses = new HashSet<AddonUse>(a.Uses);
                        if (on) uses.Add(u2); else uses.Remove(u2);
                        return a with { ChosenUses = uses };
                    }))));
            }
            var note = addon.ChosenUses is null
                ? L10n.T("Automatic: from what the addon says it offers. Untick what you don't want it searched for, e.g. a sports addon for movies.")
                : L10n.T("Chosen by you. Movies and series are only looked for in the addons ticked for them, and so are matches in Sports.");
            var noteRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Margin = new Thickness(4, 2, 0, 0) };
            noteRow.Children.Add(new TextBlock { Text = note, FontSize = 12, LineHeight = 17, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            if (addon.ChosenUses is not null)
                noteRow.Children.Add(TellioUI.PillButton(L10n.T("Back to automatic"), Icons.Refresh, onClick: () => Update(a => a with { ChosenUses = null })).WithGridColumn(1));
            _stack.Children.Add(noteRow);
        }

        // Order
        int index = Index, count = App.Settings.Addons.Count;
        _stack.Children.Add(TellioUI.GroupLabel(L10n.T("Order")));
        var up = TellioUI.PillButton(L10n.T("Move up"), Icons.ChevronLeft, onClick: () => Move(-1));
        var down = TellioUI.PillButton(L10n.T("Move down"), Icons.ChevronRight, onClick: () => Move(1));
        up.IsEnabled = index > 0;
        down.IsEnabled = index < count - 1;
        _stack.Children.Add(TellioUI.SettingCard(L10n.Format("{0} of {1}", index + 1, count),
            L10n.T("When streams are sorted by addon order (Settings → Streams), addons higher in the list come first."),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { up, down } }));

        // Rename / remove
        _stack.Children.Add(TellioUI.GroupLabel(L10n.T("Manage")));
        _stack.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                TellioUI.PillButton(L10n.T("Rename"), Icons.Info, onClick: () =>
                    TellioModals.PromptText(_nav, L10n.T("Rename addon"), addon.Name, onSave: name =>
                    {
                        if (!string.IsNullOrWhiteSpace(name)) Update(a => a with { Name = name.Trim() });
                    })),
                TellioUI.PillButton(L10n.T("Remove addon"), Icons.Trash, onClick: () =>
                    TellioModals.PromptConfirm(_nav, L10n.T("Remove this addon?"), addon.Name, L10n.T("Remove addon"), () =>
                    {
                        App.Settings.Addons = App.Settings.Addons.Where(a => a.Id != _addonId).ToList();
                        _nav.Pop();
                    }))
            }
        });
    }

    private void Move(int offset)
    {
        var list = App.Settings.Addons.ToList();
        int from = list.FindIndex(a => a.Id == _addonId);
        int to = from + offset;
        if (from < 0 || to < 0 || to >= list.Count) return;
        (list[from], list[to]) = (list[to], list[from]);
        App.Settings.Addons = list;
    }

    private static string TypeName(string type) => type.ToLowerInvariant() switch
    {
        "movie" => L10n.T("Movies"),
        "series" => L10n.T("Series"),
        "tv" or "channel" => L10n.T("Live TV"),
        "anime" => L10n.T("Anime"),
        _ => type
    };

    private static Control InfoLine(string title, string value) => new Grid
    {
        ColumnDefinitions = new ColumnDefinitions("140,*"),
        Children =
        {
            new TextBlock { Text = title, FontSize = 14, Foreground = TellioColors.MutedWhiteBrush },
            new TextBlock { Text = value, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis }.WithGridColumn(1)
        }
    };
}

/// <summary>Add a Stremio addon by its manifest address.</summary>
public sealed class AddAddonView : Grid
{
    public AddAddonView(NavigationCoordinator nav)
    {
        var input = new TextBox { Watermark = "https://…/manifest.json", HorizontalAlignment = HorizontalAlignment.Stretch };
        var status = new TextBlock { FontSize = 13, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap };
        Button? add = null;
        add = TellioUI.PillButton(L10n.T("Add addon"), Icons.Plus, selected: true, onClick: async () =>
        {
            if (StremioAddonClient.Normalize(input.Text ?? "") is not { } url)
            {
                status.Text = L10n.T("That isn't a valid address");
                return;
            }
            if (App.Settings.Addons.Any(a => a.ManifestURL == url.AbsoluteUri))
            {
                status.Text = L10n.T("Already added");
                return;
            }
            add!.IsEnabled = false;
            status.Text = L10n.T("Checking…");
            try
            {
                var manifest = await new StremioAddonClient(url).GetManifestAsync();
                App.Settings.Addons = App.Settings.Addons.Append(new AddonEntry
                {
                    ManifestURL = url.AbsoluteUri,
                    Name = manifest.Name,
                    DetectedUses = AppSettings.OfferedUses(manifest)
                }).ToList();
                nav.Pop();
            }
            catch
            {
                status.Text = L10n.T("Couldn't load it");
                add.IsEnabled = true;
            }
        });
        input.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); };

        var stack = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(32, 24, 32, 60),
            Children =
            {
                TellioUI.BackLink(nav),
                new TextBlock { Text = L10n.T("Add addon"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White },
                TellioUI.GroupLabel(L10n.T("Manifest address")),
                input,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { add, status } },
                new TextBlock
                {
                    Text = L10n.T("Use the manifest link from the addon's own configuration page (stremio:// links work too). Only results with a direct link can be played; torrent-only results are hidden."),
                    FontSize = 12, LineHeight = 17, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
                }
            }
        };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 720) });
        AttachedToVisualTree += (_, _) => input.Focus();
    }
}

public sealed class EditIptvAccountView : Grid
{
    public EditIptvAccountView(NavigationCoordinator nav, XtreamAccount initial, bool isM3uMode = false)
    {
        bool m3u = initial.IsM3U || isM3uMode;
        var nameBox = new TextBox { Text = initial.Name, Watermark = L10n.T("Name (optional)") };
        var serverBox = new TextBox { Text = initial.Server, Watermark = "http://example.com:8080" };
        var userBox = new TextBox { Text = initial.Username, Watermark = L10n.T("Username") };
        var passBox = new TextBox { Text = initial.Password, Watermark = L10n.T("Password"), PasswordChar = '•' };
        var playlistBox = new TextBox { Text = initial.PlaylistURL, Watermark = "https://.../playlist.m3u" };
        var guideBox = new TextBox { Text = initial.GuideURL, Watermark = "https://.../epg.xml.gz (optional)" };
        var status = new TextBlock { FontSize = 14, Foreground = TellioColors.MutedWhiteBrush };

        var stack = new StackPanel
        {
            Spacing = 14,
            Margin = new Thickness(32, 24, 32, 60),
            MaxWidth = 620,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children =
            {
                TellioUI.BackLink(nav),
                new TextBlock { Text = m3u ? L10n.T("M3U Playlist") : L10n.T("Xtream Codes"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White },
                nameBox
            }
        };

        if (m3u)
        {
            stack.Children.Add(playlistBox);
            stack.Children.Add(guideBox);
        }
        else
        {
            stack.Children.Add(serverBox);
            stack.Children.Add(userBox);
            stack.Children.Add(passBox);
        }

        XtreamAccount BuildAccount() => initial with
        {
            Name = (nameBox.Text ?? "").Trim(),
            Server = m3u ? "" : (serverBox.Text ?? "").Trim(),
            Username = m3u ? "" : (userBox.Text ?? "").Trim(),
            Password = m3u ? "" : (passBox.Text ?? ""),
            PlaylistURL = m3u ? (playlistBox.Text ?? "").Trim() : "",
            GuideURL = m3u ? (guideBox.Text ?? "").Trim() : ""
        };

        var saveBtn = TellioUI.PillButton(L10n.T("Save"), Icons.Check, selected: true, onClick: () =>
        {
            var acc = BuildAccount();
            if (!acc.IsConfigured) return;
            App.Settings.AddAccount(acc, use: true);
            nav.Pop();
        });
        var testBtn = TellioUI.PillButton(L10n.T("Test connection"), onClick: async () =>
        {
            status.Text = L10n.T("Checking…");
            try
            {
                var info = await new XtreamClient(BuildAccount(), App.Settings.Prefs.IptvUserAgent).AuthenticateAsync().ConfigureAwait(false);
                Dispatcher.UIThread.Post(() => status.Text = info);
            }
            catch (Exception ex)
            {
                Dispatcher.UIThread.Post(() => status.Text = ex.Message);
            }
        });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { saveBtn, testBtn } };
        if (initial.IsConfigured)
        {
            actions.Children.Add(TellioUI.PillButton(L10n.T("Delete"), Icons.Trash, onClick: () =>
            {
                App.Settings.RemoveAccount(initial.Id);
                nav.Pop();
            }));
        }

        stack.Children.Add(actions);
        stack.Children.Add(status);
        Children.Add(new ScrollViewer { Content = stack });
    }
}

public sealed class LiveTVSettingsView : Grid
{
    public LiveTVSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });

        void Render()
        {
            stack.Children.Clear();
            var prefs = App.Settings.Prefs;
            stack.Children.Add(TellioUI.BackLink(nav));
            stack.Children.Add(new TextBlock { Text = L10n.T("Live TV & Guide"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });

            var p = new StackPanel { Spacing = 4 };
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Layout"), trailing: prefs.LiveLayout.Label(),
                onClick: () => { App.Settings.UpdatePrefs(x => x.LiveLayout = x.LiveLayout == LiveLayout.Guide ? LiveLayout.List : LiveLayout.Guide); Render(); }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Stream format"), trailing: prefs.LiveFormat.Label(),
                onClick: () => { App.Settings.UpdatePrefs(x => x.LiveFormat = x.LiveFormat == LiveStreamFormat.Hls ? LiveStreamFormat.Ts : LiveStreamFormat.Hls); Render(); }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Channel switching"), trailing: prefs.ChannelSwitching.Label(),
                onClick: () => { App.Settings.UpdatePrefs(x => x.ChannelSwitching = x.ChannelSwitching == ChannelSwitching.Fast ? ChannelSwitching.Stable : ChannelSwitching.Fast); Render(); }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Show live preview in guide"), trailing: prefs.GuidePreview ? L10n.T("On") : L10n.T("Off"), selected: prefs.GuidePreview,
                onClick: () => { App.Settings.UpdatePrefs(x => x.GuidePreview = !x.GuidePreview); Render(); }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Show channel numbers"), trailing: prefs.ShowChannelNumbers ? L10n.T("On") : L10n.T("Off"), selected: prefs.ShowChannelNumbers,
                onClick: () => { App.Settings.UpdatePrefs(x => x.ShowChannelNumbers = !x.ShowChannelNumbers); Render(); }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Refresh guide now"), icon: Icons.Refresh,
                onClick: () => { _ = XtreamCache.Shared.ClearGuideAsync(); SportsGuide.Shared.Clear(); }));
            stack.Children.Add(TellioUI.GlassPanel(L10n.T("Options"), p));
        }
        Render();
    }
}

public sealed class ContentSettingsView : Grid
{
    public ContentSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });
        void Render()
        {
            stack.Children.Clear();
            var prefs = App.Settings.Prefs;
            stack.Children.Add(TellioUI.BackLink(nav));
            stack.Children.Add(new TextBlock { Text = L10n.T("Content"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });
            var p = new StackPanel { Spacing = 4 };
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Show provider movies"), trailing: prefs.ShowProviderMovies ? L10n.T("On") : L10n.T("Off"), selected: prefs.ShowProviderMovies,
                onClick: () => { App.Settings.UpdatePrefs(x => x.ShowProviderMovies = !x.ShowProviderMovies); Render(); }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Show provider series"), trailing: prefs.ShowProviderSeries ? L10n.T("On") : L10n.T("Off"), selected: prefs.ShowProviderSeries,
                onClick: () => { App.Settings.UpdatePrefs(x => x.ShowProviderSeries = !x.ShowProviderSeries); Render(); }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Unhide all hidden channels"), trailing: prefs.HiddenChannelIDs.Count.ToString(),
                onClick: () => { App.Settings.UpdatePrefs(x => x.HiddenChannelIDs.Clear()); Render(); }));
            stack.Children.Add(TellioUI.GlassPanel(L10n.T("Library"), p));
        }
        Render();
    }
}

public sealed class StreamSettingsView : Grid
{
    public StreamSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });
        void Render()
        {
            stack.Children.Clear();
            var prefs = App.Settings.Prefs;
            stack.Children.Add(TellioUI.BackLink(nav));
            stack.Children.Add(new TextBlock { Text = L10n.T("Streams"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });
            var p = new StackPanel { Spacing = 4 };
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Maximum resolution"), trailing: prefs.MaxResolution.Label(),
                onClick: () =>
                {
                    var all = Enum.GetValues<MaxResolution>();
                    var next = all[(Array.IndexOf(all, prefs.MaxResolution) + 1) % all.Length];
                    App.Settings.UpdatePrefs(x => x.MaxResolution = next);
                    Render();
                }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Sort order"), trailing: prefs.StreamSort.Label(),
                onClick: () => { App.Settings.UpdatePrefs(x => x.StreamSort = x.StreamSort == StreamSort.Quality ? StreamSort.Addon : StreamSort.Quality); Render(); }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Play first stream automatically"), trailing: prefs.AutoPlayFirstStream ? L10n.T("On") : L10n.T("Off"), selected: prefs.AutoPlayFirstStream,
                onClick: () => { App.Settings.UpdatePrefs(x => x.AutoPlayFirstStream = !x.AutoPlayFirstStream); Render(); }));
            stack.Children.Add(TellioUI.GlassPanel(L10n.T("Streams"), p));
        }
        Render();
    }
}

public sealed class PlayerSettingsView : Grid
{
    public PlayerSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 10, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });

        var prefs = App.Settings.Prefs;
        stack.Children.Add(TellioUI.BackLink(nav));
        stack.Children.Add(new TextBlock { Text = L10n.T("Playback"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });
        stack.Children.Add(new TextBlock { Text = L10n.T("Changes apply to the next thing you play."), FontSize = 13, Foreground = TellioColors.MutedWhiteBrush });

        stack.Children.Add(TellioUI.GroupLabel(L10n.T("Video (mpv)")));
        stack.Children.Add(TellioUI.SettingCard(L10n.T("Hardware decoding"),
            L10n.T("Uses your graphics card. Turn it off if you see green or black frames."),
            TellioUI.Choice([("auto-safe", L10n.T("Automatic")), ("d3d11va", "Direct3D 11 (d3d11va)"), ("no", L10n.T("Off (software)"))],
                prefs.WindowsHwdec, v => App.Settings.UpdatePrefs(p => p.WindowsHwdec = v))));
        stack.Children.Add(TellioUI.SettingCard(L10n.T("Upscale low-resolution video"),
            L10n.T("Sharper upscaling for SD and 720p channels; uses more of your graphics card."),
            TellioUI.Toggle(prefs.UpscaleLowResolution, on => App.Settings.UpdatePrefs(p => p.UpscaleLowResolution = on))));
        stack.Children.Add(TellioUI.SettingCard(L10n.T("HDR tone mapping"),
            L10n.T("How HDR films and series are converted for the screen. Tellio draws video in SDR, so HDR is always tone-mapped."),
            TellioUI.Choice([("auto", L10n.T("Automatic")), ("bt.2390", "BT.2390"), ("spline", L10n.T("Spline (brighter)")), ("reinhard", "Reinhard"), ("clip", L10n.T("Clip"))],
                prefs.WindowsToneMapping, v => App.Settings.UpdatePrefs(p => p.WindowsToneMapping = v))));
        stack.Children.Add(TellioUI.SettingCard(L10n.T("Smooth motion"),
            L10n.T("Fits films to your display's refresh rate with frame blending, to stop judder on pans. Not used for live TV."),
            TellioUI.Toggle(prefs.WindowsSmoothMotion, on => App.Settings.UpdatePrefs(p => p.WindowsSmoothMotion = on))));

        stack.Children.Add(TellioUI.GroupLabel(L10n.T("Audio")));
        stack.Children.Add(TellioUI.SettingCard(L10n.T("Audio passthrough"),
            L10n.T("Send Dolby and DTS to your receiver or soundbar over HDMI or S/PDIF."),
            TellioUI.Toggle(prefs.WindowsAudioPassthrough, on => App.Settings.UpdatePrefs(p => p.WindowsAudioPassthrough = on))));
        stack.Children.Add(TellioUI.SettingCard(L10n.T("Dialogue boost"),
            L10n.T("Makes speech easier to hear over music and effects."),
            TellioUI.Toggle(prefs.DialogueBoost, on => App.Settings.UpdatePrefs(p => p.DialogueBoost = on))));
        stack.Children.Add(TellioUI.SettingCard(L10n.T("Night mode"),
            L10n.T("Evens out loud and quiet parts so you can keep the volume down."),
            TellioUI.Toggle(prefs.NightMode, on => App.Settings.UpdatePrefs(p => p.NightMode = on))));

        stack.Children.Add(TellioUI.GroupLabel(L10n.T("Window")));
        stack.Children.Add(TellioUI.SettingCard(L10n.T("Open live channels in the mini player"),
            L10n.T("Keep watching in a small always-on-top window while you work."),
            TellioUI.Toggle(prefs.WindowsMiniPlayerForLive, on => App.Settings.UpdatePrefs(p => p.WindowsMiniPlayerForLive = on))));
    }
}

public sealed class SubtitleSettingsView : Grid
{
    public SubtitleSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });
        void Render()
        {
            stack.Children.Clear();
            var prefs = App.Settings.Prefs;
            stack.Children.Add(TellioUI.BackLink(nav));
            stack.Children.Add(new TextBlock { Text = L10n.T("Subtitles"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });
            var p = new StackPanel { Spacing = 4 };
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Show automatically"), trailing: prefs.AutoSubtitles ? L10n.T("On") : L10n.T("Off"), selected: prefs.AutoSubtitles,
                onClick: () => { App.Settings.UpdatePrefs(x => x.AutoSubtitles = !x.AutoSubtitles); Render(); }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Size"), trailing: prefs.SubtitleSize.Label(),
                onClick: () =>
                {
                    var all = Enum.GetValues<SubtitleSize>();
                    var next = all[(Array.IndexOf(all, prefs.SubtitleSize) + 1) % all.Length];
                    App.Settings.UpdatePrefs(x => x.SubtitleSize = next);
                    Render();
                }));
            stack.Children.Add(TellioUI.GlassPanel(L10n.T("Subtitles"), p));
        }
        Render();
    }
}

public sealed class LanguageSettingsView : Grid
{
    public LanguageSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });
        void Render()
        {
            stack.Children.Clear();
            stack.Children.Add(TellioUI.BackLink(nav));
            stack.Children.Add(new TextBlock { Text = L10n.T("Language"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });
            var p = new StackPanel { Spacing = 4 };
            foreach (var (code, name) in AppLanguage.Options)
            {
                bool selected = AppLanguage.Chosen == code;
                p.Children.Add(TellioUI.ListRowButton(name, selected: selected, trailingIcon: selected ? Icons.Check : null, onClick: () =>
                {
                    AppLanguage.Chosen = code;
                    L10n.LoadCatalog(code, c =>
                    {
                        var uri = new Uri($"avares://Tellio/Assets/Locales/{c}.json");
                        return Avalonia.Platform.AssetLoader.Exists(uri) ? Avalonia.Platform.AssetLoader.Open(uri) : null;
                    });
                    Render();
                }));
            }
            stack.Children.Add(TellioUI.GlassPanel(L10n.T("App language"), p));
        }
        Render();
    }
}

public sealed class HomeScreenSettingsView : Grid
{
    public HomeScreenSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });
        void Render()
        {
            stack.Children.Clear();
            stack.Children.Add(TellioUI.BackLink(nav));
            stack.Children.Add(new TextBlock { Text = L10n.T("Home screen"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });
            var p = new StackPanel { Spacing = 4 };
            foreach (var row in App.Settings.HomeRowOrder)
            {
                bool shown = !App.Settings.Prefs.HiddenHomeRows.Contains(row.WireValue());
                p.Children.Add(TellioUI.ListRowButton(row.Title(), trailing: shown ? L10n.T("Shown") : L10n.T("Hidden"), selected: shown,
                    onClick: () =>
                    {
                        App.Settings.UpdatePrefs(x =>
                        {
                            if (!x.HiddenHomeRows.Add(row.WireValue())) x.HiddenHomeRows.Remove(row.WireValue());
                        });
                        Render();
                    }));
            }
            stack.Children.Add(TellioUI.GlassPanel(L10n.T("Rows"), p));
        }
        Render();
    }
}

public sealed class AppearanceSettingsView : Grid
{
    public AppearanceSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });
        void Render()
        {
            stack.Children.Clear();
            stack.Children.Add(TellioUI.BackLink(nav));
            stack.Children.Add(new TextBlock { Text = L10n.T("Appearance"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });
            var p = new StackPanel { Spacing = 4 };
            foreach (var style in Enum.GetValues<BackgroundStyle>())
            {
                bool selected = App.Settings.Prefs.BackgroundStyle == style;
                p.Children.Add(TellioUI.ListRowButton(style.Label(), selected: selected, trailingIcon: selected ? Icons.Check : null,
                    onClick: () =>
                    {
                        App.Settings.UpdatePrefs(x => x.BackgroundStyle = style);
                        nav.NotifyBackgroundChanged();
                        Render();
                    }));
            }
            stack.Children.Add(TellioUI.GlassPanel(L10n.T("Background"), p));
        }
        Render();
    }
}

public sealed class SportsSettingsView : Grid
{
    public SportsSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });
        void Render()
        {
            stack.Children.Clear();
            var prefs = App.Settings.Prefs;
            stack.Children.Add(TellioUI.BackLink(nav));
            stack.Children.Add(new TextBlock { Text = L10n.T("Sports"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });
            var p = new StackPanel { Spacing = 4 };
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Remind me about my teams' matches"),
                trailing: prefs.RemindTeamMatches ? L10n.T("On") : L10n.T("Off"), selected: prefs.RemindTeamMatches,
                onClick: () => { App.Settings.UpdatePrefs(x => x.RemindTeamMatches = !x.RemindTeamMatches); Render(); }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Reminder lead time"),
                trailing: ReminderLead.Options.FirstOrDefault(o => o.Minutes == prefs.ReminderLeadMinutes).Label,
                onClick: () =>
                {
                    var opts = ReminderLead.Options;
                    int cur = -1;
                    for (int i = 0; i < opts.Count; i++) if (opts[i].Minutes == prefs.ReminderLeadMinutes) cur = i;
                    var next = opts[(cur + 1) % opts.Count].Minutes;
                    App.Settings.UpdatePrefs(x => x.ReminderLeadMinutes = next);
                    Render();
                }));
            stack.Children.Add(TellioUI.GlassPanel(L10n.T("Sports"), p));
        }
        Render();
    }
}

public sealed class ParentalSettingsView : Grid
{
    public ParentalSettingsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(stack, 820) });
        void Render()
        {
            stack.Children.Clear();
            var prefs = App.Settings.Prefs;
            stack.Children.Add(TellioUI.BackLink(nav));
            stack.Children.Add(new TextBlock { Text = L10n.T("Parental controls"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });
            var p = new StackPanel { Spacing = 4 };
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Parental controls"),
                trailing: prefs.ParentalControlsOn ? L10n.T("On") : L10n.T("Off"), selected: prefs.ParentalControlsOn,
                onClick: () =>
                {
                    if (!prefs.ParentalControlsOn && !ParentalLock.Shared.HasPin)
                    {
                        TellioModals.PromptPin(nav, L10n.T("Set a 4-digit PIN"), () => { }, settingNewPin: true, onPinChosen: pin =>
                        {
                            ParentalLock.Shared.SetPin(pin);
                            App.Settings.UpdatePrefs(x => x.ParentalControlsOn = true);
                            Render();
                        });
                    }
                    else
                    {
                        App.Settings.UpdatePrefs(x => x.ParentalControlsOn = !x.ParentalControlsOn);
                        Render();
                    }
                }));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Change PIN"), icon: Icons.Lock,
                onClick: () => TellioModals.PromptPin(nav, L10n.T("New 4-digit PIN"), () => { }, settingNewPin: true, onPinChosen: pin =>
                {
                    ParentalLock.Shared.SetPin(pin);
                    Render();
                })));
            p.Children.Add(TellioUI.ListRowButton(L10n.T("Lock now"), icon: Icons.Lock,
                onClick: () => { ParentalLock.Shared.LockNow(); Render(); }));
            stack.Children.Add(TellioUI.GlassPanel(L10n.T("Parental controls"), p));
        }
        Render();
    }
}

public sealed class BackupView : Grid
{
    private readonly NavigationCoordinator _nav;
    private readonly StackPanel _stack = new() { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
    private bool? _serverOk;
    private string? _newCode;
    private string? _message;

    public BackupView(NavigationCoordinator nav)
    {
        _nav = nav;
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(_stack) });
        Render();
    }

    private void Render()
    {
        _stack.Children.Clear();
        var backup = BackupService.Shared;
        _stack.Children.Add(TellioUI.BackLink(_nav));
        _stack.Children.Add(new TextBlock { Text = L10n.T("Backup & restore"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });

        var srv = new StackPanel { Spacing = 4 };
        srv.Children.Add(TellioUI.ListRowButton(L10n.T("Server"), icon: Icons.Link,
            trailing: string.IsNullOrEmpty(backup.ServerUrl) ? L10n.T("Not set") : backup.ServerUrl,
            onClick: () => TellioModals.PromptText(_nav, L10n.T("Server"), backup.ServerUrl, "https://backup.example.com", onSave: s => { backup.ServerUrl = s; _serverOk = null; Render(); })));
        srv.Children.Add(TellioUI.ListRowButton(L10n.T("Password"), icon: Icons.Lock,
            trailing: string.IsNullOrEmpty(backup.Password) ? L10n.T("Not set") : "••••••",
            onClick: () => TellioModals.PromptText(_nav, L10n.T("Password"), backup.Password, secure: true, onSave: p => { backup.Password = p; _serverOk = null; Render(); })));
        if (backup.IsConfigured)
        {
            srv.Children.Add(TellioUI.ListRowButton(L10n.T("Check connection"), icon: Icons.Check,
                trailing: _serverOk.HasValue ? (_serverOk.Value ? L10n.T("Working") : L10n.T("Not reachable")) : null,
                onClick: async () => { _serverOk = await backup.CheckServerAsync().ConfigureAwait(false); Dispatcher.UIThread.Post(Render); }));
        }
        _stack.Children.Add(TellioUI.GlassPanel(L10n.T("Your backup server"), srv));

        var act = new StackPanel { Spacing = 4 };
        act.Children.Add(TellioUI.ListRowButton(L10n.T("Back up to a code"),
            L10n.T("Logins, addons, My List, teams, watch history, reminders, Trakt and settings"),
            Icons.Folder,
            onClick: async () =>
            {
                _message = L10n.T("Working…");
                Render();
                try { _newCode = await backup.BackUpAsync(App.Settings).ConfigureAwait(false); _message = null; }
                catch (Exception ex) { _message = L10n.Format("Backup failed: {0}", ex.Message); }
                Dispatcher.UIThread.Post(Render);
            }));
        act.Children.Add(TellioUI.ListRowButton(L10n.T("Restore from a code"), icon: Icons.Refresh,
            onClick: () => TellioModals.PromptText(_nav, L10n.T("Backup code"), placeholder: "ABCD2345", onSave: code =>
                TellioModals.PromptConfirm(_nav, L10n.T("Restore this backup?"),
                    L10n.T("Your logins, addons, lists, history and settings here are replaced by the backup's."),
                    L10n.T("Restore"), async () =>
                    {
                        try
                        {
                            await backup.RestoreAsync(code, App.Settings).ConfigureAwait(false);
                            _newCode = null;
                            _message = L10n.T("Restored. Everything from the backup is in place.");
                        }
                        catch (Exception ex) { _message = L10n.Format("Restore failed: {0}", ex.Message); }
                        Dispatcher.UIThread.Post(Render);
                    }))));
        _stack.Children.Add(TellioUI.GlassPanel(L10n.T("Backup & restore"), act));

        if (!string.IsNullOrEmpty(_newCode))
        {
            var tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
            for (int i = 0; i < _newCode.Length; i++)
            {
                if (i == 4) tiles.Children.Add(new TextBlock { Text = "·", FontSize = 28, FontWeight = FontWeight.Black, Foreground = TellioColors.MutedWhiteBrush, VerticalAlignment = VerticalAlignment.Center });
                tiles.Children.Add(new Border
                {
                    Width = 44,
                    Height = 58,
                    CornerRadius = new CornerRadius(10),
                    Background = Brushes.White,
                    Child = new TextBlock { Text = _newCode[i].ToString(), FontSize = 26, FontWeight = FontWeight.Black, Foreground = TellioColors.InkBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                });
            }
            _stack.Children.Add(TellioUI.GlassPanel(L10n.T("BACKUP READY · KEPT FOR 30 DAYS"), tiles));
        }
        if (!string.IsNullOrEmpty(_message))
            _stack.Children.Add(new TextBlock { Text = _message, FontSize = 15, Foreground = TellioColors.MutedWhiteBrush });
    }
}

public sealed class FeedbackView : Grid
{
    public FeedbackView(NavigationCoordinator nav)
    {
        var kind = FeedbackService.Kind.Problem;
        var msgBox = new TextBox { Watermark = L10n.T("What happened or what would help?"), Height = 130, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        var contactBox = new TextBox { Watermark = L10n.T("Optional contact (kept private)") };
        var status = new TextBlock { FontSize = 14, Foreground = TellioColors.MutedWhiteBrush };
        var kindPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

        void RenderKinds()
        {
            kindPanel.Children.Clear();
            foreach (var k in Enum.GetValues<FeedbackService.Kind>())
            {
                var captured = k;
                kindPanel.Children.Add(TellioUI.PillButton(FeedbackService.Label(k), selected: kind == k,
                    onClick: () => { kind = captured; RenderKinds(); }));
            }
        }
        RenderKinds();

        var sendBtn = TellioUI.PillButton(L10n.T("Send"), Icons.Check, selected: true, onClick: async () =>
        {
            var text = (msgBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text)) return;
            status.Text = L10n.T("Sending…");
            try
            {
                int num = await FeedbackService.SendAsync(kind, text, (contactBox.Text ?? "").Trim(), true).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() => status.Text = L10n.Format("Sent (#{0}). Thank you!", num));
            }
            catch (Exception ex) { Dispatcher.UIThread.Post(() => status.Text = ex.Message); }
        });

        var stack = new StackPanel
        {
            Spacing = 16,
            Margin = new Thickness(32, 24, 32, 60),
            MaxWidth = 700,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children =
            {
                TellioUI.BackLink(nav),
                new TextBlock { Text = L10n.T("Send feedback"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White },
                kindPanel,
                msgBox,
                contactBox,
                sendBtn,
                status
            }
        };
        Children.Add(new ScrollViewer { Content = stack });
    }
}

public sealed class AcknowledgementsView : Grid
{
    public AcknowledgementsView(NavigationCoordinator nav)
    {
        var stack = new StackPanel { Spacing = 16, Margin = new Thickness(32, 24, 32, 60), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(TellioUI.BackLink(nav));
        stack.Children.Add(new TextBlock { Text = L10n.T("Acknowledgements"), FontSize = 26, FontWeight = FontWeight.Black, Foreground = Brushes.White });
        stack.Children.Add(new TextBlock
        {
            Text = "Playback powered by libmpv / FFmpeg (LGPL), Anime4K (MIT), Sentry .NET SDK (MIT), and Avalonia UI (MIT).",
            FontSize = 15,
            Foreground = TellioColors.MutedWhiteBrush,
            TextWrapping = TextWrapping.Wrap
        });

        var licDir = Path.Combine(AppContext.BaseDirectory, "Licenses");
        if (Directory.Exists(licDir))
        {
            foreach (var file in Directory.GetFiles(licDir, "*.txt").OrderBy(f => f))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var body = File.ReadAllText(file);
                if (body.Length > 1500) body = body[..1500] + "\n…";
                stack.Children.Add(TellioUI.GlassPanel(name, new TextBlock
                {
                    Text = body,
                    FontSize = 12,
                    Foreground = TellioColors.MutedWhiteBrush,
                    TextWrapping = TextWrapping.Wrap
                }));
            }
        }
        Children.Add(new ScrollViewer { Content = stack });
    }
}

public sealed class SetupView : Grid
{
    public SetupView(NavigationCoordinator nav, Action onDone)
    {
        Children.Add(new AppBackgroundControl());
        var center = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 22,
            MaxWidth = 760,
            Margin = new Thickness(32)
        };

        center.Children.Add(new TextBlock
        {
            Text = L10n.T("Welcome to Tellio"),
            FontSize = 44,
            FontWeight = FontWeight.Black,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        center.Children.Add(new TextBlock
        {
            Text = L10n.T("A player for your own Stremio addons and IPTV account. Tellio doesn't come with any channels or streams of its own."),
            FontSize = 18,
            Foreground = TellioColors.MutedWhiteBrush,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center
        });
        center.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                TellioUI.PillButton(L10n.T("Get started"), Icons.Play, selected: true, onClick: () =>
                {
                    App.Settings.UpdatePrefs(p => p.SetupDone = true);
                    onDone();
                    nav.SelectTab(AppTab.Settings);
                    nav.Push(new ConnectionsView(nav));
                }),
                TellioUI.PillButton(L10n.T("Restore from a backup"), Icons.Refresh, onClick: () =>
                {
                    App.Settings.UpdatePrefs(p => p.SetupDone = true);
                    onDone();
                    nav.SelectTab(AppTab.Settings);
                    nav.Push(new BackupView(nav));
                }),
                TellioUI.PillButton(L10n.T("Skip"), onClick: () =>
                {
                    App.Settings.UpdatePrefs(p => p.SetupDone = true);
                    onDone();
                })
            }
        });
        Children.Add(center);
    }
}
