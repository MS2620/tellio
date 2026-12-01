using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellio.App.Models;
using Tellio.App.Services;
using Tellio.App.Themes;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;
using Tellio.Player;
using Tellio.Player.Controls;

namespace Tellio.App.Views;

public sealed class PlayerView : Grid
{
    private enum OverlayMode { Hidden, Info, Controls }
    private enum PanelKind { Channels, Subtitles, Audio, Stats, More }

    private readonly NavigationCoordinator _nav;
    private readonly PlayerEngineHolder _holder;
    private readonly Action _onClose;
    private PlaybackRequest _current;
    private int? _previousChannelIndex;

    private OverlayMode _mode = OverlayMode.Controls;
    private PanelKind? _panel;
    private double? _resumeOffer;
    private List<XtreamEPGEntry> _epg = [];
    private List<AddonSubtitle>? _addonSubtitles;
    private string? _activeAddonSubtitleId;
    private string? _toast;
    private int _retuneCount;
    private DateTimeOffset _lastRetuneAt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastScrobbleAt = DateTimeOffset.MinValue;
    private bool _scrobbleStarted;

    private readonly MpvVideoView _videoView;
    private readonly TextBlock _subtitleBlock;
    private readonly Border _spinnerOverlay;
    private readonly Border _errorOverlay;
    private readonly Border _resumeOverlay;
    private readonly Border _osdOverlay;
    private readonly Border _panelHost;
    private readonly Border _toastOverlay;
    private readonly TextBlock _toastText;

    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _progressTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly CancellationTokenSource _cts = new();

    public PlayerView(NavigationCoordinator nav, PlayerEngineHolder holder, PlaybackRequest request, Action onClose)
    {
        _nav = nav;
        _holder = holder;
        _current = request;
        _onClose = onClose;
        Background = Brushes.Black;
        Focusable = true;

        _videoView = new MpvVideoView();
        Children.Add(_videoView);

        _subtitleBlock = new TextBlock
        {
            FontSize = Math.Max(22, App.Settings.Prefs.SubtitleSize.FontPoints() * 0.65),
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(60, 0, 60, 56),
            IsHitTestVisible = false
        };
        Children.Add(new Border
        {
            IsHitTestVisible = false,
            Child = _subtitleBlock
        });

        _spinnerOverlay = new Border
        {
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(20, 12),
            IsVisible = false,
            Child = new TextBlock { Text = L10n.T("Loading…"), FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White }
        };
        Children.Add(_spinnerOverlay);

        _errorOverlay = new Border
        {
            IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Children.Add(_errorOverlay);

        _resumeOverlay = new Border
        {
            IsVisible = false,
            Background = new SolidColorBrush(Color.FromArgb(190, 0, 0, 0))
        };
        Children.Add(_resumeOverlay);

        _osdOverlay = new Border
        {
            IsVisible = false,
            IsHitTestVisible = true
        };
        Children.Add(_osdOverlay);

        _panelHost = new Border
        {
            IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Width = 340,
            MaxHeight = 560,
            Margin = new Thickness(32, 32, 32, 100),
            Background = TellioColors.PopupBrush,
            BorderBrush = TellioColors.GlassStrongBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 16, Blur = 40, Color = Color.FromArgb(128, 0, 0, 0) }),
            Padding = new Thickness(14)
        };
        Children.Add(_panelHost);

