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

namespace Tellio.App.Views;

public sealed class DetailView : Grid
{
    private readonly NavigationCoordinator _nav;
    private readonly TMDBItem _item;
    private TMDBDetails? _details;
    private int _selectedSeason = 1;
    private int? _selectedEpisode;
    private List<TVEpisode> _episodes = [];
    private readonly TextBlock _metaText;
    private readonly StackPanel _actionsPanel;
    private readonly WrapPanel _seasonsPanel;
    private readonly StackPanel _episodesPanel;
    private readonly StackPanel _leftColumn;
    private readonly StreamsPanel _streams;
    private readonly StackPanel _recsHost;

    public DetailView(NavigationCoordinator nav, TMDBItem item)
    {
        _nav = nav;
        _item = item;

        // Backdrop across the top, fading out to the right/bottom so it melts into the panel.
        var backdrop = new Grid
        {
            Height = 440,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            OpacityMask = TellioUI.FadeMask(0.5, 0.55, 0.5, 1),
            Children =
            {
                TellioUI.AsyncImage(item.BackdropUrl ?? item.PosterUrl, 1280, Stretch.UniformToFill),
                new Border
                {
                    Background = new LinearGradientBrush
                    {
                        StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                        EndPoint = new RelativePoint(0.75, 0.5, RelativeUnit.Relative),
                        GradientStops =
                        {
                            new GradientStop(Color.FromArgb(242, 18, 21, 30), 0.2),
                            new GradientStop(Color.FromArgb(0, 18, 21, 30), 1)
                        }
                    }
                }
            }
        };
        Children.Add(backdrop);

        _metaText = new TextBlock { FontSize = 14, Foreground = TellioColors.MutedWhiteBrush };
        _actionsPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        _seasonsPanel = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 };
        _episodesPanel = new StackPanel { Spacing = 4 };
        _recsHost = new StackPanel { Spacing = 12 };
        _streams = new StreamsPanel(nav);

        var header = new StackPanel
        {
            Spacing = 14,
            MaxWidth = 620,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(40, 24, 40, 0),
            Children =
            {
                TellioUI.BackLink(() => _nav.Pop()),
                new TextBlock { Text = item.DisplayTitle, FontSize = 44, FontWeight = FontWeight.Black, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, LineHeight = 48 },
                _metaText,
                new TextBlock { Text = item.Overview ?? "", FontSize = 15, LineHeight = 23, Foreground = new SolidColorBrush(Color.FromArgb(217, 255, 255, 255)), TextWrapping = TextWrapping.Wrap, MaxLines = 4, TextTrimming = TextTrimming.CharacterEllipsis },
                _actionsPanel
            }
        };

