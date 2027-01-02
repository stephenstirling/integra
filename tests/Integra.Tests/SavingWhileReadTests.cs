using System.Diagnostics;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>Windows won't replace a file that another program has open, as Arca has while it reads installed.json. Nothing may be forgotten for it.</summary>
public sealed class SavingWhileReadTests : IDisposable
{
    private readonly string _work = Directory.CreateTempSubdirectory("integra-saving-").FullName, _root = AppPaths.Root;
    private readonly TimeSpan _rest = JsonFile.Rest;
    private Process? _reader;

    public SavingWhileReadTests()
    {
        AppPaths.Root = _work;
        JsonFile.Rest = TimeSpan.FromMilliseconds(100);
    }

    public void Dispose()
    {
        StopReader();
        JsonFile.Flush();
        (AppPaths.Root, JsonFile.Rest) = (_root, _rest);
        Directory.Delete(_work, true);
    }

    private static InstallRecord App(int version) => new() { Id = "sample", Version = $"1.0.{version}", Kind = InstallKind.Portable, Path = @"C:\Sample\Sample.exe" };

    /// <summary>Another program, not this one: it opens the file over and over, as Arca does, and lets go for a moment in between.</summary>
    private void StartReader(string file, int holdMs, int letGoMs)
    {
        var up = Path.Combine(_work, "reading");
        var script = $"$n=0; while($true) {{ try {{ $f=[IO.File]::Open('{file}','Open','Read','Read'); if($n++ -eq 0) {{ [IO.File]::WriteAllText('{up}','') }}; Start-Sleep -Milliseconds {holdMs}; $f.Dispose() }} catch {{}}; Start-Sleep -Milliseconds {letGoMs} }}";
        _reader = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", script }, CreateNoWindow = true, UseShellExecute = false })!;
        Assert.True(SpinWait.SpinUntil(() => File.Exists(up), 30_000), "the reader didn't start");
    }

    private void StopReader()
    {
        if (_reader is null) return;
        _reader.Kill(); // the one started here
        _reader.WaitForExit();
        _reader.Dispose();
        _reader = null;
    }

    /// <summary>Without standing in the way of whoever writes it.</summary>
    private static string Read(string file)
    {
        using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    [Fact]
    public void Installs_and_settings_are_saved_while_another_program_reads_the_file_over_and_over()
    {
        var store = new InstallStore();
        store.Set(App(0));
        var settings = new SettingsService();
        StartReader(AppPaths.InstalledFile, holdMs: 60, letGoMs: 60);

        for (int i = 1; i <= 25; i++)
        {
            store.Set(App(i));
            settings.Update(s => s.LastSeenVersion = $"1.0.{i}");
            Thread.Sleep(30);
        }

        Assert.True(JsonFile.Flush());
        StopReader();
        Assert.Equal("1.0.25", new InstallStore().Get("sample")?.Version);
        Assert.Contains("1.0.25", File.ReadAllText(AppPaths.InstalledFile));
        Assert.Equal("1.0.25", new SettingsService().Current.LastSeenVersion);
    }

    [Fact]
    public void A_save_refused_for_longer_is_logged_doesnt_hold_up_the_window_and_is_made_later()
    {
        var store = new InstallStore();
        store.Set(App(0));
        var name = $"installed-{Guid.NewGuid():N}.json"; // the log is shared by every test
        var other = Path.Combine(_work, name);
        File.WriteAllText(other, "[]");
        using (new FileStream(other, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var clock = Stopwatch.StartNew();
            JsonFile.Save(other, new List<InstallRecord> { App(1) });
            Assert.True(clock.ElapsedMilliseconds < 1000, $"held up for {clock.ElapsedMilliseconds} ms");
            Assert.Equal("1.0.1", Assert.Single(JsonFile.Load(other, () => new List<InstallRecord>())).Version); // what is waiting, not what is on disk
            Assert.False(JsonFile.Flush());
            Assert.Equal("[]", File.ReadAllText(other));
            Assert.True(SpinWait.SpinUntil(() => Read(StartupDiagnostics.LogPath).Contains($"Couldn't save {name}"), 10_000), "not logged");
        }
        // No other save and no restart is needed.
        Assert.True(SpinWait.SpinUntil(() => Read(other).Contains("1.0.1"), 10_000), "never saved");
    }

    [Fact]
    public void A_list_that_is_locked_as_integra_starts_is_waited_for_and_not_taken_as_empty()
    {
        new InstallStore().Set(App(7));
        var hold = new FileStream(AppPaths.InstalledFile, FileMode.Open, FileAccess.Read, FileShare.None);
        var letGo = Task.Run(async () => { await Task.Delay(400); hold.Dispose(); });
        Assert.Equal("1.0.7", new InstallStore().Get("sample")?.Version);
        letGo.Wait();
    }

    // ----- the backup copy -----

    public static TheoryData<string?> Damage => new() { null, "", "null", "[{\"Id\":\"sam", "[null]", new string('\0', 300), "{}" };

    [Theory, MemberData(nameof(Damage))]
    public void A_missing_or_damaged_list_comes_back_from_its_backup_copy(string? left)
    {
        new InstallStore().Set(App(7));
        if (left is null) File.Delete(AppPaths.InstalledFile);
        else File.WriteAllText(AppPaths.InstalledFile, left);

        Assert.Equal("1.0.7", new InstallStore().Get("sample")?.Version);
        Assert.Contains("1.0.7", File.ReadAllText(AppPaths.InstalledFile)); // and the list itself is whole again
    }

    [Fact]
    public void A_damaged_backup_never_replaces_a_good_list_and_is_made_again()
    {
        new InstallStore().Set(App(7));
        File.WriteAllText(AppPaths.InstalledBackupFile, "[{");
        Assert.Equal("1.0.7", new InstallStore().Get("sample")?.Version);
        Assert.Contains("1.0.7", File.ReadAllText(AppPaths.InstalledBackupFile));
    }

    [Fact]
    public void A_list_from_before_gets_its_backup_as_integra_starts()
    {
        new InstallStore().Set(App(7));
        File.Delete(AppPaths.InstalledBackupFile);
        _ = new InstallStore();
        Assert.Contains("1.0.7", File.ReadAllText(AppPaths.InstalledBackupFile));
    }

    [Fact]
    public void An_app_that_was_removed_doesnt_come_back_and_there_is_only_one_backup()
    {
        var store = new InstallStore();
        store.Set(App(7));
        store.Remove("sample");
        File.Delete(AppPaths.InstalledFile);
        Assert.Null(new InstallStore().Get("sample"));
        Assert.Equal(["installed.backup.json", "installed.json"], Directory.GetFiles(_work).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void With_neither_file_integra_starts_with_an_empty_list() => Assert.Null(new InstallStore().Get("sample"));
}
