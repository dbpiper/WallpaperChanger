using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WallpaperChanger
{
    internal sealed class CloudSourceState
    {
        public string SourceId = "";
        public CloudSourceStatus Status = CloudSourceStatus.Retry;
        public DateTime NextRetryUtc = DateTime.MinValue;
        public int FailureCount;
        public string LastError = "";
        public long LastFetchMs;
    }

    internal sealed class CloudRuntimeInfo
    {
        public string SourceId = "";
        public CloudSourceStatus Status = CloudSourceStatus.Retry;
        public DateTime? NextRetryUtc;
        public int FailureCount;
        public string LastError = "";
        public int FreshCount;
        public int ReadyCount;      // non-retired fresh + consumed
        public string LastFetchMs = "";
    }

    // Owns prefetch scheduling and all cloud disk state. The worker is a single
    // serial background loop; it never touches UI controls, never raises
    // balloons/notifications and never runs while no cloud source is enabled.
    internal sealed class CloudService : IDisposable
    {
        private readonly object configSync = new object();
        private readonly object stateSync = new object();
        private readonly object cancelSync = new object();
        private readonly CloudHiddenStore hidden;
        private readonly CloudCache cache;
        private readonly Dictionary<string, ICloudAdapter> adapters = new Dictionary<string, ICloudAdapter>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CloudSourceState> states = new Dictionary<string, CloudSourceState>(StringComparer.OrdinalIgnoreCase);
        private readonly ManualResetEventSlim wake = new ManualResetEventSlim(false);
        private CancellationTokenSource workerCts;
        private CancellationTokenSource currentDownloadCts;
        private Task worker;
        private bool disposed;
        private int roundRobin;
        private Func<int> targetWidthProvider;
        private string currentDownloadSourceId = "";

        public event Action StateChanged;

        public CloudService(CloudHiddenStore hiddenStore = null, CloudCache cloudCache = null,
            IEnumerable<ICloudAdapter> adapterOverride = null)
        {
            hidden = hiddenStore ?? new CloudHiddenStore();
            cache = cloudCache ?? new CloudCache();
            if (Directory.Exists(cache.Root)) cache.DeleteStaleParts();
            IEnumerable<ICloudAdapter> list = adapterOverride;
            if (list == null) list = TestHooks.CloudAdapterOverride;
            if (list == null)
                list = new ICloudAdapter[] { new CommonsAdapter(), new WallhavenAdapter() };
            foreach (ICloudAdapter a in list)
            {
                if (a != null) adapters[a.Kind.ToString()] = a;
            }
            HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (configSync)
            {
                foreach (CloudSourceConfig cs in Config.CloudSources)
                {
                    if (cs == null) continue;
                    states[cs.Id] = NewState(cs);
                    known.Add(cs.Id);
                }
            }
            // Drop cached files left behind by subscriptions that no longer
            // exist (e.g. removed NASA rows from an older config).
            foreach (CloudCacheEntry e in cache.Snapshot())
            {
                if (e == null || string.IsNullOrEmpty(e.SourceId)) continue;
                if (known.Contains(e.SourceId)) continue;
                int ignored;
                cache.RemoveSource(e.SourceId, out ignored);
            }
        }

        public CloudHiddenStore Hidden { get { return hidden; } }
        public CloudCache Cache { get { return cache; } }

        public void SetTargetWidthProvider(Func<int> provider)
        {
            targetWidthProvider = provider;
        }

        private static CloudSourceState NewState(CloudSourceConfig cs)
        {
            CloudSourceState st = new CloudSourceState();
            st.SourceId = cs.Id;
            st.Status = cs.Enabled ? CloudSourceStatus.Retry : CloudSourceStatus.Disabled;
            st.NextRetryUtc = cs.Enabled ? DateTime.MinValue : DateTime.MaxValue;
            return st;
        }

        public bool HasAnyCloudSources
        {
            get { lock (configSync) { return Config.CloudSources.Count > 0; } }
        }

        public bool HasEnabledCloudSources
        {
            get
            {
                lock (configSync)
                {
                    foreach (CloudSourceConfig cs in Config.CloudSources)
                        if (cs != null && cs.Enabled) return true;
                }
                return false;
            }
        }

        public List<CloudSourceConfig> Sources()
        {
            lock (configSync)
            {
                List<CloudSourceConfig> copy = new List<CloudSourceConfig>();
                foreach (CloudSourceConfig cs in Config.CloudSources)
                {
                    if (cs == null) continue;
                    // Shallow copy isolates the worker from edits while it runs.
                    CloudSourceConfig c = new CloudSourceConfig();
                    c.Id = cs.Id;
                    c.Kind = cs.Kind;
                    c.Query = cs.Query;
                    c.Categories = cs.Categories;
                    c.Enabled = cs.Enabled;
                    c.Tags = cs.Tags;
                    copy.Add(c);
                }
                return copy;
            }
        }

        public string ResolveWallhavenKey(out bool unreadable)
        {
            unreadable = false;
            string cipher;
            lock (configSync) { cipher = Config.WallhavenKeyCipher ?? ""; }
            if (cipher.Length == 0) return "";
            string plain;
            if (!CloudSecret.TryUnprotect(cipher, out plain))
            {
                unreadable = true;
                return "";
            }
            return plain ?? "";
        }

        public CloudSourceConfig Subscribe(CloudSourceConfig source)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (string.IsNullOrEmpty(source.Id)) source.Id = CloudSourceConfig.NewId();
            lock (configSync)
            {
                Config.CloudSources.Add(source);
                states[source.Id] = NewState(source);
            }
            EnsureWorker();
            Wake();
            RaiseChanged();
            return source;
        }

        public bool UpdateSource(CloudSourceConfig updated)
        {
            if (updated == null || string.IsNullOrEmpty(updated.Id)) return false;
            bool criteriaChanged = false;
            lock (configSync)
            {
                bool found = false;
                for (int i = 0; i < Config.CloudSources.Count; i++)
                {
                    CloudSourceConfig cs = Config.CloudSources[i];
                    if (cs != null && string.Equals(cs.Id, updated.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        // A different tag/query selection means the old cache
                        // no longer matches what the user asked for: it must
                        // not keep winning rotation until it is consumed.
                        criteriaChanged = cs.Kind != updated.Kind
                            || !string.Equals(cs.Query ?? "", updated.Query ?? "", StringComparison.Ordinal)
                            || !string.Equals(cs.Categories ?? "", updated.Categories ?? "", StringComparison.Ordinal)
                            || !string.Equals(cs.Tags ?? "", updated.Tags ?? "", StringComparison.Ordinal);
                        Config.CloudSources[i] = updated;
                        found = true;
                        break;
                    }
                }
                if (!found) return false;
                CloudSourceState st = NewState(updated);
                st.Status = updated.Enabled ? CloudSourceStatus.Retry : CloudSourceStatus.Disabled;
                states[updated.Id] = st;
            }
            if (criteriaChanged)
            {
                CancelCurrentIfSource(updated.Id);
                int ignored;
                cache.PurgeSourceEntries(updated.Id, out ignored);
            }
            if (updated.Enabled) EnsureWorker();
            Wake();
            RaiseChanged();
            return true;
        }

        public bool SetEnabled(string sourceId, bool enabled)
        {
            CloudSourceConfig target = null;
            lock (configSync)
            {
                CloudSourceConfig cs = Config.FindCloudSource(sourceId);
                if (cs == null) return false;
                cs.Enabled = enabled;
                target = cs;
                CloudSourceState st;
                if (!states.TryGetValue(sourceId, out st))
                {
                    st = NewState(cs);
                    states[sourceId] = st;
                }
                st.Status = enabled ? CloudSourceStatus.Retry : CloudSourceStatus.Disabled;
                st.NextRetryUtc = enabled ? DateTime.MinValue : DateTime.MaxValue;
                st.FailureCount = 0;
                st.LastError = "";
            }
            if (!enabled) CancelCurrentIfSource(sourceId);
            else EnsureWorker();
            Wake();
            RaiseChanged();
            return target != null;
        }

        public bool Unsubscribe(string sourceId)
        {
            bool removed = false;
            lock (configSync)
            {
                for (int i = Config.CloudSources.Count - 1; i >= 0; i--)
                {
                    CloudSourceConfig cs = Config.CloudSources[i];
                    if (cs != null && string.Equals(cs.Id, sourceId, StringComparison.OrdinalIgnoreCase))
                    {
                        Config.CloudSources.RemoveAt(i);
                        removed = true;
                    }
                }
                states.Remove(sourceId);
            }
            if (!removed) return false;
            CancelCurrentIfSource(sourceId);
            int ignored;
            cache.RemoveSource(sourceId, out ignored);
            Wake();
            RaiseChanged();
            return true;
        }

        public void NotifyEditedOrEnabled(string sourceId)
        {
            lock (configSync)
            {
                CloudSourceState st;
                if (states.TryGetValue(sourceId, out st))
                {
                    st.Status = CloudSourceStatus.Retry;
                    st.NextRetryUtc = DateTime.MinValue;
                    st.FailureCount = 0;
                    st.LastError = "";
                }
            }
            EnsureWorker();
            Wake();
            RaiseChanged();
        }

        public void Start()
        {
            if (HasEnabledCloudSources) EnsureWorker();
        }

        private void EnsureWorker()
        {
            lock (stateSync)
            {
                if (disposed) return;
                if (worker != null && !worker.IsCompleted) return;
                workerCts = new CancellationTokenSource();
                CancellationToken ct = workerCts.Token;
                worker = Task.Run(delegate { WorkerLoop(ct); });
            }
        }

        public void Dispose()
        {
            CancellationTokenSource cts;
            Task w;
            lock (stateSync)
            {
                if (disposed) return;
                disposed = true;
                cts = workerCts;
                w = worker;
            }
            try { lock (cancelSync) { if (currentDownloadCts != null) currentDownloadCts.Cancel(); } } catch { }
            try { if (cts != null) cts.Cancel(); } catch { }
            try { wake.Set(); } catch { }
            try { if (w != null && w.Id != Task.CurrentId) w.Wait(2000); } catch { }
            try { if (cts != null) cts.Dispose(); } catch { }
        }

        public void Wake()
        {
            try { if (!disposed) wake.Set(); } catch { }
        }

        private void RaiseChanged()
        {
            Action h = StateChanged;
            if (h != null) try { h(); } catch { }
        }

        private void CancelCurrentIfSource(string sourceId)
        {
            lock (cancelSync)
            {
                if (currentDownloadCts != null
                    && string.Equals(currentDownloadSourceId, sourceId, StringComparison.OrdinalIgnoreCase))
                {
                    try { currentDownloadCts.Cancel(); } catch { }
                }
            }
        }

        private void WorkerLoop(CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    wake.Reset();
                    bool didWork = false;
                    try
                    {
                        didWork = ProcessOne(ct);
                    }
                    catch (OperationCanceledException)
                    {
                        if (ct.IsCancellationRequested) break;
                    }
                    catch (Exception ex)
                    {
                        try { Log.Write("cloud: worker error " + ex.GetType().Name); } catch { }
                    }
                    if (didWork) continue;
                    int waitMs = ComputeWaitMs();
                    try
                    {
                        if (waitMs <= 0) continue;
                        wake.Wait(waitMs, ct);
                    }
                    catch (OperationCanceledException) { break; }
                }
            }
            catch { }
            finally
            {
                try { wake.Reset(); } catch { }
            }
        }

        private int ComputeWaitMs()
        {
            DateTime now = CloudClock.UtcNow;
            long best = long.MaxValue;
            lock (configSync)
            {
                foreach (CloudSourceConfig cs in Config.CloudSources)
                {
                    if (cs == null || !cs.Enabled) continue;
                    CloudSourceState st;
                    if (!states.TryGetValue(cs.Id, out st)) continue;
                    if (st.Status == CloudSourceStatus.Retry || st.Status == CloudSourceStatus.RateLimited)
                    {
                        if (st.NextRetryUtc == DateTime.MinValue) return 0;
                        long ms = (long)(st.NextRetryUtc - now).TotalMilliseconds;
                        if (ms < 0) ms = 0;
                        if (ms < best) best = ms;
                    }
                }
            }
            if (best == long.MaxValue) return 5000;
            if (best > 60000) best = 60000;
            if (best <= 0) return 1;
            return (int)Math.Min(int.MaxValue, best);
        }

        private int FreshCountFor(string sourceId)
        {
            int n = 0;
            foreach (CloudCacheEntry e in cache.Snapshot())
            {
                if (e.Retired) continue;
                if (!string.Equals(e.SourceId, sourceId, StringComparison.OrdinalIgnoreCase)) continue;
                if (e.State == CloudCacheState.Fresh) n++;
            }
            return n;
        }

        private int LatestReadyCountFor(string sourceId)
        {
            int n = 0;
            foreach (CloudCacheEntry e in cache.Snapshot())
            {
                if (e.Retired) continue;
                if (!string.Equals(e.SourceId, sourceId, StringComparison.OrdinalIgnoreCase)) continue;
                n++;
            }
            return n;
        }

        private bool ProcessOne(CancellationToken ct)
        {
            List<CloudSourceConfig> sources;
            lock (configSync)
            {
                sources = new List<CloudSourceConfig>();
                foreach (CloudSourceConfig cs in Config.CloudSources)
                {
                    if (cs == null) continue;
                    CloudSourceConfig c = new CloudSourceConfig();
                    c.Id = cs.Id; c.Kind = cs.Kind; c.Query = cs.Query;
                    c.Categories = cs.Categories; c.Enabled = cs.Enabled;
                    c.Tags = cs.Tags;
                    sources.Add(c);
                }
            }
            if (sources.Count == 0) return false;
            int start = 0;
            lock (stateSync) { start = roundRobin; }
            DateTime now = CloudClock.UtcNow;
            for (int off = 0; off < sources.Count; off++)
            {
                int idx = (start + off) % sources.Count;
                CloudSourceConfig cs = sources[idx];
                CloudSourceState st;
                lock (configSync) { states.TryGetValue(cs.Id, out st); }
                if (st == null) continue;
                if (!cs.Enabled)
                {
                    SetState(cs.Id, CloudSourceStatus.Disabled, DateTime.MaxValue, st.FailureCount, st.LastError);
                    continue;
                }
                int fresh = FreshCountFor(cs.Id);
                if (fresh >= CloudRules.FreshRefillBelow)
                {
                    if (st.Status == CloudSourceStatus.Fetching || st.Status == CloudSourceStatus.Retry
                        || st.Status == CloudSourceStatus.Ready)
                        SetState(cs.Id, CloudSourceStatus.Ready, DateTime.MinValue, 0, "");
                    continue;
                }
                if (st.Status == CloudSourceStatus.InvalidKey || st.Status == CloudSourceStatus.Empty
                    || st.Status == CloudSourceStatus.CacheFull) continue;
                if ((st.Status == CloudSourceStatus.Retry || st.Status == CloudSourceStatus.RateLimited)
                    && st.NextRetryUtc != DateTime.MinValue && now < st.NextRetryUtc) continue;
                lock (stateSync) { roundRobin = (idx + 1) % sources.Count; }
                SetState(cs.Id, CloudSourceStatus.Fetching, DateTime.MinValue, st.FailureCount, "");
                try
                {
                    FetchForSource(cs, ct);
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) throw;
                    // A cleanup/unsubscribe/disable canceled the in-flight
                    // download. Re-evaluate on the next wake without backoff.
                    CloudSourceState cur;
                    lock (configSync) { states.TryGetValue(cs.Id, out cur); }
                    if (cur != null && cur.Status == CloudSourceStatus.Fetching)
                        SetState(cs.Id, CloudSourceStatus.Retry, CloudClock.UtcNow, cur.FailureCount, "");
                }
                return true;
            }
            return false;
        }

        private void SetState(string sourceId, CloudSourceStatus status, DateTime nextRetryUtc,
            int failures, string lastError)
        {
            bool changed = false;
            lock (configSync)
            {
                CloudSourceState st;
                if (!states.TryGetValue(sourceId, out st)) return;
                if (st.Status != status || st.NextRetryUtc != nextRetryUtc
                    || st.FailureCount != failures
                    || !string.Equals(st.LastError ?? "", lastError ?? "", StringComparison.Ordinal))
                    changed = true;
                st.Status = status;
                st.NextRetryUtc = nextRetryUtc;
                st.FailureCount = failures;
                st.LastError = lastError ?? "";
            }
            if (changed) RaiseChanged();
        }

        private TimeSpan RetryDelay(int failures)
        {
            TimeSpan? over = TestHooks.CloudRetryDelayOverride;
            if (over.HasValue) return over.Value;
            int idx = Math.Max(0, Math.Min(CloudRules.Backoff.Length - 1, failures - 1));
            return CloudRules.Backoff[idx];
        }

        private void HandleSourceFailure(CloudSourceConfig cs, CloudFetchException ex)
        {
            // 401: stop requesting until edited/re-enabled; cache stays usable.
            if (ex.StatusCode == 401)
            {
                SetState(cs.Id, CloudSourceStatus.InvalidKey, DateTime.MinValue, 1, "unauthorized");
                return;
            }
            CloudSourceState st;
            lock (configSync) { states.TryGetValue(cs.Id, out st); }
            int failures = st == null ? 0 : st.FailureCount;
            failures++;
            DateTime now = CloudClock.UtcNow;
            if (ex.StatusCode == 429)
            {
                TimeSpan delay = ex.RetryAfter ?? RetryDelay(failures);
                if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
                if (delay > TimeSpan.FromHours(24)) delay = TimeSpan.FromHours(24);
                SetState(cs.Id, CloudSourceStatus.RateLimited, now + delay, failures, "rate_limited");
            }
            else
            {
                TimeSpan delay = RetryDelay(failures);
                SetState(cs.Id, CloudSourceStatus.Retry, now + delay, failures, ex.Reason ?? "network");
            }
            try { Log.Write("cloud: fetch failed " + cs.KindKey + " status=" + ex.StatusCode + " reason=" + ex.Reason); } catch { }
        }

        private ICloudAdapter AdapterFor(CloudKind kind)
        {
            ICloudAdapter a;
            return adapters.TryGetValue(kind.ToString(), out a) ? a : null;
        }

        // True while the snapshot still matches the live config, so results
        // from a search started before an edit are never cached under new tags.
        private bool SourceStillCurrent(CloudSourceConfig cs)
        {
            lock (configSync)
            {
                CloudSourceConfig cur = Config.FindCloudSource(cs.Id);
                if (cur == null || !cur.Enabled) return false;
                return cur.Kind == cs.Kind
                    && string.Equals(cur.Query ?? "", cs.Query ?? "", StringComparison.Ordinal)
                    && string.Equals(cur.Categories ?? "", cs.Categories ?? "", StringComparison.Ordinal)
                    && string.Equals(cur.Tags ?? "", cs.Tags ?? "", StringComparison.Ordinal);
            }
        }

        private void FetchForSource(CloudSourceConfig cs, CancellationToken ct)
        {
            ICloudAdapter adapter = AdapterFor(cs.Kind);
            if (adapter == null)
            {
                HandleSourceFailure(cs, new CloudFetchException("adapter_missing", 0, null, "adapter missing"));
                return;
            }
            string apiKey = cs.Kind == CloudKind.Wallhaven ? ResolveWallhavenKey(out bool ignored) : "";
            int targetWidth = 1920;
            try
            {
                if (targetWidthProvider != null)
                {
                    int w = targetWidthProvider();
                    if (w > 0) targetWidth = CloudRules.TargetWidthFor(w);
                }
            }
            catch { }
            List<CloudCandidate> candidates;
            DateTime started = CloudClock.UtcNow;
            try
            {
                ct.ThrowIfCancellationRequested();
                candidates = adapter.Search(cs, apiKey, targetWidth) ?? new List<CloudCandidate>();
            }
            catch (CloudFetchException ex)
            {
                if (!SourceStillCurrent(cs)) return;
                HandleSourceFailure(cs, ex);
                return;
            }
            catch (JsonException)
            {
                if (!SourceStillCurrent(cs)) return;
                HandleSourceFailure(cs, new CloudFetchException("bad_json", 0, null, "bad json"));
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                if (!SourceStillCurrent(cs)) return;
                HandleSourceFailure(cs, new CloudFetchException(ex.GetType().Name, 0, null, "search error"));
                return;
            }

            // The user may have edited the tags/query while the search was in
            // flight; those candidates belong to the old criteria, so drop them.
            if (!SourceStillCurrent(cs)) return;

            int fresh = FreshCountFor(cs.Id);
            bool downloadedAny = false;
            try
            {
                foreach (CloudCandidate c in candidates)
                {
                    if (fresh >= CloudRules.FreshTarget) break;
                    ct.ThrowIfCancellationRequested();
                    if (!SourceStillCurrent(cs)) return;
                    if (c == null || string.IsNullOrEmpty(c.WorkId)) continue;
                    if (!CloudRules.IsLandscapeQualified(c.Width, c.Height)) continue;
                    string kindKey = cs.Kind == CloudKind.Wallhaven ? "wallhaven" : "commons";
                    if (hidden.IsHidden("", null, kindKey, c.WorkId)) continue;
                    if (cache.HasWorkOrSkipped(cs.Id, c.WorkId)) continue;
                    if (c.FileSizeBytes.HasValue)
                    {
                        string pre = CloudRules.RejectReason(c.FileSizeBytes.Value, c.MinimalQualified);
                        if (pre != null)
                        {
                            cache.MarkSkipped(cs.Id, c.WorkId, pre);
                            continue;
                        }
                    }

                    long reservation = 0;
                    long reserveBytes = TestHooks.CloudReserveBytesOverride ?? CloudRules.ExtendedMaxBytes;
                    if (!cache.TryReserve(reserveBytes, out reservation))
                    {
                        SetState(cs.Id, CloudSourceStatus.CacheFull, DateTime.MinValue, 0, "cache_full");
                        return;
                    }
                    string part = null;
                    CancellationTokenSource dlCts = null;
                    try
                    {
                        part = cache.PartPath(cs.Id);
                        dlCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        lock (cancelSync) { currentDownloadCts = dlCts; currentDownloadSourceId = cs.Id; }
                        DateTime t0 = CloudClock.UtcNow;
                        CloudDownloadResult dl = DownloadCandidate(c, part, dlCts.Token);
                        int iw, ih;
                        if (!ThumbCache.TryGetSourceSize(part, out iw, out ih)
                            || !CloudRules.IsLandscapeQualified(iw, ih)
                            || !ThumbCache.SourceSizeAllowed(iw, ih))
                        {
                            throw new CloudFetchException("bad_image", 0, null, "bad image");
                        }
                        if (hidden.IsHidden("", dl.Sha256, kindKey, c.WorkId))
                        {
                            try { File.Delete(part); } catch { }
                            continue;
                        }
                        ulong visualHash = ThumbCache.PerceptualHash(part);
                        if (visualHash != 0
                            && cache.HasSimilarVisual(visualHash, CloudRules.SimilarVisualDistance))
                        {
                            try { File.Delete(part); } catch { }
                            part = null;
                            cache.MarkSkipped(cs.Id, c.WorkId, "similar");
                            continue;
                        }
                        CloudCacheEntry entry = cache.CompleteDownload(cs.Id, c.Kind, c, dl, part, visualHash);
                        part = null;
                        fresh++;
                        downloadedAny = true;
                        long elapsed = (long)Math.Max(0, (CloudClock.UtcNow - t0).TotalMilliseconds);
                        try
                        {
                            Log.Write("cloud: cached " + kindKey + "/" + c.WorkId + " bytes=" + dl.Bytes
                                + " ms=" + elapsed);
                        }
                        catch { }
                    }
                    catch (CloudFetchException ex)
                    {
                        if (part != null) try { if (File.Exists(part)) File.Delete(part); } catch { }
                        if (ex.StatusCode == 429)
                        {
                            HandleSourceFailure(cs, ex);
                            return;
                        }
                        if (ex.StatusCode == 401)
                        {
                            HandleSourceFailure(cs, ex);
                            return;
                        }
                        if (IsCandidateReject(ex.Reason))
                        {
                            cache.MarkSkipped(cs.Id, c.WorkId, ex.Reason);
                            continue;
                        }
                        HandleSourceFailure(cs, ex);
                        return;
                    }
                    catch (OperationCanceledException)
                    {
                        if (part != null) try { if (File.Exists(part)) File.Delete(part); } catch { }
                        throw;
                    }
                    catch (Exception ex)
                    {
                        if (part != null) try { if (File.Exists(part)) File.Delete(part); } catch { }
                        HandleSourceFailure(cs, new CloudFetchException(ex.GetType().Name, 0, null, "download error"));
                        return;
                    }
                    finally
                    {
                        lock (cancelSync)
                        {
                            if (ReferenceEquals(currentDownloadCts, dlCts))
                            {
                                currentDownloadCts = null;
                                currentDownloadSourceId = "";
                            }
                        }
                        if (dlCts != null) try { dlCts.Dispose(); } catch { }
                        cache.ReleaseReservation(reservation);
                    }
                }
            }
            finally
            {
                long ms = (long)Math.Max(0, (CloudClock.UtcNow - started).TotalMilliseconds);
                lock (configSync)
                {
                    CloudSourceState st;
                    if (states.TryGetValue(cs.Id, out st)) st.LastFetchMs = ms;
                }
            }

            fresh = FreshCountFor(cs.Id);
            if (fresh >= CloudRules.FreshRefillBelow)
            {
                // Fresh 3 or 4: normal ready. Hysteresis means 3 stays ready
                // until consumption drops it below 3 and triggers refill to 4.
                if (fresh >= CloudRules.FreshRefillBelow)
                    SetState(cs.Id, CloudSourceStatus.Ready, DateTime.MinValue, 0, "");
                return;
            }
            if (downloadedAny)
            {
                // Some candidates were fetched but the page ran out; retry once
                // with backoff rather than hammering the same first page.
                HandleSourceFailure(cs, new CloudFetchException("exhausted", 0, null, "exhausted"));
                return;
            }
            SetState(cs.Id, CloudSourceStatus.Empty, DateTime.MinValue, 0, "empty");
        }

        private static bool IsCandidateReject(string reason)
        {
            switch (reason)
            {
                case "over10mb":
                case "over15mb":
                case "bad_image":
                case "not_image":
                case "empty":
                    return true;
            }
            return false;
        }

        private CloudDownloadResult DownloadCandidate(CloudCandidate c, string partPath, CancellationToken ct)
        {
            // Test seam: fake catalog supplies a local fixture instead of a
            // network response. Still enforces size, hash and image validation.
            if (c.TestLocalPath != null)
            {
                if (!string.IsNullOrEmpty(c.TestDownloadError))
                {
                    string err = c.TestDownloadError;
                    if (err == "unauthorized") throw new CloudFetchException(err, 401, null, err);
                    if (err == "rate_limited") throw new CloudFetchException(err, 429, TimeSpan.FromSeconds(1), err);
                    if (err == "server") throw new CloudFetchException(err, 503, null, err);
                    throw new CloudFetchException(err, 0, null, err);
                }
                string src = c.TestLocalPath;
                long actual = new FileInfo(src).Length;
                long declared = c.TestDeclaredSize.HasValue ? c.TestDeclaredSize.Value : actual;
                string pre = c.TestSkipDeclaredCheck ? null : CloudRules.RejectReason(declared, c.MinimalQualified);
                if (pre != null) throw new CloudFetchException(pre, 413, null, pre);
                long max = c.MinimalQualified ? CloudRules.ExtendedMaxBytes : CloudRules.PreferredMaxBytes;
                string dir = Path.GetDirectoryName(partPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                long total = 0;
                using (SHA256 sha = SHA256.Create())
                using (FileStream input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[65536];
                    int n;
                    while ((n = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        total += n;
                        if (total > max)
                            throw new CloudFetchException(total > CloudRules.ExtendedMaxBytes ? "over15mb" : "over10mb",
                                413, null, "test stream size rejected");
                        fs.Write(buf, 0, n);
                        sha.TransformBlock(buf, 0, n, null, 0);
                    }
                    fs.Flush(true);
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    string post = CloudRules.RejectReason(total, c.MinimalQualified);
                    if (post != null) throw new CloudFetchException(post, 413, null, post);
                    CloudDownloadResult r = new CloudDownloadResult();
                    r.Bytes = total;
                    r.Sha256 = Convert.ToHexString(sha.Hash).ToLowerInvariant();
                    string ext = Path.GetExtension(src).ToLowerInvariant();
                    r.Extension = ext == ".png" || ext == ".jpeg" || ext == ".webp" ? ext : ".jpg";
                    return r;
                }
            }
            return CloudHttp.DownloadToPart(c.Kind, c.ImageUrl, partPath, c.MinimalQualified, ct);
        }

        public CloudRuntimeInfo InfoFor(string sourceId)
        {
            CloudRuntimeInfo info = new CloudRuntimeInfo();
            info.SourceId = sourceId;
            info.FreshCount = FreshCountFor(sourceId);
            info.ReadyCount = LatestReadyCountFor(sourceId);
            lock (configSync)
            {
                CloudSourceState st;
                if (states.TryGetValue(sourceId, out st))
                {
                    info.Status = st.Status;
                    info.NextRetryUtc = st.NextRetryUtc == DateTime.MinValue || st.NextRetryUtc == DateTime.MaxValue
                        ? (DateTime?)null : st.NextRetryUtc;
                    info.FailureCount = st.FailureCount;
                    info.LastError = st.LastError ?? "";
                    info.LastFetchMs = st.LastFetchMs > 0 ? st.LastFetchMs.ToString() : "";
                }
            }
            return info;
        }

        public List<CloudRuntimeInfo> AllInfo()
        {
            List<CloudRuntimeInfo> list = new List<CloudRuntimeInfo>();
            foreach (CloudSourceConfig cs in Sources()) list.Add(InfoFor(cs.Id));
            return list;
        }

        // Called after a wallpaper actually landed. Marks the cloud entry as
        // consumed, updates the current-display protection set and wakes the
        // single prefetch worker. Never touches the network itself.
        public void OnApplied(string appliedPath, IEnumerable<string> allCurrentPaths)
        {
            cache.SetCurrent(allCurrentPaths);
            CloudCacheEntry e = cache.FindByPath(appliedPath);
            if (e != null)
            {
                cache.MarkConsumed(appliedPath);
                RaiseChanged();
            }
            PurgeHiddenNonCurrent();
            cache.ReclaimRetired();
            Wake();
        }

        public void PurgeHiddenNonCurrent()
        {
            foreach (CloudCacheEntry e in cache.Snapshot())
            {
                string full = e.FullPath(cache.Root);
                if (!hidden.IsHidden(full, e.Sha256, e.SourceKind, e.WorkId)) continue;
                cache.DeleteIfNotCurrentOrPinned(full);
            }
        }

        public void SyncCurrentPaths(IEnumerable<string> allCurrentPaths)
        {
            cache.SetCurrent(allCurrentPaths);
        }

        public List<string> FreshRotationPaths()
        {
            return FreshRotationPaths(null);
        }

        // Same as FreshRotationPaths, optionally narrowed to a set of source
        // ids (per-display cloud bindings). Null means every enabled source.
        public List<string> FreshRotationPaths(ICollection<string> onlySourceIds)
        {
            List<string> r = new List<string>();
            if (Config.ManualPicked.Count > 0) return r;
            HashSet<string> enabled = EnabledSourceIds(onlySourceIds);
            if (enabled.Count == 0) return r;
            foreach (CloudCacheEntry e in cache.Snapshot())
            {
                if (e.Retired || e.State != CloudCacheState.Fresh) continue;
                if (!enabled.Contains(e.SourceId)) continue;
                string full = e.FullPath(cache.Root);
                if (!File.Exists(full)) continue;
                if (hidden.IsHidden(full, e.Sha256, e.SourceKind, e.WorkId)) continue;
                r.Add(full);
            }
            return r;
        }

        // Used only when local + fresh cloud candidates are empty. Returns
        // already-seen cache entries oldest-used first so a single-source offline
        // setup can still cycle its cached pictures.
        public List<string> ConsumedFallbackPaths()
        {
            return ConsumedFallbackPaths(null);
        }

        public List<string> ConsumedFallbackPaths(ICollection<string> onlySourceIds)
        {
            List<string> r = new List<string>();
            if (Config.ManualPicked.Count > 0) return r;
            HashSet<string> enabled = EnabledSourceIds(onlySourceIds);
            if (enabled.Count == 0) return r;
            List<CloudCacheEntry> entries = new List<CloudCacheEntry>();
            foreach (CloudCacheEntry e in cache.Snapshot())
            {
                if (e.Retired || e.State != CloudCacheState.Consumed) continue;
                if (!enabled.Contains(e.SourceId)) continue;
                string full = e.FullPath(cache.Root);
                if (!File.Exists(full)) continue;
                if (hidden.IsHidden(full, e.Sha256, e.SourceKind, e.WorkId)) continue;
                entries.Add(e);
            }
            entries.Sort(delegate (CloudCacheEntry a, CloudCacheEntry b)
            {
                int c = a.LastUsedTicks.CompareTo(b.LastUsedTicks);
                return c != 0 ? c : string.Compare(a.RelPath, b.RelPath, StringComparison.OrdinalIgnoreCase);
            });
            foreach (CloudCacheEntry e in entries) r.Add(e.FullPath(cache.Root));
            return r;
        }

        private HashSet<string> EnabledSourceIds(ICollection<string> onlySourceIds)
        {
            HashSet<string> allow = null;
            if (onlySourceIds != null)
            {
                allow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string id in onlySourceIds)
                    if (!string.IsNullOrEmpty(id)) allow.Add(id);
            }
            HashSet<string> enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (CloudSourceConfig cs in Sources())
            {
                if (!cs.Enabled) continue;
                if (allow != null && !allow.Contains(cs.Id)) continue;
                enabled.Add(cs.Id);
            }
            return enabled;
        }

        public bool IsCloudPath(string path)
        {
            return cache.FindByPath(path) != null;
        }

        public bool IsHiddenPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            CloudCacheEntry e = cache.FindByPath(path);
            if (e != null)
                return hidden.IsHidden(e.FullPath(cache.Root), e.Sha256, e.SourceKind, e.WorkId);
            return hidden.IsHidden(path);
        }

        public string AttributionForPath(string path)
        {
            CloudCacheEntry e = cache.FindByPath(path);
            if (e == null) return "";
            return CloudRules.AttributionLine(e.SourceKind, e.Author, e.LicenseName);
        }

        // Effective "published or fallback download" time for sort order.
        public long SortTicksForPath(string path)
        {
            CloudCacheEntry e = cache.FindByPath(path);
            if (e == null) return 0;
            return e.PublishedTicks > 0 ? e.PublishedTicks : e.DownloadedTicks;
        }

        public long ClearCache()
        {
            lock (cancelSync)
            {
                if (currentDownloadCts != null)
                {
                    try { currentDownloadCts.Cancel(); } catch { }
                }
            }
            int removed, kept;
            long freed = cache.ClearCache(out removed, out kept);
            // CacheFull is recoverable: clearing space re-arms affected sources.
            lock (configSync)
            {
                foreach (CloudSourceState st in states.Values)
                {
                    if (st.Status == CloudSourceStatus.CacheFull)
                    {
                        st.Status = CloudSourceStatus.Retry;
                        st.NextRetryUtc = DateTime.MinValue;
                        st.FailureCount = 0;
                        st.LastError = "";
                    }
                }
            }
            if (HasEnabledCloudSources) EnsureWorker();
            Wake();
            RaiseChanged();
            return freed;
        }

        public bool HideCloudPath(string path, out HiddenRecord record)
        {
            record = null;
            CloudCacheEntry e = cache.FindByPath(path);
            if (e == null) return false;
            record = hidden.AddCloud(e);
            if (cache.IsPinned(path)) return true;
            cache.DeleteIfNotCurrentOrPinned(path);
            RaiseChanged();
            return true;
        }
    }
}
