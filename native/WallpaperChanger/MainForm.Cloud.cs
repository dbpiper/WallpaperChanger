using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace WallpaperChanger
{
    public partial class MainForm
    {
        private CloudService cloud;

        private void InitCloudRuntime()
        {
            if (cloud != null) return;
            cloud = new CloudService();
            cloud.SetTargetWidthProvider(CloudTargetWidth);
            cloud.Cache.RecentPathsProvider = RecentCloudTimelinePaths;
            cloud.Cache.EntryEvicted += OnCloudEntryEvicted;
            cloud.StateChanged += delegate
            {
                SafeUi(delegate { RefreshStatusLine(); });
            };
            cloud.Start();
        }

        private int CloudTargetWidth()
        {
            int max = 1920;
            if (monitors != null)
            {
                foreach (MonitorInfo m in monitors)
                {
                    if (m != null && m.Bounds.Width > max) max = m.Bounds.Width;
                }
            }
            return max;
        }

        private IEnumerable<string> RecentCloudTimelinePaths()
        {
            List<string> list = new List<string>();
            if (primaryTrack != null)
            {
                list.AddRange(primaryTrack.History);
                list.AddRange(primaryTrack.Forward);
            }
            if (displayTracks != null)
            {
                foreach (DisplayTrack tr in displayTracks.Values)
                {
                    if (tr == null || ReferenceEquals(tr, primaryTrack)) continue;
                    list.AddRange(tr.History);
                    list.AddRange(tr.Forward);
                }
            }
            return list;
        }

        private List<string> CollectCurrentWallpaperPaths(string extra)
        {
            List<string> list = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate (string p)
            {
                if (string.IsNullOrEmpty(p)) return;
                try { p = Path.GetFullPath(p); } catch { }
                if (seen.Add(p)) list.Add(p);
            };
            add(extra);
            if (primaryTrack != null) add(CurrentTrackPath(primaryTrack));
            if (displayTracks != null)
            {
                foreach (DisplayTrack tr in displayTracks.Values)
                {
                    if (tr != null) add(CurrentTrackPath(tr));
                }
            }
            return list;
        }

        private static string CurrentTrackPath(DisplayTrack tr)
        {
            if (tr == null) return null;
            // LastApplied is committed before history is pushed, so during a
            // successful ApplyOnWorkerThen callback it is the newer truth.
            if (!string.IsNullOrEmpty(tr.LastApplied)) return tr.LastApplied;
            if (tr.History.Count > 0) return tr.History[tr.History.Count - 1];
            return null;
        }

        private void SyncCloudCurrentPaths()
        {
            if (cloud == null) return;
            cloud.SyncCurrentPaths(CollectCurrentWallpaperPaths(null));
        }

        private void OnCloudEntryEvicted(CloudCacheEntry e)
        {
            if (e == null || cloud == null) return;
            string full = e.FullPath(cloud.Cache.Root);
            SafeUi(delegate
            {
                if (IsDisposed) return;
                bool changed = false;
                if (primaryTrack != null) changed |= RemovePathFromTrack(primaryTrack, full);
                if (displayTracks != null)
                {
                    foreach (DisplayTrack tr in displayTracks.Values)
                    {
                        if (tr != null && !ReferenceEquals(tr, primaryTrack)) changed |= RemovePathFromTrack(tr, full);
                    }
                }
                if (changed)
                {
                    RebuildHistory();
                    RefreshNowCard();
                    RefreshDisplayPreviews();
                }
            });
        }

        private static bool RemovePathFromTrack(DisplayTrack tr, string full)
        {
            bool changed = false;
            for (int i = tr.History.Count - 1; i >= 0; i--)
            {
                if (string.Equals(tr.History[i], full, StringComparison.OrdinalIgnoreCase))
                {
                    tr.History.RemoveAt(i);
                    changed = true;
                }
            }
            for (int i = tr.Forward.Count - 1; i >= 0; i--)
            {
                if (string.Equals(tr.Forward[i], full, StringComparison.OrdinalIgnoreCase))
                {
                    tr.Forward.RemoveAt(i);
                    changed = true;
                }
            }
            if (string.Equals(tr.LastApplied, full, StringComparison.OrdinalIgnoreCase)) tr.LastApplied = "";
            return changed;
        }

        // Local scan result plus cloud cache entries. Manual-picked mode excludes
        // clouds entirely; consumed clouds are only a last-resort cycle when no
        // local or fresh candidate exists.
        private List<string> BuildRotationPool(List<string> localImgs, out bool usedConsumedFallback)
        {
            usedConsumedFallback = false;
            List<string> pool = RestrictToPicked(localImgs ?? new List<string>());
            List<string> visibleLocal = new List<string>();
            foreach (string p in pool)
            {
                if (cloud != null && cloud.Hidden.IsHidden(p)) continue;
                visibleLocal.Add(p);
            }
            pool = visibleLocal;
            if (Config.ManualPicked.Count == 0 && cloud != null && cloud.HasEnabledCloudSources)
            {
                HashSet<string> have = new HashSet<string>(pool, StringComparer.OrdinalIgnoreCase);
                List<string> fresh = cloud.FreshRotationPaths();
                foreach (string p in fresh)
                {
                    if (have.Add(p)) pool.Add(p);
                }
                if (pool.Count == 0)
                {
                    List<string> old = cloud.ConsumedFallbackPaths();
                    foreach (string p in old)
                    {
                        if (have.Add(p)) pool.Add(p);
                    }
                    usedConsumedFallback = pool.Count > 0;
                }
            }
            return pool;
        }

        private string CloudEmptyStatus()
        {
            if (cloud == null || !cloud.HasEnabledCloudSources) return null;
            bool offline = false;
            foreach (CloudRuntimeInfo info in cloud.AllInfo())
            {
                if (info.Status == CloudSourceStatus.Retry || info.Status == CloudSourceStatus.RateLimited
                    || info.Status == CloudSourceStatus.InvalidKey || info.Status == CloudSourceStatus.Empty)
                {
                    offline = true;
                    break;
                }
            }
            return Loc.T(offline ? "status.cloud.offline" : "status.cloud.preparing");
        }

        internal List<string> SortCloudAwareByModTime(List<string> imgs, bool newestFirst)
        {
            if (cloud == null) return SortByModTime(imgs, newestFirst);
            Dictionary<string, long> ticks = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (string p in imgs)
            {
                long t = 0;
                bool handled = false;
                if (cloud.IsCloudPath(p))
                {
                    t = cloud.SortTicksForPath(p);
                    handled = true;
                }
                if (!handled)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(p);
                        if (fi.Exists) t = fi.LastWriteTimeUtc.Ticks;
                    }
                    catch { }
                }
                ticks[p] = t;
            }
            List<string> ordered = new List<string>(imgs);
            ordered.Sort(delegate (string a, string b)
            {
                long ta, tb;
                if (!ticks.TryGetValue(a, out ta)) ta = 0;
                if (!ticks.TryGetValue(b, out tb)) tb = 0;
                if (ta != tb)
                {
                    if (newestFirst) return ta > tb ? -1 : 1;
                    return ta < tb ? -1 : 1;
                }
                return ImageScanner.NaturalCompare(a, b);
            });
            return ordered;
        }

        // ---- semantic operations used by test-mode and future UI ----------

        internal CloudSourceConfig Test_CloudSubscribe(CloudKind kind, string query, string categories,
            string wallhavenPlainKey, out bool keyUnreadable)
        {
            keyUnreadable = false;
            if (cloud == null) InitCloudRuntime();
            if (!string.IsNullOrEmpty(wallhavenPlainKey))
            {
                string cipher = CloudSecret.Protect(wallhavenPlainKey);
                if (cipher.Length > 0) Config.WallhavenKeyCipher = cipher;
            }
            CloudSourceConfig cs = new CloudSourceConfig();
            cs.Id = CloudSourceConfig.NewId();
            cs.Kind = kind;
            cs.Query = (query ?? "").Trim();
            cs.Categories = CloudSourceConfig.NormalizeCategories(categories);
            cs.Enabled = true;
            cloud.Subscribe(cs);
            Config.Save();
            RefreshStatusLine();
            return cs;
        }

        internal bool Test_CloudUpdate(string id, string query, string categories, string wallhavenPlainKey)
        {
            CloudSourceConfig old = Config.FindCloudSource(id);
            if (old == null) return false;
            CloudSourceConfig cs = new CloudSourceConfig();
            cs.Id = old.Id;
            cs.Kind = old.Kind;
            cs.Query = (query ?? "").Trim();
            cs.Categories = CloudSourceConfig.NormalizeCategories(categories);
            cs.Enabled = old.Enabled;
            if (old.Kind == CloudKind.Nasa && cs.Query.Length == 0) return false;
            if (!string.IsNullOrEmpty(wallhavenPlainKey))
            {
                string cipher = CloudSecret.Protect(wallhavenPlainKey);
                if (cipher.Length > 0) Config.WallhavenKeyCipher = cipher;
            }
            bool ok = cloud.UpdateSource(cs);
            if (ok)
            {
                Config.Save();
                cloud.NotifyEditedOrEnabled(cs.Id);
            }
            return ok;
        }

        internal bool Test_CloudUnsubscribe(string id)
        {
            if (cloud == null) return false;
            bool ok = cloud.Unsubscribe(id);
            if (ok) Config.Save();
            RefreshStatusLine();
            return ok;
        }

        internal bool Test_CloudSetEnabled(string id, bool enabled)
        {
            if (cloud == null) return false;
            bool ok = cloud.SetEnabled(id, enabled);
            if (ok) Config.Save();
            RefreshStatusLine();
            return ok;
        }

        internal long Test_CloudClearCache()
        {
            if (cloud == null) return 0;
            long freed = cloud.ClearCache();
            RefreshStatusLine();
            return freed;
        }

        internal HiddenRecord HideWallpaperByPath(string rawPath)
        {
            if (cloud == null) return null;
            string path = rawPath;
            try { path = Path.GetFullPath(rawPath); } catch { }
            CloudCacheEntry ce = cloud.Cache.FindByPath(path);
            HiddenRecord rec = null;
            if (ce != null)
            {
                if (!cloud.HideCloudPath(path, out rec)) return null;
            }
            else
            {
                if (!File.Exists(path)) return null;
                rec = cloud.Hidden.AddLocal(path, SourceOf(path));
            }
            if (rec == null) return null;
            PurgeForwardForHidden(path, ce != null ? ce.FullPath(cloud.Cache.Root) : null);
            return rec;
        }

        private void PurgeForwardForHidden(string path, string fullCloudPath)
        {
            List<string> targets = new List<string>();
            if (!string.IsNullOrEmpty(path)) targets.Add(path);
            if (!string.IsNullOrEmpty(fullCloudPath)) targets.Add(fullCloudPath);
            Action<DisplayTrack> clean = delegate (DisplayTrack tr)
            {
                if (tr == null) return;
                for (int i = tr.Forward.Count - 1; i >= 0; i--)
                {
                    string fwd = tr.Forward[i];
                    try { fwd = Path.GetFullPath(fwd); } catch { }
                    foreach (string t in targets)
                    {
                        if (string.Equals(fwd, t, StringComparison.OrdinalIgnoreCase))
                        {
                            tr.Forward.RemoveAt(i);
                            break;
                        }
                    }
                }
            };
            clean(primaryTrack);
            if (displayTracks != null)
            {
                foreach (DisplayTrack tr in displayTracks.Values) clean(tr);
            }
            RebuildHistory();
        }

        internal HiddenRecord Test_HideWallpaper(string rawPath)
        {
            return HideWallpaperByPath(rawPath);
        }

        internal bool Test_RestoreHidden(int index)
        {
            if (cloud == null) return false;
            List<HiddenRecord> list = cloud.Hidden.Snapshot();
            if (index < 0 || index >= list.Count) return false;
            return cloud.Hidden.Remove(list[index]);
        }

        internal void Test_RestoreAllHidden()
        {
            if (cloud == null) return;
            cloud.Hidden.RestoreAll();
        }

        internal CloudService Test_Cloud { get { return cloud; } }
    }
}
