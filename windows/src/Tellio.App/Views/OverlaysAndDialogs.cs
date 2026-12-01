using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Tellio.App.Models;
using Tellio.App.Services;
using Tellio.App.Themes;
using Tellio.Core.Domain;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;

namespace Tellio.App.Views;

public static class TellioModals
{
    public static void PromptText(
        NavigationCoordinator nav,
        string title,
        string initial = "",
        string placeholder = "",
        bool secure = false,
        bool allowsEmpty = false,
        Action<string>? onSave = null)
    {
        var input = new TextBox
        {
            Text = initial,
            Watermark = string.IsNullOrEmpty(placeholder) ? title : placeholder,
            Width = 420,
            PasswordChar = secure ? '•' : '\0'
        };

        var saveBtn = TellioUI.PillButton(L10n.T("Save"), Icons.Check, selected: true);
        var cancelBtn = TellioUI.PillButton(L10n.T("Cancel"));

        void Submit()
        {
            var val = secure ? (input.Text ?? "") : (input.Text ?? "").Trim();
            if (!allowsEmpty && string.IsNullOrEmpty(val)) return;
            nav.CloseModal();
            onSave?.Invoke(val);
        }

        saveBtn.Click += (_, _) => Submit();
        cancelBtn.Click += (_, _) => nav.CloseModal();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Submit(); }
            else if (e.Key == Key.Escape) { e.Handled = true; nav.CloseModal(); }
        };

        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(240, 22, 26, 36)),
            BorderBrush = TellioColors.GlassStrongBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(32),
            MaxWidth = 520,
            Child = new StackPanel
            {
                Spacing = 20,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                    input,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 12,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { cancelBtn, saveBtn }
                    }
                }
            }
        };

        card.AttachedToVisualTree += (_, _) => input.Focus();
        nav.OpenModal(WrapModal(nav, card));
    }

    public static void PromptConfirm(
        NavigationCoordinator nav,
        string title,
        string message,
        string confirmLabel,
        Action onConfirm)
    {
        var yesBtn = TellioUI.PillButton(confirmLabel, Icons.Check, selected: true);
        var noBtn = TellioUI.PillButton(L10n.T("Cancel"));
        yesBtn.Click += (_, _) => { nav.CloseModal(); onConfirm(); };
        noBtn.Click += (_, _) => nav.CloseModal();

        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(240, 22, 26, 36)),
            BorderBrush = TellioColors.GlassStrongBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(32),
            MaxWidth = 520,
            Child = new StackPanel
            {
                Spacing = 16,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = message, FontSize = 15, Foreground = TellioColors.MutedWhiteBrush, TextWrapping = TextWrapping.Wrap },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 12,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Margin = new Thickness(0, 8, 0, 0),
                        Children = { noBtn, yesBtn }
                    }
                }
            }
        };
        card.AttachedToVisualTree += (_, _) => noBtn.Focus();
        nav.OpenModal(WrapModal(nav, card));
    }

    public static void PromptPin(
        NavigationCoordinator nav,
        string title,
        Action onUnlocked,
        bool settingNewPin = false,
        Action<string>? onPinChosen = null)
    {
        var entered = "";
        var errorText = new TextBlock
        {
            FontSize = 14,
            Foreground = TellioColors.DangerBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsVisible = false
        };

        var dotsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var dotBorders = Enumerable.Range(0, 4).Select(_ => new Border
        {
            Width = 44,
            Height = 52,
            CornerRadius = new CornerRadius(12),
            Background = TellioColors.GlassStrongBrush,
            Child = new TextBlock
            {
                FontSize = 24,
                FontWeight = FontWeight.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        }).ToList();
        foreach (var d in dotBorders) dotsPanel.Children.Add(d);

        void RefreshDots()
        {
            for (int i = 0; i < 4; i++)
                ((TextBlock)dotBorders[i].Child!).Text = i < entered.Length ? "•" : "";
        }

        void PressDigit(string digit)
        {
            if (entered.Length >= 4) return;
            entered += digit;
            errorText.IsVisible = false;
            RefreshDots();
            if (entered.Length == 4)
            {
                if (settingNewPin)
                {
                    var pin = entered;
                    nav.CloseModal();
                    onPinChosen?.Invoke(pin);
                }
                else if (ParentalLock.Shared.Matches(entered))
                {
                    ParentalLock.Shared.Unlock(App.Settings.Prefs.UnlockMinutes);
                    nav.CloseModal();
                    onUnlocked();
                }
                else
                {
                    entered = "";
                    RefreshDots();
                    errorText.Text = L10n.T("Wrong PIN");
                    errorText.IsVisible = true;
                }
            }
        }

        var keypad = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
            ColumnSpacing = 10,
            RowSpacing = 10,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        string[] keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "⌫", "0", "✕"];
        Button? firstBtn = null;
        for (int i = 0; i < keys.Length; i++)
        {
            var label = keys[i];
            var b = TellioUI.PillButton(label, onClick: () =>
            {
                if (label == "⌫")
                {
                    if (entered.Length > 0) { entered = entered[..^1]; RefreshDots(); }
                }
                else if (label == "✕")
                {
                    nav.CloseModal();
                }
                else
                {
                    PressDigit(label);
                }
            });
            firstBtn ??= b;
            Grid.SetRow(b, i / 3);
            Grid.SetColumn(b, i % 3);
            keypad.Children.Add(b);
        }

        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(245, 22, 26, 36)),
            BorderBrush = TellioColors.GlassStrongBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(32),
            Child = new StackPanel
            {
                Spacing = 18,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                    dotsPanel,
                    errorText,
                    keypad
                }
            }
        };

        card.KeyDown += (_, e) =>
        {
            if (e.Key >= Key.D0 && e.Key <= Key.D9) { e.Handled = true; PressDigit(((int)(e.Key - Key.D0)).ToString()); }
            else if (e.Key >= Key.NumPad0 && e.Key <= Key.NumPad9) { e.Handled = true; PressDigit(((int)(e.Key - Key.NumPad0)).ToString()); }
            else if (e.Key == Key.Back && entered.Length > 0) { e.Handled = true; entered = entered[..^1]; RefreshDots(); }
            else if (e.Key == Key.Escape) { e.Handled = true; nav.CloseModal(); }
        };
        card.AttachedToVisualTree += (_, _) => firstBtn?.Focus();
        nav.OpenModal(WrapModal(nav, card));
    }

    public static Control WrapModal(NavigationCoordinator nav, Control inner)
    {
        var backdrop = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(180, 0, 0, 0)),
            Child = new Grid
            {
                Children =
                {
                    new Border
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = inner
                    }
                }
            }
        };
        return backdrop;
    }
}

