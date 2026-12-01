using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;
using Tellio.Core.Storage;

namespace Tellio.Core.Domain;

public sealed record ProgrammeReminder
{
    [JsonPropertyName("channelID")]
    public long ChannelID { get; init; }
    public string ChannelName { get; init; } = "";
    public string? ChannelIcon { get; init; }
    public int? ChannelNumber { get; init; }
    public string Title { get; init; } = "";
    public DateTimeOffset Start { get; init; }
    public DateTimeOffset End { get; init; }
    [JsonPropertyName("accountID")]
    public string? AccountID { get; set; }

    [JsonIgnore]
    public string Id => $"{ChannelID}|{Start.ToUnixTimeSeconds()}";

    [JsonIgnore]
    public XtreamChannel Channel => new()
    {
        Id = ChannelID,
        Number = ChannelNumber,
        Name = ChannelName,
        Icon = ChannelIcon
    };

    [JsonIgnore]
    public string WhenLabel => $"{DayFormat.Label(Start)} {DayFormat.Time(Start)}";
}

public sealed record MatchReminder
{
    public Fixture Fixture { get; init; } = new();
    public bool Automatic { get; init; }

    [JsonIgnore]
    public string Id => Fixture.Id;
    [JsonIgnore]
    public DateTimeOffset Start => Fixture.Date;
    [JsonIgnore]
    public string Title => Fixture.Title.Replace(" v ", " – ");
    [JsonIgnore]
    public string WhenLabel => $"{DayFormat.Label(Start)} {DayFormat.Time(Start)}";

    public static MatchReminder Create(Fixture fixture, bool automatic = false) =>
        new() { Fixture = fixture with { Score = null }, Automatic = automatic };
}

public static class ReminderLead
{
    public static IReadOnlyList<(int Minutes, string Label)> Options =>
    [
        (0, L10n.T("When it starts")),
        (5, L10n.T("5 minutes before")),
        (10, L10n.T("10 minutes before")),
        (15, L10n.T("15 minutes before")),
        (30, L10n.T("30 minutes before")),
    ];

    public static int? MinutesUntil(DateTimeOffset start, DateTimeOffset? now = null)
    {
        var current = now ?? DateTimeOffset.UtcNow;
        int minutes = (int)Math.Round((start - current).TotalMinutes);
        return minutes >= 1 ? minutes : null;
    }

    public static string Heading(DateTimeOffset start) =>
        MinutesUntil(start) is { } m ? L10n.Format("IN {0} MIN", m) : L10n.T("STARTING NOW");
}

public sealed class ReminderStore : INotifyPropertyChanged
{
    public static ReminderStore Shared { get; } = new();

    private const string StorageKey = "programmeReminders";
    private const string MatchesKey = "matchReminders";
    private const string SkippedKey = "skippedMatchReminders";
    private static readonly TimeSpan MatchGrace = TimeSpan.FromHours(3);

    public static string? ActiveAccountID { get; set; }
    public static int LeadMinutes { get; set; }
    public static bool RemindTeamMatches { get; set; }
    public static TimeSpan Lead => LeadMinutes > 0 ? TimeSpan.FromMinutes(LeadMinutes) : TimeSpan.FromSeconds(30);

    public event PropertyChangedEventHandler? PropertyChanged;

    private List<ProgrammeReminder> _allReminders = [];
    private List<MatchReminder> _matches = [];
    private Dictionary<string, DateTimeOffset> _skipped = new();
    private ProgrammeReminder? _due;
    private MatchReminder? _dueMatch;
    private Fixture? _matchToOpen;

    public IReadOnlyList<ProgrammeReminder> AllReminders => _allReminders;
    public IReadOnlyList<MatchReminder> Matches => _matches;
    public IReadOnlyList<ProgrammeReminder> Reminders => _allReminders.Where(BelongsToActive).ToList();

    public ProgrammeReminder? Due
    {
        get => _due;
        private set { _due = value; Notify(nameof(Due)); }
    }

    public MatchReminder? DueMatch
    {
        get => _dueMatch;
        private set { _dueMatch = value; Notify(nameof(DueMatch)); }
    }

