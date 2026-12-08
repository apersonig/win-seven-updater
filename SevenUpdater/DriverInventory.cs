using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;

namespace SevenUpdater
{
    /// <summary>One signed driver installed on this PC, as reported by Windows.</summary>
    internal sealed class InstalledDriver
    {
        public string DeviceName { get; set; }
        public string Manufacturer { get; set; }
        public string Version { get; set; }
        public DateTime? Date { get; set; }
        public string DeviceClass { get; set; }
        public string InfName { get; set; }

        public string DateText => Date.HasValue ? Date.Value.ToString("yyyy-MM-dd") : string.Empty;

        public bool IsMicrosoft =>
            (Manufacturer ?? string.Empty).IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal static class DriverInventory
    {
        /// <summary>Reads the installed drivers through WMI. Slow (a few seconds), so call it off the UI thread.</summary>
        public static List<InstalledDriver> Query()
        {
            var drivers = new List<InstalledDriver>();

            using (var searcher = new ManagementObjectSearcher(
                "SELECT DeviceName, Manufacturer, DriverVersion, DriverDate, DeviceClass, InfName FROM Win32_PnPSignedDriver"))
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementBaseObject item in results)
                {
                    using (item)
                    {
                        string name = item["DeviceName"] as string;
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            continue;
                        }

                        drivers.Add(new InstalledDriver
                        {
                            DeviceName = name.Trim(),
                            Manufacturer = (item["Manufacturer"] as string ?? string.Empty).Trim(),
                            Version = (item["DriverVersion"] as string ?? string.Empty).Trim(),
                            Date = ParseDate(item["DriverDate"] as string),
                            DeviceClass = (item["DeviceClass"] as string ?? string.Empty).Trim(),
                            InfName = (item["InfName"] as string ?? string.Empty).Trim()
                        });
                    }
                }
            }

            return drivers
                .OrderBy(d => d.DeviceClass, StringComparer.OrdinalIgnoreCase)
                .ThenBy(d => d.DeviceName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static DateTime? ParseDate(string wmiDate)
        {
            if (string.IsNullOrEmpty(wmiDate))
            {
                return null;
            }

            try
            {
                return ManagementDateTimeConverter.ToDateTime(wmiDate);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
