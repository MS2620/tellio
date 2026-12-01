using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Tellio.App.Services;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;

namespace Tellio.App.Themes;

public static class TellioColors
{
    public static readonly Color Base = Color.FromRgb(14, 17, 23);
    public static readonly Color Ink = Color.FromRgb(20, 20, 26);
    public static readonly Color Live = Color.FromRgb(255, 77, 77);
    public static readonly Color Danger = Color.FromRgb(255, 138, 138);
    public static readonly Color DangerInk = Color.FromRgb(191, 26, 26);
    public static readonly Color Good = Color.FromRgb(74, 222, 128);
    public static readonly Color Warning = Color.FromRgb(255, 191, 77);

    public static readonly IBrush GlassBrush = new SolidColorBrush(Color.FromArgb(31, 255, 255, 255));
    public static readonly IBrush GlassStrongBrush = new SolidColorBrush(Color.FromArgb(51, 255, 255, 255));
    public static readonly IBrush GlassBorderBrush = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255));
    public static readonly IBrush InkBrush = new SolidColorBrush(Ink);
    public static readonly IBrush BaseBrush = new SolidColorBrush(Base);
    public static readonly IBrush LiveBrush = new SolidColorBrush(Live);
    public static readonly IBrush GoodBrush = new SolidColorBrush(Good);
    public static readonly IBrush WarningBrush = new SolidColorBrush(Warning);
    public static readonly IBrush DangerBrush = new SolidColorBrush(Danger);
    public static readonly IBrush DangerInkBrush = new SolidColorBrush(DangerInk);
    // Windows design tokens: accent for selection marks, the frosted content panel,
    // hover/selected fills for rows and the popup surface for menus and tooltips.
    public static readonly Color Accent = Color.FromRgb(143, 184, 255);
    public static readonly IBrush AccentBrush = new SolidColorBrush(Accent);
    public static readonly IBrush PanelBrush = new SolidColorBrush(Color.FromArgb(140, 22, 26, 36));
    public static readonly IBrush HoverBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
    public static readonly IBrush SelectedBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
    public static readonly IBrush PopupBrush = new SolidColorBrush(Color.FromArgb(245, 30, 34, 46));
    public static readonly IBrush MutedWhiteBrush = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255));
    public static readonly IBrush SubtleWhiteBrush = new SolidColorBrush(Color.FromArgb(128, 255, 255, 255));

    public static Color? ParseHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var clean = hex.Trim().TrimStart('#');
        if (clean.Length != 6 || !uint.TryParse(clean, System.Globalization.NumberStyles.HexNumber, null, out uint val))
            return null;
        return Color.FromRgb((byte)((val >> 16) & 0xFF), (byte)((val >> 8) & 0xFF), (byte)(val & 0xFF));
    }
}

public sealed class AppBackgroundControl : Grid
{
    public AppBackgroundControl()
    {
        IsHitTestVisible = false;
        UpdateStyle(App.Settings.Prefs.BackgroundStyle);
    }

