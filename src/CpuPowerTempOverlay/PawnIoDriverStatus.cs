using System.IO;
using Microsoft.Win32;

namespace CpuPowerTempOverlay;

internal enum PawnIoDriverState
{
    Missing,
    Outdated,
    Ready,
}

internal static class PawnIoDriverStatus
{
    private static readonly Version MinimumSupportedVersion = new(2, 0, 0, 0);
    private const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";

    public static PawnIoDriverState GetState()
    {
        var version = GetInstalledVersion();
        if (version is null)
        {
            return PawnIoDriverState.Missing;
        }

        return version < MinimumSupportedVersion
            ? PawnIoDriverState.Outdated
            : PawnIoDriverState.Ready;
    }

    private static Version? GetInstalledVersion()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var uninstallKey = baseKey.OpenSubKey(UninstallKeyPath);
                if (Version.TryParse(uninstallKey?.GetValue("DisplayVersion") as string, out var version))
                {
                    return version;
                }
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
            {
            }
        }

        return null;
    }
}
