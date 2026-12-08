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
        private List<InstalledDriver> _shown = new List<InstalledDriver>();
        private bool _loading;
        private bool _pulling;

        public InstalledDriversWindow()
        {
            InitializeComponent();

            ComboBoxCategory.ItemsSource = DriverCategories.Names;
            ComboBoxCategory.SelectedItem = DriverCategories.Important;
            CheckBoxHideMicrosoft.IsChecked = true;
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // Closing mid-pull would leave a half-written archive and a temp folder behind.
            e.Cancel = _pulling;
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

        private async void ButtonPull_Click(object sender, RoutedEventArgs e)
        {
            if (_pulling || _loading)
            {
                return;
            }

            int count = _shown.Where(d => d.IsExportable).Select(d => d.InfName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (count == 0)
            {
                ThemedMessageBox.Show("None of the drivers shown can be pulled. Only vendor (non-Microsoft) drivers installed from an .inf package can be exported.",
                    "Pull drivers", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string category = ComboBoxCategory.SelectedItem as string ?? DriverCategories.All;
            string name = $"Pulled drivers - {category} - {DateTime.Now:yyyy-MM-dd}";
            MessageBoxResult answer = ThemedMessageBox.Show(
                $"Export {count} driver package(s) from this PC into a pack named\n'{name}.7z' in the drivers folder?\n\n" +
                "Drivers taken from a newer Windows may not work on Windows 7.",
                "Pull drivers", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            _pulling = true;
            ButtonPull.IsEnabled = false;
            ButtonRefresh.IsEnabled = false;
            ButtonClose.IsEnabled = false;

            try
            {
                var progress = new Progress<string>(text => TextBlockCount.Text = text);
                IProgress<string> report = progress;
                var drivers = _shown.ToList();

                DriverPuller.Result result = await DriverPuller.PullAsync(
                    drivers, name, (i, n) => report.Report($"Exporting driver {i} of {n}..."), System.Threading.CancellationToken.None);

                Logger.Success($"Pulled {result.Exported} driver package(s) into {result.ArchivePath}");
                TextBlockCount.Text = $"Saved {System.IO.Path.GetFileName(result.ArchivePath)}";
                string note = result.Failed > 0 ? $"\n\n{result.Failed} package(s) could not be exported; see the log." : string.Empty;
                ThemedMessageBox.Show($"Saved {result.Exported} driver package(s) to\n{result.ArchivePath}{note}",
                    "Pull drivers", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Logger.Error("Pulling drivers failed: " + Logger.Describe(ex));
                TextBlockCount.Text = "Pulling drivers failed.";
                ThemedMessageBox.Show(ex.Message, "Pull drivers", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _pulling = false;
                ButtonPull.IsEnabled = true;
                ButtonRefresh.IsEnabled = true;
                ButtonClose.IsEnabled = true;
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

            string category = ComboBoxCategory.SelectedItem as string ?? DriverCategories.All;
            if (category != DriverCategories.All)
            {
                shown = shown.Where(d => DriverCategories.Matches(d, category));
            }

            if (text.Length > 0)
            {
                shown = shown.Where(d => Matches(d, text));
            }

            List<InstalledDriver> list = shown.ToList();
            _shown = list;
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
