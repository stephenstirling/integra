namespace Integra.Models;

public enum AppFilter
{
    All,
    Installed,
    Updates,
    NotInstalled,
    ThirdParty,
}

/// <summary>Pure catalog filtering logic, kept independent of WinUI so it can be unit-tested.</summary>
public static class AppCatalogFilter
{
    public static bool Matches(
        string? query,
        AppFilter filter,
        string? name,
        string? description,
        string? publisher,
        bool isThirdParty,
        bool isInstalled,
        bool hasUpdate)
    {
        var categoryMatches = filter switch
        {
            AppFilter.Installed => isInstalled,
            AppFilter.Updates => hasUpdate,
            AppFilter.NotInstalled => !isInstalled,
            AppFilter.ThirdParty => isThirdParty,
            _ => true,
        };

        if (!categoryMatches) return false;
        if (string.IsNullOrWhiteSpace(query)) return true;

        var searchable = string.Join(' ', name, description, publisher);
        return query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .All(term => searchable.Contains(term, StringComparison.OrdinalIgnoreCase));
    }
}
