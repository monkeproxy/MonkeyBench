using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using MonkeyBench.Core.Models;
using MonkeyBench.Telemetry.Native;

namespace MonkeyBench.Telemetry;

public static class SystemIdentityReader
{
    public static SystemIdentity Read()
    {
        string machineModel = SmbiosReader.ReadMachineModel();
        string cpuName = ReadCpuName();
        ulong totalRam = ReadTotalRamBytes();
        bool isWinPe = DetectWinPe();
        string osName = ReadOsDisplayName(isWinPe);
        bool isElevated = CheckElevated();

        return new SystemIdentity(
            MachineModel: machineModel,
            CpuName: cpuName,
            TotalRamBytes: totalRam,
            OsDisplayName: osName,
            IsWinPe: isWinPe,
            IsElevated: isElevated);
    }

    private static string ReadCpuName()
    {
        try
        {
            using RegistryKey? cpuKey = Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            string? raw = cpuKey?.GetValue("ProcessorNameString") as string;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                // Collapse extra spaces common in Intel CPU brand strings.
                string cleaned = string.Join(' ', raw.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                return cleaned
                    .Replace("(R)", string.Empty, StringComparison.OrdinalIgnoreCase)
                    .Replace("(TM)", string.Empty, StringComparison.OrdinalIgnoreCase)
                    .Replace("CPU ", string.Empty, StringComparison.OrdinalIgnoreCase)
                    .Trim();
            }
        }
        catch
        {
            // Ignore registry failure.
        }

        return $"CPU ({Environment.ProcessorCount} threads)";
    }

    private static ulong ReadTotalRamBytes()
    {
        try
        {
            var mem = new Win32SystemNative.MemoryStatusEx
            {
                Length = (uint)Marshal.SizeOf<Win32SystemNative.MemoryStatusEx>()
            };
            if (Win32SystemNative.GlobalMemoryStatusEx(ref mem))
            {
                return mem.TotalPhys;
            }
        }
        catch
        {
            // Ignore failure.
        }

        return 0;
    }

    private static bool DetectWinPe()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\MiniNT");
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadOsDisplayName(bool isWinPe)
    {
        int build = Environment.OSVersion.Version.Build;
        if (isWinPe)
        {
            return build >= 22000 ? "WinPE 11 x64" : "WinPE 10 x64";
        }

        if (build >= 22000)
        {
            return "Windows 11 x64";
        }

        if (build >= 10240)
        {
            return "Windows 10 x64";
        }

        return $"Windows (Build {build})";
    }

    private static bool CheckElevated()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
