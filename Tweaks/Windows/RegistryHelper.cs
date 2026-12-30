using System;
using System.Linq;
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
            if (val == null)
            {
                // GetValue also returns null for some existing, unreadable registry types.
                if (Array.Exists(key.GetValueNames(), n => string.Equals(n, valueName, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"无法读取注册表原值 / Cannot read registry value: {valueName}");
                return entry;
            }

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
                case RegistryValueKind.String:
                case RegistryValueKind.ExpandString:
                    entry.StringValue = val as string;
                    break;
            }

            if (!IsComplete(entry))
                throw new InvalidOperationException($"无法完整备份注册表原值 / Cannot back up registry value: {valueName} ({kind})");
            return entry;
        }

        internal static bool IsComplete(RegistryBackupEntry entry) =>
            entry != null && entry.Hive is "HKCU" or "HKLM" or "HKU" &&
            !string.IsNullOrEmpty(entry.SubKey) && !string.IsNullOrEmpty(entry.ValueName) &&
            (!entry.Existed || entry.Kind switch
            {
                "DWord" => entry.DwordValue.HasValue,
                "QWord" => entry.QwordValue.HasValue,
                "Binary" => entry.BinaryValue != null,
                "MultiString" => entry.MultiStringValue != null,
                "String" or "ExpandString" => entry.StringValue != null,
                _ => false
            });

        internal static int? ReadDwordStrict(Func<RegistryBackupEntry> capture)
        {
            var entry = capture();
            if (!entry.Existed) return null;
            if (entry.Kind != "DWord" || !entry.DwordValue.HasValue)
                throw new InvalidOperationException($"Expected DWORD: {entry.ValueName}");
            return entry.DwordValue;
        }

        internal static bool SameValue(RegistryBackupEntry expected, RegistryBackupEntry actual) =>
            expected.Existed == actual.Existed && (!expected.Existed || expected.Kind == actual.Kind && expected.Kind switch
            {
                "DWord" => expected.DwordValue == actual.DwordValue,
                "QWord" => expected.QwordValue == actual.QwordValue,
                "Binary" => expected.BinaryValue!.SequenceEqual(actual.BinaryValue!),
                "MultiString" => expected.MultiStringValue!.SequenceEqual(actual.MultiStringValue!),
                "String" or "ExpandString" => expected.StringValue == actual.StringValue,
                _ => false
            });

        public static void Restore(RegistryBackupEntry entry) => Restore(entry, null);

        internal static void Restore(RegistryBackupEntry entry, string? targetKey)
        {
            WriteOriginal(entry);
            var actual = Capture(ParseHive(entry.Hive), entry.SubKey, entry.ValueName);
            bool matches = targetKey == null ? SameValue(entry, actual) :
                (!actual.Existed || actual.Kind is "String" or "ExpandString") &&
                ReadSemicolonSetting(entry.StringValue, targetKey) == ReadSemicolonSetting(actual.StringValue, targetKey);
            if (!matches)
                throw new InvalidOperationException($"还原后校验失败 / Restore verification failed: {entry.ValueName}");
        }

        private static void WriteOriginal(RegistryBackupEntry entry)
        {
            if (!IsComplete(entry)) throw new InvalidOperationException("Incomplete registry backup.");
            var hive = ParseHive(entry.Hive);
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);

            if (!entry.Existed)
            {
                using var delKey = baseKey.OpenSubKey(entry.SubKey, writable: true);
                delKey?.DeleteValue(entry.ValueName, throwOnMissingValue: false);
                return;
            }

            using var key = baseKey.CreateSubKey(entry.SubKey, writable: true);
            object value = entry.Kind switch
            {
                "DWord" => entry.DwordValue!,
                "QWord" => entry.QwordValue!,
                "Binary" => entry.BinaryValue!,
                "MultiString" => entry.MultiStringValue!,
                _ => entry.StringValue!
            };
            key.SetValue(entry.ValueName, value, (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), entry.Kind));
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

        private static IEnumerable<(string Part, string? Value)> ParseSettings(string? existing, string targetKey)
        {
            if (string.IsNullOrWhiteSpace(existing)) yield break;
            foreach (var raw in existing!.Split(';'))
            {
                var part = raw.Trim();
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                bool match = eq > 0 && string.Equals(part.Substring(0, eq).Trim(), targetKey, StringComparison.OrdinalIgnoreCase);
                yield return (part, match ? part.Substring(eq + 1).Trim() : null);
            }
        }

        public static string UpsertSemicolonSetting(string? existing, string targetKey, string? targetValue)
        {
            var pairs = new List<string>();
            bool updated = false;
            foreach (var (part, value) in ParseSettings(existing, targetKey))
            {
                if (value == null) pairs.Add(part);
                else
                {
                    if (targetValue != null) pairs.Add(targetKey + "=" + targetValue);
                    updated = true;
                }
            }
            if (!updated && targetValue != null) pairs.Add(targetKey + "=" + targetValue);
            return pairs.Count == 0 ? string.Empty : string.Join(";", pairs) + ";";
        }

        public static string? ReadSemicolonSetting(string? existing, string targetKey) =>
            ParseSettings(existing, targetKey).FirstOrDefault(pair => pair.Value != null).Value;
    }
}
