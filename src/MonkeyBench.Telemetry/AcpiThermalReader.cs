using System.Management;

namespace MonkeyBench.Telemetry;

/// <summary>
/// Guarded optional fallback for reading ACPI thermal zone temperatures when
/// low-level MSR/PawnIO kernel sensors are unavailable.
/// Safe on WinPE: disables itself immediately on WMI absence without crashing.
/// </summary>
internal sealed class AcpiThermalReader
{
    private bool _rootWmiFailed;
    private bool _cimv2Failed;

    public float? TryReadTemperatureCelsius()
    {
        if (!_rootWmiFailed)
        {
            float? temp = TryQueryRootWmi();
            if (temp.HasValue) return temp;
        }

        if (!_cimv2Failed)
        {
            float? temp = TryQueryCimv2ThermalCounter();
            if (temp.HasValue) return temp;
        }

        return null;
    }

    private float? TryQueryRootWmi()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\WMI",
                "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");

            float? maxTemp = null;
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                using (obj)
                {
                    if (obj["CurrentTemperature"] is null) continue;
                    double tenthsKelvin = Convert.ToDouble(obj["CurrentTemperature"]);
                    float celsius = (float)(tenthsKelvin / 10.0 - 273.15);
                    if (celsius is >= 15f and <= 125f)
                    {
                        maxTemp = maxTemp.HasValue ? MathF.Max(maxTemp.Value, celsius) : celsius;
                    }
                }
            }

            return maxTemp;
        }
        catch
        {
            _rootWmiFailed = true;
            return null;
        }
    }

    private float? TryQueryCimv2ThermalCounter()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");

            float? maxTemp = null;
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                using (obj)
                {
                    if (obj["Temperature"] is null) continue;
                    double kelvin = Convert.ToDouble(obj["Temperature"]);
                    float celsius = (float)(kelvin - 273.15);
                    if (celsius is >= 15f and <= 125f)
                    {
                        maxTemp = maxTemp.HasValue ? MathF.Max(maxTemp.Value, celsius) : celsius;
                    }
                }
            }

            return maxTemp;
        }
        catch
        {
            _cimv2Failed = true;
            return null;
        }
    }
}
