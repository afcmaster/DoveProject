using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;

namespace Dove
{
    // Manual update: runs only when the user clicks Help > Check for updates. Dove never checks on its own.
    //
    // Every release carries three files: Dove.exe, dove-update.txt (the manifest) and dove-update.sig.
    // The manifest says which version it is and the size and SHA-256 of Dove.exe. The maintainer signs it
    // offline with an RSA-4096 key that never goes to GitHub (tools/sign-update.ps1). Dove trusts only the
    // public keys below, so a release, download link or server that was tampered with cannot install anything:
    // the signature, the size, the hash and the version of the downloaded file must all match.
    public static class Updater
    {
        public const string ManifestName = "dove-update.txt";
        public const string SignatureName = "dove-update.sig";
        const string LatestBase = "https://github.com/afcmaster/DoveProject/releases/latest/download/";
        const string ReleaseBase = "https://github.com/afcmaster/DoveProject/releases/download/v";
        const long MaxExeBytes = 20L * 1024 * 1024;
        const int MaxSmallBytes = 64 * 1024;

        // Path of the running exe, read once at startup (before an update renames the file).
        public static readonly string ExePath = ReadExePath();
        static string ReadExePath() { try { return Process.GetCurrentProcess().MainModule.FileName; } catch { return System.Windows.Forms.Application.ExecutablePath; } }

        // Key 1 signs releases. Key 2 is a spare kept offline: it replaces key 1 if key 1 is ever lost or exposed.
        static readonly Dictionary<string, string> TrustedKeys = new Dictionary<string, string>
        {
            { "1", "<RSAKeyValue><Modulus>5JIRNDhP8UT3nsqfWSIqtzNEKYF2jvGaA+OJG2y5aCiUstzqvVnCGrPo5vW3D+ZLAcGE34K4K+Z1GbkBpHM+CfGbC68fnj4o17S8fhjprMnRVRteKOH5MGp8uu+CkFBGSeI0fo32ohpugQcVefV7mifrnEed/46VrGAIPrXLRKbPkXPeRSykkGD0Z7xhsUlJPtjesUG+9fpdPBIuuC1zNaKwcVugUIoKU53WWWpUbow97EKbgPQZKV80sBMe3yvuF5jm+y9k09xIcOwnSFkDEVe4AhnyC1UXv1Wz/HqdjFPQ4R+J0ubkD47rc8y1h6mDOXeT0E0jJpB3MOMjf3NlIkX7azgA8PaMkW/j4by2Ic1p8Botsl/M/e6atPpRB3C7fI3TiJi3JCrjGIOK7vUiSYU1eSRVoUJQG29gt3eCs0+PR0QSF6ETxDvyq/ymZSg8tc3cCpgnjPBgMc3144wKWhqoMGPIHhCITwl569e81VidqskMpMgz62t6M4xMjp0gAoLxwvJGU27XrcZYOAYKW9/F+N/eWZelY0hjWMHv7Phl9PJmlutvOcVNoSb5LPq1czshzHIS2J90lG+34OQVEWcds7mIhHhMBQPUVVZFXHYr8zPjqlUzyvPMcazxi+dopD4zF3YpdzprZNacyAzw9Tl7bsWbR+L3LFgLxyPKNU0=</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>" },
            { "2", "<RSAKeyValue><Modulus>xik5k8z1aln92UVkFHIRg/QzTfP2Wm8C79vyp3oOEwAXP0qsLc/CdlaNBqpdytOvGxEn/EmmyLEUH51ytEwItBrpIZJMim1iFy0y1jqzDD20BvuY3dnSwuPujlVXHJfajqkSS0hBKS2ey9vAt9Kp9/DjS8RqDYlg+gx4Q/ciWa6tZ7Zz2X10xit7gQIzgtS9iyCbNJMMO9y3jXNA+jSUjWUY+cokSDVJCWLszCrFzXefOv07hcoUK+jofGTUX7Ch2QWTTZO0hUnkkMZKJg+IYd0oOOtdqHQ5Gn6XjuDwP6Tm0hWhSPz8BR5Plu4WLMBRZeIfx+zPX73ZlMJB+GAraTVmKaouRxjogtPx3gExCi44m9nV+xKq4h9c8+AUJJU/YXkrlg4ZJ4fL0V2zqfoYj9Duu3nkWdRhxmypJo0Ch/FsBGVNq4M2Pwp2c00KJrqDqbdXOkuaClSXx1UNTXW/7C8ArF82yI0qF94tmUdPYtY1Ra/zmDbqwKX3u9j/nlepQQz/nkz6pTGycyNMBuB1KIJWvMg0+p8v3NIr+Xafl0ZndG7/b2nPHjIftno6D8/nqAj/ZC7B0rmBAEqYag1OWBubap5Yuva69Ayyc2xT8B1guj9nDeAjecQhDbhSJzSgpawLnZgAqoioGw4ZWTRK60mpoiLaSc06GkSniPCfeZU=</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>" },
        };