    public Fixture? MatchToOpen
    {
        get => _matchToOpen;
        private set { _matchToOpen = value; Notify(nameof(MatchToOpen)); }
    }

    private ReminderStore()
    {
        var now = DateTimeOffset.UtcNow;
        var progBytes = TellioStore.State.GetBytes(StorageKey);
        if (progBytes is not null)
        {
            try
            {
                var list = JsonSerializer.Deserialize<List<ProgrammeReminder>>(progBytes, TellioJson.Default) ?? [];
                _allReminders = list.Where(r => r.End > now).OrderBy(r => r.Start).ToList();
            }
            catch { }
        }

        var matchBytes = TellioStore.State.GetBytes(MatchesKey);
        if (matchBytes is not null)
        {
            try
            {
                var list = JsonSerializer.Deserialize<List<MatchReminder>>(matchBytes, TellioJson.Default) ?? [];
                _matches = Current(list);
            }
            catch { }
        }

        var skipBytes = TellioStore.State.GetBytes(SkippedKey);
        if (skipBytes is not null)
        {
            try
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(skipBytes, TellioJson.Default) ?? new();
                _skipped = map.Where(kv => kv.Value + MatchGrace > now).ToDictionary(kv => kv.Key, kv => kv.Value);
            }
            catch { }
        }
    }

    private static bool BelongsToActive(ProgrammeReminder reminder) =>
        reminder.AccountID is null || reminder.AccountID == ActiveAccountID;

    public bool IsSet(long channelId, DateTimeOffset start) =>
        Reminders.Any(r => r.ChannelID == channelId && r.Start == start);

    public void Add(ProgrammeReminder reminder)
    {
        if (Reminders.Any(r => r.Id == reminder.Id)) return;
        if (reminder.AccountID is null) reminder.AccountID = ActiveAccountID;
        _allReminders.Add(reminder);
        _allReminders.Sort((a, b) => a.Start.CompareTo(b.Start));
        Save();
        Notify(nameof(Reminders));
        Notify(nameof(AllReminders));
    }

    public void Remove(ProgrammeReminder reminder)
    {
        var account = reminder.AccountID ?? ActiveAccountID;
        _allReminders.RemoveAll(r => r.Id == reminder.Id && (r.AccountID == account || r.AccountID is null));
        Save();
        Notify(nameof(Reminders));
        Notify(nameof(AllReminders));
    }

    public void Restore(IEnumerable<ProgrammeReminder> saved)
    {
        var now = DateTimeOffset.UtcNow;
        _allReminders = saved.Where(r => r.End > now).OrderBy(r => r.Start).ToList();
        Save();
        Notify(nameof(Reminders));
        Notify(nameof(AllReminders));
    }

    public void DismissDue() => Due = null;

    public bool IsSet(Fixture fixture) => _matches.Any(m => m.Id == fixture.Id);

    public void Add(Fixture fixture)
    {
        _skipped.Remove(fixture.Id);
        _matches.RemoveAll(m => m.Id == fixture.Id);
        _matches = Current(_matches.Concat([MatchReminder.Create(fixture)]));
        SaveMatches();
        Notify(nameof(Matches));
    }

    public void Remove(Fixture fixture)
    {
        var reminder = _matches.FirstOrDefault(m => m.Id == fixture.Id);
        if (reminder is null) return;
        if (reminder.Automatic) _skipped[fixture.Id] = reminder.Start;
        _matches.RemoveAll(m => m.Id == fixture.Id);
        SaveMatches();
        Notify(nameof(Matches));
    }

    public void Toggle(Fixture fixture)
    {
        if (IsSet(fixture)) Remove(fixture);
        else Add(fixture);
    }

    public void RestoreMatches(IEnumerable<MatchReminder> saved)
    {
        _matches = Current(saved);
        SaveMatches();
        Notify(nameof(Matches));
    }

    public void DismissDueMatch() => DueMatch = null;

    public void Open(MatchReminder reminder)
    {
        MatchToOpen = LiveScores.Shared.GetFixture(reminder.Id) ?? reminder.Fixture;
    }

    public void Opened(string matchId)
    {
        if (DueMatch?.Id == matchId) DueMatch = null;
        if (_matches.RemoveAll(m => m.Id == matchId) > 0)
        {
            SaveMatches();
            Notify(nameof(Matches));
        }
    }

    public Fixture? TakeMatchToOpen()
    {
        var next = MatchToOpen;
        MatchToOpen = null;
        return next;
    }

    public void FixturesLoaded(IReadOnlyList<Fixture> fixtures, ISet<string> teams)
    {
        var fresh = new Dictionary<string, Fixture>();
        foreach (var f in fixtures) fresh.TryAdd(f.Id, f);

        var updated = _matches
            .Select(r => fresh.TryGetValue(r.Id, out var f) ? MatchReminder.Create(f, r.Automatic) : r)
            .Where(r => !(r.Automatic && (!RemindTeamMatches || !teams.Overlaps(r.Fixture.Followed))))
            .ToList();

        if (RemindTeamMatches)
        {
            var earliest = DateTimeOffset.UtcNow + Lead;
            var known = updated.Select(r => r.Id).ToHashSet();
            foreach (var fixture in fixtures)
            {
                if (fixture.Date > earliest && fixture.Followed.Count > 0
                    && !known.Contains(fixture.Id) && !_skipped.ContainsKey(fixture.Id))
                {
                    updated.Add(MatchReminder.Create(fixture, automatic: true));
                }
            }
        }

        updated = Current(updated);
        if (updated.SequenceEqual(_matches)) return;
        _matches = updated;
        SaveMatches();
        Notify(nameof(Matches));
    }

    public void TeamMatchesSettingChanged(ISet<string> teams)
    {
        if (!RemindTeamMatches) _skipped.Clear();
        FixturesLoaded(LiveScores.Shared.TrackedFixtures, teams);
    }

    public async Task RunAsync(Action<Action> dispatchToUi, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            dispatchToUi(Check);
            try { await Task.Delay(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    public void Check()
    {
        var now = DateTimeOffset.UtcNow;
        var soon = now + Lead;
        int beforeProg = _allReminders.Count;
        int beforeMatch = _matches.Count;

        _allReminders.RemoveAll(r => r.End <= now);
        _matches = Current(_matches);

        if (Due is null && DueMatch is null)
        {
            var programme = _allReminders.FirstOrDefault(r => BelongsToActive(r) && r.Start <= soon);
            var match = _matches.FirstOrDefault(m => m.Start <= soon);
            if (programme is not null && (match is null || programme.Start <= match.Start))
            {
                Due = programme;
                _allReminders.RemoveAll(r => r.Id == programme.Id && r.AccountID == programme.AccountID);
            }
            else if (match is not null)
            {
                DueMatch = match;
                _matches.RemoveAll(m => m.Id == match.Id);
            }
        }

        if (_allReminders.Count != beforeProg || Due is not null)
        {
            Save();
            Notify(nameof(Reminders));
            Notify(nameof(AllReminders));
        }
        if (_matches.Count != beforeMatch || DueMatch is not null)
        {
            SaveMatches();
            Notify(nameof(Matches));
        }
    }

    private static List<MatchReminder> Current(IEnumerable<MatchReminder> reminders)
    {
        var cutoff = DateTimeOffset.UtcNow - MatchGrace;
        return reminders
            .Where(r => r.Start > cutoff)
            .OrderBy(r => r.Start)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .ToList();
    }

    private void Save()
    {
        TellioStore.State.SetBytes(StorageKey, JsonSerializer.SerializeToUtf8Bytes(_allReminders, TellioJson.Default));
    }

    private void SaveMatches()
    {
        var cutoff = DateTimeOffset.UtcNow - MatchGrace;
        _skipped = _skipped.Where(kv => kv.Value > cutoff).ToDictionary(kv => kv.Key, kv => kv.Value);
        TellioStore.State.SetBytes(MatchesKey, JsonSerializer.SerializeToUtf8Bytes(_matches, TellioJson.Default));
        TellioStore.State.SetBytes(SkippedKey, JsonSerializer.SerializeToUtf8Bytes(_skipped, TellioJson.Default));
    }

    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
