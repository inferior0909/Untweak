using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using Untweak.Models;
using Untweak.Tweaks.Gpu;
using Untweak.Tweaks.Windows;

namespace Untweak.Backup
{
    public static class BackupStore
    {
        public static string DefaultDirectory =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Untweak");

        public static string DefaultFilePath =>
            Path.Combine(DefaultDirectory, "backup_snapshot.json");

        /// <summary>For display only: a file that cannot be read shows up as "no backups".</summary>
        public static BackupSnapshot Load(string? filePath = null)
        {
            try { return LoadStrict(filePath); }
            catch { return new BackupSnapshot(); }
        }

        /// <summary>
        /// For anything that restores or writes back: throws if the file exists but cannot be read,
        /// so already-changed values never replace the original ones.
        /// </summary>
        public static BackupSnapshot LoadStrict(string? filePath = null)
        {
            var path = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath!;
            BackupSnapshot? loaded = null;
            Exception? cause = null;
            try { loaded = JsonFile.Read<BackupSnapshot>(path); }
            catch (Exception ex) { cause = ex; }

            if (loaded?.Records != null && loaded.InitialRecords != null &&
                !loaded.Records.ContainsValue(null!) && !loaded.InitialRecords.ContainsValue(null!))
            {
                // Older builds only populated Records. Keep these values even after an individual undo.
                foreach (var pair in loaded.Records)
                    if (!loaded.InitialRecords.ContainsKey(pair.Key)) loaded.InitialRecords.Add(pair.Key, pair.Value);
                // Missing collections in older files mean no values of that type, just like empty lists today.
                foreach (var pair in loaded.InitialRecords.Concat(loaded.Records))
                {
                    var record = pair.Value;
                    record.TweakId = pair.Key;
                    record.RegistryEntries ??= new List<RegistryBackupEntry>();
                    record.Services ??= new List<ServiceBackupEntry>();
                    record.NvSettings ??= new List<NvDrsBackupEntry>();
                    record.AmdGroups ??= new List<AmdAdlxGroupBackup>();
                    if (record.RegistryEntries.Contains(null!) || record.Services.Contains(null!) ||
                        record.NvSettings.Contains(null!) || record.AmdGroups.Contains(null!) || record.AmdDisplays?.Contains(null!) == true)
                        throw new IOException($"备份中存在空记录 / Empty backup entry: {pair.Key}");
                    if (pair.Key == GpuTweaks.IdAmdCleanup)
                    {
                        // RSR and AFMF are driver-wide, so GPUs added later may have saved values we already changed.
                        var globals = AmdAdlx.CleanupGlobals(record.AmdGroups);
                        foreach (var group in record.AmdGroups)
                        {
                            if (group.RsrSupported) group.RsrEnabled = globals.Rsr!.Value;
                            if (group.AfmfSupported) group.AfmfEnabled = globals.Afmf!.Value;
                        }
                    }
                }
                return loaded;
            }
            if (!File.Exists(path)) return new BackupSnapshot();
            throw new IOException(
                $"备份文件读不出来，为保护原始设置已停止，没有改动 / Backup file cannot be read; stopped to protect the original settings: {path}", cause);
        }

        public static void Save(BackupSnapshot snapshot, string? filePath = null)
        {
            var path = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath!;
            JsonFile.SaveAtomic(path, snapshot);
        }

        private static IEnumerable<TweakBackupRecord> CaptureSettings(SystemProfile profile, List<string> ids, List<TweakOperationLog> errors)
        {
            using var drs = ids.Any(GpuTweaks.IsNvidiaId) ? NvidiaDrs.Open() : null;
            using var adlx = ids.Any(GpuTweaks.IsAmdId) ? AmdAdlx.Open() : null;
            foreach (var id in ids)
            {
                TweakBackupRecord record;
                try
                {
                    record = WindowsTweaks.IsWindowsTweakId(id)
                        ? WindowsTweaks.Capture(id, profile)
                        : GpuTweaks.Capture(id, drs, adlx);
                    RequireOriginal(id, record);
                }
                catch (Exception ex)
                {
                    errors.Add(TweakOperationLog.Fail(id, ex.Message));
                    continue;
                }
                record.TweakId = id;
                yield return record;
            }
        }

        internal static List<string> SaveInitial(SystemProfile profile, IEnumerable<TweakDescriptor> items, string? filePath = null)
        {
            var snapshot = LoadStrict(filePath);
            var missing = items.Where(t => !t.IsLocked &&
                (GpuTweaks.IsAmdId(t.Id) || !snapshot.InitialRecords.TryGetValue(t.Id, out var original) ||
                 WindowsTweaks.NeedsMoreValues(t.Id, original, profile))).Select(t => t.Id).ToList();
            var errors = new List<TweakOperationLog>();
            bool changed = false;
            foreach (var record in CaptureSettings(profile, missing, errors))
            {
                record.SavedAtUtc = DateTime.UtcNow.ToString("o");
                changed |= UpdateInitial(snapshot, record);
            }
            if (changed) Save(snapshot, filePath);
            return errors.Select(e => e.TweakId + ": " + e.Message).ToList();
        }

