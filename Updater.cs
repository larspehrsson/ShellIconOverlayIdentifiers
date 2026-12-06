using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;

namespace ShellIconOverlayIdentifierSorter
{
    /// <summary>
    ///     Updates the app from the "latest" GitHub release that CI publishes (.github/workflows/build.yml).
    ///     The URL of latest.json is built in by CI (AssemblyMetadata "UpdateUrl"); a local build has none
    ///     and never updates itself.
    /// </summary>
    internal static class Updater
    {
        private const string OldSuffix = ".old";

        private sealed class LatestInfo
        {
            public string version { get; set; }
            public string commit { get; set; }
            public string url { get; set; }
            public string sha256 { get; set; }
            public string msi { get; set; }
            public string msi_sha256 { get; set; }
        }

        /// <summary>
        ///     Installed by the MSI (installer/Package.wxs writes its folder here): update by running the newer MSI,
        ///     so Windows' list of installed apps stays right. A copy unzipped elsewhere updates itself from the zip.
        /// </summary>
        private static bool InstalledByMsi
        {
            get
            {
                try
                {
                    using var key = Microsoft.Win32.RegistryKey
                        .OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                        .OpenSubKey(@"Software\ShellIconOverlayIdentifierSorter");
                    var dir = key?.GetValue("InstallDir") as string;
                    return !string.IsNullOrEmpty(dir) &&
                           string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), Path.GetFullPath(AppDir).TrimEnd('\\'),
                               StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            }
        }

        private static string UpdateUrl =>
            Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "UpdateUrl")?.Value;

        public static Version CurrentVersion => Assembly.GetExecutingAssembly().GetName().Version;

        private static string AppDir => AppContext.BaseDirectory;

        /// <summary>
        ///     Removes what the last update left behind (the exe it replaced while it was running).
        /// </summary>
        public static void CleanUp()
        {
            try
            {
                foreach (var f in Directory.GetFiles(AppDir, "*" + OldSuffix)) File.Delete(f);
            }
            catch
            {
                // still locked or not ours to delete: next time
            }
        }

        /// <summary>
        ///     Looks for a newer version and, if the user agrees, installs it and restarts.
        /// </summary>
        public static async Task CheckAsync(Window owner, bool quietIfCurrent = true)
        {
            var url = UpdateUrl;
            if (string.IsNullOrEmpty(url))
            {
                if (!quietIfCurrent)
                    MessageBox.Show(owner, "This build doesn't update itself (it wasn't built by CI).", "Update");
                return;
            }

            LatestInfo latest;
            try
            {
                using var http = NewClient();
                latest = JsonSerializer.Deserialize<LatestInfo>(await http.GetStringAsync(url));
            }
            catch (Exception ex)
            {
                if (!quietIfCurrent) MessageBox.Show(owner, "Couldn't check for updates:\n" + ex.Message, "Update");
                return;
            }

            if (latest == null || !Version.TryParse(latest.version, out var available) ||
                Normalize(available) <= Normalize(CurrentVersion))
            {
                if (!quietIfCurrent)
                    MessageBox.Show(owner, $"You have the newest version ({CurrentVersion.ToString(3)}).", "Update");
                return;
            }

            if (MessageBox.Show(owner,
                    $"Version {available.ToString(3)} is available (you have {CurrentVersion.ToString(3)}).\n\nUpdate and restart now?",
                    "Update available", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
                return;

            try
            {
                if (InstalledByMsi && !string.IsNullOrEmpty(latest.msi))
                    await InstallMsiAsync(latest);
                else
                    await InstallAsync(latest);
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner,
                    "The update failed:\n" + ex.Message +
                    "\n\nYou can download it yourself from the project's GitHub releases.",
                    "Update", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string NewTempDir()
        {
            var temp = Path.Combine(Path.GetTempPath(), "ShellIconOverlayIdentifierSorter-update");
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            Directory.CreateDirectory(temp);
            return temp;
        }

        private static async Task DownloadAsync(string url, string sha256, string target)
        {
            using (var http = NewClient())
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(target);
                await response.Content.CopyToAsync(file);
            }

            if (!string.IsNullOrEmpty(sha256))
            {
                await using var file = File.OpenRead(target);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(file));
                if (!hash.Equals(sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The download is damaged (checksum mismatch).");
            }
        }

        /// <summary>
        ///     Runs the newer MSI (it replaces this version: MajorUpgrade), then starts the app again
        /// </summary>
        private static async Task InstallMsiAsync(LatestInfo latest)
        {
            var temp = NewTempDir();
            var msi = Path.Combine(temp, "ShellIconOverlayIdentifierSorter.msi");
            await DownloadAsync(latest.msi, latest.msi_sha256, msi);

            var exe = Environment.ProcessPath ?? Path.Combine(AppDir, "ShellIconOverlayIdentifierSorter.exe");
            // cmd waits for msiexec, then starts the new version; this process exits so its files can be replaced
            var psi = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                Arguments = $"/c msiexec /i \"{msi}\" /passive /norestart & start \"\" \"{exe}\""
            };
            Process.Start(psi);
            Application.Current.Shutdown();
        }

        private static async Task InstallAsync(LatestInfo latest)
        {
            var temp = NewTempDir();
            var zip = Path.Combine(temp, "update.zip");
            await DownloadAsync(latest.url, latest.sha256, zip);

            var extracted = Path.Combine(temp, "files");
            ZipFile.ExtractToDirectory(zip, extracted);

            // A running exe can't be overwritten, but it can be renamed: move it aside, then copy the new files in.
            var exe = Environment.ProcessPath ?? Path.Combine(AppDir, "ShellIconOverlayIdentifierSorter.exe");
            var old = exe + OldSuffix;
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try
            {
                foreach (var src in Directory.GetFiles(extracted, "*", SearchOption.AllDirectories))
                {
                    var dst = Path.Combine(AppDir, Path.GetRelativePath(extracted, src));
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(src, dst, true);
                }
            }
            catch
            {
                // Put the running version back so the app still starts
                if (!File.Exists(exe)) File.Move(old, exe);
                throw;
            }

            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppDir });
            Application.Current.Shutdown();
        }

        private static HttpClient NewClient()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ShellIconOverlayIdentifierSorter/" + CurrentVersion);
            return http;
        }

        private static Version Normalize(Version v) =>
            new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
    }
}
