using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Integra.Services;

/// <summary>
/// Raises <see cref="Changed"/> when Windows' list of installed programs changes. Apps that update themselves (Discord, Chrome,
/// Epic) rewrite their entry there, so this is how Integra hears about those updates without polling. Steam's entry does not
/// change when its client updates, so Steam's listed version stays the one its setup wrote.
///
/// Changes arrive in bursts while a setup runs, so <see cref="Changed"/> fires once things have been quiet for
/// <see cref="Quiet"/>. It is raised on a background thread. Dispose stops watching.
/// </summary>
public sealed class UninstallWatcher : IDisposable
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const uint NotifyName = 0x1, NotifyLastSet = 0x4;
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);

    private readonly ManualResetEvent _stop = new(false);
    private readonly Thread _thread;
    private readonly Timer _debounce;

    public event EventHandler? Changed;

    public UninstallWatcher()
    {
        _debounce = new Timer(_ => Changed?.Invoke(this, EventArgs.Empty));
        // Asynchronous registry notifications are tied to the thread that asked for them, so one thread lives for the watch.
        _thread = new Thread(Watch) { IsBackground = true, Name = "Integra uninstall-list watcher" };
        _thread.Start();
    }

    private void Watch()
    {
        var keys = new List<RegistryKey>();
        var signals = new List<AutoResetEvent>();
        try
        {
            foreach (var (hive, view) in new[]
                     {
                         (RegistryHive.CurrentUser, RegistryView.Default),
                         (RegistryHive.LocalMachine, RegistryView.Registry64),
                         (RegistryHive.LocalMachine, RegistryView.Registry32),
                     })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    if (baseKey.OpenSubKey(UninstallKey) is not { } key) continue;
                    var signal = new AutoResetEvent(false);
                    if (!Arm(key, signal)) { key.Dispose(); signal.Dispose(); continue; }
                    keys.Add(key);
                    signals.Add(signal);
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
                {
                    // A list Windows won't let Integra read just isn't watched.
                }
            }
            if (keys.Count == 0) return;

            var handles = signals.Cast<WaitHandle>().Prepend(_stop).ToArray();
            while (true)
            {
                var hit = WaitHandle.WaitAny(handles);
                if (hit == 0) return;
                var i = hit - 1;
                if (!Arm(keys[i], signals[i])) return;
                _debounce.Change(Quiet, Timeout.InfiniteTimeSpan);
            }
        }
        finally
        {
            foreach (var k in keys) k.Dispose();
            foreach (var s in signals) s.Dispose();
        }
    }

    private static bool Arm(RegistryKey key, AutoResetEvent signal) =>
        RegNotifyChangeKeyValue(key.Handle, true, NotifyName | NotifyLastSet, signal.SafeWaitHandle, true) == 0;

    public void Dispose()
    {
        _stop.Set();
        _debounce.Dispose();
    }

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int RegNotifyChangeKeyValue(
        SafeRegistryHandle hKey, bool bWatchSubtree, uint dwNotifyFilter, SafeWaitHandle hEvent, bool fAsynchronous);
}