        private static bool UpdateInitial(BackupSnapshot snapshot, TweakBackupRecord current)
        {
            string id = current.TweakId;
            if (!snapshot.InitialRecords.TryGetValue(id, out var original))
            {
                snapshot.InitialRecords.Add(id, current);
                return true;
            }
            // An earlier undo may already contain the pre-change value of a newly supported field.
            bool changed = snapshot.Records.TryGetValue(id, out var undo) && AddMissingValues(original, undo);
            return AddMissingValues(original, current) || changed;
        }

        private static bool AddMissingValues(TweakBackupRecord saved, TweakBackupRecord current)
        {
            if (saved == current) return false;
            if (GpuTweaks.IsAmdId(current.TweakId))
                return GpuTweaks.AddMissingDevices(saved, current);
            if (current.TweakId == WindowsTweaks.IdPowerMode && saved.Power is { BatteryOverlayGuid: null } &&
                current.Power?.BatteryOverlayGuid is Guid battery)
            {
                saved.Power.BatteryOverlayGuid = battery;
                return true;
            }
            // Only extend a known original mode. Neither undo nor live values can establish it later.
            if (current.TweakId == WindowsTweaks.IdDeliveryOpt &&
                (!WindowsTweaks.HasOriginal(current.TweakId, saved) ||
                 WindowsTweaks.DeliveryMode(saved) is not int mode || mode != WindowsTweaks.DeliveryMode(current)))
                return false;
            bool changed = false;
            if (!saved.DeliveryOptMode.HasValue && current.DeliveryOptMode.HasValue)
            {
                saved.DeliveryOptMode = current.DeliveryOptMode;
                changed = true;
            }
            foreach (var value in current.RegistryEntries)
            {
                if (saved.RegistryEntries.Exists(r => r.IsAt(value.Hive, value.SubKey, value.ValueName))) continue;
                saved.RegistryEntries.Add(value);
                changed = true;
            }
            return changed;
        }

        // Compare raw values, including unrelated fields sharing the same registry value.
        internal static RestoreAllPreview PreviewRestoreAll(BackupSnapshot snapshot, SystemProfile profile)
        {
            // After switching to another brand of card, the old card's backups are kept but cannot be restored.
            bool Restorable(string id) => profile.GpuVendor == GpuVendor.Unknown ||
                !(GpuTweaks.IsNvidiaId(id) && profile.GpuVendor != GpuVendor.Nvidia ||
                  GpuTweaks.IsAmdId(id) && profile.GpuVendor != GpuVendor.Amd);
            var preview = new RestoreAllPreview();
            preview.ToolChangedIds.AddRange(snapshot.Records.Keys.Where(Restorable));
            var others = snapshot.InitialRecords.Keys.Where(Restorable).Except(preview.ToolChangedIds).ToList();
            foreach (var current in CaptureSettings(profile, others, preview.ReadErrors))
            {
                var original = snapshot.InitialRecords[current.TweakId];
                current.SavedAtUtc = original.SavedAtUtc;
                if (current.Power != null && original.Power?.BatteryOverlayGuid == null)
                    current.Power.BatteryOverlayGuid = null;
                if (current.TweakId == WindowsTweaks.IdWsearch && original.Services.Count == 1 &&
                    original.Services[0] is { } service)
                {
                    // Older snapshots cannot tell us whether the service was running.
                    if (!service.WasRunning.HasValue) current.Services[0].WasRunning = null;
                    if (!service.DelayedAutoStart.HasValue || service.StartType != 2)
                        current.Services[0].DelayedAutoStart = service.DelayedAutoStart;
                }
                // A normal account can read this item's mode but not its registry values.
                bool same = GpuTweaks.IsAmdId(current.TweakId)
                    ? GpuTweaks.AmdValues(current.TweakId, current).SequenceEqual(GpuTweaks.AmdValues(current.TweakId, original))
                    : current.DeliveryOptMode.HasValue && current.RegistryEntries.Count == 0
                    ? current.DeliveryOptMode == original.DeliveryOptMode
                    : Comparable(current) == Comparable(original);
                if (!same) preview.ExternalChangedIds.Add(current.TweakId);
            }
            return preview;
        }

        internal static List<string> RestoreAllIds(BackupSnapshot snapshot, SystemProfile profile, List<TweakOperationLog> errors)
        {
            var preview = PreviewRestoreAll(snapshot, profile);
            errors.AddRange(preview.ReadErrors);
            var ids = preview.ToolChangedIds.Concat(preview.ExternalChangedIds);
            // Legacy Anti-Lag may need to re-enable Boost after Cleanup is restored.
            return ids.OrderByDescending(id => id == GpuTweaks.IdAmdCleanup).ToList();
        }

