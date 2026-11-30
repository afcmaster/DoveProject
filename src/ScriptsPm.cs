using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Dove
{
    /// <summary>A header change made by a pre-request script (pm.request.headers.add / upsert / remove).</summary>
    public sealed class HeaderOp
    {
        public string Op, Key, Value;
    }

    /// <summary>
    /// The script features that need more than plain values: pm.sendRequest, CryptoJS hashes and encoders,
    /// reading pm.request and changing its headers, and object literals. Still no JavaScript engine:
    /// each form is recognized explicitly, and anything else is reported in the Console.
    /// </summary>
    public partial class ScriptEngine
    {
        public SendOptions Options;
        public ItemRef Item;
        public readonly List<HeaderOp> HeaderOps = new List<HeaderOp>();
        int scriptRequests;
        const int MaxScriptRequests = 20;

        static readonly string[] MetadataNames = { "metadata", "metadata.google.internal", "metadata.azure.internal", "instance-data", "instance-data.ec2.internal" };

        /// <summary>
        /// Decides whether a script may send this request. Cloud metadata and link-local addresses are always
        /// refused (on a cloud VM they hand out the machine's credentials). Other hosts follow Settings →
        /// Script requests: ask once per host per session, always allow, or block.
        /// </summary>
        bool ScriptGate(string method, string url, out string why)
        {
            why = null;
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) { why = L.T("invalid address"); return false; }
            if (++scriptRequests > MaxScriptRequests) { why = L.T("more than 20 requests from one script run"); return false; }
            string host = u.Host.Trim('[', ']').ToLowerInvariant();
            if (Array.IndexOf(MetadataNames, host) >= 0) { why = L.T("cloud metadata address (always blocked)"); return false; }
            var ips = new List<IPAddress>();
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip)) ips.Add(ip);
            else { try { ips.AddRange(Dns.GetHostAddresses(host)); } catch { } }
            foreach (var a in ips)
                if (LinkLocal(a)) { why = L.T("link-local or cloud metadata address (always blocked): ") + a; return false; }
            var opt = Options ?? new SendOptions { ScriptRequests = "block" };
            string policy = (opt.ScriptRequests ?? "ask").ToLowerInvariant();
            if (policy == "allow") return true;
            if (policy == "block") { why = L.T("script requests are blocked (Settings → Script requests)"); return false; }
            lock (opt.ScriptHostsAllowed)
            {
                if (opt.ScriptHostsAllowed.Contains(host)) return true;
                if (opt.ScriptHostsBlocked.Contains(host)) { why = L.T("you refused requests from scripts to ") + host; return false; }
            }
            if (opt.AskScriptRequest == null) { why = L.T("script requests need permission (command line: --allow-script-requests)"); return false; }
            bool ok;
            try { ok = opt.AskScriptRequest(method, url); } catch { ok = false; }
            lock (opt.ScriptHostsAllowed) { if (ok) opt.ScriptHostsAllowed.Add(host); else opt.ScriptHostsBlocked.Add(host); }
            if (!ok) why = L.T("you refused requests from scripts to ") + host;
            return ok;
        }

        static bool LinkLocal(IPAddress a)
        {
            if (a.IsIPv6LinkLocal) return true;
            byte[] b = a.GetAddressBytes();
            if (b.Length == 4) return b[0] == 169 && b[1] == 254;
            if (b.Length == 16) return b[0] == 0xfd && b[1] == 0x00 && b[2] == 0x0e && b[3] == 0xc2; // fd00:ec2::/32 (AWS metadata over IPv6)
            return false;
        }

        // ---------- value types ----------

        /// <summary>CryptoJS WordArray: raw bytes; its default text form is lowercase hex, as in CryptoJS.</summary>
        public sealed class Bytes
        {
            public readonly byte[] B;
            public Bytes(byte[] b) { B = b ?? new byte[0]; }
            public string Hex()
            {
                var sb = new StringBuilder(B.Length * 2);
                foreach (byte x in B) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }

        sealed class CryptoNs { }
        sealed class EncNs { }
        sealed class Encoder { public string Name; }
        sealed class RespProxy { public HttpResult R; }
        sealed class HeadersProxy { public HttpResult R; }
        sealed class ReqProxy { }
        sealed class ReqUrl { }
        sealed class ReqHeaders { }
        sealed class ReqBody { }

        static readonly CryptoNs Crypto = new CryptoNs();
        static readonly EncNs Enc = new EncNs();
        static readonly ReqProxy Req = new ReqProxy();

        static string SpecialText(object v)
        {
            if (v is Bytes) return ((Bytes)v).Hex();
            if (v is Encoder) return ((Encoder)v).Name;
            if (v is RespProxy || v is HeadersProxy || v is CryptoNs || v is EncNs || v is ReqProxy || v is ReqHeaders || v is ReqBody) return "[object Object]";
            return null;
        }

        // ---------- statements ----------

        bool? ExecExtra(string s, TestCtx t)
        {
            string args;
            if (TryCall(s, "pm.sendRequest(", out args))
            {
                SendRequest(args, true);
                return true;
            }
            foreach (string op in new[] { "add", "upsert", "remove" })
            {
                if (!TryCall(s, "pm.request.headers." + op + "(", out args)) continue;
                object v = Eval(args);
                if (v == Unknown) { Log.Add("⚠ " + L.T("header not evaluated: ") + Short(s)); return false; }
                var h = new HeaderOp { Op = op };
                var o = v as JObj;
                if (o != null) { h.Key = o.Str("key"); h.Value = o.Str("value"); }
                else
                {
                    string text = Text(v);
                    int c = text.IndexOf(':');
                    if (op != "remove" && c > 0) { h.Key = text.Substring(0, c).Trim(); h.Value = text.Substring(c + 1).Trim(); }
                    else h.Key = text.Trim();
                }
                if (string.IsNullOrEmpty(h.Key)) return false;
                HeaderOps.Add(h);
                Log.Add("pm.request.headers." + op + "(" + h.Key + ")");
                return true;
            }
            return null;
        }

        // ---------- expressions ----------

        object EvalLiteral(string e)
        {
            if (e.StartsWith("await ")) return Eval(e.Substring(6));
            if (!(e.StartsWith("{") && MatchClose(e, 0) == e.Length - 1)) return Unknown;
            var o = new JObj();
            string inner = e.Substring(1, e.Length - 2);
            foreach (string entry in SplitTop(inner, ','))
            {
                string en = entry.Trim();
                if (en.Length == 0) continue;
                int c = TopIndexOf(en, ':');
                if (c < 0)
                {
                    // shorthand { token }
                    object sv;
                    if (!IsIdent(en) || !aliases.TryGetValue(en, out sv)) return Unknown;
                    o[en] = sv;
                    continue;
                }
                string key = en.Substring(0, c).Trim();
                if (key.Length >= 2 && (key[0] == '"' || key[0] == '\'' || key[0] == '`') && key[key.Length - 1] == key[0]) key = Unquote(key);
                else if (key.StartsWith("[")) return Unknown;
                object val = Eval(en.Substring(c + 1));
                if (val == Unknown) return Unknown;
                o[key] = val;
            }
            return o;
        }

        object BaseExtra(string e, out string rest)
        {
            rest = "";
            string args, after;
            if (StartsWord(e, "CryptoJS")) { rest = e.Substring(8); return Crypto; }
            if (StartsWord(e, "pm.request")) { rest = e.Substring(10); return Req; }
            if (CallPrefix(e, "require(", out args, out after))
            {
                object n = Eval(args);
                if (n is string && ((string)n).ToLowerInvariant() == "crypto-js") { rest = after; return Crypto; }
                return Unknown;
            }
            if (CallPrefix(e, "pm.sendRequest(", out args, out after))
            {
                rest = after;
                return SendRequest(args, false);
            }
            if (CallPrefix(e, "Object.keys(", out args, out after))
            {
                rest = after;
                var o = Eval(args) as JObj;
                if (o == null) return Unknown;
                var list = new List<object>();
                foreach (string k in o.Keys) list.Add(k);
                return list;
            }
            return Unknown;
        }

        static bool StartsWord(string e, string word)
        {
            if (!e.StartsWith(word)) return false;
            return e.Length == word.Length || !(char.IsLetterOrDigit(e[word.Length]) || e[word.Length] == '_' || e[word.Length] == '$');
        }

        bool TryProp(object cur, string id, out object v)
        {
            v = Unknown;
            if (cur is CryptoNs) { if (id == "enc") { v = Enc; return true; } return false; }
            if (cur is EncNs)
            {
                if (id == "Hex" || id == "Base64" || id == "Utf8" || id == "Latin1" || id == "Base64url") { v = new Encoder { Name = id }; return true; }
                return false;
            }
            if (cur is Bytes) { if (id == "sigBytes") { v = new JNum(((Bytes)cur).B.Length.ToString(CultureInfo.InvariantCulture)); return true; } return false; }
            var rp = cur as RespProxy;
            if (rp != null)
            {
                switch (id)
                {
                    case "code": v = new JNum(rp.R.Status.ToString(CultureInfo.InvariantCulture)); return true;
                    case "status": v = rp.R.StatusText; return true;
                    case "responseTime": v = new JNum(rp.R.Ms.ToString(CultureInfo.InvariantCulture)); return true;
                    case "responseSize": v = new JNum(rp.R.Body.Length.ToString(CultureInfo.InvariantCulture)); return true;
                    case "headers": v = new HeadersProxy { R = rp.R }; return true;
                }
                return false;
            }
            if (cur is ReqProxy)
            {
                switch (id)
                {
                    case "url": v = new ReqUrl(); return true;
                    case "headers": v = new ReqHeaders(); return true;
                    case "body": v = new ReqBody(); return true;
                    case "method": v = Item == null ? (object)Unknown : Pm.Method(Pm.Req(Item.Item)); return true;
                }
                return false;
            }
            if (cur is ReqBody)
            {
                var body = Item == null ? null : Pm.Req(Item.Item).Obj("body");
                if (id == "raw") { v = body == null ? "" : (body.Str("raw") ?? ""); return true; }
                if (id == "mode") { v = body == null ? "none" : (body.Str("mode") ?? "none"); return true; }
                return false;
            }
            return false;
        }

        bool TryMethod(object cur, string name, string args, out object v)
        {
            v = Unknown;
            if (cur is CryptoNs)
            {
                var a = SplitTop(args, ',');
                if (name == "AES" || name.StartsWith("PBKDF") || name == "TripleDES" || name == "RC4")
                {
                    Log.Add("⚠ " + L.T("CryptoJS.") + name + L.T(" is not supported (hashes, HMACs and encoders are)."));
                    return true;
                }
                object m = Eval(a.Count > 0 ? a[0] : "");
                if (m == Unknown) return true;
                byte[] msg = ToBytes(m);
                if (name.StartsWith("Hmac"))
                {
                    object k = a.Count > 1 ? Eval(a[1]) : Unknown;
                    if (k == Unknown) return true;
                    HMAC h = HmacFor(name.Substring(4), ToBytes(k));
                    if (h == null) return false;
                    using (h) v = new Bytes(h.ComputeHash(msg));
                    return true;
                }
                HashAlgorithm ha = HashFor(name);
                if (ha == null) return false;
                using (ha) v = new Bytes(ha.ComputeHash(msg));
                return true;
            }
            var enc = cur as Encoder;
            if (enc != null)
            {
                object x = Eval(args);
                if (x == Unknown) return true;
                if (name == "stringify") { v = Encode(ToBytes(x), enc.Name); return true; }
                if (name == "parse") { v = Decode(Text(x), enc.Name); return true; }
                return false;
            }
            var b = cur as Bytes;
            if (b != null && name == "toString")
            {
                if (args.Trim().Length == 0) { v = b.Hex(); return true; }
                var en = Eval(args) as Encoder;
                v = en == null ? (object)Unknown : Encode(b.B, en.Name);
                return true;
            }
            var rp = cur as RespProxy;
            if (rp != null)
            {
                if (name == "json") { object j; v = Json.TryParse(rp.R.Text, out j) ? j : Unknown; return true; }
                if (name == "text") { v = rp.R.Text; return true; }
                return false;
            }
            var hp = cur as HeadersProxy;
            if (hp != null && (name == "get" || name == "has"))
            {
                object n = Eval(args);
                if (n == Unknown) return true;
                string hv = hp.R.Header(Text(n));
                v = name == "has" ? (object)(hv != null) : hv;
                return true;
            }
            if (cur is ReqUrl)
            {
                string raw = Item == null ? "" : (Pm.UrlRaw(Pm.Req(Item.Item)) ?? "");
                if (name == "toString") { v = raw; return true; }
                if (name == "getQueryString") { int q = raw.IndexOf('?'); v = q < 0 ? "" : raw.Substring(q + 1); return true; }
                if (name == "getPath") { v = PathOf(raw); return true; }
                return false;
            }
            if (cur is ReqBody && name == "toString")
            {
                var body = Item == null ? null : Pm.Req(Item.Item).Obj("body");
                v = body == null ? "" : (body.Str("raw") ?? "");
                return true;
            }
            if (cur is ReqHeaders && (name == "get" || name == "has"))
            {
                object n = Eval(args);
                if (n == Unknown) return true;
                string hv = RequestHeader(Text(n));
                v = name == "has" ? (object)(hv != null) : hv;
                return true;
            }
            var str = cur as string;
            if (str != null && (name == "startsWith" || name == "endsWith"))
            {
                object x = Eval(args);
                if (x == Unknown) return true;
                v = name == "startsWith" ? str.StartsWith(Text(x), StringComparison.Ordinal) : str.EndsWith(Text(x), StringComparison.Ordinal);
                return true;
            }
            return false;
        }

        string RequestHeader(string name)
        {
            string found = null;
            if (Item != null)
                foreach (object o in Pm.Headers(Pm.Req(Item.Item)))
                {
                    var h = o as JObj;
                    if (h != null && !h.Bool("disabled") && string.Equals(h.Str("key"), name, StringComparison.OrdinalIgnoreCase)) found = h.Str("value");
                }
            foreach (var op in HeaderOps)
                if (string.Equals(op.Key, name, StringComparison.OrdinalIgnoreCase)) found = op.Op == "remove" ? null : op.Value;
            return found;
        }

        static string PathOf(string raw)
        {
            string r = raw;
            int q = r.IndexOf('?');
            if (q >= 0) r = r.Substring(0, q);
            int s = r.IndexOf("://", StringComparison.Ordinal);
            if (s >= 0) r = r.Substring(s + 3);
            int p = r.IndexOf('/');
            return p < 0 ? "/" : r.Substring(p);
        }

        // ---------- CryptoJS ----------

        static byte[] ToBytes(object v)
        {
            if (v is Bytes) return ((Bytes)v).B;
            if (v == null) return new byte[0];
            return Encoding.UTF8.GetBytes(Text(v));
        }

        static HashAlgorithm HashFor(string name)
        {
            switch (name)
            {
                case "MD5": return MD5.Create();
                case "SHA1": return SHA1.Create();
                case "SHA256": return SHA256.Create();
                case "SHA384": return SHA384.Create();
                case "SHA512": return SHA512.Create();
                default: return null;
            }
        }

        static HMAC HmacFor(string name, byte[] key)
        {
            switch (name)
            {
                case "MD5": return new HMACMD5(key);
                case "SHA1": return new HMACSHA1(key);
                case "SHA256": return new HMACSHA256(key);
                case "SHA384": return new HMACSHA384(key);
                case "SHA512": return new HMACSHA512(key);
                default: return null;
            }
        }

        static string Encode(byte[] b, string enc)
        {
            switch (enc)
            {
                case "Hex": return new Bytes(b).Hex();
                case "Base64": return Convert.ToBase64String(b);
                case "Base64url": return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                case "Latin1": return Encoding.GetEncoding(28591).GetString(b);
                default: return Encoding.UTF8.GetString(b);
            }
        }

        static object Decode(string s, string enc)
        {
            try
            {
                switch (enc)
                {
                    case "Hex":
                        {
                            var b = new byte[s.Length / 2];
                            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
                            return new Bytes(b);
                        }
                    case "Base64": return new Bytes(Convert.FromBase64String(s));
                    case "Base64url":
                        {
                            string t = s.Replace('-', '+').Replace('_', '/');
                            while (t.Length % 4 != 0) t += "=";
                            return new Bytes(Convert.FromBase64String(t));
                        }
                    case "Latin1": return new Bytes(Encoding.GetEncoding(28591).GetBytes(s));
                    default: return new Bytes(Encoding.UTF8.GetBytes(s));
                }
            }
            catch { return Unknown; }
        }

        // ---------- pm.sendRequest ----------

        /// <summary>
        /// pm.sendRequest(urlOrRequest, function (err, res) { ... }) or, as an expression,
        /// (await) pm.sendRequest(urlOrRequest), which returns the response.
        /// </summary>
        object SendRequest(string args, bool statement)
        {
            var parts = SplitTop(args, ',');
            object spec = Eval(parts.Count > 0 ? parts[0] : "");
            if (spec == Unknown)
            {
                Log.Add("⚠ " + L.T("pm.sendRequest: request not evaluated: ") + Short(parts.Count > 0 ? parts[0] : ""));
                return Unknown;
            }
            var p = new Prepared { Method = "GET" };
            var o = spec as JObj;
            if (o == null) p.Url = Vars.Resolve(Text(spec));
            else
            {
                object u = o["url"];
                p.Url = Vars.Resolve(u is JObj ? (((JObj)u).Str("raw") ?? "") : (Json.AsString(u) ?? ""));
                if (!string.IsNullOrEmpty(o.Str("method"))) p.Method = o.Str("method").ToUpperInvariant();
                AddHeaders(p, o["header"] ?? o["headers"]);
                BuildBody(p, o.Obj("body"));
            }
            if (p.Url.Length > 0 && !p.Url.Contains("://")) p.Url = "http://" + p.Url;
            string why;
            HttpResult r;
            if (!ScriptGate(p.Method, p.Url, out why))
            {
                Log.Add("⚠ pm.sendRequest " + L.T("blocked: ") + p.Method + " " + Dove.Log.SafeUrl(p.Url) + " (" + why + ")");
                Dove.Log.Warn("script request blocked: " + p.Method + " " + Dove.Log.SafeUrl(p.Url) + " (" + why + ")");
                r = new HttpResult { Error = L.T("blocked: ") + why, Request = p };
            }
            else r = Runner.Send(p, Options ?? new SendOptions(), null, Log);
            Log.Add("pm.sendRequest: " + p.Method + " " + Dove.Log.SafeUrl(p.Url) + " → " + (r.Error != null ? L.T("error: ") + r.Error : r.Status + " " + r.StatusText));
            var res = r.Error == null ? new RespProxy { R = r } : null;
            if (!statement) return res == null ? (object)Unknown : res;

            if (parts.Count < 2) return res;
            string fn = string.Join(",", parts.GetRange(1, parts.Count - 1).ToArray()).Trim();
            var names = FunctionParams(fn);
            if (names.Count > 0) aliases[names[0]] = r.Error;
            if (names.Count > 1) aliases[names[1]] = res;
            foreach (string st in Split(FunctionBody(fn))) Exec(st, null);
            return res;
        }

        void AddHeaders(Prepared p, object h)
        {
            if (h == null) return;
            var obj = h as JObj;
            if (obj != null) { foreach (string k in obj.Keys) p.Headers.Add(new KeyValuePair<string, string>(k, Vars.Resolve(Json.AsString(obj[k]) ?? ""))); return; }
            var list = h as List<object>;
            if (list != null)
            {
                foreach (object x in list)
                {
                    var j = x as JObj;
                    if (j != null && !j.Bool("disabled") && !string.IsNullOrEmpty(j.Str("key")))
                        p.Headers.Add(new KeyValuePair<string, string>(j.Str("key"), Vars.Resolve(j.Str("value") ?? "")));
                }
                return;
            }
            foreach (string line in (Json.AsString(h) ?? "").Split('\n'))
            {
                int c = line.IndexOf(':');
                if (c > 0) p.Headers.Add(new KeyValuePair<string, string>(line.Substring(0, c).Trim(), Vars.Resolve(line.Substring(c + 1).Trim())));
            }
        }

        void BuildBody(Prepared p, JObj body)
        {
            if (body == null) return;
            string mode = body.Str("mode") ?? "raw";
            var utf8 = new UTF8Encoding(false);
            if (mode == "raw")
            {
                object raw = body["raw"];
                string text = raw is JObj || raw is List<object> ? Json.Write(raw, null) : (Json.AsString(raw) ?? "");
                p.Body = utf8.GetBytes(Vars.Resolve(text));
                if (!p.HasHeader("Content-Type") && (raw is JObj || raw is List<object> || text.TrimStart().StartsWith("{") || text.TrimStart().StartsWith("[")))
                    p.Headers.Add(new KeyValuePair<string, string>("Content-Type", "application/json"));
            }
            else if (mode == "urlencoded")
            {
                var sb = new StringBuilder();
                foreach (object x in body.Arr("urlencoded") ?? new List<object>())
                {
                    var j = x as JObj;
                    if (j == null || j.Bool("disabled")) continue;
                    if (sb.Length > 0) sb.Append('&');
                    sb.Append(Uri.EscapeDataString(Vars.Resolve(j.Str("key") ?? ""))).Append('=').Append(Uri.EscapeDataString(Vars.Resolve(j.Str("value") ?? "")));
                }
                p.Body = utf8.GetBytes(sb.ToString());
                if (!p.HasHeader("Content-Type")) p.Headers.Add(new KeyValuePair<string, string>("Content-Type", "application/x-www-form-urlencoded"));
            }
            else Log.Add("⚠ " + L.T("pm.sendRequest: body mode not supported: ") + mode);
        }

        static List<string> FunctionParams(string fn)
        {
            var list = new List<string>();
            string f = fn.Trim();
            string inside = null;
            if (f.StartsWith("function"))
            {
                int a = f.IndexOf('('), b = a < 0 ? -1 : f.IndexOf(')', a);
                if (a >= 0 && b > a) inside = f.Substring(a + 1, b - a - 1);
            }
            else
            {
                int arrow = f.IndexOf("=>", StringComparison.Ordinal);
                if (arrow > 0) inside = f.Substring(0, arrow).Trim().Trim('(', ')');
            }
            if (inside == null) return list;
            foreach (string n in inside.Split(',')) { string t = n.Trim(); if (t.Length > 0) list.Add(t); }
            return list;
        }
    }
}
