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

namespace Tellio.App.Views;

public sealed class SportsView : Grid
{
    private readonly NavigationCoordinator _nav;
    private readonly StackPanel _root;
    private List<Fixture> _fixtures = [];
    private List<(FavouriteCompetition Competition, List<Fixture> Fixtures)> _compGames = [];
    private List<StandingTab> _standings = [];
    private int _selectedStandingTab;
    private bool _loading = true;
    private readonly CancellationTokenSource _cts = new();

    public SportsView(NavigationCoordinator nav)
    {
        _nav = nav;
        _root = new StackPanel { Spacing = 18, Margin = new Thickness(32, 24, 32, 60) };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(_root, 1400) });

        LiveScores.Shared.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(Render);
        ReminderStore.Shared.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReminderStore.Matches)) Dispatcher.UIThread.Post(Render);
        };
        App.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.Prefs)) Dispatcher.UIThread.Post(() => _ = LoadAsync());
        };
        AttachedToVisualTree += (_, _) => _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var prefs = App.Settings.Prefs;
        Render();

        var fixTask = SportsLoader.UpcomingAsync(prefs.FavouriteTeams, prefs.SportsDaysAhead, _cts.Token);
        var compTask = SportsLoader.TodayAsync(prefs.FavouriteCompetitions, prefs.FavouriteTeams, _cts.Token);
        var standTask = new StandingsClient().TabsAsync(prefs.FavouriteTeams, _cts.Token);

        try { await Task.WhenAll(fixTask, compTask, standTask).ConfigureAwait(false); } catch { }
        _fixtures = fixTask.IsCompletedSuccessfully ? fixTask.Result : [];
        _compGames = compTask.IsCompletedSuccessfully ? compTask.Result : [];
        _standings = standTask.IsCompletedSuccessfully ? standTask.Result : [];
        _loading = false;

        Dispatcher.UIThread.Post(Render);
    }

    private void Render()
    {
        _root.Children.Clear();
        var prefs = App.Settings.Prefs;

        _root.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 12,
            Children =
            {
                new TextBlock { Text = L10n.T("Sports"), FontSize = 30, FontWeight = FontWeight.Black, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = L10n.Format("Next {0} days · all competitions", prefs.SportsDaysAhead), FontSize = 13, Foreground = TellioColors.MutedWhiteBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) },
                        TellioUI.PillButton(L10n.T("My Teams"), Icons.Star, onClick: () => _nav.Push(new TeamsManagerView(_nav)))
                    }
                }.WithGridColumn(2)
            }
        });

        if (prefs.FavouriteTeams.Count == 0 && prefs.FavouriteCompetitions.Count == 0)
        {
            _root.Children.Add(new TextBlock
            {
                Text = L10n.T("Choose your teams with My Teams to see when they next play or race."),
                FontSize = 15,
                Foreground = TellioColors.MutedWhiteBrush
            });
            return;
        }

        var todayLocal = DateTimeOffset.Now.Date;
        var now = DateTimeOffset.UtcNow;
        var today = _fixtures.Where(f => f.GuideTime.ToLocalTime().Date == todayLocal || f.GuideTime <= now).ToList();
        var todayIds = today.Select(f => f.Id).ToHashSet();
        var later = _fixtures.Where(f => !todayIds.Contains(f.Id)).ToList();

        if (_loading && _fixtures.Count == 0)
            _root.Children.Add(new TextBlock { Text = L10n.T("Loading…"), FontSize = 14, Foreground = TellioColors.MutedWhiteBrush });

        // Today's games (yours, then your competitions) as big match cards
        var live = today.Where(f => LiveScores.Shared.Score(f)?.Phase is FixtureScore.PhaseKind.Live or FixtureScore.PhaseKind.HalfTime).ToList();
        if (today.Count > 0)
            _root.Children.Add(CardSection(live.Count > 0 ? L10n.T("Live now & today") : L10n.T("Today"), today.OrderByDescending(f => live.Contains(f)).ThenBy(f => f.GuideTime).ToList()));
        foreach (var (comp, list) in _compGames)
            _root.Children.Add(CardSection($"{comp.Name} · {L10n.T("today")}", list));

        // Coming up (left) and the table (right)
        if (later.Count > 0 || _standings.Count > 0)
        {
            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("1.2*,*"), ColumnSpacing = 16, Margin = new Thickness(0, 8, 0, 0) };
            if (later.Count > 0) columns.Children.Add(ComingUp(later, prefs.SportsDaysAhead));
            if (_standings.Count > 0)
            {
                var standings = BuildStandingsSection();
                if (later.Count > 0) standings.WithGridColumn(1);
                else Grid.SetColumnSpan(standings, 2);
                columns.Children.Add(standings);
            }
            else if (later.Count > 0)
            {
                Grid.SetColumnSpan(columns.Children[0], 2);
            }
            _root.Children.Add(columns);
        }
    }

    private Control CardSection(string title, IReadOnlyList<Fixture> list)
    {
        var wrap = new WrapPanel { ItemSpacing = 16, LineSpacing = 16 };
        foreach (var f in list) wrap.Children.Add(MatchCard(f));
        return new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White },
                wrap
            }
        };
    }

    private static Control Crest(Fixture.Side? side)
    {
        var fallback = TellioColors.ParseHex(side?.Color) is { } c ? new SolidColorBrush(c) : (IBrush)TellioColors.GlassStrongBrush;
        var circle = new Border
        {
            Width = 56,
            Height = 56,
            CornerRadius = new CornerRadius(28),
            Background = string.IsNullOrEmpty(side?.Logo) ? fallback : new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)),
            Padding = new Thickness(9),
            Child = string.IsNullOrEmpty(side?.Logo)
                ? new TextBlock { Text = (side?.Code ?? side?.Name ?? "?")[..Math.Min(3, (side?.Code ?? side?.Name ?? "?").Length)].ToUpperInvariant(), FontSize = 13, FontWeight = FontWeight.Black, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : TellioUI.AsyncImage(side.Logo, 120, Stretch.Uniform)
        };
        return new StackPanel
        {
            Width = 110,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                circle.WithAlignment(),
                new TextBlock { Text = side?.Name ?? "", FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center }
            }
        };
    }

    private Control MatchCard(Fixture f)
    {
        var score = LiveScores.Shared.Score(f);
        bool isLive = score?.Phase is FixtureScore.PhaseKind.Live or FixtureScore.PhaseKind.HalfTime;
        bool finished = score?.Phase == FixtureScore.PhaseKind.Finished;

        Control badge = isLive
            ? new Border { CornerRadius = new CornerRadius(999), Background = TellioColors.LiveBrush, Padding = new Thickness(8, 2), Child = new TextBlock { Text = (L10n.T("LIVE") + " " + score!.Clock).Trim(), FontSize = 11, FontWeight = FontWeight.ExtraBold, Foreground = TellioColors.InkBrush } }
            : TellioUI.SectionLabel(finished ? L10n.T("Full time") : DayFormat.Label(f.GuideTime));

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            Children =
            {
                new TextBlock { Text = f.Competition.ToUpper(L10n.DisplayCulture), FontSize = 11, FontWeight = FontWeight.ExtraBold, LetterSpacing = 1, Foreground = TellioColors.MutedWhiteBrush, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center },
                badge.WithGridColumn(1)
            }
        };

        Control middle;
        if (f.Home is not null && f.Away is not null)
        {
            middle = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto,*"),
                Children =
                {
                    Crest(f.Home),
                    new TextBlock
                    {
                        Text = score is not null ? score.Line : DayFormat.Time(f.GuideTime),
                        FontSize = 28,
                        FontWeight = FontWeight.Black,
                        Foreground = Brushes.White,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(8, 0, 8, 24)
                    }.WithGridColumn(1),
                    Crest(f.Away).WithGridColumn(2)
                }
            };
        }
        else
        {
            middle = new StackPanel
            {
                Spacing = 4,
                Margin = new Thickness(0, 8),
                Children =
                {
                    new TextBlock { Text = f.Title, FontSize = 20, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxLines = 2 },
                    new TextBlock { Text = (f.Subtitle is { Length: > 0 } sub ? sub + " · " : "") + DayFormat.Time(f.GuideTime), FontSize = 13, Foreground = TellioColors.MutedWhiteBrush }
                }
            };
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (isLive)
            actions.Children.Add(TellioUI.PillButton(L10n.T("Watch"), Icons.Play, selected: true, onClick: () => _nav.Push(new FixtureDetailView(_nav, f))));
        else if (!finished)
        {
            bool reminded = ReminderStore.Shared.IsSet(f);
            actions.Children.Add(TellioUI.PillButton(reminded ? L10n.T("Reminder set") : L10n.T("Remind me"), Icons.Bell, selected: reminded, onClick: () => ReminderStore.Shared.Toggle(f)));
        }
        actions.Children.Add(TellioUI.PillButton(L10n.T("Channels"), Icons.Tv, onClick: () => _nav.Push(new FixtureDetailView(_nav, f))));

        var card = new Border
        {
            Width = 360,
            Padding = new Thickness(18),
            CornerRadius = new CornerRadius(14),
            Background = TellioColors.GlassBrush,
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 14, Children = { header, middle, actions } }
        };
        card.PointerEntered += (_, _) => card.Background = TellioColors.GlassStrongBrush;
        card.PointerExited += (_, _) => card.Background = TellioColors.GlassBrush;
        card.DoubleTapped += (_, _) => _nav.Push(new FixtureDetailView(_nav, f));
        return card;
    }

    private Control ComingUp(IReadOnlyList<Fixture> later, int days)
    {
        var list = new StackPanel();
        foreach (var f in later)
        {
            bool reminded = ReminderStore.Shared.IsSet(f);
            var bell = TellioUI.PillButton("", Icons.Bell, selected: reminded, onClick: () => ReminderStore.Shared.Toggle(f));
            // Stop the click reaching the row behind it, which would open the match.
            bell.Click += (_, e) => e.Handled = true;
            ToolTip.SetTip(bell, reminded ? L10n.T("Remove reminder") : L10n.T("Remind me"));
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("110,*,Auto"),
                ColumnSpacing = 14,
                Children =
                {
                    new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new TextBlock { Text = DayFormat.Label(f.GuideTime), FontSize = 13, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock { Text = DayFormat.Time(f.GuideTime), FontSize = 12, Foreground = TellioColors.MutedWhiteBrush }
                        }
                    },
                    new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new TextBlock { Text = f.Title.Replace(" v ", " v "), FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock { Text = f.Competition, FontSize = 12, Foreground = TellioColors.MutedWhiteBrush, TextTrimming = TextTrimming.CharacterEllipsis }
                        }
                    }.WithGridColumn(1),
                    bell.WithGridColumn(2)
                }
            };
            var body = new Border { Padding = new Thickness(14, 10), BorderBrush = TellioColors.GlassBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = row };
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                CornerRadius = new CornerRadius(0),
                Content = body,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            btn.Click += (_, _) => _nav.Push(new FixtureDetailView(_nav, f));
            btn.PointerEntered += (_, _) => body.Background = TellioColors.HoverBrush;
            btn.PointerExited += (_, _) => body.Background = Brushes.Transparent;
            list.Children.Add(btn);
        }

        return new Border
        {
            VerticalAlignment = VerticalAlignment.Top,
            CornerRadius = new CornerRadius(14),
            ClipToBounds = true,
            Background = TellioColors.GlassBrush,
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Children =
                {
                    new Border { Padding = new Thickness(14, 14, 14, 6), Child = TellioUI.SectionLabel(L10n.Format("Coming up · next {0} days", days)) },
                    list
                }
            }
        };
    }

    private Control BuildStandingsSection()
    {
        if (_selectedStandingTab >= _standings.Count) _selectedStandingTab = 0;
        var tabRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        if (_standings.Count > 1)
        {
            for (int i = 0; i < _standings.Count; i++)
            {
                int idx = i;
                tabRow.Children.Add(TellioUI.PillButton(_standings[i].Title, selected: idx == _selectedStandingTab,
                    onClick: () => { _selectedStandingTab = idx; Render(); }));
            }
        }

        var active = _standings[_selectedStandingTab];
        var tables = new StackPanel { Spacing = 14 };
        foreach (var table in active.Tables)
        {
            var rows = new StackPanel { Spacing = 2 };
            rows.Children.Add(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("26,24,*,40,40,40"),
                ColumnSpacing = 8,
                Margin = new Thickness(10, 0, 10, 4),
                Children =
                {
                    TellioUI.SectionLabel(table.Title).WithGridColumnSpan(3),
                    new TextBlock { Text = table.ShowsPlayedAndDifference ? "P" : "", FontSize = 11, FontWeight = FontWeight.Bold, Foreground = TellioColors.MutedWhiteBrush, TextAlignment = TextAlignment.Right }.WithGridColumn(3),
                    new TextBlock { Text = table.ShowsPlayedAndDifference ? "GD" : "", FontSize = 11, FontWeight = FontWeight.Bold, Foreground = TellioColors.MutedWhiteBrush, TextAlignment = TextAlignment.Right }.WithGridColumn(4),
                    new TextBlock { Text = L10n.T("Pts"), FontSize = 11, FontWeight = FontWeight.Bold, Foreground = TellioColors.MutedWhiteBrush, TextAlignment = TextAlignment.Right }.WithGridColumn(5)
                }
            });
            foreach (var r in table.Rows)
            {
                var logo = TellioUI.AsyncImage(r.Logo, 64, Stretch.Uniform);
                logo.Width = 20;
                logo.Height = 20;
                rows.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7),
                    Background = r.IsFollowed ? TellioColors.SelectedBrush : Brushes.Transparent,
                    Child = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("26,24,*,40,40,40"),
                        ColumnSpacing = 8,
                        Children =
                        {
                            new TextBlock { Text = r.Rank.ToString(), FontSize = 13, Foreground = TellioColors.MutedWhiteBrush, VerticalAlignment = VerticalAlignment.Center },
                            logo.WithGridColumn(1),
                            new TextBlock { Text = r.Name, FontSize = 14, FontWeight = r.IsFollowed ? FontWeight.ExtraBold : FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }.WithGridColumn(2),
                            new TextBlock { Text = table.ShowsPlayedAndDifference ? r.Played ?? "—" : "", FontSize = 13, Foreground = TellioColors.MutedWhiteBrush, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }.WithGridColumn(3),
                            new TextBlock { Text = table.ShowsPlayedAndDifference ? r.Difference ?? "—" : (r.Played ?? ""), FontSize = 13, Foreground = TellioColors.MutedWhiteBrush, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }.WithGridColumn(4),
                            new TextBlock { Text = r.Points, FontSize = 14, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }.WithGridColumn(5)
                        }
                    }
                });
            }
            tables.Children.Add(rows);
        }

        return new Border
        {
            VerticalAlignment = VerticalAlignment.Top,
            CornerRadius = new CornerRadius(14),
            Background = TellioColors.GlassBrush,
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 14, 8, 8),
            Child = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new Border { Padding = new Thickness(6, 0), Child = tabRow, IsVisible = _standings.Count > 1 },
                    tables
                }
            }
        };
    }
}

