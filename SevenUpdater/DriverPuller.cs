using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SevenUpdater
{
    /// <summary>
    /// Exports installed third-party drivers from this PC with pnputil and packs them into a 7z archive
    /// in the drivers folder, where the Drivers list picks them up.
    /// </summary>
    internal static class DriverPuller
    {
        public sealed class Result
        {
            public string ArchivePath;
            public int Exported;
            public int Failed;
        }

        /// <summary>Exports the distinct, exportable drivers in <paramref name="drivers"/> and returns the new archive.</summary>
        public static async Task<Result> PullAsync(
            IEnumerable<InstalledDriver> drivers,
            string archiveBaseName,
            Action<int, int> onProgress,
            CancellationToken cancellationToken)
        {
            if (!File.Exists(AppPaths.SevenZipExe))
            {
                throw new FileNotFoundException($"7-Zip not found: {AppPaths.SevenZipExe}", AppPaths.SevenZipExe);
            }

            List<string> infs = drivers
                .Where(d => d.IsExportable)
                .Select(d => d.InfName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (infs.Count == 0)
            {
                throw new InvalidOperationException("None of the shown drivers can be exported.");
            }

            string pnputil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
            Directory.CreateDirectory(AppPaths.DriversDirectory);

            // Same disk as the drivers folder: GPU drivers alone can be over 1 GB.
            string temp = Path.Combine(AppPaths.DriversDirectory, "_pulling-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);

            try
            {
                var result = new Result();
                for (int i = 0; i < infs.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    onProgress?.Invoke(i + 1, infs.Count);

                    int exitCode = await ProcessRunner.RunAsync(
                        pnputil,
                        $"/export-driver {infs[i]} \"{temp}\"",
                        cancellationToken,
                        line => Logger.LogTool("[pnputil]", line)).ConfigureAwait(false);

                    if (exitCode == 0)
                    {
                        result.Exported++;
                    }
                    else
                    {
                        result.Failed++;
                        Logger.Warn($"pnputil could not export {infs[i]} (exit code {exitCode}). Exporting needs Windows 10 or later.");
                    }
                }

                if (result.Exported == 0)
                {
                    throw new InvalidOperationException("No driver could be exported. pnputil /export-driver needs Windows 10 or later and administrator rights.");
                }

                string archive = UniqueArchivePath(archiveBaseName);
                int sevenZip = await ProcessRunner.RunAsync(
                    AppPaths.SevenZipExe,
                    $"a -t7z -mx=5 -bd \"{archive}\" \"{Path.Combine(temp, "*")}\"",
                    cancellationToken,
                    line => Logger.LogTool("[7-Zip]", line)).ConfigureAwait(false);

                if (sevenZip > 1)
                {
                    FileUtils.TryDeleteFile(archive);
                    throw new InvalidOperationException($"Packing the drivers failed (7-Zip exit code {sevenZip}).");
                }

                result.ArchivePath = archive;
                return result;
            }
            finally
            {
                try
                {
                    FileUtils.DeleteDirectory(temp);
                }
                catch (Exception ex)
                {
                    Logger.Warn($"Could not remove {temp}: {ex.Message}");
                }
            }
        }

        private static string UniqueArchivePath(string baseName)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                baseName = baseName.Replace(c, '_');
            }

            string path = Path.Combine(AppPaths.DriversDirectory, baseName + ".7z");
            for (int n = 2; File.Exists(path); n++)
            {
                path = Path.Combine(AppPaths.DriversDirectory, $"{baseName} ({n}).7z");
            }

            return path;
        }
    }
}
