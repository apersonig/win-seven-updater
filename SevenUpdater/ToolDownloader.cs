using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SevenUpdater
{
    /// <summary>
    /// Fetches the helper tools the build needs when they are missing next to the program:
    /// 7za.exe (from the official 7-Zip release on GitHub), UpdatePack7R2+.exe (from simplix.info)
    /// and oscdimg.exe (copied from the Windows ADK, which is installed first if necessary).
    /// </summary>
    internal static class ToolDownloader
    {
        private const string SevenZipReleaseApi = "https://api.github.com/repos/ip7z/7zip/releases/latest";
        private const string UpdatePackCheckerUrl = "https://update7.simplix.info/UpdatePack7R2+.exe";

        private const string AcpiFixUrl = "https://raw.githubusercontent.com/apersonig/win-seven-updater/main/assets/acpi/acpi.sys";
        private const string AcpiFixSha256 = "fc950f04912230e5645d634e859bdade5f35e2cd4f90785c33247f25af4c3971";

        // Windows ADK (10.1.26100); the installer can fetch just the Deployment Tools feature, which contains oscdimg.exe.
        private const string AdkInstallerUrl = "https://go.microsoft.com/fwlink/?linkid=2289980";

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SevenUpdater");
            return client;
        }

        public static async Task DownloadSevenZipAsync(CancellationToken ct)
        {
            Logger.Step("Downloading 7-Zip (7za.exe)");

            string json = await Http.GetStringAsync(SevenZipReleaseApi).ConfigureAwait(false);
            string[] urls = Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\"")
                .Cast<Match>().Select(m => m.Groups[1].Value).ToArray();
            string sevenZr = urls.FirstOrDefault(u => u.EndsWith("/7zr.exe", StringComparison.OrdinalIgnoreCase));
            string extra = urls.FirstOrDefault(u => Regex.IsMatch(u, @"/7z\d+-extra\.7z$", RegexOptions.IgnoreCase));
            if (sevenZr == null || extra == null)
            {
                throw new InvalidOperationException("The latest 7-Zip release does not contain 7zr.exe and the -extra.7z package.");
            }

            Directory.CreateDirectory(AppPaths.BinDirectory);
            string temp = Path.Combine(AppPaths.BinDirectory, "_7z-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                string sevenZrPath = Path.Combine(temp, "7zr.exe");
                string extraPath = Path.Combine(temp, "extra.7z");
                await DownloadFileAsync(sevenZr, sevenZrPath, ct).ConfigureAwait(false);
                await DownloadFileAsync(extra, extraPath, ct).ConfigureAwait(false);

                string unpacked = Path.Combine(temp, "unpacked");
                int exitCode = await ProcessRunner.RunAsync(
                    sevenZrPath, $"x \"{extraPath}\" -o\"{unpacked}\" -y -bd", ct,
                    line => Logger.LogTool("[7zr]", line)).ConfigureAwait(false);
                if (exitCode != 0)
                {
                    throw new InvalidOperationException($"Unpacking 7-Zip failed (7zr exit code {exitCode}).");
                }

                string x64 = Path.Combine(unpacked, "x64", "7za.exe");
                string x86 = Path.Combine(unpacked, "7za.exe");
                string source = Environment.Is64BitOperatingSystem && File.Exists(x64) ? x64 : x86;
                if (!File.Exists(source))
                {
                    throw new FileNotFoundException("7za.exe was not found in the 7-Zip package.");
                }

                File.Copy(source, AppPaths.SevenZipExe, true);
                Logger.Success($"7za.exe saved to {AppPaths.SevenZipExe}");
            }
            finally
            {
                TryDeleteDirectory(temp);
            }
        }

        /// <summary>Downloads the modded acpi.sys from this repository, verifies it and packs it into WIN7_A5_FIX_ACPI.7z.</summary>
        public static async Task DownloadAcpiFixAsync(CancellationToken ct)
        {
            Logger.Step("Downloading modded acpi.sys");

            if (!File.Exists(AppPaths.SevenZipExe))
            {
                throw new FileNotFoundException($"7-Zip not found: {AppPaths.SevenZipExe}", AppPaths.SevenZipExe);
            }

            Directory.CreateDirectory(AppPaths.AcpiDirectory);
            string temp = Path.Combine(AppPaths.AcpiDirectory, "_dl-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                string sys = Path.Combine(temp, "acpi.sys");
                await DownloadFileAsync(AcpiFixUrl, sys, ct).ConfigureAwait(false);

                string hash;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (FileStream stream = File.OpenRead(sys))
                {
                    hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
                }
                if (!string.Equals(hash, AcpiFixSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("The downloaded acpi.sys does not match the expected SHA-256 hash, so it was discarded.");
                }

                string archive = AppPaths.AcpiArchive;
                FileUtils.TryDeleteFile(archive);
                int exitCode = await ProcessRunner.RunAsync(
                    AppPaths.SevenZipExe, $"a -t7z -bd \"{archive}\" acpi.sys", ct,
                    line => Logger.LogTool("[7-Zip]", line), temp).ConfigureAwait(false);
                if (exitCode > 1 || !File.Exists(archive))
                {
                    throw new InvalidOperationException($"Packing acpi.sys failed (7-Zip exit code {exitCode}).");
                }

                Logger.Success($"{Path.GetFileName(archive)} saved to {archive}");
            }
            finally
            {
                TryDeleteDirectory(temp);
            }
        }

        public static async Task DownloadUpdatePackCheckerAsync(CancellationToken ct)
        {
            Logger.Step("Downloading UpdatePack7R2+.exe");
            Directory.CreateDirectory(AppPaths.UpdatesDirectory);
            await DownloadFileAsync(UpdatePackCheckerUrl, AppPaths.UpdatePackCheckerExe, ct).ConfigureAwait(false);
            Logger.Success($"UpdatePack7R2+.exe saved to {AppPaths.UpdatePackCheckerExe}");
        }

        /// <summary>
        /// Copies oscdimg.exe from an installed Windows ADK. When the ADK is missing and <paramref name="confirmAdkInstall"/>
        /// agrees, installs only its Deployment Tools feature first. Returns false when the user declined.
        /// </summary>
        public static async Task<bool> GetOscdimgAsync(Func<bool> confirmAdkInstall, CancellationToken ct)
        {
            Logger.Step("Getting oscdimg.exe");

            string installed = FindInstalledOscdimg();
            if (installed == null)
            {
                if (!confirmAdkInstall())
                {
                    return false;
                }

                string temp = Path.Combine(Path.GetTempPath(), "SevenUpdater-adk-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);
                try
                {
                    string setup = Path.Combine(temp, "adksetup.exe");
                    await DownloadFileAsync(AdkInstallerUrl, setup, ct).ConfigureAwait(false);

                    Logger.Log("Installing the Windows ADK Deployment Tools. This downloads the feature and can take a few minutes...");
                    int exitCode = await ProcessRunner.RunAsync(
                        setup, "/quiet /norestart /features OptionId.DeploymentTools", ct,
                        line => Logger.LogTool("[ADK]", line)).ConfigureAwait(false);
                    if (exitCode != 0)
                    {
                        Logger.Warn($"The ADK installer exited with code {exitCode}.");
                    }
                }
                finally
                {
                    TryDeleteDirectory(temp);
                }

                installed = FindInstalledOscdimg();
                if (installed == null)
                {
                    throw new FileNotFoundException("oscdimg.exe was not found after installing the Windows ADK Deployment Tools.");
                }
            }

            Directory.CreateDirectory(AppPaths.BinDirectory);
            File.Copy(installed, AppPaths.OscdimgExe, true);
            Logger.Success($"oscdimg.exe copied from {installed}");
            return true;
        }

        private static string FindInstalledOscdimg()
        {
            string arch = Environment.Is64BitOperatingSystem ? "amd64" : "x86";
            var roots = new System.Collections.Generic.List<string>();

            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows Kits\Installed Roots"))
                    {
                        string root = key?.GetValue("KitsRoot10") as string;
                        if (!string.IsNullOrEmpty(root))
                        {
                            roots.Add(root);
                        }
                    }
                }
                catch (Exception)
                {
                    // Registry not readable: fall through to the default location.
                }
            }

            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Windows Kits", "10"));

            return roots
                .Select(r => Path.Combine(r, "Assessment and Deployment Kit", "Deployment Tools", arch, "Oscdimg", "oscdimg.exe"))
                .FirstOrDefault(File.Exists);
        }

        private static async Task DownloadFileAsync(string url, string destination, CancellationToken ct)
        {
            Logger.Log($"Downloading {url}");
            string partial = destination + ".part";

            try
            {
                using (HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    long? total = response.Content.Headers.ContentLength;

                    using (Stream source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        var buffer = new byte[81920];
                        long done = 0;
                        int read;
                        while ((read = await source.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
                        {
                            await target.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
                            done += read;
                            if (total.HasValue && total.Value > 0)
                            {
                                Logger.ReportProgress(done * 100.0 / total.Value);
                            }
                        }
                    }
                }

                if (new FileInfo(partial).Length == 0)
                {
                    throw new IOException($"The download from {url} was empty.");
                }

                if (File.Exists(destination))
                {
                    File.Delete(destination);
                }
                File.Move(partial, destination);
            }
            catch
            {
                FileUtils.TryDeleteFile(partial);
                throw;
            }
            finally
            {
                Logger.ReportProgress(null);
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                FileUtils.DeleteDirectory(path);
            }
            catch (Exception ex)
            {
                Logger.Warn($"Could not remove {path}: {ex.Message}");
            }
        }
    }
}