        public sealed class Manifest
        {
            public string Version, File, Sha256, Date, KeyId;
            public long Size;
        }

        public sealed class CheckResult
        {
            public Manifest Latest;     // null when there is nothing newer
            public string Current;
            public bool UpToDate;
        }

        // ---------- check ----------

        public static CheckResult Check()
        {
            Log.Info("update check (asked by the user): current " + L.Version);
            byte[] man = Get(LatestBase + ManifestName, MaxSmallBytes);
            byte[] sig = Get(LatestBase + SignatureName, MaxSmallBytes);
            Manifest m = Verify(man, sig);
            var r = new CheckResult { Current = L.Version };
            if (Compare(m.Version, L.Version) > 0) r.Latest = m; else r.UpToDate = true;
            Log.Info("update check: latest " + m.Version + " (signed with key " + m.KeyId + ")" + (r.UpToDate ? ", up to date" : ", newer"));
            return r;
        }

        // Checks the signature and the content of a manifest. Throws when anything is wrong.
        public static Manifest Verify(byte[] manifest, byte[] signature)
        {
            string sigText = Encoding.ASCII.GetString(signature).Trim();
            string keyId = null, sigB64 = null;
            foreach (string line in sigText.Split('\n'))
            {
                string t = line.Trim();
                if (t.StartsWith("key=")) keyId = t.Substring(4).Trim();
                else if (t.StartsWith("rsa-sha256=")) sigB64 = t.Substring(11).Trim();
            }
            string pub;
            if (keyId == null || sigB64 == null || !TrustedKeys.TryGetValue(keyId, out pub))
                throw new UpdateException(L.T("The update signature is missing or was made with a key Dove does not trust."));
            byte[] sigBytes;
            try { sigBytes = Convert.FromBase64String(sigB64); }
            catch { throw new UpdateException(L.T("The update signature is damaged.")); }
            bool ok;
            using (var rsa = new RSACryptoServiceProvider(new CspParameters(24) { Flags = CspProviderFlags.CreateEphemeralKey }))
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(pub);
                ok = rsa.VerifyData(manifest, "SHA256", sigBytes);
            }
            if (!ok) throw new UpdateException(L.T("The update signature is not valid. Dove did not install anything."));

            var m = new Manifest { KeyId = keyId };
            var seen = new HashSet<string>();
            foreach (string line in Encoding.UTF8.GetString(manifest).Split('\n'))
            {
                string t = line.Trim();
                if (t.Length == 0 || t.StartsWith("#")) continue;
                int eq = t.IndexOf('=');
                if (eq <= 0) throw new UpdateException(L.T("The update manifest is damaged."));
                string k = t.Substring(0, eq), v = t.Substring(eq + 1);
                if (!seen.Add(k)) throw new UpdateException(L.T("The update manifest is damaged."));
                switch (k)
                {
                    case "product": if (v != "AFCMasterDove") throw new UpdateException(L.T("The update manifest is for another product.")); break;
                    case "version": m.Version = v; break;
                    case "file": m.File = v; break;
                    case "size": long.TryParse(v, out m.Size); break;
                    case "sha256": m.Sha256 = v.ToLowerInvariant(); break;
                    case "date": m.Date = v; break;
                }
            }
            Version tmp;
            if (!seen.Contains("product") || m.Version == null || !System.Version.TryParse(m.Version, out tmp) || m.File != "Dove.exe"
                || m.Size <= 0 || m.Size > MaxExeBytes || m.Sha256 == null || m.Sha256.Length != 64)
                throw new UpdateException(L.T("The update manifest is damaged."));
            return m;
        }

        public static int Compare(string a, string b)
        {
            Version va, vb;
            if (!System.Version.TryParse(a, out va)) return -1;
            if (!System.Version.TryParse(b, out vb)) return 1;
            return va.CompareTo(vb);
        }

        public static string ReleasePage(Manifest m) { return "https://github.com/afcmaster/DoveProject/releases/tag/v" + m.Version; }

