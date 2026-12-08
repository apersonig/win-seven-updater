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

        /// <summary>
        /// Third-party drivers live in the driver store as oemNN.inf. Those are the only ones pnputil can export;
        /// built-in drivers keep their original INF name.
        /// </summary>
        public bool IsExportable =>
            !IsMicrosoft && System.Text.RegularExpressions.Regex.IsMatch(InfName ?? string.Empty, @"^oem\d+\.inf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    /// <summary>Hardware groups used to pick out the drivers that matter for a Windows 7 install.</summary>
    internal static class DriverCategories
    {
        public const string Important = "Important";
        public const string Gpu = "GPU";
        public const string CpuChipset = "CPU / chipset";
        public const string Network = "Network";
        public const string Storage = "Storage";
        public const string Usb = "USB controllers";
        public const string Audio = "Audio";
        public const string All = "All";

        public static readonly string[] Names = { Important, Gpu, CpuChipset, Network, Storage, Usb, Audio, All };

        private static readonly string[] ChipsetWords =
        {
            "chipset", "management engine", "serial io", "smbus", "thermal", "gpio", "i2c", "platform",
            "processor", "lpc", "pci express", "host bridge", "power management", "gna", "imaging"
        };

        private static readonly string[] StorageWords = { "nvme", "raid", "sata", "ahci", "rapid storage", "storage" };
        private static readonly string[] UsbWords = { "xhci", "usb 3", "extensible host", "host controller", "usb3" };

        public static bool Matches(InstalledDriver d, string category)
        {
            switch (category)
            {
                case Gpu: return IsGpu(d);
                case CpuChipset: return IsCpuChipset(d);
                case Network: return IsNetwork(d);
                case Storage: return IsStorage(d);
                case Usb: return IsUsb(d);
                case Audio: return Is(d, "MEDIA");
                case Important: return IsGpu(d) || IsCpuChipset(d) || IsNetwork(d) || IsStorage(d) || IsUsb(d);
                default: return true;
            }
        }

        private static bool IsGpu(InstalledDriver d) => Is(d, "DISPLAY");
        private static bool IsNetwork(InstalledDriver d) => Is(d, "NET");

        private static bool IsCpuChipset(InstalledDriver d) =>
            Is(d, "PROCESSOR") || (Is(d, "SYSTEM") && HasWord(d.DeviceName, ChipsetWords));

        private static bool IsStorage(InstalledDriver d) =>
            Is(d, "SCSIADAPTER") || Is(d, "HDC") || (Is(d, "SYSTEM") && HasWord(d.DeviceName, StorageWords));

        private static bool IsUsb(InstalledDriver d) =>
            Is(d, "USB") && HasWord(d.DeviceName, UsbWords);

        private static bool Is(InstalledDriver d, string deviceClass) =>
            string.Equals(d.DeviceClass, deviceClass, StringComparison.OrdinalIgnoreCase);

        private static bool HasWord(string name, string[] words) =>
            !string.IsNullOrEmpty(name) && words.Any(w => name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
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