    public void UpdateStyle(BackgroundStyle style)
    {
        Children.Clear();
        switch (style)
        {
            case BackgroundStyle.Dark:
                Background = TellioColors.BaseBrush;
                break;
            case BackgroundStyle.Black:
                Background = Brushes.Black;
                break;
            case BackgroundStyle.Frosted:
                AddGlows(Color.FromRgb(51, 61, 79),
                    (Color.FromArgb(140, 158, 128, 115), 0.72, 0.30),
                    (Color.FromArgb(153, 89, 128, 179), 0.10, 0.15),
                    (Color.FromArgb(102, 140, 102, 140), 0.45, 0.95));
                break;
            case BackgroundStyle.Ocean:
                AddGlows(Color.FromRgb(18, 40, 58),
                    (Color.FromArgb(115, 40, 170, 180), 0.75, 0.25),
                    (Color.FromArgb(140, 40, 90, 200), 0.10, 0.20),
                    (Color.FromArgb(90, 60, 140, 160), 0.50, 0.95));
                break;
            case BackgroundStyle.Sunset:
                AddGlows(Color.FromRgb(46, 31, 42),
                    (Color.FromArgb(115, 230, 120, 70), 0.75, 0.25),
                    (Color.FromArgb(115, 200, 70, 120), 0.10, 0.20),
                    (Color.FromArgb(102, 110, 60, 140), 0.50, 0.95));
                break;
            case BackgroundStyle.Forest:
                AddGlows(Color.FromRgb(24, 38, 31),
                    (Color.FromArgb(115, 90, 140, 80), 0.75, 0.25),
                    (Color.FromArgb(128, 40, 110, 100), 0.10, 0.20),
                    (Color.FromArgb(77, 120, 120, 60), 0.50, 0.95));
                break;
            case BackgroundStyle.Aurora:
                AddGlows(Color.FromRgb(16, 24, 40),
                    (Color.FromArgb(90, 60, 200, 150), 0.70, 0.20),
                    (Color.FromArgb(115, 130, 80, 200), 0.15, 0.30),
                    (Color.FromArgb(102, 40, 90, 180), 0.50, 0.95));
                break;
            case BackgroundStyle.Rose:
                AddGlows(Color.FromRgb(43, 32, 38),
                    (Color.FromArgb(102, 220, 150, 160), 0.72, 0.28),
                    (Color.FromArgb(102, 170, 120, 170), 0.12, 0.18),
                    (Color.FromArgb(77, 230, 180, 150), 0.48, 0.95));
                break;
        }
    }

    private void AddGlows(Color baseColor, params (Color Color, double X, double Y)[] glows)
    {
        Background = new SolidColorBrush(baseColor);
        foreach (var g in glows)
        {
            var pt = new RelativePoint(g.X, g.Y, RelativeUnit.Relative);
            Children.Add(new Border
            {
                Background = new RadialGradientBrush
                {
                    Center = pt,
                    GradientOrigin = pt,
                    RadiusX = new RelativeScalar(0.65, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(0.65, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(g.Color, 0),
                        new GradientStop(Colors.Transparent, 1)
                    }
                }
            });
        }
        Children.Add(new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Colors.Transparent, 0),
                    new GradientStop(Color.FromArgb(128, TellioColors.Base.R, TellioColors.Base.G, TellioColors.Base.B), 1)
                }
            }
        });
    }
}

public static class TellioUI
{
    public static Control AsyncImage(string? url, int decodeWidth = 400, Stretch stretch = Stretch.UniformToFill, double cornerRadius = 0)
    {
        var img = new Image { Stretch = stretch };
        if (!string.IsNullOrWhiteSpace(url))
        {
            _ = Task.Run(async () =>
            {
                var bmp = await ImageCache.LoadAsync(url, decodeWidth).ConfigureAwait(false);
                if (bmp is not null)
                {
                    Dispatcher.UIThread.Post(() => img.Source = bmp);
                }
            });
        }
        if (cornerRadius <= 0) return img;
        return new Border
        {
            CornerRadius = new CornerRadius(cornerRadius),
            ClipToBounds = true,
            Background = TellioColors.GlassBrush,
            Child = img
        };
    }