public sealed class ReminderBannerOverlay : Border
{
    private readonly NavigationCoordinator _nav;

    public ReminderBannerOverlay(NavigationCoordinator nav)
    {
        _nav = nav;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(24);
        IsVisible = false;

        ReminderStore.Shared.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ReminderStore.Due) or nameof(ReminderStore.DueMatch))
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);
            }
        };
        Refresh();
    }

    public void Refresh()
    {
        if (ReminderStore.Shared.Due is { } prog)
        {
            Child = BuildBanner(
                ReminderLead.Heading(prog.Start),
                prog.Title,
                prog.ChannelName,
                L10n.T("Watch"),
                () =>
                {
                    ReminderStore.Shared.DismissDue();
                    _nav.OpenPlayer(PlaybackRequest.LiveChannel(prog.Channel, [prog.Channel], null, App.Settings));
                },
                () => ReminderStore.Shared.DismissDue());
            IsVisible = true;
        }
        else if (ReminderStore.Shared.DueMatch is { } match)
        {
            Child = BuildBanner(
                ReminderLead.Heading(match.Start),
                match.Title,
                match.Fixture.Competition,
                L10n.T("Where to watch"),
                () =>
                {
                    ReminderStore.Shared.Open(match);
                    ReminderStore.Shared.DismissDueMatch();
                },
                () => ReminderStore.Shared.DismissDueMatch());
            IsVisible = true;
        }
        else
        {
            Child = null;
            IsVisible = false;
        }
    }

    private static Control BuildBanner(string heading, string title, string subtitle, string actionLabel, Action onAction, Action onDismiss)
    {
        return new Border
        {
            MaxWidth = 420,
            Background = new SolidColorBrush(Color.FromArgb(240, 25, 30, 42)),
            BorderBrush = TellioColors.GlassStrongBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(20),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = heading, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = TellioColors.GoodBrush },
                    new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = subtitle, FontSize = 13, Foreground = TellioColors.MutedWhiteBrush },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        Margin = new Thickness(0, 6, 0, 0),
                        Children =
                        {
                            TellioUI.PillButton(actionLabel, Icons.Play, selected: true, onClick: onAction),
                            TellioUI.PillButton(L10n.T("Dismiss"), onClick: onDismiss)
                        }
                    }
                }
            }
        };
    }
}
