using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellio.App.Services;
using Tellio.App.Themes;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;
using Tellio.Player;
using Tellio.Player.Controls;

namespace Tellio.App.Views;

public sealed class MultiviewView : Grid
{
    private sealed class TileItem
    {
        public required XtreamChannel Channel { get; init; }
        public required MpvEngine Engine { get; init; }
        public required MpvVideoView VideoView { get; init; }
        public required Border Frame { get; init; }
        public required Border Badge { get; init; }
        public required PathIcon SpeakerIcon { get; init; }
        public required Button Button { get; init; }
    }

    private readonly NavigationCoordinator _nav;
    private readonly PlayerEngineHolder _holder;
    private readonly Dictionary<long, TileItem> _tiles = new();
    private long? _audibleId;
    private long? _expandedId;
    private readonly Grid _gridHost;
    private readonly StackPanel _bottomBar;

    public MultiviewView(NavigationCoordinator nav, PlayerEngineHolder holder)
    {
        _nav = nav;
        _holder = holder;
        Background = Brushes.Black;
        Focusable = true;
        RowDefinitions = new RowDefinitions("*,Auto");

        _gridHost = new Grid { Margin = new Thickness(24) };
        Grid.SetRow(_gridHost, 0);
        Children.Add(_gridHost);

        _bottomBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(24, 0, 24, 20),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetRow(_bottomBar, 1);
        Children.Add(_bottomBar);

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HandleBack();
            }
        };

        AttachedToVisualTree += (_, _) =>
        {
            _holder.IsPresentingPlayer = true;
            MultiviewStore.Shared.PropertyChanged -= OnStoreChanged;
            MultiviewStore.Shared.PropertyChanged += OnStoreChanged;
            SyncAndRender();
            Focus();
        };

        DetachedFromVisualTree += (_, _) =>
        {
            MultiviewStore.Shared.PropertyChanged -= OnStoreChanged;
            foreach (var tile in _tiles.Values)
            {
                tile.VideoView.Engine = null;
                tile.Engine.Dispose();
            }
            _tiles.Clear();
            _gridHost.Children.Clear();
            _holder.IsPresentingPlayer = false;
        };
    }

    public void HandleBack()
    {
        if (_expandedId.HasValue)
        {
            var prevExpanded = _expandedId.Value;
            _expandedId = null;
            UpdateGridLayout();
            UpdateTileVisuals();
            if (_tiles.TryGetValue(prevExpanded, out var t))
                t.Button.Focus();
        }
        else
        {
            MultiviewStore.Shared.Close();
        }
    }

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MultiviewStore.Channels) or nameof(MultiviewStore.Presented))
            Dispatcher.UIThread.Post(SyncAndRender);
    }

    private void SyncAndRender()
    {
        var wanted = MultiviewStore.Shared.Channels.ToList();
        foreach (var id in _tiles.Keys.Where(id => wanted.All(w => w.Id != id)).ToList())
        {
            var removed = _tiles[id];
            _gridHost.Children.Remove(removed.Button);
            removed.VideoView.Engine = null;
            removed.Engine.Dispose();
            _tiles.Remove(id);
            if (_expandedId == id) _expandedId = null;
        }

        if (_audibleId is null || wanted.All(w => w.Id != _audibleId.Value))
            _audibleId = wanted.FirstOrDefault()?.Id;

        var client = App.Settings.XtreamClient;
        for (int i = 0; i < wanted.Count; i++)
        {
            var ch = wanted[i];
            if (_tiles.ContainsKey(ch.Id)) continue;
            var url = client.LiveUrl(ch, App.Settings.Prefs.LiveFormat);
            if (url is null) continue;
            var eng = new MpvEngine($"multiview-{i + 1}");
            if (!eng.IsAvailable) { eng.Dispose(); continue; }
            eng.Volume = ch.Id == _audibleId ? 1.0 : 0.0;
            eng.Load(url, new PlaybackLoadOptions(
                HttpHeaders: client.RequestHeaders,
                IsLive: true,
                FastZapping: true,
                PreferredAudioLanguages: [App.Settings.Prefs.AudioLanguage]));

            var tile = CreateTile(ch, eng);
            _tiles[ch.Id] = tile;
            _gridHost.Children.Add(tile.Button);
        }

        ApplyVolumes();
        UpdateGridLayout();
        UpdateTileVisuals();
        RebuildBottomBar(wanted.Count);
    }

    private TileItem CreateTile(XtreamChannel channel, MpvEngine eng)
    {
        var videoView = new MpvVideoView
        {
            Engine = eng,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsHitTestVisible = false
        };

        var speakerIcon = Icons.Make(Icons.Speaker, 15, TellioColors.SubtleWhiteBrush);
        var badge = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(14),
            Background = new SolidColorBrush(Color.FromArgb(165, 0, 0, 0)),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(12, 6),
            IsHitTestVisible = false,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    speakerIcon,
                    new TextBlock { Text = channel.Name, FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Brushes.White }
                }
            }
        };

        var inner = new Grid
        {
            Background = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Children = { videoView, badge }
        };

        var frame = new Border
        {
            CornerRadius = new CornerRadius(14),
            ClipToBounds = true,
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = inner
        };

        var btn = new Button
        {
            Content = frame,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Cursor = new Cursor(StandardCursorType.Hand)
        };

        var item = new TileItem
        {
            Channel = channel,
            Engine = eng,
            VideoView = videoView,
            Frame = frame,
            Badge = badge,
            SpeakerIcon = speakerIcon,
            Button = btn
        };

        btn.Click += (_, _) =>
        {
            _audibleId = channel.Id;
            _expandedId = _expandedId == channel.Id ? null : channel.Id;
            ApplyVolumes();
            UpdateGridLayout();
            UpdateTileVisuals();
            btn.Focus();
        };

        void OnActivateFocus()
        {
            if (_audibleId != channel.Id)
            {
                _audibleId = channel.Id;
                ApplyVolumes();
            }
            UpdateTileVisuals();
        }

        btn.GotFocus += (_, _) => OnActivateFocus();
        btn.LostFocus += (_, _) => UpdateTileVisuals();
        btn.PointerEntered += (_, _) => OnActivateFocus();
        btn.PointerExited += (_, _) => UpdateTileVisuals();

        return item;
    }

    private void ApplyVolumes()
    {
        foreach (var (id, tile) in _tiles)
            tile.Engine.Volume = id == _audibleId ? 1.0 : 0.0;
    }

    private void UpdateGridLayout()
    {
        var wanted = MultiviewStore.Shared.Channels.ToList();
        _gridHost.RowDefinitions.Clear();
        _gridHost.ColumnDefinitions.Clear();

        if (_expandedId is { } expId && _tiles.TryGetValue(expId, out var expTile))
        {
            _gridHost.Margin = new Thickness(0);
            _gridHost.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            _gridHost.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            _bottomBar.IsVisible = false;

            foreach (var tile in _tiles.Values)
            {
                bool isExp = ReferenceEquals(tile, expTile);
                tile.Button.IsVisible = isExp;
                if (isExp)
                {
                    tile.Button.Margin = new Thickness(0);
                    Grid.SetRow(tile.Button, 0);
                    Grid.SetColumn(tile.Button, 0);
                    tile.VideoView.RequestNextFrameRendering();
                }
            }
            return;
        }

        _gridHost.Margin = new Thickness(24);
        _bottomBar.IsVisible = true;
        int visibleCount = wanted.Count(w => _tiles.ContainsKey(w.Id));
        int cols = visibleCount > 1 ? 2 : 1;
        int rows = visibleCount > 2 ? 2 : 1;
        for (int c = 0; c < cols; c++) _gridHost.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (int r = 0; r < rows; r++) _gridHost.RowDefinitions.Add(new RowDefinition(GridLength.Star));

        int slot = 0;
        foreach (var ch in wanted)
        {
            if (!_tiles.TryGetValue(ch.Id, out var tile)) continue;
            tile.Button.IsVisible = true;
            tile.Button.Margin = new Thickness(8);
            Grid.SetRow(tile.Button, slot / cols);
            Grid.SetColumn(tile.Button, slot % cols);
            tile.VideoView.RequestNextFrameRendering();
            slot++;
        }
    }

    private void UpdateTileVisuals()
    {
        bool isExpanded = _expandedId.HasValue;
        foreach (var (id, tile) in _tiles)
        {
            bool expandedTile = _expandedId == id;
            bool active = tile.Button.IsFocused || tile.Button.IsPointerOver;
            bool audible = _audibleId == id;

            tile.Badge.IsVisible = !isExpanded;
            tile.SpeakerIcon.Foreground = audible ? TellioColors.GoodBrush : TellioColors.SubtleWhiteBrush;
            tile.Frame.CornerRadius = new CornerRadius(expandedTile ? 0 : 14);
            tile.Frame.BorderThickness = new Thickness(expandedTile ? 0 : (active || audible ? 3 : 0));
            tile.Frame.BorderBrush = active ? Brushes.White : (audible ? TellioColors.GoodBrush : Brushes.White);
            tile.Frame.RenderTransform = !isExpanded && active ? new ScaleTransform(1.015, 1.015) : null;
        }
    }

    private void RebuildBottomBar(int count)
    {
        _bottomBar.Children.Clear();
        _bottomBar.Children.Add(new TextBlock
        {
            Text = L10n.T("Left/Right moves the sound with the white frame · Select for full screen · Back leaves multiview"),
            FontSize = 13,
            Foreground = TellioColors.MutedWhiteBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 16, 0)
        });
        var addBtn = TellioUI.PillButton(L10n.T("Add channel"), Icons.Plus, onClick: OpenChannelPicker);
        addBtn.IsEnabled = count < MultiviewStore.MaxChannels;
        _bottomBar.Children.Add(addBtn);
        _bottomBar.Children.Add(TellioUI.PillButton(L10n.T("Remove"), Icons.Trash, onClick: () =>
        {
            var wanted = MultiviewStore.Shared.Channels;
            var targetId = _audibleId ?? wanted.LastOrDefault()?.Id;
            if (targetId is { } tid) MultiviewStore.Shared.Remove(tid);
        }));
        _bottomBar.Children.Add(TellioUI.PillButton(L10n.T("Close"), onClick: () => MultiviewStore.Shared.Close()));
    }

    private void OpenChannelPicker()
    {
        var input = new TextBox { Watermark = L10n.T("Search channels…"), Width = 420 };
        var results = new StackPanel { Spacing = 6 };
        var closeBtn = TellioUI.PillButton(L10n.T("Cancel"), onClick: () => _nav.CloseModal());

        async void DoSearch()
        {
            try
            {
                var all = await XtreamCache.Shared.LiveStreamsAsync(App.Settings.XtreamClient).ConfigureAwait(false);
                var q = (input.Text ?? "").Trim();
                var matches = (string.IsNullOrEmpty(q) ? all.Take(20)
                    : all.Where(c => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(25)).ToList();
                Dispatcher.UIThread.Post(() =>
                {
                    results.Children.Clear();
                    foreach (var ch in matches)
                    {
                        results.Children.Add(TellioUI.ListRowButton(ch.Name, logoUrl: ch.Icon, icon: Icons.Live, onClick: () =>
                        {
                            _nav.CloseModal();
                            MultiviewStore.Shared.Add(ch);
                        }));
                    }
                });
            }
            catch { }
        }

        input.TextChanged += (_, _) => DoSearch();
        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(245, 22, 26, 36)),
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(28),
            Width = 520,
            MaxHeight = 560,
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
                RowSpacing = 14,
                Children =
                {
                    new TextBlock { Text = L10n.T("Add channel"), FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                    input.WithGridRow(1),
                    new ScrollViewer { Content = results }.WithGridRow(2),
                    closeBtn.WithGridRow(3)
                }
            }
        };
        DoSearch();
        _nav.OpenModal(TellioModals.WrapModal(_nav, card));
    }
}
