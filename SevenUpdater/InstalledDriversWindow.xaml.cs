using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace SevenUpdater
{
    /// <summary>Lists the drivers installed on this PC, with a text filter and an option to hide Microsoft's own.</summary>
    public partial class InstalledDriversWindow
    {
        private List<InstalledDriver> _all = new List<InstalledDriver>();
        private bool _loading;

        public InstalledDriversWindow()
        {
            InitializeComponent();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadAsync();
        }

        private async void ButtonRefresh_Click(object sender, RoutedEventArgs e)
        {
            await LoadAsync();
        }

        private async Task LoadAsync()
        {
            if (_loading)
            {
                return;
            }

            _loading = true;
            ButtonRefresh.IsEnabled = false;
            TextBlockCount.Text = "Reading drivers...";

            try
            {
                _all = await Task.Run(() => DriverInventory.Query());
                ApplyFilter();
            }
            catch (Exception ex)
            {
                Logger.Error("Could not read the installed drivers: " + Logger.Describe(ex));
                _all = new List<InstalledDriver>();
                ListBoxDrivers.ItemsSource = null;
                TextBlockCount.Text = "Could not read the installed drivers: " + ex.Message;
            }
            finally
            {
                _loading = false;
                ButtonRefresh.IsEnabled = true;
            }
        }

        private void Filter_Changed(object sender, EventArgs e)
        {
            // TextChanged and Checked fire while the XAML is still loading, before the list exists.
            if (ListBoxDrivers == null || _loading)
            {
                return;
            }

            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string text = (TextBoxFilter.Text ?? string.Empty).Trim();
            bool hideMicrosoft = CheckBoxHideMicrosoft.IsChecked == true;

            IEnumerable<InstalledDriver> shown = _all;
            if (hideMicrosoft)
            {
                shown = shown.Where(d => !d.IsMicrosoft);
            }

            if (text.Length > 0)
            {
                shown = shown.Where(d => Matches(d, text));
            }

            List<InstalledDriver> list = shown.ToList();
            ListBoxDrivers.ItemsSource = list;
            TextBlockCount.Text = list.Count == _all.Count
                ? $"{list.Count} drivers"
                : $"{list.Count} of {_all.Count} drivers";
        }

        private static bool Matches(InstalledDriver d, string text)
        {
            return Contains(d.DeviceName, text) || Contains(d.Manufacturer, text) || Contains(d.DeviceClass, text)
                   || Contains(d.Version, text) || Contains(d.InfName, text);
        }

        private static bool Contains(string value, string text)
        {
            return value != null && value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
