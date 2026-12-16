using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.Foundation.Metadata;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace H2SHotspot
{
    internal sealed class HotspotStatus
    {
        public bool Available;
        public bool IsOn;
        public bool InTransition;
        public int ClientCount;
        public int MaxClientCount;
        public string CurrentSsid;
        public string BandText = "–";
        public bool BandIs24;
        public string Problem;
    }

    internal sealed class HotspotResult
    {
        public bool Success;
        public string Message;
        public readonly List<string> Notes = new List<string>();
    }

    /// <summary>
    /// Controls the Windows Mobile hotspot through the WinRT NetworkOperatorTetheringManager.
    /// These calls work in a standard (non-elevated) user context.
    /// </summary>
    internal static class HotspotService
    {
        private const string ApConfigType = "Windows.Networking.NetworkOperators.NetworkOperatorTetheringAccessPointConfiguration";

        // Band selection exists since Windows 11 (SDK 22000); authentication kind since Windows 11 24H2 (SDK 26100).
        private static readonly bool BandApi = ApiPresent(() =>
            ApiInformation.IsPropertyPresent(ApConfigType, "Band") && ApiInformation.IsMethodPresent(ApConfigType, "IsBandSupported"));
        private static readonly bool AuthApi = ApiPresent(() =>
            ApiInformation.IsPropertyPresent(ApConfigType, "AuthenticationKind") && ApiInformation.IsMethodPresent(ApConfigType, "IsAuthenticationKindSupported"));

        private const string NoConnectionMessage =
            "Počítač nie je pripojený k žiadnej sieti. Windows spúšťa Mobilný hotspot len vtedy, keď má aktívne pripojenie " +
            "(Wi-Fi, ethernet alebo mobilné dáta), ktoré môže zdieľať. Pripojte sa k sieti a skúste znova.";

        private const string BandNotSettableNote =
            "Táto verzia Windows neumožňuje nastaviť pásmo programovo. Overte v Nastaveniach → Sieť a internet → Mobilný hotspot, " +
            "že je zvolené pásmo 2,4 GHz (tlačiareň H2S iné pásmo nepodporuje).";

        public static Task<HotspotStatus> GetStatusAsync() => Task.Run(() =>
        {
            var s = new HotspotStatus();
            try
            {
                var manager = CreateManager(out string problem);
                if (manager == null)
                {
                    s.Problem = problem;
                    return s;
                }
                s.Available = true;
                var state = manager.TetheringOperationalState;
                s.IsOn = state == TetheringOperationalState.On;
                s.InTransition = state == TetheringOperationalState.InTransition;
                s.ClientCount = (int)manager.ClientCount;
                s.MaxClientCount = (int)manager.MaxClientCount;
                var cfg = manager.GetCurrentAccessPointConfiguration();
                s.CurrentSsid = cfg.Ssid;
                if (BandApi)
                    ReadBand(cfg, s);
                else
                    s.BandText = "nedá sa zistiť";
            }
            catch (Exception ex)
            {
                s.Available = false;
                s.Problem = DescribeException(ex);
            }
            return s;
        });

        public static Task<HotspotResult> StartAsync(string ssid, string password) => Task.Run(async () =>
        {
            var result = new HotspotResult();
            try
            {
                var manager = CreateManager(out string problem);
                if (manager == null)
                {
                    result.Message = problem;
                    return result;
                }

                var cfg = manager.GetCurrentAccessPointConfiguration();
                bool credentialsChanged = false;
                if (!string.Equals(cfg.Ssid, ssid, StringComparison.Ordinal))
                {
                    cfg.Ssid = ssid;
                    credentialsChanged = true;
                }
                if (!string.Equals(cfg.Passphrase, password, StringComparison.Ordinal))
                {
                    cfg.Passphrase = password;
                    credentialsChanged = true;
                }

                bool bandChanged = false;
                if (BandApi)
                    bandChanged = TrySelect24GHz(cfg, result.Notes);
                else
                    result.Notes.Add(BandNotSettableNote);

                bool authChanged = AuthApi && TrySelectWpa2(cfg);

                if (credentialsChanged || bandChanged || authChanged)
                {
                    // New settings apply only when the hotspot starts, so a running hotspot has to be restarted.
                    if (manager.TetheringOperationalState == TetheringOperationalState.On)
                    {
                        var stop = await manager.StopTetheringAsync();
                        if (stop.Status != TetheringOperationStatus.Success)
                        {
                            result.Message = "Hotspot je zapnutý s inými údajmi a nepodarilo sa ho reštartovať. " + DescribeStatus(stop);
                            return result;
                        }
                    }

                    try
                    {
                        await manager.ConfigureAccessPointAsync(cfg);
                    }
                    catch (Exception) when (bandChanged || authChanged)
                    {
                        // Some adapters reject the band/security change (e.g. while connected to 5 GHz Wi-Fi); keep SSID and password at least.
                        cfg = manager.GetCurrentAccessPointConfiguration();
                        cfg.Ssid = ssid;
                        cfg.Passphrase = password;
                        await manager.ConfigureAccessPointAsync(cfg);
                        if (bandChanged)
                            result.Notes.Add("Windows odmietol prepnúť pásmo na 2,4 GHz (napr. ak je počítač pripojený k Wi-Fi v pásme 5 GHz). Nastavte pásmo ručne v Nastaveniach → Mobilný hotspot.");
                    }
                }

                if (manager.TetheringOperationalState != TetheringOperationalState.On)
                {
                    var start = await manager.StartTetheringAsync();
                    if (start.Status != TetheringOperationStatus.Success && start.Status.ToString() != "AlreadyOn")
                    {
                        result.Message = DescribeStatus(start);
                        return result;
                    }
                    result.Message = "Hotspot je zapnutý.";
                }
                else
                {
                    result.Message = "Hotspot už bol zapnutý.";
                }
                result.Success = true;

                if (BandApi)
                {
                    var check = new HotspotStatus();
                    ReadBand(manager.GetCurrentAccessPointConfiguration(), check);
                    if (!check.BandIs24 && !result.Notes.Exists(n => n.Contains("2,4 GHz")))
                        result.Notes.Add($"Pozor: hotspot používa pásmo „{check.BandText}“. Tlačiareň H2S sa pripojí len v pásme 2,4 GHz.");
                }
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = DescribeException(ex);
            }
            return result;
        });

        public static Task<HotspotResult> StopAsync() => Task.Run(async () =>
        {
            var result = new HotspotResult();
            try
            {
                var manager = CreateManager(out string problem);
                if (manager == null)
                {
                    result.Message = problem;
                    return result;
                }
                if (manager.TetheringOperationalState == TetheringOperationalState.Off)
                {
                    result.Success = true;
                    result.Message = "Hotspot už bol vypnutý.";
                    return result;
                }
                var stop = await manager.StopTetheringAsync();
                result.Success = stop.Status == TetheringOperationStatus.Success;
                result.Message = result.Success ? "Hotspot je vypnutý." : DescribeStatus(stop);
            }
            catch (Exception ex)
            {
                result.Message = DescribeException(ex);
            }
            return result;
        });

        /// <summary>Detailed text for the --diag report.</summary>
        public static string DescribeEnvironment()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"API pásma (Band): {(BandApi ? "áno" : "nie")}, API zabezpečenia (AuthenticationKind): {(AuthApi ? "áno" : "nie")}");
            try
            {
                var internet = NetworkInformation.GetInternetConnectionProfile();
                sb.AppendLine("Internetový profil: " + (internet?.ProfileName ?? "(žiadny)"));
                foreach (var p in NetworkInformation.GetConnectionProfiles())
                {
                    string level, cap;
                    try { level = p.GetNetworkConnectivityLevel().ToString(); } catch (Exception ex) { level = "chyba " + ex.Message; }
                    if (level == nameof(NetworkConnectivityLevel.None))
                        continue;
                    try { cap = NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(p).ToString(); }
                    catch (Exception ex) { cap = "chyba " + ex.Message; }
                    sb.AppendLine($"  Profil „{p.ProfileName}“: konektivita {level}, hotspot {cap}");
                }

                var manager = CreateManager(out string problem);
                if (manager == null)
                {
                    sb.AppendLine("Hotspot: nedostupný – " + problem);
                    return sb.ToString();
                }
                sb.AppendLine($"Stav hotspotu: {manager.TetheringOperationalState}, klienti {manager.ClientCount}/{manager.MaxClientCount}");
                var cfg = manager.GetCurrentAccessPointConfiguration();
                sb.AppendLine($"Aktuálne SSID v systéme: {cfg.Ssid}, dĺžka hesla: {cfg.Passphrase?.Length ?? 0}");
                if (BandApi)
                    sb.AppendLine(DescribeBands(cfg));
                if (AuthApi)
                    sb.AppendLine(DescribeAuth(cfg));
            }
            catch (Exception ex)
            {
                sb.AppendLine("Chyba: " + DescribeException(ex) + Environment.NewLine + ex);
            }
            return sb.ToString();
        }

        private static NetworkOperatorTetheringManager CreateManager(out string problem)
        {
            problem = null;
            var candidates = new List<ConnectionProfile>();
            var internet = NetworkInformation.GetInternetConnectionProfile();
            if (internet != null)
                candidates.Add(internet);
            foreach (var p in NetworkInformation.GetConnectionProfiles())
            {
                if (p == null || (internet != null && p.ProfileName == internet.ProfileName))
                    continue;
                try
                {
                    if (p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)
                        candidates.Add(p);
                }
                catch (Exception)
                {
                }
            }

            if (candidates.Count == 0)
            {
                problem = NoConnectionMessage;
                return null;
            }

            TetheringCapability? firstFailure = null;
            foreach (var profile in candidates)
            {
                TetheringCapability capability;
                try
                {
                    capability = NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile);
                }
                catch (Exception)
                {
                    continue;
                }
                if (capability == TetheringCapability.Enabled)
                    return NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
                if (firstFailure == null)
                    firstFailure = capability;
            }

            problem = firstFailure.HasValue
                ? DescribeCapability(firstFailure.Value)
                : "Mobilný hotspot nie je na tomto počítači dostupný.";
            return null;
        }

        // Band/authentication members are kept in separate non-inlined methods so the main methods
        // still JIT-compile on Windows builds whose metadata lacks these types.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadBand(NetworkOperatorTetheringAccessPointConfiguration cfg, HotspotStatus s)
        {
            var band = cfg.Band;
            s.BandIs24 = band == TetheringWiFiBand.TwoPointFourGigahertz;
            s.BandText = BandName(band);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TrySelect24GHz(NetworkOperatorTetheringAccessPointConfiguration cfg, List<string> notes)
        {
            if (cfg.Band == TetheringWiFiBand.TwoPointFourGigahertz)
                return false;
            if (!cfg.IsBandSupported(TetheringWiFiBand.TwoPointFourGigahertz))
            {
                notes.Add("Wi-Fi adaptér nepodporuje výber pásma 2,4 GHz pre hotspot – pásmo zostáva „" + BandName(cfg.Band) + "“.");
                return false;
            }
            cfg.Band = TetheringWiFiBand.TwoPointFourGigahertz;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TrySelectWpa2(NetworkOperatorTetheringAccessPointConfiguration cfg)
        {
            // Bambu Lab printers connect reliably with WPA2-Personal; WPA3-only hotspots are rejected.
            if (cfg.AuthenticationKind == TetheringWiFiAuthenticationKind.Wpa2)
                return false;
            if (!cfg.IsAuthenticationKindSupported(TetheringWiFiAuthenticationKind.Wpa2))
                return false;
            cfg.AuthenticationKind = TetheringWiFiAuthenticationKind.Wpa2;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string DescribeBands(NetworkOperatorTetheringAccessPointConfiguration cfg)
        {
            var supported = new List<string>();
            foreach (TetheringWiFiBand b in Enum.GetValues(typeof(TetheringWiFiBand)))
            {
                try
                {
                    if (b != TetheringWiFiBand.Auto && cfg.IsBandSupported(b))
                        supported.Add(BandName(b));
                }
                catch (Exception)
                {
                }
            }
            return $"Pásmo: {BandName(cfg.Band)}, podporované: {(supported.Count > 0 ? string.Join(", ", supported) : "žiadne/neznáme")}";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string DescribeAuth(NetworkOperatorTetheringAccessPointConfiguration cfg) =>
            $"Zabezpečenie: {cfg.AuthenticationKind}";

        private static string BandName(TetheringWiFiBand band)
        {
            switch (band)
            {
                case TetheringWiFiBand.Auto: return "Automatické";
                case TetheringWiFiBand.TwoPointFourGigahertz: return "2,4 GHz";
                case TetheringWiFiBand.FiveGigahertz: return "5 GHz";
                default: return band.ToString() == "SixGigahertz" ? "6 GHz" : band.ToString();
            }
        }

        private static string DescribeCapability(TetheringCapability capability)
        {
            switch (capability)
            {
                case TetheringCapability.DisabledByGroupPolicy:
                    return "Mobilný hotspot je zakázaný firemnou politikou (Group Policy / Intune). Kontaktujte IT oddelenie.";
                case TetheringCapability.DisabledByHardwareLimitation:
                    return "Mobilný hotspot nie je dostupný: Wi-Fi je vypnutá alebo Wi-Fi adaptér hotspot nepodporuje. Zapnite Wi-Fi a skúste znova.";
                case TetheringCapability.DisabledByOperator:
                    return "Zdieľanie pripojenia zakázal mobilný operátor.";
                case TetheringCapability.DisabledBySku:
                    return "Táto edícia Windows nepodporuje Mobilný hotspot.";
                case TetheringCapability.DisabledByRequiredAppNotInstalled:
                    return "Na zdieľanie tohto pripojenia chýba aplikácia operátora.";
                case TetheringCapability.DisabledBySystemCapability:
                    return "Systém tejto aplikácii nepovolil ovládať Mobilný hotspot (pravdepodobne firemná politika).";
                case TetheringCapability.DisabledDueToUnknownCause:
                    return "Mobilný hotspot nie je dostupný (neznáma príčina). Skontrolujte, či je zapnutá Wi-Fi a či funguje hotspot v Nastaveniach.";
                default:
                    return $"Mobilný hotspot nie je dostupný ({capability}).";
            }
        }

        private static string DescribeStatus(NetworkOperatorTetheringOperationResult r)
        {
            string text;
            switch (r.Status)
            {
                case TetheringOperationStatus.WiFiDeviceOff:
                    text = "Wi-Fi je vypnutá. Zapnite Wi-Fi (rýchle nastavenia na paneli úloh) a skúste znova.";
                    break;
                case TetheringOperationStatus.MobileBroadbandDeviceOff:
                    text = "Mobilné dátové pripojenie je vypnuté.";
                    break;
                case TetheringOperationStatus.EntitlementCheckTimeout:
                case TetheringOperationStatus.EntitlementCheckFailure:
                    text = "Operátor neoveril oprávnenie na zdieľanie pripojenia.";
                    break;
                case TetheringOperationStatus.OperationInProgress:
                    text = "S hotspotom práve prebieha iná operácia. Počkajte chvíľu a skúste znova.";
                    break;
                case TetheringOperationStatus.BluetoothDeviceOff:
                    text = "Bluetooth je vypnutý.";
                    break;
                case TetheringOperationStatus.NetworkLimitedConnectivity:
                    text = "Sieťové pripojenie má obmedzenú konektivitu, preto Windows hotspot nespustil.";
                    break;
                default:
                    text = $"Windows operáciu s hotspotom nevykonal (stav: {r.Status}).";
                    break;
            }
            if (!string.IsNullOrWhiteSpace(r.AdditionalErrorMessage))
                text += " Podrobnosti: " + r.AdditionalErrorMessage.Trim();
            return text;
        }

        internal static string DescribeException(Exception ex)
        {
            if (ex is AggregateException agg && agg.InnerException != null)
                ex = agg.InnerException;
            const int AccessDenied = unchecked((int)0x80070005);
            if (ex is UnauthorizedAccessException || ex.HResult == AccessDenied)
                return "Windows zamietol prístup k Mobilnému hotspotu. Pravdepodobne ho blokuje firemná politika – kontaktujte IT oddelenie.";
            if (ex is TypeLoadException || ex is MissingMethodException || ex is COMException && ex.HResult == unchecked((int)0x80040154))
                return "Táto verzia Windows nepodporuje ovládanie Mobilného hotspotu z aplikácie (vyžaduje sa Windows 10 1607 alebo novší).";
            return $"Neočakávaná chyba pri ovládaní hotspotu: {ex.Message.Trim()} (0x{ex.HResult:X8}).";
        }

        private static bool ApiPresent(Func<bool> check)
        {
            try
            {
                return check();
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