        // ---------- download and install ----------

        public sealed class InstallResult
        {
            public bool Replaced;        // Dove.exe was replaced; restart to use the new version
            public string SavedCopy;     // the folder was read-only: verified copy saved here instead
        }

        public static InstallResult DownloadAndInstall(Manifest m)
        {
            string exe = ExePath;
            string temp = exe + ".new";
            bool inPlace = true;
            try { File.WriteAllBytes(temp, new byte[0]); }
            catch
            {
                inPlace = false;
                string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (!Directory.Exists(dl)) dl = Path.GetTempPath();
                temp = Path.Combine(dl, "Dove-" + m.Version + ".exe.part");
            }
            try
            {
                byte[] data = Get(ReleaseBase + m.Version + "/" + m.File, m.Size + 1);
                if (data.LongLength != m.Size) throw new UpdateException(L.T("The downloaded file does not have the expected size. Dove did not install anything."));
                string hash;
                using (var sha = SHA256.Create()) hash = Hex(sha.ComputeHash(data));
                if (hash != m.Sha256) throw new UpdateException(L.T("The downloaded file does not match the signed update. Dove did not install anything."));
                File.WriteAllBytes(temp, data);
                string fileVersion = FileVersionInfo.GetVersionInfo(temp).ProductVersion;
                if (fileVersion != m.Version) throw new UpdateException(L.T("The downloaded file reports a different version. Dove did not install anything."));
                Log.Info("update: " + m.Version + " downloaded and verified (" + m.Size + " bytes, sha256 " + m.Sha256 + ")");

                if (!inPlace)
                {
                    string final = temp.Substring(0, temp.Length - ".part".Length);
                    if (File.Exists(final)) File.Delete(final);
                    File.Move(temp, final);
                    Log.Info("update: folder of Dove.exe is read-only, verified copy saved to " + final);
                    return new InstallResult { SavedCopy = final };
                }

                // A running exe cannot be overwritten but can be renamed: keep the old one as Dove.exe.old
                // (removed on the next start) and put the new one in its place.
                string old = exe + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Move(temp, exe); }
                catch
                {
                    try { File.Move(old, exe); } catch { }
                    throw;
                }
                Log.Info("update: Dove.exe replaced by " + m.Version + " (previous version kept as Dove.exe.old until the next start)");
                return new InstallResult { Replaced = true };
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        // Called at startup: removes what a previous update left behind. Right after an update the previous
        // process may still be closing, so it retries for a few seconds in the background.
        public static void CleanUp()
        {
            string exe = ExePath;
            var files = new[] { exe + ".old", exe + ".new" };
            if (!File.Exists(files[0]) && !File.Exists(files[1])) return;
            var t = new System.Threading.Thread(() =>
            {
                for (int i = 0; i < 20; i++)
                {
                    bool left = false;
                    foreach (string f in files)
                    {
                        if (!File.Exists(f)) continue;
                        try { File.Delete(f); Log.Info("update: removed " + Path.GetFileName(f)); }
                        catch { left = true; }
                    }
                    if (!left) return;
                    System.Threading.Thread.Sleep(500);
                }
                Log.Warn("update clean-up: could not remove the files left by the previous update; they will be removed on the next start");
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---------- network ----------

        static byte[] Get(string url, long max)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "AFCMasterDove/" + L.Version;
            req.AllowAutoRedirect = true;
            req.MaximumAutomaticRedirections = 5;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.AutomaticDecompression = DecompressionMethods.None;
            // Always validate the certificate here, whatever the user chose for their own requests.
            req.ServerCertificateValidationCallback = (s, cert, chain, errors) => errors == SslPolicyErrors.None;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.ResponseUri.Scheme != "https") throw new UpdateException(L.T("The update server redirected to an address that is not HTTPS."));
                    using (var s = resp.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        var buf = new byte[81920];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            ms.Write(buf, 0, n);
                            if (ms.Length > max) throw new UpdateException(L.T("The update file is larger than expected. Dove did not install anything."));
                        }
                        return ms.ToArray();
                    }
                }
            }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound)
                    throw new UpdateException(L.T("The latest release does not offer a signed update yet. Try again later, or download it from the project page."));
                Log.Warn("update: network error: " + ex.Status + " " + ex.Message);
                throw new UpdateException(L.T("Could not reach GitHub to check for updates:") + " " + ex.Message);
            }
        }

        static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }
    }

    public sealed class UpdateException : Exception
    {
        public UpdateException(string m) : base(m) { }
    }
}
