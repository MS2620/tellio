using System.ComponentModel;
using Tellio.Core.Infrastructure;
using Tellio.Core.Services;
using Tellio.Core.Storage;

namespace Tellio.Core.Domain;

public sealed class AppSettings : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private string _ownTmdbToken;
    private XtreamAccount _xtream;
    private List<XtreamAccount> _xtreamAccounts;
    private List<AddonEntry> _addons;
    private Preferences _prefs;

    public static string BuiltInTmdbToken => BuildMetadata.BuiltInTmdbToken;

    public AppSettings()
    {
        _ownTmdbToken = TellioStore.Secrets.GetString("tmdbToken") ?? "";
        TellioStore.Secrets.SetBytes("realDebridKey", null);

        var active = TellioStore.Secrets.GetCodable<XtreamAccount>("xtream") ?? new XtreamAccount();
        var accounts = TellioStore.Secrets.GetCodable<List<XtreamAccount>>("xtreamAccounts") ?? [];
        if (accounts.Count == 0 && active.IsConfigured) accounts = [active];

        _xtream = active;
        _xtreamAccounts = accounts;

        TellioStore.Secrets.SetCodable("xtream", active);
        TellioStore.Secrets.SetCodable("xtreamAccounts", accounts);
        ReminderStore.ActiveAccountID = active.IsConfigured ? active.Id : null;
        _addons = TellioStore.Secrets.GetCodable<List<AddonEntry>>("addons") ?? [];

        bool freshInstall = !Preferences.HasSaved;
        _prefs = Preferences.Load();
        ApplyRuntimePreferences(_prefs);

        if (!freshInstall && !_prefs.SetupDone && (active.IsConfigured || _addons.Count > 0
            || _prefs.MyList.Count > 0 || _prefs.FavouriteTeams.Count > 0))
        {
            _prefs.SetupDone = true;
            _prefs.Save();
        }

        int hours = _prefs.EpgRefreshHours;
        XtreamCache.Shared.Configure(hours);
        SportsGuide.Shared.Configure(hours);
        M3UGuide.Shared.Configure(hours);
    }

    public string OwnTmdbToken
    {
        get => _ownTmdbToken;
        set
        {
            if (_ownTmdbToken == value) return;
            _ownTmdbToken = value;
            TellioStore.Secrets.SetString("tmdbToken", value);
            Notify(nameof(OwnTmdbToken));
            Notify(nameof(TmdbToken));
            Notify(nameof(UsingBuiltInTmdb));
        }
    }

    public string TmdbToken
    {
        get => string.IsNullOrEmpty(_ownTmdbToken) ? BuiltInTmdbToken : _ownTmdbToken;
        set => OwnTmdbToken = value;
    }

    public bool UsingBuiltInTmdb => string.IsNullOrEmpty(_ownTmdbToken) && !string.IsNullOrEmpty(BuiltInTmdbToken);

    public XtreamAccount Xtream
    {
        get => _xtream;
        set
        {
            _xtream = value;
            TellioStore.Secrets.SetCodable("xtream", value);
            if (value.IsConfigured)
            {
                int idx = _xtreamAccounts.FindIndex(a => a.Id == value.Id);
                if (idx >= 0)
                {
                    if (_xtreamAccounts[idx] != value)
                    {
                        _xtreamAccounts[idx] = value;
                        TellioStore.Secrets.SetCodable("xtreamAccounts", _xtreamAccounts);
                    }
                }
                else
                {
                    _xtreamAccounts.Add(value);
                    TellioStore.Secrets.SetCodable("xtreamAccounts", _xtreamAccounts);
                }
            }
            Notify(nameof(Xtream));
            Notify(nameof(XtreamAccounts));
        }
    }

    public List<XtreamAccount> XtreamAccounts
    {
        get => _xtreamAccounts;
        set
        {
            _xtreamAccounts = value;
            TellioStore.Secrets.SetCodable("xtreamAccounts", value);
            Notify(nameof(XtreamAccounts));
        }
    }

    public List<AddonEntry> Addons
    {
        get => _addons;
        set
        {
            _addons = value;
            TellioStore.Secrets.SetCodable("addons", value);
            Notify(nameof(Addons));
            Notify(nameof(EnabledAddons));
        }
    }

    public IReadOnlyList<AddonEntry> EnabledAddons => _addons.Where(a => a.Enabled).ToList();

    public IReadOnlyList<AddonEntry> AddonsFor(AddonUse use) => _addons.Where(a => a.IsUsed(use)).ToList();

    public Preferences Prefs
    {
        get => _prefs;
        set
        {
            var old = _prefs;
            _prefs = value;
            _prefs.Save();
            ApplyRuntimePreferences(_prefs);

            if (_prefs.RemindTeamMatches != old.RemindTeamMatches
                || !_prefs.FavouriteTeams.SequenceEqual(old.FavouriteTeams))
            {
                var teams = _prefs.FavouriteTeams.Select(t => t.Name).ToHashSet();
                ReminderStore.Shared.TeamMatchesSettingChanged(teams);
            }
            if (_prefs.EpgRefreshHours != old.EpgRefreshHours)
            {
                XtreamCache.Shared.Configure(_prefs.EpgRefreshHours);
                SportsGuide.Shared.Configure(_prefs.EpgRefreshHours);
                M3UGuide.Shared.Configure(_prefs.EpgRefreshHours);
            }
            Notify(nameof(Prefs));
            Notify(nameof(HomeRowOrder));
            Notify(nameof(VisibleHomeRows));
        }
    }

    public void UpdatePrefs(Action<Preferences> mutate)
    {
        var copy = _prefs.DeepCopy();
        mutate(copy);
        Prefs = copy;
    }

    public TMDBClient Tmdb => new(TmdbToken, _prefs.CatalogueLanguageInUse, _prefs.TmdbRegion);

    public XtreamClient XtreamClient => new(_xtream, _prefs.IptvUserAgent);

    public void NoteManifest(AddonManifest manifest, string addonId)
    {
        var uses = OfferedUses(manifest);
        int idx = _addons.FindIndex(a => a.Id == addonId);
        if (idx < 0) return;
        if (_addons[idx].DetectedUses is { } existing && existing.SetEquals(uses)) return;
        var next = _addons.ToList();
        next[idx] = next[idx] with { DetectedUses = uses };
        Addons = next;
    }

    public async Task DetectAddonUsesAsync(CancellationToken ct = default)
    {
        foreach (var addon in _addons.ToList())
        {
            if (!Uri.TryCreate(addon.ManifestURL, UriKind.Absolute, out var uri)) continue;
            var manifest = await AddonManifests.Shared.GetManifestAsync(uri, ct).ConfigureAwait(false);
            if (manifest is not null) NoteManifest(manifest, addon.Id);
        }
    }

    public static HashSet<AddonUse> OfferedUses(AddonManifest manifest)
    {
        var stated = manifest.Types ?? [];
        IEnumerable<string> types = stated.Count > 0 ? stated : (manifest.Catalogs ?? []).Select(c => c.Type);
        var uses = types.Select(t => t.ToLowerInvariant() switch
        {
            "movie" => AddonUse.Movies,
            "series" or "anime" => AddonUse.Series,
            _ => AddonUse.Live
        }).ToHashSet();
        return uses.Count == 0 ? [AddonUse.Movies, AddonUse.Series, AddonUse.Live] : uses;
    }

    public void AddAccount(XtreamAccount account, bool use = false)
    {
        var list = _xtreamAccounts.ToList();
        int idx = list.FindIndex(a => a.Id == account.Id);
        if (idx >= 0) list[idx] = account;
        else list.Add(account);
        XtreamAccounts = list;

        if (use || !_xtream.IsConfigured || _xtream.Id == account.Id)
            SwitchAccount(account.Id);
    }

    public void UpdateAccount(XtreamAccount account)
    {
        if (_xtream.Id == account.Id)
        {
            Xtream = account;
        }
        else
        {
            int idx = _xtreamAccounts.FindIndex(a => a.Id == account.Id);
            if (idx >= 0)
            {
                var list = _xtreamAccounts.ToList();
                list[idx] = account;
                XtreamAccounts = list;
            }
        }
    }

    public void RemoveAccount(string id)
    {
        XtreamAccounts = _xtreamAccounts.Where(a => a.Id != id).ToList();
        UpdatePrefs(p => p.LiveAccountStates.Remove(id));
        if (_xtream.Id != id) return;

        if (_xtreamAccounts.FirstOrDefault() is { } next)
        {
            SwitchAccount(next.Id, saveCurrent: false);
        }
        else
        {
            Xtream = new XtreamAccount();
            ReminderStore.ActiveAccountID = null;
        }
    }

    public void SwitchAccount(string id, bool saveCurrent = true)
    {
        var account = _xtreamAccounts.FirstOrDefault(a => a.Id == id);
        if (account is null) return;
        if (account.Id == _xtream.Id && _xtream.IsConfigured)
        {
            Xtream = account;
            return;
        }

        UpdatePrefs(updated =>
        {
            if (_xtream.IsConfigured)
            {
                if (saveCurrent) updated.LiveAccountStates[_xtream.Id] = updated.LiveState;
                updated.RestoreLiveState(updated.LiveAccountStates.GetValueOrDefault(account.Id) ?? new LiveAccountState());
            }
            else if (updated.LiveAccountStates.TryGetValue(account.Id, out var saved))
            {
                updated.RestoreLiveState(saved);
            }
            updated.LiveAccountStates.Remove(account.Id);
        });

        Xtream = account;
        ReminderStore.ActiveAccountID = account.Id;
        _ = XtreamCache.Shared.ClearGuideAsync();
        SportsGuide.Shared.Clear();
    }

    public bool IsVisible(XtreamChannel channel)
    {
        if (_prefs.HiddenChannelIDs.Contains(channel.Id)) return false;
        if (channel.CategoryID is not null && _prefs.HiddenCategoryIDs.Contains(channel.CategoryID)) return false;
        return true;
    }

    public IReadOnlyList<HomeRow> HomeRowOrder
    {
        get
        {
            var rows = _prefs.HomeRows
                .Select(OptionLabels.ParseHomeRow)
                .Where(r => r.HasValue)
                .Select(r => r!.Value)
                .ToList();
            foreach (var r in Enum.GetValues<HomeRow>())
            {
                if (!rows.Contains(r)) rows.Add(r);
            }
            return rows;
        }
    }

    public IReadOnlyList<HomeRow> VisibleHomeRows =>
        HomeRowOrder.Where(r => !_prefs.HiddenHomeRows.Contains(r.WireValue())).ToList();

    public void DeleteAllConnections()
    {
        TmdbToken = "";
        XtreamAccounts = [];
        Xtream = new XtreamAccount();
        Addons = [];
        _ = XtreamCache.Shared.ClearGuideAsync();
        SportsGuide.Shared.Clear();
    }

    private static void ApplyRuntimePreferences(Preferences p)
    {
        QualitySort.ActiveCategoryIDs = p.QualitySortCategoryIDs;
        QualitySort.ActiveCustomNames = p.ChannelNames;
        ReminderStore.LeadMinutes = p.ReminderLeadMinutes;
        ReminderStore.RemindTeamMatches = p.RemindTeamMatches;
    }

    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
