# AFCMaster Dove: Terms of Use

By downloading, running or distributing AFCMaster Dove ("Dove", "the application"), you agree to these terms.
They complement the [MIT License](LICENSE), which governs the source code, and the [Security Policy](SECURITY.md).

## 1. Purpose

Dove has a single purpose: **testing REST and HTTP APIs in controlled environments**.

It is meant for places where installing Postman, Insomnia or similar tools is not possible or not permitted, but running a portable tool is allowed. Examples:

- virtual machines;
- machines reached through a VPN;
- customer servers and locked-down workstations;
- test and staging environments.

Dove needs no installation: it is one executable that runs from any folder.

## 2. Where you may use it

You may use Dove only:

- against APIs and systems that you own or are explicitly authorized to test;
- on machines and networks where its use is permitted by the owner or administrator of that environment.

Being portable does not exempt anyone from the rules of the environment. Dove does not bypass, disable or hide from security controls, and it must not be used to get around an organization's software policies.

## 3. What you must not do

You must not use Dove to:

- access, test or attack systems without authorization;
- run load tests, flood or deny service to any system;
- scan networks or probe for vulnerabilities without written permission;
- collect, move or leak data that you are not authorized to handle;
- break any law, regulation or contract that applies to you.

## 4. No data collection, no data sharing

Dove **does not collect, send or share any information with anyone or anywhere**. In particular, it has:

- no telemetry, analytics or usage statistics;
- no crash reporting;
- no automatic update checks: Dove never looks for updates on its own;
- no accounts, sign-in or cloud sync;
- no advertising.

The only network traffic Dove creates is the HTTP requests **you** send to the URLs **you** choose. When Windows is configured with a proxy, those requests go through that proxy, as with any Windows application. When you call an HTTPS API, Windows itself may contact the certificate authority of that API to validate its certificate. This is standard Windows behavior and carries no data from Dove.

Two features reach other addresses, always ones **you** configured and only when **you** use them:

- **OAuth 2.0:** when you click **Get new access token**, or a token you obtained expires, Dove contacts the authorization and token URLs set in the request's OAuth 2.0 settings. For browser sign-in it opens your browser on the authorization URL. When the redirect URI is `http://localhost` or `http://127.0.0.1`, Dove waits for the browser's answer on `127.0.0.1` only (the machine itself, not the network), and only while the sign-in window is open.
- **Client certificates (mTLS):** a certificate you set up is sent only to the host (and port) you chose, as part of the TLS connection.
- **Collection scripts:** a script that uses `pm.sendRequest` sends a request to the address written in that script, as in Postman, when you run the request that holds it. Review the scripts of collections from sources you do not trust before running them; the Console lists every request a script sends.

**Help → Project page** opens the project's web page in your browser, and only when you click it.

**Help → Check for updates** contacts GitHub (`github.com` and the GitHub servers it redirects to) only when you click it, to download the signed description of the latest release. Like any download, that request carries your IP address and Dove's name and version (`AFCMasterDove/<version>`), and nothing else: no identifier, no data about you, your machine or your collections. If you then choose to install, Dove downloads `Dove.exe` from the same release, checks it against the maintainer's signature and replaces its own file. GitHub's own terms and privacy statement apply to these downloads.

## 5. Local files

Everything Dove stores stays on the machine where it runs, in plain files next to the executable (or in `%LOCALAPPDATA%\AFCMasterDove` when that folder is read-only):

- `dove-data\`: your collections, environments, globals and settings, in Postman's format;
- `dove.log`: a troubleshooting log with environment details and the result of each request;
- `languages\`: optional language packs you add.

The log never contains header values, tokens, query strings or request and response bodies. It is never sent anywhere: you decide whether to share it.

Collections and environments can contain secrets such as tokens and passwords. Dove stores them as plain text, just as Postman exports them. OAuth access tokens you obtain are saved in the request's auth settings, like a token you paste; refresh tokens are kept in memory only and are gone when Dove closes. Client certificate settings are stored in `dove-data\config.json` with their passphrases encrypted by Windows (DPAPI) for your user on that machine. Protecting those files and removing them when you are done is your responsibility.

## 6. Recommended use and your responsibility

We recommend Dove for its stated purpose (section 1): testing APIs, by people who are authorized to test them, in environments where its use is allowed. Used that way, it gives teams a light and private alternative to installing a full API platform.

The decision to use Dove, and how to use it, is yours. You are solely responsible for:

- obtaining any authorization required before testing a system, and staying within it;
- the requests you send, their content and their effects on the systems that receive them;
- the data you access, store or move with Dove, including personal and confidential data;
- protecting the secrets kept in your collections, environments and `dove-data\` folder (section 5);
- following the laws, regulations, contracts and internal policies that apply to you and to the environment where you run Dove, including your employer's or client's software and security policies;
- checking that Dove is suitable for your needs before relying on it.

## 7. Disclaimer and limitation of liability

**Dove is provided "as is" and "as available", without warranty of any kind,** express or implied, including warranties of merchantability, fitness for a particular purpose, accuracy, security and non-infringement, as also stated in the [MIT License](LICENSE). We do not warrant that Dove will be free of errors or vulnerabilities, or that it will work in every environment.

**You use Dove at your own risk.** To the maximum extent permitted by applicable law, the authors, maintainers and contributors are not liable for any damage or loss of any kind arising from the use of Dove, the inability to use it, or its misuse. This includes direct, indirect, incidental, special, consequential and punitive damages; loss of data, profits, revenue or business; service interruption; security incidents; and claims from third parties. This applies whatever the legal theory, even if we were told such damage was possible.

In particular, **we are not responsible for any misuse of Dove**, including:

- access to, testing of or attacks on systems without authorization;
- load tests or requests that degrade or interrupt a service;
- collection, movement or disclosure of data without authorization;
- use that breaks a law, a contract, or an employer's or client's policy;
- use of copies of Dove that were modified or not downloaded from the official [Releases](https://github.com/afcmaster/DoveProject/releases) page.

Some jurisdictions do not allow the exclusion of certain warranties or the limitation of certain liabilities. In those jurisdictions, our liability is limited to the smallest extent the law allows.

## 8. Indemnification

To the extent permitted by applicable law, you agree to defend, indemnify and hold harmless the authors, maintainers and contributors of Dove from any claim, damage, loss, cost or expense, including reasonable legal fees, arising from your misuse of Dove or from your breach of these terms.

## 9. Security

How to report a vulnerability, which versions receive fixes and our recommendations for corporate use are in the [Security Policy](SECURITY.md). Do not report security problems in public issues.

## 10. Trademarks

Postman and Insomnia are trademarks of their respective owners. Dove is an independent project. It is not affiliated with, endorsed by or sponsored by them. Dove can read and write the Postman collection format so you can use the same files in both tools.

## 11. Changes and acceptance

These terms may be updated in future versions. The version that applies is the one in the repository at the time you download or use that version of Dove. Using Dove means you accept the terms that apply to the version you use. If you do not agree with them, do not use Dove.
