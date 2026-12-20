using Integra.Services;
using Integra.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Integra.Shell;

/// <summary>
/// Shows Windows notifications for what needs the person (updates Integra won't install itself, apps that need repair)
/// and for what automatic updates did, as <see cref="NotificationPlanner"/> decides. A click or button press comes back
/// through <see cref="Invoked"/> with the action, on the UI thread.
/// </summary>
public sealed class Notifications : IDisposable
{
    private readonly SuiteManager _suite;
    private readonly DispatcherQueue _ui;
    private bool _registered;

    /// <summary>Action and app id from a notification the person clicked.</summary>
    public event Action<string, string>? Invoked;

    public Notifications(SuiteManager suite, DispatcherQueue ui)
    {
        _suite = suite;
        _ui = ui;
        try
        {
            // The handler must be attached before Register, or a click that started Integra is lost.
            AppNotificationManager.Default.NotificationInvoked += OnInvoked;
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            // Notifications turned off by policy or unavailable: Integra works without them.
        }
        suite.AttentionChanged += (_, _) => Review();
        suite.AutoUpdatesFinished += (_, report) =>
        {
            // Said after the updates ran, never before, and without a sound.
            if (NotificationPlanner.AfterAutomaticUpdates(report.Updated, report.Failed) is { } request) Show(request, quiet: true);
        };
    }

    /// <summary>The action in a notification-activation's arguments (Integra started or reached by a click).</summary>
    public static (string Action, string AppId)? Parse(IDictionary<string, string> arguments) =>
        arguments.TryGetValue("action", out var action)
            ? (action, arguments.TryGetValue("app", out var app) ? app : "")
            : null;

    private void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        if (Parse(args.Arguments) is { } choice)
            _ui.TryEnqueue(() => Invoked?.Invoke(choice.Action, choice.AppId));
    }

    private void Review()
    {
        if (!_suite.StartupDone) return;
        var settings = _suite.Settings;
        var updates = _suite.UpdatesNeedingYou
            .Where(a => a.Latest is not null)
            .Select(a => new NotificationPlanner.PendingUpdate(a.Id, a.Name, a.Latest!.Version));
        var repairs = _suite.NeedingRepair
            .Select(a => new NotificationPlanner.PendingRepair(a.Id, a.Name, a.Entry.Tool?.RequiresProgram ?? ""));
        var failing = _suite.HasCheckMessage
            ? new NotificationPlanner.ChecksFailing(_suite.CheckProblemTitle, _suite.CheckMessage!, settings.Current.LastCheckedUtc, DateTimeOffset.UtcNow)
            : null;
        var (show, remember) = NotificationPlanner.Plan(updates, repairs, settings.Current.NotifiedKeys, failing);

        if (!remember.SequenceEqual(settings.Current.NotifiedKeys))
            settings.Update(s => s.NotifiedKeys = remember.ToList());
        foreach (var request in show) Show(request);
    }

    private void Show(NotificationRequest request, bool quiet = false)
    {
        if (!_registered || !_suite.Settings.Current.ShowNotifications) return;
        try
        {
            var builder = new AppNotificationBuilder().AddArgument("action", request.Action);
            if (quiet) builder.MuteAudio();
            if (request.AppId.Length > 0) builder.AddArgument("app", request.AppId);
            builder.AddText(request.Title).AddText(request.Body);
            if (request.Action != "open")
            {
                var button = new AppNotificationButton(request.ActionLabel).AddArgument("action", request.Action);
                if (request.AppId.Length > 0) button.AddArgument("app", request.AppId);
                builder.AddButton(button);
            }
            builder.AddButton(new AppNotificationButton("Open Integra").AddArgument("action", "open"));
            AppNotificationManager.Default.Show(builder.BuildNotification());
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Windows refused this one (Focus assist, notifications off for Integra): nothing to do.
        }
    }

    /// <summary>Stops showing notifications. The registration stays, so a notification still in Action Center starts Integra.</summary>
    public void Dispose()
    {
        if (!_registered) return;
        _registered = false;
        AppNotificationManager.Default.NotificationInvoked -= OnInvoked;
    }
}
