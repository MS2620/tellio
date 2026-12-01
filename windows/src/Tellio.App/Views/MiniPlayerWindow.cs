using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellio.App.Models;
using Tellio.App.Services;
using Tellio.App.Themes;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;
using Tellio.Player;
using Tellio.Player.Controls;

namespace Tellio.App.Views;

/// <summary>
/// A small always-on-top window for keeping a live channel on while you work: drag it anywhere,
/// resize it, PgUp/PgDn change channel, double-click or ⤢ goes back to the full player in Tellio.
/// </summary>
public sealed class MiniPlayerWindow : Window
{
    private readonly NavigationCoordinator _nav;
    private readonly PlayerEngineHolder _holder;
    private PlaybackRequest _current;
    private readonly MpvVideoView _video = new();
    private readonly Grid _controls;
    private readonly TextBlock _channel;
    private readonly TextBlock _programme;
    private readonly PathIcon _playIcon;
    private readonly Button _pinButton;
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private bool _handingBack;

    public MiniPlayerWindow(NavigationCoordinator nav, PlayerEngineHolder holder, PlaybackRequest request)
    {
        _nav = nav;
        _holder = holder;
        _current = request;

        Title = "Tellio";
        Width = 480;
        Height = 270;
        MinWidth = 280;
        MinHeight = 158;
        Topmost = true;
        ShowInTaskbar = true;
        CanResize = true;
        Background = Brushes.Black;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = Avalonia.Platform.ExtendClientAreaChromeHints.NoChrome;
        ExtendClientAreaTitleBarHeightHint = -1;
        SystemDecorations = SystemDecorations.BorderOnly;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _channel = new TextBlock { FontSize = 11, FontWeight = FontWeight.ExtraBold, LetterSpacing = 1, Foreground = TellioColors.MutedWhiteBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        _programme = new TextBlock { FontSize = 14, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };

        _pinButton = Round(Icons.Pin, L10n.T("Keep on top"), TogglePin, white: true);
        var pauseButton = Round(Icons.Pause, L10n.T("Pause") + " (Space)", () => { _holder.Engine?.TogglePause(); UpdatePlayIcon(); });
        _playIcon = (PathIcon)((Border)pauseButton.Content!).Child!;
        var volume = new Slider { Minimum = 0, Maximum = 1, Value = holder.Engine?.Volume ?? 1, VerticalAlignment = VerticalAlignment.Center };
        volume.ValueChanged += (_, e) => { if (_holder.Engine is { } en) en.Volume = e.NewValue; };

        _controls = new Grid
        {
            Children =
            {
                new Border
                {
                    IsHitTestVisible = false,
                    Background = new LinearGradientBrush
                    {
                        StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                        EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                        GradientStops =
                        {
                            new GradientStop(Color.FromArgb(150, 0, 0, 0), 0),
                            new GradientStop(Colors.Transparent, 0.4),
                            new GradientStop(Colors.Transparent, 0.6),
                            new GradientStop(Color.FromArgb(170, 0, 0, 0), 1)
                        }
                    }
                },
                new Grid
                {
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(12, 10, 10, 0),
                    ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"),
                    ColumnSpacing = 6,
                    Children =
                    {
                        new StackPanel { IsHitTestVisible = false, Children = { _channel, _programme } },
                        _pinButton.WithGridColumn(1),
                        Round(Icons.Expand, L10n.T("Back to Tellio"), BackToTellio).WithGridColumn(2),
                        Round(Icons.Close, L10n.T("Close") + " (Esc)", Close).WithGridColumn(3)
                    }
                },
                new Grid
                {
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(12, 0, 12, 10),
                    ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
                    ColumnSpacing = 8,
                    Children =
                    {
                        pauseButton,
                        Icons.Make(Icons.Speaker, 15).WithGridColumn(1),
                        volume.WithGridColumn(2),
                        new TextBlock { Text = "PgUp / PgDn", FontSize = 11, Foreground = TellioColors.MutedWhiteBrush, VerticalAlignment = VerticalAlignment.Center }.WithGridColumn(3)
                    }
                }
            }
        };

        var root = new Grid { Background = Brushes.Black, Children = { _video, _controls } };
        Content = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = root };

        // Drag anywhere that isn't a button; double-click returns to the full player.
        root.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(root).Properties.IsLeftButtonPressed && e.ClickCount == 1) BeginMoveDrag(e);
        };
        root.DoubleTapped += (_, _) => BackToTellio();
        root.PointerMoved += (_, _) => ShowControls();
        root.PointerExited += (_, _) => { _controls.IsVisible = false; };
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); if (!_controls.IsPointerOver) _controls.IsVisible = false; };

        KeyDown += OnKey;
        Opened += (_, _) => Start();
        Closed += (_, _) => Stop();
    }

    private static Button Round(string icon, string tip, Action onClick, bool white = false)
    {
        var body = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
            Background = white ? Brushes.White : new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
            Child = Icons.Make(icon, 14, white ? TellioColors.InkBrush : Brushes.White)
        };
        var b = new Button { Content = body, Cursor = new Cursor(StandardCursorType.Hand) };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>Bottom-right corner of the screen the main window is on.</summary>
    public void PlaceNear(Window owner)
    {
        var screen = owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary;
        if (screen is null) return;
        var area = screen.WorkingArea;
        double scale = screen.Scaling;
        Position = new PixelPoint(
            area.Right - (int)(Width * scale) - (int)(24 * scale),
            area.Bottom - (int)(Height * scale) - (int)(24 * scale));
    }

    private void Start()
    {
        _holder.IsPresentingPlayer = true;
        _video.Engine = _holder.Engine;
        if (_holder.Engine is { } eng)
        {
            eng.PropertyChanged += OnEngineChanged;
            // Always (re)tune: when the full player's video surface goes away, mpv switches the
            // picture off for the stream that's playing, so carrying it over leaves sound only.
            eng.Load(_current.Url, PlayerView.OptionsFor(_current));
        }
        UpdateLabels();
        ShowControls();
        Activate();
    }

    private void Stop()
    {
        _hideTimer.Stop();
        if (_holder.Engine is { } eng)
        {
            eng.PropertyChanged -= OnEngineChanged;
            if (!_handingBack) eng.Stop();
        }
        _video.Engine = null;
        if (!_handingBack) _holder.IsPresentingPlayer = false;
    }

    private void OnEngineChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MpvEngine.State)) Dispatcher.UIThread.Post(UpdatePlayIcon);
    }

    private void UpdatePlayIcon() =>
        _playIcon.Data = StreamGeometry.Parse(_holder.Engine?.State == PlaybackStateKind.Paused ? Icons.Play : Icons.Pause);

    private async void UpdateLabels()
    {
        _channel.Text = (L10n.T("LIVE") + " · " + (_current.Title ?? "")).ToUpper(L10n.DisplayCulture);
        _programme.Text = _current.Title ?? "";
        if (_current.Live is not { } live) return;
        try
        {
            var guide = await XtreamCache.Shared.GuideAsync(App.Settings.XtreamClient, live.Channel.Id);
            var now = DateTimeOffset.UtcNow;
            if (_current.Live?.Channel.Id == live.Channel.Id && guide.FirstOrDefault(g => g.Start <= now && now < g.End) is { } on)
                _programme.Text = on.Title;
        }
        catch { }
    }

    private void ShowControls()
    {
        _controls.IsVisible = true;
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void TogglePin()
    {
        Topmost = !Topmost;
        var body = (Border)_pinButton.Content!;
        body.Background = Topmost ? Brushes.White : new SolidColorBrush(Color.FromArgb(60, 255, 255, 255));
        ((PathIcon)body.Child!).Foreground = Topmost ? TellioColors.InkBrush : Brushes.White;
        ToolTip.SetTip(_pinButton, Topmost ? L10n.T("Keep on top") : L10n.T("Don't keep on top"));
    }

    private void Zap(int offset)
    {
        if (_current.Live is not { } live || live.Channels.Count == 0) return;
        int index = (live.Index + offset + live.Channels.Count) % live.Channels.Count;
        var ch = live.Channels[index];
        if (App.Settings.XtreamClient.LiveUrl(ch, App.Settings.Prefs.LiveFormat) is not { } url) return;
        _current = _current with { Url = url, Title = ch.Name, ArtworkUrl = ch.Icon, Live = live with { Index = index } };
        _nav.RecordRecentChannel(ch);
        _holder.Engine?.Load(url, PlayerView.OptionsFor(_current));
        UpdateLabels();
        ShowControls();
    }

    private void BackToTellio()
    {
        _handingBack = true;
        var req = _current with { FullPlayer = true };
        Close();
        _nav.OpenPlayer(req);
        if (Owner is Window main) main.Activate();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space or Key.MediaPlayPause:
                _holder.Engine?.TogglePause();
                UpdatePlayIcon();
                break;
            case Key.PageUp or Key.Up:
                Zap(-1);
                break;
            case Key.PageDown or Key.Down:
                Zap(1);
                break;
            case Key.M when _holder.Engine is { } eng:
                eng.Volume = eng.Volume > 0 ? 0 : 1;
                break;
            case Key.Escape:
                Close();
                break;
            case Key.Enter:
                BackToTellio();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
