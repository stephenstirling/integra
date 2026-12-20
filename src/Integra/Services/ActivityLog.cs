using System.Text.Json.Serialization;

namespace Integra.Services;

public enum ActivityKind
{
    Installed,
    Updated,
    Repaired,
    Uninstalled,
    RolledBack,
    /// <summary>The app updated itself (Discord, Chrome), or someone updated it outside Integra.</summary>
    UpdatedItself,
    /// <summary>The program a tool changes undid the change (Discord dropping Vencord).</summary>
    NeedsRepair,
    /// <summary>Release now started the app's release workflow on GitHub.</summary>
    ReleaseStarted,
}

/// <summary>One thing that happened to an app. A failed attempt has <see cref="Error"/> set.</summary>
public sealed class ActivityEntry
{
    public DateTimeOffset When { get; set; }
    public string AppId { get; set; } = "";
    public string AppName { get; set; } = "";
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ActivityKind Kind { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    /// <summary>Done by Integra on its own (automatic updates), not by a click.</summary>
    public bool Automatic { get; set; }
    public string? Error { get; set; }

    [JsonIgnore] public bool Failed => Error is not null;

    /// <summary>"Porta 0.3.0 → 0.3.1", "Vencord", "VLC media player 3.0.21".</summary>
    [JsonIgnore]
    public string Headline => (From, To) switch
    {
        ({ Length: > 0 } f, { Length: > 0 } t) when f != t => $"{AppName} {f} → {t}",
        (_, { Length: > 0 } t) => $"{AppName} {t}",
        ({ Length: > 0 } f, _) => $"{AppName} {f}",
        _ => AppName,
    };

    /// <summary>The attempt as a noun, for "… failed": "Update", "Install".</summary>
    [JsonIgnore]
    public string Attempt => Kind switch
    {
        ActivityKind.Installed => "Install",
        ActivityKind.Updated => "Update",
        ActivityKind.Repaired => "Repair",
        ActivityKind.Uninstalled => "Uninstall",
        ActivityKind.RolledBack => "Rollback",
        _ => Kind.ToString(),
    };

        /// <summary>What happened, in a few words: "Updated automatically", "Update failed: the setup was busy".</summary>
    [JsonIgnore]
    public string Description
    {
        get
        {
            if (Error is not null) return $"{(Automatic ? "Automatic " + Attempt.ToLowerInvariant() : Attempt)} failed: {Error}";
            return Kind switch
            {
                ActivityKind.Installed => "Installed",
                ActivityKind.Updated => Automatic ? "Updated automatically" : "Updated",
                ActivityKind.Repaired => "Repaired",
                ActivityKind.Uninstalled => "Uninstalled",
                ActivityKind.RolledBack => "Rolled back",
                ActivityKind.UpdatedItself => "Updated outside Integra",
                ActivityKind.NeedsRepair => "Removed by the program it changes; needs repair",
                ActivityKind.ReleaseStarted => "Release started on GitHub",
                _ => Kind.ToString(),
            };
        }
    }
}

/// <summary>
/// The record of what Integra did to each app and what the apps did themselves, newest first, in activity.json beside the
/// settings. Keeps the newest <see cref="MaxEntries"/>. Thread-safe; a write that fails is dropped (history is a convenience).
/// </summary>
public sealed class ActivityLog
{
    public const int MaxEntries = 500;
    private readonly string _path;
    private readonly object _gate = new();
    private List<ActivityEntry> _entries;

    public event EventHandler? Changed;

    public ActivityLog(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.Root, "activity.json");
        _entries = JsonFile.Load(_path, () => new List<ActivityEntry>());
        _entries = _entries.OrderByDescending(e => e.When).Take(MaxEntries).ToList();
    }

    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    public IReadOnlyList<ActivityEntry> Recent(int count)
    {
        lock (_gate) return _entries.Take(count).ToList();
    }

    public void Add(ActivityEntry entry)
    {
        if (entry.When == default) entry.When = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > MaxEntries) _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
            try { JsonFile.Save(_path, _entries); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            try { JsonFile.Save(_path, _entries); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
