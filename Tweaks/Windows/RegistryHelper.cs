using System;
using System.Collections.Generic;
using Untweak.Models;
using Microsoft.Win32;

namespace Untweak.Tweaks.Windows
{
    public static class RegistryHelper
    {
        public static RegistryHive ParseHive(string name)
        {
            if (string.Equals(name, "HKLM", StringComparison.OrdinalIgnoreCase))
                return RegistryHive.LocalMachine;
            if (string.Equals(name, "HKU", StringComparison.OrdinalIgnoreCase))
                return RegistryHive.Users;
            return RegistryHive.CurrentUser;
        }

        public static string HiveToString(RegistryHive hive)
        {
            if (hive == RegistryHive.LocalMachine) return "HKLM";
            if (hive == RegistryHive.Users) return "HKU";
            return "HKCU";
        }

        public static RegistryBackupEntry Capture(RegistryHive hive, string subKey, string valueName)
        {
            var entry = new RegistryBackupEntry
            {
                Hive = HiveToString(hive),
                SubKey = subKey,
                ValueName = valueName,
                Existed = false
            };

            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            if (key == null) return entry;

            var val = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (val == null) return entry;

            entry.Existed = true;
            var kind = key.GetValueKind(valueName);
            entry.Kind = kind.ToString();

            switch (kind)
            {
                case RegistryValueKind.DWord:
                    entry.DwordValue = Convert.ToInt32(val);
                    break;
                case RegistryValueKind.QWord:
                    entry.QwordValue = Convert.ToInt64(val);
                    break;
                case RegistryValueKind.Binary:
                    entry.BinaryValue = val as byte[];
                    break;
                case RegistryValueKind.MultiString:
                    entry.MultiStringValue = val as string[];
                    break;
                default:
                    entry.StringValue = val.ToString();
                    break;
            }

            return entry;
        }

        public static void Restore(RegistryBackupEntry entry)
        {
            var hive = ParseHive(entry.Hive);
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);

            if (!entry.Existed)
            {
                using var delKey = baseKey.OpenSubKey(entry.SubKey, writable: true);
                delKey?.DeleteValue(entry.ValueName, throwOnMissingValue: false);
                return;
            }

            using var key = baseKey.CreateSubKey(entry.SubKey, writable: true);
            if (key == null) return;

            var kind = Enum.TryParse<RegistryValueKind>(entry.Kind, out var k) ? k : RegistryValueKind.String;
            switch (kind)
            {
                case RegistryValueKind.DWord:
                    key.SetValue(entry.ValueName, entry.DwordValue ?? 0, RegistryValueKind.DWord);
                    break;
                case RegistryValueKind.QWord:
                    key.SetValue(entry.ValueName, entry.QwordValue ?? 0L, RegistryValueKind.QWord);
                    break;
                case RegistryValueKind.Binary:
                    key.SetValue(entry.ValueName, entry.BinaryValue ?? Array.Empty<byte>(), RegistryValueKind.Binary);
                    break;
                case RegistryValueKind.MultiString:
                    key.SetValue(entry.ValueName, entry.MultiStringValue ?? Array.Empty<string>(), RegistryValueKind.MultiString);
                    break;
                default:
                    key.SetValue(entry.ValueName, entry.StringValue ?? string.Empty, kind);
                    break;
            }
        }

        public static void SetDword(RegistryHive hive, string subKey, string valueName, int value)
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.CreateSubKey(subKey, writable: true);
            key?.SetValue(valueName, value, RegistryValueKind.DWord);
        }

        public static void SetString(RegistryHive hive, string subKey, string valueName, string value)
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.CreateSubKey(subKey, writable: true);
            key?.SetValue(valueName, value, RegistryValueKind.String);
        }

        public static int? ReadDword(RegistryHive hive, string subKey, string valueName)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(subKey, writable: false);
                var val = key?.GetValue(valueName);
                return val == null ? null : Convert.ToInt32(val);
            }
            catch
            {
                return null;
            }
        }

        public static string? ReadString(RegistryHive hive, string subKey, string valueName)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(subKey, writable: false);
                return key?.GetValue(valueName)?.ToString();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Safely parses semicolon-delimited DirectXUserGlobalSettings key=value pairs
        /// and updates only one target key without wiping unrelated settings like VRROptimizeEnable.
        /// </summary>
        public static string UpsertSemicolonSetting(string? existing, string targetKey, string targetValue)
        {
            var pairs = new List<string>();
            bool updated = false;

            if (!string.IsNullOrWhiteSpace(existing))
            {
                foreach (var raw in existing!.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var part = raw.Trim();
                    if (part.Length == 0) continue;
                    var eq = part.IndexOf('=');
                    if (eq > 0)
                    {
                        var k = part.Substring(0, eq).Trim();
                        if (string.Equals(k, targetKey, StringComparison.OrdinalIgnoreCase))
                        {
                            pairs.Add(targetKey + "=" + targetValue);
                            updated = true;
                            continue;
                        }
                    }
                    pairs.Add(part);
                }
            }

            if (!updated)
            {
                pairs.Add(targetKey + "=" + targetValue);
            }

            return string.Join(";", pairs) + ";";
        }

        public static string? ReadSemicolonSetting(string? existing, string targetKey)
        {
            if (string.IsNullOrWhiteSpace(existing)) return null;
            foreach (var raw in existing!.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var part = raw.Trim();
                var eq = part.IndexOf('=');
                if (eq <= 0) continue;
                var k = part.Substring(0, eq).Trim();
                if (string.Equals(k, targetKey, StringComparison.OrdinalIgnoreCase))
                {
                    return part.Substring(eq + 1).Trim();
                }
            }
            return null;
        }
    }
}
