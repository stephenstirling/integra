namespace Integra.Services;

/// <summary>The search box in Settings: every word has to be found, in any order, in a setting's name, explanation or section.</summary>
public static class SettingsSearch
{
    public static bool Matches(string query, params string[] texts)
    {
        var all = Plain(string.Join(" ", texts));
        return Plain(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => all.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    public static string Summary(int found, string query) => found switch
    {
        0 => $"No settings match “{query.Trim()}”",
        1 => $"1 setting matches “{query.Trim()}”",
        _ => $"{found} settings match “{query.Trim()}”",
    };

    private static string Plain(string text) => text.Replace('’', '\'').Replace('-', ' ');
}

/// <summary>Whether opening the Updates page looks for new versions. A look never installs, and never delays the regular check.</summary>
public static class PageCheck
{
    public static readonly TimeSpan After = TimeSpan.FromMinutes(15);

    public static bool IsDue(DateTimeOffset? lastCheck, DateTimeOffset? lastLook, DateTimeOffset now)
    {
        var last = lastCheck > lastLook || lastLook is null ? lastCheck : lastLook;
        return last is null || now - last >= After || last > now; // a clock set back must not stop it for good
    }
}