        _leftColumn = new StackPanel { Spacing = 14 };
        if (item.Kind == MediaType.Tv)
        {
            _leftColumn.Children.Add(_seasonsPanel);
            _leftColumn.Children.Add(_episodesPanel);
        }
        else
        {
            _leftColumn.Children.Add(_recsHost);
        }

        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,320"),
            ColumnSpacing = 32,
            Margin = new Thickness(40, 28, 40, 0),
            Children = { _leftColumn, _streams.WithGridColumn(1) }
        };
        _streams.VerticalAlignment = VerticalAlignment.Top;

        var page = new StackPanel { Spacing = 0, Margin = new Thickness(0, 0, 0, 48), Children = { header, body } };
        if (item.Kind == MediaType.Tv)
        {
            _recsHost.Margin = new Thickness(40, 32, 40, 0);
            page.Children.Add(_recsHost);
        }

        Children.Add(new ScrollViewer { Content = page });

        WatchHistory.Shared.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(() => { RenderActions(); RenderEpisodes(); });
        AttachedToVisualTree += (_, _) => _ = LoadAsync();
    }

    private string? ImdbId => _details?.ExternalIds?.ImdbId;
    private bool InMyList => App.Settings.Prefs.MyList.Any(x => x.Uid == _item.Uid);

    private async Task LoadAsync()
    {
        try
        {
            _details = await App.Settings.Tmdb.DetailsAsync(_item).ConfigureAwait(false);
            if (_item.Kind == MediaType.Tv)
            {
                var seasons = (_details.Seasons ?? []).Where(s => s.SeasonNumber > 0).ToList();
                if (seasons.Count > 0) _selectedSeason = seasons[0].SeasonNumber;
                if (WatchHistory.Shared.LatestEpisode(_item)?.Context is { Season: { } lastS, Episode: { } lastE }
                    && seasons.Any(s => s.SeasonNumber == lastS))
                {
                    _selectedSeason = lastS;
                    _selectedEpisode = lastE;
                }
            }
        }
        catch { }

        Dispatcher.UIThread.Post(() =>
        {
            RenderMeta();
            RenderActions();
            RenderSeasons();
            RenderRecommendations();
            if (_item.Kind == MediaType.Movie)
            {
                if (ImdbId is { } imdb) _streams.Load(StreamTarget.Movie(_item, imdb), L10n.T("Streams"), autoPlay: false);
                else _streams.ShowMessage(L10n.T("Streams"), L10n.T("No IMDb ID for this title, so addons can't find streams."));
            }
        });

        if (_item.Kind == MediaType.Tv)
            await LoadEpisodesAsync().ConfigureAwait(false);
    }

    private async Task LoadEpisodesAsync()
    {
        try
        {
            _episodes = await App.Settings.Tmdb.EpisodesAsync(_item.Id, _selectedSeason).ConfigureAwait(false);
        }
        catch { _episodes = []; }
        Dispatcher.UIThread.Post(() =>
        {
            if (_selectedEpisode is null || _episodes.All(e => e.EpisodeNumber != _selectedEpisode))
                _selectedEpisode = _episodes.FirstOrDefault()?.EpisodeNumber;
            RenderEpisodes();
            LoadSelectedEpisodeStreams(autoPlay: false);
        });
    }

    private void LoadSelectedEpisodeStreams(bool autoPlay)
    {
        var ep = _episodes.FirstOrDefault(e => e.EpisodeNumber == _selectedEpisode);
        if (ep is null)
        {
            _streams.ShowMessage(L10n.T("Streams"), L10n.T("Pick an episode to see its streams."));
            return;
        }
        if (ImdbId is not { } imdb)
        {
            _streams.ShowMessage(L10n.T("Streams"), L10n.T("No IMDb ID for this title, so addons can't find streams."));
            return;
        }
        _streams.Load(
            StreamTarget.Episode(_item, imdb, ep.SeasonNumber, ep.EpisodeNumber, ep.Name, ep.Overview),
            $"{L10n.T("Streams")} · S{ep.SeasonNumber} E{ep.EpisodeNumber}",
            autoPlay);
    }

    private void RenderMeta()
    {
        var parts = new List<string>();
        if (_item.Year is { } y) parts.Add(y);
        parts.AddRange((_details?.Genres ?? []).Take(2).Select(g => g.Name));
        if (_item.Kind == MediaType.Tv && _details?.NumberOfSeasons is { } n and > 0)
            parts.Add(n == 1 ? L10n.T("1 season") : L10n.Format("{0} seasons", n));
        if (_item.Kind == MediaType.Movie && _details?.Runtime is { } rt and > 0) parts.Add($"{rt} min");
        if (_item.Rating is { } r) parts.Add($"★ {r}");
        _metaText.Text = string.Join(" · ", parts);
    }

    private void RenderActions()
    {
        _actionsPanel.Children.Clear();

        if (_item.Kind == MediaType.Movie)
        {
            var resume = WatchHistory.Shared.GetEntry(_item, null, null);
            string playLabel = resume is { IsResumable: true } ? L10n.T("Resume") + (resume.TimeLeftLabel is { } tl ? $" · {tl}" : "") : L10n.T("Play");
            var playBtn = TellioUI.PillButton(playLabel, Icons.Play, selected: true, onClick: () =>
            {
                if (!_streams.PlayFirst() && ImdbId is { } imdb)
                    _nav.Push(new StreamListView(_nav, StreamTarget.Movie(_item, imdb)));
            });
            playBtn.IsEnabled = !string.IsNullOrEmpty(ImdbId);
            _actionsPanel.Children.Add(playBtn);
        }
        else if (WatchHistory.Shared.LatestEpisode(_item) is { Context: { Season: { } s, Episode: { } e } } latest)
        {
            string label = latest.IsResumable
                ? L10n.Format("Resume S{0} E{1}", s, e) + (latest.TimeLeftLabel is { } tl ? $" · {tl}" : "")
                : L10n.Format("Play S{0} E{1}", s, e);
            _actionsPanel.Children.Add(TellioUI.PillButton(label, Icons.Play, selected: true, onClick: () =>
            {
                if (_selectedSeason != s)
                {
                    _selectedSeason = s;
                    _selectedEpisode = e;
                    RenderSeasons();
                    _ = LoadEpisodesAsync();
                    return;
                }
                _selectedEpisode = e;
                RenderEpisodes();
                if (!_streams.PlayFirst()) LoadSelectedEpisodeStreams(autoPlay: true);
            }));
        }

        _actionsPanel.Children.Add(TellioUI.PillButton(
            InMyList ? L10n.T("In My List") : L10n.T("My List"),
            InMyList ? Icons.Check : Icons.Plus,
            onClick: () =>
            {
                bool add = !InMyList;
                App.Settings.UpdatePrefs(p =>
                {
                    if (add) p.MyList.Add(_item);
                    else p.MyList.RemoveAll(x => x.Uid == _item.Uid);
                });
                TraktSync.Shared.WatchlistChanged(_item, add);
                RenderActions();
            }));

        bool watched = WatchHistory.Shared.IsWatched(_item);
        _actionsPanel.Children.Add(TellioUI.PillButton(
            watched ? L10n.T("Watched") : L10n.T("Mark watched"),
            Icons.Check,
            onClick: () =>
            {
                if (_item.Kind == MediaType.Tv) WatchHistory.Shared.SetSeriesWatched(!watched, _item);
                else if (ImdbId is { } imdb) WatchHistory.Shared.SetWatched(!watched, new WatchContext { Item = _item, ImdbID = imdb });
            }));
    }

    private void RenderSeasons()
    {
        _seasonsPanel.Children.Clear();
        var seasons = (_details?.Seasons ?? []).Where(s => s.SeasonNumber > 0).ToList();
        foreach (var s in seasons)
        {
            var num = s.SeasonNumber;
            _seasonsPanel.Children.Add(TellioUI.PillButton(
                L10n.Format("Season {0}", num),
                selected: num == _selectedSeason,
                onClick: () =>
                {
                    if (_selectedSeason == num) return;
                    _selectedSeason = num;
                    _selectedEpisode = null;
                    RenderSeasons();
                    _ = LoadEpisodesAsync();
                }));
        }
    }

    private void RenderEpisodes()
    {
        _episodesPanel.Children.Clear();
        foreach (var ep in _episodes)
        {
            bool selected = ep.EpisodeNumber == _selectedEpisode;
            bool watched = WatchHistory.Shared.IsWatched(_item, ep.SeasonNumber, ep.EpisodeNumber);

            var thumb = new Grid { Width = 176, Height = 99 };
            thumb.Children.Add(TellioUI.AsyncImage(ep.StillUrl ?? _item.BackdropUrl, 400, Stretch.UniformToFill, 10));
            if (watched)
            {
                var tick = TellioUI.WatchedTick(22);
                tick.HorizontalAlignment = HorizontalAlignment.Right;
                tick.VerticalAlignment = VerticalAlignment.Top;
                tick.Margin = new Thickness(6);
                thumb.Children.Add(tick);
            }
            if (WatchHistory.Shared.GetEntry(_item, ep.SeasonNumber, ep.EpisodeNumber) is { IsResumable: true } progress)
            {
                var strip = TellioUI.ProgressStrip(progress.Fraction, 3);
                strip.VerticalAlignment = VerticalAlignment.Bottom;
                strip.Margin = new Thickness(8, 0, 8, 7);
                thumb.Children.Add(strip);
            }

            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                ColumnSpacing = 14,
                Children =
                {
                    thumb,
                    new StackPanel
                    {
                        Spacing = 4,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new TextBlock { Text = $"{ep.EpisodeNumber}. {ep.Name ?? L10n.Format("Episode {0}", ep.EpisodeNumber)}", FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock { Text = ep.Overview ?? "", FontSize = 13, LineHeight = 19, Foreground = TellioColors.MutedWhiteBrush, MaxLines = 2, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis }
                        }
                    }.WithGridColumn(1),
                    new TextBlock { Text = ep.Runtime is { } rt and > 0 ? $"{rt} min" : "", FontSize = 13, Foreground = TellioColors.MutedWhiteBrush, VerticalAlignment = VerticalAlignment.Center, MinWidth = 52, TextAlignment = TextAlignment.Right }.WithGridColumn(2)
                }
            };
            var body = new Border { Padding = new Thickness(10), CornerRadius = new CornerRadius(12), Background = selected ? TellioColors.SelectedBrush : Brushes.Transparent, Child = row };
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = body,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
            };
            btn.PointerEntered += (_, _) => { if (!selected) body.Background = TellioColors.HoverBrush; };
            btn.PointerExited += (_, _) => { if (!selected) body.Background = Brushes.Transparent; };
            btn.Click += (_, _) =>
            {
                _selectedEpisode = ep.EpisodeNumber;
                RenderEpisodes();
                LoadSelectedEpisodeStreams(autoPlay: App.Settings.Prefs.AutoPlayFirstStream);
            };
            btn.DoubleTapped += (_, _) => _streams.PlayFirst();

            var markItem = new MenuItem { Header = watched ? L10n.T("Mark unwatched") : L10n.T("Mark watched") };
            markItem.Click += (_, _) =>
            {
                if (ImdbId is not { } imdb) return;
                WatchHistory.Shared.SetWatched(!watched, new WatchContext
                {
                    Item = _item,
                    ImdbID = imdb,
                    Season = ep.SeasonNumber,
                    Episode = ep.EpisodeNumber,
                    EpisodeName = ep.Name
                });
            };
            btn.ContextMenu = new ContextMenu { Items = { markItem } };
            _episodesPanel.Children.Add(btn);
        }
    }

    private void RenderRecommendations()
    {
        _recsHost.Children.Clear();
        var recs = (_details?.Recommendations?.Results ?? [])
            .Select(r => string.IsNullOrEmpty(r.MediaType) ? r with { MediaType = _item.KindWire } : r)
            .ToList();
        if (recs.Count == 0) return;

        _recsHost.Children.Add(new TextBlock { Text = L10n.T("More Like This"), FontSize = 20, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Margin = new Thickness(0, 4, 0, 8) };
        foreach (var r in recs)
        {
            var inner = new Grid { Width = 140, Height = 210 };
            inner.Children.Add(TellioUI.AsyncImage(r.PosterUrl, 342));
            var btn = TellioUI.FocusCard(inner, 12, onClick: () => _nav.Push(new DetailView(_nav, r)));
            row.Children.Add(new StackPanel
            {
                Width = 140,
                Spacing = 6,
                Children =
                {
                    btn,
                    new TextBlock { Text = r.DisplayTitle, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis }
                }
            });
        }
        _recsHost.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = row
        });
    }
}

