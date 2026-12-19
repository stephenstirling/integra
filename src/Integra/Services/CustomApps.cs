using Integra.Models;

namespace Integra.Services;

/// <summary>Turns apps the person added from winget into catalog entries shown with the third-party apps.</summary>
public static class CustomApps
{
    public const string IdPrefix = "winget-";

    /// <summary>Catalog id for a winget package: safe in file names (icons are saved as &lt;id&gt;.png).</summary>
    public static string IdFor(string wingetId) => IdPrefix + wingetId.ToLowerInvariant();

    public static CatalogEntry ToEntry(CustomApp app, int order) => new()
    {
        Id = IdFor(app.WingetId),
        Name = app.Name,
        Description = "Added by you from winget",
        Order = order,
        Icon = "ms-appx:///Assets/Apps/thirdparty.png",
        Source = "thirdParty",
        Publisher = app.Publisher.Length > 0 ? app.Publisher : app.WingetId.Split('.')[0],
        License = app.License.Length > 0 ? app.License : "See the publisher",
        Provider = "winget",
        WingetId = app.WingetId,
        Homepage = app.Homepage.Length > 0 ? app.Homepage : ManifestUrl(app.WingetId),
        // Windows lists it under its own name, with the version after it; the publisher is left out because the uninstall
        // entry often spells it differently ("Example Ltd" in winget, "Example Limited" in Windows).
        Detect = new DetectRule { DisplayName = app.Name },
        AddedByUser = true,
    };

    /// <summary>The package's folder in winget's public manifest repository (microsoft/winget-pkgs).</summary>
    public static string ManifestUrl(string wingetId)
    {
        var parts = wingetId.Split('.');
        return $"https://github.com/microsoft/winget-pkgs/tree/master/manifests/{char.ToLowerInvariant(wingetId[0])}/{string.Join('/', parts)}";
    }

    /// <summary>The catalog plus the person's apps, leaving out any they added that the catalog has since gained.</summary>
    public static List<CatalogEntry> Merge(IReadOnlyList<CatalogEntry> catalog, IEnumerable<CustomApp> added)
    {
        var known = catalog.Where(e => e.WingetId.Length > 0).Select(e => e.WingetId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var order = catalog.Count == 0 ? 1000 : Math.Max(1000, catalog.Max(e => e.Order) + 1);
        var result = catalog.ToList();
        foreach (var app in added.Where(a => Winget.IsValidId(a.WingetId) && !known.Contains(a.WingetId)))
        {
            result.Add(ToEntry(app, order++));
            known.Add(app.WingetId);
        }
        return result;
    }
}
