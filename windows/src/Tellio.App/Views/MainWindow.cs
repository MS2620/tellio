using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Tellio.App.Models;
using Tellio.App.Services;
using Tellio.App.Themes;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;
using Tellio.Player;

namespace Tellio.App.Views;

public sealed class MainWindow : Window
{
    private const double TitleBarHeight = 40;
    private const double RailWidth = 220;

    private readonly AppSettings _settings;
    private readonly PlayerEngineHolder _playerHolder;
    private readonly NavigationCoordinator _nav = new();

    private readonly AppBackgroundControl _background = new();
    private readonly Grid _root = new();
    private readonly StackPanel _railTop = new() { Spacing = 2 };
    private readonly StackPanel _railBottom = new() { Spacing = 2 };
    private readonly Border _contentHost = new();
    private readonly Border _playerLayer = new() { IsVisible = false };
    private readonly Border _multiviewLayer = new() { IsVisible = false };
    private readonly Border _setupLayer = new() { IsVisible = false };
    private readonly Border _modalLayer = new() { IsVisible = false };
    private readonly ReminderBannerOverlay _reminderBanner;
    private readonly Border _updateBanner = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24) };

    private readonly Dictionary<AppTab, Control> _tabRoots = new();
    private MiniPlayerWindow? _miniPlayer;
    private readonly CancellationTokenSource _bgCts = new();

    public MainWindow(AppSettings settings, PlayerEngineHolder playerHolder)
    {
        _settings = settings;
        _playerHolder = playerHolder;
        _reminderBanner = new ReminderBannerOverlay(_nav);

        Title = "Tellio";
        Width = 1440;
        Height = 900;
        MinWidth = 1000;
        MinHeight = 640;
        Background = TellioColors.BaseBrush;

        // Our own title bar: the content runs up to the top edge and Windows keeps its
        // minimise / maximise / close buttons (with snap layouts) in the top-right corner.
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.PreferSystemChrome;
        ExtendClientAreaTitleBarHeightHint = TitleBarHeight;

        _tabRoots[AppTab.Home] = new CatalogView(_nav, CatalogView.Mode.Home);
        _tabRoots[AppTab.Movies] = new CatalogView(_nav, CatalogView.Mode.Movies);
        _tabRoots[AppTab.Series] = new CatalogView(_nav, CatalogView.Mode.Series);
        _tabRoots[AppTab.Calendar] = new CalendarView(_nav);
        _tabRoots[AppTab.Live] = new LiveTVView(_nav, _playerHolder);
        _tabRoots[AppTab.Sports] = new SportsView(_nav);
        _tabRoots[AppTab.Search] = new SearchView(_nav);
        _tabRoots[AppTab.Reminders] = new RemindersView(_nav);
        _tabRoots[AppTab.Settings] = new SettingsView(_nav);

        _root.Children.Add(_background);
        _root.Children.Add(BuildShell());
        _root.Children.Add(_multiviewLayer);
        _root.Children.Add(_playerLayer);
        _root.Children.Add(_setupLayer);
        _root.Children.Add(_reminderBanner);
        _root.Children.Add(_updateBanner);
        _root.Children.Add(_modalLayer);
        Content = _root;

        _nav.StateChanged += RefreshContent;
        _nav.TabSelected += _ => RefreshRail();
        _nav.BackgroundChanged += () => _background.UpdateStyle(_settings.Prefs.BackgroundStyle);
        _nav.PlayRequested += OpenPlayer;
        _nav.MiniPlayerRequested += OpenMiniPlayer;
        _nav.ModalRequested += modal => { _modalLayer.Child = modal; _modalLayer.IsVisible = true; };
        _nav.ModalClosed += () => { _modalLayer.IsVisible = false; _modalLayer.Child = null; };

        MultiviewStore.Shared.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MultiviewStore.Presented))
                Dispatcher.UIThread.Post(RefreshMultiview);
        };

        ReminderStore.Shared.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReminderStore.MatchToOpen))
                Dispatcher.UIThread.Post(OpenPendingReminderMatch);
        };

        UpdateChecker.Shared.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UpdateChecker.ShowCard))
                Dispatcher.UIThread.Post(RefreshUpdateCard);
        };

        KeyDown += OnGlobalKeyDown;
        // Dragging by the top strip works on every screen, including the player, setup and
        // dialogs that cover the title bar. Buttons and other controls there handle their own
        // presses first, so only presses on empty space move the window.
        AddHandler(PointerPressedEvent, OnTopStripPressed, RoutingStrategies.Bubble);
        Closed += (_, _) => { _bgCts.Cancel(); _miniPlayer?.Close(); };

        RefreshRail();
        RefreshContent();
        if (!_settings.Prefs.SetupDone) ShowSetup();

        _ = ReminderStore.Shared.RunAsync(a => Dispatcher.UIThread.Post(a), _bgCts.Token);
        _ = LiveScores.Shared.RunAsync(a => Dispatcher.UIThread.Post(a), _bgCts.Token);
        _ = TraktSync.Shared.RunAsync(a => Dispatcher.UIThread.Post(a), _bgCts.Token);
        _ = _settings.DetectAddonUsesAsync(_bgCts.Token);
        _ = UpdateChecker.Shared.CheckAsync(_bgCts.Token);
    }

    private void OnTopStripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || WindowState == WindowState.FullScreen) return;
        var point = e.GetCurrentPoint(_root);
        if (!point.Properties.IsLeftButtonPressed || point.Position.Y > TitleBarHeight) return;
        e.Handled = true;
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            BeginMoveDrag(e);
    }

    // When maximised, Windows pushes the extended frame past the screen edge; pad it back in.
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OffScreenMarginProperty || change.Property == WindowStateProperty)
            _root.Margin = WindowState == WindowState.Maximized ? OffScreenMargin : default;
    }

    // ── Shell: title bar, navigation rail and the content panel ──────────────

    private Control BuildShell()
    {
        var shell = new Grid
        {
            RowDefinitions = new RowDefinitions($"{TitleBarHeight},*"),
            ColumnDefinitions = new ColumnDefinitions($"{RailWidth},*")
        };

        var titleBar = BuildTitleBar();
        Grid.SetColumnSpan(titleBar, 2);
        shell.Children.Add(titleBar);

        var rail = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Margin = new Thickness(10, 8, 10, 12)
        };
        rail.Children.Add(_railTop);
        _railBottom.WithGridRow(2);
        rail.Children.Add(_railBottom);
        Grid.SetRow(rail, 1);
        shell.Children.Add(rail);

        _contentHost.CornerRadius = new CornerRadius(12, 0, 0, 0);
        _contentHost.ClipToBounds = true;
        _contentHost.Background = TellioColors.PanelBrush;
        _contentHost.BorderBrush = TellioColors.GlassBorderBrush;
        _contentHost.BorderThickness = new Thickness(1, 1, 0, 0);
        Grid.SetRow(_contentHost, 1);
        Grid.SetColumn(_contentHost, 1);
        shell.Children.Add(_contentHost);

        return shell;
    }

    private Control BuildTitleBar()
    {
        var bar = new Grid
        {
            Background = Brushes.Transparent, // hit-testable so the empty space drags the window
            ColumnDefinitions = new ColumnDefinitions("Auto,*,150")
        };

        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(14, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Children =
            {
                new Border
                {
                    Width = 18, Height = 18, CornerRadius = new CornerRadius(4), ClipToBounds = true,
                    Child = new Image { Source = new Avalonia.Media.Imaging.Bitmap(AssetLoader.Open(new Uri("avares://Tellio/Assets/TellioLogo.png"))), Stretch = Stretch.UniformToFill }
                },
                new TextBlock { Text = "Tellio", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = TellioColors.MutedWhiteBrush, VerticalAlignment = VerticalAlignment.Center }
            }
        };
        bar.Children.Add(brand);

        var searchBox = new Border
        {
            Width = 420,
            Height = 30,
            CornerRadius = new CornerRadius(8),
            Background = TellioColors.GlassBrush,
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 0),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                ColumnSpacing = 8,
                Children =
                {
                    Icons.Make(Icons.Search, 15, TellioColors.MutedWhiteBrush),
                    new TextBlock
                    {
                        Text = L10n.T("Search films, series and channels"),
                        FontSize = 13,
                        Foreground = TellioColors.MutedWhiteBrush,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    }.WithGridColumn(1),
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 4,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children = { TellioUI.Kbd("Ctrl"), TellioUI.Kbd("K") }
                    }.WithGridColumn(2)
                }
            }
        };
        var searchButton = new Button
        {
            Content = searchBox,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(searchButton, L10n.T("Search") + " (Ctrl+K)");
        searchButton.Click += (_, _) => _nav.SelectTab(AppTab.Search);
        searchButton.PointerEntered += (_, _) => searchBox.Background = TellioColors.GlassStrongBrush;
        searchButton.PointerExited += (_, _) => searchBox.Background = TellioColors.GlassBrush;
        searchButton.WithGridColumn(1);
        bar.Children.Add(searchButton);

        return bar;
    }

    private void RefreshRail()
    {
        _railTop.Children.Clear();
        _railBottom.Children.Clear();

        // Watch (films and series) · Live (channels and sport) · Search, with a gap between groups.
        var groups = new[]
        {
            new (AppTab Tab, string Label, string Icon)[]
            {
                (AppTab.Home, L10n.T("tab.home"), Icons.Home),
                (AppTab.Movies, L10n.T("tab.movies"), Icons.Film),
                (AppTab.Series, L10n.T("tab.series"), Icons.Tv),
                (AppTab.Calendar, L10n.T("Calendar"), Icons.Calendar),
            },
            new (AppTab Tab, string Label, string Icon)[]
            {
                (AppTab.Live, L10n.T("tab.liveTV"), Icons.Live),
                (AppTab.Sports, L10n.T("Sports"), Icons.Sports),
            },
            new (AppTab Tab, string Label, string Icon)[]
            {
                (AppTab.Search, L10n.T("Search"), Icons.Search),
            }
        };
        for (int g = 0; g < groups.Length; g++)
        {
            if (g > 0)
                _railTop.Children.Add(new Border { Height = 1, Margin = new Thickness(12, 8), Background = TellioColors.GlassBorderBrush });
            foreach (var (tab, label, icon) in groups[g])
                _railTop.Children.Add(RailItem(tab, label, icon));
        }

        int dueCount = ReminderStore.Shared.Reminders.Count + ReminderStore.Shared.Matches.Count;
        _railBottom.Children.Add(RailItem(AppTab.Reminders, L10n.T("Reminders"), Icons.Bell, dueCount > 0 ? dueCount.ToString() : null));
        _railBottom.Children.Add(RailItem(AppTab.Settings, L10n.T("Settings"), Icons.Settings));
    }

    private Button RailItem(AppTab tab, string label, string icon, string? badge = null)
    {
        bool selected = _nav.CurrentTab == tab;
        var fg = selected ? Brushes.White : TellioColors.MutedWhiteBrush;

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 14,
            VerticalAlignment = VerticalAlignment.Center
        };
        var pathIcon = Icons.Make(icon, 19, fg);
        row.Children.Add(pathIcon);
        var text = new TextBlock
        {
            Text = label,
            FontSize = 14,
            FontWeight = selected ? FontWeight.Bold : FontWeight.SemiBold,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center
        }.WithGridColumn(1);
        row.Children.Add(text);
        if (badge is not null)
        {
            row.Children.Add(new Border
            {
                MinWidth = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = TellioColors.GlassStrongBrush,
                Padding = new Thickness(6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = badge, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }
            }.WithGridColumn(2));
        }

        var indicator = new Border
        {
            Width = 3,
            Height = 18,
            CornerRadius = new CornerRadius(2),
            Background = TellioColors.AccentBrush,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = selected
        };

        var body = new Border
        {
            Height = 40,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 0),
            Background = selected ? TellioColors.SelectedBrush : Brushes.Transparent,
            Child = row
        };

        var btn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new Grid { Children = { body, indicator } },
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(btn, label);
        ToolTip.SetShowDelay(btn, 900);
        btn.Click += (_, _) =>
        {
            if (_nav.CurrentTab == tab) _nav.ClearStack();
            else _nav.SelectTab(tab);
        };
        btn.PointerEntered += (_, _) => { if (!selected) body.Background = TellioColors.HoverBrush; };
        btn.PointerExited += (_, _) => { if (!selected) body.Background = Brushes.Transparent; };
        return btn;
    }

    private void RefreshContent()
    {
        _contentHost.Child = _nav.TopPage ?? _tabRoots[_nav.CurrentTab];
    }

    // ── Layers ────────────────────────────────────────────────────────────────

    private void OpenPlayer(PlaybackRequest req)
    {
        // A live channel can go straight to the mini player (Settings → Playback).
        if (req.IsLive && req.Live is not null && !req.FullPlayer && _settings.Prefs.WindowsMiniPlayerForLive && _miniPlayer is null && !_playerLayer.IsVisible)
        {
            OpenMiniPlayer(req);
            return;
        }
        // Only one thing plays at a time: the full player takes over from the mini player.
        if (_miniPlayer is { } mini)
        {
            _miniPlayer = null;
            mini.Close();
        }
        _playerLayer.Child = new PlayerView(_nav, _playerHolder, req, () =>
        {
            _playerLayer.IsVisible = false;
            _playerLayer.Child = null;
            OpenPendingReminderMatch();
        });
        _playerLayer.IsVisible = true;
    }

    private void OpenMiniPlayer(PlaybackRequest req)
    {
        if (_miniPlayer is { } existing)
        {
            _miniPlayer = null;
            existing.Close();
        }
        var mini = new MiniPlayerWindow(_nav, _playerHolder, req);
        mini.PlaceNear(this);
        mini.Closed += (_, _) => { if (ReferenceEquals(_miniPlayer, mini)) _miniPlayer = null; };
        _miniPlayer = mini;
        mini.Show(this);
    }

    private void RefreshMultiview()
    {
        if (MultiviewStore.Shared.Presented)
        {
            _multiviewLayer.Child ??= new MultiviewView(_nav, _playerHolder);
            _multiviewLayer.IsVisible = true;
        }
        else
        {
            _multiviewLayer.IsVisible = false;
            _multiviewLayer.Child = null;
        }
    }

    private void OpenPendingReminderMatch()
    {
        if (_playerHolder.IsPresentingPlayer || ReminderStore.Shared.MatchToOpen is null) return;
        if (ReminderStore.Shared.TakeMatchToOpen() is { } fixture)
        {
            _nav.SelectTab(AppTab.Sports);
            _nav.Push(new FixtureDetailView(_nav, fixture));
        }
    }

    private void ShowSetup()
    {
        _setupLayer.Child = new SetupView(_nav, () =>
        {
            _setupLayer.IsVisible = false;
            _setupLayer.Child = null;
        });
        _setupLayer.IsVisible = true;
    }

    private void RefreshUpdateCard()
    {
        if (!UpdateChecker.Shared.ShowCard || UpdateChecker.Shared.Latest is not { } rel)
        {
            _updateBanner.IsVisible = false;
            _updateBanner.Child = null;
            return;
        }
        _updateBanner.Child = new Border
        {
            MaxWidth = 420,
            Background = TellioColors.PopupBrush,
            BorderBrush = TellioColors.GlassStrongBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(20),
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = rel.Title, FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                    new TextBlock { Text = rel.Notes, FontSize = 13, Foreground = TellioColors.MutedWhiteBrush, MaxLines = 3, TextWrapping = TextWrapping.Wrap },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        Children =
                        {
                            TellioUI.PillButton(L10n.T("Download"), Icons.Refresh, selected: true, onClick: () =>
                            {
                                if ((rel.DownloadUrl ?? rel.HtmlUrl) is { } u) SettingsView.OpenBrowser(u);
                                UpdateChecker.Shared.DismissCard();
                            }),
                            TellioUI.PillButton(L10n.T("Later"), onClick: () => UpdateChecker.Shared.DismissCard())
                        }
                    }
                }
            }
        };
        _updateBanner.IsVisible = true;
    }

    // ── Keyboard ──────────────────────────────────────────────────────────────

    private void OnGlobalKeyDown(object? sender, KeyEventArgs e)
    {
        if (_modalLayer.IsVisible && e.Key == Key.Escape)
        {
            _nav.CloseModal();
            e.Handled = true;
            return;
        }

        if (_playerLayer.IsVisible) return;

        if (_multiviewLayer.IsVisible)
        {
            if (e.Key == Key.Escape && _multiviewLayer.Child is MultiviewView mv)
            {
                mv.HandleBack();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.K && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _nav.SelectTab(AppTab.Search);
            e.Handled = true;
            return;
        }

        if ((e.Key == Key.Escape || (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt) || e.Key == Key.BrowserBack) && _nav.Pop())
            e.Handled = true;
    }
}
