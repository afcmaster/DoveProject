# Changelog

All notable changes to AFCMaster Dove. Versions are `0.MINOR.BUILD`: a new feature raises the minor version and gets a release; fixes and small changes only raise the build number (the commit count).

## 0.7 - 2026-12-01

### New

- **Help → Check for updates:** runs only when you click it; Dove never checks on its own. If a newer release exists, Dove asks, downloads it, verifies it and replaces its own `Dove.exe` (the previous file is kept as `Dove.exe.old` until the next start), then offers to restart. When its folder is read-only, the verified file is saved to your Downloads folder instead.
- **Signed updates:** each release carries `dove-update.txt` (version, size, SHA-256) signed offline by the maintainer with an RSA-4096 key that never goes to GitHub (`tools/sign-update.ps1`). Dove accepts an update only when the signature matches one of the public keys built into it, the version is newer and the downloaded file has exactly the signed size, hash and version. A spare key, kept offline, can replace the main key if needed.
- **Starts in the Windows language** when Dove has a pack for it (any Portuguese opens in pt-BR), in English otherwise. A language picked in Settings → Language always wins.
- **First-start notice** (once, in the interface language): Dove is free, with no registration; get it only from the official Releases page or the project's official contributors, and if you are not sure where a copy came from, delete it and download it again.
- Terms of use, README and SECURITY.md describe the new check: it contacts GitHub only when you click it and sends nothing but a standard download request.

### Changed

- **Welcome screen:** shows the app icon (the white dove on the blue circle), the same one as the window and `Dove.exe`. While nothing is open it takes the whole right side, so the logo, text, button and privacy note fit even in a small window; the response panel comes back when you pick an item.

## 0.6 - 2026-11-30

### New

- **Script requests need permission:** the UI asks once per host per session (Settings → Script requests: ask, always allow or block); the command line blocks them unless `--allow-script-requests` is given. Cloud metadata and link-local addresses are always blocked, and a script run can send at most 20 requests.
- **Safe redirects:** Dove follows redirects itself; to another site (or HTTPS to HTTP) only harmless headers go along, never auth, API keys or the request body. Redirect loops stop at 10 and non-HTTP locations are not followed.
- **Import review:** before importing a collection, Dove lists scripts that send requests, addresses in scripts, file fields and credential hosts; replacing an environment with the same name now asks first.
- **Limits:** maximum response size (100 MB by default, after decompression, Settings → Maximum response size or `--max-response-mb`), JSON nesting (512), script size and nesting (256 KB, 200), URL length after variables (32 KB). The timeout now covers the whole request.
- **Command line hides query-string values** in its output (`?key=***`); `--show-secrets` prints them.
- **Security lab** (`lab/`): a hardened API and a hostile server, with attack collections run by Dove; results in `lab/README.md`.

### Fixes

- Unknown-variable warnings are listed once each (a variable bomb produced a million lines).
- Error messages no longer repeat the full URL with its query string.

## 0.5 - 2026-11-30

### New

- **`pm.sendRequest`** in scripts: a URL or a request object (method, header, raw or urlencoded body), with a `function (err, res)` callback or as `await pm.sendRequest(...)`; the response offers `json()`, `text()`, `code`, `status`, `responseTime` and `headers.get()`. Requests go through the same client certificates and settings as normal requests, and are listed in the Console and the log.
- **`CryptoJS`** in scripts (global or `require('crypto-js')`): MD5, SHA1, SHA256, SHA384, SHA512 and their HMAC versions, plus the Hex, Base64, Base64url, Utf8 and Latin1 encoders (`parse`, `stringify`, `toString(...)`).
- Request-signing scripts: read the current request (`pm.request.method`, `url.toString()`, `url.getPath()`, `url.getQueryString()`, `body.raw`, `headers.get()`) and change its headers (`pm.request.headers.add`, `upsert`, `remove`).
- Object literals (`{ key: value }`), `Object.keys(...)`, `startsWith` and `endsWith` in script expressions.

### Changes

- Security policy (`SECURITY.md`) with private vulnerability reporting, advisories and recommendations for corporate use.
- Terms of use: recommended use, disclaimer and limitation of liability (including misuse), indemnification; collection scripts and `pm.sendRequest` explained.

## 0.4 - 2026-11-30 (release 0.4.11)

### New

- **OAuth 2.0 token requests** from the Auth tab (**Get new access token**, **Refresh token**, **Clear token**), using the fields Postman exports: client credentials, password, authorization code with or without PKCE, and implicit.
- Browser sign-in opens your browser. With a `localhost` redirect Dove picks up the answer by itself on `127.0.0.1`; with any other redirect (such as Postman's callback) you paste the address the browser ended on. The `state` is always checked.
- Expired tokens are refreshed automatically when a refresh token is known. Client credentials and password tokens are fetched automatically when missing, also from the command line.
- **Client certificates (mTLS)** in **Settings → Client certificates**, per host (wildcards allowed) and port: PFX/P12 with passphrase, PEM certificate plus RSA key (PKCS#1 or PKCS#8), or a certificate from the Windows store. Passphrases are encrypted with Windows (DPAPI). The command line uses the same certificates.
- Clearer error when a secure connection fails, pointing to client certificates.

### Changes

- Version number now carries the build number (`0.4.N`), shown in the title bar, About box and log; CI artifacts are named `Dove-0.4.N`.
- Folder runner in the UI (**Run folder...**, Ctrl+R) with iterations, delay, stop on first failure, per-request results and a copyable report.
- Terms of use updated for OAuth and client certificates.
- Releases now include `Dove-<version>.zip` with Dove.exe, a quick start guide, the license, the terms of use and the changelog.
- Author and copyright holder: Anderson Ferreira Carvalho (license, exe metadata, About box, README).

## 0.3 - 2026-11-30

### New

- Terms of use (`TERMS.md`), shown in **Help → Terms of use**: testing APIs in controlled environments, no data collection.
- Code signing policy and first-run instructions for Windows SmartScreen.

### Changes

- The startup diagnostics read proxy settings from the registry, so Dove makes no network access when it starts.

## 0.2 - 2026-11-30

### New

- Language packs: English by default, Brazilian Portuguese included, more languages through `.lang` files.
- `tools/check-languages.ps1` lists missing translations.

## 0.1 - 2026-11-30

### New

- First public release: imports Postman collections v2.0/v2.1, environments and globals; variables, path variables, inherited auth, all body types, cookies; common `pm.*` scripts without a JavaScript engine; web-like UI with the dove mascot; `dove.log` troubleshooting log; command-line runner.
