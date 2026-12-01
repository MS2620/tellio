using System.ComponentModel;
using Tellio.Core.Storage;

namespace Tellio.Core.Domain;

public sealed class ParentalLock : INotifyPropertyChanged
{
    public static ParentalLock Shared { get; } = new();

    private const string PinKey = "parentalPIN";
    private DateTimeOffset? _unlockedUntil;
    private bool _hasPin;

    public event PropertyChangedEventHandler? PropertyChanged;

    private ParentalLock()
    {
        _hasPin = !string.IsNullOrEmpty(TellioStore.Secrets.GetString(PinKey));
    }

    public DateTimeOffset? UnlockedUntil
    {
        get => _unlockedUntil;
        private set
        {
            _unlockedUntil = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UnlockedUntil)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsUnlocked)));
        }
    }

    public bool HasPin
    {
        get => _hasPin;
        private set
        {
            if (_hasPin == value) return;
            _hasPin = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPin)));
        }
    }

    public bool IsUnlocked => (UnlockedUntil ?? DateTimeOffset.MinValue) > DateTimeOffset.UtcNow;

    public bool Matches(string entered)
    {
        var pin = TellioStore.Secrets.GetString(PinKey);
        if (string.IsNullOrEmpty(pin)) return true;
        return entered == pin;
    }

    public void SetPin(string? pin)
    {
        TellioStore.Secrets.SetString(PinKey, pin ?? "");
        HasPin = !string.IsNullOrEmpty(pin);
    }

    public string? StoredPin
    {
        get
        {
            var pin = TellioStore.Secrets.GetString(PinKey) ?? "";
            return string.IsNullOrEmpty(pin) ? null : pin;
        }
    }

    public void Unlock(int minutes)
    {
        UnlockedUntil = DateTimeOffset.UtcNow.AddMinutes(Math.Max(minutes, 1));
    }

    public void LockNow()
    {
        UnlockedUntil = null;
    }

    public bool IsLocked(string categoryId, Preferences prefs) =>
        prefs.ParentalControlsOn && HasPin && !IsUnlocked && prefs.LockedCategoryIDs.Contains(categoryId);

    public bool IsLocked(AddonEntry addon, Preferences prefs) =>
        prefs.ParentalControlsOn && HasPin && !IsUnlocked && prefs.LockedAddonIDs.Contains(addon.Id);

    public bool SettingsNeedPin(Preferences prefs) =>
        prefs.ParentalControlsOn && HasPin && !IsUnlocked;
}