        private static string Comparable(TweakBackupRecord record)
        {
            // Values added by an upgrade may be in a different order.
            record.RegistryEntries.Sort((a, b) => string.CompareOrdinal(a.SubKey + "\\" + a.ValueName, b.SubKey + "\\" + b.ValueName));
            return JsonFile.ToSingleLineString(record);
        }

        private static void RequireOriginal(string id, TweakBackupRecord record)
        {
            if (WindowsTweaks.IsWindowsTweakId(id) ? !WindowsTweaks.HasOriginal(id, record) : !GpuTweaks.HasOriginal(id, record))
                throw new IOException("备份不完整，已停止修改 / Incomplete backup. No changes made.");
        }

        /// <summary>
        /// Saves the original state before a change. Values already saved are never overwritten;
        /// values missing from an older backup are added. Returns true if this is the first record.
        /// </summary>
        public static bool EnsureSaved(string tweakId, Func<TweakBackupRecord> captureOriginal, string? filePath = null)
        {
            var snapshot = LoadStrict(filePath);
            bool exists = snapshot.Records.TryGetValue(tweakId, out var undo);
            if (exists) RequireOriginal(tweakId, undo!);
            var record = captureOriginal();
            RequireOriginal(tweakId, record);
            if (exists && !GpuTweaks.IsAmdId(tweakId) && tweakId is not (WindowsTweaks.IdPowerMode or WindowsTweaks.IdTipsAds or WindowsTweaks.IdGameDvr or WindowsTweaks.IdDeliveryOpt))
                return false;
            record.TweakId = tweakId;
            record.SavedAtUtc = DateTime.UtcNow.ToString("o");
            bool changed = UpdateInitial(snapshot, record);
            if (exists) changed |= AddMissingValues(undo!, record);
            else snapshot.Records.Add(tweakId, record);
            if (!exists || changed) Save(snapshot, filePath);
            return !exists;
        }

        public static TweakBackupRecord? GetRecord(string tweakId, string? filePath = null, bool restoreAll = false)
        {
            var snapshot = LoadStrict(filePath);
            if (restoreAll && snapshot.InitialRecords.TryGetValue(tweakId, out var original)) return original;
            return snapshot.Records.TryGetValue(tweakId, out var rec) ? rec : null;
        }

        public static void RemoveRecord(string tweakId, string? filePath = null)
        {
            var snapshot = LoadStrict(filePath);
            if (snapshot.Records.Remove(tweakId))
            {
                Save(snapshot, filePath);
            }
        }

        public static int Count(string? filePath = null) => Load(filePath).Records.Count;
    }

    internal static class JsonFile
    {
        public static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly DataContractJsonSerializerSettings Settings =
            new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true };

        public static string ToSingleLineString<T>(T obj) => Utf8NoBom.GetString(ToBytes(obj));

        internal static byte[] ToBytes<T>(T obj)
        {
            var serializer = new DataContractJsonSerializer(typeof(T), Settings);
            using var ms = new MemoryStream();
            serializer.WriteObject(ms, obj);
            return ms.ToArray();
        }

        public static T? FromString<T>(string json) where T : class => FromBytes<T>(Utf8NoBom.GetBytes(json));

        internal static T? FromBytes<T>(byte[] json) where T : class
        {
            using var ms = new MemoryStream(json);
            return new DataContractJsonSerializer(typeof(T), Settings).ReadObject(ms) as T;
        }

        public static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        public static T? Read<T>(string path) where T : class
        {
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            return bytes.Length == 0 ? null : FromBytes<T>(bytes);
        }

        public static T LoadOrNew<T>(string path) where T : class, new()
        {
            try
            {
                return Read<T>(path) ?? new T();
            }
            catch
            {
                return new T();
            }
        }

        public static void SaveAtomic<T>(string path, T obj)
        {
            using var ms = new MemoryStream();
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, ownsStream: false, indent: true, indentChars: "  "))
                new DataContractJsonSerializer(typeof(T), Settings).WriteObject(writer, obj);

            SaveStreamAtomic(path, ms);
        }

        internal static void SaveBytesAtomic(string path, byte[] data)
        {
            using var ms = new MemoryStream(data);
            SaveStreamAtomic(path, ms);
        }

        private static void SaveStreamAtomic(string path, MemoryStream ms)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            // Atomic replace so a sudden crash never leaves a half-written file.
            var tmpPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var tmp = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ms.WriteTo(tmp);
                    tmp.Flush(flushToDisk: true); // Otherwise a power cut can leave an empty file behind the new name
                }
                if (File.Exists(path))
                    File.Replace(tmpPath, path, null);
                else
                    File.Move(tmpPath, path);
            }
            finally { TryDelete(tmpPath); }
        }
    }
}
