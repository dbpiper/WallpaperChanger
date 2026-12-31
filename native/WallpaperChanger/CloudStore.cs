using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace WallpaperChanger
{
    internal static class CloudHash
    {
        public static string FileSha256(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read, 65536, FileOptions.SequentialScan))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                return Convert.ToHexString(hash).ToLowerInvariant();
            }
        }
    }

    internal sealed class HiddenRecord
    {
        public string Hash = "";
        public string Kind = "";
        public string WorkId = "";
        public string DisplayName = "";
        public string SourceName = "";
        public string LocalPath = "";
        public long HiddenTicks;

        public string Encode()
        {
            string[] f = new string[]
            {
                "1", Hash ?? "", Kind ?? "", WorkId ?? "", DisplayName ?? "",
                SourceName ?? "", LocalPath ?? "", HiddenTicks.ToString(CultureInfo.InvariantCulture)
            };
            for (int i = 0; i < f.Length; i++) f[i] = Uri.EscapeDataString(f[i]);
            return string.Join("|", f);
        }

        public static bool TryDecode(string raw, out HiddenRecord rec)
        {
            rec = null;
            if (string.IsNullOrEmpty(raw)) return false;
            string[] p = raw.Split('|');
            if (p.Length < 8) return false;
            try
            {
                string[] f = new string[p.Length];
                for (int i = 0; i < p.Length; i++) f[i] = Uri.UnescapeDataString(p[i]);
                if (f[0] != "1") return false;
                HiddenRecord r = new HiddenRecord();
                r.Hash = f[1].Trim().ToLowerInvariant();
                r.Kind = f[2].Trim().ToLowerInvariant();
                r.WorkId = f[3];
                r.DisplayName = f[4];
                r.SourceName = f[5];
                r.LocalPath = f[6];
                long ticks;
                if (!long.TryParse(f[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) ticks = 0;
                r.HiddenTicks = ticks;
                if (r.Hash.Length == 0 && r.WorkId.Length == 0 && r.LocalPath.Length == 0) return false;
                rec = r;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool Matches(string path, string sha256, string kind, string workId)
        {
            if (!string.IsNullOrEmpty(Hash) && !string.IsNullOrEmpty(sha256)
                && string.Equals(Hash, sha256, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(Kind) && !string.IsNullOrEmpty(WorkId)
                && string.Equals(Kind, kind, StringComparison.OrdinalIgnoreCase)
                && string.Equals(WorkId, workId, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(LocalPath) && !string.IsNullOrEmpty(path))
            {
                string a = LocalPath;
                string b = path;
                try { a = Path.GetFullPath(a); } catch { }
                try { b = Path.GetFullPath(b); } catch { }
                if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }

    internal static class CloudAtomic
    {
        public static bool WriteText(string path, string text)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                File.Move(tmp, path, true);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    // Global "do not show again" records. Stored separately from Config and
    // cache so cleanup, unsubscribe, config save and uninstall cache cleanup
    // cannot erase it.
    internal sealed class CloudHiddenStore
    {
        private readonly object sync = new object();
        private readonly string path;
        private readonly List<HiddenRecord> records = new List<HiddenRecord>();
        public event Action Changed;

        public CloudHiddenStore(string explicitPath = null)
        {
            path = explicitPath ?? CloudPaths.HiddenFile;
            Load();
        }

        public string FilePath { get { return path; } }

        private void Load()
        {
            lock (sync)
            {
                records.Clear();
                try
                {
                    if (!File.Exists(path)) return;
                    foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                        HiddenRecord r;
                        if (HiddenRecord.TryDecode(line, out r)) records.Add(r);
                    }
                }
                catch { }
            }
        }

        private bool SaveLocked()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# WallpaperChanger hidden wallpapers v1");
            foreach (HiddenRecord r in records) sb.AppendLine(r.Encode());
            bool ok = CloudAtomic.WriteText(path, sb.ToString());
            return ok;
        }

        public List<HiddenRecord> Snapshot()
        {
            lock (sync) { return new List<HiddenRecord>(records); }
        }

        public int Count
        {
            get { lock (sync) { return records.Count; } }
        }

        public bool IsHidden(string path, string sha256 = null, string kind = null, string workId = null)
        {
            lock (sync)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    if (records[i].Matches(path, sha256, kind, workId)) return true;
                }
                return false;
            }
        }

        public HiddenRecord AddLocal(string localPath, string sourceName)
        {
            if (string.IsNullOrEmpty(localPath)) return null;
            string full = localPath;
            try { full = Path.GetFullPath(localPath); } catch { }
            string hash = "";
            try { hash = CloudHash.FileSha256(full); } catch { }
            lock (sync)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    if (records[i].Matches(full, hash, "", "")) return records[i];
                }
                HiddenRecord r = new HiddenRecord();
                r.Hash = hash;
                r.LocalPath = full;
                r.DisplayName = Path.GetFileName(full);
                r.SourceName = sourceName ?? "";
                r.HiddenTicks = CloudClock.UtcNow.Ticks;
                records.Add(r);
                SaveLocked();
                return r;
            }
        }

        public HiddenRecord AddCloud(CloudCacheEntry entry)
        {
            if (entry == null) return null;
            string kindKey = entry.SourceKind ?? "";
            string displayName = string.IsNullOrEmpty(entry.Title) ? entry.WorkId : entry.Title;
            lock (sync)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    if (records[i].Matches("", entry.Sha256, kindKey, entry.WorkId)) return records[i];
                }
                HiddenRecord r = new HiddenRecord();
                r.Hash = entry.Sha256 ?? "";
                r.Kind = kindKey;
                r.WorkId = entry.WorkId ?? "";
                r.DisplayName = displayName ?? "";
                r.SourceName = CloudRules.KindName(entry.Kind);
                r.LocalPath = "";
                r.HiddenTicks = CloudClock.UtcNow.Ticks;
                records.Add(r);
                SaveLocked();
                return r;
            }
        }

        public bool Remove(HiddenRecord rec)
        {
            if (rec == null) return false;
            lock (sync)
            {
                int i = records.IndexOf(rec);
                if (i < 0)
                {
                    for (int k = 0; k < records.Count; k++)
                    {
                        if (records[k].Matches(rec.LocalPath, rec.Hash, rec.Kind, rec.WorkId))
                        {
                            i = k;
                            break;
                        }
                    }
                }
                if (i < 0) return false;
                records.RemoveAt(i);
                SaveLocked();
                return true;
            }
        }

        public bool RemoveLast()
        {
            lock (sync)
            {
                if (records.Count == 0) return false;
                records.RemoveAt(records.Count - 1);
                SaveLocked();
                return true;
            }
        }

        public void RestoreAll()
        {
            lock (sync)
            {
                if (records.Count == 0) return;
                records.Clear();
                SaveLocked();
            }
        }

        public void NotifyChanged() { Action h = Changed; if (h != null) try { h(); } catch { } }
    }

    internal sealed class CloudCacheEntry
    {
        public string SourceId = "";
        public string SourceKind = "";   // commons / wallhaven
        public string WorkId = "";
        public string Title = "";
        public string Author = "";
        public string LicenseName = "";
        public string LicenseUrl = "";
        public string PageUrl = "";
        public string DownloadUrl = "";
        public int Width;
        public int Height;
        public long Bytes;
        public string Sha256 = "";
        public string RelPath = "";
        public long PublishedTicks;
        public long DownloadedTicks;
        public long LastUsedTicks;
        public CloudCacheState State = CloudCacheState.Fresh;
        public long PinnedUntilTicks;
        public bool Retired;
        // 64-bit luminance difference hash (0 = unknown/legacy entry).
        public ulong VisualHash;

        public CloudKind Kind
        {
            get
            {
                CloudKind k;
                CloudSourceConfig.TryParseKind(SourceKind, out k);
                return k;
            }
        }

        public bool IsPinned(long nowTicks)
        {
            return PinnedUntilTicks > nowTicks;
        }

        public string FullPath(string cacheRoot)
        {
            return Path.Combine(cacheRoot, RelPath.Replace('/', Path.DirectorySeparatorChar));
        }

        public string Encode()
        {
            string[] f = new string[]
            {
                "1", SourceId ?? "", SourceKind ?? "", WorkId ?? "", Title ?? "", Author ?? "",
                LicenseName ?? "", LicenseUrl ?? "", PageUrl ?? "", DownloadUrl ?? "",
                Width.ToString(CultureInfo.InvariantCulture),
                Height.ToString(CultureInfo.InvariantCulture),
                Bytes.ToString(CultureInfo.InvariantCulture),
                Sha256 ?? "", RelPath ?? "",
                PublishedTicks.ToString(CultureInfo.InvariantCulture),
                DownloadedTicks.ToString(CultureInfo.InvariantCulture),
                LastUsedTicks.ToString(CultureInfo.InvariantCulture),
                State == CloudCacheState.Consumed ? "consumed" : "fresh",
                PinnedUntilTicks.ToString(CultureInfo.InvariantCulture),
                Retired ? "1" : "0",
                VisualHash.ToString("x16", CultureInfo.InvariantCulture)
            };
            for (int i = 0; i < f.Length; i++) f[i] = Uri.EscapeDataString(f[i]);
            return string.Join("|", f);
        }

        public static bool TryDecode(string raw, out CloudCacheEntry e)
        {
            e = null;
            if (string.IsNullOrEmpty(raw)) return false;
            string[] p = raw.Split('|');
            if (p.Length < 20) return false;
            try
            {
                string[] f = new string[p.Length];
                for (int i = 0; i < p.Length; i++) f[i] = Uri.UnescapeDataString(p[i]);
                if (f[0] != "1") return false;
                CloudCacheEntry x = new CloudCacheEntry();
                x.SourceId = f[1];
                x.SourceKind = f[2];
                x.WorkId = f[3];
                x.Title = f[4];
                x.Author = f[5];
                x.LicenseName = f[6];
                x.LicenseUrl = f[7];
                x.PageUrl = f[8];
                x.DownloadUrl = f[9];
                x.Width = ParseInt(f[10]);
                x.Height = ParseInt(f[11]);
                x.Bytes = ParseLong(f[12]);
                x.Sha256 = f[13];
                x.RelPath = f[14];
                x.PublishedTicks = ParseLong(f[15]);
                x.DownloadedTicks = ParseLong(f[16]);
                x.LastUsedTicks = ParseLong(f[17]);
                x.State = f[18] == "consumed" ? CloudCacheState.Consumed : CloudCacheState.Fresh;
                x.PinnedUntilTicks = ParseLong(f[19]);
                x.Retired = p.Length > 20 && f[20] == "1";
                ulong vh;
                if (p.Length > 21 && ulong.TryParse(f[21], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vh))
                    x.VisualHash = vh;
                if (x.SourceId.Length == 0 || x.RelPath.Length == 0) return false;
                e = x;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static int ParseInt(string s)
        {
            int n;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        private static long ParseLong(string s)
        {
            long n;
            return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }
    }

    internal sealed class CloudCacheStats
    {
        public long UsedBytes;
        public long ReservedBytes;
        public long MaxBytes;
        public int FreshCount;
        public int EntryCount;
        public int ConsumedCount;
    }

    // On-disk cloud cache. All mutation is serialized under one lock; service
    // worker is single-threaded by contract, UI/historical readers take copies.
    internal sealed class CloudCache
    {
        private readonly object sync = new object();
        private readonly string root;
        private readonly List<CloudCacheEntry> entries = new List<CloudCacheEntry>();
        private readonly Dictionary<long, long> reservations = new Dictionary<long, long>();
        private readonly HashSet<string> skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> currentPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private long nextReservation = 1;
        private long reservedBytes;

        public Func<IEnumerable<string>> RecentPathsProvider;
        public event Action<CloudCacheEntry> EntryEvicted;

        public CloudCache(string explicitRoot = null)
        {
            root = explicitRoot ?? CloudPaths.CacheRoot;
            LoadLocked();
        }

        public string Root { get { return root; } }
        public long MaxBytes
        {
            get
            {
                long? over = TestHooks.CloudMaxCacheBytesOverride;
                return over.HasValue && over.Value > 0 ? over.Value : CloudRules.CacheLimitBytes;
            }
        }

        private string IndexPath { get { return Path.Combine(root, "index.tsv"); } }
        private string SkippedPath { get { return Path.Combine(root, "skipped.tsv"); } }

        private void LoadLocked()
        {
            entries.Clear();
            skipped.Clear();
            try
            {
                if (File.Exists(SkippedPath))
                {
                    foreach (string line in File.ReadAllLines(SkippedPath, Encoding.UTF8))
                    {
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                        string[] p = line.Split('|');
                        if (p.Length < 2) continue;
                        try { skipped.Add(Uri.UnescapeDataString(p[0]) + "|" + Uri.UnescapeDataString(p[1])); }
                        catch { }
                    }
                }
            }
            catch { }
            try
            {
                if (!File.Exists(IndexPath)) return;
                foreach (string line in File.ReadAllLines(IndexPath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                    CloudCacheEntry e;
                    if (!CloudCacheEntry.TryDecode(line, out e)) continue;
                    string full = e.FullPath(root);
                    if (!File.Exists(full)) continue;
                    entries.Add(e);
                }
            }
            catch { }
        }

        private bool SaveIndexLocked()
        {
            try
            {
                Directory.CreateDirectory(root);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# WallpaperChanger cloud cache index v1");
                foreach (CloudCacheEntry e in entries) sb.AppendLine(e.Encode());
                return CloudAtomic.WriteText(IndexPath, sb.ToString());
            }
            catch { return false; }
        }

        private bool SaveSkippedLocked()
        {
            try
            {
                Directory.CreateDirectory(root);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# WallpaperChanger skipped cloud works v1");
                foreach (string k in skipped)
                {
                    int bar = k.IndexOf('|');
                    if (bar <= 0) continue;
                    sb.AppendLine(Uri.EscapeDataString(k.Substring(0, bar)) + "|"
                        + Uri.EscapeDataString(k.Substring(bar + 1)));
                }
                return CloudAtomic.WriteText(SkippedPath, sb.ToString());
            }
            catch { return false; }
        }

        private static string Norm(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            try { return Path.GetFullPath(p); } catch { return p; }
        }

        public long CompletedBytes
        {
            get
            {
                lock (sync)
                {
                    long n = 0;
                    foreach (CloudCacheEntry e in entries) n += e.Bytes;
                    return n;
                }
            }
        }

        public long ReservedBytes { get { lock (sync) { return reservedBytes; } } }

        public CloudCacheStats Stats()
        {
            lock (sync)
            {
                CloudCacheStats st = new CloudCacheStats();
                st.MaxBytes = MaxBytes;
                st.ReservedBytes = reservedBytes;
                st.EntryCount = entries.Count;
                foreach (CloudCacheEntry e in entries)
                {
                    st.UsedBytes += e.Bytes;
                    if (e.Retired) continue;
                    if (e.State == CloudCacheState.Fresh) st.FreshCount++;
                    else st.ConsumedCount++;
                }
                return st;
            }
        }

        public List<CloudCacheEntry> Snapshot()
        {
            lock (sync)
            {
                List<CloudCacheEntry> copy = new List<CloudCacheEntry>(entries.Count);
                foreach (CloudCacheEntry e in entries)
                {
                    // Entries are treated as immutable except state/usage which
                    // are only changed under this lock; copying is enough for
                    // display/reader snapshots.
                    copy.Add(e);
                }
                return copy;
            }
        }

        public CloudCacheEntry FindByPath(string path)
        {
            string full = Norm(path);
            if (full.Length == 0) return null;
            lock (sync)
            {
                foreach (CloudCacheEntry e in entries)
                {
                    if (string.Equals(Norm(e.FullPath(root)), full, StringComparison.OrdinalIgnoreCase)) return e;
                }
                return null;
            }
        }

        public CloudCacheEntry FindByRel(string rel)
        {
            if (string.IsNullOrEmpty(rel)) return null;
            lock (sync)
            {
                foreach (CloudCacheEntry e in entries)
                {
                    if (string.Equals(e.RelPath, rel, StringComparison.OrdinalIgnoreCase)) return e;
                }
                return null;
            }
        }

        public CloudCacheEntry FindByWork(string sourceId, string workId)
        {
            lock (sync)
            {
                foreach (CloudCacheEntry e in entries)
                {
                    if (string.Equals(e.SourceId, sourceId, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(e.WorkId, workId, StringComparison.OrdinalIgnoreCase)) return e;
                }
                return null;
            }
        }

        public bool HasWorkOrSkipped(string sourceId, string workId)
        {
            lock (sync)
            {
                if (skipped.Contains(sourceId + "|" + workId)) return true;
                foreach (CloudCacheEntry e in entries)
                {
                    if (string.Equals(e.SourceId, sourceId, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(e.WorkId, workId, StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            }
        }

        public void MarkSkipped(string sourceId, string workId, string reason)
        {
            lock (sync)
            {
                if (skipped.Add(sourceId + "|" + workId)) SaveSkippedLocked();
            }
        }

        public void SetCurrent(IEnumerable<string> paths)
        {
            lock (sync)
            {
                currentPaths.Clear();
                if (paths == null) return;
                foreach (string p in paths)
                {
                    string n = Norm(p);
                    if (n.Length > 0) currentPaths.Add(n);
                }
            }
        }

        public void AddCurrent(string path)
        {
            string n = Norm(path);
            if (n.Length == 0) return;
            lock (sync) { currentPaths.Add(n); }
        }

        public void RemoveCurrent(string path)
        {
            string n = Norm(path);
            if (n.Length == 0) return;
            lock (sync) { currentPaths.Remove(n); }
        }

        private bool IsCurrentLocked(CloudCacheEntry e)
        {
            return currentPaths.Contains(Norm(e.FullPath(root)));
        }

        private bool EvictOneLocked(out CloudCacheEntry evicted)
        {
            evicted = null;
            long now = CloudClock.UtcNow.Ticks;
            HashSet<string> recent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (RecentPathsProvider != null)
                {
                    IEnumerable<string> rp = RecentPathsProvider();
                    if (rp != null)
                    {
                        foreach (string p in rp)
                        {
                            string n = Norm(p);
                            if (n.Length > 0) recent.Add(n);
                        }
                    }
                }
            }
            catch { }

            CloudCacheEntry best = null;
            int bestGroup = int.MaxValue;
            foreach (CloudCacheEntry e in entries)
            {
                if (IsCurrentLocked(e)) continue;
                if (e.IsPinned(now)) continue;
                int group;
                if (e.State == CloudCacheState.Consumed)
                    group = recent.Contains(Norm(e.FullPath(root))) ? 1 : 0;
                else
                    group = 2;
                // Retired orphans are never part of rotation; drop them first.
                if (e.Retired) group = -1;
                if (best == null || group < bestGroup
                    || (group == bestGroup && (e.LastUsedTicks < best.LastUsedTicks
                        || (e.LastUsedTicks == best.LastUsedTicks && e.DownloadedTicks < best.DownloadedTicks))))
                {
                    best = e;
                    bestGroup = group;
                }
            }
            if (best == null) return false;
            try
            {
                string full = best.FullPath(root);
                if (File.Exists(full)) File.Delete(full);
            }
            catch
            {
                return false;
            }
            entries.Remove(best);
            SaveIndexLocked();
            evicted = best;
            return true;
        }

        public bool TryReserve(long bytes, out long reservationId)
        {
            reservationId = 0;
            if (bytes <= 0) bytes = 1;
            List<CloudCacheEntry> evicted = null;
            lock (sync)
            {
                while (CompletedBytesLocked() + reservedBytes + bytes > MaxBytes)
                {
                    CloudCacheEntry e;
                    if (!EvictOneLocked(out e)) return false;
                    if (evicted == null) evicted = new List<CloudCacheEntry>();
                    evicted.Add(e);
                }
                reservationId = nextReservation++;
                reservations[reservationId] = bytes;
                reservedBytes += bytes;
            }
            if (evicted != null)
            {
                foreach (CloudCacheEntry e in evicted) RaiseEvicted(e);
            }
            return true;
        }

        private long CompletedBytesLocked()
        {
            long n = 0;
            foreach (CloudCacheEntry e in entries) n += e.Bytes;
            return n;
        }

        public void ReleaseReservation(long reservationId)
        {
            if (reservationId == 0) return;
            lock (sync)
            {
                long b;
                if (reservations.TryGetValue(reservationId, out b))
                {
                    reservations.Remove(reservationId);
                    reservedBytes -= b;
                    if (reservedBytes < 0) reservedBytes = 0;
                }
            }
        }

        public static string SourceDirName(string sourceId)
        {
            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrEmpty(sourceId))
            {
                for (int i = 0; i < sourceId.Length && sb.Length < 40; i++)
                {
                    char c = sourceId[i];
                    if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
                }
            }
            return sb.Length == 0 ? "source" : sb.ToString();
        }

        // True when another cached picture (any source) has nearly the same
        // luminance structure, i.e. a recolor / re-upload of the same artwork.
        public bool HasSimilarVisual(ulong visualHash, int maxDistance)
        {
            if (visualHash == 0) return false;
            lock (sync)
            {
                foreach (CloudCacheEntry e in entries)
                {
                    ulong other = e.VisualHash;
                    if (other == 0) continue;
                    int dist = PopCount(other ^ visualHash);
                    if (dist <= maxDistance) return true;
                }
            }
            return false;
        }

        private static int PopCount(ulong v)
        {
            int n = 0;
            while (v != 0) { v &= (v - 1); n++; }
            return n;
        }

        public CloudCacheEntry CompleteDownload(string sourceId, CloudKind kind, CloudCandidate c,
            CloudDownloadResult dl, string partPath, ulong visualHash = 0)
        {
            if (c == null || dl == null || string.IsNullOrEmpty(partPath) || !File.Exists(partPath))
                throw new IOException("download did not produce a part file");
            lock (sync)
            {
                string sourceDir = SourceDirName(sourceId);
                string absDir = Path.Combine(root, sourceDir);
                Directory.CreateDirectory(absDir);
                string prefix = kind == CloudKind.Wallhaven ? "Wallhaven" : "Commons";
                string baseName = CloudPaths.SafeFileName(prefix, string.IsNullOrEmpty(c.Title) ? c.WorkId : c.Title,
                    c.WorkId, dl.Extension);
                string fileName = baseName;
                string rel = sourceDir + "/" + fileName;
                int suffix = 1;
                while (File.Exists(Path.Combine(absDir, fileName)) || FindByRelLocked(rel) != null)
                {
                    string ext = Path.GetExtension(baseName);
                    string stem = Path.GetFileNameWithoutExtension(baseName);
                    fileName = stem + "-" + suffix.ToString(CultureInfo.InvariantCulture) + ext;
                    rel = sourceDir + "/" + fileName;
                    suffix++;
                    if (suffix > 9999) throw new IOException("cannot allocate unique cache name");
                }
                string final = Path.Combine(absDir, fileName);
                File.Move(partPath, final);
                long now = CloudClock.UtcNow.Ticks;
                CloudCacheEntry e = new CloudCacheEntry();
                e.SourceId = sourceId;
                e.SourceKind = kind == CloudKind.Wallhaven ? "wallhaven" : "commons";
                e.WorkId = c.WorkId ?? "";
                e.Title = c.Title ?? "";
                e.Author = c.Author ?? "";
                e.LicenseName = c.LicenseName ?? "";
                e.LicenseUrl = c.LicenseUrl ?? "";
                e.PageUrl = c.PageUrl ?? "";
                e.DownloadUrl = c.ImageUrl ?? "";
                e.Width = c.Width;
                e.Height = c.Height;
                e.Bytes = dl.Bytes;
                e.Sha256 = dl.Sha256 ?? "";
                e.RelPath = rel;
                e.PublishedTicks = (c.PublishedUtc == default(DateTime) ? CloudClock.UtcNow : c.PublishedUtc).Ticks;
                e.DownloadedTicks = now;
                e.LastUsedTicks = now;
                e.State = CloudCacheState.Fresh;
                e.VisualHash = visualHash;
                entries.Add(e);
                if (!SaveIndexLocked())
                {
                    entries.Remove(e);
                    try { File.Delete(final); } catch { }
                    throw new IOException("cloud cache index could not be saved");
                }
                return e;
            }
        }

        private CloudCacheEntry FindByRelLocked(string rel)
        {
            foreach (CloudCacheEntry e in entries)
            {
                if (string.Equals(e.RelPath, rel, StringComparison.OrdinalIgnoreCase)) return e;
            }
            return null;
        }

        public bool MarkConsumed(string path)
        {
            lock (sync)
            {
                CloudCacheEntry e = FindByPathLocked(path);
                if (e == null) return false;
                e.State = CloudCacheState.Consumed;
                e.LastUsedTicks = CloudClock.UtcNow.Ticks;
                SaveIndexLocked();
                return true;
            }
        }

        public bool Touch(string path)
        {
            lock (sync)
            {
                CloudCacheEntry e = FindByPathLocked(path);
                if (e == null) return false;
                e.LastUsedTicks = CloudClock.UtcNow.Ticks;
                SaveIndexLocked();
                return true;
            }
        }

        public bool Pin(string path, int minutes)
        {
            lock (sync)
            {
                CloudCacheEntry e = FindByPathLocked(path);
                if (e == null) return false;
                DateTime now = CloudClock.UtcNow;
                e.PinnedUntilTicks = now.AddMinutes(minutes).Ticks;
                SaveIndexLocked();
                return true;
            }
        }

        public bool IsPinned(string path)
        {
            lock (sync)
            {
                CloudCacheEntry e = FindByPathLocked(path);
                return e != null && e.IsPinned(CloudClock.UtcNow.Ticks);
            }
        }

        private CloudCacheEntry FindByPathLocked(string path)
        {
            string full = Norm(path);
            if (full.Length == 0) return null;
            foreach (CloudCacheEntry e in entries)
            {
                if (string.Equals(Norm(e.FullPath(root)), full, StringComparison.OrdinalIgnoreCase)) return e;
            }
            return null;
        }

        public bool DeleteIfNotCurrentOrPinned(string path)
        {
            CloudCacheEntry removed = null;
            lock (sync)
            {
                CloudCacheEntry e = FindByPathLocked(path);
                if (e == null) return false;
                long now = CloudClock.UtcNow.Ticks;
                if (IsCurrentLocked(e) || e.IsPinned(now)) return false;
                try { string full = e.FullPath(root); if (File.Exists(full)) File.Delete(full); }
                catch { return false; }
                entries.Remove(e);
                SaveIndexLocked();
                removed = e;
            }
            RaiseEvicted(removed);
            return true;
        }

        // Removes a subscription's cache. Current/pinned files stay as retired
        // orphans until a later successful switch or protected expiry; they
        // count against the cache budget and are never returned to rotation.
        public long RemoveSource(string sourceId, out int removedCount)
        {
            removedCount = 0;
            long freed = 0;
            List<CloudCacheEntry> evicted = new List<CloudCacheEntry>();
            lock (sync)
            {
                long now = CloudClock.UtcNow.Ticks;
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    CloudCacheEntry e = entries[i];
                    if (!string.Equals(e.SourceId, sourceId, StringComparison.OrdinalIgnoreCase)) continue;
                    bool keep = IsCurrentLocked(e) || e.IsPinned(now);
                    if (keep)
                    {
                        e.Retired = true;
                        continue;
                    }
                    try
                    {
                        string full = e.FullPath(root);
                        if (File.Exists(full)) { long len = new FileInfo(full).Length; File.Delete(full); freed += len; }
                        entries.RemoveAt(i);
                        removedCount++;
                        evicted.Add(e);
                    }
                    catch { }
                }
                // Skip list belongs to this subscription too: re-subscribing
                // with a new id may legitimately reconsider its works.
                string prefix = sourceId + "|";
                List<string> drop = new List<string>();
                foreach (string k in skipped) if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) drop.Add(k);
                foreach (string k in drop) skipped.Remove(k);
                if (drop.Count > 0) SaveSkippedLocked();
                SaveIndexLocked();
            }
            foreach (CloudCacheEntry e in evicted) RaiseEvicted(e);
            return freed;
        }

        // Removes a source's cached entries after its tags/query changed while
        // keeping the subscription itself. Current/pinned files stay as retired
        // orphans until a later successful switch; the skipped-work memory is
        // kept because those works failed on their own merits.
        public long PurgeSourceEntries(string sourceId, out int removedCount)
        {
            removedCount = 0;
            long freed = 0;
            List<CloudCacheEntry> evicted = new List<CloudCacheEntry>();
            lock (sync)
            {
                long now = CloudClock.UtcNow.Ticks;
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    CloudCacheEntry e = entries[i];
                    if (!string.Equals(e.SourceId, sourceId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsCurrentLocked(e) || e.IsPinned(now))
                    {
                        e.Retired = true;
                        continue;
                    }
                    try
                    {
                        string full = e.FullPath(root);
                        if (File.Exists(full)) { long len = new FileInfo(full).Length; File.Delete(full); freed += len; }
                        entries.RemoveAt(i);
                        removedCount++;
                        evicted.Add(e);
                    }
                    catch { }
                }
                SaveIndexLocked();
            }
            foreach (CloudCacheEntry e in evicted) RaiseEvicted(e);
            return freed;
        }

        // Deletes all non-current/non-pinned entries and all .part files.
        // Caller must cancel active downloads first.
        public long ClearCache(out int removedCount, out int keptCount)
        {
            removedCount = 0;
            keptCount = 0;
            long freed = 0;
            List<CloudCacheEntry> evicted = new List<CloudCacheEntry>();
            lock (sync)
            {
                long now = CloudClock.UtcNow.Ticks;
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    CloudCacheEntry e = entries[i];
                    if (IsCurrentLocked(e) || e.IsPinned(now))
                    {
                        keptCount++;
                        continue;
                    }
                    try
                    {
                        string full = e.FullPath(root);
                        if (File.Exists(full)) { long len = new FileInfo(full).Length; File.Delete(full); freed += len; }
                        entries.RemoveAt(i);
                        removedCount++;
                        evicted.Add(e);
                    }
                    catch { }
                }
                DeletePartFilesLocked();
                SaveIndexLocked();
            }
            foreach (CloudCacheEntry e in evicted) RaiseEvicted(e);
            return freed;
        }

        public void ReclaimRetired()
        {
            List<CloudCacheEntry> evicted = null;
            lock (sync)
            {
                long now = CloudClock.UtcNow.Ticks;
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    CloudCacheEntry e = entries[i];
                    if (!e.Retired) continue;
                    if (IsCurrentLocked(e) || e.IsPinned(now)) continue;
                    try
                    {
                        string full = e.FullPath(root);
                        if (File.Exists(full)) File.Delete(full);
                        entries.RemoveAt(i);
                        if (evicted == null) evicted = new List<CloudCacheEntry>();
                        evicted.Add(e);
                    }
                    catch { }
                }
                if (evicted != null) SaveIndexLocked();
            }
            if (evicted != null) foreach (CloudCacheEntry e in evicted) RaiseEvicted(e);
        }

        public int DeleteStaleParts()
        {
            lock (sync) { return DeletePartFilesLocked(); }
        }

        private int DeletePartFilesLocked()
        {
            int n = 0;
            try
            {
                if (!Directory.Exists(root)) return 0;
                foreach (string f in Directory.GetFiles(root, "*.part", SearchOption.AllDirectories))
                {
                    try { File.Delete(f); n++; } catch { }
                }
            }
            catch { }
            return n;
        }

        public string PartPath(string sourceId)
        {
            string dir = Path.Combine(root, SourceDirName(sourceId));
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "dl-" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".part");
        }

        private void RaiseEvicted(CloudCacheEntry e)
        {
            if (e == null) return;
            Action<CloudCacheEntry> h = EntryEvicted;
            if (h == null) return;
            try { h(e); } catch { }
        }
    }
}
