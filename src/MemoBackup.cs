using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace EdgeMemo
{
    internal static class MemoBackup
    {
        private const string StampFormat = "yyyyMMdd-HHmmss";
        private const int StampLength = 15;
        private const int SuffixLength = 8;

        private sealed class Snapshot
        {
            internal string Path;
            internal DateTime Time;
        }

        internal static string Run(MemoDocument document, DateTime now, bool force)
        {
            MemoBackupOptions options = document.Options.Backup;
            if (string.IsNullOrWhiteSpace(options.Folder))
                throw new IOException("请先选择备份文件夹。");
            Guid id;
            if (!Guid.TryParseExact(document.BackupId, "N", out id))
                throw new IOException("无法识别当前便笺库。");

            string folder = Path.GetFullPath(options.Folder);
            Directory.CreateDirectory(folder);
            string prefix = "EdgeMemo-" + id.ToString("N").Substring(0, 12) + "-";
            var snapshots = new List<Snapshot>();
            Snapshot latest = null;
            foreach (string path in Directory.EnumerateFiles(folder, prefix + "*.json"))
            {
                Snapshot snapshot = ReadName(path, prefix);
                if (snapshot == null)
                    continue;
                snapshots.Add(snapshot);
                if (snapshot.Time <= now && (latest == null || snapshot.Time > latest.Time))
                    latest = snapshot;
            }

            if (force || latest == null || now - latest.Time >= TimeSpan.FromDays(1))
            {
                string stamp = now.ToString(StampFormat, CultureInfo.InvariantCulture);
                string suffix = Guid.NewGuid().ToString("N").Substring(0, SuffixLength);
                string path = Path.Combine(folder, prefix + stamp + "-" + suffix + ".json");
                MemoStorage.WriteBackup(path, document, now);
                latest = new Snapshot { Path = path, Time = now };
            }

            bool cleanupFailed = false;
            DateTime cutoff = now.AddDays(-options.RetentionDays);
            foreach (Snapshot snapshot in snapshots)
            {
                if (snapshot == latest || snapshot.Time >= cutoff)
                    continue;
                try { File.Delete(snapshot.Path); }
                catch (IOException) { cleanupFailed = true; }
                catch (UnauthorizedAccessException) { cleanupFailed = true; }
                catch (System.Security.SecurityException) { cleanupFailed = true; }
            }
            return latest.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm") +
                (cleanupFailed ? " 已备份，部分过期备份未能清理。" : " 已备份");
        }

        private static Snapshot ReadName(string path, string prefix)
        {
            if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
                return null;
            string name = Path.GetFileNameWithoutExtension(path);
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                name.Length != prefix.Length + StampLength + 1 + SuffixLength || name[prefix.Length + StampLength] != '-')
                return null;
            uint suffix;
            if (!uint.TryParse(name.Substring(prefix.Length + StampLength + 1), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out suffix))
                return null;
            DateTime time;
            if (!DateTime.TryParseExact(name.Substring(prefix.Length, StampLength), StampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time))
                return null;
            return new Snapshot { Path = path, Time = time };
        }
    }
}
