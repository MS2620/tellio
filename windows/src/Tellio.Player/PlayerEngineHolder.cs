using System.ComponentModel;

namespace Tellio.Player;

public sealed class PlayerEngineHolder : INotifyPropertyChanged, IDisposable
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public MpvEngine? Engine { get; }
    public string? InitError { get; }

    private bool _isPresentingPlayer;
    public bool IsPresentingPlayer
    {
        get => _isPresentingPlayer;
        set
        {
            if (_isPresentingPlayer == value) return;
            _isPresentingPlayer = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPresentingPlayer)));
        }
    }

    public PlayerEngineHolder()
    {
        var engine = new MpvEngine("main");
        if (engine.IsAvailable)
        {
            Engine = engine;
            InitError = null;
        }
        else
        {
            InitError = engine.InitError;
            engine.Dispose();
            Engine = null;
        }
    }

    public void Dispose()
    {
        Engine?.Dispose();
    }
}
