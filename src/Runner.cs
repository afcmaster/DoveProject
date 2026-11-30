using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Dove
{
    public class SendOptions
    {
        public bool VerifySsl = true;
        public bool FollowRedirects = true;
        public int TimeoutMs = 30000;
        public CookieContainer Cookies = new CookieContainer();
        public List<ClientCert> Certificates = new List<ClientCert>();
        /// <summary>Largest response body Dove reads (after decompression). 0 = no limit.</summary>
        public long MaxResponseBytes = 100L * 1024 * 1024;
        /// <summary>Requests sent by collection scripts (pm.sendRequest): "ask", "allow" or "block".</summary>
        public string ScriptRequests = "ask";
        /// <summary>Asks the user (method, url) whether a script may send this request. Null = cannot ask (blocked).</summary>
        public Func<string, string, bool> AskScriptRequest;
        public readonly HashSet<string> ScriptHostsAllowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> ScriptHostsBlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public class Prepared
    {
        public string Method;
        public string Url;
        public readonly List<KeyValuePair<string, string>> Headers = new List<KeyValuePair<string, string>>();
        public byte[] Body;
        public ICredentials Credentials;

        public bool HasHeader(string name)
        {
            foreach (var h in Headers) if (string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    public class HttpResult
    {
        public int Status;
        public string StatusText = "";
        public long Ms;
        public byte[] Body = new byte[0];
        public string ContentType = "";
        public readonly List<KeyValuePair<string, string>> Headers = new List<KeyValuePair<string, string>>();
        public string Error;
        public string FinalUrl;
        public Prepared Request;
        string text;

        public string Header(string name)
        {
            foreach (var h in Headers) if (string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)) return h.Value;
            return null;
        }

        public Encoding Charset
        {
            get
            {
                var m = Regex.Match(ContentType ?? "", @"charset\s*=\s*""?([^;"" ]+)", RegexOptions.IgnoreCase);
                if (m.Success) { try { return Encoding.GetEncoding(m.Groups[1].Value); } catch { } }
                return new UTF8Encoding(false);
            }
        }

        public string Text
        {
            get
            {
                if (text == null)
                {
                    var b = Body ?? new byte[0];
                    if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) text = Encoding.UTF8.GetString(b, 3, b.Length - 3);
                    else text = Charset.GetString(b);
                }
                return text;
            }
        }

        public bool LooksBinary
        {
            get
            {
                string ct = (ContentType ?? "").ToLowerInvariant();
                if (ct.StartsWith("image/") || ct.StartsWith("audio/") || ct.StartsWith("video/") || ct.Contains("octet-stream") || ct.Contains("application/pdf") || ct.Contains("zip")) return true;
                int n = Math.Min(Body.Length, 2000);
                for (int i = 0; i < n; i++) if (Body[i] == 0) return true;
                return false;
            }
        }
    }

    public static class Runner
    {
        static readonly Regex SchemeRx = new Regex(@"^[a-zA-Z][a-zA-Z0-9+.\-]*://");

        public static void InitNetwork()
        {
            // .NET 4.5/4.6 start with SSL3/TLS 1.0 only: enable TLS 1.1/1.2 (and 1.3 when Windows has it).
            try
            {
                var p = ServicePointManager.SecurityProtocol;
                if ((int)p != 0) ServicePointManager.SecurityProtocol = p | (SecurityProtocolType)768 | (SecurityProtocolType)3072;
            }
            catch { }
            try
            {
                var p = ServicePointManager.SecurityProtocol;
                if ((int)p != 0) ServicePointManager.SecurityProtocol = p | (SecurityProtocolType)12288;
            }
            catch { }
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.DefaultConnectionLimit = 16;
            try
            {
                // Windows proxy with the user's credentials (corporate proxies)
                if (WebRequest.DefaultWebProxy != null) WebRequest.DefaultWebProxy.Credentials = CredentialCache.DefaultCredentials;
            }
            catch { }
        }

        static string MimeFor(string lang)
        {
            switch ((lang ?? "").ToLowerInvariant())
            {
                case "json": return "application/json";
                case "xml": return "application/xml";
                case "html": return "text/html";
                case "javascript": return "application/javascript";
                default: return "text/plain";
            }
        }

        public static Prepared Prepare(ItemRef r, Resolver v, List<string> log)
        {
            var req = Pm.Req(r.Item);
            var p = new Prepared();
            p.Method = Pm.Method(req);

            // URL + path variables
            string url = v.Resolve(Pm.UrlRaw(req) ?? "").Trim();
            var uo = req.Obj("url");
            if (uo != null && uo.Arr("variable") != null)
            {
                foreach (object o in uo.Arr("variable"))
                {
                    var pv = o as JObj;
                    if (pv == null) continue;
                    string key = pv.Str("key");
                    if (string.IsNullOrEmpty(key)) continue;
                    string val = v.Resolve(pv.Str("value") ?? "");
                    url = Regex.Replace(url, "(?<=/):" + Regex.Escape(key) + "(?=/|\\?|#|$)", val.Replace("$", "$$"));
                }
            }
            if (url.Length > 0 && !SchemeRx.IsMatch(url)) url = "http://" + url;
            if (url.Length > 32768)
                throw new InvalidOperationException(L.T("The URL is longer than 32 KB after variables were replaced. Check for variables that expand into each other."));
            p.Url = url;
            var unknown = Resolver.Unresolved(url);
            for (int i = 0; i < unknown.Count && i < 10; i++) log.Add(L.T("⚠ undefined variable: ") + "{{" + unknown[i] + "}}");
            if (unknown.Count > 10) log.Add(L.T("⚠ undefined variables: ") + (unknown.Count - 10) + L.T(" more"));

            // headers
            foreach (object o in Pm.Headers(req))
            {
                var h = o as JObj;
                if (h == null || h.Bool("disabled")) continue;
                string k = v.Resolve(h.Str("key") ?? "").Trim();
                if (k.Length == 0) continue;
                p.Headers.Add(new KeyValuePair<string, string>(k, v.Resolve(h.Str("value") ?? "")));
            }

            ApplyAuth(r, p, v, log);
            BuildBody(req, p, v, log);
            return p;
        }

        static void ApplyAuth(ItemRef r, Prepared p, Resolver v, List<string> log)
        {
            ItemRef from;
            var auth = Pm.EffectiveAuth(r, out from);
            if (auth == null) return;
            string type = auth.Str("type");
            Func<string, string> P = k => v.Resolve(Pm.AuthParam(auth, k) ?? "");
            switch (type)
            {
                case "bearer":
                    if (!p.HasHeader("Authorization")) p.Headers.Add(new KeyValuePair<string, string>("Authorization", "Bearer " + P("token")));
                    break;
                case "basic":
                    if (!p.HasHeader("Authorization"))
                        p.Headers.Add(new KeyValuePair<string, string>("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(P("username") + ":" + P("password")))));
                    break;
                case "apikey":
                    {
                        string key = P("key"), val = P("value");
                        if (key.Length == 0) break;
                        if (P("in") == "query") p.Url = AddQuery(p.Url, key, val);
                        else p.Headers.Add(new KeyValuePair<string, string>(key, val));
                        break;
                    }
                case "oauth2":
                    {
                        string token = P("accessToken");
                        if (token.Length == 0) { log.Add(L.T("⚠ OAuth 2.0 without accessToken: get a token and paste it in Auth.")); break; }
                        if (P("addTokenTo") == "queryParams") p.Url = AddQuery(p.Url, "access_token", token);
                        else if (!p.HasHeader("Authorization"))
                        {
                            string prefix = Pm.AuthParam(auth, "headerPrefix");
                            if (prefix == null) prefix = "Bearer";
                            p.Headers.Add(new KeyValuePair<string, string>("Authorization", (prefix.Length > 0 ? prefix + " " : "") + token));
                        }
                        break;
                    }
                case "ntlm":
                case "digest":
                    try
                    {
                        var cache = new CredentialCache();
                        cache.Add(new Uri(p.Url), type == "ntlm" ? "NTLM" : "Digest", new NetworkCredential(P("username"), P("password"), P("domain")));
                        p.Credentials = cache;
                    }
                    catch (Exception ex) { log.Add("⚠ " + type + ": " + ex.Message); }
                    break;
                default:
                    log.Add(L.T("⚠ unsupported auth type: ") + type);
                    break;
            }
        }

        static string AddQuery(string url, string k, string v)
        {
            return url + (url.Contains("?") ? "&" : "?") + Uri.EscapeDataString(k) + "=" + Uri.EscapeDataString(v);
        }

        static string FormEncode(string s)
        {
            return Uri.EscapeDataString(s ?? "").Replace("%20", "+");
        }

        static void BuildBody(JObj req, Prepared p, Resolver v, List<string> log)
        {
            var body = req.Obj("body");
            if (body == null || body.Bool("disabled")) return;
            string mode = body.Str("mode") ?? "none";
            var utf8 = new UTF8Encoding(false);
            switch (mode)
            {
                case "raw":
                    {
                        string raw = body.Str("raw") ?? "";
                        p.Body = utf8.GetBytes(v.Resolve(raw));
                        if (!p.HasHeader("Content-Type"))
                        {
                            var opt = body.Obj("options");
                            var ro = opt == null ? null : opt.Obj("raw");
                            string lang = ro == null ? null : ro.Str("language");
                            if (lang == null) lang = "text";
                            p.Headers.Add(new KeyValuePair<string, string>("Content-Type", MimeFor(lang)));
                        }
                        break;
                    }
                case "urlencoded":
                    {
                        var parts = new List<string>();
                        foreach (object o in body.Arr("urlencoded") ?? new List<object>())
                        {
                            var j = o as JObj;
                            if (j == null || j.Bool("disabled")) continue;
                            string k = v.Resolve(j.Str("key") ?? "");
                            if (k.Length == 0) continue;
                            parts.Add(FormEncode(k) + "=" + FormEncode(v.Resolve(j.Str("value") ?? "")));
                        }
                        p.Body = utf8.GetBytes(string.Join("&", parts.ToArray()));
                        if (!p.HasHeader("Content-Type")) p.Headers.Add(new KeyValuePair<string, string>("Content-Type", "application/x-www-form-urlencoded"));
                        break;
                    }
                case "formdata":
                    {
                        string boundary = "----DoveBoundary" + Guid.NewGuid().ToString("N");
                        var ms = new MemoryStream();
                        foreach (object o in body.Arr("formdata") ?? new List<object>())
                        {
                            var j = o as JObj;
                            if (j == null || j.Bool("disabled")) continue;
                            string k = v.Resolve(j.Str("key") ?? "");
                            if (k.Length == 0) continue;
                            Write(ms, utf8, "--" + boundary + "\r\n");
                            if (j.Str("type") == "file")
                            {
                                string src = FirstSrc(j["src"]);
                                if (string.IsNullOrEmpty(src) || !File.Exists(src))
                                {
                                    log.Add(L.T("⚠ file not found for field ") + k + ": " + src);
                                    Write(ms, utf8, "Content-Disposition: form-data; name=\"" + k + "\"; filename=\"\"\r\nContent-Type: application/octet-stream\r\n\r\n\r\n");
                                    continue;
                                }
                                Write(ms, utf8, "Content-Disposition: form-data; name=\"" + k + "\"; filename=\"" + Path.GetFileName(src) + "\"\r\n");
                                Write(ms, utf8, "Content-Type: " + (j.Str("contentType") ?? "application/octet-stream") + "\r\n\r\n");
                                byte[] fb = File.ReadAllBytes(src);
                                ms.Write(fb, 0, fb.Length);
                                Write(ms, utf8, "\r\n");
                            }
                            else
                            {
                                Write(ms, utf8, "Content-Disposition: form-data; name=\"" + k + "\"\r\n");
                                string ct = j.Str("contentType");
                                if (!string.IsNullOrEmpty(ct)) Write(ms, utf8, "Content-Type: " + ct + "\r\n");
                                Write(ms, utf8, "\r\n" + v.Resolve(j.Str("value") ?? "") + "\r\n");
                            }
                        }
                        Write(ms, utf8, "--" + boundary + "--\r\n");
                        p.Body = ms.ToArray();
                        p.Headers.RemoveAll(h => string.Equals(h.Key, "Content-Type", StringComparison.OrdinalIgnoreCase) && h.Value.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase));
                        if (!p.HasHeader("Content-Type")) p.Headers.Add(new KeyValuePair<string, string>("Content-Type", "multipart/form-data; boundary=" + boundary));
                        break;
                    }
                case "file":
                    {
                        var f = body.Obj("file");
                        string src = f == null ? null : FirstSrc(f["src"]);
                        if (string.IsNullOrEmpty(src) || !File.Exists(src)) { log.Add(L.T("⚠ body file not found: ") + src); break; }
                        p.Body = File.ReadAllBytes(src);
                        if (!p.HasHeader("Content-Type")) p.Headers.Add(new KeyValuePair<string, string>("Content-Type", "application/octet-stream"));
                        break;
                    }
                case "graphql":
                    {
                        var g = body.Obj("graphql") ?? new JObj();
                        var o = new JObj();
                        o["query"] = v.Resolve(g.Str("query") ?? "");
                        string vars = v.Resolve(g.Str("variables") ?? "").Trim();
                        object parsed;
                        if (vars.Length > 0 && Json.TryParse(vars, out parsed)) o["variables"] = parsed;
                        else if (vars.Length > 0) log.Add(L.T("⚠ GraphQL variables are not valid JSON"));
                        p.Body = utf8.GetBytes(Json.Write(o, null));
                        if (!p.HasHeader("Content-Type")) p.Headers.Add(new KeyValuePair<string, string>("Content-Type", "application/json"));
                        break;
                    }
            }
        }

        static string FirstSrc(object src)
        {
            var a = src as List<object>;
            if (a != null) return a.Count > 0 ? Json.AsString(a[0]) : null;
            return Json.AsString(src);
        }

        static void Write(Stream s, Encoding e, string text)
        {
            byte[] b = e.GetBytes(text);
            s.Write(b, 0, b.Length);
        }

        static readonly string[] SafeOnRedirect = { "Accept", "Accept-Language", "Accept-Encoding", "User-Agent", "Cache-Control" };

        /// <summary>
        /// Sends the request and follows redirects itself (up to 10). When a redirect goes to another origin
        /// (host, port or scheme), only harmless headers go along: auth, API keys, cookies set by hand and
        /// credentials are dropped, so a server cannot forward your secrets to another site.
        /// </summary>
        public static HttpResult Send(Prepared p, SendOptions o, Action<HttpWebRequest> onCreated, List<string> log)
        {
            var cur = p;
            long total = 0;
            HttpResult r = null;
            for (int hop = 0; ; hop++)
            {
                r = SendOnce(cur, o, onCreated, log);
                total += r.Ms;
                if (r.Error != null || !o.FollowRedirects || !IsRedirect(r.Status)) break;
                string loc = r.Header("Location");
                if (string.IsNullOrEmpty(loc)) break;
                if (hop >= 10) { r.Error = L.T("Too many redirects (more than 10)."); break; }
                Uri from = new Uri(cur.Url), next;
                if (!Uri.TryCreate(from, loc, out next) || (next.Scheme != "http" && next.Scheme != "https"))
                {
                    log.Add("⚠ " + L.T("redirect to an unsupported address was not followed: ") + loc);
                    break;
                }
                var np = new Prepared { Url = next.AbsoluteUri, Method = cur.Method, Body = cur.Body, Credentials = cur.Credentials };
                if (r.Status == 303 || ((r.Status == 301 || r.Status == 302) && cur.Method == "POST")) { np.Method = "GET"; np.Body = null; }
                bool sameOrigin = next.Scheme == from.Scheme && string.Equals(next.Host, from.Host, StringComparison.OrdinalIgnoreCase) && next.Port == from.Port;
                var removed = new List<string>();
                foreach (var h in cur.Headers)
                {
                    bool keep = sameOrigin || Array.Exists(SafeOnRedirect, x => string.Equals(x, h.Key, StringComparison.OrdinalIgnoreCase))
                                || (np.Body != null && string.Equals(h.Key, "Content-Type", StringComparison.OrdinalIgnoreCase));
                    if (np.Body == null && string.Equals(h.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)) keep = false;
                    if (keep) np.Headers.Add(h); else if (!sameOrigin) removed.Add(h.Key);
                }
                if (!sameOrigin)
                {
                    np.Credentials = null;
                    if (np.Body != null) { log.Add("⚠ " + L.T("redirect to another site: the request body was not sent again")); np.Body = null; if (np.Method != "GET" && np.Method != "HEAD") np.Method = "GET"; }
                }
                log.Add(L.T("redirect ") + r.Status + " → " + Log.SafeUrl(np.Url));
                if (removed.Count > 0)
                {
                    string names = string.Join(", ", removed.ToArray());
                    log.Add("⚠ " + L.T("redirect to another site: headers not sent there: ") + names);
                    Log.Warn("redirect from " + from.Host + " to " + next.Host + ": headers not forwarded: " + names);
                }
                cur = np;
            }
            r.Ms = total;
            r.Request = p;
            r.FinalUrl = cur.Url;
            return r;
        }

        static bool IsRedirect(int s) { return s == 301 || s == 302 || s == 303 || s == 307 || s == 308; }

        /// <summary>0 = complete, 1 = larger than max, 2 = the whole-request deadline passed.</summary>
        static int CopyLimited(Stream src, Stream dst, long max, Stopwatch sw, int timeoutMs)
        {
            var buf = new byte[81920];
            long total = 0;
            int n;
            while ((n = src.Read(buf, 0, buf.Length)) > 0)
            {
                total += n;
                if (max > 0 && total > max) return 1;
                if (timeoutMs > 0 && sw.ElapsedMilliseconds > timeoutMs) return 2;
                dst.Write(buf, 0, n);
            }
            return 0;
        }

        static HttpResult SendOnce(Prepared p, SendOptions o, Action<HttpWebRequest> onCreated, List<string> log)
        {
            var r = new HttpResult();
            r.Request = p;
            var sw = Stopwatch.StartNew();
            HttpWebRequest req;
            try
            {
                req = (HttpWebRequest)WebRequest.Create(p.Url);
            }
            catch (Exception ex)
            {
                r.Error = L.T("Invalid URL: ") + Log.SafeUrl(p.Url) + " (" + ex.Message + ")";
                Log.Warn("invalid url: " + Log.SafeUrl(p.Url) + " (" + ex.Message + ")");
                return r;
            }
            req.Method = p.Method;
            req.AllowAutoRedirect = false; // followed by Send(), which strips secrets on cross-site redirects
            req.Timeout = o.TimeoutMs;
            req.ReadWriteTimeout = o.TimeoutMs;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.CookieContainer = o.Cookies;
            req.UserAgent = "AFCMasterDove/" + L.Version;
            req.Accept = "*/*";
            string urlForLog = p.Url;
            bool verify = o.VerifySsl;
            req.ServerCertificateValidationCallback = (sender, cert, chain, errors) =>
            {
                bool ok = !verify || errors == System.Net.Security.SslPolicyErrors.None;
                Log.Certificate(urlForLog, cert, chain, errors, ok);
                return ok;
            };
            if (p.Credentials != null) req.Credentials = p.Credentials;
            var clientCert = ClientCerts.For(o.Certificates, p.Url, log);
            if (clientCert != null)
            {
                req.ClientCertificates.Add(clientCert);
                log.Add(L.T("client certificate: ") + clientCert.Subject);
            }

            foreach (var h in p.Headers)
            {
                try { SetHeader(req, h.Key, h.Value, log); }
                catch (Exception ex) { log.Add(L.T("⚠ header skipped ") + h.Key + ": " + ex.Message); }
            }

            try
            {
                if (onCreated != null) onCreated(req);
                bool noBody = p.Method == "GET" || p.Method == "HEAD";
                if (p.Body != null && p.Body.Length > 0)
                {
                    if (noBody) log.Add(L.T("⚠ body skipped: .NET does not send a body with ") + p.Method);
                    else
                    {
                        req.ContentLength = p.Body.Length;
                        using (var rs = req.GetRequestStream()) rs.Write(p.Body, 0, p.Body.Length);
                    }
                }
                else if (!noBody)
                {
                    req.ContentLength = 0;
                }

                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException wex)
                {
                    resp = wex.Response as HttpWebResponse;
                    if (resp == null) { r.Error = Describe(wex); r.Ms = sw.ElapsedMilliseconds; Log.Error("request failed: " + p.Method + " " + Log.SafeUrl(p.Url) + " after " + r.Ms + " ms", wex); return r; }
                }
                using (resp)
                {
                    var ms = new MemoryStream();
                    int copied = 0;
                    using (var s = resp.GetResponseStream())
                        if (s != null) copied = CopyLimited(s, ms, o.MaxResponseBytes, sw, o.TimeoutMs);
                    if (copied == 2)
                    {
                        r.Error = L.T("Timed out. The whole request took longer than ") + (o.TimeoutMs / 1000) + L.T(" s (Settings → Timeout); Dove stopped reading the response.");
                        r.Ms = sw.ElapsedMilliseconds;
                        Log.Warn("response stopped at the deadline (" + o.TimeoutMs + " ms): " + p.Method + " " + Log.SafeUrl(p.Url));
                        try { req.Abort(); } catch { }
                        return r;
                    }
                    if (copied == 1)
                    {
                        long mb = o.MaxResponseBytes / (1024 * 1024);
                        r.Error = L.T("The response is larger than ") + mb + L.T(" MB (after decompression); Dove stopped reading it. Change the limit in Settings → Maximum response size.");
                        r.Ms = sw.ElapsedMilliseconds;
                        Log.Warn("response over " + mb + " MB stopped: " + p.Method + " " + Log.SafeUrl(p.Url));
                        try { req.Abort(); } catch { }
                        return r;
                    }
                    r.Body = ms.ToArray();
                    r.Ms = sw.ElapsedMilliseconds;
                    r.Status = (int)resp.StatusCode;
                    r.StatusText = resp.StatusDescription ?? "";
                    r.ContentType = resp.ContentType ?? "";
                    r.FinalUrl = resp.ResponseUri != null ? resp.ResponseUri.ToString() : p.Url;
                    foreach (string k in resp.Headers.AllKeys)
                    {
                        string[] vals = resp.Headers.GetValues(k);
                        if (vals == null) continue;
                        if (string.Equals(k, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
                            r.Headers.Add(new KeyValuePair<string, string>(k, resp.Headers[k]));
                        else foreach (string v in vals) r.Headers.Add(new KeyValuePair<string, string>(k, v));
                    }
                }
            }
            catch (WebException wex)
            {
                r.Error = Describe(wex);
                r.Ms = sw.ElapsedMilliseconds;
                Log.Error("request failed: " + p.Method + " " + Log.SafeUrl(p.Url) + " after " + r.Ms + " ms", wex);
            }
            catch (Exception ex)
            {
                r.Error = ex.Message;
                r.Ms = sw.ElapsedMilliseconds;
                Log.Error("request failed: " + p.Method + " " + Log.SafeUrl(p.Url), ex);
            }
            if (r.Error == null)
            {
                string line = p.Method + " " + Log.SafeUrl(p.Url) + " -> " + r.Status + " " + r.StatusText + ", " + r.Ms + " ms, " + r.Body.Length + " B";
                if (r.Status == 407) Log.Warn(line + " (the proxy requires authentication: Proxy-Authenticate=" + r.Header("Proxy-Authenticate") + ")");
                else Log.Info(line);
            }
            return r;
        }

        static string Describe(WebException ex)
        {
            string msg = ex.Message;
            if (ex.InnerException != null && ex.InnerException.Message != msg) msg += " → " + ex.InnerException.Message;
            switch (ex.Status)
            {
                case WebExceptionStatus.TrustFailure:
                    return msg + "\r\n" + L.T("Untrusted certificate. For test environments, turn off Settings → Verify SSL certificate.");
                case WebExceptionStatus.NameResolutionFailure:
                    return msg + "\r\n" + L.T("Could not resolve the host name (DNS).");
                case WebExceptionStatus.Timeout:
                    return L.T("Timed out. ") + msg;
                case WebExceptionStatus.SecureChannelFailure:
                    return msg + "\r\n" + L.T("The secure connection could not be set up. If the server requires a client certificate (mTLS), add it in Settings → Client certificates; otherwise check the TLS versions the server accepts.");
                case WebExceptionStatus.RequestCanceled:
                    return L.T("Request cancelled.");
                default:
                    return msg;
            }
        }

        static void SetHeader(HttpWebRequest req, string k, string v, List<string> log)
        {
            switch (k.ToLowerInvariant())
            {
                case "accept": req.Accept = v; break;
                case "content-type": req.ContentType = v; break;
                case "user-agent": req.UserAgent = v; break;
                case "referer": req.Referer = v; break;
                case "host": req.Host = v; break;
                case "content-length": break;
                case "transfer-encoding": break;
                case "connection":
                    if (v.Equals("close", StringComparison.OrdinalIgnoreCase)) req.KeepAlive = false;
                    else if (!v.Equals("keep-alive", StringComparison.OrdinalIgnoreCase)) req.Connection = v;
                    break;
                case "expect":
                    if (!v.Equals("100-continue", StringComparison.OrdinalIgnoreCase)) req.Expect = v;
                    break;
                case "date":
                    {
                        DateTime d;
                        if (DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out d)) req.Date = d;
                        break;
                    }
                case "if-modified-since":
                    {
                        DateTime d;
                        if (DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out d)) req.IfModifiedSince = d;
                        break;
                    }
                case "range":
                    {
                        var m = Regex.Match(v, @"^\s*bytes\s*=\s*(\d+)\s*-\s*(\d*)\s*$");
                        if (!m.Success) { log.Add(L.T("⚠ unsupported Range: ") + v); break; }
                        if (m.Groups[2].Value.Length > 0) req.AddRange(long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value));
                        else req.AddRange(long.Parse(m.Groups[1].Value));
                        break;
                    }
                case "accept-encoding":
                    {
                        // .NET Framework only decompresses gzip and deflate: drop br
                        var keep = new List<string>();
                        foreach (string part in v.Split(','))
                            if (part.Trim().Length > 0 && !part.Trim().StartsWith("br", StringComparison.OrdinalIgnoreCase)) keep.Add(part.Trim());
                        if (keep.Count > 0) req.Headers["Accept-Encoding"] = string.Join(", ", keep.ToArray());
                        break;
                    }
                default:
                    req.Headers.Add(k, v);
                    break;
            }
        }
    }
}