public sealed class FixtureDetailView : Grid
{
    private readonly NavigationCoordinator _nav;
    private readonly Fixture _fixture;
    private readonly StackPanel _channelsPanel;
    private readonly StackPanel _addonsPanel;
    private readonly TextBlock _guideStatus;
    private readonly TextBlock _addonStatus;
    private List<AddonSportsHit> _addonHits = [];
    private readonly CancellationTokenSource _cts = new();

    public FixtureDetailView(NavigationCoordinator nav, Fixture fixture)
    {
        _nav = nav;
        _fixture = fixture;
        ReminderStore.Shared.Opened(fixture.Id);

        _guideStatus = new TextBlock { FontSize = 14, Foreground = TellioColors.MutedWhiteBrush };
        _addonStatus = new TextBlock { FontSize = 14, Foreground = TellioColors.MutedWhiteBrush };
        _channelsPanel = new StackPanel { Spacing = 6 };
        _addonsPanel = new StackPanel { Spacing = 6 };

        var score = LiveScores.Shared.Score(fixture);
        var headerSub = score is not null
            ? $"{fixture.Competition} · {score.Line} ({score.Clock})"
            : $"{fixture.Competition} · {DayFormat.Label(fixture.GuideTime)} {DayFormat.Time(fixture.GuideTime)}";

        var remBtn = BuildReminderButton();

        var mainStack = new StackPanel
        {
            Spacing = 18,
            Margin = new Thickness(32, 24, 32, 60),
            Children =
            {
                TellioUI.BackLink(() => _nav.Pop()),
                new TextBlock { Text = fixture.Title, FontSize = 34, FontWeight = FontWeight.Black, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = headerSub, FontSize = 17, Foreground = TellioColors.MutedWhiteBrush },
                remBtn
            }
        };

        if (fixture.Sessions.Count > 0)
        {
            var sessStack = new StackPanel { Spacing = 4 };
            foreach (var s in fixture.Sessions)
                sessStack.Children.Add(TellioUI.ListRowButton(s.Name, trailing: $"{DayFormat.Label(s.Date)} {DayFormat.Time(s.Date)}"));
            mainStack.Children.Add(TellioUI.GlassPanel(L10n.T("Schedule"), sessStack));
        }

        mainStack.Children.Add(TellioUI.GlassPanel(L10n.T("From your TV guide"), new StackPanel { Spacing = 8, Children = { _guideStatus, _channelsPanel } }));
        mainStack.Children.Add(TellioUI.GlassPanel(L10n.T("From your addons"), new StackPanel { Spacing = 8, Children = { _addonStatus, _addonsPanel } }));

        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(mainStack, 900) });

        ChannelSearchStore.Shared.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(RenderChannels);
        AttachedToVisualTree += (_, _) => StartSearches();
        DetachedFromVisualTree += (_, _) => _cts.Cancel();
    }

    private Control BuildReminderButton()
    {
        var host = new Border { HorizontalAlignment = HorizontalAlignment.Left };
        void Refresh()
        {
            bool isSet = ReminderStore.Shared.IsSet(_fixture);
            host.Child = TellioUI.PillButton(
                isSet ? L10n.T("Reminder set") : L10n.T("Remind me"),
                Icons.Bell,
                selected: isSet,
                onClick: () => { ReminderStore.Shared.Toggle(_fixture); Refresh(); });
        }
        Refresh();
        return host;
    }

    private void StartSearches()
    {
        if (App.Settings.Xtream.IsConfigured)
            ChannelSearchStore.Shared.Start(_fixture, App.Settings, false, a => Dispatcher.UIThread.Post(a));
        else
            _guideStatus.Text = L10n.T("Add your IPTV account in Settings to search TV guide channels.");
        RenderChannels();

        var liveAddons = App.Settings.AddonsFor(AddonUse.Live);
        if (liveAddons.Count > 0)
        {
            _addonStatus.Text = L10n.T("Searching addons…");
            _ = AddonSports.SearchAsync(_fixture, liveAddons, [], (hits, remaining) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _addonHits = hits;
                    _addonStatus.Text = remaining > 0 ? L10n.Format("Searching ({0} remaining)…", remaining) : L10n.Format("{0} streams", hits.Count);
                    RenderAddons();
                });
            }, _cts.Token);
        }
        else
        {
            _addonStatus.Text = L10n.T("No enabled live sports addons.");
        }
    }

    private void RenderChannels()
    {
        if (!App.Settings.Xtream.IsConfigured) return;
        var entry = ChannelSearchStore.Shared.GetEntry(_fixture.Id);
        if (entry is null) return;

        _guideStatus.Text = entry.Searching
            ? (entry.Total > 0 ? L10n.Format("Checking channels ({0}/{1})…", entry.Checked, entry.Total) : L10n.T("Searching TV guide…"))
            : (entry.Result.Matches.Count > 0 ? L10n.Format("{0} channels matched", entry.Result.Matches.Count) : (entry.Result.Details ?? L10n.T("No matching channels found.")));

        _channelsPanel.Children.Clear();
        var list = entry.Result.Matches.Select(m => m.Channel).ToList();
        foreach (var m in entry.Result.Matches)
        {
            _channelsPanel.Children.Add(TellioUI.ListRowButton(
                m.Channel.Name,
                m.Programme.Title,
                Icons.Live,
                m.Channel.Icon,
                trailing: m.BothTeams ? "★" : null,
                onClick: () => _nav.OpenPlayer(PlaybackRequest.LiveChannel(m.Channel, list, _fixture.Competition, App.Settings))));
        }
    }

    private void RenderAddons()
    {
        _addonsPanel.Children.Clear();
        var (matches, maybe) = AddonSports.Sections(_addonHits);
        foreach (var g in matches.Concat(maybe))
        {
            bool several = g.Hits.Count > 1;
            _addonsPanel.Children.Add(TellioUI.ListRowButton(
                g.Title,
                g.Subtitle,
                Icons.Play,
                trailing: several ? L10n.T("Choose") : L10n.T("Watch"),
                onClick: () => { if (several) ChooseSource(g); else PlayAddon(g.First, g); }));
        }
    }

    /// Several addons (or one addon with several links) have this match: pick one, as on Apple TV.
    private void ChooseSource(AddonSportsGroup group)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(new TextBlock
        {
            Text = group.Title,
            FontSize = 20,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 0, 4, 8)
        });
        for (int i = 0; i < group.Hits.Count; i++)
        {
            var hit = group.Hits[i];
            stack.Children.Add(TellioUI.ListRowButton(
                hit.ChooserLabel(i + 1),
                hit.Channel,
                Icons.Play,
                onClick: () => { _nav.CloseModal(); PlayAddon(hit, group); }));
        }
        stack.Children.Add(TellioUI.PillButton(L10n.T("Cancel"), onClick: () => _nav.CloseModal()));
        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(245, 22, 26, 36)),
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(24),
            Width = 480,
            Child = new ScrollViewer { MaxHeight = 560, Content = stack }
        };
        _nav.OpenModal(TellioModals.WrapModal(_nav, card));
    }

    private void PlayAddon(AddonSportsHit hit, AddonSportsGroup group)
    {
        if (hit.Stream.PlayableUrl is not { } url) return;
        _nav.OpenPlayer(new PlaybackRequest
        {
            Url = url,
            Title = group.Title,
            Subtitle = group.Hits.Count > 1 ? hit.ChooserLabel(group.Hits.IndexOf(hit) + 1) : group.Subtitle,
            SourceName = hit.AddonName,
            IsLive = true,
            HttpHeaders = hit.Stream.RequestHeaders
        });
    }
}