/// <summary>Finds streams for a title across the enabled addons, and plays one.</summary>
public static class StreamFinder
{
    public static async Task<(List<FoundStream> Found, string Status)> FindAsync(StreamTarget target, CancellationToken ct = default)
    {
        var use = target.Type == "movie" ? AddonUse.Movies : AddonUse.Series;
        var addons = App.Settings.AddonsFor(use);
        if (addons.Count == 0)
            return ([], L10n.T("No enabled addons for this media type. Add one in Settings → Connections."));

        var prefs = App.Settings.Prefs;
        var tasks = addons.Select(async addon =>
        {
            if (ParentalLock.Shared.IsLocked(addon, prefs)) return new List<FoundStream>();
            if (!Uri.TryCreate(addon.ManifestURL, UriKind.Absolute, out var uri)) return new List<FoundStream>();
            try
            {
                var streams = await new StremioAddonClient(uri).StreamsAsync(target.Type, target.Id).ConfigureAwait(false);
                return streams
                    .Where(s => s.PlayableUrl is not null && s.Resolution <= prefs.MaxResolution.MaxLines())
                    .Select(s => new FoundStream(addon.Name, s))
                    .ToList();
            }
            catch { return new List<FoundStream>(); }
        });

        var chunks = await Task.WhenAll(tasks).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var found = chunks.SelectMany(c => c).ToList();
        if (prefs.StreamSort == StreamSort.Quality)
            found = found.OrderByDescending(f => f.Stream.Resolution).ToList();

        return (found, found.Count == 0 ? L10n.T("No playable direct streams found.") : L10n.Format("{0} streams found", found.Count));
    }

