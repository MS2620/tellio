using Avalonia;
using Avalonia.Controls;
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

public sealed class LiveTVView : Grid
{
    private sealed record GroupEntry(string Id, string Name, string Icon);

    private const string FavouritesId = "__favourites";
    private const string RecentId = "__recent";
    private const string SearchId = "__search";
    private const string FolderPrefix = "folder:";
    private const int GuideRowLimit = 200;
    private const int GuideLoadLimit = 300;
    private const int TimelineHours = 6;
    private const double ChannelColWidth = 190;
    private const double RowHeight = 52;
    private const double HeaderHeight = 32;

    private readonly NavigationCoordinator _nav;
    private readonly PlayerEngineHolder _holder;

    private List<XtreamCategory> _categories = [];
    private string? _selectedId;
    private List<XtreamChannel> _channels = [];
    private Dictionary<long, List<XtreamEPGEntry>> _epg = new();
    private Dictionary<string, List<ChannelQuality>> _qualityFolders = new();
    private string? _loadedAccountId;
    private string? _error;

    private XtreamChannel? _infoChannel;
    private XtreamEPGEntry? _infoEntry;
    private DateTimeOffset _windowStart = HalfHourFloor(DateTimeOffset.Now);
    private DateTimeOffset _now = DateTimeOffset.Now;
    private bool _onScreen;
    private long? _previewChannelId;

    private readonly StackPanel _groupsPanel;
    private readonly StackPanel _accountHeaderPanel;
    private readonly Grid _contentHost;
    private readonly Border _previewHost;
    // A fresh video view is made for each preview (like the full player does): reusing one view
    // across tab switches left it without a working OpenGL surface.
    private readonly Border _previewSlot = new() { IsHitTestVisible = false };
    private MpvVideoView? _previewView;
    private readonly Border _previewLogo;
    private readonly TextBlock _previewLabel;
    private readonly TextBlock _previewTitle;
    private readonly Button _muteButton;
    private readonly TextBlock _infoKicker;
    private readonly TextBlock _infoTitle;
    private readonly TextBlock _infoSub;
    private readonly TextBlock _infoNext;
    private readonly Border _infoProgress;
    private readonly WrapPanel _infoActions;
    private readonly TextBlock _channelCount;
    private double _lastGuideWidth;
    private bool _previewMuted = true;
    private readonly DispatcherTimer _clockTimer;
    private readonly CancellationTokenSource _cts = new();

    public LiveTVView(NavigationCoordinator nav, PlayerEngineHolder holder)
    {
        _nav = nav;
        _holder = holder;

        ColumnDefinitions = new ColumnDefinitions("230,*");

        // Left: account + groups, a quiet list like the design's group column
        _accountHeaderPanel = new StackPanel { Spacing = 4 };
        _groupsPanel = new StackPanel { Spacing = 2 };
        var sidebar = new Border
        {
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(12, 18, 12, 12),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*"),
                RowSpacing = 8,
                Children =
                {
                    _accountHeaderPanel,
                    new ScrollViewer { Content = _groupsPanel }.WithGridRow(1)
                }
            }
        };
        Children.Add(sidebar);