public sealed class TeamsManagerView : Grid
{
    private readonly NavigationCoordinator _nav;
    private readonly StackPanel _results = new() { Spacing = 6 };
    private readonly StackPanel _followedPanel = new() { Spacing = 6 };

    public TeamsManagerView(NavigationCoordinator nav)
    {
        _nav = nav;
        var searchBox = new TextBox { Watermark = L10n.T("Search teams (e.g. Arsenal, Lakers, Portugal)…"), MaxWidth = 520 };
        searchBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = SearchAsync(searchBox.Text ?? ""); };
        var searchBtn = TellioUI.PillButton(L10n.T("Search"), Icons.Search, selected: true, onClick: () => _ = SearchAsync(searchBox.Text ?? ""));

        var content = new StackPanel
        {
            Spacing = 20,
            Margin = new Thickness(36, 28, 36, 60),
            MaxWidth = 860,
            Children =
            {
                TellioUI.BackLink(() => _nav.Pop()),
                new TextBlock { Text = L10n.T("My Teams"), FontSize = 32, FontWeight = FontWeight.Black, Foreground = Brushes.White },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { searchBox, searchBtn } },
                TellioUI.GlassPanel(L10n.T("Followed teams"), _followedPanel),
                TellioUI.GlassPanel(L10n.T("Search results"), _results)
            }
        };
        Children.Add(new ScrollViewer { Content = content });
        RenderFollowed();
    }

    private void RenderFollowed()
    {
        _followedPanel.Children.Clear();
        foreach (var t in App.Settings.Prefs.FavouriteTeams)
        {
            _followedPanel.Children.Add(TellioUI.ListRowButton(
                t.Name,
                t.LeagueName,
                logoUrl: t.Logo,
                trailing: L10n.T("Remove"),
                destructive: true,
                onClick: () =>
                {
                    App.Settings.UpdatePrefs(p => p.FavouriteTeams.RemoveAll(x => x.Id == t.Id));
                    RenderFollowed();
                }));
        }
    }

    private async Task SearchAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return;
        try
        {
            var found = await new ESPNClient().SearchTeamsAsync(query.Trim()).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                _results.Children.Clear();
                foreach (var r in found)
                {
                    bool following = App.Settings.Prefs.FavouriteTeams.Any(t => t.Id == $"{r.Sport}/{r.League}/{r.TeamID}");
                    _results.Children.Add(TellioUI.ListRowButton(
                        r.Name,
                        $"{r.Sport} · {r.League}",
                        logoUrl: r.Logo,
                        trailing: following ? L10n.T("Following") : L10n.T("Follow"),
                        selected: following,
                        onClick: () =>
                        {
                            var fav = new FavouriteTeam
                            {
                                Sport = r.Sport,
                                League = r.League,
                                LeagueName = r.League,
                                TeamID = r.TeamID,
                                Name = r.Name,
                                Logo = r.Logo,
                                Color = r.Color
                            };
                            App.Settings.UpdatePrefs(p =>
                            {
                                if (following) p.FavouriteTeams.RemoveAll(x => x.Id == fav.Id);
                                else p.FavouriteTeams.Add(fav);
                            });
                            RenderFollowed();
                            _ = SearchAsync(query);
                        }));
                }
            });
        }
        catch { }
    }
}

