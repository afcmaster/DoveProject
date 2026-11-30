# dove-lab: security lab for AFCMaster Dove

A small service used to attack, and be attacked by, AFCMaster Dove. It answers two questions:

1. **Can Dove be used to find weaknesses in an API?** The lab exposes a deliberately hardened API (`/api`), and the attack collection tries to break it with Dove's own features (forged JWTs built with `CryptoJS`, `pm.sendRequest` bursts, injection payloads).
2. **Can a hostile server or collection hurt the person using Dove?** The lab also plays a malicious server (`/evil`, behind a lab key) that tries to steal secrets through redirects, exhaust memory, hang the client, and ship a malicious collection.

Authorized testing only: the lab runs on infrastructure owned by the maintainer. Do not point these collections at systems you are not allowed to test ([Terms of Use](../TERMS.md)).

## What is inside

| Path | What it is |
|---|---|
| `main.go` | The service. Go standard library only, about 700 lines. |
| `Dockerfile` | Two-stage build: Go toolchain, then an empty (`scratch`) image with the binary, running as an unprivileged user. |
| `docker-compose.yml` | Read-only container, no published port, 64 MB of memory, a quarter of a CPU, all capabilities dropped. |
| `attacks/api-attacks.postman_collection.json` | Attacks on the hardened API. Every test states the secure outcome, so a failing test is a finding. |
| `attacks/client-defenses.postman_collection.json` | The hostile server attacking Dove. Tests and `EXPECT-ERROR:` descriptions state the safe outcome. |
| `attacks/lab.postman_environment.example.json` | Environment template. Fill in the test user's password and the lab key; never commit them. |
| `attacks/run.py` | Runs the collections with `Dove.exe run` and checks every expectation, including the requests that must fail. |

The hostile server also serves a malicious collection (`/evil/collection`) and a look-alike "Production" environment (`/evil/environment`), and records what reaches it (`/evil/collect`).

## The hardened API

- **Passwords:** PBKDF2-SHA256 with 210,000 iterations. Unknown users cost the same work and get the same answer as wrong passwords.
- **Login limits:** 5 attempts per minute per IP. Lockout is per user and IP (10 failures, 15 minutes). Guessing one user from many IPs only slows that user to one attempt every 10 seconds.
- **Tokens:** HS256 JWTs with a fixed header (no `none`, no algorithm switch, no `kid`/`jku`), checked issuer and audience, 10-minute lifetime, and the role re-checked against the user.
- **Objects:** random 128-bit ids. Someone else's object answers 404, never 403.
- **Input:** JSON only, 4 KB maximum, unknown fields refused (no mass assignment), one value per body.
- **Files:** served from an allow-list. The name is a map key, never a path.
- **Responses:** security headers (CSP `default-src 'none'`, `nosniff`, `no-store`, HSTS, no CORS) and generic errors. Panics are recovered without detail.
- **Logging:** a global limit of 240 requests per minute per IP, and a JSON audit log without secrets.

## Running it

On the VPS, behind the AFCMasterVBC edge (FMK pattern 17):

```bash
cd /opt/dove-lab
# .env (mode 600): DOVELAB_JWT_KEY, DOVELAB_EVIL_KEY, DOVELAB_ALICE_PASSWORD, DOVELAB_ADMIN_PASSWORD
docker compose up -d --build
```

From a Windows machine with Dove:

```powershell
python lab\attacks\run.py dist\Dove.exe my-lab.env.json lab\attacks\api-attacks.postman_collection.json lab\attacks\client-defenses.postman_collection.json
```

## Results (2026-11-30, Dove 0.6)

### Attacks on the hardened API

67 checks, no way in.

- **Forged tokens:** `alg: none`, a role switched to admin with the original signature, a `kid` pointing to an empty file and five weak signing keys were all refused.
- **Access control:** no IDOR, no mass assignment and no access to the admin-only note.
- **Injection:** SQL, template, XSS and CRLF payloads were handled as plain text.
- **Path traversal:** plain, double-encoded and backslash variants all answered 404.
- **Login:** the answer was identical for an unknown user and a wrong password, and brute force was rate-limited after the fifth attempt.
- **Exposure:** sensitive paths answered 404, the security headers were present and the server version was hidden.
- **TLS at the edge:** TLS 1.0 and 1.1 refused; TLS 1.2 and 1.3 with ECDHE-AES-GCM.

| Finding | Severity | Status |
|---|---|---|
| Account lockout keyed by username alone: ten wrong passwords from anyone locked the real user out for 15 minutes, even with the correct password (proved with Dove). | Medium | Fixed: lockout per user and IP, plus a slow-down per user. |

### The hostile server and collection against Dove

| Attack | Before (0.5) | Now (0.6) |
|---|---|---|
| Redirect to another site carrying `Authorization` and `X-Api-Key` | API key forwarded | Only harmless headers forwarded |
| HTTPS to HTTP redirect, 307 cross-site redirect with a body | n/a | No secrets, body not re-sent |
| Redirect loop, redirect to `file://` | n/a | Stopped at 10, not followed |
| 150 MB response, 1 GB gzip bomb | Read into memory | Stopped at 100 MB (after decompression) |
| One byte every 5 seconds | Held Dove for 2 minutes | Cut at the timeout (whole request) |
| JSON nested 100,000 levels, script nested 400 levels | Risk of a crash | Refused safely |
| Script sending your token to the attacker | Sent | Asks per host in the UI; blocked by default on the command line |
| Script reading cloud metadata (`169.254.169.254`) | Sent | Always blocked |
| Script flooding 30 requests | Sent | Capped at 20 per script run |
| Variables that expand into each other | 1,048,667 warning lines | Refused with one message |
| Query-string secrets in command-line output | Printed | Values masked (`?key=***`) |
| Environment with the same name as yours | Replaced silently | Asks: replace, import as a copy, or skip |
| File field pointing to a local file (`C:\Windows\win.ini`) | Uploaded | Still uploaded. The import review warns about it; confining file fields to a working folder is an open decision |
