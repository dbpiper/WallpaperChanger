using System;
using System.Collections.Generic;

namespace WallpaperChanger
{
    // Test-only in-memory feed. It implements the same ICloudAdapter seam as
    // the real adapters, while downloads are served from sandbox fixtures so
    // the full cache/validation/scheduler path runs without any network.
    internal sealed class FakeCloudFeed
    {
        public string Failure = "";
        public List<CloudCandidate> Items = new List<CloudCandidate>();
    }

    internal static class TestCloudCatalog
    {
        private static readonly object sync = new object();
        private static readonly Dictionary<CloudKind, FakeCloudFeed> feeds = new Dictionary<CloudKind, FakeCloudFeed>();

        static TestCloudCatalog()
        {
            Reset();
        }

        public static IEnumerable<ICloudAdapter> Adapters
        {
            get
            {
                return new ICloudAdapter[]
                {
                    new FakeCloudAdapter(CloudKind.Commons),
                    new FakeCloudAdapter(CloudKind.Nasa),
                    new FakeCloudAdapter(CloudKind.Wallhaven)
                };
            }
        }

        public static void Reset()
        {
            lock (sync)
            {
                feeds.Clear();
                foreach (CloudKind k in new CloudKind[] { CloudKind.Commons, CloudKind.Nasa, CloudKind.Wallhaven })
                    feeds[k] = new FakeCloudFeed();
            }
        }

        public static void SetFeed(CloudKind kind, string failure, List<CloudCandidate> items)
        {
            lock (sync)
            {
                FakeCloudFeed f = new FakeCloudFeed();
                f.Failure = failure ?? "";
                if (items != null) f.Items.AddRange(items);
                feeds[kind] = f;
            }
        }

        public static FakeCloudFeed Get(CloudKind kind)
        {
            lock (sync)
            {
                FakeCloudFeed f;
                if (!feeds.TryGetValue(kind, out f)) return new FakeCloudFeed();
                FakeCloudFeed copy = new FakeCloudFeed();
                copy.Failure = f.Failure;
                copy.Items.AddRange(f.Items);
                return copy;
            }
        }
    }

    internal sealed class FakeCloudAdapter : ICloudAdapter
    {
        private readonly CloudKind kind;
        public FakeCloudAdapter(CloudKind kind) { this.kind = kind; }
        public CloudKind Kind { get { return kind; } }

        public List<CloudCandidate> Search(CloudSourceConfig source, string apiKey, int targetWidth)
        {
            FakeCloudFeed feed = TestCloudCatalog.Get(kind);
            switch (feed.Failure)
            {
                case "empty":
                    return new List<CloudCandidate>();
                case "offline":
                    throw new CloudFetchException("offline", 0, null, "offline");
                case "unauthorized":
                    throw new CloudFetchException("unauthorized", 401, null, "unauthorized");
                case "rate_limited":
                    throw new CloudFetchException("rate_limited", 429, TimeSpan.FromSeconds(1), "rate limited");
                case "server":
                    throw new CloudFetchException("http_503", 503, null, "server");
                case "bad_json":
                    throw new System.Text.Json.JsonException("bad json");
            }
            return feed.Items;
        }
    }
}