/// <summary>
/// A month calendar of episodes for the series in My List: each day shows what airs, and the
/// panel on the right lists the selected day with big posters.
/// </summary>
public sealed class CalendarView : Grid
{
    private sealed record Airing(TMDBItem Show, TVEpisode Episode, DateTime Day);

    private const double CellHeight = 132;

    private readonly NavigationCoordinator _nav;
    private readonly TextBlock _monthTitle;
    private readonly TextBlock _status;
    private readonly Grid _grid = new();
    private readonly StackPanel _dayPanel = new() { Spacing = 4 };
    private readonly TextBlock _dayTitle;
    private List<Airing> _airings = [];
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _selected = DateTime.Today;
    private bool _loaded;

    public CalendarView(NavigationCoordinator nav)
    {
        _nav = nav;

        _monthTitle = new TextBlock { FontSize = 30, FontWeight = FontWeight.Black, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        _status = new TextBlock { FontSize = 14, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap };
        _dayTitle = new TextBlock { FontSize = 20, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White };

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"),
            ColumnSpacing = 8,
            Children =
            {
                _monthTitle,
                TellioUI.PillButton(L10n.T("Today"), onClick: () => GoTo(DateTime.Today, select: true)).WithGridColumn(2),
                TellioUI.PillButton("", Icons.ChevronLeft, onClick: () => GoTo(_month.AddMonths(-1), select: false)).WithGridColumn(3),
                TellioUI.PillButton("", Icons.ChevronRight, onClick: () => GoTo(_month.AddMonths(1), select: false)).WithGridColumn(4),
            }
        };

        var calendarCard = new Border
        {
            Background = TellioColors.GlassBrush,
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            ClipToBounds = true,
            Child = _grid
        };

        var dayCard = new Border
        {
            Background = TellioColors.GlassBrush,
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel { Spacing = 12, Children = { _dayTitle, _dayPanel } }
        };

        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,340"),
            ColumnSpacing = 24,
            Children = { calendarCard, dayCard.WithGridColumn(1) }
        };

