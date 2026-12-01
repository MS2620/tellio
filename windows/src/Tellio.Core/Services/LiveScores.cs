using System.ComponentModel;
using Tellio.Core.Domain;

namespace Tellio.Core.Services;

public sealed class LiveScores : INotifyPropertyChanged
{
    public static LiveScores Shared { get; } = new();

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(5);

    public event PropertyChangedEventHandler? PropertyChanged;

    private readonly Dictionary<string, FixtureScore> _scores = new();
    private Dictionary<string, Fixture> _tracked = new();
    private DateTimeOffset _lastRefresh = DateTimeOffset.MinValue;

    public IReadOnlyDictionary<string, FixtureScore> Scores => _scores;

    public FixtureScore? Score(Fixture fixture) =>
        _scores.GetValueOrDefault(fixture.Id) ?? fixture.Score;

    public void Track(IReadOnlyList<Fixture> fixtures)
    {
        var cutoff = DateTimeOffset.UtcNow - KeepFor;
        _tracked = _tracked.Where(kv => kv.Value.LastsUntil > cutoff).ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var f in fixtures)
        {
            if (f.LastsUntil <= cutoff) continue;
            _tracked[f.Id] = f;
            if (f.Score is not null && !_scores.ContainsKey(f.Id))
                _scores[f.Id] = f.Score;
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Scores)));
    }

    public List<Fixture> UpcomingFixtures
    {
        get
        {
            var now = DateTimeOffset.UtcNow;
            var endOfTomorrow = new DateTimeOffset(DateTimeOffset.Now.Date.AddDays(2), DateTimeOffset.Now.Offset);
            return _tracked.Values
                .Where(f => f.Followed.Count > 0 && f.GuideTime > now && f.GuideTime < endOfTomorrow)
                .OrderBy(f => f.GuideTime)
                .ToList();
        }
    }

    public List<Fixture> RecentFixtures(ISet<string> excludingIds)
    {
        var cutoff = DateTimeOffset.UtcNow - KeepFor;
        var now = DateTimeOffset.UtcNow;
        return _tracked.Values.Where(f => !excludingIds.Contains(f.Id) && f.LastsUntil > cutoff && f.Date <= now).ToList();
    }

    public List<Fixture> LiveFixtures =>
        UnderWay.Where(f => f.Followed.Count > 0 && (Score(f)?.Phase is not null || f.Date <= DateTimeOffset.UtcNow))
            .OrderBy(f => f.Date)
            .ToList();

    public Fixture? GetFixture(string id) => _tracked.GetValueOrDefault(id);

    public List<Fixture> TrackedFixtures => _tracked.Values.ToList();

    private List<Fixture> UnderWay
    {
        get
        {
            var now = DateTimeOffset.UtcNow;
            var cutoff = now - KeepFor;
            return _tracked.Values
                .Where(f => !f.IsRace && f.Date <= now.AddSeconds(60) && f.LastsUntil > cutoff && Score(f)?.Phase != FixtureScore.PhaseKind.Finished)
                .ToList();
        }
    }

    public async Task RunAsync(Action<Action> dispatchToUi, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await RefreshIfDueAsync(dispatchToUi, ct).ConfigureAwait(false);
            try { await Task.Delay(RefreshInterval, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task RefreshIfDueAsync(Action<Action> dispatchToUi, CancellationToken ct)
    {
        var games = UnderWay;
        if (games.Count == 0 || DateTimeOffset.UtcNow - _lastRefresh < RefreshInterval - TimeSpan.FromSeconds(2))
            return;
        _lastRefresh = DateTimeOffset.UtcNow;
        var fresh = await new ESPNClient().LiveScoresAsync(games, ct).ConfigureAwait(false);
        if (fresh.Count == 0) return;
        dispatchToUi(() =>
        {
            foreach (var (id, score) in fresh) _scores[id] = score;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Scores)));
        });
    }
}
