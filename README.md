<p align="center"><img src="docs/dove.svg" width="120" alt="Dove"></p>

<h1 align="center">AFCMaster Dove</h1>

<p align="center"><b>A tiny, portable API client for Windows that opens Postman collections.</b><br>
One ~320 KB <code>Dove.exe</code>. No installer, no runtime to download, no account, no cloud.</p>

![Dove: pick a request, send it, check the tests and run the whole collection](docs/demo.gif)

## Purpose

Dove exists for one thing: **testing REST/HTTP APIs in controlled environments**, such as virtual machines, machines reached through a VPN, customer servers and locked-down workstations, where installing Postman or Insomnia is not possible or not permitted but running a portable tool is allowed.

- Use it only against APIs you own or are authorized to test, and only where the environment's owner allows it.
- **Dove collects nothing and sends nothing anywhere.** The only network traffic it creates is the requests you run. It has no telemetry, analytics, crash reporting, automatic update checks or accounts.
- Its only output besides your requests is local: your collections in `dove-data\` and the troubleshooting log `dove.log`, both next to the exe and never sent anywhere.

Read the full [Terms of Use](TERMS.md) before using Dove. They are also in the app under **Help → Terms of use**.

## Why

Postman, Insomnia and Bruno are great, but they weigh 100–500 MB, need an installer and sometimes a login.
On a locked-down VM, a customer's server or a fresh test machine, you often just want to **copy one file, import the collection and call the API**.

| | Dove |
|---|---|
| Size | ~320 KB, a single file |
| Install | none: copy and run |
| Dependencies | only what ships with Windows (the built-in .NET Framework 4.x) |
| Runs on | Windows 8, 10, 11 and Windows Server 2012 or newer; x64, x86 and ARM64 |
| GPU | not needed (works in VMs without graphics acceleration) |
| Network | uses the Windows proxy and certificate store, so it works on corporate networks |

## Getting started

1. Download `Dove-<version>.zip` (Dove.exe plus a quick start guide) or `Dove.exe` alone from [Releases](https://github.com/afcmaster/DoveProject/releases). With the zip, right-click it > Properties > **Unblock** before extracting, so Windows does not ask about Dove.exe later.
2. Run it. On the first start Dove reminds you that it is free and should come only from this page; if you are not sure where a copy came from, delete it and download it again here. If Windows warns that the file came from the internet, see [First run on Windows](#first-run-on-windows).
3. **File → Import** (Ctrl+O), or drop the collection and environment `.json` files on the window.
4. Pick a request on the left and click **Send** (Ctrl+Enter).

Dove keeps its data in a `dove-data` folder next to the exe, in plain Postman format, so you can carry it on a USB stick.
If that folder is not writable, it uses `%LOCALAPPDATA%\AFCMasterDove`.

### First run on Windows

`Dove.exe` is not code-signed yet (see [Code signing policy](#code-signing-policy)), so Windows may stop the first run of a downloaded copy:

- **SmartScreen ("Windows protected your PC"):** click **More info → Run anyway**, or remove the downloaded-file mark once:
  - right-click `Dove.exe` → **Properties** → tick **Unblock** → **OK**; or
  - in PowerShell: `Unblock-File .\Dove.exe`
- **Build it on the machine instead:** copy the source code and run `build.cmd`. The C# compiler ships with Windows, and an exe built locally carries no downloaded-file mark.
- **Smart App Control (Windows 11) or a company policy (AppLocker, WDAC):** these block unsigned programs with no "run anyway" option. Ask the administrator to allow Dove, or wait for signed releases.

### Postman compatibility

- Collections **v2.0 and v2.1**, full data dumps, environments and globals.
- Nested folders, descriptions and saved examples are preserved: the file Dove writes opens in Postman with nothing lost.
- `{{variables}}` resolved in Postman's order (session › environment › collection › globals), plus dynamic ones (`{{$guid}}`, `{{$timestamp}}`, `{{$isoTimestamp}}`, `{{$randomInt}}`…).
- Path variables (`/customers/:id`), disabled params and headers.
- Auth inherited from folders and the collection: **Bearer, Basic, API Key, OAuth 2.0**, plus **NTLM and Digest** (handled by Windows).
- **OAuth 2.0 token requests** from the Auth tab (**Get new access token**): client credentials, password, authorization code with or without PKCE, and implicit. Browser sign-in opens your browser; with a `localhost` redirect Dove picks up the answer by itself, otherwise you paste the address the browser ended on. Expired tokens are refreshed automatically, and client credentials or password tokens are fetched automatically when missing (also from the command line).
- **Client certificates (mTLS)** in **Settings → Client certificates**, per host and port, like Postman: PFX/P12 with passphrase, PEM certificate plus RSA key, or a certificate from the Windows store. Passphrases are encrypted with Windows (DPAPI).
- Bodies: **raw** (JSON, XML, text…), **x-www-form-urlencoded**, **form-data** with files, **binary** and **GraphQL**.
- Cookies are kept for the session.
- **Examples:** the saved examples of each request are listed in the **Examples** tab, and **Request → Save response as example** (Ctrl+Shift+E) adds the last response as a new one. Secrets (sensitive headers, query string values, and token or password fields in JSON and form bodies) are saved as `<hidden>` unless you untick the box. They stay in the collection file and open in Postman.

### Scripts (`pm.*`)

Dove does **not** bundle a JavaScript engine, which would cost megabytes.
Instead it runs the common subset of Postman scripts:

- store response values in variables: `pm.environment.set("token", pm.response.json().access_token)`, `pm.collectionVariables.set`, `pm.globals.set`, `postman.setEnvironmentVariable`…;
- `pm.test(...)` with `pm.response.to.have.status(200)` and `pm.expect(x).to.eql / include / be.a / have.property / be.below…`;
- `var data = pm.response.json()`, `JSON.parse(responseBody)`, `if (...) { ... } else { ... }`, `console.log`, object literals (`{ key: value }`);
- **`pm.sendRequest`** with a URL or a request object (method, header, raw or urlencoded body) and a `function (err, res) { ... }` callback, or as `await pm.sendRequest(...)`; `res.json()`, `res.text()`, `res.code`, `res.headers.get()`;
- **`CryptoJS`** (global or `require('crypto-js')`): `MD5`, `SHA1`, `SHA256`, `SHA384`, `SHA512`, `HmacMD5`, `HmacSHA1`, `HmacSHA256`, `HmacSHA384`, `HmacSHA512`, and `enc.Hex`, `enc.Base64`, `enc.Utf8`, `enc.Latin1` with `parse`, `stringify` and `toString(...)`;
- reading the current request (`pm.request.method`, `pm.request.url.toString()`, `getPath()`, `getQueryString()`, `pm.request.body.raw`, `pm.request.headers.get()`) and changing its headers (`pm.request.headers.add`, `upsert`, `remove`), so request-signing scripts work.

Any line it does not understand is listed in the **Console** tab as "not executed". Nothing is skipped silently.
Scripts written as whole programs (functions, loops, `.map(...)` with functions, `async` blocks) are not run, because that needs a full JavaScript engine; Dove lists them as "not executed". `CryptoJS.AES` and other ciphers are not supported.

### Runner

Right-click a collection or folder and pick **Run folder...** (or press **Ctrl+R**) to run its requests in order, with their scripts and tests:

- untick the requests you want to skip; set iterations, a delay between requests and whether to stop at the first failure;
- each row shows status, time, size and tests, with a summary on top;
- click a row to see its tests, console and response;
- **Copy report** puts a plain-text summary on the clipboard, in the same format as the command line.

### Command line

```
Dove.exe run my.postman_collection.json -e my.postman_environment.json
Dove.exe run my.postman_collection.json -r "Folder/Request" -k
```

Runs the requests in order, prints status and test results, and exits with code 1 if a test fails (handy for CI).
`-k` skips SSL certificate checks, `-g` loads globals and `--timeout` sets the timeout in ms (for the whole request). `--allow-script-requests` lets collection scripts send requests (blocked by default), `--max-response-mb` changes the response size limit (100 MB), and `--show-secrets` prints query-string values, which are masked by default because they often hold API keys.

### Protection against hostile servers and collections

A collection or a server you do not control should not be able to hurt you. Dove:

- **asks before a script sends a request** (`pm.sendRequest`), once per host per session, and never lets a script reach cloud metadata or link-local addresses (`169.254.169.254` and similar), which on a cloud VM hand out the machine's credentials. **Settings → Script requests** can also allow or block all script requests; on the command line they are blocked unless you pass `--allow-script-requests`. A script run can send at most 20 requests;
- **follows redirects itself:** when a server redirects to another site (or from HTTPS to HTTP), only harmless headers go along; auth, API keys and the request body stay behind;
- **limits what it reads:** responses over 100 MB after decompression (gzip bombs included), JSON nested more than 512 levels, scripts over 256 KB or nested more than 200 levels, and URLs that grow past 32 KB through variables are refused with a clear message. The timeout covers the whole request, so a server that drips bytes cannot hold Dove;
- **reviews a collection before importing it:** scripts that send requests, addresses written in scripts, file fields that upload local files, and the hosts that auth settings send credentials to. It also asks before replacing an environment with the same name.

These defenses were tested against the hostile server in [`lab/`](lab/README.md).

### Updates

Dove never checks for updates on its own. When you want to, click **Help → Check for updates**:

- Dove downloads the description of the latest release from GitHub and checks its **signature**. Releases are signed offline by the maintainer with an RSA-4096 key that never goes to GitHub; Dove trusts only the public keys built into it.
- If a newer version exists, Dove asks before downloading. The new `Dove.exe` must match the size, SHA-256 hash and version in the signed description, or nothing is installed.
- Dove then replaces its own file (the previous one is kept as `Dove.exe.old` until the next start) and offers to restart. When its folder is read-only, the verified file is saved to your Downloads folder instead.

Details: [SECURITY.md](SECURITY.md#updates).

### Troubleshooting log

Dove writes `dove.log` next to `Dove.exe` (or to `%LOCALAPPDATA%\AFCMasterDove` if that folder is read-only), so you can see what blocks it on a given machine:

- at startup: Windows and .NET versions, 32/64-bit, language, display scale, write permission, enabled TLS versions, system proxy and fonts;
- one line per request: method, URL without the query string, status, time and size;
- every failure in detail: DNS, refused connection, timeout, proxy authentication (407) and certificate problems with the full chain, plus a hint (HTTPS inspection by a corporate firewall, missing root CA, wrong clock, blocked revocation check).

Header values, tokens, query strings and bodies are never written to the log. **Help → Open log** opens it.

### Languages

Dove starts in the Windows display language when it has a pack for it (any Portuguese, for example, opens in `pt-BR`), and in English otherwise. Other languages come as small plain-text language packs:

- **Settings → Language** lists English and every pack Dove finds. Your choice replaces the Windows language and applies the next time Dove starts.
- Brazilian Portuguese (`pt-BR`) is built into the exe.
- To add a language, drop a `.lang` file into a `languages` folder next to `Dove.exe`. **Settings → Language → Open languages folder** opens it. A file there also replaces a built-in pack with the same code.

A pack is one `English text = translation` per line:

```text
@code = es
@name = Español
Send = Enviar
Save all = Guardar todo
```

Anything a pack does not translate stays in English. The log (`dove.log`) always stays in English so it can be shared for support.
See [CONTRIBUTING.md](CONTRIBUTING.md#adding-a-language) to contribute a translation.

### Shortcuts

| Key | Action |
|---|---|
| Ctrl+Enter | Send / cancel |
| Ctrl+S | Save all |
| Ctrl+O | Import |
| Ctrl+E | Edit variables |
| Ctrl+Shift+E | Save response as example |
| Ctrl+R | Run the selected collection or folder |
| Ctrl+L | Go to URL |
| F2 / Del | Rename / delete in the tree |

## Build

No Visual Studio or SDK needed: the C# compiler ships with Windows.

```
build.cmd
```

The output is `dist\Dove.exe`. Its version is `0.3.N`, where `N` is the build number (the commit count, so every commit gets a higher number). The code in `src\` is C# 5 on .NET Framework 4.x (WinForms) and uses no external package.
The look (cards, tabs, pills, colored JSON) and the dove mascot are drawn in code with GDI+, so the exe contains no image files.

## Antivirus and firewall

- Plain managed .NET code: no packer, no obfuscation, and it only connects where you tell it to.
- It does not listen on the network. The only exception is an OAuth browser sign-in with a `localhost` redirect, where Dove waits on `127.0.0.1` (the machine itself) while the sign-in window is open, so the Windows firewall prompt does not show up.
- The exe is not code-signed yet, so SmartScreen may warn on first run (see [First run on Windows](#first-run-on-windows)). See the [Code signing policy](#code-signing-policy).

## Code signing policy

Releases are built only by GitHub Actions from the source in this repository, and every release will need a manual approval before signing.
Code signing is planned. A certificate has a yearly cost, so it depends on support for the project ([Support the project](#support-the-project)). Until then, `Dove.exe` is published unsigned; updates are still checked against the maintainer's offline signing key.

- Committers and reviewers: Anderson Ferreira Carvalho ([afcmaster](https://github.com/afcmaster))
- Approvers: Anderson Ferreira Carvalho ([afcmaster](https://github.com/afcmaster))
- Privacy: this program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

Full policy: [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md).

## Terms of use and privacy

By using Dove you agree to the [Terms of Use](TERMS.md). In short:

- **Purpose:** testing APIs in controlled environments where you are authorized to do so.
- **Not allowed:** unauthorized access or testing, load or denial-of-service tests, network or vulnerability scanning without written permission, and getting around an organization's policies.
- **Privacy:** no data collection and no data sharing. Requests go only to the URLs you choose. Files stay on the machine, and the log contains no secrets.
- **Recommended use, your responsibility:** we recommend Dove for authorized API testing in controlled environments. You decide how to use it and you are responsible for that use.
- **No warranty, no liability for misuse:** provided "as is" under the MIT License. You use it at your own risk, and the authors are not liable for damage or for misuse (for example, testing systems without authorization).

Postman and Insomnia are trademarks of their respective owners. Dove is an independent project, not affiliated with them.

## Security

Found a vulnerability? Report it privately through the repository's **Security** tab (**Report a vulnerability**), not in a public issue. The [Security Policy](SECURITY.md) explains supported versions, response times, advisories, how Dove is designed and our recommendations for corporate use (verifying the download, protecting secrets, allow-listing).

## Support the project

Dove is free and will stay free. If it saves you time:

- give it a **star** on GitHub, so more people can find it;
- tell a colleague who works on locked-down machines, or write about it (a post, a video, an answer on a forum);
- or support its development with the **Sponsor** button at the top of this page.

**Current goal: a code signing certificate.** Signed releases stop the Windows SmartScreen warning and let you confirm that a `Dove.exe` really comes from this project. A certificate costs money every year, and free programs for open-source projects ask for a project that is already widely known. Stars, mentions and sponsorships help with both.

Ideas and questions are welcome in [Discussions](https://github.com/afcmaster/DoveProject/discussions).

## Contributing

Contributions are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md).
The golden rule is **stay minimal**: no external dependencies, and every feature has to fit the size budget.

## Author

Created and maintained by **Anderson Ferreira Carvalho** ([afcmaster](https://github.com/afcmaster)).

## License

[MIT](LICENSE).