        Children.Add(new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 24, 32, 48),
                Spacing = 16,
                Children =
                {
                    header,
                    new TextBlock { Text = L10n.T("New episodes from series in My List"), FontSize = 15, Foreground = TellioColors.MutedWhiteBrush },
                    _status,
                    body
                }
            }
        });

        Render();
        AttachedToVisualTree += (_, _) => { if (!_loaded) _ = LoadAsync(); };
        App.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.Prefs)) _loaded = false;
        };
    }

    private void GoTo(DateTime day, bool select)
    {
        _month = new DateTime(day.Year, day.Month, 1);
        if (select) _selected = day.Date;
        else _selected = _airings.Where(a => a.Day.Year == _month.Year && a.Day.Month == _month.Month).Select(a => a.Day).DefaultIfEmpty(_month).Min();
        Render();
    }

    private async Task LoadAsync()
    {
        _loaded = true;
        var series = App.Settings.Prefs.MyList.Where(m => m.Kind == MediaType.Tv).ToList();
        if (string.IsNullOrEmpty(App.Settings.TmdbToken) || series.Count == 0)
        {
            Dispatcher.UIThread.Post(() => { _airings = []; _status.Text = L10n.T("Add series to My List to see upcoming episode air dates."); Render(); });
            return;
        }
        Dispatcher.UIThread.Post(() => _status.Text = L10n.T("Loading…"));

        // The current season of each show: the one airing next, plus the one that last aired.
        var tasks = series.Select(async show =>
        {
            var found = new List<Airing>();
            try
            {
                var details = await App.Settings.Tmdb.TvDetailsAsync(show.Id).ConfigureAwait(false);
                var seasons = new[] { details.NextEpisodeToAir?.SeasonNumber, details.LastEpisodeToAir?.SeasonNumber }
                    .OfType<int>().Where(n => n > 0).Distinct();
                foreach (var season in seasons)
                {
                    var eps = await App.Settings.Tmdb.EpisodesAsync(show.Id, season).ConfigureAwait(false);
                    foreach (var ep in eps)
                        if (DayFormat.ParseDay(ep.AirDate) is { } d)
                            found.Add(new Airing(show, ep, d.Date));
                }
            }
            catch { }
            return found;
        });
        var all = (await Task.WhenAll(tasks).ConfigureAwait(false)).SelectMany(x => x)
            .GroupBy(a => (a.Show.Id, a.Episode.SeasonNumber, a.Episode.EpisodeNumber)).Select(g => g.First())
            .OrderBy(a => a.Day).ThenBy(a => a.Show.DisplayTitle).ToList();

        Dispatcher.UIThread.Post(() =>
        {
            _airings = all;
            _status.Text = all.Count == 0 ? L10n.T("No new episodes coming up for the series in My List.") : "";
            _status.IsVisible = all.Count == 0;
            Render();
        });
    }

    private void Render()
    {
        var culture = L10n.DisplayCulture;
        _monthTitle.Text = _month.ToString("MMMM yyyy", culture);

        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        for (int c = 0; c < 7; c++) _grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));

        // Weeks start on the culture's first day (Monday in the UK).
        var firstDow = culture.DateTimeFormat.FirstDayOfWeek;
        int lead = ((int)_month.DayOfWeek - (int)firstDow + 7) % 7;
        var start = _month.AddDays(-lead);
        int weeks = (int)Math.Ceiling((lead + DateTime.DaysInMonth(_month.Year, _month.Month)) / 7.0);

        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int r = 0; r < weeks; r++) _grid.RowDefinitions.Add(new RowDefinition(CellHeight, GridUnitType.Pixel));

        for (int c = 0; c < 7; c++)
        {
            var dow = (DayOfWeek)(((int)firstDow + c) % 7);
            _grid.Children.Add(new TextBlock
            {
                Text = culture.DateTimeFormat.GetAbbreviatedDayName(dow).ToUpperInvariant(),
                FontSize = 11,
                FontWeight = FontWeight.Bold,
                LetterSpacing = 1,
                Foreground = TellioColors.MutedWhiteBrush,
                Margin = new Thickness(12, 12, 0, 8)
            }.WithGridColumn(c));
        }

        var byDay = _airings.GroupBy(a => a.Day).ToDictionary(g => g.Key, g => g.ToList());
        for (int i = 0; i < weeks * 7; i++)
        {
            var day = start.AddDays(i);
            byDay.TryGetValue(day, out var items);
            var cell = DayCell(day, items ?? []);
            Grid.SetRow(cell, 1 + i / 7);
            Grid.SetColumn(cell, i % 7);
            _grid.Children.Add(cell);
        }

        RenderDayPanel(byDay.TryGetValue(_selected, out var sel) ? sel : []);
    }

    private Control DayCell(DateTime day, List<Airing> items)
    {
        bool inMonth = day.Month == _month.Month;
        bool isToday = day == DateTime.Today;
        bool selected = day == _selected;

        var number = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(13),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = isToday ? TellioColors.AccentBrush : Brushes.Transparent,
            Child = new TextBlock
            {
                Text = day.Day.ToString(),
                FontSize = 13,
                FontWeight = isToday ? FontWeight.ExtraBold : FontWeight.SemiBold,
                Foreground = isToday ? TellioColors.InkBrush : (inMonth ? Brushes.White : TellioColors.SubtleWhiteBrush),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var stack = new StackPanel { Spacing = 4, Children = { number } };
        foreach (var a in items.Take(2))
        {
            var poster = TellioUI.AsyncImage(a.Show.PosterUrl, 92, Stretch.UniformToFill, 4);
            poster.Width = 24;
            poster.Height = 36;
            stack.Children.Add(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                ColumnSpacing = 6,
                Opacity = inMonth ? 1 : 0.5,
                Children =
                {
                    poster,
                    new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new TextBlock { Text = a.Show.DisplayTitle, FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock { Text = $"S{a.Episode.SeasonNumber} E{a.Episode.EpisodeNumber}", FontSize = 11, Foreground = TellioColors.MutedWhiteBrush }
                        }
                    }.WithGridColumn(1)
                }
            });
        }
        if (items.Count > 2)
            stack.Children.Add(new TextBlock { Text = L10n.Format("+{0} more", items.Count - 2), FontSize = 11, FontWeight = FontWeight.Bold, Foreground = TellioColors.MutedWhiteBrush });

        var body = new Border
        {
            Padding = new Thickness(8),
            BorderBrush = selected ? Brushes.White : TellioColors.GlassBorderBrush,
            BorderThickness = selected ? new Thickness(2) : new Thickness(0, 1, 1, 0),
            Background = selected ? TellioColors.SelectedBrush : Brushes.Transparent,
            Child = stack
        };
        var btn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(0),
            Content = body,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        btn.Click += (_, _) =>
        {
            _selected = day;
            if (!inMonth) _month = new DateTime(day.Year, day.Month, 1);
            Render();
        };
        btn.DoubleTapped += (_, _) => { if (items.Count == 1) _nav.Push(new DetailView(_nav, items[0].Show)); };
        btn.PointerEntered += (_, _) => { if (!selected) body.Background = TellioColors.HoverBrush; };
        btn.PointerExited += (_, _) => { if (!selected) body.Background = Brushes.Transparent; };
        return btn;
    }

    private void RenderDayPanel(List<Airing> items)
    {
        _dayTitle.Text = DayFormat.Label(new DateTimeOffset(_selected));
        _dayPanel.Children.Clear();
        if (items.Count == 0)
        {
            _dayPanel.Children.Add(new TextBlock { Text = L10n.T("Nothing airs from your list on this day."), FontSize = 14, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var a in items) _dayPanel.Children.Add(DayRow(a));
    }

    private Button DayRow(Airing a)
    {
        var poster = TellioUI.AsyncImage(a.Show.PosterUrl, 300, Stretch.UniformToFill, 10);
        poster.Width = 80;
        poster.Height = 120;

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 14,
            Children =
            {
                poster,
                new StackPanel
                {
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = a.Show.DisplayTitle, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = $"S{a.Episode.SeasonNumber} E{a.Episode.EpisodeNumber} · {a.Episode.Name ?? L10n.Format("Episode {0}", a.Episode.EpisodeNumber)}", FontSize = 13, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = a.Episode.Overview ?? "", FontSize = 12, LineHeight = 17, Foreground = TellioColors.SubtleWhiteBrush, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = !string.IsNullOrEmpty(a.Episode.Overview) }
                    }
                }.WithGridColumn(1)
            }
        };
        var body = new Border { Padding = new Thickness(8), CornerRadius = new CornerRadius(10), Child = row };
        var btn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = body,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        btn.Click += (_, _) => _nav.Push(new DetailView(_nav, a.Show));
        btn.PointerEntered += (_, _) => body.Background = TellioColors.HoverBrush;
        btn.PointerExited += (_, _) => body.Background = Brushes.Transparent;
        return btn;
    }
}