        // Right: preview + now panel, then the toolbar and the guide
        _previewLabel = new TextBlock { FontSize = 11, FontWeight = FontWeight.ExtraBold, LetterSpacing = 1, Foreground = TellioColors.MutedWhiteBrush };
        _previewTitle = new TextBlock { FontSize = 18, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
        _muteButton = TellioUI.PillButton("", Icons.Speaker, onClick: ToggleMute);
        ToolTip.SetTip(_muteButton, L10n.T("Unmute"));
        var fullButton = TellioUI.PillButton("", Icons.Fullscreen, onClick: () => { if (_infoChannel is { } c) PlayChannel(c); });
        ToolTip.SetTip(fullButton, L10n.T("Watch full screen"));
        _previewLogo = new Border { Padding = new Thickness(48), IsHitTestVisible = false };
        _previewHost = new Border
        {
            CornerRadius = new CornerRadius(14),
            ClipToBounds = true,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromRgb(29, 44, 74), 0), new GradientStop(Color.FromRgb(11, 15, 23), 1) }
            },
            Child = new Grid
            {
                Children =
                {
                    _previewSlot,
                    _previewLogo,
                    new Border
                    {
                        IsHitTestVisible = false,
                        Background = new LinearGradientBrush
                        {
                            StartPoint = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                            EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                            GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(160, 0, 0, 0), 1) }
                        }
                    },
                    new Grid
                    {
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(16, 0, 12, 12),
                        ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
                        ColumnSpacing = 6,
                        Children =
                        {
                            new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { _previewLabel, _previewTitle } },
                            _muteButton.WithGridColumn(1),
                            fullButton.WithGridColumn(2)
                        }
                    }
                }
            }
        };
        _previewHost.DoubleTapped += (_, _) => { if (_infoChannel is { } c) PlayChannel(c); };

        _infoKicker = new TextBlock { FontSize = 12, FontWeight = FontWeight.ExtraBold, LetterSpacing = 1, Foreground = TellioColors.MutedWhiteBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        _infoTitle = new TextBlock { FontSize = 22, FontWeight = FontWeight.Black, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 26 };
        _infoSub = new TextBlock { FontSize = 14, LineHeight = 20, Foreground = new SolidColorBrush(Color.FromArgb(204, 255, 255, 255)), TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis };
        _infoNext = new TextBlock { FontSize = 13, Foreground = TellioColors.MutedWhiteBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        _infoProgress = new Border { Height = 4, Margin = new Thickness(0, 6, 0, 2) };
        _infoActions = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 8, 0, 0) };

        var infoPanel = new Border
        {
            Background = TellioColors.GlassBrush,
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(22, 20),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,*,Auto"),
                RowSpacing = 8,
                Children =
                {
                    _infoKicker,
                    _infoTitle.WithGridRow(1),
                    _infoSub.WithGridRow(2),
                    _infoProgress.WithGridRow(3),
                    _infoNext.WithGridRow(4),
                    _infoActions.WithGridRow(6)
                }
            }
        };

        var topRow = new Grid
        {
            Height = 280,
            ColumnDefinitions = new ColumnDefinitions("1.25*,*"),
            ColumnSpacing = 16,
            Children = { _previewHost, infoPanel.WithGridColumn(1) }
        };

        _channelCount = new TextBlock { FontSize = 12, FontWeight = FontWeight.Bold, LetterSpacing = 1, Foreground = TellioColors.MutedWhiteBrush, VerticalAlignment = VerticalAlignment.Center };
        var toolbar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Children =
            {
                _channelCount,
                BuildLayoutToggle().WithGridColumn(2)
            }
        };

        _contentHost = new Grid();
        var rightGrid = new Grid
        {
            Margin = new Thickness(24, 18, 24, 12),
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            RowSpacing = 14,
            Children =
            {
                topRow,
                toolbar.WithGridRow(1),
                _contentHost.WithGridRow(2)
            }
        };
        Grid.SetColumn(rightGrid, 1);
        Children.Add(rightGrid);

        // Re-lay the guide when the window is resized, so the timeline always fits the space.
        _contentHost.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - _lastGuideWidth) > 40 && App.Settings.Prefs.LiveLayout == LiveLayout.Guide && _selectedId != SearchId)
                RenderChannelArea();
        };

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _clockTimer.Tick += (_, _) =>
        {
            _now = DateTimeOffset.Now;
            var floor = HalfHourFloor(_now);
            if (floor > _windowStart) _windowStart = floor;
            if (_onScreen && App.Settings.Prefs.LiveLayout == LiveLayout.Guide) RenderChannelArea();
        };

        _holder.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlayerEngineHolder.IsPresentingPlayer))
                Dispatcher.UIThread.Post(UpdatePreviewState);
        };
        if (_holder.Engine is { } previewEngine)
        {
            previewEngine.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MpvEngine.HasFirstFrame))
                    Dispatcher.UIThread.Post(() =>
                    {
                        _previewLogo.IsVisible = !(_previewChannelId.HasValue && previewEngine.HasFirstFrame);
                    });
            };
        }
        App.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.Xtream) or nameof(AppSettings.XtreamAccounts) or nameof(AppSettings.Prefs))
                Dispatcher.UIThread.Post(() => _ = RefreshAllAsync());
        };
        ParentalLock.Shared.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(RenderSidebar);

        AttachedToVisualTree += (_, _) =>
        {
            _onScreen = true;
            _clockTimer.Start();
            Dispatcher.UIThread.Post(UpdatePreviewState);
            _ = RefreshAllAsync();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _onScreen = false;
            _clockTimer.Stop();
            StopPreview();
        };
    }

    private static DateTimeOffset HalfHourFloor(DateTimeOffset date)
    {
        long secs = date.ToUnixTimeSeconds();
        return DateTimeOffset.FromUnixTimeSeconds((secs / 1800) * 1800).ToLocalTime();
    }

    // Fit the chosen number of hours into the space the guide actually has.
    private double PixelsPerMinute => Math.Max(560, _lastGuideWidth - ChannelColWidth - 8) / (Math.Max(1, App.Settings.Prefs.GuideHours) * 60.0);

    private Control BuildLayoutToggle()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var layout in Enum.GetValues<LiveLayout>())
        {
            panel.Children.Add(TellioUI.PillButton(
                layout.Label(),
                layout == LiveLayout.Guide ? Icons.Multiview : Icons.Live,
                selected: App.Settings.Prefs.LiveLayout == layout,
                onClick: () =>
                {
                    App.Settings.UpdatePrefs(p => p.LiveLayout = layout);
                    RenderChannelArea();
                }));
        }
        return panel;
    }

    private List<GroupEntry> BuildGroups()
    {
        var prefs = App.Settings.Prefs;
        var list = prefs.Folders.Select(f => new GroupEntry(FolderPrefix + f.Id, f.Name, Icons.Folder)).ToList();
        var merged = QualitySort.MergedGroups(_categories, prefs.QualitySortCategoryIDs);
        var shownLeads = new HashSet<string>();

        foreach (var cat in _categories)
        {
            if (merged.TryGetValue(cat.Id, out var group))
            {
                if (!shownLeads.Add(group.Lead)) continue;
                var twins = merged.Where(kv => kv.Value.Lead == group.Lead).Select(kv => kv.Key).ToList();
                if (twins.All(id => prefs.HiddenCategoryIDs.Contains(id))) continue;
                bool locked = IsGroupLocked(group.Lead);
                if (prefs.HideLockedGroups && locked) continue;
                foreach (var q in _qualityFolders.GetValueOrDefault(group.Lead) ?? [])
                {
                    list.Add(new GroupEntry(QualitySort.FolderId(group.Lead, q), $"{group.Name} {q.Label()}", locked ? Icons.Lock : Icons.Folder));
                }
                continue;
            }
            if (prefs.HiddenCategoryIDs.Contains(cat.Id)) continue;
            bool catLocked = ParentalLock.Shared.IsLocked(cat.Id, prefs);
            if (prefs.HideLockedGroups && catLocked) continue;
            list.Add(new GroupEntry(cat.Id, cat.Name, catLocked ? Icons.Lock : Icons.Folder));
        }

        if (prefs.FavouriteChannelIDs.Count > 0)
        {
            var fav = new GroupEntry(FavouritesId, L10n.T("Favourites"), Icons.Star);
            if (prefs.FavouritesFirst) list.Insert(0, fav);
            else list.Add(fav);
        }

        var top = new List<GroupEntry> { new(SearchId, L10n.T("Search"), Icons.Search) };
        if (prefs.RecentChannelIDs.Count > 0)
            top.Add(new GroupEntry(RecentId, L10n.T("Recent"), Icons.Refresh));

        return [.. top, .. list];
    }

    private bool IsGroupLocked(string id)
    {
        var baseId = QualitySort.BaseCategory(id);
        return ParentalLock.Shared.IsLocked(baseId, App.Settings.Prefs);
    }

    public async Task RefreshAllAsync()
    {
        if (!App.Settings.Xtream.IsConfigured)
        {
            _groupsPanel.Children.Clear();
            _contentHost.Children.Clear();
            _contentHost.Children.Add(TellioUI.GlassPanel(L10n.T("Add your IPTV login"), new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = L10n.T("Open Settings → Connections and enter your Xtream Codes server, username and password."),
                        FontSize = 15,
                        Foreground = TellioColors.MutedWhiteBrush,
                        TextWrapping = TextWrapping.Wrap
                    },
                    TellioUI.PillButton(L10n.T("Settings"), Icons.Settings, selected: true, onClick: () => _nav.SelectTab(AppTab.Settings))
                }
            }));
            return;
        }

        var accountId = App.Settings.Xtream.Id;
        if (_loadedAccountId != accountId)
        {
            _loadedAccountId = accountId;
            _selectedId = null;
            _epg.Clear();
            _channels.Clear();
        }

        try
        {
            _error = null;
            _categories = await XtreamCache.Shared.LiveCategoriesAsync(App.Settings.XtreamClient, _cts.Token).ConfigureAwait(false);
            await LoadQualityFoldersAsync().ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                ChooseInitialGroupIfNeeded();
                RenderSidebar();
                _ = LoadChannelsAsync();
            });
        }
        catch (Exception ex)
        {
            _error = ex.Message;
            Dispatcher.UIThread.Post(() =>
            {
                _contentHost.Children.Clear();
                _contentHost.Children.Add(new TextBlock { Text = _error, FontSize = 16, Foreground = TellioColors.DangerBrush });
            });
        }
    }

    private async Task LoadQualityFoldersAsync()
    {
        var chosen = App.Settings.Prefs.QualitySortCategoryIDs;
        if (chosen.Count == 0) { _qualityFolders = []; return; }
        var all = await XtreamCache.Shared.LiveStreamsAsync(App.Settings.XtreamClient, _cts.Token).ConfigureAwait(false);
        var map = new Dictionary<string, HashSet<ChannelQuality>>();
        foreach (var ch in all)
        {
            if (ch.FolderGroupID is null || ch.Quality is null || App.Settings.Prefs.HiddenChannelIDs.Contains(ch.Id)) continue;
            if (!map.TryGetValue(ch.FolderGroupID, out var set)) map[ch.FolderGroupID] = set = [];
            set.Add(ch.Quality.Value);
        }
        _qualityFolders = map.ToDictionary(kv => kv.Key, kv => Enum.GetValues<ChannelQuality>().Where(kv.Value.Contains).ToList());
    }

    private void ChooseInitialGroupIfNeeded()
    {
        var groups = BuildGroups();
        if (_selectedId is not null && groups.Any(g => g.Id == _selectedId)) return;
        var prefs = App.Settings.Prefs;
        if (prefs.RememberLastCategory && prefs.LastCategoryID is { } last && groups.Any(g => g.Id == last))
            _selectedId = last;
        else
            _selectedId = groups.FirstOrDefault(g => g.Id != SearchId)?.Id ?? SearchId;
    }

    private void RenderSidebar()
    {
        _accountHeaderPanel.Children.Clear();
        var accountLabel = TellioUI.SectionLabel(App.Settings.Xtream.DisplayName);
        if (App.Settings.XtreamAccounts.Count > 1)
        {
            var btn = new Button
            {
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    Margin = new Thickness(12, 0, 0, 6),
                    Children = { accountLabel, Icons.Make(Icons.ChevronRight, 12, TellioColors.MutedWhiteBrush) }
                }
            };
            ToolTip.SetTip(btn, L10n.T("Switch account"));
            btn.Click += (_, _) => OpenAccountSwitcher();
            _accountHeaderPanel.Children.Add(btn);
        }
        else
        {
            accountLabel.Margin = new Thickness(12, 0, 0, 6);
            _accountHeaderPanel.Children.Add(accountLabel);
        }

        _groupsPanel.Children.Clear();
        foreach (var g in BuildGroups())
            _groupsPanel.Children.Add(GroupRow(g));
    }

    private Button GroupRow(GroupEntry g)
    {
        bool selected = g.Id == _selectedId;
        bool locked = g.Icon == Icons.Lock;
        var text = new TextBlock
        {
            Text = g.Name,
            FontSize = 13,
            FontWeight = selected ? FontWeight.ExtraBold : FontWeight.SemiBold,
            Foreground = selected ? TellioColors.InkBrush : Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Children = { text } };
        if (locked) row.Children.Add(Icons.Make(Icons.Lock, 12, selected ? TellioColors.InkBrush : TellioColors.MutedWhiteBrush).WithGridColumn(1));
        var body = new Border
        {
            Padding = new Thickness(12, 9),
            CornerRadius = new CornerRadius(8),
            Background = selected ? Brushes.White : Brushes.Transparent,
            Child = row
        };
        var btn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = body,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        btn.Click += (_, _) => SelectGroup(g);
        btn.PointerEntered += (_, _) => { if (!selected) body.Background = TellioColors.HoverBrush; };
        btn.PointerExited += (_, _) => { if (!selected) body.Background = Brushes.Transparent; };
        return btn;
    }

    private void SelectGroup(GroupEntry group)
    {
        if (IsGroupLocked(group.Id))
        {
            TellioModals.PromptPin(_nav, group.Name, () =>
            {
                _selectedId = group.Id;
                SaveLastCategory(group.Id);
                RenderSidebar();
                _ = LoadChannelsAsync();
            });
            return;
        }
        _selectedId = group.Id;
        SaveLastCategory(group.Id);
        RenderSidebar();
        _ = LoadChannelsAsync();
    }

    private static void SaveLastCategory(string id)
    {
        if (id == SearchId) return;
        App.Settings.UpdatePrefs(p => p.LastCategoryID = id);
    }

    private void OpenAccountSwitcher()
    {
        var stack = new StackPanel { Spacing = 8 };
        foreach (var acc in App.Settings.XtreamAccounts)
        {
            stack.Children.Add(TellioUI.ListRowButton(
                acc.DisplayName,
                acc.Host,
                selected: acc.Id == App.Settings.Xtream.Id,
                onClick: () =>
                {
                    _nav.CloseModal();
                    App.Settings.SwitchAccount(acc.Id);
                }));
        }
        stack.Children.Add(TellioUI.PillButton(L10n.T("Cancel"), onClick: () => _nav.CloseModal()));
        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(245, 22, 26, 36)),
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(24),
            Width = 420,
            Child = stack
        };
        _nav.OpenModal(TellioModals.WrapModal(_nav, card));
    }

    private async Task LoadChannelsAsync()
    {
        if (_selectedId == SearchId)
        {
            Dispatcher.UIThread.Post(RenderSearchArea);
            return;
        }
        if (_selectedId is null) return;
        if (IsGroupLocked(_selectedId))
        {
            _channels = [];
            Dispatcher.UIThread.Post(RenderChannelArea);
            return;
        }

        try
        {
            var all = await XtreamCache.Shared.LiveStreamsAsync(App.Settings.XtreamClient, _cts.Token).ConfigureAwait(false);
            var prefs = App.Settings.Prefs;
            List<XtreamChannel> list;

            if (_selectedId == FavouritesId)
                list = all.Where(c => prefs.FavouriteChannelIDs.Contains(c.Id) && App.Settings.IsVisible(c)).ToList();
            else if (_selectedId == RecentId)
            {
                var byId = all.Where(App.Settings.IsVisible).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
                list = prefs.RecentChannelIDs.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            }
            else if (_selectedId.StartsWith(FolderPrefix, StringComparison.Ordinal))
            {
                var fid = _selectedId[FolderPrefix.Length..];
                var folder = prefs.Folders.FirstOrDefault(f => f.Id == fid);
                var byId = all.Where(App.Settings.IsVisible).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
                list = (folder?.ChannelIDs ?? []).Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            }
            else if (QualitySort.ParseFolderId(_selectedId) is { } qf)
            {
                list = all.Where(c => c.FolderGroupID == qf.Category && c.Quality == qf.Quality && App.Settings.IsVisible(c)).ToList();
            }
            else
            {
                list = all.Where(c => c.CategoryID == _selectedId && App.Settings.IsVisible(c)).ToList();
            }

            _channels = list;
            Dispatcher.UIThread.Post(() =>
            {
                if (_channels.Count > 0 && (_infoChannel is null || _channels.All(c => c.Id != _infoChannel.Id)))
                    SetFocusedChannel(_channels[0], null);
                RenderChannelArea();
            });

            if (prefs.ShowEPG && list.Count > 0)
                await LoadEpgBatchAsync(list).ConfigureAwait(false);
        }
        catch { }
    }

    private async Task LoadEpgBatchAsync(IReadOnlyList<XtreamChannel> channels)
    {
        using var sem = new SemaphoreSlim(8);
        var tasks = channels.Take(GuideLoadLimit).Select(async ch =>
        {
            await sem.WaitAsync(_cts.Token).ConfigureAwait(false);
            try
            {
                var entries = await XtreamCache.Shared.GuideAsync(App.Settings.XtreamClient, ch.Id, _cts.Token).ConfigureAwait(false);
                lock (_epg) _epg[ch.Id] = entries;
            }
            catch { }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() =>
        {
            if (_onScreen && _selectedId != SearchId) RenderChannelArea();
        });
    }

    private List<XtreamChannel> SortedChannels()
    {
        if (_selectedId == RecentId || (_selectedId?.StartsWith(FolderPrefix, StringComparison.Ordinal) ?? false))
            return _channels;
        return App.Settings.Prefs.ChannelSort switch
        {
            ChannelSort.Number => _channels.OrderBy(c => c.Number ?? int.MaxValue).ToList(),
            ChannelSort.Name => _channels.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            _ => _channels
        };
    }

    private void SetFocusedChannel(XtreamChannel channel, XtreamEPGEntry? entry)
    {
        _infoChannel = channel;
        _infoEntry = entry;
        var now = DateTimeOffset.UtcNow;
        var entries = _epg.GetValueOrDefault(channel.Id) ?? [];
        var current = entry ?? entries.FirstOrDefault(e => e.Start <= now && now < e.End);
        var next = current?.End is { } end ? entries.FirstOrDefault(e => e.Start >= end) : null;
        bool upcoming = current?.Start is { } cs && cs > now;

        if (current is { Start: { } st, End: { } en })
        {
            string when = upcoming ? DayFormat.Label(st) + " · " : L10n.T("NOW") + " · ";
            _infoKicker.Text = (when + $"{DayFormat.Time(st)} – {DayFormat.Time(en)}").ToUpper(L10n.DisplayCulture);
            _infoTitle.Text = current.Title;
            _infoSub.Text = current.Description;
            _infoSub.IsVisible = !string.IsNullOrWhiteSpace(current.Description);
            double frac = upcoming ? 0 : Math.Clamp((now - st).TotalMinutes / Math.Max(1, (en - st).TotalMinutes), 0, 1);
            _infoProgress.Child = TellioUI.ProgressStrip(frac, 4);
            _infoProgress.IsVisible = !upcoming;
        }
        else
        {
            _infoKicker.Text = (channel.FolderName ?? L10n.T("LIVE TV")).ToUpper(L10n.DisplayCulture);
            _infoTitle.Text = channel.Name;
            _infoSub.Text = App.Settings.Prefs.ShowEPG ? L10n.T("No programme info") : "";
            _infoSub.IsVisible = !string.IsNullOrEmpty(_infoSub.Text);
            _infoProgress.IsVisible = false;
        }
        _infoNext.Text = next is { Start: { } ns } ? L10n.T("Next") + $": {next.Title} · {DayFormat.Time(ns)}" : "";
        _infoNext.IsVisible = !upcoming && next is not null;

        _infoActions.Children.Clear();
        _infoActions.Children.Add(TellioUI.PillButton(L10n.T("Watch"), Icons.Play, selected: true, onClick: () => PlayChannel(channel)));
        bool fav = App.Settings.Prefs.FavouriteChannelIDs.Contains(channel.Id);
        _infoActions.Children.Add(IconAction(Icons.Star, fav ? L10n.T("Remove from Favourites") : L10n.T("Add to Favourites"), fav, () =>
        {
            App.Settings.UpdatePrefs(p =>
            {
                if (!p.FavouriteChannelIDs.Add(channel.Id)) p.FavouriteChannelIDs.Remove(channel.Id);
            });
            RenderSidebar();
            SetFocusedChannel(channel, entry);
        }));
        _infoActions.Children.Add(IconAction(Icons.Multiview, L10n.T("Open in Multiview"), false, () => MultiviewStore.Shared.Add(channel)));
        if (upcoming && current is { } up)
        {
            bool hasRem = up.Start is { } s0 && ReminderStore.Shared.IsSet(channel.Id, s0);
            _infoActions.Children.Add(IconAction(Icons.Bell, hasRem ? L10n.T("Remove reminder") : L10n.T("Remind me"), hasRem, () =>
            {
                ToggleReminder(channel, up);
                SetFocusedChannel(channel, entry);
            }));
        }

        _previewTitle.Text = channel.Name;
        _previewLogo.Child = TellioUI.AsyncImage(channel.Icon, 240, Stretch.Uniform);
        UpdatePreviewState();
        HighlightFocusedRow();
    }

    /// <summary>A round icon button with a tooltip; filled white when its state is on (a favourite, a reminder).</summary>
    private static Button IconAction(string icon, string tip, bool on, Action onClick)
    {
        var btn = TellioUI.PillButton("", icon, selected: on, onClick: onClick);
        ToolTip.SetTip(btn, tip);
        return btn;
    }

    private static void ToggleReminder(XtreamChannel channel, XtreamEPGEntry programme)
    {
        if (programme is not { Start: { } st, End: { } en }) return;
        var rem = new ProgrammeReminder
        {
            ChannelID = channel.Id,
            ChannelName = channel.Name,
            ChannelIcon = channel.Icon,
            ChannelNumber = channel.Number,
            Title = programme.Title,
            Start = st,
            End = en,
            AccountID = App.Settings.Xtream.Id
        };
        if (ReminderStore.Shared.IsSet(channel.Id, st)) ReminderStore.Shared.Remove(rem);
        else ReminderStore.Shared.Add(rem);
    }

    private void ToggleMute()
    {
        _previewMuted = !_previewMuted;
        if (_holder.Engine is { } engine && _previewChannelId.HasValue) engine.Volume = _previewMuted ? 0 : 1.0;
        UpdatePreviewLabel();
    }

    private void UpdatePreviewLabel()
    {
        bool playing = _previewChannelId.HasValue;
        _previewLabel.Text = (playing
            ? L10n.T("PREVIEW") + (_previewMuted ? " · " + L10n.T("MUTED") : "")
            : L10n.T("LIVE TV")).ToUpper(L10n.DisplayCulture);
        _muteButton.IsVisible = playing;
        ToolTip.SetTip(_muteButton, _previewMuted ? L10n.T("Unmute") : L10n.T("Mute"));
    }

    private void UpdatePreviewState()
    {
        bool shouldPreview = _onScreen && App.Settings.Prefs.GuidePreview && !_holder.IsPresentingPlayer && _holder.Engine is not null && _infoChannel is not null;
        if (!shouldPreview)
        {
            StopPreview();
            UpdatePreviewLabel();
            return;
        }

        if (_previewView is null)
        {
            _previewView = new MpvVideoView { Engine = _holder.Engine };
            _previewSlot.Child = _previewView;
        }
        // The logo sits over the video until the first frame of this channel arrives.
        _previewLogo.IsVisible = !(_previewChannelId == _infoChannel?.Id && _holder.Engine!.HasFirstFrame);
        if (_infoChannel is { } ch && _previewChannelId != ch.Id)
        {
            _previewChannelId = ch.Id;
            _previewLogo.IsVisible = true;
            if (App.Settings.XtreamClient.LiveUrl(ch, App.Settings.Prefs.LiveFormat) is { } url)
            {
                _holder.Engine!.Volume = _previewMuted ? 0 : 1.0;
                _holder.Engine.Load(url, new PlaybackLoadOptions(
                    HttpHeaders: App.Settings.XtreamClient.RequestHeaders,
                    IsLive: true,
                    FastZapping: true,
                    PreferredAudioLanguages: [App.Settings.Prefs.AudioLanguage],
                    Hwdec: App.Settings.Prefs.WindowsHwdec));
            }
        }
        UpdatePreviewLabel();
    }

    private void StopPreview()
    {
        if (_previewView is { } v) v.Engine = null;
        _previewSlot.Child = null;
        _previewView = null;
        _previewLogo.IsVisible = true;
        if (!_previewChannelId.HasValue) return;
        if (!_holder.IsPresentingPlayer || MultiviewStore.Shared.Presented)
            _holder.Engine?.Stop();
        _previewChannelId = null;
    }

    private void RenderSearchArea()
    {
        _contentHost.Children.Clear();
        _channelCount.Text = L10n.T("SEARCH").ToUpper(L10n.DisplayCulture);
        var input = new TextBox { Watermark = L10n.T("Search channels…"), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };
        var results = new StackPanel { Spacing = 6 };

        async void Filter()
        {
            var q = (input.Text ?? "").Trim();
            if (q.Length < 2) { results.Children.Clear(); return; }
            try
            {
                var all = await XtreamCache.Shared.LiveStreamsAsync(App.Settings.XtreamClient, _cts.Token).ConfigureAwait(false);
                var found = all.Where(c => App.Settings.IsVisible(c) && c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(80).ToList();
                Dispatcher.UIThread.Post(() =>
                {
                    results.Children.Clear();
                    foreach (var ch in found)
                    {
                        var row = TellioUI.ListRowButton(ch.Name, ch.FolderName, Icons.Live, ch.Icon,
                            onClick: () => PlayChannel(ch, found));
                        row.ContextMenu = ChannelContextMenu(ch);
                        results.Children.Add(row);
                    }
                });
            }
            catch { }
        }

        input.TextChanged += (_, _) => Filter();
        _contentHost.Children.Add(new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = 14,
            Children =
            {
                input,
                new ScrollViewer { Content = results }.WithGridRow(1)
            }
        });
        input.Focus();
    }

    private readonly Dictionary<long, Border> _channelCells = new();

    private void RenderChannelArea()
    {
        _contentHost.Children.Clear();
        _channelCells.Clear();
        var sorted = SortedChannels();
        _channelCount.Text = L10n.Format("{0} CHANNELS", sorted.Count).ToUpper(L10n.DisplayCulture);
        if (sorted.Count == 0)
        {
            _contentHost.Children.Add(new TextBlock
            {
                Text = L10n.T("No channels in this group."),
                FontSize = 16,
                Foreground = TellioColors.MutedWhiteBrush,
                Margin = new Thickness(12)
            });
            return;
        }

        if (App.Settings.Prefs.LiveLayout == LiveLayout.List || !App.Settings.Prefs.ShowEPG)
        {
            var stack = new StackPanel { Spacing = 2 };
            foreach (var ch in sorted)
            {
                var nowEntry = CurrentEntry(ch.Id);
                var btn = TellioUI.ListRowButton(
                    (App.Settings.Prefs.ShowChannelNumbers && ch.Number.HasValue ? $"{ch.Number}. " : "") + ch.Name,
                    nowEntry?.Title ?? ch.FolderName,
                    logoUrl: ch.Icon,
                    trailing: App.Settings.Prefs.FavouriteChannelIDs.Contains(ch.Id) ? "★" : null,
                    selected: _infoChannel?.Id == ch.Id,
                    onClick: () => SetFocusedChannel(ch, null));
                btn.DoubleTapped += (_, _) => PlayChannel(ch, sorted);
                btn.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) PlayChannel(ch, sorted); };
                btn.ContextMenu = ChannelContextMenu(ch);
                stack.Children.Add(btn);
            }
            _contentHost.Children.Add(new ScrollViewer { Content = stack });
            return;
        }

        // Guide: channel column on the left, a timeline that fits the panel on the right
        _lastGuideWidth = _contentHost.Bounds.Width > 0 ? _contentHost.Bounds.Width : 1000;
        var guideChannels = sorted.Take(GuideRowLimit).ToList();
        var windowEnd = _windowStart.AddHours(TimelineHours);
        double ppm = PixelsPerMinute;
        double totalTimelineWidth = TimelineHours * 60 * ppm;

        var chColStack = new StackPanel { Spacing = 6, Width = ChannelColWidth };
        chColStack.Children.Add(new Border { Height = HeaderHeight });

        var timelineRows = new StackPanel { Spacing = 6, Width = totalTimelineWidth };
        var headerCanvas = new Canvas { Height = HeaderHeight, Width = totalTimelineWidth };
        for (int mins = 0; mins < TimelineHours * 60; mins += 30)
        {
            var lbl = new TextBlock
            {
                Text = DayFormat.Time(_windowStart.AddMinutes(mins)),
                FontSize = 12,
                FontWeight = FontWeight.Bold,
                Foreground = TellioColors.MutedWhiteBrush
            };
            Canvas.SetLeft(lbl, mins * ppm + 2);
            Canvas.SetTop(lbl, 8);
            headerCanvas.Children.Add(lbl);
        }
        timelineRows.Children.Add(headerCanvas);

        foreach (var ch in guideChannels)
        {
            chColStack.Children.Add(ChannelCell(ch, sorted));

            var rowPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Height = RowHeight };
            var entries = _epg.GetValueOrDefault(ch.Id) ?? [];
            var visible = entries.Where(e => e.Start.HasValue && e.End.HasValue && e.End > _windowStart && e.Start < windowEnd).ToList();
            if (visible.Count == 0)
            {
                rowPanel.Children.Add(BuildGuideBlock(ch, null, L10n.T("No information"), totalTimelineWidth - 4, false, sorted));
            }
            else
            {
                var cursor = _windowStart;
                foreach (var entry in visible)
                {
                    var s = entry.Start!.Value < _windowStart ? _windowStart : entry.Start.Value;
                    var e = entry.End!.Value > windowEnd ? windowEnd : entry.End.Value;
                    if (s > cursor)
                        rowPanel.Children.Add(BuildGuideBlock(ch, null, L10n.T("No information"), Math.Max(12, (s - cursor).TotalMinutes * ppm - 4), false, sorted));
                    bool onNow = entry.Start <= _now && _now < entry.End;
                    rowPanel.Children.Add(BuildGuideBlock(ch, entry, entry.Title, Math.Max(12, (e - s).TotalMinutes * ppm - 4), onNow, sorted));
                    cursor = e;
                }
            }
            timelineRows.Children.Add(rowPanel);
        }

        double nowX = Math.Clamp((_now - _windowStart).TotalMinutes * ppm, 0, totalTimelineWidth);
        var timelineOverlay = new Grid
        {
            Children =
            {
                timelineRows,
                new Border
                {
                    Width = 2,
                    Background = TellioColors.LiveBrush,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(nowX, HeaderHeight - 4, 0, 0),
                    IsHitTestVisible = false
                }
            }
        };

        var horizScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = timelineOverlay
        };
        ToolTip.SetTip(horizScroll, null);

        var combined = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{ChannelColWidth},*"),
            ColumnSpacing = 8,
            Children = { chColStack, horizScroll.WithGridColumn(1) }
        };

        _contentHost.Children.Add(new ScrollViewer { Content = combined });
    }

    /// <summary>Logo and name. Click shows the channel in the preview; double-click or Enter watches it.</summary>
    private Button ChannelCell(XtreamChannel ch, List<XtreamChannel> list)
    {
        var logo = new Border
        {
            Width = 48,
            Height = 32,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            Padding = new Thickness(4),
            Child = TellioUI.AsyncImage(ch.Icon, 120, Stretch.Uniform)
        };
        var name = new TextBlock
        {
            Text = (App.Settings.Prefs.ShowChannelNumbers && ch.Number.HasValue ? $"{ch.Number}. " : "") + ch.Name,
            FontSize = 13,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var body = new Border
        {
            Height = RowHeight,
            Padding = new Thickness(6, 0),
            CornerRadius = new CornerRadius(8),
            Background = _infoChannel?.Id == ch.Id ? TellioColors.SelectedBrush : Brushes.Transparent,
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Children = { logo, name.WithGridColumn(1) } }
        };
        _channelCells[ch.Id] = body;
        var btn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = body,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        ToolTip.SetTip(btn, L10n.T("Click to preview · double-click to watch"));
        ToolTip.SetShowDelay(btn, 800);
        btn.Click += (_, _) => SetFocusedChannel(ch, null);
        btn.DoubleTapped += (_, _) => PlayChannel(ch, list);
        btn.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) PlayChannel(ch, list); };
        btn.PointerEntered += (_, _) => { if (_infoChannel?.Id != ch.Id) body.Background = TellioColors.HoverBrush; };
        btn.PointerExited += (_, _) => body.Background = _infoChannel?.Id == ch.Id ? TellioColors.SelectedBrush : Brushes.Transparent;
        btn.ContextMenu = ChannelContextMenu(ch);
        return btn;
    }

    private void HighlightFocusedRow()
    {
        foreach (var (id, cell) in _channelCells)
            cell.Background = _infoChannel?.Id == id ? TellioColors.SelectedBrush : Brushes.Transparent;
    }

    private Control BuildGuideBlock(XtreamChannel ch, XtreamEPGEntry? entry, string title, double width, bool onNow, List<XtreamChannel> list)
    {
        bool upcoming = entry?.Start is { } st && st > DateTimeOffset.UtcNow;
        bool reminded = upcoming && ReminderStore.Shared.IsSet(ch.Id, entry!.Start!.Value);
        var fg = onNow ? TellioColors.InkBrush : Brushes.White;
        var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (reminded) label.Children.Add(Icons.Make(Icons.Bell, 12, fg));
        label.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeight.Bold,
            Foreground = entry is null ? TellioColors.MutedWhiteBrush : fg,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var idle = onNow ? Brushes.White : (IBrush)new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
        var box = new Border
        {
            Width = width,
            Height = RowHeight,
            CornerRadius = new CornerRadius(8),
            Background = idle,
            Padding = new Thickness(12, 0),
            ClipToBounds = true,
            Child = label
        };
        var btn = new Button { Content = box, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
        btn.Click += (_, _) => PlayChannel(ch, list);
        btn.GotFocus += (_, e) => { if (TellioUI.IsKeyboardFocus(e)) SetFocusedChannel(ch, entry); };
        if (!onNow)
        {
            btn.PointerEntered += (_, _) => box.Background = new SolidColorBrush(Color.FromArgb(51, 255, 255, 255));
            btn.PointerExited += (_, _) => box.Background = idle;
        }

        if (entry is { Start: { } s, End: { } e })
        {
            var tip = new StackPanel
            {
                Spacing = 3,
                MaxWidth = 280,
                Children =
                {
                    TellioUI.SectionLabel($"{DayFormat.Time(s)} – {DayFormat.Time(e)} · {ch.Name}"),
                    new TextBlock { Text = entry.Title, FontSize = 14, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = entry.Description, FontSize = 12, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = !string.IsNullOrWhiteSpace(entry.Description) },
                    new TextBlock { Text = upcoming ? L10n.T("Click to watch the channel · right-click to set a reminder") : L10n.T("Click to watch"), FontSize = 11, Foreground = TellioColors.SubtleWhiteBrush, Margin = new Thickness(0, 4, 0, 0) }
                }
            };
            ToolTip.SetTip(btn, tip);
            ToolTip.SetShowDelay(btn, 350);
        }

        var menu = ChannelContextMenu(ch);
        if (upcoming)
        {
            var remItem = new MenuItem { Header = reminded ? L10n.T("Remove reminder") : L10n.T("Remind me") };
            remItem.Click += (_, _) => { ToggleReminder(ch, entry!); RenderChannelArea(); };
            menu.Items.Insert(0, remItem);
            menu.Items.Insert(1, new Separator());
        }
        var details = new MenuItem { Header = L10n.T("Show details") };
        details.Click += (_, _) => SetFocusedChannel(ch, entry);
        menu.Items.Insert(0, details);
        btn.ContextMenu = menu;
        return btn;
    }

    private XtreamEPGEntry? CurrentEntry(long channelId)
    {
        var now = DateTimeOffset.UtcNow;
        return _epg.GetValueOrDefault(channelId)?.FirstOrDefault(e => e.Start <= now && now < e.End);
    }

    private void PlayChannel(XtreamChannel ch, IReadOnlyList<XtreamChannel>? list = null)
    {
        StopPreview();
        if (_holder.Engine is { } engine) engine.Volume = 1.0; // the preview may have been muted
        _nav.OpenPlayer(PlaybackRequest.LiveChannel(ch, list ?? _channels, null, App.Settings));
    }

    private ContextMenu ChannelContextMenu(XtreamChannel ch)
    {
        bool fav = App.Settings.Prefs.FavouriteChannelIDs.Contains(ch.Id);
        var favItem = new MenuItem { Header = fav ? L10n.T("Remove from Favourites") : L10n.T("Add to Favourites") };
        favItem.Click += (_, _) =>
        {
            App.Settings.UpdatePrefs(p =>
            {
                if (!p.FavouriteChannelIDs.Add(ch.Id)) p.FavouriteChannelIDs.Remove(ch.Id);
            });
            RenderSidebar();
        };

        var mvItem = new MenuItem { Header = L10n.T("Open in Multiview") };
        mvItem.Click += (_, _) => MultiviewStore.Shared.Add(ch);

        var renameItem = new MenuItem { Header = L10n.T("Rename…") };
        renameItem.Click += (_, _) =>
            TellioModals.PromptText(_nav, L10n.T("Rename channel"), ch.Name, onSave: next =>
            {
                App.Settings.UpdatePrefs(p => p.ChannelNames[ch.Id] = next);
                _ = LoadChannelsAsync();
            });

        var hideItem = new MenuItem { Header = L10n.T("Hide channel") };
        hideItem.Click += (_, _) =>
        {
            App.Settings.UpdatePrefs(p => p.HiddenChannelIDs.Add(ch.Id));
            _ = LoadChannelsAsync();
        };

        return new ContextMenu { Items = { favItem, mvItem, renameItem, hideItem } };
    }
}
