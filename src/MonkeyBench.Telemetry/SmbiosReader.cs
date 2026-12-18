using System.Text;
using Microsoft.Win32;
using MonkeyBench.Telemetry.Native;

namespace MonkeyBench.Telemetry;

public static class SmbiosReader
{
    private static readonly string[] IgnoredPlaceholders =
    [
        "to be filled by o.e.m.",
        "system manufacturer",
        "system product name",
        "default string",
        "not specified",
        "none",
        "unknown",
        "o.e.m."
    ];

    public static string ReadMachineModel()
    {
        try
        {
            if (TryReadFromSmbios(out string? manufacturer, out string? product))
            {
                string combined = CombineManufacturerAndModel(manufacturer, product);
                if (!string.IsNullOrWhiteSpace(combined))
                {
                    return combined;
                }
            }
        }
        catch
        {
            // Fallback to registry below.
        }

        try
        {
            using RegistryKey? biosKey = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            string? regMan = biosKey?.GetValue("SystemManufacturer") as string;
            string? regProd = biosKey?.GetValue("SystemProductName") as string;
            string combined = CombineManufacturerAndModel(regMan, regProd);
            if (!string.IsNullOrWhiteSpace(combined))
            {
                return combined;
            }
        }
        catch
        {
            // Ignore registry errors in restricted environments.
        }

        return Environment.MachineName;
    }

    private static bool TryReadFromSmbios(out string? manufacturer, out string? product)
    {
        manufacturer = null;
        product = null;

        uint requiredSize = Win32SystemNative.GetSystemFirmwareTable(
            Win32SystemNative.FirmwareTableProviderRsmb, 0, null, 0);

        if (requiredSize <= 8 || requiredSize > 1024 * 1024)
        {
            return false;
        }

        byte[] buffer = new byte[requiredSize];
        uint written = Win32SystemNative.GetSystemFirmwareTable(
            Win32SystemNative.FirmwareTableProviderRsmb, 0, buffer, requiredSize);

        if (written <= 8)
        {
            return false;
        }

        // RawSMBIOSData header is 8 bytes: Used20CallingMethod(1), Major(1), Minor(1), DmiRev(1), Length(4)
        int offset = 8;
        int end = (int)Math.Min(written, (uint)buffer.Length);

        while (offset + 4 <= end)
        {
            byte type = buffer[offset];
            byte length = buffer[offset + 1];
            if (length < 4 || offset + length > end)
            {
                break;
            }

            int stringsStart = offset + length;
            int stringsEnd = FindDoubleNull(buffer, stringsStart, end);

            if (type == 1 && length >= 6) // Type 1 = System Information
            {
                byte manIdx = buffer[offset + 4];
                byte prodIdx = buffer[offset + 5];
                manufacturer = GetSmbiosString(buffer, stringsStart, stringsEnd, manIdx);
                product = GetSmbiosString(buffer, stringsStart, stringsEnd, prodIdx);
                return true;
            }

            if (type == 127) // End-of-table
            {
                break;
            }

            offset = stringsEnd + 2;
        }

        return false;
    }

    private static int FindDoubleNull(byte[] data, int start, int limit)
    {
        for (int i = start; i + 1 < limit; i++)
        {
            if (data[i] == 0 && data[i + 1] == 0)
            {
                return i;
            }
        }

        return limit - 2;
    }

    private static string? GetSmbiosString(byte[] data, int start, int end, byte index)
    {
        if (index == 0)
        {
            return null;
        }

        int current = 1;
        int pos = start;
        while (pos < end)
        {
            int nullPos = pos;
            while (nullPos < end && data[nullPos] != 0)
            {
                nullPos++;
            }

            if (current == index)
            {
                return Encoding.ASCII.GetString(data, pos, nullPos - pos).Trim();
            }

            pos = nullPos + 1;
            current++;
        }

        return null;
    }

    private static string CombineManufacturerAndModel(string? manufacturer, string? product)
    {
        string man = CleanValue(manufacturer);
        string prod = CleanValue(product);

        if (string.IsNullOrEmpty(man)) return prod;
        if (string.IsNullOrEmpty(prod)) return man;
        if (prod.StartsWith(man, StringComparison.OrdinalIgnoreCase)) return prod;

        return $"{man} {prod}";
    }

    private static string CleanValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string trimmed = value.Trim();
        foreach (string placeholder in IgnoredPlaceholders)
        {
            if (string.Equals(trimmed, placeholder, StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
        }

        return trimmed;
    }
}