public sealed class SearchView : Grid
{
    private readonly NavigationCoordinator _nav;
    private readonly TextBox _input;
    private readonly StackPanel _results;
    private CancellationTokenSource? _searchCts;

    public SearchView(NavigationCoordinator nav)
    {
        _nav = nav;
        _input = new TextBox { Watermark = L10n.T("Search channels, movies and series"), MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Stretch };
        _results = new StackPanel { Spacing = 18 };

        _input.TextChanged += (_, _) => _ = RunSearchAsync(_input.Text ?? "");

        var main = new StackPanel
        {
            Spacing = 20,
            Margin = new Thickness(36, 28, 36, 60),
            MaxWidth = 960,
            Children =
            {
                new TextBlock { Text = L10n.T("Search"), FontSize = 34, FontWeight = FontWeight.Black, Foreground = Brushes.White },
                _input,
                _results
            }
        };
        Children.Add(new ScrollViewer { Content = main });
        AttachedToVisualTree += (_, _) => _input.Focus();
    }

    private async Task RunSearchAsync(string raw)
    {
        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var q = raw.Trim();
        if (q.Length < 2)
        {
            _results.Children.Clear();
            return;
        }

        try
        {
            await Task.Delay(250, cts.Token).ConfigureAwait(false);
            var tmdbTask = !string.IsNullOrEmpty(App.Settings.TmdbToken)
                ? App.Settings.Tmdb.SearchAsync(q, cts.Token)
                : Task.FromResult(new List<TMDBItem>());
            var liveTask = App.Settings.Xtream.IsConfigured
                ? XtreamCache.Shared.LiveStreamsAsync(App.Settings.XtreamClient, cts.Token)
                : Task.FromResult(new List<XtreamChannel>());

            await Task.WhenAll(tmdbTask, liveTask).ConfigureAwait(false);
            var tmdb = tmdbTask.Result;
            var channels = liveTask.Result.Where(c => App.Settings.IsVisible(c) && c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(20).ToList();

            Dispatcher.UIThread.Post(() =>
            {
                if (cts.IsCancellationRequested) return;
                _results.Children.Clear();

                if (channels.Count > 0)
                {
                    var chStack = new StackPanel { Spacing = 6 };
                    foreach (var ch in channels)
                    {
                        chStack.Children.Add(TellioUI.ListRowButton(ch.Name, ch.FolderName, Icons.Live, ch.Icon,
                            onClick: () => _nav.OpenPlayer(PlaybackRequest.LiveChannel(ch, channels, L10n.T("Search"), App.Settings))));
                    }
                    _results.Children.Add(TellioUI.GlassPanel(L10n.T("Live TV"), chStack));
                }

                var movies = tmdb.Where(i => i.Kind == MediaType.Movie).ToList();
                if (movies.Count > 0) _results.Children.Add(BuildMediaList(L10n.T("Movies"), movies));

                var shows = tmdb.Where(i => i.Kind == MediaType.Tv).ToList();
                if (shows.Count > 0) _results.Children.Add(BuildMediaList(L10n.T("Series"), shows));
            });
        }
        catch { }
    }

    private Control BuildMediaList(string title, List<TMDBItem> items)
    {
        var stack = new StackPanel { Spacing = 6 };
        foreach (var item in items.Take(20))
        {
            stack.Children.Add(TellioUI.ListRowButton(
                item.DisplayTitle,
                item.Year,
                logoUrl: item.PosterUrl,
                trailingIcon: Icons.ChevronRight,
                onClick: () => _nav.Push(new DetailView(_nav, item))));
        }
        return TellioUI.GlassPanel(title, stack);
    }
}
