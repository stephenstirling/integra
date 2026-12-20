using Integra.Models;

namespace Integra.Services;

public sealed class SettingsService
{
    private AppSettings _settings;

    public SettingsService()
    {
        _settings = JsonFile.Load(AppPaths.SettingsFile, () => new AppSettings());
        if (_settings.CheckIntervalHours != 12 && _settings.CheckIntervalHours != 24)
            _settings.CheckIntervalHours = 24;
        if (!_settings.AutoUpdateDefaultApplied)
        {
            _settings.AutoUpdate = true;
            _settings.AutoUpdateDefaultApplied = true;
            JsonFile.Save(AppPaths.SettingsFile, _settings);
        }
        if (!_settings.StartupDefaultApplied)
        {
            _settings.StartWithWindows = true;
            _settings.StartMinimized = true;
            _settings.StartupDefaultApplied = true;
            StartupDefaultJustApplied = true;
            JsonFile.Save(AppPaths.SettingsFile, _settings);
        }
        _settings.SkippedUpdateVersions ??= new(StringComparer.OrdinalIgnoreCase);
        _settings.DeferredUpdateVersions ??= new(StringComparer.OrdinalIgnoreCase);
        _settings.DeferredUpdatesUntilUtc ??= new(StringComparer.OrdinalIgnoreCase);
        _settings.KeptApps ??= new();
        _settings.ThirdPartyAutoUpdateApps = new(_settings.ThirdPartyAutoUpdateApps ?? new(), StringComparer.OrdinalIgnoreCase);
        _settings.ThirdPartyAutoUpdateFailures = new(_settings.ThirdPartyAutoUpdateFailures ?? new(), StringComparer.OrdinalIgnoreCase);
    }

    public AppSettings Current => _settings;

    /// <summary>True on the run that switched start-with-Windows on by default; the app then registers the startup entry.</summary>
    public bool StartupDefaultJustApplied { get; }

    public event EventHandler? Changed;

    public void Update(Action<AppSettings> change)
    {
        change(_settings);
        JsonFile.Save(AppPaths.SettingsFile, _settings);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

public sealed class InstallStore
{
    private readonly Dictionary<string, InstallRecord> _records;

    public InstallStore()
    {
        var list = JsonFile.Load(AppPaths.InstalledFile, () => new List<InstallRecord>());
        foreach (var record in list)
            record.History ??= new List<InstallHistoryEntry>();
        _records = list.Where(r => !string.IsNullOrWhiteSpace(r.Id))
                       .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
                       .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Raised after a record is added, replaced or removed.</summary>
    public event EventHandler? Changed;

    public InstallRecord? Get(string id) => _records.TryGetValue(id, out var r) ? r : null;

    public void Set(InstallRecord record)
    {
        _records[record.Id] = record;
        Save();
    }

    public void Remove(string id)
    {
        if (_records.Remove(id)) Save();
    }

    private void Save()
    {
        JsonFile.Save(AppPaths.InstalledFile, _records.Values.ToList());
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
