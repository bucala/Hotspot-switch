using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace H2SHotspot
{
    internal sealed class SharedLockInfo
    {
        public bool Exists;
        public bool IsMine;
        public string Content;
        public string Error;
    }

    /// <summary>
    /// Optional shared state file (e.g. on a network drive) with one line "User (PC) | dd.MM.yyyy HH:mm:ss".
    /// All file access runs with a timeout so an unreachable share never freezes the UI.
    /// </summary>
    internal static class SharedLock
    {
        public const string DefaultFileName = "H2S-hotspot.lock";
        private const int TimeoutMs = 5000;

        public static string Identity => $"{Environment.UserName} ({Environment.MachineName})";

        public static Task<SharedLockInfo> ReadAsync(string configuredPath) =>
            RunAsync(configuredPath, Read);

        public static Task<SharedLockInfo> AcquireAsync(string configuredPath) =>
            RunAsync(configuredPath, path =>
            {
                Read(path);
                string line = $"{Identity} | {DateTime.Now:dd.MM.yyyy HH:mm:ss}";
                File.WriteAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
                return Read(path);
            });

        /// <summary>Removes the record only when it belongs to the current user and computer.</summary>
        public static Task<SharedLockInfo> ReleaseAsync(string configuredPath) =>
            RunAsync(configuredPath, path =>
            {
                var current = Read(path);
                if (current.Exists && current.IsMine)
                {
                    File.Delete(path);
                    return Read(path);
                }
                return current;
            });

        public static string ResolvePath(string configuredPath)
        {
            string path = Environment.ExpandEnvironmentVariables(configuredPath.Trim());
            if (path.EndsWith("\\", StringComparison.Ordinal) || path.EndsWith("/", StringComparison.Ordinal) || Directory.Exists(path))
                path = Path.Combine(path, DefaultFileName);
            return path;
        }

        private static SharedLockInfo Read(string path)
        {
            // File.Exists also returns false for an unreachable share, so verify the folder first
            // to avoid reporting "free" when the state is actually unknown.
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                throw new DirectoryNotFoundException(dir);
            if (!File.Exists(path))
                return new SharedLockInfo();

            string content;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(fs, Encoding.UTF8))
                content = reader.ReadLine()?.Trim() ?? "";

            return new SharedLockInfo
            {
                Exists = true,
                Content = content.Length > 0 ? content : "(prázdny záznam)",
                IsMine = content.StartsWith(Identity + " |", StringComparison.OrdinalIgnoreCase)
            };
        }

        private static async Task<SharedLockInfo> RunAsync(string configuredPath, Func<string, SharedLockInfo> action)
        {
            if (string.IsNullOrWhiteSpace(configuredPath))
                return new SharedLockInfo();

            var work = Task.Run(() => action(ResolvePath(configuredPath)));
            var finished = await Task.WhenAny(work, Task.Delay(TimeoutMs)).ConfigureAwait(false);
            if (finished != work)
            {
                _ = work.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return new SharedLockInfo { Error = "Zdieľaný priečinok neodpovedá. Skontrolujte pripojenie k firemnej sieti alebo VPN." };
            }
            try
            {
                return await work.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return new SharedLockInfo { Error = Describe(ex) };
            }
        }

        private static string Describe(Exception ex)
        {
            switch (ex)
            {
                case UnauthorizedAccessException _:
                    return "Nemáte oprávnenie čítať alebo zapisovať do zdieľaného priečinka.";
                case DirectoryNotFoundException _:
                    return "Zdieľaný priečinok neexistuje alebo nie je dostupný.";
                case IOException io when io.HResult == unchecked((int)0x80070035) || io.HResult == unchecked((int)0x80070043):
                    return "Sieťová cesta k zdieľanému súboru sa nenašla. Skontrolujte pripojenie k firemnej sieti alebo VPN.";
                case IOException io:
                    return "Zdieľaný súbor nie je dostupný: " + io.Message.Trim();
                case ArgumentException _:
                case NotSupportedException _:
                    return "Cesta k zdieľanému súboru je neplatná.";
                default:
                    return "Chyba pri práci so zdieľaným súborom: " + ex.Message.Trim();
            }
        }
    }
}
