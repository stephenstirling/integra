using System.Runtime.InteropServices;

namespace Integra.Shell;

/// <summary>Whether Windows' battery saver (Energy saver) is on, so automatic updates can wait.</summary>
public static class BatterySaver
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;   // 1 while battery saver is on
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    public static bool IsOn() => GetSystemPowerStatus(out var status) && status.SystemStatusFlag == 1;
}
