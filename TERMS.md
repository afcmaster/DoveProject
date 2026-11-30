# AFCMaster Dove: Terms of Use

By downloading, running or distributing AFCMaster Dove ("Dove", "the application"), you agree to these terms.
They complement the [MIT License](LICENSE), which governs the source code.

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
- no update checks;
- no accounts, sign-in or cloud sync;
- no advertising.

The only network traffic Dove creates is the HTTP requests **you** send to the URLs **you** choose. When Windows is configured with a proxy, those requests go through that proxy, as with any Windows application. When you call an HTTPS API, Windows itself may contact the certificate authority of that API to validate its certificate. This is standard Windows behavior and carries no data from Dove.

Two features reach other addresses, always ones **you** configured and only when **you** use them:

- **OAuth 2.0:** when you click **Get new access token**, or a token you obtained expires, Dove contacts the authorization and token URLs set in the request's OAuth 2.0 settings. For browser sign-in it opens your browser on the authorization URL. When the redirect URI is `http://localhost` or `http://127.0.0.1`, Dove waits for the browser's answer on `127.0.0.1` only (the machine itself, not the network), and only while the sign-in window is open.
- **Client certificates (mTLS):** a certificate you set up is sent only to the host (and port) you chose, as part of the TLS connection.

**Help → Project page** opens the project's web page in your browser, and only when you click it.

## 5. Local files

Everything Dove stores stays on the machine where it runs, in plain files next to the executable (or in `%LOCALAPPDATA%\AFCMasterDove` when that folder is read-only):

- `dove-data\`: your collections, environments, globals and settings, in Postman's format;
- `dove.log`: a troubleshooting log with environment details and the result of each request;
- `languages\`: optional language packs you add.

The log never contains header values, tokens, query strings or request and response bodies. It is never sent anywhere: you decide whether to share it.

Collections and environments can contain secrets such as tokens and passwords. Dove stores them as plain text, just as Postman exports them. OAuth access tokens you obtain are saved in the request's auth settings, like a token you paste; refresh tokens are kept in memory only and are gone when Dove closes. Client certificate settings are stored in `dove-data\config.json` with their passphrases encrypted by Windows (DPAPI) for your user on that machine. Protecting those files and removing them when you are done is your responsibility.

## 6. Your responsibility

You are responsible for:

- how you use Dove;
- the requests you send;
- the data you handle;
- following the policies of the environment where you run it.

## 7. No warranty

Dove is provided "as is", without warranty of any kind, as stated in the [MIT License](LICENSE). The authors and contributors are not liable for any damage, data loss or consequence arising from its use.

## 8. Trademarks

Postman and Insomnia are trademarks of their respective owners. Dove is an independent project. It is not affiliated with, endorsed by or sponsored by them. Dove can read and write the Postman collection format so you can use the same files in both tools.

## 9. Changes

These terms may be updated in future versions. The version that applies is the one in the repository at the time you download or use that version of Dove.
