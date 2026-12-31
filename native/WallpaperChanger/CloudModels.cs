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
        Nasa,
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

    // One subscription. Only user-visible choices live here; the Wallhaven key
    // is stored separately as DPAPI ciphertext and never enters this object's
    // serialized form.
    internal sealed class CloudSourceConfig
    {
        public string Id = "";
        public CloudKind Kind = CloudKind.Commons;
        public string Query = "";       // Commons topic, NASA topic, Wallhaven tags
        public string Categories = "100"; // Wallhaven bits: general/anime/people
        public bool Enabled = true;

        public string KindKey
        {
            get
            {
                switch (Kind)
                {
                    case CloudKind.Nasa: return "nasa";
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
                case "nasa":
                    kind = CloudKind.Nasa;
                    return true;
                case "wallhaven":
                    kind = CloudKind.Wallhaven;
                    return true;
            }
            return false;
        }

        public string DisplayName()
        {
            switch (Kind)
            {
                case CloudKind.Commons:
                    return Query.Trim().Length == 0
                        ? "Wikimedia Commons · 精选图片"
                        : "Wikimedia Commons · " + Query.Trim();
                case CloudKind.Nasa:
                    return Query.Trim().Length == 0
                        ? "NASA 图库"
                        : "NASA 图库 · " + Query.Trim();
                default:
                    return Query.Trim().Length == 0
                        ? "Wallhaven"
                        : "Wallhaven · " + Query.Trim();
            }
        }

        public string SourceLabel()
        {
            switch (Kind)
            {
                case CloudKind.Nasa: return "NASA 图库";
                case CloudKind.Wallhaven: return "Wallhaven";
                default: return "Wikimedia Commons";
            }
        }

        // Percent-encoded fields separated by '|', so a title containing any
        // separator, newline or non-ASCII text round-trips through the ini.
        public string Encode()
        {
            string[] f = new string[]
            {
                "1", Id ?? "", KindKey, Query ?? "", Categories ?? "100", Enabled ? "1" : "0"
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
                if (s.Id.Length == 0 || s.Id.Length > 64) return false;
                for (int i = 0; i < s.Id.Length; i++)
                {
                    char c = s.Id[i];
                    if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_')) return false;
                }
                // NASA needs a topic; Commons featured and Wallhaven public
                // search are meaningful with an empty query.
                if (s.Kind == CloudKind.Nasa && s.Query.Length == 0) return false;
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
                case CloudKind.Nasa: return "NASA 图库";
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
            if (kind == "nasa")
            {
                return who.Length == 0 ? "NASA" : (who.StartsWith("NASA", StringComparison.OrdinalIgnoreCase) ? who : "NASA · " + who);
            }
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
