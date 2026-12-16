using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace H2SHotspot
{
    internal enum NeighborhoodState
    {
        NotChecked,
        Free,
        Conflict,
        Error
    }

    internal sealed class ScanResult
    {
        public NeighborhoodState State;
        public string Message;
        public int NetworksSeen;
        public int MatchSignal = -1;
        public int MatchAccessPoints;
        public string Method;
        public DateTime Time = DateTime.Now;

        public static ScanResult Fail(string message, string method) =>
            new ScanResult { State = NeighborhoodState.Error, Message = message, Method = method };
    }

    /// <summary>
    /// Scans nearby Wi-Fi networks via the native WLAN API (no admin rights needed) and falls back to
    /// "netsh wlan show networks mode=bssid" when the API is unavailable.
    /// </summary>
    internal static class WifiScanner
    {
        internal const string LocationDeniedMessage =
            "Windows neumožnil prečítať zoznam okolitých Wi-Fi sietí, pretože aplikácie nemajú prístup k polohe. " +
            "Zapnite: Nastavenia → Ochrana osobných údajov a zabezpečenie → Poloha → „Služby určovania polohy“ a " +
            "„Povoliť aplikáciám pracovnej plochy prístup k vašej polohe“. Ak sú voľby zašednuté, spravuje ich IT oddelenie.";

        internal const string RadioOffMessage =
            "Wi-Fi je vypnutá, preto nie je možné skontrolovať okolie. Zapnite Wi-Fi (rýchle nastavenia na paneli úloh) a skúste znova.";

        private const string NoAdapterMessage = "V počítači sa nenašiel žiadny Wi-Fi adaptér (alebo je zakázaný).";
        private const string ServiceMessage = "Služba „Automatická konfigurácia siete WLAN“ (WLAN AutoConfig) nebeží. Kontaktujte IT oddelenie.";

        public static Task<ScanResult> ScanAsync(string targetSsid) => Task.Run(() =>
        {
            ScanResult native;
            try
            {
                native = ScanNative(targetSsid);
            }
            catch (DllNotFoundException)
            {
                return ScanNetsh(targetSsid);
            }
            catch (EntryPointNotFoundException)
            {
                return ScanNetsh(targetSsid);
            }
            catch (Exception ex)
            {
                native = ScanResult.Fail("Neočakávaná chyba pri skenovaní Wi-Fi: " + ex.Message, "wlanapi");
            }

            if (native.State == NeighborhoodState.Error && native.Method == "wlanapi-unknown")
            {
                var fallback = ScanNetsh(targetSsid);
                if (fallback.State != NeighborhoodState.Error)
                    return fallback;
            }
            return native;
        });

        private static ScanResult ScanNative(string targetSsid)
        {
            uint rc = WlanOpenHandle(2, IntPtr.Zero, out _, out IntPtr client);
            if (rc != 0)
                return FromWin32(rc);

            var pending = new HashSet<Guid>();
            var scanDone = new ManualResetEvent(false);
            WlanNotificationCallback callback = (ref WLAN_NOTIFICATION_DATA data, IntPtr context) =>
            {
                if (data.NotificationSource != WLAN_NOTIFICATION_SOURCE_ACM)
                    return;
                if (data.NotificationCode == AcmScanComplete || data.NotificationCode == AcmScanFail)
                {
                    lock (pending)
                    {
                        pending.Remove(data.InterfaceGuid);
                        if (pending.Count == 0)
                            scanDone.Set();
                    }
                }
            };
            bool registered = false;

            try
            {
                var interfaces = EnumInterfaces(client, out rc);
                if (rc != 0)
                    return FromWin32(rc);
                if (interfaces.Count == 0)
                    return ScanResult.Fail(NoAdapterMessage, "wlanapi");

                var active = interfaces.FindAll(id => !IsRadioOff(client, id));
                if (active.Count == 0)
                    return ScanResult.Fail(RadioOffMessage, "wlanapi");

                registered = WlanRegisterNotification(client, WLAN_NOTIFICATION_SOURCE_ACM, true, callback, IntPtr.Zero, IntPtr.Zero, out _) == 0;

                int started = 0;
                lock (pending)
                {
                    foreach (var id in active)
                    {
                        Guid g = id;
                        uint s = WlanScan(client, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                        if (s == ErrorAccessDenied)
                            return ScanResult.Fail(LocationDeniedMessage, "wlanapi");
                        if (s == 0)
                        {
                            pending.Add(id);
                            started++;
                        }
                    }
                }

                // A fresh scan takes about 2–4 s; results from the cached list are used if it does not finish in time.
                if (started > 0)
                {
                    if (registered)
                        scanDone.WaitOne(TimeSpan.FromSeconds(6));
                    else
                        Thread.Sleep(4000);
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                var result = new ScanResult { State = NeighborhoodState.Free, Method = "wlanapi" };
                bool anyList = false;
                uint lastError = 0;
                foreach (var id in active)
                {
                    Guid g = id;
                    uint r = WlanGetAvailableNetworkList(client, ref g, 0, IntPtr.Zero, out IntPtr list);
                    if (r == ErrorAccessDenied)
                        return ScanResult.Fail(LocationDeniedMessage, "wlanapi");
                    if (r != 0)
                    {
                        lastError = r;
                        continue;
                    }
                    anyList = true;
                    try
                    {
                        int count = Marshal.ReadInt32(list);
                        int size = Marshal.SizeOf(typeof(WLAN_AVAILABLE_NETWORK));
                        for (int i = 0; i < count; i++)
                        {
                            var n = (WLAN_AVAILABLE_NETWORK)Marshal.PtrToStructure(IntPtr.Add(list, 8 + i * size), typeof(WLAN_AVAILABLE_NETWORK));
                            int len = (int)Math.Min(n.dot11Ssid.uSSIDLength, 32u);
                            if (len == 0)
                                continue;
                            string ssid = Encoding.UTF8.GetString(n.dot11Ssid.ucSSID, 0, len);
                            seen.Add(ssid);
                            if (string.Equals(ssid, targetSsid, StringComparison.Ordinal))
                            {
                                result.State = NeighborhoodState.Conflict;
                                result.MatchSignal = Math.Max(result.MatchSignal, (int)n.wlanSignalQuality);
                                result.MatchAccessPoints = Math.Max(result.MatchAccessPoints, (int)n.uNumberOfBssids);
                            }
                        }
                    }
                    finally
                    {
                        WlanFreeMemory(list);
                    }
                }

                if (!anyList)
                    return FromWin32(lastError);

                result.NetworksSeen = seen.Count;
                result.Message = BuildMessage(result, targetSsid);
                return result;
            }
            finally
            {
                if (registered)
                    WlanRegisterNotification(client, WLAN_NOTIFICATION_SOURCE_NONE, true, null, IntPtr.Zero, IntPtr.Zero, out _);
                WlanCloseHandle(client, IntPtr.Zero);
                GC.KeepAlive(callback);
            }
        }

        private static ScanResult ScanNetsh(string targetSsid)
        {
            const string method = "netsh";
            try
            {
                var psi = new ProcessStartInfo("netsh.exe", "wlan show networks mode=bssid")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
                };
                string output;
                using (var p = Process.Start(psi))
                {
                    var read = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(15000))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        return ScanResult.Fail("Príkaz netsh neodpovedal včas.", method);
                    }
                    output = read.Result;
                }

                string lower = output.ToLowerInvariant();
                if (lower.Contains("location") || lower.Contains("poloh"))
                    return ScanResult.Fail(LocationDeniedMessage, method);

                var result = new ScanResult { State = NeighborhoodState.Free, Method = method };
                var ssidLine = new Regex(@"^\s*SSID\s+\d+\s*:\s?(.*)$");
                var signalLine = new Regex(@":\s*(\d{1,3})\s*%\s*$");
                bool inTarget = false;
                bool anySsid = false;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string raw in output.Split('\n'))
                {
                    string line = raw.TrimEnd('\r');
                    var m = ssidLine.Match(line);
                    if (m.Success)
                    {
                        anySsid = true;
                        string ssid = m.Groups[1].Value;
                        inTarget = string.Equals(ssid, targetSsid, StringComparison.Ordinal);
                        if (ssid.Length > 0)
                            seen.Add(ssid);
                        if (inTarget)
                            result.State = NeighborhoodState.Conflict;
                        continue;
                    }
                    if (inTarget)
                    {
                        if (Regex.IsMatch(line, @"^\s*BSSID\s+\d+\s*:"))
                            result.MatchAccessPoints++;
                        var s = signalLine.Match(line);
                        if (s.Success)
                            result.MatchSignal = Math.Max(result.MatchSignal, int.Parse(s.Groups[1].Value, CultureInfo.InvariantCulture));
                    }
                }

                if (!anySsid && (lower.Contains("not running") || lower.Contains("wlansvc")))
                    return ScanResult.Fail(ServiceMessage, method);
                if (!anySsid && (lower.Contains("powered down") || lower.Contains("vypnut")))
                    return ScanResult.Fail(RadioOffMessage, method);

                result.NetworksSeen = seen.Count;
                result.Message = BuildMessage(result, targetSsid);
                return result;
            }
            catch (Exception ex)
            {
                return ScanResult.Fail("Wi-Fi siete sa nepodarilo zistiť: " + ex.Message, method);
            }
        }

        private static string BuildMessage(ScanResult r, string ssid)
        {
            if (r.State == NeighborhoodState.Conflict)
            {
                string signal = r.MatchSignal >= 0 ? $", sila signálu {r.MatchSignal} %" : "";
                return $"V okolí už vysiela sieť „{ssid}“{signal}.";
            }
            return $"V okolí sa nenašla sieť „{ssid}“ (viditeľných sietí: {r.NetworksSeen}).";
        }

        private static ScanResult FromWin32(uint code)
        {
            switch (code)
            {
                case ErrorAccessDenied:
                    return ScanResult.Fail(LocationDeniedMessage, "wlanapi");
                case ErrorServiceNotActive:
                    return ScanResult.Fail(ServiceMessage, "wlanapi");
                case ErrorNotFound:
                case ErrorDeviceNotAvailable:
                    return ScanResult.Fail(NoAdapterMessage, "wlanapi");
                case ErrorNdisDot11PowerStateInvalid:
                    return ScanResult.Fail(RadioOffMessage, "wlanapi");
                default:
                    return ScanResult.Fail($"Wi-Fi siete sa nepodarilo zistiť (kód chyby {code}).", "wlanapi-unknown");
            }
        }

        private static List<Guid> EnumInterfaces(IntPtr client, out uint rc)
        {
            var result = new List<Guid>();
            rc = WlanEnumInterfaces(client, IntPtr.Zero, out IntPtr list);
            if (rc != 0)
                return result;
            try
            {
                int count = Marshal.ReadInt32(list);
                for (int i = 0; i < count; i++)
                {
                    // WLAN_INTERFACE_INFO = GUID (16) + WCHAR[256] (512) + state (4)
                    IntPtr item = IntPtr.Add(list, 8 + i * 532);
                    result.Add((Guid)Marshal.PtrToStructure(item, typeof(Guid)));
                }
            }
            finally
            {
                WlanFreeMemory(list);
            }
            return result;
        }

        private static bool IsRadioOff(IntPtr client, Guid id)
        {
            uint rc = WlanQueryInterface(client, ref id, WlanIntfOpcodeRadioState, IntPtr.Zero, out _, out IntPtr data, IntPtr.Zero);
            if (rc != 0 || data == IntPtr.Zero)
                return false;
            try
            {
                // WLAN_RADIO_STATE = DWORD count + WLAN_PHY_RADIO_STATE[64] { DWORD index; DWORD software; DWORD hardware }
                int phys = Marshal.ReadInt32(data);
                if (phys <= 0)
                    return false;
                for (int i = 0; i < phys && i < 64; i++)
                {
                    int software = Marshal.ReadInt32(data, 4 + i * 12 + 4);
                    int hardware = Marshal.ReadInt32(data, 4 + i * 12 + 8);
                    if (software != Dot11RadioStateOff && hardware != Dot11RadioStateOff)
                        return false;
                }
                return true;
            }
            finally
            {
                WlanFreeMemory(data);
            }
        }

        internal static int NativeStructSize => Marshal.SizeOf(typeof(WLAN_AVAILABLE_NETWORK));

        #region Native WLAN API

        private const uint ErrorAccessDenied = 5;
        private const uint ErrorNotFound = 1168;
        private const uint ErrorDeviceNotAvailable = 4319;
        private const uint ErrorServiceNotActive = 1062;
        private const uint ErrorNdisDot11PowerStateInvalid = 0x80342002;
        private const uint WLAN_NOTIFICATION_SOURCE_NONE = 0;
        private const uint WLAN_NOTIFICATION_SOURCE_ACM = 0x8;
        private const uint AcmScanComplete = 7;
        private const uint AcmScanFail = 8;
        private const int WlanIntfOpcodeRadioState = 4;
        private const int Dot11RadioStateOff = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct WLAN_NOTIFICATION_DATA
        {
            public uint NotificationSource;
            public uint NotificationCode;
            public Guid InterfaceGuid;
            public uint dwDataSize;
            public IntPtr pData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DOT11_SSID
        {
            public uint uSSIDLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] ucSSID;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_AVAILABLE_NETWORK
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string strProfileName;
            public DOT11_SSID dot11Ssid;
            public uint dot11BssType;
            public uint uNumberOfBssids;
            public int bNetworkConnectable;
            public uint wlanNotConnectableReason;
            public uint uNumberOfPhyTypes;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
            public uint[] dot11PhyTypes;
            public int bMorePhyTypes;
            public uint wlanSignalQuality;
            public int bSecurityEnabled;
            public uint dot11DefaultAuthAlgorithm;
            public uint dot11DefaultCipherAlgorithm;
            public uint dwFlags;
            public uint dwReserved;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void WlanNotificationCallback(ref WLAN_NOTIFICATION_DATA data, IntPtr context);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanScan(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr dot11Ssid, IntPtr ieData, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanGetAvailableNetworkList(IntPtr clientHandle, ref Guid interfaceGuid, uint flags, IntPtr reserved, out IntPtr networkList);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opCode, IntPtr reserved, out uint dataSize, out IntPtr data, IntPtr opcodeValueType);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanRegisterNotification(IntPtr clientHandle, uint notifSource, bool ignoreDuplicate, WlanNotificationCallback callback, IntPtr context, IntPtr reserved, out uint prevNotifSource);

        [DllImport("wlanapi.dll")]
        private static extern void WlanFreeMemory(IntPtr memory);

        #endregion
    }
}
