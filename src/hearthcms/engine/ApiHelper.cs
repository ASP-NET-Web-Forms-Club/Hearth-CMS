using Newtonsoft.Json;
using System.Web;

namespace System
{
    public static class ApiHelper
    {
        static HttpRequest Request
        {
            get
            {
                if (HttpContext.Current == null)
                    throw new InvalidOperationException("ApiHelper called outside an HTTP request.");
                return HttpContext.Current.Request;
            }
        }

        static HttpResponse Response
        {
            get
            {
                if (HttpContext.Current == null)
                    throw new InvalidOperationException("ApiHelper called outside an HTTP request.");
                return HttpContext.Current.Response;
            }
        }

        public static string GetBaseUrl()
        {
            Uri url = Request.Url;
            return string.Format("{0}://{1}{2}",
                url.Scheme, url.Host,
                url.IsDefaultPort ? "" : ":" + url.Port);
        }

        // ===== Cache-Control policy =====
        // One rule for every dynamic response:
        //   public HTML page (status 200, marked by the public page writer) -> "no-cache" + ETag
        //   everything else (admin, APIs, 404s, redirects, plain text)     -> "no-store"
        // Handlers never set Cache-Control themselves. The public page writer opts
        // in by setting the PublicHtmlKey item; anything not marked is no-store.
        public const string PublicHtmlKey = "Hearth.PublicHtml";
        public const string ETagKey = "Hearth.ETag";
        const string CacheControlSetKey = "Hearth.CacheControlSet";

        // The Cache-Control value this request should carry.
        public static string CacheControlFor(HttpContext ctx)
        {
            if (ctx == null) return "no-store";
            int status = ctx.Response.StatusCode;
            bool publicHtml = ctx.Items[PublicHtmlKey] != null && (status == 200 || status == 304);
            return publicHtml ? "no-cache" : "no-store";
        }

        // Sets Cache-Control once (idempotent) and drops Pragma/Expires. Must run
        // before Flush() sends the headers. AppendHeader("Cache-Control") also
        // suppresses the "private" value ASP.NET would otherwise generate.
        public static void ApplyCacheControl()
        {
            var ctx = HttpContext.Current;
            if (ctx == null || ctx.Items[CacheControlSetKey] != null) return;
            ctx.Items[CacheControlSetKey] = true;
            try
            {
                if (ctx.Response.HeadersWritten) return;
                try { ctx.Response.Headers.Remove("Pragma"); ctx.Response.Headers.Remove("Expires"); } catch { }
                string cc = CacheControlFor(ctx);
                ctx.Response.AppendHeader("Cache-Control", cc);

                // Public HTML: emit the ETag before Flush. Written raw (Headers
                // collection), not via AppendHeader/Cache.SetETag, which ASP.NET's
                // HttpCachePolicy drops for non-public cacheability.
                string etag = ctx.Items[ETagKey] as string;
                if (etag != null && cc == "no-cache")
                {
                    try { ctx.Response.Headers["ETag"] = etag; }
                    catch (PlatformNotSupportedException) { ctx.Response.AddHeader("ETag", etag); }
                }
            }
            catch (HttpException) { }
        }

        // ===== ETag helpers (public HTML) =====
        public static string ComputeETag(string body)
        {
            using (var sha = Security.Cryptography.SHA1.Create())
            {
                byte[] hash = sha.ComputeHash(Text.Encoding.UTF8.GetBytes(body ?? ""));
                var sb = new Text.StringBuilder(48);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return "\"" + sb.ToString(0, 24) + "\"";
            }
        }

        // RFC 7232 weak comparison for If-None-Match: accepts a list, W/ prefixes,
        // "*" and values a client sent without quotes.
        public static bool ETagMatches(string ifNoneMatch, string etag)
        {
            if (string.IsNullOrEmpty(ifNoneMatch) || string.IsNullOrEmpty(etag)) return false;
            string want = etag.Trim('"');
            foreach (string part in ifNoneMatch.Split(','))
            {
                string p = part.Trim();
                if (p == "*") return true;
                if (p.StartsWith("W/", StringComparison.OrdinalIgnoreCase)) p = p.Substring(2);
                if (p.Trim('"') == want) return true;
            }
            return false;
        }

        // Writes a public HTML page: marks it public (no-cache), adds the ETag and
        // answers a matching conditional GET with 304 Not Modified. Ends the response.
        public static void SendPublicHtml(string html, string contentType, string etag)
        {
            var ctx = HttpContext.Current;
            bool isGet = string.Equals(ctx.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase)
                      || string.Equals(ctx.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase);
            if (ctx.Response.StatusCode == 200 && isGet)
            {
                if (string.IsNullOrEmpty(etag)) etag = ComputeETag(html);
                ctx.Items[PublicHtmlKey] = true;
                // Not AppendHeader("ETag"): ASP.NET routes that into HttpCachePolicy,
                // which drops the ETag unless cacheability is Public. The raw header
                // is written in Global.Application_PreSendRequestHeaders instead.
                ctx.Items[ETagKey] = etag;
                if (ETagMatches(ctx.Request.Headers["If-None-Match"], etag))
                {
                    ctx.Response.StatusCode = 304;
                    ctx.Response.SuppressContent = true;
                    EndResponse();
                    return;
                }
            }
            ctx.Response.ContentType = contentType;
            ctx.Response.Write(html);
            EndResponse();
        }

        public static void EndResponse()
        {
            ApplyCacheControl();                 // before Flush sends the headers
            Response.TrySkipIisCustomErrors = true;
            try { Response.Flush(); } catch { }
            Response.SuppressContent = true;
            HttpContext.Current.ApplicationInstance.CompleteRequest();
        }

        public static void WriteHtml(string html)
        {
            Response.ContentType = "text/html; charset=utf-8";
            Response.Write(html);
        }

        public static void WriteJson(object obj)
        {
            Response.ContentType = "application/json";
            Response.Write(JsonConvert.SerializeObject(obj));
        }

        public static void WriteSuccess(string message = "Success")
        {
            WriteJson(new { success = true, message });
        }

        public static void WriteSuccess(string message, object data)
        {
            WriteJson(new { success = true, message, data });
        }

        public static void WriteError(string message, int statusCode = 400)
        {
            Response.StatusCode = statusCode;
            WriteJson(new { success = false, message });
        }

        public static void Redirect(string url)
        {
            Response.Redirect(url, false);
            ApplyCacheControl();                 // redirects are no-store
            HttpContext.Current.ApplicationInstance.CompleteRequest();
        }
    }
}
