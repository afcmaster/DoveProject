using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Dove
{
    /// <summary>
    /// dove.log next to Dove.exe: environment diagnostics at startup, one line per request and the
    /// details of every failure (DNS, proxy, TLS, certificate). Never writes tokens, headers or bodies.
    /// </summary>
    public static class Log
    {
        public static string FilePath;
        public static string Note;
        static readonly object gate = new object();
        const long MaxSize = 2 * 1024 * 1024;

        public static void Init()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string p = Path.Combine(exeDir, "dove.log");
            if (TryOpen(p)) { FilePath = p; return; }
            string alt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AFCMasterDove");
            try { Directory.CreateDirectory(alt); } catch { }
            FilePath = Path.Combine(alt, "dove.log");
            Note = "the exe folder is not writable (" + exeDir + "), logging to " + FilePath;
        }

        static bool TryOpen(string p)
        {
            try { using (new FileStream(p, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { } return true; }
            catch { return false; }
        }

        public static void Write(string level, string msg)
        {
            if (FilePath == null) return;
            lock (gate)
            {
                try
                {
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > MaxSize)
                    {
                        string old = FilePath + ".1";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(FilePath, old);
                    }
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + level.PadRight(5) + " " + msg + Environment.NewLine, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        public static void Info(string m) { Write("INFO", m); }
        public static void Warn(string m) { Write("WARN", m); }
        public static void Error(string m) { Write("ERROR", m); }

        public static void Error(string context, Exception ex)
        {
            var sb = new StringBuilder(context);
            for (var e = ex; e != null; e = e.InnerException)
            {
                sb.Append(Environment.NewLine).Append("    ").Append(e.GetType().FullName).Append(": ").Append(e.Message);
                var we = e as WebException;
                if (we != null) sb.Append(" [WebExceptionStatus=").Append(we.Status).Append(']');
                var se = e as System.Net.Sockets.SocketException;
                if (se != null) sb.Append(" [SocketError=").Append(se.SocketErrorCode).Append(']');
            }
            if (ex != null && ex.StackTrace != null) sb.Append(Environment.NewLine).Append(ex.StackTrace);
            Write("ERROR", sb.ToString());
        }

        /// <summary>Strips the query string (it may hold tokens) and embedded credentials from a URL.</summary>
        /// <summary>Keeps the query keys but hides their values: https://h/p?api_key=***&amp;page=***</summary>
        public static string MaskQuery(string url)
        {
            if (string.IsNullOrEmpty(url)) return url;
            int q = url.IndexOf('?');
            if (q < 0) return url;
            var parts = url.Substring(q + 1).Split('&');
            for (int i = 0; i < parts.Length; i++)
            {
                int e = parts[i].IndexOf('=');
                parts[i] = (e < 0 ? parts[i] : parts[i].Substring(0, e)) + "=***";
            }
            return url.Substring(0, q) + "?" + string.Join("&", parts);
        }

        public static string SafeUrl(string url)
        {
            try
            {
                var u = new Uri(url);
                return u.Scheme + "://" + u.Host + (u.IsDefaultPort ? "" : ":" + u.Port) + u.AbsolutePath + (u.Query.Length > 1 ? "?…" : "");
            }
            catch
            {
                int q = (url ?? "").IndexOf('?');
                return q < 0 ? url : url.Substring(0, q) + "?…";
            }
        }

        /// <summary>Environment diagnostics: what usually keeps the app from working on a VM or server.</summary>
        public static void Environment0(string dataDir)
        {
            Info("==== AFCMaster Dove " + L.Version + " starting ====");
            if (Note != null) Warn(Note);
            Info("exe: " + System.Windows.Forms.Application.ExecutablePath);
            Info("data folder: " + dataDir);
            Info("os: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? " 64-bit" : " 32-bit") + ", process " + (Environment.Is64BitProcess ? "64-bit" : "32-bit") + ", " + ProductName());
            Info(".NET CLR " + Environment.Version + ", framework release " + FrameworkRelease());
            Info("culture: " + System.Globalization.CultureInfo.CurrentCulture.Name + " / ui " + System.Globalization.CultureInfo.CurrentUICulture.Name + ", display scale " + (int)(L.Scale * 100) + "%, ui language " + L.Code);
            Info("user: interactive=" + Environment.UserInteractive + ", machine " + Environment.MachineName);
            Info("tls: " + ServicePointManager.SecurityProtocol + ((int)ServicePointManager.SecurityProtocol == 0 ? " (system default)" : ""));
            try
            {
                // Read the proxy settings from the registry only: no network access (no WPAD/PAC lookup).
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                {
                    object en = k == null ? null : k.GetValue("ProxyEnable");
                    string server = k == null ? null : Convert.ToString(k.GetValue("ProxyServer"));
                    string pac = k == null ? null : Convert.ToString(k.GetValue("AutoConfigURL"));
                    bool on = en != null && Convert.ToInt32(en) != 0;
                    Info("proxy: " + (on && !string.IsNullOrEmpty(server) ? server : "no manual proxy") + (string.IsNullOrEmpty(pac) ? "" : ", PAC script configured: " + pac));
                }
            }
            catch (Exception ex) { Warn("proxy: could not read proxy settings: " + ex.Message); }
            try
            {
                using (var fonts = new InstalledFontCollection())
                {
                    bool segoe = false, consolas = false;
                    foreach (var f in fonts.Families) { if (f.Name == "Segoe UI") segoe = true; if (f.Name == "Consolas") consolas = true; }
                    if (!segoe || !consolas) Warn("fonts: Segoe UI " + (segoe ? "ok" : "MISSING") + ", Consolas " + (consolas ? "ok" : "MISSING") + " (Windows will substitute)");
                    else Info("fonts: Segoe UI ok, Consolas ok");
                }
            }
            catch (Exception ex) { Warn("fonts: " + ex.Message); }
            try
            {
                string probe = Path.Combine(dataDir, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                Info("data folder writable: yes");
            }
            catch (Exception ex) { Warn("data folder writable: NO (" + ex.Message + ")"); }
        }

        static string FrameworkRelease()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    object r = k == null ? null : k.GetValue("Release");
                    if (r == null) return "unknown";
                    int n = Convert.ToInt32(r);
                    string v = n >= 533320 ? "4.8.1" : n >= 528040 ? "4.8" : n >= 461808 ? "4.7.2" : n >= 461308 ? "4.7.1" : n >= 460798 ? "4.7" : n >= 394802 ? "4.6.2" : n >= 394254 ? "4.6.1" : n >= 393295 ? "4.6" : n >= 379893 ? "4.5.2" : n >= 378675 ? "4.5.1" : "4.5";
                    return n + " (" + v + ")";
                }
            }
            catch { return "unknown"; }
        }

        static string ProductName()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    return k == null ? "" : (Convert.ToString(k.GetValue("ProductName")) + " " + Convert.ToString(k.GetValue("DisplayVersion")) + " build " + Convert.ToString(k.GetValue("CurrentBuild"))).Trim();
            }
            catch { return ""; }
        }

        /// <summary>Logs why a certificate was rejected (firewall TLS inspection, missing CA, wrong name, expired).</summary>
        public static void Certificate(string url, X509Certificate cert, X509Chain chain, SslPolicyErrors errors, bool accepted)
        {
            if (errors == SslPolicyErrors.None) return;
            var sb = new StringBuilder();
            sb.Append("tls certificate problem for ").Append(SafeUrl(url)).Append(": ").Append(errors).Append(accepted ? " (accepted: SSL verification is off)" : " (rejected)");
            if (cert != null) sb.Append(Environment.NewLine).Append("    subject: ").Append(cert.Subject).Append(Environment.NewLine).Append("    issuer: ").Append(cert.Issuer);
            if (chain != null)
            {
                foreach (var st in chain.ChainStatus) sb.Append(Environment.NewLine).Append("    chain: ").Append(st.Status).Append(" - ").Append((st.StatusInformation ?? "").Trim());
                foreach (var el in chain.ChainElements) sb.Append(Environment.NewLine).Append("    cert: ").Append(el.Certificate.Subject);
            }
            bool untrusted = false, time = false, revocation = false;
            if (chain != null)
                foreach (var st in chain.ChainStatus)
                {
                    if (st.Status == X509ChainStatusFlags.UntrustedRoot || st.Status == X509ChainStatusFlags.PartialChain) untrusted = true;
                    if (st.Status == X509ChainStatusFlags.NotTimeValid) time = true;
                    if (st.Status == X509ChainStatusFlags.RevocationStatusUnknown || st.Status == X509ChainStatusFlags.OfflineRevocation) revocation = true;
                }
            if (untrusted) sb.Append(Environment.NewLine).Append("    hint: untrusted issuer. Usually a corporate proxy/firewall inspecting HTTPS, or its root CA is not installed on this machine.");
            if (time) sb.Append(Environment.NewLine).Append("    hint: certificate outside its validity period. Check this machine's date and time (VMs restored from snapshots often have a wrong clock): now is ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm")).Append('.');
            if (revocation) sb.Append(Environment.NewLine).Append("    hint: revocation check could not reach the internet (CRL/OCSP blocked by the firewall).");
            if ((errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0) sb.Append(Environment.NewLine).Append("    hint: the certificate does not match the host name in the URL.");
            Write(accepted ? "WARN" : "ERROR", sb.ToString());
        }
    }
}
