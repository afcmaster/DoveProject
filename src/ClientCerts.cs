using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Dove
{
    /// <summary>
    /// Client certificates for mutual TLS, chosen by host (and optional port), like Postman's
    /// Settings > Certificates. Sources: a PFX/P12 file, a PEM certificate plus an RSA PEM key,
    /// or a certificate from the Windows store (CurrentUser\My or LocalMachine\My) by thumbprint.
    /// Passphrases are stored encrypted with Windows DPAPI (current user), never in plain text.
    /// </summary>
    public class ClientCert
    {
        public string Host = "";
        public int Port;          // 0 = any port
        public string Pfx;        // .pfx / .p12
        public string Crt;        // PEM certificate
        public string Key;        // PEM RSA private key (PKCS#1 or unencrypted PKCS#8)
        public string Thumbprint; // Windows certificate store
        public string Protected;  // DPAPI-protected passphrase (base64)
        public bool Enabled = true;

        public string Source
        {
            get
            {
                if (!string.IsNullOrEmpty(Thumbprint)) return "Windows store: " + Thumbprint;
                if (!string.IsNullOrEmpty(Pfx)) return Pfx;
                return Crt + (string.IsNullOrEmpty(Key) ? "" : " + " + Key);
            }
        }

        public string Passphrase
        {
            get
            {
                if (string.IsNullOrEmpty(Protected)) return null;
                try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Protected), Entropy, DataProtectionScope.CurrentUser)); }
                catch { return null; }
            }
            set
            {
                Protected = string.IsNullOrEmpty(value) ? null : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));
            }
        }

        /// <summary>True when a passphrase was saved but cannot be read here (folder moved to another machine or user).</summary>
        public bool PassphraseLost { get { return !string.IsNullOrEmpty(Protected) && Passphrase == null; } }

        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AFCMaster Dove client certificate");

        public bool Matches(Uri u)
        {
            if (!Enabled || u == null || string.IsNullOrEmpty(Host)) return false;
            if (Port != 0 && Port != u.Port) return false;
            string h = Host.Trim().ToLowerInvariant(), target = u.Host.ToLowerInvariant();
            if (h.StartsWith("*.")) return target.EndsWith(h.Substring(1)) || target == h.Substring(2);
            return h == target;
        }

        public JObj ToJson()
        {
            var o = new JObj();
            o["host"] = Host;
            if (Port != 0) o["port"] = new JNum(Port.ToString());
            if (!string.IsNullOrEmpty(Pfx)) o["pfx"] = Pfx;
            if (!string.IsNullOrEmpty(Crt)) o["crt"] = Crt;
            if (!string.IsNullOrEmpty(Key)) o["key"] = Key;
            if (!string.IsNullOrEmpty(Thumbprint)) o["thumbprint"] = Thumbprint;
            if (!string.IsNullOrEmpty(Protected)) o["passphrase"] = Protected;
            if (!Enabled) o["enabled"] = false;
            return o;
        }

        public static ClientCert FromJson(JObj o)
        {
            var c = new ClientCert
            {
                Host = o.Str("host") ?? "",
                Pfx = o.Str("pfx"),
                Crt = o.Str("crt"),
                Key = o.Str("key"),
                Thumbprint = o.Str("thumbprint"),
                Protected = o.Str("passphrase"),
                Enabled = !(o["enabled"] is bool) || (bool)o["enabled"]
            };
            int port;
            if (int.TryParse(o.Str("port"), out port)) c.Port = port;
            return c;
        }

        /// <summary>Loads the certificate with its private key. Throws with a readable message on failure.</summary>
        public X509Certificate2 Load()
        {
            if (!string.IsNullOrEmpty(Thumbprint)) return FromStore(Thumbprint);
            if (!string.IsNullOrEmpty(Pfx))
            {
                if (!File.Exists(Pfx)) throw new FileNotFoundException("PFX file not found: " + Pfx);
                if (PassphraseLost) throw new InvalidOperationException("The saved passphrase cannot be read on this machine. Enter it again in Settings > Client certificates.");
                return new X509Certificate2(File.ReadAllBytes(Pfx), Passphrase ?? "", X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
            }
            if (!string.IsNullOrEmpty(Crt))
            {
                if (!File.Exists(Crt)) throw new FileNotFoundException("Certificate file not found: " + Crt);
                var cert = new X509Certificate2(PemBody(File.ReadAllText(Crt), "CERTIFICATE") ?? File.ReadAllBytes(Crt));
                if (string.IsNullOrEmpty(Key)) return cert;
                if (!File.Exists(Key)) throw new FileNotFoundException("Key file not found: " + Key);
                return Pem.Attach(cert, File.ReadAllText(Key));
            }
            throw new InvalidOperationException("No certificate source set for " + Host);
        }

        static X509Certificate2 FromStore(string thumb)
        {
            thumb = thumb.Replace(" ", "").Replace("‎", "").ToUpperInvariant();
            foreach (var loc in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
            {
                var store = new X509Store(StoreName.My, loc);
                try
                {
                    store.Open(OpenFlags.ReadOnly);
                    var found = store.Certificates.Find(X509FindType.FindByThumbprint, thumb, false);
                    if (found.Count > 0) return found[0];
                }
                finally { store.Close(); }
            }
            throw new InvalidOperationException("Certificate " + thumb + " not found in the Windows certificate store (Personal).");
        }

        internal static byte[] PemBody(string text, string label)
        {
            string begin = "-----BEGIN " + label + "-----", end = "-----END " + label + "-----";
            int i = text.IndexOf(begin, StringComparison.Ordinal);
            if (i < 0) return null;
            int j = text.IndexOf(end, i, StringComparison.Ordinal);
            if (j < 0) return null;
            string b64 = text.Substring(i + begin.Length, j - i - begin.Length);
            var sb = new StringBuilder();
            foreach (char c in b64) if (!char.IsWhiteSpace(c)) sb.Append(c);
            return Convert.FromBase64String(sb.ToString());
        }
    }

    /// <summary>Settings > Client certificates, kept in config.json under "certificates".</summary>
    public static class ClientCerts
    {
        public static List<ClientCert> FromConfig(JObj config)
        {
            var list = new List<ClientCert>();
            var arr = config == null ? null : config.Arr("certificates");
            if (arr != null) foreach (object o in arr) { var j = o as JObj; if (j != null) list.Add(ClientCert.FromJson(j)); }
            return list;
        }

        public static void ToConfig(JObj config, List<ClientCert> list)
        {
            var arr = new List<object>();
            foreach (var c in list) arr.Add(c.ToJson());
            if (arr.Count == 0) config.Remove("certificates"); else config["certificates"] = arr;
        }

        static readonly Dictionary<string, X509Certificate2> cache = new Dictionary<string, X509Certificate2>();

        /// <summary>The certificate for this URL, or null. Loading problems are written to the request log and dove.log.</summary>
        public static X509Certificate2 For(List<ClientCert> list, string url, List<string> log)
        {
            if (list == null || list.Count == 0) return null;
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return null;
            foreach (var c in list)
            {
                if (!c.Matches(u)) continue;
                string key = c.Source + "|" + c.Protected;
                X509Certificate2 cert;
                lock (cache)
                    if (cache.TryGetValue(key, out cert)) return cert;
                try
                {
                    cert = c.Load();
                    if (!cert.HasPrivateKey) log.Add("⚠ " + L.T("client certificate has no private key: ") + cert.Subject);
                    lock (cache) cache[key] = cert;
                    Log.Info("client certificate for " + u.Host + ": " + cert.Subject + " (thumbprint " + cert.Thumbprint + ", expires " + cert.NotAfter.ToString("yyyy-MM-dd") + ")");
                    if (cert.NotAfter < DateTime.Now) log.Add("⚠ " + L.T("client certificate expired on ") + cert.NotAfter.ToString("yyyy-MM-dd"));
                    return cert;
                }
                catch (Exception ex)
                {
                    log.Add("⚠ " + L.T("client certificate not loaded: ") + ex.Message);
                    Log.Error("client certificate not loaded for " + u.Host + " from " + c.Source, ex);
                    return null;
                }
            }
            return null;
        }

        public static void ClearCache() { lock (cache) cache.Clear(); }
    }

    /// <summary>Reads RSA private keys from PEM (PKCS#1 "RSA PRIVATE KEY" and unencrypted PKCS#8 "PRIVATE KEY").</summary>
    static class Pem
    {
        public static X509Certificate2 Attach(X509Certificate2 cert, string keyText)
        {
            if (keyText.Contains("ENCRYPTED PRIVATE KEY") || keyText.Contains("Proc-Type: 4,ENCRYPTED"))
                throw new NotSupportedException("Encrypted PEM keys are not supported. Use a PFX/P12 file, or remove the key passphrase.");
            if (keyText.Contains("BEGIN EC PRIVATE KEY"))
                throw new NotSupportedException("EC keys in PEM are not supported. Use a PFX/P12 file instead.");
            RSAParameters p;
            byte[] der = ClientCert.PemBody(keyText, "RSA PRIVATE KEY");
            if (der != null) p = Pkcs1(der);
            else
            {
                der = ClientCert.PemBody(keyText, "PRIVATE KEY");
                if (der == null) throw new FormatException("No PEM private key found.");
                p = Pkcs8(der);
            }
            // Schannel needs the key in a named key container: create one for this process and delete it at exit.
            var csp = new CspParameters(24) { KeyContainerName = "AFCMasterDove-" + Guid.NewGuid().ToString("N"), Flags = CspProviderFlags.UseNonExportableKey };
            var rsa = new RSACryptoServiceProvider(csp);
            rsa.ImportParameters(p);
            AppDomain.CurrentDomain.ProcessExit += (s, e) => { try { rsa.PersistKeyInCsp = false; rsa.Clear(); } catch { } };
            var withKey = new X509Certificate2(cert.RawData);
            withKey.PrivateKey = rsa;
            return withKey;
        }

        static RSAParameters Pkcs1(byte[] der)
        {
            var r = new Der(der);
            r.Sequence();
            r.Integer(); // version
            var p = new RSAParameters { Modulus = r.Integer(), Exponent = r.Integer(), D = r.Integer(), P = r.Integer(), Q = r.Integer(), DP = r.Integer(), DQ = r.Integer(), InverseQ = r.Integer() };
            return Normalize(p);
        }

        static RSAParameters Pkcs8(byte[] der)
        {
            var r = new Der(der);
            r.Sequence();
            r.Integer();          // version
            r.Sequence();         // algorithm identifier
            byte[] oid = r.Read(0x06);
            if (BitConverter.ToString(oid) != "2A-86-48-86-F7-0D-01-01-01") throw new NotSupportedException("Only RSA keys are supported in PEM. Use a PFX/P12 file for other key types.");
            r.SkipOptional(0x05); // NULL parameters
            return Pkcs1(r.Read(0x04));
        }

        static RSAParameters Normalize(RSAParameters p)
        {
            int n = p.Modulus.Length, h = (n + 1) / 2;
            p.D = Pad(p.D, n); p.P = Pad(p.P, h); p.Q = Pad(p.Q, h); p.DP = Pad(p.DP, h); p.DQ = Pad(p.DQ, h); p.InverseQ = Pad(p.InverseQ, h);
            return p;
        }

        static byte[] Pad(byte[] b, int len)
        {
            if (b.Length == len) return b;
            if (b.Length > len) { var t = new byte[len]; Array.Copy(b, b.Length - len, t, 0, len); return t; }
            var o = new byte[len];
            Array.Copy(b, 0, o, len - b.Length, b.Length);
            return o;
        }

        sealed class Der
        {
            readonly byte[] d;
            int i;
            public Der(byte[] data) { d = data; }

            int Length()
            {
                int b = d[i++];
                if (b < 0x80) return b;
                int n = b & 0x7F, len = 0;
                for (int k = 0; k < n; k++) len = (len << 8) | d[i++];
                return len;
            }

            public void Sequence() { Expect(0x30); Length(); }

            public byte[] Read(int tag)
            {
                Expect(tag);
                int len = Length();
                var v = new byte[len];
                Array.Copy(d, i, v, 0, len);
                i += len;
                return v;
            }

            public byte[] Integer()
            {
                byte[] v = Read(0x02);
                int skip = 0;
                while (skip < v.Length - 1 && v[skip] == 0) skip++;
                if (skip == 0) return v;
                var t = new byte[v.Length - skip];
                Array.Copy(v, skip, t, 0, t.Length);
                return t;
            }

            public void SkipOptional(int tag)
            {
                if (i < d.Length && d[i] == tag) Read(tag);
            }

            void Expect(int tag)
            {
                if (i >= d.Length || d[i] != tag) throw new FormatException("Unexpected key format (DER tag " + (i < d.Length ? d[i].ToString("X2") : "end") + ", expected " + tag.ToString("X2") + ").");
                i++;
            }
        }
    }
}
