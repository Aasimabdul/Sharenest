using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Android.App;
using Android.Content;

namespace ShareNest
{
    internal sealed class TransferHistoryEntry
    {
        public string Id { get; set; }
        public string Protocol { get; set; }
        public string RelativePath { get; set; }
        public string FileName { get; set; }
        public long BytesTransferred { get; set; }
        public long TotalBytes { get; set; }
        public long DurationMs { get; set; }
        public string Status { get; set; }
        public string Detail { get; set; }
        public DateTimeOffset StartedUtc { get; set; }
        public double BytesPerSecond { get; set; }
        public int ProgressPercent => TotalBytes <= 0 ? 0 : (int)Math.Min(100, BytesTransferred * 100.0 / TotalBytes);
    }

    internal static class TransferHistory
    {
        private const string PreferencesName = "sharenest_transfer_history";
        private const string HistoryKey = "recent_entries";
        private const int MaxEntries = 50;
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, TransferHistoryEntry> Active = new Dictionary<string, TransferHistoryEntry>();

        public static string Begin(string protocol, string relativePath, long totalBytes)
        {
            string normalized = (relativePath ?? string.Empty).Replace(Path.DirectorySeparatorChar, '/');
            var entry = new TransferHistoryEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                Protocol = protocol ?? "Unknown",
                RelativePath = normalized,
                FileName = Path.GetFileName(normalized.Replace('/', Path.DirectorySeparatorChar)),
                BytesTransferred = 0,
                TotalBytes = Math.Max(0, totalBytes),
                Status = "In progress",
                StartedUtc = DateTimeOffset.UtcNow
            };
            lock (Gate) Active[entry.Id] = entry;
            return entry.Id;
        }

        public static void UpdateProgress(string id, long bytes, long totalBytes)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (Gate)
            {
                if (!Active.TryGetValue(id, out var entry)) return;
                entry.BytesTransferred = Math.Max(0, bytes);
                if (totalBytes >= 0) entry.TotalBytes = totalBytes;
                long elapsed = Math.Max(1, (long)(DateTimeOffset.UtcNow - entry.StartedUtc).TotalMilliseconds);
                entry.BytesPerSecond = entry.BytesTransferred * 1000.0 / elapsed;
            }
        }

        public static void Finish(string id, string status, long bytes, long durationMs, string detail = null)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (Gate)
            {
                if (!Active.TryGetValue(id, out var entry)) return;
                Active.Remove(id);
                entry.BytesTransferred = Math.Max(0, bytes);
                entry.DurationMs = Math.Max(0, durationMs);
                entry.Status = string.IsNullOrWhiteSpace(status) ? "Completed" : status;
                entry.Detail = SafeDetail(detail);
                if (entry.DurationMs > 0) entry.BytesPerSecond = entry.BytesTransferred * 1000.0 / entry.DurationMs;
                PersistCompletedUnsafe(entry);
            }
        }

        public static void RecordCompleted(string protocol, string relativePath, long bytes, long durationMs)
        {
            string normalized = (relativePath ?? string.Empty).Replace(Path.DirectorySeparatorChar, '/');
            var entry = new TransferHistoryEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                Protocol = protocol ?? "Unknown",
                RelativePath = normalized,
                FileName = Path.GetFileName(normalized.Replace('/', Path.DirectorySeparatorChar)),
                BytesTransferred = Math.Max(0, bytes),
                TotalBytes = Math.Max(0, bytes),
                DurationMs = Math.Max(0, durationMs),
                Status = "Completed",
                StartedUtc = DateTimeOffset.UtcNow.AddMilliseconds(-Math.Max(0, durationMs)),
                BytesPerSecond = durationMs > 0 ? Math.Max(0, bytes) * 1000.0 / durationMs : 0
            };
            lock (Gate) PersistCompletedUnsafe(entry);
        }

        public static List<TransferHistoryEntry> GetRecent(int maximum)
        {
            lock (Gate)
            {
                var all = ReadPersistedUnsafe();
                foreach (var entry in Active.Values)
                {
                    long elapsed = Math.Max(1, (long)(DateTimeOffset.UtcNow - entry.StartedUtc).TotalMilliseconds);
                    var copy = Copy(entry);
                    copy.DurationMs = elapsed;
                    copy.BytesPerSecond = copy.BytesTransferred * 1000.0 / elapsed;
                    all.Add(copy);
                }
                return all.OrderByDescending(e => e.StartedUtc).Take(Math.Max(1, maximum)).ToList();
            }
        }

        public static void Clear()
        {
            lock (Gate)
            {
                try { Preferences.Edit().PutString(HistoryKey, "[]").Apply(); } catch { }
            }
        }

        private static void PersistCompletedUnsafe(TransferHistoryEntry entry)
        {
            var entries = ReadPersistedUnsafe();
            entries.Insert(0, Copy(entry));
            if (entries.Count > MaxEntries) entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
            try { Preferences.Edit().PutString(HistoryKey, JsonSerializer.Serialize(entries)).Apply(); } catch { }
        }

        private static List<TransferHistoryEntry> ReadPersistedUnsafe()
        {
            try
            {
                string json = Preferences.GetString(HistoryKey, "[]");
                return JsonSerializer.Deserialize<List<TransferHistoryEntry>>(json) ?? new List<TransferHistoryEntry>();
            }
            catch { return new List<TransferHistoryEntry>(); }
        }

        private static ISharedPreferences Preferences =>
            Application.Context.GetSharedPreferences(PreferencesName, FileCreationMode.Private);

        private static TransferHistoryEntry Copy(TransferHistoryEntry e) => new TransferHistoryEntry
        {
            Id = e.Id,
            Protocol = e.Protocol,
            RelativePath = e.RelativePath,
            FileName = e.FileName,
            BytesTransferred = e.BytesTransferred,
            TotalBytes = e.TotalBytes,
            DurationMs = e.DurationMs,
            Status = e.Status,
            Detail = e.Detail,
            StartedUtc = e.StartedUtc,
            BytesPerSecond = e.BytesPerSecond
        };

        private static string SafeDetail(string detail)
        {
            if (string.IsNullOrWhiteSpace(detail)) return null;
            string value = detail.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return value.Length > 140 ? value.Substring(0, 137) + "..." : value;
        }
    }
}
