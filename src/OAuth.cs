using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Dove
{
    public class TokenInfo
    {
        public string Access, Refresh, Type, Scope, IdToken;
        public DateTime? Expires;

        public string Describe()
        {
            if (string.IsNullOrEmpty(Access)) return L.T("no token");
            if (!Expires.HasValue) return L.T("token set (no expiry given)");
            var left = Expires.Value - DateTime.Now;
            if (left.TotalSeconds <= 0) return L.T("token expired at ") + Expires.Value.ToString("HH:mm:ss");
            return L.T("token valid until ") + Expires.Value.ToString("HH:mm:ss") + (Refresh != null ? L.T(" (refresh token kept for this session)") : "");
        }
    }

    /// <summary>
    /// OAuth 2.0 the way Postman stores it in a collection (auth type "oauth2"): client credentials,
    /// password, authorization code (with or without PKCE) and implicit. Tokens go into the auth's
    /// accessToken parameter; refresh tokens and expiry times stay in memory for the session only.
    /// Dove only contacts the authorization and token URLs the user configured.
    /// </summary>
    public static class OAuth
    {
        public const string PostmanCallback = "https://oauth.pstmn.io/v1/callback";
        static readonly Dictionary<string, TokenInfo> cache = new Dictionary<string, TokenInfo>();

        public static Func<string, string> Params(JObj auth, Resolver v)
        {
            return k => v == null ? (Pm.AuthParam(auth, k) ?? "") : v.Resolve(Pm.AuthParam(auth, k) ?? "");
        }

        public static string Grant(Func<string, string> P)
        {
            string g = (P("grant_type") ?? "").Trim();
            if (g.Length == 0) return "authorization_code";
            if (g == "password") return "password_credentials";
            return g;
        }

        public static bool Interactive(string grant)
        {
            return grant == "authorization_code" || grant == "authorization_code_with_pkce" || grant == "implicit";
        }

        static string CacheKey(Func<string, string> P) { return P("accessTokenUrl") + "|" + P("authUrl") + "|" + P("clientId") + "|" + P("scope"); }

        public static TokenInfo Cached(Func<string, string> P)
        {
            TokenInfo t;
            lock (cache) return cache.TryGetValue(CacheKey(P), out t) ? t : null;
        }

        public static string RedirectUri(Func<string, string> P)
        {
            string r = P("redirect_uri");
            return string.IsNullOrEmpty(r) ? PostmanCallback : r;
        }

        // ---------- token endpoint ----------

        public static TokenInfo ClientCredentials(Func<string, string> P, JObj auth, SendOptions opt, List<string> log)
        {
            var f = new List<KeyValuePair<string, string>> { KV("grant_type", "client_credentials") };
            if (P("scope").Length > 0) f.Add(KV("scope", P("scope")));
            return TokenRequest(P, auth, f, opt, log);
        }

        public static TokenInfo Password(Func<string, string> P, JObj auth, SendOptions opt, List<string> log)
        {
            var f = new List<KeyValuePair<string, string>> { KV("grant_type", "password"), KV("username", P("username")), KV("password", P("password")) };
            if (P("scope").Length > 0) f.Add(KV("scope", P("scope")));
            return TokenRequest(P, auth, f, opt, log);
        }

        public static TokenInfo ExchangeCode(Func<string, string> P, JObj auth, string code, string verifier, SendOptions opt, List<string> log)
        {
            var f = new List<KeyValuePair<string, string>> { KV("grant_type", "authorization_code"), KV("code", code), KV("redirect_uri", RedirectUri(P)) };
            if (!string.IsNullOrEmpty(verifier)) f.Add(KV("code_verifier", verifier));
            return TokenRequest(P, auth, f, opt, log);
        }

        public static TokenInfo RefreshToken(Func<string, string> P, JObj auth, string refresh, SendOptions opt, List<string> log)
        {
            var f = new List<KeyValuePair<string, string>> { KV("grant_type", "refresh_token"), KV("refresh_token", refresh) };
            if (P("scope").Length > 0) f.Add(KV("scope", P("scope")));
            string url = P("refreshTokenUrl");
            return TokenRequest(P, auth, f, opt, log, url.Length > 0 ? url : null, "refreshRequestParams", refresh);
        }

        static KeyValuePair<string, string> KV(string k, string v) { return new KeyValuePair<string, string>(k, v ?? ""); }

        static TokenInfo TokenRequest(Func<string, string> P, JObj auth, List<KeyValuePair<string, string>> form, SendOptions opt, List<string> log,
                                      string urlOverride = null, string extraName = "tokenRequestParams", string keepRefresh = null)
        {
            string url = urlOverride ?? P("accessTokenUrl");
            if (string.IsNullOrEmpty(url)) throw new InvalidOperationException(L.T("Access Token URL is empty."));
            string id = P("clientId"), secret = P("clientSecret");
            var p = new Prepared { Method = "POST", Url = url };
            bool body = (P("client_authentication") ?? "").Equals("body", StringComparison.OrdinalIgnoreCase);
            if (secret.Length > 0 && !body)
                p.Headers.Add(KV("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(FormEncode(id) + ":" + FormEncode(secret)))));
            else
            {
                if (id.Length > 0) form.Add(KV("client_id", id));
                if (secret.Length > 0) form.Add(KV("client_secret", secret));
            }
            foreach (var kv in Extra(auth, extraName, P, "request_body")) form.Add(kv);
            foreach (var kv in Extra(auth, extraName, P, "request_header")) p.Headers.Add(kv);
            foreach (var kv in Extra(auth, extraName, P, "request_url")) p.Url += (p.Url.Contains("?") ? "&" : "?") + FormEncode(kv.Key) + "=" + FormEncode(kv.Value);
            var sb = new StringBuilder();
            foreach (var kv in form)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(FormEncode(kv.Key)).Append('=').Append(FormEncode(kv.Value));
            }
            p.Body = Encoding.UTF8.GetBytes(sb.ToString());
            p.Headers.Add(KV("Content-Type", "application/x-www-form-urlencoded"));
            p.Headers.Add(KV("Accept", "application/json"));
            string grant = form[0].Value;
            Log.Info("oauth2: token request (" + grant + ") to " + Log.SafeUrl(url));
            log.Add("oauth2: " + grant + " → " + Log.SafeUrl(url));
            var r = Runner.Send(p, opt, null, log);
            if (r.Error != null) throw new InvalidOperationException(L.T("Token request failed: ") + r.Error);
            var t = Parse(r.Text);
            if (t == null || string.IsNullOrEmpty(t.Access))
            {
                string err = ErrorText(r.Text);
                Log.Warn("oauth2: token endpoint answered " + r.Status + " without a token" + (err != null ? " (" + err + ")" : ""));
                throw new InvalidOperationException(L.T("The token endpoint answered ") + r.Status + " " + r.StatusText + (err != null ? ": " + err : L.T(" without an access token.")));
            }
            if (t.Refresh == null) t.Refresh = keepRefresh;
            Log.Info("oauth2: access token received (" + (t.Expires.HasValue ? "expires " + t.Expires.Value.ToString("HH:mm:ss") : "no expiry") + (t.Refresh != null ? ", refresh token kept in memory" : "") + ")");
            return t;
        }

        /// <summary>Postman's tokenRequestParams / authRequestParams / refreshRequestParams: [{key, value, enabled, send_as}].</summary>
        static IEnumerable<KeyValuePair<string, string>> Extra(JObj auth, string name, Func<string, string> P, string sendAs)
        {
            foreach (object o in Pm.AuthParams(auth))
            {
                var j = o as JObj;
                if (j == null || j.Str("key") != name) continue;
                var arr = j["value"] as List<object>;
                if (arr == null) yield break;
                foreach (object x in arr)
                {
                    var e = x as JObj;
                    if (e == null || (e["enabled"] is bool && !(bool)e["enabled"])) continue;
                    string to = e.Str("send_as") ?? "request_body";
                    if (to != sendAs && !(sendAs == "request_url" && to == "request_query")) continue;
                    string k = e.Str("key");
                    if (!string.IsNullOrEmpty(k)) yield return KV(k, e.Str("value") ?? "");
                }
            }
        }

        public static TokenInfo Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            object v;
            var t = new TokenInfo();
            if (Json.TryParse(text, out v) && v is JObj)
            {
                var o = (JObj)v;
                t.Access = o.Str("access_token");
                t.Refresh = o.Str("refresh_token");
                t.Type = o.Str("token_type");
                t.Scope = o.Str("scope");
                t.IdToken = o.Str("id_token");
                SetExpiry(t, o.Str("expires_in"));
                return t;
            }
            var f = ParseQuery(text);
            if (!f.ContainsKey("access_token")) return null;
            return FromPairs(f);
        }

        static TokenInfo FromPairs(Dictionary<string, string> f)
        {
            var t = new TokenInfo();
            string s;
            if (f.TryGetValue("access_token", out s)) t.Access = s;
            if (f.TryGetValue("refresh_token", out s)) t.Refresh = s;
            if (f.TryGetValue("token_type", out s)) t.Type = s;
            if (f.TryGetValue("scope", out s)) t.Scope = s;
            if (f.TryGetValue("id_token", out s)) t.IdToken = s;
            if (f.TryGetValue("expires_in", out s)) SetExpiry(t, s);
            return t;
        }

        static void SetExpiry(TokenInfo t, string seconds)
        {
            double sec;
            if (double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out sec) && sec > 0) t.Expires = DateTime.Now.AddSeconds(sec);
        }

        static string ErrorText(string text)
        {
            object v;
            if (!Json.TryParse(text ?? "", out v) || !(v is JObj)) return null;
            var o = (JObj)v;
            string e = o.Str("error"), d = o.Str("error_description");
            if (e == null && d == null) return null;
            return (e ?? "") + (d != null ? " - " + d : "");
        }

        // ---------- browser flows ----------

        public static void Pkce(string method, out string verifier, out string challenge)
        {
            var bytes = new byte[32];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(bytes);
            verifier = B64Url(bytes);
            if ((method ?? "S256").Equals("plain", StringComparison.OrdinalIgnoreCase)) { challenge = verifier; return; }
            using (var sha = SHA256.Create()) challenge = B64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        }

        public static string NewState()
        {
            var b = new byte[16];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            return B64Url(b);
        }

        static string B64Url(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        public static string AuthorizeUrl(Func<string, string> P, JObj auth, string grant, string state, string challenge, string challengeMethod)
        {
            string url = P("authUrl");
            if (string.IsNullOrEmpty(url)) throw new InvalidOperationException(L.T("Auth URL is empty."));
            var q = new List<KeyValuePair<string, string>>
            {
                KV("response_type", grant == "implicit" ? "token" : "code"),
                KV("client_id", P("clientId")),
                KV("redirect_uri", RedirectUri(P)),
                KV("state", state)
            };
            if (P("scope").Length > 0) q.Add(KV("scope", P("scope")));
            if (!string.IsNullOrEmpty(challenge)) { q.Add(KV("code_challenge", challenge)); q.Add(KV("code_challenge_method", challengeMethod)); }
            foreach (var kv in Extra(auth, "authRequestParams", P, "request_url")) q.Add(kv);
            var sb = new StringBuilder(url);
            foreach (var kv in q) sb.Append(sb.ToString().Contains("?") ? '&' : '?').Append(FormEncode(kv.Key)).Append('=').Append(FormEncode(kv.Value));
            return sb.ToString();
        }

        /// <summary>Query and fragment parameters of the address the browser was sent back to.</summary>
        public static Dictionary<string, string> ParseRedirect(string url)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(url)) return d;
            url = url.Trim();
            int q = url.IndexOf('?'), h = url.IndexOf('#');
            if (q >= 0) foreach (var kv in ParseQuery(url.Substring(q + 1, (h > q ? h : url.Length) - q - 1))) d[kv.Key] = kv.Value;
            if (h >= 0) foreach (var kv in ParseQuery(url.Substring(h + 1))) d[kv.Key] = kv.Value;
            if (q < 0 && h < 0 && url.Contains("=")) foreach (var kv in ParseQuery(url)) d[kv.Key] = kv.Value;
            return d;
        }

        public static TokenInfo TokenFromRedirect(Dictionary<string, string> d) { return d.ContainsKey("access_token") ? FromPairs(d) : null; }

        static Dictionary<string, string> ParseQuery(string s)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string part in s.Split('&'))
            {
                if (part.Length == 0) continue;
                int e = part.IndexOf('=');
                string k = Uri.UnescapeDataString((e < 0 ? part : part.Substring(0, e)).Replace('+', ' '));
                string v = e < 0 ? "" : Uri.UnescapeDataString(part.Substring(e + 1).Replace('+', ' '));
                d[k] = v;
            }
            return d;
        }

        static string FormEncode(string s) { return Uri.EscapeDataString(s ?? "").Replace("%20", "+"); }

        // ---------- storing and refreshing ----------

        /// <summary>Puts the token in the auth's accessToken parameter (like pasting it) and keeps refresh data in memory.</summary>
        public static void Store(JObj auth, Func<string, string> P, TokenInfo t, Doc doc)
        {
            Pm.SetAuthParam(auth, "accessToken", t.Access);
            if (!string.IsNullOrEmpty(t.Type) && t.Type.Equals("bearer", StringComparison.OrdinalIgnoreCase)) Pm.SetAuthParam(auth, "tokenType", "Bearer");
            if (doc != null) doc.Dirty = true;
            lock (cache) cache[CacheKey(P)] = t;
        }

        public static void Forget(JObj auth, Func<string, string> P, Doc doc)
        {
            Pm.SetAuthParam(auth, "accessToken", "");
            if (doc != null) doc.Dirty = true;
            lock (cache) cache.Remove(CacheKey(P));
        }

        /// <summary>
        /// Before a request: refreshes an expired token when a refresh token is known, and fetches one
        /// automatically for the non-interactive grants (client credentials, password) when none is set.
        /// </summary>
        public static void EnsureToken(ItemRef item, Resolver v, SendOptions opt, List<string> log)
        {
            ItemRef from;
            var auth = Pm.EffectiveAuth(item, out from);
            if (auth == null || auth.Str("type") != "oauth2") return;
            var P = Params(auth, v);
            string token = P("accessToken");
            string grant = Grant(P);
            var cached = Cached(P);
            try
            {
                if (token.Length > 0 && cached != null && cached.Access == token && cached.Expires.HasValue && cached.Expires.Value <= DateTime.Now.AddSeconds(30))
                {
                    if (!string.IsNullOrEmpty(cached.Refresh))
                    {
                        var t = RefreshToken(P, auth, cached.Refresh, opt, log);
                        Store(auth, P, t, from.Doc);
                        log.Add(L.T("oauth2: access token refreshed"));
                    }
                    else if (!Interactive(grant) && P("accessTokenUrl").Length > 0)
                    {
                        Store(auth, P, grant == "client_credentials" ? ClientCredentials(P, auth, opt, log) : Password(P, auth, opt, log), from.Doc);
                        log.Add(L.T("oauth2: expired token replaced with a new one"));
                    }
                    else log.Add("⚠ " + L.T("oauth2: the access token has expired. Use Get new access token in the Auth tab."));
                }
                else if (token.Length == 0 && !Interactive(grant) && P("accessTokenUrl").Length > 0)
                {
                    Store(auth, P, grant == "client_credentials" ? ClientCredentials(P, auth, opt, log) : Password(P, auth, opt, log), from.Doc);
                    log.Add(L.T("oauth2: access token obtained automatically (") + grant + ")");
                }
            }
            catch (Exception ex)
            {
                log.Add("⚠ oauth2: " + ex.Message);
                Log.Error("oauth2 token step failed", ex);
            }
        }
    }
}
