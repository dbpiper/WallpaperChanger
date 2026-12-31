using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WallpaperChanger
{
    // Windows DPAPI wrapper used only for the optional Wallhaven API key.
    // Ciphertext is current-user scoped and never logged.
    internal static class CloudSecret
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DataBlob pDataIn, string szDataDescr,
            IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags,
            out DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr,
            IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags,
            out DataBlob pDataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        private static DataBlob MakeBlob(byte[] data)
        {
            DataBlob b = new DataBlob();
            b.cbData = data.Length;
            b.pbData = Marshal.AllocHGlobal(data.Length == 0 ? 1 : data.Length);
            if (data.Length > 0) Marshal.Copy(data, 0, b.pbData, data.Length);
            return b;
        }

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            byte[] input = Encoding.UTF8.GetBytes(plain);
            DataBlob inBlob = MakeBlob(input);
            DataBlob outBlob;
            try
            {
                if (!CryptProtectData(ref inBlob, "WallpaperChanger Wallhaven API key",
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out outBlob))
                    return "";
                try
                {
                    byte[] output = new byte[outBlob.cbData];
                    Marshal.Copy(outBlob.pbData, output, 0, output.Length);
                    return Convert.ToBase64String(output);
                }
                finally
                {
                    if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
                }
            }
            catch
            {
                return "";
            }
            finally
            {
                if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            }
        }

        public static bool TryUnprotect(string cipherBase64, out string plain)
        {
            plain = "";
            if (string.IsNullOrEmpty(cipherBase64)) return true;
            try
            {
                byte[] input = Convert.FromBase64String(cipherBase64);
                if (input.Length == 0) return true;
                DataBlob inBlob = MakeBlob(input);
                DataBlob outBlob;
                try
                {
                    if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero,
                        IntPtr.Zero, IntPtr.Zero, 0, out outBlob))
                        return false;
                    try
                    {
                        byte[] output = new byte[outBlob.cbData];
                        Marshal.Copy(outBlob.pbData, output, 0, output.Length);
                        plain = Encoding.UTF8.GetString(output);
                        return true;
                    }
                    finally
                    {
                        if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
                    }
                }
                finally
                {
                    if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
                }
            }
            catch
            {
                plain = "";
                return false;
            }
        }
    }

    internal sealed class CloudDownloadResult
    {
        public long Bytes;
        public string Sha256 = "";
        public string Extension = ".jpg";
    }

    internal static class CloudHttp
    {
        private static readonly object sync = new object();
        private static HttpClient client;

        private static string VersionTag
        {
            get
            {
                Version v = typeof(CloudHttp).Assembly.GetName().Version;
                return v == null ? "dev" : v.ToString(3);
            }
        }

        public static string UserAgent
        {
            get
            {
                return "WallpaperChanger/" + VersionTag
                    + " (https://github.com/tiny-andr/WallpaperChanger)";
            }
        }

        private static HttpClient Client
        {
            get
            {
                if (client != null) return client;
                lock (sync)
                {
                    if (client == null)
                    {
                        SocketsHttpHandler h = new SocketsHttpHandler();
                        h.AllowAutoRedirect = false;
                        h.ConnectTimeout = TimeSpan.FromSeconds(12);
                        h.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
                        h.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                        HttpClient c = new HttpClient(h);
                        c.Timeout = TimeSpan.FromSeconds(45);
                        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
                        client = c;
                    }
                    return client;
                }
            }
        }

        public static void ResetForTests()
        {
            lock (sync)
            {
                try { if (client != null) client.Dispose(); } catch { }
                client = null;
            }
        }

        private static string ApiHost(CloudKind kind)
        {
            switch (kind)
            {
                case CloudKind.Nasa: return "images-api.nasa.gov";
                case CloudKind.Wallhaven: return "wallhaven.cc";
                default: return "commons.wikimedia.org";
            }
        }

        private static bool IsAllowedDownloadHost(CloudKind kind, string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            host = host.ToLowerInvariant();
            switch (kind)
            {
                case CloudKind.Nasa:
                    return host == "images-assets.nasa.gov";
                case CloudKind.Wallhaven:
                    return host == "w.wallhaven.cc";
                default:
                    return host == "upload.wikimedia.org" || host == "thumb.wikimedia.org";
            }
        }

        private static Uri ValidateUri(string raw, Func<string, bool> hostAllowed, ref string error)
        {
            Uri u;
            if (!Uri.TryCreate(raw, UriKind.Absolute, out u))
            {
                error = "bad_url";
                return null;
            }
            if (!string.Equals(u.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                error = "insecure_url";
                return null;
            }
            if (u.IsDefaultPort == false && u.Port != 443)
            {
                error = "bad_port";
                return null;
            }
            if (string.IsNullOrEmpty(u.UserInfo) == false)
            {
                error = "bad_url";
                return null;
            }
            if (!hostAllowed(u.Host.ToLowerInvariant()))
            {
                error = "host_not_allowed";
                return null;
            }
            return u;
        }

        private static TimeSpan? ParseRetryAfter(HttpResponseMessage resp)
        {
            if (resp == null || resp.Headers == null) return null;
            System.Net.Http.Headers.RetryConditionHeaderValue ra = resp.Headers.RetryAfter;
            if (ra == null) return null;
            if (ra.Delta.HasValue)
            {
                TimeSpan d = ra.Delta.Value;
                if (d < TimeSpan.Zero) d = TimeSpan.Zero;
                if (d > TimeSpan.FromHours(24)) d = TimeSpan.FromHours(24);
                return d;
            }
            if (ra.Date.HasValue)
            {
                TimeSpan d = ra.Date.Value - DateTimeOffset.UtcNow;
                if (d < TimeSpan.Zero) d = TimeSpan.Zero;
                if (d > TimeSpan.FromHours(24)) d = TimeSpan.FromHours(24);
                return d;
            }
            return null;
        }

        private static void ThrowForStatus(HttpResponseMessage resp)
        {
            int code = (int)resp.StatusCode;
            if (code == 401 || code == 403)
                throw new CloudFetchException("unauthorized", code, null, "unauthorized");
            if (code == 429)
                throw new CloudFetchException("rate_limited", 429, ParseRetryAfter(resp), "rate limited");
            if (code >= 400)
                throw new CloudFetchException("http_" + code, code, ParseRetryAfter(resp), "http " + code);
        }

        private static HttpResponseMessage SendWithRedirects(CloudKind kind, string url,
            bool download, string apiKey, CancellationToken ct)
        {
            Uri current = null;
            string error = "";
            if (download)
                current = ValidateUri(url, delegate (string h) { return IsAllowedDownloadHost(kind, h); }, ref error);
            else
                current = ValidateUri(url, delegate (string h) { return h == ApiHost(kind); }, ref error);
            if (current == null)
                throw new CloudFetchException(error, 0, null, "url rejected: " + error);

            for (int hop = 0; hop < 4; hop++)
            {
                HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, current);
                if (kind == CloudKind.Wallhaven && !download && !string.IsNullOrEmpty(apiKey))
                    req.Headers.TryAddWithoutValidation("X-API-Key", apiKey);
                if (download)
                {
                    req.Headers.TryAddWithoutValidation("Accept", "image/*,*/*;q=0.8");
                }
                else
                {
                    req.Headers.TryAddWithoutValidation("Accept", "application/json");
                }
                HttpResponseMessage resp = Client.SendAsync(req,
                    HttpCompletionOption.ResponseHeadersRead, ct).GetAwaiter().GetResult();
                int code = (int)resp.StatusCode;
                if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                {
                    Uri loc = resp.Headers.Location;
                    if (loc == null)
                    {
                        resp.Dispose();
                        throw new CloudFetchException("bad_redirect", code, null, "redirect without location");
                    }
                    Uri next = loc.IsAbsoluteUri ? loc : new Uri(current, loc);
                    string host = next.Host.ToLowerInvariant();
                    bool ok = download ? IsAllowedDownloadHost(kind, host) : host == ApiHost(kind);
                    if (!ok || !string.Equals(next.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                    {
                        resp.Dispose();
                        throw new CloudFetchException("host_not_allowed", 0, null, "redirect host rejected");
                    }
                    current = next;
                    resp.Dispose();
                    continue;
                }
                ThrowForStatus(resp);
                return resp;
            }
            throw new CloudFetchException("too_many_redirects", 0, null, "too many redirects");
        }

        public static string GetJson(CloudKind kind, string url, string apiKey, CancellationToken ct)
        {
            using (HttpResponseMessage resp = SendWithRedirects(kind, url, false, apiKey, ct))
            using (Stream s = resp.Content.ReadAsStream())
            using (StreamReader rd = new StreamReader(s, Encoding.UTF8))
            {
                // JSON metadata pages are small; bound reads so a broken
                // endpoint cannot balloon memory.
                StringBuilder sb = new StringBuilder();
                char[] buf = new char[8192];
                int n;
                while ((n = rd.Read(buf, 0, buf.Length)) > 0)
                {
                    sb.Append(buf, 0, n);
                    if (sb.Length > 4 * 1024 * 1024)
                        throw new CloudFetchException("response_too_large", 0, null, "response too large");
                }
                return sb.ToString();
            }
        }

        // Streams one image to partPath while hashing. Enforces the size
        // budget before and during the body: >15 MB always aborts; >10 MB is
        // accepted only when the adapter marked this copy minimalQualified.
        public static CloudDownloadResult DownloadToPart(CloudKind kind, string url,
            string partPath, bool minimalQualified, CancellationToken ct)
        {
            string dir = Path.GetDirectoryName(partPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            long max = minimalQualified ? CloudRules.ExtendedMaxBytes : CloudRules.PreferredMaxBytes;
            using (HttpResponseMessage resp = SendWithRedirects(kind, url, true, null, ct))
            {
                long? declared = resp.Content.Headers.ContentLength;
                if (declared.HasValue)
                {
                    string reject = CloudRules.RejectReason(declared.Value, minimalQualified);
                    if (reject != null)
                        throw new CloudFetchException(reject, 413, null, "declared size rejected: " + reject);
                }
                string mediaType = resp.Content.Headers.ContentType == null
                    ? "" : resp.Content.Headers.ContentType.MediaType ?? "";
                if (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
                    || mediaType.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0
                    || mediaType.IndexOf("html", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new CloudFetchException("not_image", 415, null, "response is not an image");
                }
                string ext = ExtensionFromUrl(url, mediaType);
                long total = 0;
                using (SHA256 sha = SHA256.Create())
                using (FileStream fs = new FileStream(partPath, FileMode.Create, FileAccess.Write,
                    FileShare.None, 65536, FileOptions.SequentialScan))
                using (Stream input = resp.Content.ReadAsStream())
                {
                    byte[] buf = new byte[65536];
                    int n;
                    while ((n = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        total += n;
                        if (total > max)
                        {
                            string reason = total > CloudRules.ExtendedMaxBytes ? "over15mb"
                                : (minimalQualified ? "over15mb" : "over10mb");
                            throw new CloudFetchException(reason, 413, null, "stream size rejected: " + reason);
                        }
                        fs.Write(buf, 0, n);
                        sha.TransformBlock(buf, 0, n, null, 0);
                    }
                    fs.Flush(true);
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    string reject = CloudRules.RejectReason(total, minimalQualified);
                    if (reject != null)
                        throw new CloudFetchException(reject, 413, null, "size rejected: " + reject);
                    CloudDownloadResult r = new CloudDownloadResult();
                    r.Bytes = total;
                    r.Sha256 = Convert.ToHexString(sha.Hash).ToLowerInvariant();
                    r.Extension = ext;
                    return r;
                }
            }
        }

        private static string ExtensionFromUrl(string url, string mediaType)
        {
            string ext = "";
            try
            {
                string path = new Uri(url).AbsolutePath;
                ext = Path.GetExtension(path).ToLowerInvariant();
            }
            catch { }
            if (ext == ".jpeg" || ext == ".jpg" || ext == ".png" || ext == ".webp") return ext;
            if (mediaType.IndexOf("png", StringComparison.OrdinalIgnoreCase) >= 0) return ".png";
            if (mediaType.IndexOf("webp", StringComparison.OrdinalIgnoreCase) >= 0) return ".webp";
            return ".jpg";
        }
    }
}
