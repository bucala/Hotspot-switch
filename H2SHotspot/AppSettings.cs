using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace H2SHotspot
{
#pragma warning disable CS0649 // Fields are populated by DataContractJsonSerializer.
    [DataContract]
    internal sealed class ConfigFile
    {
        [DataMember(Name = "ssid", EmitDefaultValue = false, Order = 1)]
        public string Ssid;

        /// <summary>Plain-text password; intended for the IT-distributed defaults file.</summary>
        [DataMember(Name = "password", EmitDefaultValue = false, Order = 2)]
        public string Password;

        /// <summary>Password encrypted with Windows DPAPI (CurrentUser); used in the per-user config.</summary>
        [DataMember(Name = "passwordProtected", EmitDefaultValue = false, Order = 3)]
        public string PasswordProtected;

        [DataMember(Name = "sharedLockPath", EmitDefaultValue = false, Order = 4)]
        public string SharedLockPath;

        /// <summary>Honored only in the defaults file next to the exe, never in the per-user config.</summary>
        [DataMember(Name = "unlockCodeHash", EmitDefaultValue = false, Order = 5)]
        public string UnlockCodeHash;
    }
#pragma warning restore CS0649

    /// <summary>
    /// Effective settings. Precedence (lowest to highest): built-in values,
    /// H2SHotspot.defaults.json next to the exe, %APPDATA%\H2SHotspot\config.json.
    /// </summary>
    internal sealed class AppSettings
    {
        internal const string BuiltInSsid = "H2S-Hotspot";
        internal const string BuiltInPassword = "BambuH2S-2026";
        private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("H2SHotspot.v1");

        public string Ssid;
        public string Password;
        public string SharedLockPath = "";
        public string UnlockCodeHash = CodeProtector.BuiltInCodeHash;
        public readonly List<string> Sources = new List<string>();

        public static string UserConfigPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "H2SHotspot", "config.json");

        public static string DefaultsPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "H2SHotspot.defaults.json");

        public bool HasSharedLock => !string.IsNullOrWhiteSpace(SharedLockPath);

        public static AppSettings Load(out string warning)
        {
            var warnings = new List<string>();
            var s = new AppSettings { Ssid = BuiltInSsid, Password = BuiltInPassword };
            s.Sources.Add("vstavané hodnoty");

            if (File.Exists(DefaultsPath))
            {
                try
                {
                    var d = Json.Read<ConfigFile>(DefaultsPath);
                    if (!string.IsNullOrEmpty(d.Ssid)) s.Ssid = d.Ssid;
                    if (!string.IsNullOrEmpty(d.Password)) s.Password = d.Password;
                    if (d.SharedLockPath != null) s.SharedLockPath = d.SharedLockPath;
                    if (!string.IsNullOrWhiteSpace(d.UnlockCodeHash))
                    {
                        if (CodeProtector.IsValidHash(d.UnlockCodeHash))
                            s.UnlockCodeHash = d.UnlockCodeHash;
                        else
                            warnings.Add("Hodnota „unlockCodeHash“ v súbore H2SHotspot.defaults.json je neplatná – používa sa vstavaný kód.");
                    }
                    s.Sources.Add(DefaultsPath);
                }
                catch (Exception ex)
                {
                    warnings.Add($"Súbor H2SHotspot.defaults.json sa nepodarilo načítať ({ex.Message.Trim()}).");
                }
            }

            if (File.Exists(UserConfigPath))
            {
                try
                {
                    var u = Json.Read<ConfigFile>(UserConfigPath);
                    if (!string.IsNullOrEmpty(u.Ssid)) s.Ssid = u.Ssid;
                    if (!string.IsNullOrEmpty(u.PasswordProtected))
                    {
                        try
                        {
                            s.Password = Unprotect(u.PasswordProtected);
                        }
                        catch (CryptographicException)
                        {
                            warnings.Add("Uložené heslo sa nepodarilo dešifrovať (iný používateľský profil) – používa sa predvolené heslo.");
                        }
                    }
                    else if (!string.IsNullOrEmpty(u.Password))
                    {
                        s.Password = u.Password;
                    }
                    if (u.SharedLockPath != null) s.SharedLockPath = u.SharedLockPath;
                    s.Sources.Add(UserConfigPath);
                }
                catch (Exception ex)
                {
                    warnings.Add($"Používateľská konfigurácia sa nepodarilo načítať ({ex.Message.Trim()}) – používajú sa predvolené údaje.");
                }
            }

            warning = warnings.Count > 0 ? string.Join(Environment.NewLine, warnings) : null;
            return s;
        }

        public void Save()
        {
            var file = new ConfigFile
            {
                Ssid = Ssid,
                PasswordProtected = Protect(Password),
                SharedLockPath = SharedLockPath ?? ""
            };
            Directory.CreateDirectory(Path.GetDirectoryName(UserConfigPath));
            string temp = UserConfigPath + ".tmp";
            Json.Write(temp, file);
            File.Copy(temp, UserConfigPath, true);
            File.Delete(temp);
        }

        public static string ValidateSsid(string ssid)
        {
            if (string.IsNullOrEmpty(ssid))
                return "SSID nesmie byť prázdne.";
            if (ssid.Trim() != ssid)
                return "SSID nesmie začínať ani končiť medzerou.";
            if (Encoding.UTF8.GetByteCount(ssid) > 32)
                return "SSID môže mať najviac 32 bajtov (bez diakritiky približne 32 znakov).";
            return null;
        }

        public static string ValidatePassword(string password)
        {
            if (string.IsNullOrEmpty(password) || password.Length < 8 || password.Length > 63)
                return "Heslo musí mať 8 až 63 znakov.";
            foreach (char c in password)
            {
                if (c < 0x20 || c > 0x7E)
                    return "Heslo môže obsahovať iba znaky bez diakritiky (písmená a–z, A–Z, číslice a bežné symboly).";
            }
            return null;
        }

        public static string ValidateLockPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            try
            {
                string expanded = Environment.ExpandEnvironmentVariables(path.Trim());
                if (!Path.IsPathRooted(expanded))
                    return "Cesta k zdieľanému súboru musí byť úplná, napr. \\\\server\\zdielane\\H2S-hotspot.lock alebo S:\\Tlac\\H2S-hotspot.lock.";
                Path.GetFullPath(expanded);
            }
            catch (Exception)
            {
                return "Cesta k zdieľanému súboru obsahuje neplatné znaky.";
            }
            return null;
        }

        private static string Protect(string plain)
        {
            byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain ?? ""), DpapiEntropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(data);
        }

        private static string Unprotect(string protectedBase64)
        {
            byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), DpapiEntropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        }
    }

    internal static class Json
    {
        public static T Read<T>(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            using (var ms = new MemoryStream(bytes, offset, bytes.Length - offset))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(ms);
        }

        public static void Write<T>(string path, T value)
        {
            using (var fs = File.Create(path))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(fs, new UTF8Encoding(false), false, true, "  "))
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(writer, value);
                writer.Flush();
            }
        }
    }
}
