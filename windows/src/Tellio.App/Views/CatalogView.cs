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

public sealed class CatalogView : Grid
{
    public enum Mode { Home, Movies, Series }

    private readonly NavigationCoordinator _nav;
    private readonly Mode _mode;
    private readonly Border _heroImageHost;
    private readonly TextBlock _heroKicker;
    private readonly TextBlock _heroTitle;
    private readonly TextBlock _heroMeta;
    private readonly StackPanel _heroActions;
    private readonly TextBlock _heroOverview;
    private readonly StackPanel _shelvesStack;
    private string? _activeHeroKey;
    private string? _lastLoadedToken;
    private readonly Dictionary<string, List<TMDBItem>> _sectionCache = new();
    private List<XtreamChannel> _channels = [];
    private List<Fixture> _teamFixtures = [];
    private List<XtreamVOD> _providerMovies = [];
    private List<XtreamSeries> _providerSeries = [];

    private static readonly (string Name, int Id)[] MovieGenres =
    [
        ("Action", 28), ("Comedy", 35), ("Thriller", 53), ("Horror", 27),
        ("Science Fiction", 878), ("Drama", 18), ("Animation", 16), ("Family", 10751),
        ("Crime", 80), ("Romance", 10749), ("Documentary", 99)
    ];

    private static readonly (string Name, int Id)[] SeriesGenres =
    [
        ("Drama", 18), ("Comedy", 35), ("Crime", 80), ("Action & Adventure", 10759),
        ("Sci-Fi & Fantasy", 10765), ("Mystery", 9648), ("Animation", 16),
        ("Documentary", 99), ("Reality", 10764)
    ];