    public static void Play(NavigationCoordinator nav, StreamTarget target, FoundStream item)
    {
        if (item.Stream.PlayableUrl is not { } url) return;
        nav.OpenPlayer(new PlaybackRequest
        {
            Url = url,
            Title = target.Title,
            Subtitle = target.Subtitle,
            Overview = target.Overview,
            ArtworkUrl = target.PosterUrl,
            SourceName = item.AddonName,
            IsLive = false,
            HttpHeaders = item.Stream.RequestHeaders,
            Watch = target.Watch
        });
    }

    /// <summary>One stream as a compact row: quality on the left, addon on the right; right-click copies the link.</summary>
    public static Button Row(NavigationCoordinator nav, StreamTarget target, FoundStream item, bool compact)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        grid.Children.Add(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = item.Stream.Headline, FontSize = compact ? 13 : 15, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = item.Stream.Detail, FontSize = 12, Foreground = TellioColors.MutedWhiteBrush, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = compact ? 1 : 2, TextWrapping = compact ? TextWrapping.NoWrap : TextWrapping.Wrap }
            }
        });
        grid.Children.Add(new TextBlock { Text = item.AddonName, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = TellioColors.MutedWhiteBrush, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 110, TextTrimming = TextTrimming.CharacterEllipsis }.WithGridColumn(1));

        var body = new Border { Padding = new Thickness(12, 9), CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)), Child = grid };
        var btn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = body,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        btn.Click += (_, _) => Play(nav, target, item);
        btn.PointerEntered += (_, _) => body.Background = TellioColors.GlassStrongBrush;
        btn.PointerExited += (_, _) => body.Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));

        var copy = new MenuItem { Header = L10n.T("Copy stream link") };
        copy.Click += async (_, _) =>
        {
            if (item.Stream.PlayableUrl is { } url && TopLevel.GetTopLevel(btn)?.Clipboard is { } cb)
                await cb.SetTextAsync(url.ToString());
        };
        btn.ContextMenu = new ContextMenu { Items = { copy } };
        return btn;
    }
}

