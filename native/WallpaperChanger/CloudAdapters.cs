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
            string q = (source == null ? "" : source.Query ?? "").Trim();
            StringBuilder url = new StringBuilder("https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2");
            string category = "";
            if (q.StartsWith("Category:", StringComparison.OrdinalIgnoreCase))
                category = q.Substring("Category:".Length).Trim();
            else if (q.StartsWith("分类:", StringComparison.Ordinal) || q.StartsWith("分类：", StringComparison.Ordinal))
                category = q.Substring(3).Trim();
            if (q.Length == 0)
            {
                url.Append("&generator=categorymembers&gcmtitle=")
                   .Append(Uri.EscapeDataString("Category:Featured pictures on Wikimedia Commons"))
                   .Append("&gcmtype=file&gcmlimit=24");
            }
            else if (category.Length > 0)
            {
                url.Append("&generator=categorymembers&gcmtitle=").Append(Uri.EscapeDataString(category))
                   .Append("&gcmtype=file&gcmlimit=24");
            }
            else
            {
                url.Append("&generator=search&gsrsearch=")
                   .Append(Uri.EscapeDataString("filetype:bitmap " + q))
                   .Append("&gsrnamespace=6&gsrlimit=24&gsrsort=relevance");
            }
            url.Append("&prop=imageinfo&iiprop=url|size|mime|extmetadata&iiurlwidth=")
               .Append(Math.Max(1920, targetWidth).ToString(CultureInfo.InvariantCulture));

            string body = CloudHttp.GetJson(Kind, url.ToString(), "", CancellationToken.None);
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

    // ---- NASA Image Library ------------------------------------------------

    internal sealed class NasaAdapter : ICloudAdapter
    {
        public CloudKind Kind { get { return CloudKind.Nasa; } }

        public List<CloudCandidate> Search(CloudSourceConfig source, string apiKey, int targetWidth)
        {
            string q = (source == null ? "" : source.Query ?? "").Trim();
            if (q.Length == 0) return new List<CloudCandidate>();
            string url = "https://images-api.nasa.gov/search?q=" + Uri.EscapeDataString(q)
                + "&media_type=image&page_size=30";
            string body = CloudHttp.GetJson(Kind, url, "", CancellationToken.None);
            List<CloudCandidate> result = new List<CloudCandidate>();
            using (JsonDocument doc = JsonDocument.Parse(body))
            {
                JsonElement collection, items;
                if (!doc.RootElement.TryGetProperty("collection", out collection)
                    || !collection.TryGetProperty("items", out items)
                    || items.ValueKind != JsonValueKind.Array) return result;
                foreach (JsonElement item in items.EnumerateArray())
                {
                    JsonElement data;
                    if (!item.TryGetProperty("data", out data) || data.ValueKind != JsonValueKind.Array
                        || data.GetArrayLength() == 0) continue;
                    JsonElement d = data[0];
                    string mediaType = CloudJson.Str(d, "media_type");
                    if (!string.Equals(mediaType, "image", StringComparison.OrdinalIgnoreCase)) continue;
                    string id = CloudJson.Str(d, "nasa_id").Trim();
                    if (id.Length == 0) continue;
                    string center = CloudJson.Str(d, "center").Trim();
                    string secondary = CloudJson.Str(d, "secondary_creator").Trim();
                    string photographer = CloudJson.Str(d, "photographer").Trim();
                    if (center.Length == 0) continue;
                    if (secondary.Length > 0 && !CreditLooksNasa(secondary)) continue;
                    if (photographer.Length > 0 && !CreditLooksNasa(photographer)) continue;

                    JsonElement links;
                    if (!item.TryGetProperty("links", out links) || links.ValueKind != JsonValueKind.Array) continue;
                    CloudCandidate chosen = null;
                    CloudCandidate fallback = null;
                    foreach (JsonElement link in links.EnumerateArray())
                    {
                        string href = CloudJson.Str(link, "href").Trim();
                        if (href.StartsWith("http://images-assets.nasa.gov/", StringComparison.OrdinalIgnoreCase))
                            href = "https://" + href.Substring("http://".Length);
                        Uri u;
                        if (!Uri.TryCreate(href, UriKind.Absolute, out u)
                            || !string.Equals(u.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                            || !string.Equals(u.Host, "images-assets.nasa.gov", StringComparison.OrdinalIgnoreCase))
                            continue;
                        string ext = System.IO.Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
                        if (ext != ".jpg" && ext != ".jpeg" && ext != ".png") continue;
                        int w = CloudJson.Int(link, "width", 0);
                        int h = CloudJson.Int(link, "height", 0);
                        if (!CloudRules.IsLandscapeQualified(w, h)) continue;
                        long size = CloudJson.Long(link, "size", 0);
                        if (size > CloudRules.ExtendedMaxBytes) continue;
                        bool minimal = true;
                        if (CloudRules.RejectReason(size <= 0 ? 1 : size, minimal) != null) continue;

                        CloudCandidate c = new CloudCandidate();
                        c.Kind = CloudKind.Nasa;
                        c.WorkId = id;
                        c.Title = CloudJson.Str(d, "title").Trim();
                        if (c.Title.Length == 0) c.Title = id;
                        c.Author = secondary.Length > 0 ? secondary : (photographer.Length > 0 ? photographer : "NASA · " + center);
                        c.LicenseName = "NASA Image Library";
                        c.LicenseUrl = "https://www.nasa.gov/nasa-brand-center/images-and-media/";
                        c.PageUrl = "https://images.nasa.gov/details/" + Uri.EscapeDataString(id);
                        c.ImageUrl = href;
                        c.Width = w;
                        c.Height = h;
                        c.DownloadWidth = Math.Min(w, Math.Max(1, targetWidth));
                        c.DownloadHeight = Math.Max(1, (int)Math.Round((double)h * c.DownloadWidth / w));
                        c.FileSizeBytes = size > 0 ? size : (long?)null;
                        c.MinimalQualified = minimal;
                        c.PublishedUtc = CloudRules.ParseDateOrUtc(CloudJson.Str(d, "date_created"));

                        bool meets = w >= targetWidth;
                        if (chosen == null) { chosen = c; fallback = c; continue; }
                        int chosenMeets = chosen.Width >= targetWidth ? 0 : 1;
                        int newMeets = meets ? 0 : 1;
                        bool better = false;
                        if (newMeets < chosenMeets) better = true;
                        else if (newMeets == chosenMeets)
                        {
                            if (meets)
                            {
                                // Closest width at or above the target; smaller
                                // file breaks ties.
                                if (w < chosen.Width) better = true;
                                else if (w == chosen.Width && size > 0 && (chosen.FileSizeBytes ?? long.MaxValue) > size) better = true;
                            }
                            else
                            {
                                if (w > chosen.Width) better = true;
                                else if (w == chosen.Width && size > 0 && (chosen.FileSizeBytes ?? long.MaxValue) > size) better = true;
                            }
                        }
                        if (better) chosen = c;
                    }
                    if (chosen != null) result.Add(chosen);
                }
            }
            return result;
        }

        private static bool CreditLooksNasa(string credit)
        {
            string s = CloudRules.StripHtml(credit).TrimStart();
            return s.StartsWith("NASA", StringComparison.OrdinalIgnoreCase);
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
            StringBuilder url = new StringBuilder("https://wallhaven.cc/api/v1/search?");
            url.Append("purity=100&categories=").Append(cats)
               .Append("&atleast=1920x1080&ratios=landscape&sorting=date_added&page=1");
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
