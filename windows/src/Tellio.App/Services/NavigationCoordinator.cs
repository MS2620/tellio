using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Controls;
using Tellio.App.Models;
using Tellio.Core.Domain;
using Tellio.Core.Services;

namespace Tellio.App.Services;

public enum AppTab
{
    Home, Movies, Series, Calendar, Live, Sports, Search, Reminders, Settings
}

public sealed class MultiviewStore : INotifyPropertyChanged
{
    public static MultiviewStore Shared { get; } = new();
    public const int MaxChannels = 4;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<XtreamChannel> Channels { get; } = [];

    private bool _presented;
    public bool Presented
    {
        get => _presented;
        set
        {
            if (_presented == value) return;
            _presented = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Presented)));
        }
    }

    public void Add(XtreamChannel channel)
    {
        if (Channels.All(c => c.Id != channel.Id) && Channels.Count < MaxChannels)
            Channels.Add(channel);
        Presented = true;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Channels)));
    }

    public void Remove(long id)
    {
        var found = Channels.FirstOrDefault(c => c.Id == id);
        if (found is not null) Channels.Remove(found);
        if (Channels.Count == 0) Presented = false;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Channels)));
    }

    public void Close()
    {
        Presented = false;
        Channels.Clear();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Channels)));
    }
}

public sealed class NavigationCoordinator
{
    private readonly Stack<Control> _stack = new();

    public event Action? StateChanged;
    public event Action<PlaybackRequest>? PlayRequested;
    public event Action<PlaybackRequest>? MiniPlayerRequested;
    public event Action<Control>? ModalRequested;
    public event Action? ModalClosed;
    public event Action<AppTab>? TabSelected;
    public event Action? BackgroundChanged;

    public AppTab CurrentTab { get; private set; } = AppTab.Home;
    public bool CanGoBack => _stack.Count > 0;
    public Control? TopPage => _stack.TryPeek(out var page) ? page : null;

    public void SelectTab(AppTab tab)
    {
        _stack.Clear();
        CurrentTab = tab;
        TabSelected?.Invoke(tab);
        StateChanged?.Invoke();
    }

    public void Push(Control page)
    {
        _stack.Push(page);
        StateChanged?.Invoke();
    }

    public bool Pop()
    {
        if (_stack.Count == 0) return false;
        _stack.Pop();
        StateChanged?.Invoke();
        return true;
    }

    public void ClearStack()
    {
        if (_stack.Count == 0) return;
        _stack.Clear();
        StateChanged?.Invoke();
    }

    public void OpenPlayer(PlaybackRequest request) => PlayRequested?.Invoke(request);

    /// <summary>Plays a live channel in the always-on-top mini player window.</summary>
    public void OpenMiniPlayer(PlaybackRequest request) => MiniPlayerRequested?.Invoke(request);

    public void OpenModal(Control modal) => ModalRequested?.Invoke(modal);

    public void CloseModal() => ModalClosed?.Invoke();

    public void NotifyBackgroundChanged() => BackgroundChanged?.Invoke();

    public void RecordRecentChannel(XtreamChannel channel)
    {
        App.Settings.UpdatePrefs(p =>
        {
            p.RecentChannelIDs.RemoveAll(id => id == channel.Id);
            p.RecentChannelIDs.Insert(0, channel.Id);
            if (p.RecentChannelIDs.Count > 20)
                p.RecentChannelIDs = p.RecentChannelIDs.Take(20).ToList();
        });
    }
}