    public CatalogView(NavigationCoordinator nav, Mode mode)
    {
        _nav = nav;
        _mode = mode;

        _heroImageHost = new Border { ClipToBounds = true, IsHitTestVisible = false };

        var leftGrad = new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.7, 0.5, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(178, 0, 0, 0), 0),
                    new GradientStop(Color.FromArgb(90, 0, 0, 0), 0.55),
                    new GradientStop(Colors.Transparent, 1)
                }
            }
        };
        var bottomGrad = new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0.45, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(110, 0, 0, 0), 1) }
            }
        };

        _heroKicker = new TextBlock { FontSize = 12, FontWeight = FontWeight.ExtraBold, LetterSpacing = 1.5, Foreground = new SolidColorBrush(Color.FromArgb(204, 255, 255, 255)) };
        _heroTitle = new TextBlock { FontSize = 44, FontWeight = FontWeight.Black, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, TextWrapping = TextWrapping.Wrap, LineHeight = 46 };
        _heroMeta = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(204, 255, 255, 255)) };
        _heroOverview = new TextBlock
        {
            FontSize = 15,
            LineHeight = 22,
            Foreground = new SolidColorBrush(Color.FromArgb(217, 255, 255, 255)),
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        _heroActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 6, 0, 0) };

        var heroCard = new Border
        {
            Height = 340,
            Margin = new Thickness(32, 24, 32, 0),
            CornerRadius = new CornerRadius(16),
            ClipToBounds = true,
            Background = TellioColors.GlassBrush,
            Child = new Grid
            {
                Children =
                {
                    _heroImageHost,
                    leftGrad,
                    bottomGrad,
                    new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(32, 24, 32, 30),
                        Spacing = 8,
                        Children = { _heroKicker, _heroTitle, _heroMeta, _heroOverview, _heroActions }
                    }
                }
            }
        };

        _shelvesStack = new StackPanel { Spacing = 26, Margin = new Thickness(0, 24, 0, 48) };
        Children.Add(new ScrollViewer
        {
            Content = new StackPanel { Children = { heroCard, _shelvesStack } },
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        });

        WatchHistory.Shared.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(RebuildShelves);
        App.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.TmdbToken) or nameof(AppSettings.Prefs) or nameof(AppSettings.Xtream))
                Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        };
        LiveScores.Shared.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(RebuildShelves);

        AttachedToVisualTree += (_, _) => _ = RefreshAsync();
    }

    private void SetHero(string key, string kicker, string title, IEnumerable<string> chips, string overview, string? imageUrl,
        (string Label, string Icon, Action Run)? primary = null, TMDBItem? listItem = null)
    {
        if (_activeHeroKey == key) return;
        _activeHeroKey = key;
        _heroKicker.Text = kicker;
        _heroTitle.Text = title;
        _heroMeta.Text = string.Join(" · ", chips);
        _heroMeta.IsVisible = !string.IsNullOrEmpty(_heroMeta.Text);
        _heroOverview.Text = overview;
        _heroOverview.IsVisible = !string.IsNullOrEmpty(overview);
        _heroImageHost.Child = string.IsNullOrEmpty(imageUrl)
            ? new Border { Background = TellioColors.GlassBrush }
            : TellioUI.AsyncImage(imageUrl, 1280, Stretch.UniformToFill);

        _heroActions.Children.Clear();
        if (primary is { } p)
            _heroActions.Children.Add(TellioUI.PillButton(p.Label, p.Icon, selected: true, onClick: p.Run));
        if (listItem is not null)
        {
            bool inList = App.Settings.Prefs.MyList.Any(x => x.Uid == listItem.Uid);
            _heroActions.Children.Add(TellioUI.PillButton(inList ? L10n.T("In My List") : L10n.T("My List"), inList ? Icons.Check : Icons.Plus, onClick: () =>
            {
                App.Settings.UpdatePrefs(pr =>
                {
                    if (inList) pr.MyList.RemoveAll(x => x.Uid == listItem.Uid);
                    else pr.MyList.Add(listItem);
                });
                TraktSync.Shared.WatchlistChanged(listItem, !inList);
                _activeHeroKey = null;
                SetHero(key, kicker, title, chips, overview, imageUrl, primary, listItem);
            }));
            _heroActions.Children.Add(TellioUI.PillButton(L10n.T("Details"), Icons.Info, onClick: () => _nav.Push(new DetailView(_nav, listItem))));
        }
        _heroActions.IsVisible = _heroActions.Children.Count > 0;
    }

    /// <summary>Hero Play: movies go straight to their streams, series to their page to pick an episode.</summary>
    private async void PlayFromHero(TMDBItem item)
    {
        if (item.Kind == MediaType.Tv)
        {
            _nav.Push(new DetailView(_nav, item));
            return;
        }
        try
        {
            var details = await App.Settings.Tmdb.DetailsAsync(item);
            if (details.ExternalIds?.ImdbId is { } imdb)
            {
                _nav.Push(new StreamListView(_nav, StreamTarget.Movie(item, imdb)));
                return;
            }
        }
        catch { }
        _nav.Push(new DetailView(_nav, item));
    }

    public async Task RefreshAsync()
    {
        var token = App.Settings.TmdbToken;
        if (string.IsNullOrEmpty(token))
        {
            _shelvesStack.Children.Clear();
            _shelvesStack.Children.Add(new Border
            {
                Margin = new Thickness(32),
                Child = TellioUI.GlassPanel(L10n.T("Add a TMDB token"), new StackPanel
                {
                    Spacing = 12,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = L10n.T("Open Settings → Connections and paste your TMDB API Read Access Token."),
                            FontSize = 15,
                            Foreground = TellioColors.MutedWhiteBrush,
                            TextWrapping = TextWrapping.Wrap
                        },
                        TellioUI.PillButton(L10n.T("Settings"), Icons.Settings, selected: true, onClick: () => _nav.SelectTab(AppTab.Settings))
                    }
                })
            });
            return;
        }

        if (_lastLoadedToken != token)
        {
            _sectionCache.Clear();
            _lastLoadedToken = token;
        }

        RebuildShelves();

        var tmdb = App.Settings.Tmdb;
        var fetchList = new List<(string Id, Func<Task<List<TMDBItem>>> Fetch)>();

        if (_mode == Mode.Home)
        {
            foreach (var row in App.Settings.VisibleHomeRows)
            {
                switch (row)
                {
                    case HomeRow.Trending: fetchList.Add((row.Title(), () => tmdb.TrendingAllAsync())); break;
                    case HomeRow.PopularMovies: fetchList.Add((row.Title(), () => tmdb.PopularAsync(MediaType.Movie))); break;
                    case HomeRow.PopularSeries: fetchList.Add((row.Title(), () => tmdb.PopularAsync(MediaType.Tv))); break;
                    case HomeRow.Cinemas: fetchList.Add((row.Title(), () => tmdb.ListAsync("movie/now_playing", MediaType.Movie))); break;
                    case HomeRow.AiringToday: fetchList.Add((row.Title(), () => tmdb.ListAsync("tv/airing_today", MediaType.Tv))); break;
                    case HomeRow.TopRated: fetchList.Add((row.Title(), () => tmdb.ListAsync("movie/top_rated", MediaType.Movie))); break;
                }
            }
        }
        else if (_mode == Mode.Movies)
        {
            fetchList.Add((L10n.T("Trending Movies"), () => tmdb.TrendingAsync(MediaType.Movie)));
            fetchList.Add((L10n.T("Popular"), () => tmdb.PopularAsync(MediaType.Movie)));
            fetchList.Add((L10n.T("Children"), () => tmdb.ChildrenAsync(MediaType.Movie)));
            fetchList.Add((L10n.T("Now Playing"), () => tmdb.ListAsync("movie/now_playing", MediaType.Movie)));
            fetchList.Add((L10n.T("Upcoming"), () => tmdb.ListAsync("movie/upcoming", MediaType.Movie)));
            fetchList.Add((L10n.T("Top Rated"), () => tmdb.ListAsync("movie/top_rated", MediaType.Movie)));
            foreach (var (name, id) in MovieGenres)
                fetchList.Add((L10n.T(name), () => tmdb.DiscoverAsync(MediaType.Movie, id)));
        }
        else
        {
            fetchList.Add((L10n.T("Trending Series"), () => tmdb.TrendingAsync(MediaType.Tv)));
            fetchList.Add((L10n.T("Popular"), () => tmdb.PopularAsync(MediaType.Tv)));
            fetchList.Add((L10n.T("Children"), () => tmdb.ChildrenAsync(MediaType.Tv)));
            fetchList.Add((L10n.T("Airing Today"), () => tmdb.ListAsync("tv/airing_today", MediaType.Tv)));
            fetchList.Add((L10n.T("On The Air"), () => tmdb.ListAsync("tv/on_the_air", MediaType.Tv)));
            fetchList.Add((L10n.T("Top Rated"), () => tmdb.ListAsync("tv/top_rated", MediaType.Tv)));
            foreach (var (name, id) in SeriesGenres)
                fetchList.Add((L10n.T(name), () => tmdb.DiscoverAsync(MediaType.Tv, id)));
        }

        // Fetch TMDB shelves + Home extras concurrently
        var tasks = fetchList.Select(async item =>
        {
            if (_sectionCache.ContainsKey(item.Id)) return;
            try
            {
                var list = await item.Fetch().ConfigureAwait(false);
                lock (_sectionCache) _sectionCache[item.Id] = list;
            }
            catch { }
        }).ToList();

        if (_mode == Mode.Home && App.Settings.Xtream.IsConfigured)
        {
            tasks.Add(Task.Run(async () =>
            {
                try { _channels = await XtreamCache.Shared.LiveStreamsAsync(App.Settings.XtreamClient).ConfigureAwait(false); }
                catch { }
            }));
        }

        if (_mode == Mode.Home && App.Settings.Prefs.FavouriteTeams.Count > 0)
        {
            tasks.Add(Task.Run(async () =>
            {
                try { _teamFixtures = await SportsLoader.UpcomingAsync(App.Settings.Prefs.FavouriteTeams, App.Settings.Prefs.SportsDaysAhead).ConfigureAwait(false); }
                catch { }
            }));
        }

        if (_mode == Mode.Movies && App.Settings.Prefs.ShowProviderMovies && App.Settings.Xtream.IsConfigured)
        {
            tasks.Add(Task.Run(async () =>
            {
                try { _providerMovies = await XtreamCache.Shared.RecentMoviesAsync(App.Settings.XtreamClient).ConfigureAwait(false); }
                catch { }
            }));
        }

        if (_mode == Mode.Series && App.Settings.Prefs.ShowProviderSeries && App.Settings.Xtream.IsConfigured)
        {
            tasks.Add(Task.Run(async () =>
            {
                try { _providerSeries = await XtreamCache.Shared.RecentSeriesAsync(App.Settings.XtreamClient).ConfigureAwait(false); }
                catch { }
            }));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        Dispatcher.UIThread.Post(RebuildShelves);
    }

    private void RebuildShelves()
    {
        if (string.IsNullOrEmpty(App.Settings.TmdbToken)) return;
        _shelvesStack.Children.Clear();
        var prefs = App.Settings.Prefs;

        if (_mode == Mode.Home)
        {
            // Continue Watching
            var resumable = WatchHistory.Shared.LatestPerTitle.Where(e => e.IsResumable).Take(12).ToList();
            if (resumable.Count > 0)
            {
                _shelvesStack.Children.Add(BuildContinueWatchingRow(resumable));
            }

            foreach (var row in App.Settings.VisibleHomeRows)
            {
                switch (row)
                {
                    case HomeRow.MyList when prefs.MyList.Count > 0:
                        _shelvesStack.Children.Add(BuildTmdbRow(row.Title(), prefs.MyList.AsEnumerable().Reverse().ToList(), landscape: false, ranked: false));
                        break;
                    case HomeRow.Channels when prefs.FavouriteChannelIDs.Count > 0 && _channels.Count > 0:
                        var favs = _channels.Where(c => prefs.FavouriteChannelIDs.Contains(c.Id) && App.Settings.IsVisible(c)).ToList();
                        if (favs.Count > 0) _shelvesStack.Children.Add(BuildChannelsRow(row.Title(), favs));
                        break;
                    case HomeRow.Teams when _teamFixtures.Count > 0:
                        _shelvesStack.Children.Add(BuildFixturesRow(row.Title(), _teamFixtures.Take(12).ToList()));
                        break;
                    default:
                        if (_sectionCache.TryGetValue(row.Title(), out var items) && items.Count > 0)
                        {
                            bool landscape = row is HomeRow.Trending or HomeRow.Cinemas;
                            _shelvesStack.Children.Add(BuildTmdbRow(row.Title(), items, landscape, ranked: false));
                        }
                        break;
                }
            }
        }
        else if (_mode == Mode.Movies)
        {
            if (prefs.ShowProviderMovies && _providerMovies.Count > 0)
                _shelvesStack.Children.Add(BuildProviderMoviesRow());

            TryAddTmdbRow(L10n.T("Trending Movies"), false, true);
            TryAddTmdbRow(L10n.T("Popular"), false, false);
            TryAddTmdbRow(L10n.T("Children"), false, false);
            TryAddTmdbRow(L10n.T("Now Playing"), true, false);
            TryAddTmdbRow(L10n.T("Upcoming"), false, false);
            TryAddTmdbRow(L10n.T("Top Rated"), false, false);
            foreach (var (name, _) in MovieGenres) TryAddTmdbRow(L10n.T(name), false, false);
        }
        else
        {
            if (prefs.ShowProviderSeries && _providerSeries.Count > 0)
                _shelvesStack.Children.Add(BuildProviderSeriesRow());

            TryAddTmdbRow(L10n.T("Trending Series"), false, true);
            TryAddTmdbRow(L10n.T("Popular"), false, false);
            TryAddTmdbRow(L10n.T("Children"), false, false);
            TryAddTmdbRow(L10n.T("Airing Today"), true, false);
            TryAddTmdbRow(L10n.T("On The Air"), false, false);
            TryAddTmdbRow(L10n.T("Top Rated"), false, false);
            foreach (var (name, _) in SeriesGenres) TryAddTmdbRow(L10n.T(name), false, false);
        }
    }

    private void TryAddTmdbRow(string title, bool landscape, bool ranked)
    {
        if (_sectionCache.TryGetValue(title, out var items) && items.Count > 0)
            _shelvesStack.Children.Add(BuildTmdbRow(title, items, landscape, ranked));
    }

    private Control BuildTmdbRow(string title, IReadOnlyList<TMDBItem> items, bool landscape, bool ranked)
    {
        var cards = new List<Control>();
        int limit = ranked ? Math.Min(items.Count, 10) : items.Count;
        for (int i = 0; i < limit; i++)
        {
            var item = items[i];
            int rank = i + 1;
            if (_activeHeroKey is null) SetHeroForItem(item, title);

            double w = landscape ? 270 : 168;
            double h = landscape ? 152 : 252;
            var imgUrl = landscape ? item.BackdropUrl ?? item.PosterUrl : item.PosterUrl ?? item.BackdropUrl;

            var cardInner = new Grid { Width = w, Height = h };
            cardInner.Children.Add(TellioUI.AsyncImage(imgUrl, landscape ? 500 : 342));

            if (WatchHistory.Shared.IsWatched(item))
            {
                var tick = TellioUI.WatchedTick(26);
                tick.HorizontalAlignment = HorizontalAlignment.Right;
                tick.VerticalAlignment = VerticalAlignment.Top;
                tick.Margin = new Thickness(8);
                cardInner.Children.Add(tick);
            }

            if (ranked)
            {
                cardInner.Children.Add(new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(8),
                    Background = new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(8, 2),
                    Child = new TextBlock { Text = $"#{rank}", FontSize = 18, FontWeight = FontWeight.Black, Foreground = Brushes.White }
                });
            }

            var cardBtn = TellioUI.FocusCard(cardInner, 12,
                onClick: () => _nav.Push(new DetailView(_nav, item)),
                onFocus: () => SetHeroForItem(item, title));

            cardBtn.ContextMenu = BuildTmdbContextMenu(item);

            var wrapper = new StackPanel { Spacing = 6, Width = w };
            wrapper.Children.Add(cardBtn);
            wrapper.Children.Add(new TextBlock
            {
                Text = item.DisplayTitle,
                FontSize = 14,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            cards.Add(wrapper);
        }
        return BuildShelf(title, cards);
    }

    private void SetHeroForItem(TMDBItem item, string row)
    {
        var chips = new List<string>();
        if (item.Year is { } y) chips.Add(y);
        chips.AddRange(item.GenreNames.Take(2));
        if (item.Rating is { } r) chips.Add($"★ {r}");
        var kind = item.Kind == MediaType.Movie ? L10n.T("FILM") : L10n.T("SERIES");
        SetHero($"{row}|{item.Uid}", $"{row.ToUpperInvariant()} · {kind}", item.DisplayTitle, chips, item.Overview ?? "", item.BackdropUrl,
            (L10n.T("Play"), Icons.Play, () => PlayFromHero(item)), item);
    }

    private ContextMenu BuildTmdbContextMenu(TMDBItem item)
    {
        bool inList = App.Settings.Prefs.MyList.Any(x => x.Uid == item.Uid);
        var listItem = new MenuItem { Header = inList ? L10n.T("Remove from My List") : L10n.T("Add to My List") };
        listItem.Click += (_, _) =>
        {
            App.Settings.UpdatePrefs(p =>
            {
                if (inList) p.MyList.RemoveAll(x => x.Uid == item.Uid);
                else p.MyList.Add(item);
            });
            TraktSync.Shared.WatchlistChanged(item, !inList);
        };
        return new ContextMenu { Items = { listItem } };
    }

    private Control BuildContinueWatchingRow(IReadOnlyList<WatchEntry> entries)
    {
        var cards = new List<Control>();
        foreach (var entry in entries)
        {
            var inner = new Grid { Width = 270, Height = 152 };
            inner.Children.Add(TellioUI.AsyncImage(entry.Item.BackdropUrl ?? entry.Item.PosterUrl, 500));
            inner.Children.Add(new Border
            {
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(200, 0, 0, 0), 1) }
                }
            });
            var strip = TellioUI.ProgressStrip(entry.Fraction, 5);
            strip.VerticalAlignment = VerticalAlignment.Bottom;
            strip.Margin = new Thickness(10, 0, 10, 10);
            inner.Children.Add(strip);

            var cardBtn = TellioUI.FocusCard(inner, 12,
                onClick: () =>
                {
                    if (entry.Context.Season is { } s && entry.Context.Episode is { } ep)
                    {
                        var target = StreamTarget.Episode(entry.Item, entry.Context.ImdbID, s, ep, entry.Context.EpisodeName, entry.Item.Overview);
                        _nav.Push(new StreamListView(_nav, target));
                    }
                    else
                    {
                        var target = StreamTarget.Movie(entry.Item, entry.Context.ImdbID);
                        _nav.Push(new StreamListView(_nav, target));
                    }
                },
                onFocus: () => SetHeroForItem(entry.Item, L10n.T("Continue Watching")));

            var removeItem = new MenuItem { Header = L10n.T("Remove from Continue Watching") };
            removeItem.Click += (_, _) => WatchHistory.Shared.Remove(entry.Item);
            cardBtn.ContextMenu = new ContextMenu { Items = { removeItem } };

            var sub = string.Join(" · ", new[] { entry.EpisodeLabel, entry.TimeLeftLabel }.Where(s => !string.IsNullOrEmpty(s)));
            var stack = new StackPanel { Spacing = 4, Width = 270 };
            stack.Children.Add(cardBtn);
            stack.Children.Add(new TextBlock { Text = entry.Item.DisplayTitle, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            stack.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = TellioColors.MutedWhiteBrush, TextTrimming = TextTrimming.CharacterEllipsis });
            cards.Add(stack);
        }
        return BuildShelf(L10n.T("Continue Watching"), cards);
    }

    private Control BuildChannelsRow(string title, IReadOnlyList<XtreamChannel> channels)
    {
        var cards = channels.Select(ch =>
        {
            var inner = new Grid { Width = 200, Height = 120, Background = TellioColors.GlassBrush };
            inner.Children.Add(new Border
            {
                Padding = new Thickness(16),
                Child = TellioUI.AsyncImage(ch.Icon, 240, Stretch.Uniform)
            });
            var card = TellioUI.FocusCard(inner, 12,
                onClick: () =>
                {
                    _nav.RecordRecentChannel(ch);
                    _nav.OpenPlayer(PlaybackRequest.LiveChannel(ch, channels, title, App.Settings));
                },
                onFocus: () => SetHero($"ch-{ch.Id}", L10n.T("LIVE TV"), ch.Name, [], "", null,
                    (L10n.T("Watch"), Icons.Play, () => { _nav.RecordRecentChannel(ch); _nav.OpenPlayer(PlaybackRequest.LiveChannel(ch, channels, title, App.Settings)); })));

            var stack = new StackPanel { Spacing = 6, Width = 200 };
            stack.Children.Add(card);
            stack.Children.Add(new TextBlock { Text = ch.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            return (Control)stack;
        }).ToList();
        return BuildShelf(title, cards);
    }

    private Control BuildFixturesRow(string title, IReadOnlyList<Fixture> fixtures)
    {
        var cards = fixtures.Select(f =>
        {
            var score = LiveScores.Shared.Score(f);
            var status = score is not null ? $"{score.Line} · {score.Clock}" : $"{DayFormat.Label(f.GuideTime)} {DayFormat.Time(f.GuideTime)}";
            var inner = new Border
            {
                Width = 260,
                Height = 120,
                Background = TellioColors.GlassStrongBrush,
                Padding = new Thickness(16),
                Child = new StackPanel
                {
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = f.Competition, FontSize = 12, FontWeight = FontWeight.Bold, Foreground = TellioColors.MutedWhiteBrush, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = f.Title, FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxLines = 2 },
                        new TextBlock { Text = status, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = score?.Phase == FixtureScore.PhaseKind.Live ? TellioColors.LiveBrush : TellioColors.GoodBrush }
                    }
                }
            };
            return (Control)TellioUI.FocusCard(inner, 12,
                onClick: () => _nav.Push(new FixtureDetailView(_nav, f)),
                onFocus: () => SetHero($"fix-{f.Id}", f.Competition.ToUpperInvariant(), f.Title, [status], f.Subtitle ?? "", null,
                    (L10n.T("Open"), Icons.ChevronRight, () => _nav.Push(new FixtureDetailView(_nav, f)))));
        }).ToList();
        return BuildShelf(title, cards);
    }

    private Control BuildProviderMoviesRow()
    {
        var client = App.Settings.XtreamClient;
        var cards = _providerMovies.Select(m =>
        {
            var inner = new Grid { Width = 168, Height = 252 };
            inner.Children.Add(TellioUI.AsyncImage(m.Icon, 342));
            var btn = TellioUI.FocusCard(inner, 12, onClick: () =>
            {
                if (client.MovieUrl(m) is { } url)
                    _nav.OpenPlayer(new PlaybackRequest { Url = url, Title = m.Name, ArtworkUrl = m.Icon is not null ? m.Icon : null, HttpHeaders = client.RequestHeaders });
            });
            var stack = new StackPanel { Spacing = 6, Width = 168 };
            stack.Children.Add(btn);
            stack.Children.Add(new TextBlock { Text = m.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            return (Control)stack;
        }).ToList();
        return BuildShelf(L10n.T("From your IPTV provider"), cards);
    }

    private Control BuildProviderSeriesRow()
    {
        var cards = _providerSeries.Select(s =>
        {
            var inner = new Grid { Width = 168, Height = 252 };
            inner.Children.Add(TellioUI.AsyncImage(s.Cover, 342));
            var btn = TellioUI.FocusCard(inner, 12, onClick: () => _nav.Push(new ProviderSeriesDetailView(_nav, s)));
            var stack = new StackPanel { Spacing = 6, Width = 168 };
            stack.Children.Add(btn);
            stack.Children.Add(new TextBlock { Text = s.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            return (Control)stack;
        }).ToList();
        return BuildShelf(L10n.T("From your IPTV provider"), cards);
    }

    private Control BuildShelf(string title, IReadOnlyList<Control> cards)
    {
        var rowPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(32, 4, 32, 8) };
        foreach (var c in cards) rowPanel.Children.Add(c);

        var rowScroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = rowPanel
        };

        var header = new Grid
        {
            Margin = new Thickness(32, 0, 32, 0),
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
            ColumnSpacing = 8
        };
        var titleBlock = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeight.ExtraBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(titleBlock, 0);
        header.Children.Add(titleBlock);

        {
            var prevBtn = TellioUI.PillButton("", Icons.ChevronLeft, onClick: () =>
                rowScroller.Offset = new Vector(Math.Max(0, rowScroller.Offset.X - 540), 0));
            var nextBtn = TellioUI.PillButton("", Icons.ChevronRight, onClick: () =>
                rowScroller.Offset = new Vector(rowScroller.Offset.X + 540, 0));
            Grid.SetColumn(prevBtn, 1);
            Grid.SetColumn(nextBtn, 2);
            header.Children.Add(prevBtn);
            header.Children.Add(nextBtn);
        }

        return new StackPanel
        {
            Spacing = 10,
            Children = { header, rowScroller }
        };
    }
}
