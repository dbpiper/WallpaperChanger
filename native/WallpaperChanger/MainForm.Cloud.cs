using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace WallpaperChanger
{
    public partial class MainForm
    {
        private CloudService cloud;
        private bool cloudCacheCardVisible;

        private void InitCloudRuntime()
        {
            if (cloud != null) return;
            cloud = new CloudService();
            cloud.SetTargetWidthProvider(CloudTargetWidth);
            cloud.Cache.RecentPathsProvider = RecentCloudTimelinePaths;
            cloud.Cache.EntryEvicted += OnCloudEntryEvicted;
            cloud.StateChanged += delegate
            {
                SafeUi(delegate
                {
                    if (IsDisposed) return;
                    RefreshStatusLine();
                    RefreshCloudUi();
                });
            };
            cloud.Start();
            RefreshCloudUi();
        }

        // ---- cloud sources / cache UI (P2) ---------------------------------

        private static string FormatCloudBytes(long bytes)
        {
            if (bytes <= 0) return "0 MB";
            if (bytes >= 1073741824L)
                return (bytes / 1073741824.0).ToString("0.##", CultureInfo.InvariantCulture) + " GB";
            double mb = bytes / 1048576.0;
            if (mb >= 10) return Math.Round(mb, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + " MB";
            if (mb >= 0.05) return mb.ToString("0.#", CultureInfo.InvariantCulture) + " MB";
            return "0 MB";
        }

        private string CloudStatusText(CloudSourceConfig cs, CloudRuntimeInfo info)
        {
            if (!cs.Enabled) return Loc.T("cloud.status.paused");
            switch (info.Status)
            {
                case CloudSourceStatus.Disabled:
                    return Loc.T("cloud.status.paused");
                case CloudSourceStatus.Fetching:
                    return Loc.T("cloud.status.fetching");
                case CloudSourceStatus.Ready:
                    return Loc.T("cloud.status.ready");
                case CloudSourceStatus.Retry:
                    return Loc.T(info.ReadyCount > 0 ? "cloud.status.offline.cached" : "cloud.status.offline.empty");
                case CloudSourceStatus.RateLimited:
                    return Loc.T(cs.Kind == CloudKind.Wallhaven ? "cloud.status.rate.wallhaven" : "cloud.status.rate.generic");
                case CloudSourceStatus.InvalidKey:
                    return Loc.T("cloud.status.invalidkey");
                case CloudSourceStatus.Empty:
                    return Loc.T("cloud.status.empty");
                case CloudSourceStatus.CacheFull:
                    return Loc.T("cloud.status.cachefull");
            }
            return Loc.T("cloud.status.fetching");
        }

        private static bool CloudStatusWarns(CloudSourceConfig cs, CloudRuntimeInfo info)
        {
            if (!cs.Enabled) return false;
            return info.Status == CloudSourceStatus.InvalidKey
                || info.Status == CloudSourceStatus.Empty
                || info.Status == CloudSourceStatus.CacheFull;
        }

        private void RefreshCloudUi()
        {
            if (srcList == null || cloud == null) return;
            List<CloudSourceConfig> sources = cloud.Sources();
            List<CloudRow> rows = new List<CloudRow>();
            foreach (CloudSourceConfig cs in sources)
            {
                CloudRuntimeInfo info = cloud.InfoFor(cs.Id);
                CloudRow row = new CloudRow();
                row.Id = cs.Id;
                row.Name = cs.DisplayName();
                row.Enabled = cs.Enabled;
                row.Status = CloudStatusText(cs, info);
                row.Warn = CloudStatusWarns(cs, info);
                row.CountText = info.ReadyCount.ToString(CultureInfo.InvariantCulture);
                rows.Add(row);
            }
            srcList.SetCloudRows(rows);

            CloudCacheStats st = cloud.Cache.Stats();
            bool any = sources.Count > 0;
            if (cardCache != null && cloudCacheCardVisible != any)
            {
                cloudCacheCardVisible = any;
                cardCache.Visible = any;
                if (generalPage != null) generalPage.RefreshLayout();
            }
            if (lblCacheUsed != null)
                lblCacheUsed.Text = Loc.F("cloud.cache.used", FormatCloudBytes(st.UsedBytes), FormatCloudBytes(st.MaxBytes));
            if (lblCacheReady != null)
                lblCacheReady.Text = Loc.F("cloud.cache.ready", st.FreshCount + st.ConsumedCount);
            if (btnClearCache != null)
                btnClearCache.Enabled = st.UsedBytes > 0;
            if (barCache != null)
            {
                long max = st.MaxBytes > 0 ? st.MaxBytes : 1;
                long used = st.UsedBytes + st.ReservedBytes;
                barCache.Value = (int)Math.Min(1000L, Math.Max(0L, used * 1000L / max));
            }
        }

        private bool PersistCloudChange()
        {
            bool ok = Config.Save();
            dirty = !ok;
            RefreshDirty();
            if (!ok) SetStatus(delegate { return Loc.T("status.savefail"); }, true);
            if (ok) SyncDefaultSnapshotFromLive();
            RefreshSceneUi();
            return ok;
        }

        private void SetCloudSourceEnabledFromUi(string id, bool enabled)
        {
            if (cloud == null) return;
            if (!cloud.SetEnabled(id, enabled))
            {
                RefreshCloudUi();
                return;
            }
            PersistCloudChange();
            RefreshCloudUi();
            RestartTimer();
            RefreshNowCard();
        }

        private void ConfirmClearCloudCache()
        {
            if (cloud == null) return;
            CloudCacheStats st = cloud.Cache.Stats();
            if (st.UsedBytes <= 0) return;
            if (!Program.TestMode)
            {
                CloudConfirmForm dlg = new CloudConfirmForm(
                    Loc.T("cloud.cache.confirm.title"),
                    Loc.F("cloud.cache.confirm.body", FormatCloudBytes(st.UsedBytes)),
                    Loc.T("cloud.cache.clear"));
                dlg.Owner = this;
                if (dlg.ShowDialog(this) != System.Windows.Forms.DialogResult.OK) return;
            }
            cloud.ClearCache();
            RefreshCloudUi();
            RestartTimer();
            RefreshNowCard();
            SetStatus(delegate { return Loc.T("cloud.cache.cleared"); });
        }

        private CloudSourceForm BuildCloudSourceForm(string editId)
        {
            if (cloud == null) InitCloudRuntime();
            List<CloudSourceConfig> sources = cloud.Sources();
            if (!string.IsNullOrEmpty(editId))
            {
                bool found = false;
                foreach (CloudSourceConfig cs in sources)
                {
                    if (string.Equals(cs.Id, editId, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                }
                if (!found) return null;
            }
            return new CloudSourceForm(sources);
        }

        private CloudSourceForm testCloudForm;

        private void OpenCloudSourceForm(string editId)
        {
            CloudSourceForm form = BuildCloudSourceForm(editId);
            if (form == null) return;
            if (Program.TestMode)
            {
                // Headless test mode: keep the real form alive without a modal
                // message loop so semantic actions can drive its controls.
                testCloudForm = form;
                return;
            }
            form.Owner = this;
            if (form.ShowDialog(this) != System.Windows.Forms.DialogResult.OK || !form.Submitted) return;
            ApplyCloudFormResult(form);
        }

        // ---- test-mode seam for the subscription dialog -------------------
        internal CloudSourceForm Test_CloudForm { get { return testCloudForm; } }
        internal CloudSourceForm Test_OpenCloudForm(string editId)
        {
            CloudSourceForm form = BuildCloudSourceForm(editId);
            if (form == null) return null;
            testCloudForm = form;
            return form;
        }
        internal bool Test_ApplyTestCloudForm()
        {
            if (testCloudForm == null || !testCloudForm.Submitted) return false;
            ApplyCloudFormResult(testCloudForm);
            testCloudForm = null;
            return true;
        }
        internal void Test_ClearCloudForm()
        {
            testCloudForm = null;
        }
        internal bool Test_CloudUiToggle(string id)
        {
            if (srcList == null || string.IsNullOrEmpty(id)) return false;
            return srcList.ToggleCloudForUia(id);
        }
        internal IList<CloudRow> Test_CloudUiRows
        {
            get { return srcList == null ? new List<CloudRow>() : srcList.CloudRows; }
        }
        internal bool Test_CloudCacheCardVisible { get { return cloudCacheCardVisible; } }
        internal string Test_CloudCacheUsedText { get { return lblCacheUsed == null ? "" : lblCacheUsed.Text; } }
        internal string Test_CloudCacheReadyText { get { return lblCacheReady == null ? "" : lblCacheReady.Text; } }
        internal bool Test_CloudClearEnabled { get { return btnClearCache != null && btnClearCache.Enabled; } }
        internal int Test_CloudCacheProgress { get { return barCache == null ? 0 : barCache.Value; } }
        internal string Test_CloudSubscribeText { get { return btnSubscribe == null ? "" : btnSubscribe.Text; } }

        // Reconciles the single-page dialog result into at most one subscription
        // per source kind. Checked kinds are created/updated and enabled;
        // unchecked kinds are paused (cache kept) instead of being deleted.
        private void ApplyCloudFormResult(CloudSourceForm form)
        {
            if (cloud == null || form == null || !form.Submitted) return;
            string tags = CloudTopics.Normalize(form.ResultTags);
            bool[] want = new bool[2];
            for (int i = 0; i < want.Length; i++) want[i] = form.ResultKind((CloudKind)i);
            // Wallhaven's SFW feed is public and needs no API key anymore.
            // Drop any legacy saved cipher so stale keys are never sent.
            if (want[(int)CloudKind.Wallhaven]) Config.WallhavenKeyCipher = "";
            List<CloudSourceConfig> existing = cloud.Sources();
            bool changed = false;
            for (int i = 0; i < want.Length; i++)
            {
                CloudKind kind = (CloudKind)i;
                CloudSourceConfig primary = null;
                List<CloudSourceConfig> duplicates = new List<CloudSourceConfig>();
                foreach (CloudSourceConfig cs in existing)
                {
                    if (cs == null || cs.Kind != kind) continue;
                    if (primary == null) { primary = cs; continue; }
                    if (!primary.Enabled && cs.Enabled) { duplicates.Add(primary); primary = cs; }
                    else duplicates.Add(cs);
                }
                if (want[i])
                {
                    CloudSourceConfig next = new CloudSourceConfig();
                    next.Kind = kind;
                    next.Query = CloudTopics.BuildQuery(kind, tags);
                    next.Categories = CloudTopics.CategoriesFor(kind);
                    next.Tags = tags;
                    next.Enabled = true;
                    if (primary == null)
                    {
                        next.Id = CloudSourceConfig.NewId();
                        cloud.Subscribe(next);
                        changed = true;
                    }
                    else
                    {
                        next.Id = primary.Id;
                        bool same = primary.Enabled
                            && string.Equals(primary.Query ?? "", next.Query, StringComparison.Ordinal)
                            && string.Equals(primary.Categories ?? "", next.Categories, StringComparison.Ordinal)
                            && string.Equals(primary.Tags ?? "", next.Tags, StringComparison.Ordinal);
                        if (!same)
                        {
                            cloud.UpdateSource(next);
                            cloud.NotifyEditedOrEnabled(next.Id);
                            changed = true;
                        }
                    }
                    foreach (CloudSourceConfig dup in duplicates)
                    {
                        if (cloud.Unsubscribe(dup.Id)) changed = true;
                    }
                }
                else
                {
                    if (primary != null && primary.Enabled)
                    {
                        if (cloud.SetEnabled(primary.Id, false)) changed = true;
                    }
                    foreach (CloudSourceConfig dup in duplicates)
                    {
                        if (dup.Enabled && cloud.SetEnabled(dup.Id, false)) changed = true;
                    }
                }
            }
            if (changed) PersistCloudChange();
            RefreshCloudUi();
            RestartTimer();
            RefreshNowCard();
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
            return BuildRotationPool(localImgs, out usedConsumedFallback, true);
        }

        private List<string> BuildRotationPool(List<string> localImgs, out bool usedConsumedFallback,
            bool includeCloud)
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
            if (includeCloud && Config.ManualPicked.Count == 0 && cloud != null && cloud.HasEnabledCloudSources)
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
            cs.Tags = old.Tags;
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