/// <summary>The streams card beside the episode list: loads for one title/episode at a time.</summary>
public sealed class StreamsPanel : Border
{
    private readonly NavigationCoordinator _nav;
    private readonly TextBlock _title;
    private readonly TextBlock _status;
    private readonly StackPanel _rows = new() { Spacing = 6 };
    private CancellationTokenSource? _cts;
    private StreamTarget? _target;
    private List<FoundStream> _found = [];

    public StreamsPanel(NavigationCoordinator nav)
    {
        _nav = nav;
        Background = TellioColors.GlassBrush;
        BorderBrush = TellioColors.GlassBorderBrush;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(16);
        _title = TellioUI.SectionLabel(L10n.T("Streams"));
        _status = new TextBlock { FontSize = 12, LineHeight = 17, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap };
        Child = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                _title,
                _rows,
                _status
            }
        };
        ShowMessage(L10n.T("Streams"), L10n.T("Loading…"));
    }

    public void ShowMessage(string title, string message)
    {
        _cts?.Cancel();
        _target = null;
        _found = [];
        _title.Text = title.ToUpperInvariant();
        _rows.Children.Clear();
        _status.Text = message;
    }

    public void Load(StreamTarget target, string title, bool autoPlay)
    {
        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        _target = target;
        _found = [];
        _title.Text = title.ToUpperInvariant();
        _rows.Children.Clear();
        _status.Text = L10n.T("Searching addons…");

        _ = Task.Run(async () =>
        {
            try
            {
                var (found, status) = await StreamFinder.FindAsync(target, cts.Token).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    if (cts.IsCancellationRequested) return;
                    _found = found;
                    _rows.Children.Clear();
                    foreach (var f in found.Take(12))
                        _rows.Children.Add(StreamFinder.Row(_nav, target, f, compact: true));
                    _status.Text = found.Count == 0
                        ? status
                        : (found.Count > 12 ? L10n.Format("{0} streams found", found.Count) + " · " : "") + L10n.T("Right-click a stream to copy its link.");
                    if (autoPlay && found.Count > 0) StreamFinder.Play(_nav, target, found[0]);
                });
            }
            catch (OperationCanceledException) { }
        });
    }

    /// <summary>Plays the top stream if one has loaded; false when there's nothing to play yet.</summary>
    public bool PlayFirst()
    {
        if (_target is null || _found.Count == 0) return false;
        StreamFinder.Play(_nav, _target, _found[0]);
        return true;
    }
}

