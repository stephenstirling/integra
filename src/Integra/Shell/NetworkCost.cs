using Windows.Networking.Connectivity;

namespace Integra.Shell;

/// <summary>Whether Windows says the internet connection is metered (set per network in Settings, or a cellular plan).</summary>
public static class NetworkCost
{
    public static bool IsMetered()
    {
        try
        {
            var cost = NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost();
            return cost is not null &&
                   (cost.NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable || cost.Roaming || cost.OverDataLimit);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return false; // Windows couldn't say: treat as unmetered rather than never updating
        }
    }
}
