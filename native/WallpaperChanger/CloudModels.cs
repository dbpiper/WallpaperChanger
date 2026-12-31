using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WallpaperChanger
{
    internal enum CloudKind
    {
        Commons,
        Wallhaven
    }

    internal enum CloudCacheState
    {
        Fresh,
        Consumed
    }

    internal enum CloudSourceStatus
    {
        Disabled,
        Fetching,
        Ready,
        Retry,
        RateLimited,
        InvalidKey,
        Empty,
        CacheFull
    }

    // Curated tag set shared by the one-page subscription dialog. Tokens are
    // locale-independent; each source maps them to its own search syntax.
    // Adding a tag only needs a token here, its Loc labels and its per-source
    // keywords below.
    internal static class CloudTopics
    {
        public const string Popular = "popular";
        public const string Nature = "nature";
        public const string Animals = "animals";
        public const string Astronomy = "astronomy";
        public const string Architecture = "architecture";
        public const string City = "city";
        public const string Ocean = "ocean";
        public const string Flowers = "flowers";

        public static readonly string[] Tokens = {
            Popular, Nature, Animals, Astronomy, Architecture, City, Ocean, Flowers
        };

        public static bool IsToken(string token)
        {
            foreach (string t in Tokens)
                if (t == token) return true;
            return false;
        }

        // Keep only known tokens, de-duplicated, in canonical display order.
        public static string Normalize(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            List<string> picked = new List<string>();
            foreach (string t in Tokens)
            {
                if (Contains(raw, t)) picked.Add(t);
            }
            return string.Join(" ", picked.ToArray());
        }

        public static bool Has(string normalized, string token)
        {
            if (string.IsNullOrEmpty(normalized) || string.IsNullOrEmpty(token)) return false;
            return Contains(normalized, token);
        }

        private static bool Contains(string raw, string token)
        {
            string[] words = raw.Split(new char[] { ' ', '\t', '\r', '\n', ',', ';', '|' },
                StringSplitOptions.RemoveEmptyEntries);
            foreach (string w in words)
                if (string.Equals(w, token, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static string Label(string token)
        {
            return Loc.T("cloud.tag." + token);
        }

        // Maps the chosen tags to the actual search string each adapter sends.
        public static string BuildQuery(CloudKind kind, string normalizedTags)
        {
            string tags = Normalize(normalizedTags);
            if (tags.Length == 0) return "";
            List<string> parts = new List<string>();
            if (kind == CloudKind.Commons)
            {
                // Each tag is its own Commons search (CirrusSearch cannot OR
                // two deepcat filters); the adapter interleaves the pages.
                // "popular" means featured pictures (empty query) and only
                // applies when it is the sole tag.
                return string.Join(" | ", CommonsQueries(tags).ToArray());
            }
            if (Has(tags, Nature)) AddUnique(parts, "nature | landscape");
            if (Has(tags, Animals)) AddUnique(parts, "animals");
            if (Has(tags, Astronomy)) AddUnique(parts, "astronomy | nebula | galaxy | astrophotography");
            if (Has(tags, Architecture)) AddUnique(parts, "architecture");
            if (Has(tags, City)) AddUnique(parts, "city | cityscape");
            if (Has(tags, Ocean)) AddUnique(parts, "ocean | sea");
            if (Has(tags, Flowers)) AddUnique(parts, "flowers | flower");
            return string.Join(" | ", parts.ToArray());
        }

        // Commons tag -> CirrusSearch expression. deepcat:"Quality images of
        // <subject>" keeps results inside the curated quality pool for that
        // subject (plain keyword search matched malls named "Galaxy" etc.);
        // architecture and flowers use the Quality_images keyword filter.
        // Returns an empty list for "popular" (Featured pictures, no query).
        public static List<string> CommonsQueries(string normalizedTags)
        {
            List<string> parts = new List<string>();
            string tags = Normalize(normalizedTags);
            if (Has(tags, Nature)) AddUnique(parts, "deepcat:\"Quality images of landscapes\"");
            if (Has(tags, Animals)) AddUnique(parts, "deepcat:\"Quality images of animals\"");
            if (Has(tags, Astronomy)) AddUnique(parts, "deepcat:\"Quality images of astronomy\"");
            if (Has(tags, Architecture)) AddUnique(parts, "incategory:\"Quality_images\" architecture");
            if (Has(tags, City)) AddUnique(parts, "deepcat:\"Quality images of cityscapes\"");
            if (Has(tags, Ocean)) AddUnique(parts, "deepcat:\"Quality images of oceans\"");
            if (Has(tags, Flowers)) AddUnique(parts, "deepcat:\"Quality images of flowers\"");
            return parts;
        }

        public static string CategoriesFor(CloudKind kind)
        {
            // Wallhaven subscriptions use the general SFW category: broad
            // photography and digital art without the anime/people feeds that
            // produced off-theme results for tags like astronomy.
            return "100";
        }

        // Old P2 subscriptions only stored a free-form query. Map recognizable
        // words back onto the curated tags so the unified dialog can backfill.
        public static string InferLegacy(CloudKind kind, string query)
        {
            string q = (query ?? "").Trim().ToLowerInvariant();
            if (kind == CloudKind.Commons && q.Length == 0) return Popular;
            List<string> picked = new List<string>();
            if (q.Contains("animal") || q.Contains("动物") || q.Contains("動物")) picked.Add(Animals);
            if (q.Contains("astronom") || q.Contains("space") || q.Contains("nebula") || q.Contains("galaxy")
                || q.Contains("宇宙") || q.Contains("太空") || q.Contains("星"))
                picked.Add(Astronomy);
            if (q.Contains("nature") || q.Contains("landscape") || q.Contains("mountain") || q.Contains("自然")
                || q.Contains("山") || q.Contains("森林"))
                picked.Add(Nature);
            if (q.Contains("architect") || q.Contains("building") || q.Contains("建筑") || q.Contains("建築"))
                picked.Add(Architecture);
            if (q.Contains("city") || q.Contains("城市") || q.Contains("都市"))
                picked.Add(City);
            if (q.Contains("ocean") || q.Contains("sea") || q.Contains("海洋") || q.Contains("海"))
                picked.Add(Ocean);
            if (q.Contains("flower") || q.Contains("花卉") || q.Contains("花"))
                picked.Add(Flowers);
            if (picked.Count == 0) picked.Add(Popular);
            return Normalize(string.Join(" ", picked.ToArray()));
        }

        private static void AddUnique(List<string> list, string value)
        {
            if (!list.Contains(value)) list.Add(value);
        }
    }

    // One subscription. Only user-visible choices live here; the Wallhaven key
    // is stored separately as DPAPI ciphertext and never enters this object's
    // serialized form.
    internal sealed class CloudSourceConfig
    {
        public string Id = "";
        public CloudKind Kind = CloudKind.Commons;
        public string Query = "";       // derived search query (Commons tag list / Wallhaven tags)
        public string Categories = "100"; // Wallhaven bits: general/anime/people
        public bool Enabled = true;
        public string Tags = "";        // curated tag tokens chosen in the dialog

        public string KindKey
        {
            get
            {
                switch (Kind)
                {
                    case CloudKind.Wallhaven: return "wallhaven";
                    default: return "commons";
                }
            }
        }

        public static bool TryParseKind(string s, out CloudKind kind)
        {
            kind = CloudKind.Commons;
            if (string.IsNullOrEmpty(s)) return false;
            switch (s.Trim().ToLowerInvariant())
            {
                case "commons":
                case "wikimedia":
                    kind = CloudKind.Commons;
                    return true;
                case "wallhaven":
                    kind = CloudKind.Wallhaven;
                    return true;
            }
            return false;
        }

        // Row label shown in the source list. Tags stay in the subscription
        // dialog only, so the list reads as plain source names.
        public string DisplayName()
        {
            return SourceLabel();
        }

        public string SourceLabel()
        {
            switch (Kind)
            {
                case CloudKind.Wallhaven: return Loc.T("cloud.source.wallhaven");
                default: return Loc.T("cloud.source.commons");
            }
        }

        // Percent-encoded fields separated by '|', so a title containing any
        // separator, newline or non-ASCII text round-trips through the ini.
        // The trailing Tags field is appended (never reorders older fields).
        public string Encode()
        {
            string[] f = new string[]
            {
                "1", Id ?? "", KindKey, Query ?? "", Categories ?? "100", Enabled ? "1" : "0",
                CloudTopics.Normalize(Tags)
            };
            for (int i = 0; i < f.Length; i++) f[i] = Uri.EscapeDataString(f[i]);
            return string.Join("|", f);
        }

        public static bool TryDecode(string raw, out CloudSourceConfig source)
        {
            source = null;
            if (string.IsNullOrEmpty(raw)) return false;
            string[] parts = raw.Split('|');
            if (parts.Length < 6) return false;
            try
            {
                string[] f = new string[parts.Length];
                for (int i = 0; i < parts.Length; i++) f[i] = Uri.UnescapeDataString(parts[i]);
                if (f[0] != "1") return false;
                CloudKind kind;
                if (!TryParseKind(f[2], out kind)) return false;
                CloudSourceConfig s = new CloudSourceConfig();
                s.Id = f[1].Trim();
                s.Kind = kind;
                s.Query = (f[3] ?? "").Trim();
                s.Categories = NormalizeCategories(f[4]);
                s.Enabled = f[5] == "1" || f[5].Equals("true", StringComparison.OrdinalIgnoreCase);
                s.Tags = f.Length >= 7 ? CloudTopics.Normalize(f[6]) : "";
                if (s.Id.Length == 0 || s.Id.Length > 64) return false;
                for (int i = 0; i < s.Id.Length; i++)
                {
                    char c = s.Id[i];
                    if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_')) return false;
                }
                source = s;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static string NormalizeCategories(string bits)
        {
            string s = (bits ?? "").Trim();
            if (s.Length != 3) return "100";
            for (int i = 0; i < 3; i++)
            {
                if (s[i] != '0' && s[i] != '1') return "100";
            }
            if (s == "000") return "100";
            return s;
        }

        public static string NewId()
        {
            return Guid.NewGuid().ToString("N").Substring(0, 12);
        }
    }

    // Catalog entry returned by an adapter. Everything a cloud cache entry
    // needs to keep after the image is downloaded, plus download policy hints.
    internal sealed class CloudCandidate
    {
        public CloudKind Kind;
        public string WorkId = "";
        public string Title = "";
        public string Author = "";
        public string LicenseName = "";
        public string LicenseUrl = "";
        public string PageUrl = "";
        public string ImageUrl = "";
        public int Width;
        public int Height;
        public int DownloadWidth;
        public int DownloadHeight;
        public long? FileSizeBytes;
        // True only when this resource is the smallest qualifying copy for the
        // current display width. 10-15 MB downloads are refused otherwise.
        public bool MinimalQualified;
        public DateTime PublishedUtc;

        // Test-only payload controls. Production adapters leave these empty.
        internal string TestLocalPath;
        internal string TestDownloadError;
        internal long? TestDeclaredSize;
        internal bool TestSkipDeclaredCheck;
    }

    internal sealed class CloudFetchException : Exception
    {
        public int StatusCode;          // 0 = network/parse failure, 401/429/5xx etc otherwise
        public TimeSpan? RetryAfter;
        public string Reason;

        public CloudFetchException(string reason, int statusCode, TimeSpan? retryAfter, string message)
            : base(message ?? reason)
        {
            Reason = reason ?? "";
            StatusCode = statusCode;
            RetryAfter = retryAfter;
        }

        public bool IsUnauthorized { get { return StatusCode == 401; } }
        public bool IsRateLimited { get { return StatusCode == 429; } }
    }

    internal interface ICloudAdapter
    {
        CloudKind Kind { get; }
        List<CloudCandidate> Search(CloudSourceConfig source, string apiKey, int targetWidth);
    }

    internal static class CloudRules
    {
        public const int MinWidth = 1920;
        public const int MinHeight = 1080;
        public const int FreshTarget = 4;
        public const int FreshRefillBelow = 3;
        public const long PreferredMaxBytes = 10L * 1024 * 1024;
        public const long ExtendedMaxBytes = 15L * 1024 * 1024;
        public const long CacheLimitBytes = 1024L * 1024 * 1024;
        public const int PinMinutes = 10;
        // Two downloads whose 64-bit dHash differ by at most this many bits
        // are treated as the same picture (recolors/re-uploads on Wallhaven).
        public const int SimilarVisualDistance = 10;

        public static bool IsLandscapeQualified(int w, int h)
        {
            return w >= MinWidth && h >= MinHeight && w > h;
        }

        public static int TargetWidthFor(int maxMonitorWidth)
        {
            if (maxMonitorWidth <= 1920) return 1920;
            if (maxMonitorWidth <= 2560) return 2560;
            return 3840;
        }

        // Returns null when the byte count is acceptable; otherwise the reason
        // key used in logs/tests.
        public static string RejectReason(long bytes, bool minimalQualified)
        {
            if (bytes <= 0) return "empty";
            if (bytes <= PreferredMaxBytes) return null;
            if (bytes <= ExtendedMaxBytes && minimalQualified) return null;
            return bytes > ExtendedMaxBytes ? "over15mb" : "over10mb";
        }

        public static readonly TimeSpan[] Backoff =
        {
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(60),
            TimeSpan.FromMinutes(5),
            TimeSpan.FromMinutes(15),
            TimeSpan.FromMinutes(30)
        };

        public static string KindName(CloudKind kind)
        {
            switch (kind)
            {
                case CloudKind.Wallhaven: return "Wallhaven";
                default: return "Wikimedia Commons";
            }
        }

        public static string StripHtml(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string noTags = Regex.Replace(s, "<[^>]*>", " ");
            string decoded = System.Net.WebUtility.HtmlDecode(noTags);
            decoded = Regex.Replace(decoded, "\\s+", " ").Trim();
            return decoded.Length > 200 ? decoded.Substring(0, 200) : decoded;
        }

        public static DateTime ParseDateOrUtc(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return DateTime.UtcNow;
            DateTime dt;
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
            {
                return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            }
            // Dates in Commons metadata are often free-form ("1886", ranges).
            // Only take a leading four-digit year when it is unambiguous.
            Match m = Regex.Match(raw.Trim(), "^(1[89][0-9]{2}|20[0-9]{2})(?:$|[^0-9])");
            if (m.Success)
            {
                int year;
                if (int.TryParse(m.Groups[1].Value, out year) && year >= 1800 && year <= 2200)
                    return new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            }
            return DateTime.UtcNow;
        }

        public static string AttributionLine(string kind, string author, string licenseName)
        {
            string who = (author ?? "").Trim();
            string lic = (licenseName ?? "").Trim();
            if (kind == "wallhaven")
            {
                string a = who.Length == 0 ? "Wallhaven" : "Wallhaven · " + who;
                return lic.Length == 0 ? a : a;
            }
            string c = who.Length == 0 ? "Wikimedia Commons" : "Wikimedia Commons · " + who;
            return lic.Length == 0 ? c : c + " · " + lic;
        }
    }

    internal static class CloudClock
    {
        public static DateTime UtcNow
        {
            get
            {
                DateTime? fixedNow = TestHooks.CloudNowOverride;
                return fixedNow.HasValue ? DateTime.SpecifyKind(fixedNow.Value, DateTimeKind.Utc) : DateTime.UtcNow;
            }
        }
    }

    internal static class CloudPaths
    {
        public static string CacheRoot
        {
            get { return System.IO.Path.Combine(AppPaths.DataDir, "cloud-cache"); }
        }

        public static string HiddenFile
        {
            get { return System.IO.Path.Combine(AppPaths.DataDir, "hidden.tsv"); }
        }

        // Readable, path-safe file name: <source>-<title-or-id>-<shortid>.<ext>.
        // Caller always combines it with the app-owned source directory.
        public static string SafeFileName(string sourcePrefix, string titleOrId, string workId, string extension)
        {
            string t = titleOrId ?? "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < t.Length && sb.Length < 70; i++)
            {
                char c = t[i];
                if (c < 32 || c == 127) continue;
                if ("<>:\"/\\|?*".IndexOf(c) >= 0) continue;
                if (char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
                    continue;
                }
                sb.Append(c);
            }
            string stem = sb.ToString().Trim().TrimEnd('.', ' ');
            string prefix = SafeToken(sourcePrefix, "Cloud");
            string shortId = SafeToken(workId, "item");
            if (shortId.Length > 10) shortId = shortId.Substring(0, 10);
            string ext = SafeExtension(extension);
            string name = prefix + "-";
            if (stem.Length > 0) name += stem + "-";
            name += shortId + ext;
            string full = name;
            if (full.Length > 120)
            {
                int keep = 120 - (prefix.Length + 1 + shortId.Length + ext.Length);
                if (keep < 8) keep = 8;
                full = prefix + "-" + stem.Substring(0, Math.Min(stem.Length, keep)).TrimEnd('.', ' ') + "-" + shortId + ext;
            }
            // Windows reserved device names are reserved with any extension.
            string baseName = System.IO.Path.GetFileNameWithoutExtension(full);
            if (IsReservedDeviceName(baseName) || IsReservedDeviceName(full)) full = "_" + full;
            return full;
        }

        private static string SafeToken(string s, string fallback)
        {
            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrEmpty(s))
            {
                for (int i = 0; i < s.Length && sb.Length < 24; i++)
                {
                    char c = s[i];
                    if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
                }
            }
            string r = sb.ToString().Trim('-', '_');
            return r.Length > 0 ? r : fallback;
        }

        private static string SafeExtension(string ext)
        {
            string e = (ext ?? "").Trim().ToLowerInvariant();
            if (e.Length == 0 || e[0] != '.') e = "." + e;
            switch (e)
            {
                case ".jpg":
                case ".jpeg":
                case ".png":
                case ".webp":
                    return e;
                default:
                    return ".img";
            }
        }

        private static bool IsReservedDeviceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.Trim().ToUpperInvariant();
            if (n == "CON" || n == "PRN" || n == "AUX" || n == "NUL") return true;
            if (n.Length == 4 && (n.StartsWith("COM") || n.StartsWith("LPT")))
                return n[3] >= '1' && n[3] <= '9';
            return false;
        }
    }
}
