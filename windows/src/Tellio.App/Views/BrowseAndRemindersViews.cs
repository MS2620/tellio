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

namespace Tellio.App.Views;

/// <summary>Every programme and match reminder in one place, with Watch and Remove.</summary>
public sealed class RemindersView : Grid
{
    private readonly NavigationCoordinator _nav;
    private readonly StackPanel _stack;

    public RemindersView(NavigationCoordinator nav)
    {
        _nav = nav;
        _stack = new StackPanel { Spacing = 20, Margin = new Thickness(32, 24, 32, 60), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        Children.Add(new ScrollViewer { Content = TellioUI.LeftColumn(_stack) });

        ReminderStore.Shared.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ReminderStore.Reminders) or nameof(ReminderStore.AllReminders) or nameof(ReminderStore.Matches))
                Dispatcher.UIThread.Post(Render);
        };
        AttachedToVisualTree += (_, _) => Render();
    }

    private void Render()
    {
        _stack.Children.Clear();
        _stack.Children.Add(new TextBlock { Text = L10n.T("Reminders"), FontSize = 30, FontWeight = FontWeight.Black, Foreground = Brushes.White });

        var programmes = ReminderStore.Shared.Reminders.OrderBy(r => r.Start).ToList();
        var matches = ReminderStore.Shared.Matches.OrderBy(m => m.Start).ToList();

        if (programmes.Count == 0 && matches.Count == 0)
        {
            _stack.Children.Add(new TextBlock
            {
                Text = L10n.T("No reminders yet. Right-click a programme in the guide, or choose Remind me on a match, and it will show up here."),
                FontSize = 15,
                TextWrapping = TextWrapping.Wrap,
                Foreground = TellioColors.MutedWhiteBrush
            });
            return;
        }

        if (programmes.Count > 0)
        {
            var list = new StackPanel { Spacing = 4 };
            foreach (var r in programmes)
                list.Children.Add(Row(r.Title, $"{r.ChannelName} · {r.WhenLabel}", r.ChannelIcon,
                    L10n.T("Watch"), () =>
                    {
                        var ch = r.Channel;
                        _nav.OpenPlayer(PlaybackRequest.LiveChannel(ch, [ch], L10n.T("Reminders"), App.Settings));
                    },
                    () => ReminderStore.Shared.Remove(r)));
            _stack.Children.Add(TellioUI.GlassPanel(L10n.T("Programmes"), list, 900));
        }

        if (matches.Count > 0)
        {
            var list = new StackPanel { Spacing = 4 };
            foreach (var m in matches)
                list.Children.Add(Row(m.Title, m.WhenLabel + (m.Automatic ? " · " + L10n.T("My teams") : ""), null,
                    L10n.T("Open"), () => ReminderStore.Shared.Open(m),
                    () => ReminderStore.Shared.Remove(m.Fixture)));
            _stack.Children.Add(TellioUI.GlassPanel(L10n.T("Matches"), list, 900));
        }
    }

    private static Control Row(string title, string subtitle, string? logoUrl, string actionLabel, Action action, Action remove)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            ColumnSpacing = 14,
            Margin = new Thickness(8, 6)
        };
        if (!string.IsNullOrEmpty(logoUrl))
        {
            var logo = TellioUI.AsyncImage(logoUrl, 120, Stretch.Uniform, 6);
            logo.Width = 52;
            logo.Height = 32;
            grid.Children.Add(logo);
        }
        else
        {
            grid.Children.Add(new Border { Width = 52, Height = 32, CornerRadius = new CornerRadius(6), Background = TellioColors.GlassBrush, Child = Icons.Make(Icons.Bell, 16, TellioColors.MutedWhiteBrush) });
        }
        grid.Children.Add(new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = subtitle, FontSize = 13, Foreground = TellioColors.MutedWhiteBrush, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        }.WithGridColumn(1));
        grid.Children.Add(TellioUI.PillButton(actionLabel, Icons.Play, onClick: action).WithGridColumn(2));
        grid.Children.Add(TellioUI.PillButton(L10n.T("Remove"), Icons.Trash, onClick: remove).WithGridColumn(3));
        return grid;
    }
}