public sealed class StreamListView : Grid
{
    private readonly NavigationCoordinator _nav;
    private readonly StreamTarget _target;
    private readonly StackPanel _listStack;
    private readonly TextBlock _statusText;
    private bool _didAutoPlay;

    public StreamListView(NavigationCoordinator nav, StreamTarget target)
    {
        _nav = nav;
        _target = target;

        if (!string.IsNullOrEmpty(target.BackdropUrl))
        {
            Children.Add(new Grid
            {
                Height = 360,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
                Opacity = 0.45,
                OpacityMask = TellioUI.FadeMask(0.5, 0.3, 0.5, 1),
                Children = { TellioUI.AsyncImage(target.BackdropUrl, 1280) }
            });
        }

        _statusText = new TextBlock { FontSize = 14, Foreground = TellioColors.MutedWhiteBrush };
        _listStack = new StackPanel { Spacing = 6, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };

        var header = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                TellioUI.BackLink(() => _nav.Pop()),
                TellioUI.SectionLabel(target.Kicker ?? ""),
                new TextBlock { Text = target.Title, FontSize = 34, FontWeight = FontWeight.Black, Foreground = Brushes.White },
                new TextBlock { Text = target.Detail ?? "", FontSize = 15, Foreground = TellioColors.MutedWhiteBrush },
                _statusText
            }
        };

        Children.Add(new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(40, 24, 40, 60),
                Spacing = 20,
                Children = { header, _listStack }
            }
        });

        AttachedToVisualTree += (_, _) => _ = LoadStreamsAsync();
    }

    private async Task LoadStreamsAsync()
    {
        Dispatcher.UIThread.Post(() => _statusText.Text = L10n.T("Searching addons…"));
        var (found, status) = await StreamFinder.FindAsync(_target).ConfigureAwait(false);

        Dispatcher.UIThread.Post(() =>
        {
            _listStack.Children.Clear();
            _statusText.Text = status;
            foreach (var item in found)
                _listStack.Children.Add(StreamFinder.Row(_nav, _target, item, compact: false));

            if (App.Settings.Prefs.AutoPlayFirstStream && !_didAutoPlay && found.Count > 0)
            {
                _didAutoPlay = true;
                StreamFinder.Play(_nav, _target, found[0]);
            }
        });
    }
}

public sealed class ProviderSeriesDetailView : Grid
{
    public ProviderSeriesDetailView(NavigationCoordinator nav, XtreamSeries series)
    {
        var list = new StackPanel { Spacing = 8, MaxWidth = 860 };
        Children.Add(new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(40, 32),
                Spacing = 18,
                Children =
                {
                    TellioUI.BackLink(() => nav.Pop()),
                    new TextBlock { Text = series.Name, FontSize = 34, FontWeight = FontWeight.Black, Foreground = Brushes.White },
                    new TextBlock { Text = series.Plot ?? "", FontSize = 15, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap, MaxWidth = 760 },
                    list
                }
            }
        });

        AttachedToVisualTree += async (_, _) =>
        {
            try
            {
                var client = App.Settings.XtreamClient;
                var eps = await client.SeriesEpisodesAsync(series.Id).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    foreach (var ep in eps)
                    {
                        list.Children.Add(TellioUI.ListRowButton(
                            $"S{ep.Season}E{ep.Number} · {ep.Title}",
                            ep.Plot,
                            Icons.Play,
                            onClick: () =>
                            {
                                if (client.EpisodeUrl(ep) is { } url)
                                    nav.OpenPlayer(new PlaybackRequest
                                    {
                                        Url = url,
                                        Title = series.Name,
                                        Subtitle = $"S{ep.Season}E{ep.Number} · {ep.Title}",
                                        Overview = ep.Plot,
                                        HttpHeaders = client.RequestHeaders
                                    });
                            }));
                    }
                });
            }
            catch { }
        };
    }
}
