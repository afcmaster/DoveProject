using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Dove
{
    /// <summary>
    /// Browser sign-in for the authorization code (with or without PKCE) and implicit grants.
    /// Opens the user's browser on the Auth URL. When the redirect URI is http://localhost or
    /// http://127.0.0.1, Dove listens on 127.0.0.1 only, until the browser comes back or the window
    /// closes. For any other redirect URI the user pastes the address the browser ended on.
    /// </summary>
    public class OAuthForm : Form
    {
        public TokenInfo Result;

        readonly Func<string, string> P;
        readonly JObj auth;
        readonly SendOptions opt;
        readonly string grant, state, verifier, authUrl;
        readonly TextBox pasteBox;
        readonly Label status;
        readonly PillButton useBtn;
        TcpListener listener;
        volatile bool finished;
        readonly List<string> log = new List<string>();

        public OAuthForm(Func<string, string> p, JObj auth, SendOptions opt)
        {
            P = p;
            this.auth = auth;
            this.opt = opt;
            grant = OAuth.Grant(p);
            state = string.IsNullOrEmpty(p("state")) ? OAuth.NewState() : p("state");
            string challenge = null, method = string.IsNullOrEmpty(p("challengeAlgorithm")) ? "S256" : p("challengeAlgorithm");
            if (grant == "authorization_code_with_pkce")
            {
                string v, c;
                OAuth.Pkce(method, out v, out c);
                verifier = v;
                challenge = c;
            }
            authUrl = OAuth.AuthorizeUrl(p, auth, grant, state, challenge, method);

            Text = L.T("Get new access token") + " · AFCMaster Dove";
            Font = Theme.UiFont;
            BackColor = Theme.Card;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(L.S(680), L.S(460));
            MinimumSize = new Size(L.S(520), L.S(400));
            ShowInTaskbar = false;
            MinimizeBox = false;
            Icon = Art.AppIcon();

            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(L.S(20), L.S(16), L.S(20), L.S(12)), BackColor = Theme.Card };
            var title = new Label { Dock = DockStyle.Top, Height = L.S(30), Font = new Font("Segoe UI Semibold", 12f), Text = L.T("Sign in with your browser"), ForeColor = Theme.Text };
            var steps = new Label
            {
                Dock = DockStyle.Top, Height = L.S(70), ForeColor = Theme.Muted,
                Text = L.T("1. Click Open browser and sign in.") + "\r\n" +
                       (Loopback() ? L.T("2. Dove picks up the answer by itself when the browser comes back to ") + OAuth.RedirectUri(p) + "."
                                   : L.T("2. When the browser lands on ") + OAuth.RedirectUri(p) + L.T(", copy the whole address from the address bar and paste it below."))
            };
            var linkRow = new Panel { Dock = DockStyle.Top, Height = L.S(44), Padding = new Padding(0, L.S(4), 0, L.S(4)) };
            var open = new PillButton { Text = L.T("Open browser"), Dock = DockStyle.Left, Width = L.S(150) };
            open.Click += (s, e) => { try { Process.Start(authUrl); } catch (Exception ex) { status.Text = ex.Message; } };
            var copy = new PillButton { Primary = false, Text = L.T("Copy sign-in link"), Dock = DockStyle.Left, Width = L.S(170), Font = Theme.UiFont };
            copy.Click += (s, e) => { try { Clipboard.SetText(authUrl); status.Text = L.T("Sign-in link copied. Open it in a browser on this machine."); } catch { } };
            linkRow.Controls.Add(copy);
            linkRow.Controls.Add(new Panel { Dock = DockStyle.Left, Width = L.S(10) });
            linkRow.Controls.Add(open);

            var pasteLabel = new Label { Dock = DockStyle.Top, Height = L.S(28), Text = L.T("Address the browser ended on (redirect URL):"), ForeColor = Theme.Muted, Padding = new Padding(0, L.S(10), 0, 0) };
            var pasteCard = new Card { Dock = DockStyle.Top, Height = L.S(74), Padding = new Padding(L.S(8), L.S(6), L.S(8), L.S(6)) };
            pasteBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, BorderStyle = BorderStyle.None, BackColor = Theme.Card, Font = Theme.Mono, ScrollBars = ScrollBars.Vertical };
            pasteCard.Controls.Add(pasteBox);
            status = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, Padding = new Padding(0, L.S(10), 0, 0) };

            body.Controls.Add(status);
            body.Controls.Add(pasteCard);
            body.Controls.Add(pasteLabel);
            body.Controls.Add(linkRow);
            body.Controls.Add(steps);
            body.Controls.Add(title);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = L.S(56), Padding = new Padding(L.S(20), L.S(10), L.S(20), L.S(10)), BackColor = Theme.Side };
            useBtn = new PillButton { Text = L.T("Use this address"), Dock = DockStyle.Right, Width = L.S(170) };
            useBtn.Click += (s, e) => Complete(pasteBox.Text);
            var cancel = new PillButton { Primary = false, Text = L.T("Cancel"), Dock = DockStyle.Right, Width = L.S(110), Font = Theme.UiFont };
            cancel.Click += (s, e) => Close();
            bottom.Controls.Add(cancel);
            bottom.Controls.Add(new Panel { Dock = DockStyle.Right, Width = L.S(10), BackColor = Theme.Side });
            bottom.Controls.Add(useBtn);
            Controls.Add(body);
            Controls.Add(bottom);
            AcceptButton = useBtn;

            Shown += (s, e) => StartListener();
            FormClosed += (s, e) => StopListener();
        }

        bool Loopback()
        {
            Uri u;
            if (!Uri.TryCreate(OAuth.RedirectUri(P), UriKind.Absolute, out u)) return false;
            return u.Scheme == "http" && (u.Host == "localhost" || u.Host == "127.0.0.1") && grant != "implicit";
        }

        // ---------- 127.0.0.1 listener (only for http://localhost or http://127.0.0.1 redirects) ----------

        void StartListener()
        {
            if (!Loopback()) { status.Text = L.T("Waiting for you to sign in and paste the address..."); return; }
            var u = new Uri(OAuth.RedirectUri(P));
            try
            {
                listener = new TcpListener(IPAddress.Loopback, u.Port);
                listener.Start();
                Log.Info("oauth2: waiting for the browser on 127.0.0.1:" + u.Port + " (sign-in started by the user)");
                status.Text = L.T("Waiting for the browser on 127.0.0.1:") + u.Port + "...";
                var t = new Thread(() => Accept(u)) { IsBackground = true };
                t.Start();
            }
            catch (Exception ex)
            {
                status.Text = L.T("Could not listen on 127.0.0.1:") + u.Port + " (" + ex.Message + "). " + L.T("Paste the address instead.");
                Log.Warn("oauth2: loopback listener failed on port " + u.Port + ": " + ex.Message);
            }
        }

        void Accept(Uri redirect)
        {
            try
            {
                while (!finished)
                {
                    using (var client = listener.AcceptTcpClient())
                    using (var stream = client.GetStream())
                    {
                        stream.ReadTimeout = 5000;
                        var reader = new StreamReader(stream, Encoding.ASCII);
                        string line = reader.ReadLine() ?? "";
                        // "GET /callback?code=...&state=... HTTP/1.1"
                        string[] parts = line.Split(' ');
                        string target = parts.Length > 1 ? parts[1] : "";
                        bool ours = target.StartsWith(redirect.AbsolutePath, StringComparison.Ordinal) && target.Contains("?");
                        string html = ours
                            ? "<html><body style=\"font-family:Segoe UI,sans-serif;padding:40px\"><h2>AFCMaster Dove</h2><p>Sign-in received. You can close this tab and go back to Dove.</p></body></html>"
                            : "<html><body>Not found</body></html>";
                        byte[] bodyBytes = Encoding.UTF8.GetBytes(html);
                        string head = (ours ? "HTTP/1.1 200 OK" : "HTTP/1.1 404 Not Found") + "\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + bodyBytes.Length + "\r\nConnection: close\r\n\r\n";
                        byte[] headBytes = Encoding.ASCII.GetBytes(head);
                        stream.Write(headBytes, 0, headBytes.Length);
                        stream.Write(bodyBytes, 0, bodyBytes.Length);
                        if (ours)
                        {
                            string full = "http://127.0.0.1:" + redirect.Port + target;
                            BeginInvoke((Action)(() => { pasteBox.Text = full; Complete(full); }));
                            // keep listening: a refused answer (wrong state, error) must not stop a later valid one
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (!finished) Log.Warn("oauth2: loopback listener stopped: " + ex.Message);
            }
        }

        void StopListener()
        {
            finished = true;
            try { if (listener != null) listener.Stop(); } catch { }
            listener = null;
        }

        // ---------- finishing ----------

        void Complete(string address)
        {
            var d = OAuth.ParseRedirect(address);
            if (d.Count == 0) { status.Text = L.T("Paste the full address the browser ended on (it contains code=... or access_token=...)."); return; }
            string err;
            if (d.TryGetValue("error", out err))
            {
                string desc;
                d.TryGetValue("error_description", out desc);
                status.Text = L.T("The server refused the sign-in: ") + err + (string.IsNullOrEmpty(desc) ? "" : " - " + desc);
                return;
            }
            string st;
            if (d.TryGetValue("state", out st) && st != state)
            {
                status.Text = L.T("The state in the address does not match this sign-in. Start again with Open browser.");
                Log.Warn("oauth2: state mismatch in redirect");
                return;
            }
            if (grant == "implicit")
            {
                var t = OAuth.TokenFromRedirect(d);
                if (t == null) { status.Text = L.T("No access_token found in the address."); return; }
                Result = t;
                DialogResult = DialogResult.OK;
                return;
            }
            string code;
            if (!d.TryGetValue("code", out code) || code.Length == 0) { status.Text = L.T("No code found in the address."); return; }
            StopListener();
            useBtn.Enabled = false;
            status.Text = L.T("Exchanging the code for a token...");
            var th = new Thread(() =>
            {
                try
                {
                    var t = OAuth.ExchangeCode(P, auth, code, verifier, opt, log);
                    BeginInvoke((Action)(() => { Result = t; DialogResult = DialogResult.OK; }));
                }
                catch (Exception ex)
                {
                    BeginInvoke((Action)(() => { status.Text = ex.Message; useBtn.Enabled = true; }));
                }
            }) { IsBackground = true };
            th.Start();
        }
    }
}
