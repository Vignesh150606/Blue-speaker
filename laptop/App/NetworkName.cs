using Windows.Networking.Connectivity;

namespace BlueSpeaker.App;

/// <summary>Finds the name of the Wi-Fi this laptop is on, so that people can compare it with the phone's.</summary>
static class NetworkName
{
    public static string? Wifi()
    {
        try
        {
            return NetworkInformation.GetConnectionProfiles()
                .FirstOrDefault(p => p.IsWlanConnectionProfile && p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)?.ProfileName.Trim();
        }
        catch (Exception)
        {
            return null; // only a help, so do without
        }
    }
}
