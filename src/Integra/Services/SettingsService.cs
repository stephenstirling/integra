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
        var list = Load();
        foreach (var record in list)
            record.History ??= new List<InstallHistoryEntry>();
        _records = list.Where(r => !string.IsNullOrWhiteSpace(r.Id))
                       .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
                       .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The list, or its backup copy when the list is missing or damaged. Whichever was good is written to both files.</summary>
    private static List<InstallRecord> Load()
    {
        if (TryLoad(AppPaths.InstalledFile) is { } list)
        {
            if (TryLoad(AppPaths.InstalledBackupFile) is not { } copy || !Same(list, copy)) JsonFile.Save(AppPaths.InstalledBackupFile, list);
            return list;
        }
        if (TryLoad(AppPaths.InstalledBackupFile) is not { } backup) return [];
        StartupDiagnostics.Write("installed.json was missing or damaged, so Integra used its backup copy.");
        JsonFile.Save(AppPaths.InstalledFile, backup);
        return backup;
    }

    private static List<InstallRecord>? TryLoad(string path) =>
        JsonFile.TryLoad<List<InstallRecord>>(path, out var list) && !list.Contains(null!) ? list : null;

    private static bool Same(List<InstallRecord> a, List<InstallRecord> b) =>
        System.Text.Json.JsonSerializer.Serialize(a, JsonFile.Options) == System.Text.Json.JsonSerializer.Serialize(b, JsonFile.Options);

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
        var list = _records.Values.ToList();
        JsonFile.Save(AppPaths.InstalledFile, list);
        JsonFile.Save(AppPaths.InstalledBackupFile, list);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
