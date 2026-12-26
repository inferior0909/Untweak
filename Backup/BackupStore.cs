using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using Untweak.Models;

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

            if (loaded?.Records != null) return loaded;
            if (!File.Exists(path)) return new BackupSnapshot();
            throw new IOException(
                $"备份文件读不出来，为保护原始设置已停止，没有改动 / Backup file cannot be read; stopped to protect the original settings: {path}", cause);
        }

        public static void Save(BackupSnapshot snapshot, string? filePath = null)
        {
            var path = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath!;
            JsonFile.SaveAtomic(path, snapshot);
        }

        /// <summary>
        /// Saves the original state ONLY if no record exists for this tweak yet.
        /// Never overwrites the very first pre-Untweak baseline.
        /// </summary>
        public static bool EnsureSaved(string tweakId, Func<TweakBackupRecord> captureOriginal, string? filePath = null)
        {
            var snapshot = LoadStrict(filePath);
            if (snapshot.Records.ContainsKey(tweakId))
            {
                return false;
            }

            var record = captureOriginal();
            record.TweakId = tweakId;
            record.SavedAtUtc = DateTime.UtcNow.ToString("o");
            snapshot.Records[tweakId] = record;
            Save(snapshot, filePath);
            return true;
        }

        public static TweakBackupRecord? GetRecord(string tweakId, string? filePath = null)
        {
            var snapshot = LoadStrict(filePath);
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

        public static string ToSingleLineString<T>(T obj)
        {
            var serializer = new DataContractJsonSerializer(typeof(T), Settings);
            using var ms = new MemoryStream();
            serializer.WriteObject(ms, obj);
            return Utf8NoBom.GetString(ms.ToArray());
        }

        public static T? FromString<T>(string json) where T : class => FromBytes<T>(Utf8NoBom.GetBytes(json));

        private static T? FromBytes<T>(byte[] json) where T : class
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
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using var ms = new MemoryStream();
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, ownsStream: false, indent: true, indentChars: "  "))
                new DataContractJsonSerializer(typeof(T), Settings).WriteObject(writer, obj);

            // Atomic replace so a sudden crash never leaves a half-written file.
            var tmpPath = path + ".tmp";
            File.WriteAllBytes(tmpPath, ms.ToArray());
            if (File.Exists(path))
                File.Replace(tmpPath, path, null);
            else
                File.Move(tmpPath, path);
        }
    }
}