        _toastText = new TextBlock { FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
        _toastOverlay = new Border
        {
            IsVisible = false,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 34, 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(20, 10),
            Child = _toastText
        };
        Children.Add(_toastOverlay);

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (_panel is null && _resumeOffer is null && _holder.Engine?.State == PlaybackStateKind.Playing)
            {
                _mode = OverlayMode.Hidden;
                RenderOverlays();
            }
        };

        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _progressTimer.Tick += (_, _) => OnTick();

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toast = null; _toastOverlay.IsVisible = false; };

        PointerMoved += (_, _) =>
        {
            if (_panel is null && _resumeOffer is null && _mode == OverlayMode.Hidden)
                ShowControls();
            else if (_mode == OverlayMode.Controls)
                ResetHideTimer();
        };
        PointerPressed += (_, e) =>
        {
            if (_panel is null && _resumeOffer is null && e.Source == this || e.Source == _videoView)
            {
                if (_mode == OverlayMode.Controls) { _mode = OverlayMode.Hidden; RenderOverlays(); }
                else ShowControls();
            }
        };

        DoubleTapped += (_, e) =>
        {
            if (e.Source == this || e.Source == _videoView || e.Source == _osdOverlay.Child) ToggleFullScreen();
        };
        KeyDown += OnPlayerKeyDown;
        AttachedToVisualTree += (_, _) => StartPlayback();
        DetachedFromVisualTree += (_, _) => Cleanup();
    }

    private void StartPlayback()
    {
        _holder.IsPresentingPlayer = true;
        if (_holder.Engine is null)
        {
            ShowError(_holder.InitError ?? L10n.T("win.mpv.missing"));
            return;
        }

        _videoView.Engine = _holder.Engine;
        _holder.Engine.PropertyChanged += OnEngineChanged;
        _holder.Engine.EndedUnexpectedly += OnEndedUnexpectedly;
        _progressTimer.Start();

        PrepareAndLoad(_current);
    }

    private void Cleanup()
    {
        _cts.Cancel();
        _hideTimer.Stop();
        _progressTimer.Stop();
        _toastTimer.Stop();
        SaveProgress(scrobbleStop: true);
        if (_holder.Engine is { } eng)
        {
            eng.PropertyChanged -= OnEngineChanged;
            eng.EndedUnexpectedly -= OnEndedUnexpectedly;
            if (!_handedOff) eng.Stop();
        }
        _videoView.Engine = null;
        if (!_handedOff) _holder.IsPresentingPlayer = false;
        LeaveFullScreen();
    }

    private void PrepareAndLoad(PlaybackRequest req)
    {
        _current = req;
        _epg = [];
        _addonSubtitles = null;
        _activeAddonSubtitleId = null;
        _scrobbleStarted = false;
        _retuneCount = 0;

        if (req.Live is { } live)
            _nav.RecordRecentChannel(live.Channel);

        if (!req.IsLive && req.Watch is { } watch
            && WatchHistory.Shared.GetEntry(watch) is { IsResumable: true } saved)
        {
            _resumeOffer = saved.Position;
            RenderResumeCard(saved);
        }
        else
        {
            _resumeOffer = null;
            LoadStream(startPosition: null);
        }

        if (req.Live is { } l)
            _ = LoadEpgAsync(l.Channel.Id);

        ShowControls();
        Focus();
    }

    /// <summary>The mpv options for a request, from the user's settings (shared with the mini player).</summary>
    public static PlaybackLoadOptions OptionsFor(PlaybackRequest req, double? startPosition = null)
    {
        var prefs = App.Settings.Prefs;
        return new PlaybackLoadOptions(
            HttpHeaders: req.HttpHeaders,
            IsLive: req.IsLive,
            FastZapping: prefs.ChannelSwitching == ChannelSwitching.Fast,
            PreferredAudioLanguages: [prefs.AudioLanguage],
            PreferredSubtitleLanguage: prefs.SubtitleLanguage,
            AutoSubtitles: prefs.AutoSubtitles,
            UpscaleLowResolution: prefs.UpscaleLowResolution,
            DialogueBoost: prefs.DialogueBoost,
            NightMode: prefs.NightMode,
            StartPosition: startPosition,
            Hwdec: prefs.WindowsHwdec,
            ToneMapping: prefs.WindowsToneMapping,
            SmoothMotion: prefs.WindowsSmoothMotion,
            AudioPassthrough: prefs.WindowsAudioPassthrough);
    }

    private void LoadStream(double? startPosition)
    {
        _resumeOffer = null;
        _resumeOverlay.IsVisible = false;
        _holder.Engine?.Load(_current.Url, OptionsFor(_current, startPosition));
        RenderOverlays();
    }

    private async Task LoadEpgAsync(long streamId)
    {
        try
        {
            var entries = await XtreamCache.Shared.GuideAsync(App.Settings.XtreamClient, streamId, _cts.Token).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                if (_current.Live?.Channel.Id == streamId)
                {
                    _epg = entries;
                    if (_mode != OverlayMode.Hidden) RenderOverlays();
                }
            });
        }
        catch { }
    }

    private void OnEngineChanged(object? sender, PropertyChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var eng = _holder.Engine;
            if (eng is null) return;
            if (e.PropertyName == nameof(MpvEngine.SubtitleText))
                _subtitleBlock.Text = eng.SubtitleText ?? "";
            if (e.PropertyName is nameof(MpvEngine.State) or nameof(MpvEngine.HasFirstFrame) or nameof(MpvEngine.IsBuffering) or nameof(MpvEngine.ErrorMessage))
            {
                _spinnerOverlay.IsVisible = _resumeOffer is null && eng.ErrorMessage is null && (!eng.HasFirstFrame || eng.IsBuffering);
                if (eng.State == PlaybackStateKind.Error && eng.ErrorMessage is { } err)
                    ShowError(err);
                else
                    _errorOverlay.IsVisible = false;

                if (eng.State == PlaybackStateKind.Playing && !_scrobbleStarted && _current.Watch is { } w && eng.Duration > 0)
                {
                    _scrobbleStarted = true;
                    TraktSync.Shared.Scrobble("start", w, 100.0 * eng.CurrentTime / eng.Duration);
                }
            }
            if (e.PropertyName == nameof(MpvEngine.Duration) && _mode != OverlayMode.Hidden && _seekGrid is null && !_current.IsLive)
                RenderOverlays(); // the seek bar appears once the length is known
            else if (_mode != OverlayMode.Hidden) UpdateDynamic();
            if (_panel == PanelKind.Stats) RenderPanel();
        });
    }

    private void OnEndedUnexpectedly()
    {
        if (!_current.IsLive) return;
        var now = DateTimeOffset.UtcNow;
        if (now - _lastRetuneAt > TimeSpan.FromSeconds(20)) _retuneCount = 0;
        if (_retuneCount >= 3) return;
        _retuneCount++;
        _lastRetuneAt = now;
        Dispatcher.UIThread.Post(() =>
        {
            ShowToast(L10n.T("Reconnecting…"));
            LoadStream(null);
        });
    }

    private void OnTick()
    {
        var eng = _holder.Engine;
        if (eng is null) return;
        if (_mode == OverlayMode.Controls && _panel is null)
            UpdateDynamic();

        if (!_current.IsLive && _current.Watch is { } watch && eng.Duration > 0 && eng.CurrentTime > 0)
        {
            if (DateTimeOffset.UtcNow - _lastScrobbleAt >= TimeSpan.FromSeconds(5))
            {
                _lastScrobbleAt = DateTimeOffset.UtcNow;
                WatchHistory.Shared.Record(watch, eng.CurrentTime, eng.Duration);
            }
        }
    }

    private void SaveProgress(bool scrobbleStop)
    {
        var eng = _holder.Engine;
        if (eng is null || _current.IsLive || _current.Watch is not { } watch || eng.Duration <= 0) return;
        WatchHistory.Shared.Record(watch, eng.CurrentTime, eng.Duration);
        if (scrobbleStop)
            TraktSync.Shared.Scrobble("stop", watch, 100.0 * eng.CurrentTime / eng.Duration);
    }

    private void ShowError(string message)
    {
        _errorOverlay.IsVisible = true;
        _errorOverlay.Child = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(230, 20, 24, 34)),
            BorderBrush = TellioColors.GlassStrongBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(28),
            MaxWidth = 520,
            Child = new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new TextBlock { Text = L10n.T("Playback error"), FontSize = 20, FontWeight = FontWeight.Bold, Foreground = TellioColors.DangerBrush },
                    new TextBlock { Text = message, FontSize = 15, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        Children =
                        {
                            TellioUI.PillButton(L10n.T("Retry"), Icons.Refresh, selected: true, onClick: () => { _errorOverlay.IsVisible = false; LoadStream(null); }),
                            TellioUI.PillButton(L10n.T("Close"), onClick: ClosePlayer)
                        }
                    }
                }
            }
        };
    }

    private void RenderResumeCard(WatchEntry saved)
    {
        _resumeOverlay.IsVisible = true;
        var posText = FormatSeconds(saved.Position);
        var resumeBtn = TellioUI.PillButton(L10n.Format("Resume from {0}", posText), Icons.Play, selected: true, onClick: () => LoadStream(saved.Position));
        var startBtn = TellioUI.PillButton(L10n.T("Start over"), onClick: () => LoadStream(0));
        _resumeOverlay.Child = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(240, 22, 26, 36)),
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(32),
            Child = new StackPanel
            {
                Spacing = 16,
                Children =
                {
                    new TextBlock { Text = _current.Title ?? "", FontSize = 24, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                    new TextBlock { Text = _current.Subtitle ?? "", FontSize = 15, Foreground = TellioColors.MutedWhiteBrush },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { resumeBtn, startBtn } }
                }
            }
        };
        resumeBtn.Focus();
    }

    private void ShowControls()
    {
        _mode = OverlayMode.Controls;
        RenderOverlays();
        ResetHideTimer();
    }

    private void ResetHideTimer()
    {
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void ShowToast(string msg)
    {
        _toast = msg;
        _toastText.Text = msg;
        _toastOverlay.IsVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // Live parts of the controls, updated every second without rebuilding the bar
    // (rebuilding would drop hover states and interrupt dragging the seek bar or volume).
    private TextBlock? _timeText;
    private Grid? _seekGrid;
    private PathIcon? _playIcon;
    private TextBlock? _techText;
    private Slider? _volumeSlider;
    private bool _seeking;
    private bool _handedOff;
    private WindowState? _stateBeforeFullScreen;

    private static Button RoundButton(string icon, string tip, Action onClick, double size = 40, bool white = false)
    {
        var pathIcon = Icons.Make(icon, size * 0.45, white ? TellioColors.InkBrush : Brushes.White);
        var body = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = white ? Brushes.White : TellioColors.GlassBrush,
            Child = pathIcon
        };
        var btn = new Button { Content = body, Cursor = new Cursor(StandardCursorType.Hand) };
        ToolTip.SetTip(btn, tip);
        btn.Click += (_, _) => onClick();
        if (!white)
        {
            btn.PointerEntered += (_, _) => body.Background = TellioColors.GlassStrongBrush;
            btn.PointerExited += (_, _) => body.Background = TellioColors.GlassBrush;
        }
        return btn;
    }

    private void RenderOverlays()
    {
        if (_mode == OverlayMode.Hidden || _panel is not null || _resumeOffer is not null)
        {
            _osdOverlay.IsVisible = false;
            Cursor = _mode == OverlayMode.Hidden ? new Cursor(StandardCursorType.None) : Cursor.Default;
            return;
        }
        Cursor = Cursor.Default;
        _osdOverlay.IsVisible = true;

        var eng = _holder.Engine;
        var now = DateTimeOffset.UtcNow;
        var epgNow = _epg.FirstOrDefault(e => e.Start <= now && now < e.End);
        var epgNext = epgNow?.End is { } end ? _epg.FirstOrDefault(e => e.Start >= end) : null;

        // ── Top: back, what's playing, stream details ──
        string kicker = _current.Live is not null
            ? L10n.T("LIVE") + " · " + (_current.Title ?? "")
            : (_current.Title ?? "") + (_current.Subtitle is { Length: > 0 } s0 && s0.Contains('·') ? " · " + s0.Split('·')[0].Trim() : "");
        string title = _current.Live is not null
            ? epgNow?.Title ?? _current.Title ?? ""
            : (_current.Subtitle is { Length: > 0 } s1 && s1.Contains('·') ? s1[(s1.IndexOf('·') + 1)..].Trim() : _current.Subtitle ?? _current.Title ?? "");
        if (_current.Live is null && string.IsNullOrEmpty(_current.Subtitle)) kicker = _current.SourceName ?? "";

        _techText = new TextBlock { FontSize = 12, Foreground = TellioColors.MutedWhiteBrush, VerticalAlignment = VerticalAlignment.Center };
        var topRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { _techText } };
        if (_current.Live is { } liveTop)
            topRight.Children.Add(RoundButton(Icons.Multiview, L10n.T("Open in Multiview"), () => { ClosePlayer(); MultiviewStore.Shared.Add(liveTop.Channel); }));

        var topBar = new Grid
        {
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(32, 24, 32, 0),
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 14,
            Children =
            {
                RoundButton(Icons.ChevronLeft, L10n.T("Back") + " (Esc)", ClosePlayer),
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = kicker.ToUpper(L10n.DisplayCulture), FontSize = 12, FontWeight = FontWeight.ExtraBold, LetterSpacing = 1, Foreground = TellioColors.MutedWhiteBrush, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = kicker.Length > 0 },
                        new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = epgNext is { Start: { } ns } ? L10n.Format("Next: {0}", epgNext.Title) + " · " + DayFormat.Time(ns) : "", FontSize = 12, Foreground = TellioColors.SubtleWhiteBrush, IsVisible = epgNext is not null }
                    }
                }.WithGridColumn(1),
                topRight.WithGridColumn(2)
            }
        };

        // ── Bottom: seek bar, then the controls row ──
        var bottomStack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(32, 0, 32, 24), Spacing = 14 };

        _seekGrid = null;
        if (!_current.IsLive && eng is { Duration: > 0 })
            bottomStack.Children.Add(BuildSeekBar(eng));
        else if (_current.Live is not null && epgNow is { Start: { } ps, End: { } pe })
        {
            // Live: show how far through the programme we are (not seekable)
            var bar = new Grid { Height = 4, ColumnDefinitions = new ColumnDefinitions("1*,1*") };
            _seekGrid = bar;
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)), [Grid.ColumnSpanProperty] = 2 });
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = TellioColors.LiveBrush });
            bottomStack.Children.Add(bar);
        }

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        if (!_current.IsLive)
            left.Children.Add(RoundButton(Icons.ChevronLeft, L10n.Format("Back {0} s", App.Settings.Prefs.SeekBackSeconds) + " (←)", () => { eng?.SeekRelative(-App.Settings.Prefs.SeekBackSeconds); ResetHideTimer(); }));
        else if (_current.Live is { } lv)
            left.Children.Add(RoundButton(Icons.ChevronLeft, L10n.T("Previous channel") + " (↑)", () => ZapToIndex((lv.Index - 1 + lv.Channels.Count) % lv.Channels.Count)));

        var playBtn = RoundButton(Icons.Pause, L10n.T("Pause") + " (Space)", () => { eng?.TogglePause(); ResetHideTimer(); UpdateDynamic(); }, 52, white: true);
        _playIcon = (PathIcon)((Border)playBtn.Content!).Child!;
        left.Children.Add(playBtn);

        if (!_current.IsLive)
            left.Children.Add(RoundButton(Icons.ChevronRight, L10n.Format("Forward {0} s", App.Settings.Prefs.SeekForwardSeconds) + " (→)", () => { eng?.SeekRelative(App.Settings.Prefs.SeekForwardSeconds); ResetHideTimer(); }));
        else if (_current.Live is { } lv2)
            left.Children.Add(RoundButton(Icons.ChevronRight, L10n.T("Next channel") + " (↓)", () => ZapToIndex((lv2.Index + 1) % lv2.Channels.Count)));

        _timeText = new TextBlock { FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        left.Children.Add(_timeText);

        _volumeSlider = new Slider { Minimum = 0, Maximum = 1, Width = 110, Value = eng?.Volume ?? 1, VerticalAlignment = VerticalAlignment.Center };
        _volumeSlider.ValueChanged += (_, e) => { if (_holder.Engine is { } en) en.Volume = e.NewValue; ResetHideTimer(); };
        left.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                RoundButton(Icons.Speaker, L10n.T("Mute") + " (M)", () => { if (eng is null) return; eng.Volume = eng.Volume > 0 ? 0 : 1; _volumeSlider!.Value = eng.Volume; }, 34),
                _volumeSlider
            }
        });

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (_current.Live is not null)
        {
            right.Children.Add(TellioUI.PillButton(L10n.T("Channels"), Icons.Live, onClick: () => OpenPanel(PanelKind.Channels)));
            if (_previousChannelIndex.HasValue)
                right.Children.Add(TellioUI.PillButton(L10n.T("Last channel"), onClick: () => ZapToIndex(_previousChannelIndex.Value)));
            bool isFav = App.Settings.Prefs.FavouriteChannelIDs.Contains(_current.Live.Channel.Id);
            var fav = TellioUI.PillButton("", Icons.Star, selected: isFav, onClick: ToggleFavourite);
            ToolTip.SetTip(fav, isFav ? L10n.T("Remove from Favourites") : L10n.T("Add to Favourites"));
            right.Children.Add(fav);
        }
        right.Children.Add(RoundButton(Icons.Captions, L10n.T("Audio and subtitles"), () => OpenPanel(PanelKind.Audio)));
        right.Children.Add(RoundButton(Icons.Stats, L10n.T("Playback stats"), () => OpenPanel(PanelKind.Stats)));
        right.Children.Add(RoundButton(Icons.Aspect, L10n.T("More"), () => OpenPanel(PanelKind.More)));
        if (_current.Live is not null)
            right.Children.Add(RoundButton(Icons.MiniPlayer, L10n.T("Mini player"), OpenMiniPlayer));
        right.Children.Add(RoundButton(Icons.Fullscreen, IsFullScreen ? L10n.T("Exit full screen") + " (F)" : L10n.T("Full screen") + " (F)", ToggleFullScreen));

        bottomStack.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 16,
            Children = { left, right.WithGridColumn(1) }
        });

        _osdOverlay.Child = new Grid
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(160, 0, 0, 0), 0),
                    new GradientStop(Colors.Transparent, 0.25),
                    new GradientStop(Colors.Transparent, 0.6),
                    new GradientStop(Color.FromArgb(205, 0, 0, 0), 1)
                }
            },
            Children = { topBar, bottomStack }
        };
        UpdateDynamic();
    }

    private Control BuildSeekBar(MpvEngine eng)
    {
        var track = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center, ColumnDefinitions = new ColumnDefinitions("1*,1*") };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)), [Grid.ColumnSpanProperty] = 2 });
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Brushes.White });
        track.Children.Add(new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, -5, -8, -5)
        });
        _seekGrid = track;

        // A taller, invisible hit area so the bar is easy to grab
        var hit = new Border { Height = 22, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Child = track };
        void SeekTo(PointerEventArgs e)
        {
            if (hit.Bounds.Width <= 0 || eng.Duration <= 0) return;
            double frac = Math.Clamp(e.GetPosition(hit).X / hit.Bounds.Width, 0, 1);
            SetSeekFraction(frac);
            if (_timeText is not null) _timeText.Text = $"{FormatSeconds(frac * eng.Duration)} / {FormatSeconds(eng.Duration)}";
        }
        hit.PointerPressed += (_, e) => { _seeking = true; e.Pointer.Capture(hit); SeekTo(e); };
        hit.PointerMoved += (_, e) => { if (_seeking) { SeekTo(e); ResetHideTimer(); } };
        hit.PointerReleased += (_, e) =>
        {
            if (!_seeking) return;
            _seeking = false;
            e.Pointer.Capture(null);
            if (hit.Bounds.Width > 0) eng.SeekAbsolute(Math.Clamp(e.GetPosition(hit).X / hit.Bounds.Width, 0, 1) * eng.Duration);
        };
        return hit;
    }

    private void SetSeekFraction(double frac)
    {
        if (_seekGrid is null) return;
        frac = Math.Clamp(frac, 0.0005, 0.9995);
        _seekGrid.ColumnDefinitions[0].Width = new GridLength(frac, GridUnitType.Star);
        _seekGrid.ColumnDefinitions[1].Width = new GridLength(1 - frac, GridUnitType.Star);
    }

    /// <summary>Time, progress, play/pause icon and stream details: the bits that change while playing.</summary>
    private void UpdateDynamic()
    {
        var eng = _holder.Engine;
        if (eng is null || !_osdOverlay.IsVisible) return;

        if (_playIcon is not null)
            _playIcon.Data = StreamGeometry.Parse(eng.State == PlaybackStateKind.Paused ? Icons.Play : Icons.Pause);

        var now = DateTimeOffset.UtcNow;
        if (!_current.IsLive && eng.Duration > 0)
        {
            if (!_seeking)
            {
                SetSeekFraction(eng.CurrentTime / eng.Duration);
                if (_timeText is not null) _timeText.Text = $"{FormatSeconds(eng.CurrentTime)} / {FormatSeconds(eng.Duration)}";
            }
        }
        else if (_current.Live is not null)
        {
            var epgNow = _epg.FirstOrDefault(e => e.Start <= now && now < e.End);
            if (epgNow is { Start: { } s, End: { } e })
            {
                SetSeekFraction((now - s).TotalSeconds / Math.Max(1, (e - s).TotalSeconds));
                if (_timeText is not null) _timeText.Text = $"{DayFormat.Time(s)} – {DayFormat.Time(e)}";
            }
            else if (_timeText is not null) _timeText.Text = L10n.T("Live");
        }

        if (_techText is not null)
        {
            var st = eng.Stats;
            var parts = new List<string>();
            if (st.Height > 0) parts.Add(st.Height >= 2000 ? "2160p" : $"{st.Height}p");
            if (!string.IsNullOrEmpty(st.VideoCodec)) parts.Add(st.VideoCodec.ToUpperInvariant());
            if (st.UpscalingActive) parts.Add(L10n.T("Upscaled"));
            parts.Add(string.IsNullOrEmpty(st.Hwdec) || st.Hwdec == "no" ? L10n.T("Software") : st.Hwdec);
            _techText.Text = string.Join(" · ", parts);
        }
        if (_volumeSlider is not null && Math.Abs(_volumeSlider.Value - eng.Volume) > 0.01 && !_volumeSlider.IsPointerOver)
            _volumeSlider.Value = eng.Volume;
    }

    private Window? HostWindow => TopLevel.GetTopLevel(this) as Window;
    private bool IsFullScreen => HostWindow?.WindowState == WindowState.FullScreen;

    private void ToggleFullScreen()
    {
        if (HostWindow is not { } w) return;
        if (w.WindowState == WindowState.FullScreen)
        {
            w.WindowState = _stateBeforeFullScreen ?? WindowState.Normal;
            _stateBeforeFullScreen = null;
        }
        else
        {
            _stateBeforeFullScreen = w.WindowState;
            w.WindowState = WindowState.FullScreen;
        }
        if (_mode != OverlayMode.Hidden) RenderOverlays();
    }

    private void LeaveFullScreen()
    {
        if (HostWindow is { WindowState: WindowState.FullScreen } w)
            w.WindowState = _stateBeforeFullScreen ?? WindowState.Normal;
        _stateBeforeFullScreen = null;
    }

    /// <summary>Hand the live channel to the always-on-top mini player and close this one without stopping playback.</summary>
    private void OpenMiniPlayer()
    {
        if (_current.Live is null) return;
        _handedOff = true;
        var req = _current;
        LeaveFullScreen();
        ClosePlayer();
        _nav.OpenMiniPlayer(req);
    }

    private void OpenPanel(PanelKind kind)
    {
        _panel = kind;
        _hideTimer.Stop();
        _osdOverlay.IsVisible = false;
        if (kind is PanelKind.Subtitles or PanelKind.Audio && _addonSubtitles is null && _current.Watch is { } w)
            _ = FetchAddonSubtitlesAsync(w);
        RenderPanel();
    }

    private async Task FetchAddonSubtitlesAsync(WatchContext w)
    {
        try
        {
            var list = await StremioAddonClient.SubtitlesAsync(
                App.Settings.EnabledAddons,
                w.StremioType,
                w.StremioID,
                App.Settings.Prefs.SubtitleLanguage,
                _cts.Token).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                _addonSubtitles = list;
                if (_panel is PanelKind.Subtitles or PanelKind.Audio) RenderPanel();
            });
        }
        catch { }
    }

    private void RenderPanel()
    {
        if (_panel is not { } kind)
        {
            _panelHost.IsVisible = false;
            return;
        }
        _panelHost.IsVisible = true;
        var eng = _holder.Engine;

        var title = kind switch
        {
            PanelKind.Channels => L10n.T("Channels"),
            PanelKind.Subtitles => L10n.T("Subtitles"),
            PanelKind.Audio => L10n.T("Audio and subtitles"),
            PanelKind.Stats => L10n.T("Playback stats"),
            _ => L10n.T("More")
        };

        var itemsStack = new StackPanel { Spacing = 6 };
        switch (kind)
        {
            case PanelKind.Channels when _current.Live is { } live:
                for (int i = 0; i < live.Channels.Count; i++)
                {
                    int idx = i;
                    var ch = live.Channels[i];
                    itemsStack.Children.Add(TellioUI.ListRowButton(
                        ch.Name,
                        icon: Icons.Live,
                        logoUrl: ch.Icon,
                        selected: idx == live.Index,
                        onClick: () => { _panel = null; _panelHost.IsVisible = false; ZapToIndex(idx); }));
                }
                break;

            case PanelKind.Subtitles when eng is not null:
                AddSubtitleItems(itemsStack, eng);
                break;

            case PanelKind.Audio when eng is not null:
                itemsStack.Children.Add(TellioUI.SectionLabel(L10n.T("Audio")).WithMargin(new Thickness(8, 4, 8, 2)));
                foreach (var t in eng.AudioTracks)
                {
                    itemsStack.Children.Add(TellioUI.ListRowButton(t.DisplayLabel, selected: t.Selected,
                        trailingIcon: t.Selected ? Icons.Check : null,
                        onClick: () => { eng.SelectAudioTrack(t.Id); RenderPanel(); }));
                }
                itemsStack.Children.Add(new Border { Height = 1, Background = TellioColors.GlassBorderBrush, Margin = new Thickness(0, 6) });
                itemsStack.Children.Add(TellioUI.SectionLabel(L10n.T("Subtitles")).WithMargin(new Thickness(8, 4, 8, 2)));
                AddSubtitleItems(itemsStack, eng);
                break;

            case PanelKind.Stats when eng is not null:
                var st = eng.Stats;
                void AddStat(string k, string v) =>
                    itemsStack.Children.Add(TellioUI.ListRowButton(k, trailing: v));
                AddStat("Resolution", st.Width > 0 ? $"{st.Width}×{st.Height}" : "—");
                AddStat("Video codec", st.VideoCodec ?? "—");
                AddStat("FPS", st.Fps > 0 ? st.Fps.ToString("0.##") : "—");
                AddStat("Hardware decode", st.Hwdec ?? "Software");
                AddStat("Bitrate", st.BitrateKbps > 0 ? $"{st.BitrateKbps:0} kbps" : "—");
                AddStat("Dropped frames", st.DroppedFrames.ToString());
                AddStat("Buffer", $"{st.CacheSeconds:0.0} s");
                AddStat("Audio", $"{st.AudioCodec ?? "—"} ({st.AudioChannels ?? "—"} ch)");
                AddStat("Upscaling", st.UpscalingActive ? "Active (EWA Lanczos / Anime4K)" : "Off");
                break;

            case PanelKind.More when eng is not null:
                itemsStack.Children.Add(TellioUI.ListRowButton(
                    eng.FillScreen ? L10n.T("Fit to screen") : L10n.T("Fill screen"),
                    icon: Icons.Aspect,
                    selected: eng.FillScreen,
                    onClick: () => { eng.FillScreen = !eng.FillScreen; RenderPanel(); }));
                itemsStack.Children.Add(TellioUI.ListRowButton(
                    L10n.T("Dialogue boost"),
                    trailing: App.Settings.Prefs.DialogueBoost ? L10n.T("On") : L10n.T("Off"),
                    selected: App.Settings.Prefs.DialogueBoost,
                    onClick: () =>
                    {
                        App.Settings.UpdatePrefs(p => p.DialogueBoost = !p.DialogueBoost);
                        eng.UpdateAudioShaping(App.Settings.Prefs.DialogueBoost, App.Settings.Prefs.NightMode);
                        RenderPanel();
                    }));
                itemsStack.Children.Add(TellioUI.ListRowButton(
                    L10n.T("Night mode"),
                    trailing: App.Settings.Prefs.NightMode ? L10n.T("On") : L10n.T("Off"),
                    selected: App.Settings.Prefs.NightMode,
                    onClick: () =>
                    {
                        App.Settings.UpdatePrefs(p => p.NightMode = !p.NightMode);
                        eng.UpdateAudioShaping(App.Settings.Prefs.DialogueBoost, App.Settings.Prefs.NightMode);
                        RenderPanel();
                    }));
                if (!_current.IsLive)
                {
                    foreach (var spd in new[] { 0.75, 1.0, 1.25, 1.5, 2.0 })
                    {
                        itemsStack.Children.Add(TellioUI.ListRowButton(
                            $"{spd:0.##}×",
                            selected: Math.Abs(eng.Rate - spd) < 0.01,
                            onClick: () => { eng.Rate = spd; RenderPanel(); }));
                    }
                }
                break;
        }

        _panelHost.Child = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = 14,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    Children =
                    {
                        new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) },
                        RoundButton(Icons.Close, L10n.T("Close") + " (Esc)", () => { _panel = null; _panelHost.IsVisible = false; ShowControls(); }, 30)
                            .WithGridColumn(1)
                    }
                },
                new ScrollViewer { Content = itemsStack }.WithGridRow(1)
            }
        };
    }

    private void AddSubtitleItems(StackPanel itemsStack, MpvEngine eng)
    {
                itemsStack.Children.Add(TellioUI.ListRowButton(L10n.T("Off"), selected: eng.SubtitleTracks.All(t => !t.Selected) && _activeAddonSubtitleId is null,
                    onClick: () => { _activeAddonSubtitleId = null; eng.SelectSubtitleTrack(null); RenderPanel(); }));
                foreach (var t in eng.SubtitleTracks)
                {
                    itemsStack.Children.Add(TellioUI.ListRowButton(t.DisplayLabel, selected: t.Selected,
                        onClick: () => { _activeAddonSubtitleId = null; eng.SelectSubtitleTrack(t.Id); RenderPanel(); }));
                }
                if (_addonSubtitles is { Count: > 0 } subs)
                {
                    itemsStack.Children.Add(new TextBlock { Text = L10n.T("FROM ADDONS"), FontSize = 11, FontWeight = FontWeight.Bold, Foreground = TellioColors.SubtleWhiteBrush, Margin = new Thickness(8, 12, 8, 4) });
                    foreach (var s in subs)
                    {
                        itemsStack.Children.Add(TellioUI.ListRowButton(s.LanguageName, s.AddonName, selected: _activeAddonSubtitleId == s.Id,
                            onClick: () =>
                            {
                                _activeAddonSubtitleId = s.Id;
                                eng.AddExternalSubtitle(s.Url, s.AddonName, s.Language);
                                RenderPanel();
                            }));
                    }
                }
    }

    private void ToggleFavourite()
    {
        if (_current.Live is not { } live) return;
        long id = live.Channel.Id;
        App.Settings.UpdatePrefs(p =>
        {
            if (!p.FavouriteChannelIDs.Add(id)) p.FavouriteChannelIDs.Remove(id);
        });
        RenderOverlays();
    }

    private void ZapToIndex(int index)
    {
        if (_current.Live is not { } live || index < 0 || index >= live.Channels.Count) return;
        _previousChannelIndex = live.Index;
        var nextCh = live.Channels[index];
        var url = App.Settings.XtreamClient.LiveUrl(nextCh, App.Settings.Prefs.LiveFormat);
        if (url is null) return;
        PrepareAndLoad(_current with
        {
            Url = url,
            Title = nextCh.Name,
            ArtworkUrl = nextCh.Icon,
            Live = live with { Index = index }
        });
    }

    private void ClosePlayer() => _onClose();

    private void OnPlayerKeyDown(object? sender, KeyEventArgs e)
    {
        var eng = _holder.Engine;
        if (e.Key == Key.F || e.Key == Key.F11)
        {
            e.Handled = true;
            ToggleFullScreen();
            return;
        }
        if (e.Key is Key.PageUp or Key.PageDown && _current.Live is { } livePg)
        {
            e.Handled = true;
            ZapToIndex(e.Key == Key.PageUp
                ? (livePg.Index - 1 + livePg.Channels.Count) % livePg.Channels.Count
                : (livePg.Index + 1) % livePg.Channels.Count);
            return;
        }
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (IsFullScreen && _panel is null) LeaveFullScreen();
            else if (_panel is not null) { _panel = null; _panelHost.IsVisible = false; ShowControls(); }
            else if (_mode == OverlayMode.Controls) { _mode = OverlayMode.Hidden; RenderOverlays(); }
            else ClosePlayer();
        }
        else if (e.Key is Key.Space or Key.MediaPlayPause)
        {
            e.Handled = true;
            eng?.TogglePause();
            ShowControls();
        }
        else if (e.Key == Key.Left && _panel is null && !_current.IsLive)
        {
            e.Handled = true;
            eng?.SeekRelative(-App.Settings.Prefs.SeekBackSeconds);
            ShowControls();
        }
        else if (e.Key == Key.Right && _panel is null && !_current.IsLive)
        {
            e.Handled = true;
            eng?.SeekRelative(App.Settings.Prefs.SeekForwardSeconds);
            ShowControls();
        }
        else if (e.Key == Key.Up && _panel is null && _current.Live is { } liveUp)
        {
            e.Handled = true;
            int prev = (liveUp.Index - 1 + liveUp.Channels.Count) % liveUp.Channels.Count;
            ZapToIndex(prev);
        }
        else if (e.Key == Key.Down && _panel is null && _current.Live is { } liveDown)
        {
            e.Handled = true;
            int next = (liveDown.Index + 1) % liveDown.Channels.Count;
            ZapToIndex(next);
        }
        else if (e.Key == Key.M && eng is not null)
        {
            e.Handled = true;
            eng.Volume = eng.Volume > 0 ? 0 : 1;
            if (_volumeSlider is not null) _volumeSlider.Value = eng.Volume;
            ShowToast(eng.Volume > 0 ? L10n.T("Unmuted") : L10n.T("Muted"));
        }
        else if (e.Key == Key.Enter && _mode == OverlayMode.Hidden)
        {
            e.Handled = true;
            ShowControls();
        }
    }

    private static string FormatSeconds(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
    }
}

internal static class ControlGridExtensions
{
    public static T WithGridColumn<T>(this T c, int col) where T : Control { Grid.SetColumn(c, col); return c; }
    public static T WithGridRow<T>(this T c, int row) where T : Control { Grid.SetRow(c, row); return c; }
    public static T WithGridColumnSpan<T>(this T c, int span) where T : Control { Grid.SetColumnSpan(c, span); return c; }
    public static T WithMargin<T>(this T c, Thickness m) where T : Control { c.Margin = m; return c; }
    public static T WithAlignment<T>(this T c, HorizontalAlignment h = HorizontalAlignment.Center) where T : Control { c.HorizontalAlignment = h; return c; }
}
