# Security Policy

AFCMaster Dove is a small open-source tool that people may run inside companies, on virtual machines and on servers. This page explains how to report a vulnerability, what we support, how Dove is designed to stay safe, and what we recommend when you use it in a corporate environment.

Dove is provided under the [MIT License](LICENSE) and the [Terms of Use](TERMS.md), without warranty. Read section 7 of the terms ("Disclaimer and limitation of liability") before using it in production or corporate settings.

## Get Dove only from the official page

Dove is free: no payment, no registration, no account. Get it only from the [Releases](https://github.com/afcmaster/DoveProject/releases) page of this repository, or from the project's official contributors. If you are not sure where a copy came from, delete it and download it again from that page. Dove shows this notice once, on its first start.

## Supported versions

Security fixes are made in the latest release only. Older releases do not receive fixes: update to the latest version on the [Releases](https://github.com/afcmaster/DoveProject/releases) page.

| Version | Supported |
|---|---|
| Latest release (currently 0.6.x) | Yes |
| Any earlier version | No |

## Reporting a vulnerability

**Do not open a public issue for a security problem.**

Report it privately through GitHub: open the repository's **Security** tab and choose **Report a vulnerability** ([direct link](https://github.com/afcmaster/DoveProject/security/advisories/new)). Only the maintainer sees the report.

Please include:

- the Dove version (shown in the title bar and in Help → About);
- the Windows version;
- what an attacker could do and how, with steps to reproduce;
- a sample collection or request, if needed, with every real secret removed.

What to expect:

| Step | Target |
|---|---|
| Acknowledgement of your report | within 5 business days |
| First assessment (accepted or not, severity) | within 10 business days |
| Fix for a confirmed high or critical issue | as soon as possible, usually within 30 days |

Dove is maintained by one person. These targets are best effort, not a contractual service level.

## Advisories and disclosure

- Confirmed vulnerabilities are published as **GitHub Security Advisories** on the [Security](https://github.com/afcmaster/DoveProject/security/advisories) page, with the affected versions, the fixed version and a workaround when there is one. A CVE is requested when the issue warrants it.
- We follow **coordinated disclosure**. Please give us a reasonable time to release a fix before you disclose details publicly; we aim to publish the advisory together with the fixed release.
- With your permission, reporters are credited in the advisory.
- The fixed release notes link to the advisory. To be notified, watch the repository and select **Security alerts** (Watch → Custom).

## Scope

In scope: the code in this repository and the `Dove.exe` and zip files published on its Releases page.

Out of scope:

- the APIs, servers and identity providers you call with Dove, and their certificates;
- your own collections, scripts and environment files;
- vulnerabilities in Windows or the .NET Framework themselves (report them to Microsoft);
- issues that require an attacker who already has full control of your user account or machine;
- copies of Dove that were not downloaded from this repository's Releases page, or that were modified.

## How Dove is designed

These properties are part of the project rules ([CONTRIBUTING.md](CONTRIBUTING.md)). A change that breaks one of them is treated as a security bug.

- **No data collection.** No telemetry, analytics, crash reporting, automatic update checks or accounts. The only network traffic is the requests you run, plus the OAuth 2.0 token and authorization URLs you configured, when you use them, and **Help → Check for updates** when you click it ([Terms of Use](TERMS.md), section 4).
- **No listening on the network.** The only exception is an OAuth 2.0 browser sign-in with a `localhost` redirect, where Dove waits on `127.0.0.1` while the sign-in window is open. The `state` value is checked.
- **No external dependencies.** One executable that uses only the .NET Framework that ships with Windows. Nothing is downloaded at run time (except a new `Dove.exe`, when you ask for an update), and no third-party library is bundled.
- **No code execution from collections.** Dove has no JavaScript engine. It recognizes a fixed set of common `pm.*` statements and ignores everything else (listing it in the Console). A collection cannot run programs or arbitrary code on your machine. A collection script can, however, send HTTP requests with `pm.sendRequest` (as in Postman), and every such request appears in the Console and in `dove.log`.
- **TLS certificate checks are on by default.** Turning them off is a visible setting, and every certificate problem skipped while it is off is recorded in `dove.log`.
- **Secrets stay out of the log.** `dove.log` never contains header values, tokens, query strings or bodies.
- **Client certificate passphrases** are encrypted with Windows DPAPI for your user. Private keys loaded from PEM files live in a per-process key container that is deleted when Dove exits.
- **Hostile servers are contained.** Redirects to another site carry only harmless headers (no auth, API keys or body). Responses are capped at 100 MB after decompression, the timeout covers the whole request, and deeply nested JSON or scripts are refused instead of crashing Dove.
- **Collection scripts need permission to send requests.** The UI asks once per host; the command line blocks them unless `--allow-script-requests` is given. Cloud metadata and link-local addresses are always blocked, and a script run can send at most 20 requests.
- **Saved examples hide secrets by default.** Request → Save response as example saves sensitive headers, query string values and token or password fields of JSON and form bodies as `<hidden>` unless you untick the box, and shows a preview of everything it will save. Plain-text bodies are saved as they are.
- **Imports are reviewed.** Before importing, Dove lists scripts that send requests, file fields and credential hosts, and asks before replacing an environment.
- **Builds come from the repository.** Every release is built and tested by GitHub Actions from the public source code ([Code signing policy](CODE_SIGNING_POLICY.md)).

## Updates

Dove checks for updates only when the user clicks **Help → Check for updates**. It never checks on its own and never installs without asking.

- Every release carries `dove-update.txt` (product, version, file name, size and SHA-256 of `Dove.exe`) and `dove-update.sig` (RSA-4096 signature, SHA-256, PKCS#1 v1.5, with the id of the key).
- The signature is made **offline** on the maintainer's machine ([`tools/sign-update.ps1`](tools/sign-update.ps1)). The private key never goes to GitHub, so a compromised GitHub account, release, workflow or download server cannot produce an update that Dove accepts.
- Dove trusts only the public keys compiled into it: key 1 signs releases; key 2 is a spare kept offline, to replace key 1 if it is ever lost or exposed. A new key can only be introduced by an update signed with a key Dove already trusts.
- Before installing, Dove checks the signature, that the version is newer than its own (no downgrades), and that the downloaded file has exactly the signed size, SHA-256 hash and version. It downloads only over HTTPS, always validates the server certificate (even when certificate checks are turned off for your own requests) and refuses files larger than expected.
- Dove replaces its own file by renaming the running exe to `Dove.exe.old` and moving the verified file into place; if that fails, the old file is put back. `Dove.exe.old` is removed on the next start.
- The log records the check and the result (versions, size, hash), never anything else.

## Security lab

Dove is tested against a hardened API and a hostile server in [`lab/`](lab/README.md), using Dove itself. The latest results and the open items are listed there. One open item is relevant to every user: **file fields in a collection read the path written in the collection**, so a malicious collection can upload a local file you can read when you send that request. The import review lists every file field; check them before sending requests from a collection you did not write.

## Recommendations for corporate use

- **Get permission first.** Use Dove only on machines and networks where its use is allowed, against APIs you are authorized to test, and only where the environment's owner allows it ([Terms of Use](TERMS.md), sections 2 and 3).
- **Verify the download.** Releases are not code-signed yet. Download only from this repository's Releases page and compare the file's SHA-256 with the one GitHub shows next to the asset:

  ```powershell
  Get-FileHash .\Dove.exe -Algorithm SHA256
  ```

- **Protect your secrets.** Collections, environments and `dove-data\` can hold tokens, passwords and OAuth access tokens in plain text, exactly as Postman exports them. Keep that folder where only you can read it, do not commit it to source control, and delete it when the work is done. Prefer environment variables over values written into the collection. Saved examples are part of the collection file: check them before you share an export.
- **Keep certificate checks on.** Turn off "Verify SSL certificate" only for test servers you trust, and turn it back on afterwards. If certificate checks fail inside a company network, `dove.log` explains why (often HTTPS inspection by a corporate proxy, which your IT team can confirm).
- **Allow-list by hash or path.** If your company uses AppLocker or WDAC, ask the administrator to allow Dove by file hash or by folder until signed releases are available.
- **Review collections from unknown sources.** Their scripts can send requests (`pm.sendRequest`, which Dove asks you to allow) and read the variables of your environment, and their file fields can upload local files. Read the import review and open the Scripts and Body tabs before running a collection you did not write.
- **Keep script requests on "Ask"** (the default) and on the command line pass `--allow-script-requests` only for collections you trust.
- **Share the log, not the data.** `dove.log` is safe to send for support. Collections and environments usually are not.
- **Stay up to date.** Use the latest release, and watch the repository's security alerts.

## Contact

Security reports: the private **Report a vulnerability** form above. Everything else: [issues](https://github.com/afcmaster/DoveProject/issues).
