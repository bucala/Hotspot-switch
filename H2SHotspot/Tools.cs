using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace H2SHotspot
{
    /// <summary>Hotspot switch.exe --hash &lt;code&gt;: creates the unlockCodeHash value for H2SHotspot.defaults.json.</summary>
    internal static class HashTool
    {
        public static int Run(string[] args)
        {
            string code = args.Length > 1 ? args[1] : null;
            if (string.IsNullOrWhiteSpace(code))
            {
                Report("Použitie: Hotspot switch.exe --hash <nový kód>", true);
                return 1;
            }

            string hash = CodeProtector.CreateHash(code);
            if (Console.IsOutputRedirected)
            {
                Console.Out.WriteLine(hash);
                return 0;
            }
            try { Clipboard.SetText(hash); } catch (Exception) { }
            MessageBox.Show(
                "Hash kódu (už je skopírovaný do schránky):\n\n" + hash +
                "\n\nVložte ho do súboru H2SHotspot.defaults.json ako hodnotu \"unlockCodeHash\".",
                "Hotspot switch – hash kódu", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        private static void Report(string text, bool error)
        {
            if (Console.IsOutputRedirected)
                Console.Out.WriteLine(text);
            else
                MessageBox.Show(text, "Hotspot switch", MessageBoxButtons.OK, error ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
    }

    /// <summary>Hotspot switch.exe --diag [súbor]: writes a support report (the password itself is never included).</summary>
    internal static class Diagnostics
    {
        public static int Run(string outputPath)
        {
            string report;
            try
            {
                report = Task.Run(BuildAsync).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                report = "Diagnostika zlyhala: " + ex;
            }

            string path = outputPath ?? Path.Combine(Path.GetTempPath(), "H2SHotspot-diagnostika.txt");
            File.WriteAllText(path, report, new UTF8Encoding(true));
            if (outputPath == null)
                Process.Start("notepad.exe", "\"" + path + "\"");
            return 0;
        }

        private static async Task<string> BuildAsync()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Hotspot switch – diagnostika");
            sb.AppendLine("Čas: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"));
            sb.AppendLine("Verzia aplikácie: " + Application.ProductVersion);
            sb.AppendLine("Windows: " + WindowsVersion());
            sb.AppendLine($"Používateľ: {SharedLock.Identity}, správca (elevated): {(IsElevated() ? "áno" : "nie")}, 64-bit proces: {(Environment.Is64BitProcess ? "áno" : "nie")}");
            sb.AppendLine();

            var settings = AppSettings.Load(out string warning);
            sb.AppendLine("[Konfigurácia]");
            sb.AppendLine("Zdroje: " + string.Join(" → ", settings.Sources));
            sb.AppendLine("SSID: " + settings.Ssid);
            sb.AppendLine("Dĺžka hesla: " + settings.Password.Length);
            sb.AppendLine("Zdieľaný súbor: " + (settings.HasSharedLock ? settings.SharedLockPath : "(nenastavený)"));
            sb.AppendLine("Vlastný kód odomknutia: " + (settings.UnlockCodeHash == CodeProtector.BuiltInCodeHash ? "nie (vstavaný)" : "áno"));
            if (warning != null)
                sb.AppendLine("Upozornenie: " + warning);
            sb.AppendLine();

            sb.AppendLine("[Mobilný hotspot]");
            sb.AppendLine(HotspotService.DescribeEnvironment());

            sb.AppendLine("[Kontrola okolia]");
            var scan = await WifiScanner.ScanAsync(settings.Ssid);
            sb.AppendLine($"Výsledok: {scan.State} (metóda {scan.Method}, štruktúra WLAN {WifiScanner.NativeStructSize} B)");
            sb.AppendLine("Správa: " + scan.Message);
            if (scan.State == NeighborhoodState.Conflict)
                sb.AppendLine($"Zhoda: signál {scan.MatchSignal} %, prístupových bodov {scan.MatchAccessPoints}");
            sb.AppendLine();

            if (settings.HasSharedLock)
            {
                sb.AppendLine("[Zdieľaný stav]");
                sb.AppendLine("Súbor: " + SharedLock.ResolvePath(settings.SharedLockPath));
                var info = await SharedLock.ReadAsync(settings.SharedLockPath);
                sb.AppendLine(info.Error ?? (info.Exists ? "Záznam: " + info.Content : "Voľné (súbor neexistuje)"));
            }
            return sb.ToString();
        }

        private static string WindowsVersion()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    return $"{key?.GetValue("ProductName")} {key?.GetValue("DisplayVersion")} (build {key?.GetValue("CurrentBuild")}.{key?.GetValue("UBR")})";
                }
            }
            catch (Exception)
            {
                return Environment.OSVersion.VersionString;
            }
        }

        private static bool IsElevated()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}
