using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace WallpaperChanger
{
    internal static class CloudJson
    {
        public static string Str(JsonElement parent, string name)
        {
            JsonElement el;
            if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out el)) return "";
            if (el.ValueKind == JsonValueKind.String) return el.GetString() ?? "";
            if (el.ValueKind == JsonValueKind.Number) return el.GetRawText();
            return "";
        }

        public static long Long(JsonElement parent, string name, long fallback)
        {
            JsonElement el;
            if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out el)) return fallback;
            long n;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out n)) return n;
            if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return fallback;
        }

        public static int Int(JsonElement parent, string name, int fallback)
        {
            long n = Long(parent, name, fallback);
            if (n < int.MinValue || n > int.MaxValue) return fallback;
            return (int)n;
        }

        // extmetadata values are {value, source, hidden}; tolerate plain strings
        // as well so a small API shape change does not discard the whole page.
        public static string Meta(JsonElement ext, string name)
        {
            JsonElement el;
            if (ext.ValueKind != JsonValueKind.Object || !ext.TryGetProperty(name, out el)) return "";
            if (el.ValueKind == JsonValueKind.String) return el.GetString() ?? "";
            if (el.ValueKind == JsonValueKind.Object) return CloudJson.Str(el, "value");
            return "";
        }
    }

    // ---- Wikimedia Commons -------------------------------------------------

    internal sealed class CommonsAdapter : ICloudAdapter
    {
        public CloudKind Kind { get { return CloudKind.Commons; } }

        public List<CloudCandidate> Search(CloudSourceConfig source, string apiKey, int targetWidth)
        {
            int needW = Math.Max(CloudRules.MinWidth, targetWidth);
            string tags = source == null ? "" : CloudTopics.Normalize(source.Tags);
            if (tags.Length > 0)
            {
                List<string> exprs = CloudTopics.CommonsQueries(tags);
                if (exprs.Count == 0)
                    return SearchOne(null, null, false, targetWidth, needW);
                if (exprs.Count == 1)
                    return SearchOne(exprs[0], null, true, targetWidth, needW);
                return Interleave(exprs, targetWidth, needW);
            }

            // Legacy subscriptions stored a free-form query only.
            string q = (source == null ? "" : source.Query ?? "").Trim();
            string category = "";
            if (q.StartsWith("Category:", StringComparison.OrdinalIgnoreCase))
                category = q.Substring("Category:".Length).Trim();
            else if (q.StartsWith("分类:", StringComparison.Ordinal) || q.StartsWith("分类：", StringComparison.Ordinal))
                category = q.Substring(3).Trim();
            if (category.Length > 0)
                return SearchOne(null, category, false, targetWidth, needW);
            if (q.Length == 0)
                return SearchOne(null, null, false, targetWidth, needW);
            return SearchOne(q, null, false, targetWidth, needW);
        }

        // One search per chosen tag, pages interleaved so every tag gets pool
        // slots (CirrusSearch cannot OR two deepcat filters).
        private List<CloudCandidate> Interleave(List<string> exprs, int targetWidth, int needW)
        {
            List<List<CloudCandidate>> pages = new List<List<CloudCandidate>>();
            foreach (string expr in exprs)
            {
                try { pages.Add(SearchOne(expr, null, true, targetWidth, needW)); }
                catch (CloudFetchException)
                {
                    if (pages.Count == 0) throw;
                    pages.Add(new List<CloudCandidate>());
                }
            }
            List<CloudCandidate> merged = new List<CloudCandidate>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int max = 0;
            foreach (List<CloudCandidate> p in pages) if (p.Count > max) max = p.Count;
            for (int i = 0; i < max; i++)
            {
                foreach (List<CloudCandidate> p in pages)
                {
                    if (i >= p.Count) continue;
                    CloudCandidate c = p[i];
                    if (c == null || string.IsNullOrEmpty(c.WorkId)) continue;
                    if (seen.Add(c.WorkId)) merged.Add(c);
                }
            }
            return merged;
        }

        // CirrusSearch answers 200 with a cirrussearch-too-busy-error body when
        // overloaded; retry briefly before surfacing a rate-limited failure.
        private static string GetSearchJson(string url)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                string body = CloudHttp.GetJson(CloudKind.Commons, url, "", CancellationToken.None);
                bool busy = false;
                using (JsonDocument doc = JsonDocument.Parse(body))
                {
                    JsonElement err;
                    if (doc.RootElement.TryGetProperty("error", out err))
                    {
                        string code = CloudJson.Str(err, "code");
                        if (code.IndexOf("too-busy", StringComparison.OrdinalIgnoreCase) >= 0
                            || code.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0
                            || code.IndexOf("backend-fail", StringComparison.OrdinalIgnoreCase) >= 0)
                            busy = true;
                    }
                }
                if (!busy) return body;
                if (attempt < 4) Thread.Sleep(450 * (attempt + 1));
            }
            throw new CloudFetchException("search_busy", 429, TimeSpan.FromSeconds(30), "search busy");
        }

        private List<CloudCandidate> SearchOne(string searchExpr, string category, bool curated,
            int targetWidth, int needW)
        {
            StringBuilder url = new StringBuilder("https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2");
            if (searchExpr == null && category == null)
            {
                url.Append("&generator=categorymembers&gcmtitle=")
                   .Append(Uri.EscapeDataString("Category:Featured pictures on Wikimedia Commons"))
                   .Append("&gcmtype=file&gcmlimit=24");
            }
            else if (category != null)
            {
                url.Append("&generator=categorymembers&gcmtitle=").Append(Uri.EscapeDataString(category))
                   .Append("&gcmtype=file&gcmlimit=24");
            }
            else
            {
                string search = "filetype:bitmap " + searchExpr;
                if (curated)
                {
                    // Ask the search backend for wide images only; the local
                    // filter below stays as the authoritative check.
                    search += " filew:>" + (needW - 1).ToString(CultureInfo.InvariantCulture);
                }
                url.Append("&generator=search&gsrsearch=")
                   .Append(Uri.EscapeDataString(search))
                   .Append("&gsrnamespace=6&gsrlimit=").Append(curated ? "50" : "24")
                   .Append("&gsrsort=relevance");
            }
            url.Append("&prop=imageinfo&iiprop=url|size|mime|extmetadata&iiurlwidth=")
               .Append(Math.Max(1920, targetWidth).ToString(CultureInfo.InvariantCulture));

            string body = GetSearchJson(url.ToString());
            List<CloudCandidate> result = new List<CloudCandidate>();
            using (JsonDocument doc = JsonDocument.Parse(body))
            {
                JsonElement root = doc.RootElement;
                JsonElement query, pages;
                if (!root.TryGetProperty("query", out query)
                    || !query.TryGetProperty("pages", out pages)
                    || pages.ValueKind != JsonValueKind.Array) return result;
                foreach (JsonElement p in pages.EnumerateArray())
                {
                    JsonElement infos;
                    if (!p.TryGetProperty("imageinfo", out infos) || infos.ValueKind != JsonValueKind.Array
                        || infos.GetArrayLength() == 0) continue;
                    JsonElement ii = infos[0];
                    string mime = CloudJson.Str(ii, "mime").ToLowerInvariant();
                    if (mime != "image/jpeg" && mime != "image/png") continue;
                    int w = CloudJson.Int(ii, "width", 0);
                    int h = CloudJson.Int(ii, "height", 0);
                    if (!CloudRules.IsLandscapeQualified(w, h)) continue;
                    if (w < needW) continue;

                    JsonElement ext;
                    if (!ii.TryGetProperty("extmetadata", out ext)) ext = default(JsonElement);
                    string lic = CloudRules.StripHtml(CloudJson.Meta(ext, "LicenseShortName"));
                    if (lic.Length == 0) lic = CloudRules.StripHtml(CloudJson.Meta(ext, "UsageTerms"));
                    if (!IsFreeLicense(lic)) continue;
                    string licUrl = CloudJson.Meta(ext, "LicenseUrl").Trim();
                    string pageUrl = CloudJson.Str(ii, "descriptionurl");
                    if (pageUrl.Length == 0) pageUrl = CloudJson.Str(ii, "canonicaltitle");
                    if (!IsCommonsPageUrl(pageUrl)) continue;

                    string title = CloudJson.Str(p, "title");
                    string objectName = CloudRules.StripHtml(CloudJson.Meta(ext, "ObjectName"));
                    if (objectName.Length > 0) title = objectName;
                    else
                    {
                        if (title.StartsWith("File:", StringComparison.OrdinalIgnoreCase)) title = title.Substring(5);
                        title = Regex.Replace(title, "\\.[A-Za-z0-9]{2,5}$", "");
                    }
                    string author = CloudRules.StripHtml(CloudJson.Meta(ext, "Artist"));
                    if (author.Length == 0) author = CloudRules.StripHtml(CloudJson.Meta(ext, "Attribution"));
                    if (author.Length == 0) author = CloudRules.StripHtml(CloudJson.Meta(ext, "Credit"));

                    bool useThumb = w > targetWidth;
                    string imageUrl = useThumb ? CloudJson.Str(ii, "thumburl") : CloudJson.Str(ii, "url");
                    if (string.IsNullOrEmpty(imageUrl)) imageUrl = CloudJson.Str(ii, "url");
                    bool hasThumb = useThumb && !string.IsNullOrEmpty(CloudJson.Str(ii, "thumburl"));
                    int dw = hasThumb ? CloudJson.Int(ii, "thumbwidth", Math.Min(w, targetWidth)) : w;
                    int dh = hasThumb ? CloudJson.Int(ii, "thumbheight", 0) : h;
                    if (dw <= 0 || dh <= 0) continue;

                    CloudCandidate c = new CloudCandidate();
                    c.Kind = CloudKind.Commons;
                    c.WorkId = CloudJson.Str(p, "pageid");
                    if (c.WorkId.Length == 0) c.WorkId = title;
                    c.Title = title;
                    c.Author = author;
                    c.LicenseName = lic;
                    c.LicenseUrl = licUrl.Length > 0 ? licUrl : pageUrl;
                    c.PageUrl = pageUrl;
                    c.ImageUrl = imageUrl;
                    c.Width = w;
                    c.Height = h;
                    c.DownloadWidth = dw;
                    c.DownloadHeight = dh;
                    c.FileSizeBytes = hasThumb ? (long?)null : CloudJson.Long(ii, "size", 0) > 0 ? CloudJson.Long(ii, "size", 0) : (long?)null;
                    c.MinimalQualified = true;
                    c.PublishedUtc = CloudRules.ParseDateOrUtc(CloudJson.Meta(ext, "DateTimeOriginal"));
                    result.Add(c);
                }
            }
            return result;
        }

        private static bool IsCommonsPageUrl(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            return string.Equals(u.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && string.Equals(u.Host, "commons.wikimedia.org", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsFreeLicense(string lic)
        {
            if (string.IsNullOrWhiteSpace(lic)) return false;
            string s = lic.Trim();
            if (Regex.IsMatch(s, @"(?i)(non[- ]?free|fair use|all rights reserved|copyright(ed)?\b|\bNC\b|\bND\b|by-nc|by-nd)"))
                return false;
            return Regex.IsMatch(s, @"(?i)^(CC0|CC[ -]?BY|Public domain|\bPD\b|GFDL|GNU Free Documentation|Free Art License|\bFAL\b|Attribution)");
        }
    }

    // ---- Wallhaven ---------------------------------------------------------

    internal sealed class WallhavenAdapter : ICloudAdapter
    {
        public CloudKind Kind { get { return CloudKind.Wallhaven; } }

        public List<CloudCandidate> Search(CloudSourceConfig source, string apiKey, int targetWidth)
        {
            string cats = CloudSourceConfig.NormalizeCategories(source == null ? "100" : source.Categories);
            string tags = source == null ? "" : (source.Query ?? "").Trim();
            bool popular = source != null && CloudTopics.Has(source.Tags, CloudTopics.Popular);
            int needW = Math.Max(CloudRules.MinWidth, targetWidth);
            StringBuilder url = new StringBuilder("https://wallhaven.cc/api/v1/search?");
            url.Append("purity=100&categories=").Append(cats)
               .Append("&atleast=").Append(needW).Append("x").Append(CloudRules.MinHeight)
               .Append("&ratios=landscape&page=1");
            if (popular) url.Append("&sorting=toplist&topRange=1M&order=desc");
            // Random order gives every refill a fresh slice of the tag pool
            // instead of the same first page (and its recolor series) again.
            else url.Append("&sorting=random");
            if (tags.Length > 0) url.Append("&q=").Append(Uri.EscapeDataString(tags));
            string body = CloudHttp.GetJson(Kind, url.ToString(), apiKey ?? "", CancellationToken.None);
            List<CloudCandidate> result = new List<CloudCandidate>();
            using (JsonDocument doc = JsonDocument.Parse(body))
            {
                JsonElement data;
                if (!doc.RootElement.TryGetProperty("data", out data)
                    || data.ValueKind != JsonValueKind.Array) return result;
                foreach (JsonElement d in data.EnumerateArray())
                {
                    string id = CloudJson.Str(d, "id").Trim();
                    if (id.Length == 0) continue;
                    int w = CloudJson.Int(d, "dimension_x", 0);
                    int h = CloudJson.Int(d, "dimension_y", 0);
                    if (!CloudRules.IsLandscapeQualified(w, h)) continue;
                    if (w < needW) continue;
                    long size = CloudJson.Long(d, "file_size", 0);
                    if (size > CloudRules.ExtendedMaxBytes) continue;
                    string path = CloudJson.Str(d, "path");
                    Uri u;
                    if (!Uri.TryCreate(path, UriKind.Absolute, out u)
                        || !string.Equals(u.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(u.Host, "w.wallhaven.cc", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string pageUrl = CloudJson.Str(d, "url");
                    Uri pu;
                    if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out pu)
                        || !string.Equals(pu.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(pu.Host, "wallhaven.cc", StringComparison.OrdinalIgnoreCase))
                        pageUrl = "https://wallhaven.cc/w/" + Uri.EscapeDataString(id);
                    string author = "";
                    JsonElement uploader;
                    if (d.TryGetProperty("uploader", out uploader) && uploader.ValueKind == JsonValueKind.Object)
                        author = CloudJson.Str(uploader, "username").Trim();
                    if (author.Length == 0) author = CloudJson.Str(d, "uploader").Trim();
                    CloudCandidate c = new CloudCandidate();
                    c.Kind = CloudKind.Wallhaven;
                    c.WorkId = id;
                    c.Title = id;
                    c.Author = author;
                    c.LicenseName = "";
                    c.LicenseUrl = "https://wallhaven.cc/terms";
                    c.PageUrl = pageUrl;
                    c.ImageUrl = path;
                    c.Width = w;
                    c.Height = h;
                    c.DownloadWidth = w;
                    c.DownloadHeight = h;
                    c.FileSizeBytes = size > 0 ? size : (long?)null;
                    c.MinimalQualified = true;
                    c.PublishedUtc = CloudRules.ParseDateOrUtc(CloudJson.Str(d, "created_at"));
                    result.Add(c);
                }
            }
            return result;
        }
    }
}