    public static Border Kbd(string key) => new()
    {
        CornerRadius = new CornerRadius(5),
        BorderBrush = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)),
        BorderThickness = new Thickness(1, 1, 1, 2),
        Background = new SolidColorBrush(Color.FromArgb(15, 255, 255, 255)),
        Padding = new Thickness(6, 1),
        Child = new TextBlock
        {
            Text = key,
            FontSize = 11,
            FontWeight = FontWeight.Bold,
            Foreground = TellioColors.MutedWhiteBrush
        }
    };

    /// <summary>True when focus arrived from the keyboard (Tab or arrows), not a mouse click.</summary>
    internal static bool IsKeyboardFocus(GotFocusEventArgs e) =>
        e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;

    /// <summary>
    /// Holds a page's content to the left at up to <paramref name="maxWidth"/>, but lets it grow to fill
    /// narrower windows (a plain MaxWidth would centre it, and Left alignment would shrink it to fit its content).
    /// </summary>
    public static Grid LeftColumn(Control content, double maxWidth = 1100)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MaxWidth = maxWidth });
        grid.ColumnDefinitions.Add(new ColumnDefinition(0.0001, GridUnitType.Star));
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.MaxWidth = double.PositiveInfinity;
        grid.Children.Add(content);
        return grid;
    }

    /// <summary>Back link that only shows when there's somewhere to go back to (hidden inside Settings' right pane).</summary>
    public static Button BackLink(NavigationCoordinator nav)
    {
        var link = BackLink(() => nav.Pop());
        link.AttachedToVisualTree += (_, _) => link.IsVisible = nav.CanGoBack;
        return link;
    }

    /// <summary>One setting as a card: title and explanation on the left, its control on the right.</summary>
    public static Border SettingCard(string title, string? subtitle, Control control)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        var text = new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap } }
        };
        if (!string.IsNullOrEmpty(subtitle))
            text.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, LineHeight = 17, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap });
        return new Border
        {
            Padding = new Thickness(18, 14),
            CornerRadius = new CornerRadius(10),
            Background = TellioColors.GlassBrush,
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(1),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 20,
                Children = { text, control.WithColumn(1) }
            }
        };
    }

    public static ToggleSwitch Toggle(bool on, Action<bool> changed)
    {
        var t = new ToggleSwitch { IsChecked = on, OnContent = null, OffContent = null, MinWidth = 0 };
        t.IsCheckedChanged += (_, _) => changed(t.IsChecked == true);
        return t;
    }

    public static ComboBox Choice(IReadOnlyList<(string Value, string Label)> options, string current, Action<string> changed)
    {
        var box = new ComboBox { MinWidth = 200, FontSize = 13 };
        foreach (var (_, label) in options) box.Items.Add(label);
        int idx = options.Select(o => o.Value).ToList().IndexOf(current);
        box.SelectedIndex = idx < 0 ? 0 : idx;
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0 && box.SelectedIndex < options.Count) changed(options[box.SelectedIndex].Value);
        };
        return box;
    }

    public static TextBlock GroupLabel(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 12,
        FontWeight = FontWeight.ExtraBold,
        LetterSpacing = 1,
        Foreground = TellioColors.MutedWhiteBrush,
        Margin = new Thickness(0, 10, 0, 2)
    };

    private static T WithColumn<T>(this T c, int col) where T : Control { Grid.SetColumn(c, col); return c; }

    /// <summary>"‹ Back  Alt ←" link used at the top of pushed pages.</summary>
    public static Button BackLink(Action onBack)
    {
        var label = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                Icons.Make(Icons.ChevronLeft, 14, TellioColors.MutedWhiteBrush),
                new TextBlock { Text = L10n.T("Back"), FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = TellioColors.MutedWhiteBrush, VerticalAlignment = VerticalAlignment.Center },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(6, 0, 0, 0), Children = { Kbd("Alt"), Kbd("←") } }
            }
        };
        var body = new Border { Padding = new Thickness(8, 5), CornerRadius = new CornerRadius(8), Child = label };
        var btn = new Button { Content = body, Cursor = new Cursor(StandardCursorType.Hand), HorizontalAlignment = HorizontalAlignment.Left };
        btn.Click += (_, _) => onBack();
        btn.PointerEntered += (_, _) => body.Background = TellioColors.HoverBrush;
        btn.PointerExited += (_, _) => body.Background = Brushes.Transparent;
        return btn;
    }

    /// <summary>A gradient that keeps the top/left of an image and fades it out, so artwork melts into the panel.</summary>
    public static IBrush FadeMask(double startX, double startY, double endX, double endY) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(startX, startY, RelativeUnit.Relative),
        EndPoint = new RelativePoint(endX, endY, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Colors.Black, 0), new GradientStop(Colors.Transparent, 1) }
    };

    public static TextBlock SectionLabel(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 12,
        FontWeight = FontWeight.Bold,
        LetterSpacing = 1,
        Foreground = TellioColors.MutedWhiteBrush
    };

    public static Border Chip(string text) => new()
    {
        Background = TellioColors.GlassStrongBrush,
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(11, 4),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White
        }
    };

    public static Button PillButton(string title, string? icon = null, bool selected = false, Action? onClick = null)
    {
        var label = new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        var stack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        PathIcon? pathIcon = null;
        if (!string.IsNullOrEmpty(icon))
        {
            pathIcon = Icons.Make(icon, 16);
            stack.Children.Add(pathIcon);
        }
        stack.Children.Add(label);

        var pill = new Border
        {
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(14, 6),
            BorderThickness = new Thickness(2),
            Child = stack
        };

        var btn = new Button
        {
            Content = pill,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        if (onClick is not null) btn.Click += (_, _) => onClick();

        bool hovered = false, keyFocus = false;
        void Refresh()
        {
            pill.Background = selected
                ? Brushes.White
                : (hovered ? new SolidColorBrush(Color.FromArgb(56, 255, 255, 255)) : TellioColors.GlassBrush);
            var fg = selected ? TellioColors.InkBrush : Brushes.White;
            label.Foreground = fg;
            if (pathIcon is not null) pathIcon.Foreground = fg;
            pill.BorderBrush = keyFocus ? Brushes.White : Brushes.Transparent;
        }
        Refresh();

        btn.GotFocus += (_, e) => { keyFocus = IsKeyboardFocus(e); Refresh(); };
        btn.LostFocus += (_, _) => { keyFocus = false; Refresh(); };
        btn.PointerEntered += (_, _) => { hovered = true; Refresh(); };
        btn.PointerExited += (_, _) => { hovered = false; Refresh(); };

        return btn;
    }

    public static Border GlassPanel(string? title, Control content, double maxWidth = double.PositiveInfinity)
    {
        var stack = new StackPanel { Spacing = 4 };
        if (!string.IsNullOrEmpty(title))
        {
            stack.Children.Add(new TextBlock
            {
                Text = title.ToUpperInvariant(),
                FontSize = 12,
                FontWeight = FontWeight.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(158, 255, 255, 255)),
                Margin = new Thickness(14, 0, 14, 6)
            });
        }
        stack.Children.Add(content);

        return new Border
        {
            MaxWidth = maxWidth,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = TellioColors.GlassBrush,
            BorderBrush = TellioColors.GlassBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8, 14, 8, 8),
            Child = stack
        };
    }

    public static Button ListRowButton(
        string title,
        string? subtitle = null,
        string? icon = null,
        string? logoUrl = null,
        string? trailing = null,
        string? trailingIcon = null,
        bool selected = false,
        bool destructive = false,
        bool dimmed = false,
        Action? onClick = null)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto"),
            ColumnSpacing = 14
        };

        var restBrush = destructive
            ? TellioColors.DangerBrush
            : new SolidColorBrush(Color.FromArgb(dimmed ? (byte)140 : (byte)255, 255, 255, 255));

        PathIcon? leftIcon = null;
        if (!string.IsNullOrEmpty(icon))
        {
            leftIcon = Icons.Make(icon, 18, restBrush);
            leftIcon.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(leftIcon, 0);
            grid.Children.Add(leftIcon);
        }

        if (!string.IsNullOrEmpty(logoUrl))
        {
            var logo = AsyncImage(logoUrl, 120, Stretch.Uniform, 6);
            logo.Width = 52;
            logo.Height = 32;
            Grid.SetColumn(logo, 1);
            grid.Children.Add(logo);
        }

        var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var titleBlock = new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = restBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        textStack.Children.Add(titleBlock);

        TextBlock? subBlock = null;
        if (!string.IsNullOrEmpty(subtitle))
        {
            subBlock = new TextBlock
            {
                Text = subtitle,
                FontSize = 13,
                Foreground = restBrush,
                Opacity = 0.72,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            textStack.Children.Add(subBlock);
        }
        Grid.SetColumn(textStack, 2);
        grid.Children.Add(textStack);

        TextBlock? trailBlock = null;
        if (!string.IsNullOrEmpty(trailing))
        {
            trailBlock = new TextBlock
            {
                Text = trailing,
                FontSize = 14,
                Foreground = restBrush,
                Opacity = 0.75,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(trailBlock, 3);
            grid.Children.Add(trailBlock);
        }

        PathIcon? rightIcon = null;
        if (!string.IsNullOrEmpty(trailingIcon))
        {
            rightIcon = Icons.Make(trailingIcon, 16, restBrush);
            rightIcon.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(rightIcon, 4);
            grid.Children.Add(rightIcon);
        }

        var rowBorder = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8),
            BorderThickness = new Thickness(2),
            Child = grid
        };

        var btn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = rowBorder,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        if (onClick is not null) btn.Click += (_, _) => onClick();

        bool hovered = false, keyFocus = false;
        void Refresh()
        {
            rowBorder.Background = selected
                ? TellioColors.SelectedBrush
                : (hovered && onClick is not null ? TellioColors.HoverBrush : Brushes.Transparent);
            rowBorder.BorderBrush = keyFocus ? Brushes.White : Brushes.Transparent;
        }
        Refresh();

        btn.GotFocus += (_, e) => { keyFocus = IsKeyboardFocus(e); Refresh(); };
        btn.LostFocus += (_, _) => { keyFocus = false; Refresh(); };
        btn.PointerEntered += (_, _) => { hovered = true; Refresh(); };
        btn.PointerExited += (_, _) => { hovered = false; Refresh(); };

        return btn;
    }

    public static Button FocusCard(Control inner, double cornerRadius = 14, Action? onClick = null, Action? onFocus = null)
    {
        var frame = new Border
        {
            CornerRadius = new CornerRadius(cornerRadius),
            ClipToBounds = true,
            BorderThickness = new Thickness(2),
            BorderBrush = Brushes.Transparent,
            Child = inner
        };

        var btn = new Button
        {
            Content = frame,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        if (onClick is not null) btn.Click += (_, _) => onClick();

        void Apply(bool active)
        {
            // Only the colour and a render transform change: neither affects layout, so nothing below moves.
            frame.BorderBrush = active ? Brushes.White : Brushes.Transparent;
            frame.RenderTransform = active ? new ScaleTransform(1.02, 1.02) : null;
        }

        // On a desktop the hero follows keyboard focus only; hovering just highlights the card.
        btn.GotFocus += (_, e) => { Apply(true); if (IsKeyboardFocus(e)) onFocus?.Invoke(); };
        btn.LostFocus += (_, _) => Apply(btn.IsPointerOver);
        btn.PointerEntered += (_, _) => Apply(true);
        btn.PointerExited += (_, _) => Apply(btn.IsFocused);
        return btn;
    }

    public static Grid ProgressStrip(double fraction, double height = 5)
    {
        var clamped = Math.Clamp(fraction, 0, 1);
        var grid = new Grid { Height = height };
        grid.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(999),
            Background = new SolidColorBrush(Color.FromArgb(76, 255, 255, 255))
        });
        grid.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(999),
            Background = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 100 * clamped // Relative sizing updated by parent layout or Grid column below
        });
        // Use proportional columns so ProgressStrip scales to any card width automatically
        grid.Children.Clear();
        var colGrid = new Grid
        {
            Height = height,
            ColumnDefinitions = new ColumnDefinitions($"{Math.Max(clamped, 0.001):0.###}*,{Math.Max(1 - clamped, 0.001):0.###}*")
        };
        colGrid.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(999),
            Background = new SolidColorBrush(Color.FromArgb(76, 255, 255, 255)),
            [Grid.ColumnSpanProperty] = 2
        });
        if (clamped > 0)
        {
            var bar = new Border
            {
                CornerRadius = new CornerRadius(999),
                Background = Brushes.White
            };
            Grid.SetColumn(bar, 0);
            colGrid.Children.Add(bar);
        }
        return colGrid;
    }

    public static Border WatchedTick(double size = 28) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(999),
        Background = Brushes.White,
        Child = Icons.Make(Icons.Check, size * 0.55, TellioColors.InkBrush)
    };
}
