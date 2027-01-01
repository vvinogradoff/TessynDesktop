# Tessyn Web — operations guide

Requirements: [FR.25](/docs/requirements/FR.25-Web-Client.md) (web client), [FR.38](/docs/requirements/FR.38-Web-Accounts.md) (accounts). Use cases: [UC.WEB.01](/docs/usecases/UC.WEB.01-Web-Client.md), [UC.WA.01](/docs/usecases/UC.WA.01-Web-Accounts.md). Test cases: [TC.WEB.01](/docs/testcases/TC.WEB.01-Web-Client.md), [TC.WA.01](/docs/testcases/TC.WA.01-Web-Accounts.md). Remote API: [tdcp-spec.md §8](/docs/refactoring/tdcp-spec.md).

> Synced with the built system on 2026-11-13 (deployed to `safe`, hardened with the dedicated `tessyn-web` user). Paths and names below are the real ones, taken from `code/Tessyn.Web/deploy/` and the work reports. The live positive login from the phone has not been done yet (todo Phase 40).
>
> **2026-12-30:** rewritten in parts for accounts (FR.38) and the address https://tessyn.pro. Live since 2027-01-01, with registration open. The address before it, `tessyn.vvinogradoff.com`, was switched off the same day.

## 1. What runs where

```
iPhone (PWA)                   server "safe" (84.247.128.142)                       Windows PC
─────────────                  ─────────────────────────────                        ──────────
https://tessyn.pro ──► nginx :443 (TLS, certbot)
   POST /api/rpc                      └─► Tessyn.Web 127.0.0.1:5320 (systemd tessyn-web, user tessyn-web)
   GET  /api/events (SSE)                   • accounts, cookie login, limits, allowlist
                                            • one relay per account
                                            • serves the single-page app (wwwroot)
                                            ▲  GET /link/stream, POST /link/reply, POST /link/events
                                            └──────────────── dialled OUT by TessynDesktop ◄─ Relay Connector
```

- The PC opens **no inbound port**. TessynDesktop connects out to the server.
- The server keeps accounts, but no session content on disk. Uploads wait on disk until the desktop has fetched them. If the PC is off, the site loads and says **Desktop offline**.
- Secrets: passwords, link tokens and mail links are kept only as hashes, in `accounts.json`. The mail password is in the server config. The link token itself is in `%AppData%\TessynDesktop\web-relay.dat` on the PC, encrypted with DPAPI.
- The service runs as its own system user **`tessyn-web`** (no home, `nologin`), **not** `www-data`: `safe` hosts other sites as `www-data`, and anything running as `www-data` could otherwise read the Data Protection keys and forge login cookies.

| What | Where |
|---|---|
| App files | `/var/www/tessyn` (owner `masteruser`, group `tessyn-web`, 750, files 640 + `x` on `Tessyn.Web`; read-only to the service) |
| Server config (secrets) | `/etc/tessyn-web/appsettings.Production.json` (`root:tessyn-web` 640; the directory `root:tessyn-web` 750) |
| State | `/var/lib/tessyn-web` (`tessyn-web`, 700): `keys/` (Data Protection keys, 700), `accounts.json` and `accounts.json.bak`, `vapid-keys.json`, `push-subscriptions.json` |
| systemd unit | `/etc/systemd/system/tessyn-web.service` (installed by `redeploy.sh` from `deploy/tessyn-web.service`) |
| nginx sites | `/etc/nginx/sites-available/tessyn.pro` (linked in `sites-enabled`; copy in `deploy/nginx-tessyn.pro.conf`) |
| Certificates | Let's Encrypt (certbot), renewed by the existing certbot timer |
| Build and deploy assets | `code/Tessyn.Web/deploy/` (`publish.ps1`, `redeploy.sh`, `tessyn-web.service`, `nginx-tessyn.pro.conf`, `appsettings.Production.example.json`) |
| Desktop relay config | `%AppData%\TessynDesktop\web-relay.dat` |
| Fleet inventory | the vhost, the unit and port 5320 are listed in the fleet's `server-matrix.md` (QuickBooksSQL `Docs/operations`) |

`safe` is shared with other services (the fleet's Grafana, Portfolio, GregFisher, MentalCure). Never change nginx without `sudo nginx -t` first, and never reload it if the test fails.

The unit sandbox (`systemd-analyze security` 1.8 OK): `NoNewPrivileges`, `PrivateTmp`, `PrivateDevices`, `ProtectSystem=strict` (only `/var/lib/tessyn-web` is writable), `ProtectHome`, `ProtectKernel*`, `ProtectControlGroups`, `RestrictAddressFamilies=AF_INET AF_INET6 AF_UNIX`, empty capability sets, `LockPersonality`, `RestrictNamespaces`, `RestrictRealtime`, `RestrictSUIDSGID`, `SystemCallFilter=@system-service`, `UMask=0077`. `MemoryDenyWriteExecute` is deliberately off (it breaks the .NET JIT).

## 2. Accounts

| Status | Meaning |
|---|---|
| `unconfirmed` | registered; the mail link has not been used. Removed when the link expires |
| `pendingApproval` | waits for your decision |
| `approved` | can sign in and connect a desktop |
| `rejected` | refused; the person still sees "not approved yet" |
| `suspended` | was approved, now shut out |

The address is https://tessyn.pro. Anyone can register there (when registration is open). The person confirms their email and chooses a password, then you get a mail with a link to the **Accounts** page.

### How do I approve, reject, suspend or delete an account?

Sign in as the administrator and open **Accounts** in the menu (or follow the link in the mail). Waiting accounts come first.

- **Approve** mails the person. **Reject** does not.
- **Suspend** signs the person out, drops their desktop and removes their notification addresses. **Approve** again brings the account back.
- **Delete** removes the account and its data. The same address can register again.

You cannot suspend or delete your own account.

### How do I reset the administrator's password?

Use **Forgot password** on the sign-in page. It needs working mail.

If mail does not work, set the hash by hand:

1. `echo -n 'the new password' | ./Tessyn.Web hash-password` (12 characters or more). It prints `pbkdf2-sha256$600000$…`.
2. `sudo systemctl stop tessyn-web`. The server keeps the accounts in memory and would overwrite a change made while it runs.
3. In `/var/lib/tessyn-web/accounts.json`, in the account with `"isAdmin": true`, replace `passwordHash` with the printed line. To sign out every device, change `epoch` to another random text too.
4. Keep the owner and mode (`tessyn-web`, 600). `sudo systemctl start tessyn-web`.

Changing `Auth:PasswordHash` in the server config does nothing once `accounts.json` exists.

## 3. Configuration

`/etc/tessyn-web/appsettings.Production.json`, section `TessynWeb`. Restart the service after a change.

```json
{
  "TessynWeb": {
    "Auth": { "Email": "<first login email>", "PasswordHash": "pbkdf2-sha256$600000$…$…", "CookieDays": 14, "AbsoluteDays": 30 },
    "Link": { "TokenSha256": "<64 hex digits, optional>" },
    "DataProtectionKeysPath": "/var/lib/tessyn-web/keys",
    "Registration": {
      "Enabled": true,
      "PublicBaseUrl": "https://tessyn.pro",
      "AdminEmail": "<where the administrator mail goes>",
      "ContactEmail": "<shown on the site, may be empty>",
      "OperatorName": "<shown on privacy and terms, may be empty>"
    },
    "Smtp": {
      "Host": "<mail server>", "Port": 587, "User": "<user>", "Password": "<password>",
      "From": "<sender address>", "FromName": "Tessyn", "EnableSsl": true,
      "PickupDirectory": ""
    }
  }
}
```

- `Auth:Email`, `Auth:PasswordHash` and `Link:TokenSha256` are read only on the first start without `accounts.json`: they become the administrator's account.
- `Registration:Enabled` false closes registration. Forgot password and approvals still work when mail and `PublicBaseUrl` are configured.
- With registration open, the server does not start unless `PublicBaseUrl` is an https URL without a path, `AdminEmail` is valid, mail is configured and there is a state directory. Port 465 is refused; use 587.
- `PickupDirectory` writes `.eml` files instead of sending (tests, development).
- Limits can be changed under `Auth:Throttle` and `Registration` (defaults: FR.38.12). `Push:AllowedHosts` replaces the list of push services.

## 4. State files and mail

State directory: `TessynWeb:StatePath`, or the parent of `DataProtectionKeysPath` (`/var/lib/tessyn-web`). With neither set, accounts are lost at a restart.

| File | Content |
|---|---|
| `accounts.json` | all accounts; secrets only as hashes. Atomic writes, mode 600 |
| `accounts.json.bak` | the version before the last change. It never holds a deleted account |
| `keys/` | Data Protection keys (cookies) |
| `vapid-keys.json`, `push-subscriptions.json` | notifications |

The old `auth-epoch` file made a logout sign out every device of the single login. Each account now has its own `epoch` in `accounts.json`, so `auth-epoch` is no longer read and can be deleted.

**Repair.** An unreadable `accounts.json` stops the start with a message that names the file. Stop the service, keep a copy of the damaged file, then either fix the JSON or copy `accounts.json.bak` over it (owner `tessyn-web`, 600) and start. Changes since the backup are lost. A missing `accounts.json` next to its `.bak` stops the start in the same way. Only when both are gone does the server start again with only the configured administrator, and everybody else is gone.

**Mail.** Plain text over SMTP, from a queue in memory. A failed mail is tried again after 1, 5 and 30 minutes, then dropped; the log names the kind of mail and the account id, never the address. A pending account whose administrator mail did not go out gets it queued again at the next start. Other mails that were still queued at a restart are lost: the person registers or asks for a password again.

## 5. First-time setup (already done on `safe`; kept for a rebuild of the box)

1. **DNS.** Records for `tessyn.pro` and `www.tessyn.pro` that point to the server. Check: `dig +short tessyn.pro @1.1.1.1`.
2. **Folders** (on `safe`): `/var/www/tessyn` (`masteruser:tessyn-web`, 750), `/etc/tessyn-web` (`root:tessyn-web`, 750), `/var/lib/tessyn-web/keys` (`tessyn-web:tessyn-web`, 700). `redeploy.sh` creates the user and fixes these permissions (idempotent); only the config file itself must be created by hand.
3. **nginx and certificate.** Install the vhost from `deploy/nginx-tessyn.pro.conf`; its header has the `certbot certonly` command. Run `sudo nginx -t`, then reload. Check that the 443 block has `Strict-Transport-Security`, that `/api/events` and `/link/stream` have `proxy_buffering off` and `proxy_read_timeout 3600s`, that every location sets `X-Forwarded-For $remote_addr` (overwrite, not `$proxy_add_x_forwarded_for`), that `client_max_body_size` is `4M`, and that `/api/auth/` has `limit_req`.
4. **Config.** Create `/etc/tessyn-web/appsettings.Production.json` (section 3; template `deploy/appsettings.Production.example.json`). `sudo chown root:tessyn-web` and `sudo chmod 640`. **A value in this file overrides the code default**, so keep `CookieDays` 14 (idle) and `AbsoluteDays` 30 (absolute) unless you mean to change them.
5. **First deploy** (section 6); `redeploy.sh` enables and starts the unit.
6. **Desktop.** In TessynDesktop → Settings → **Web access**: tick Enabled, URL `https://tessyn.pro`, paste the link token (made under **Account** on the site), **Save**. The status line must reach **Connected since …**.
7. Open the site on the phone, log in, then Share → Add to Home Screen.

## 6. Deploy and redeploy

On the Windows PC, in the repository root (the web projects live in the `web-client` worktree until merged; run from the tree that holds `code/Tessyn.Web`):

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
.\code\Tessyn.Web\deploy\publish.ps1            # add -SkipClient when wwwroot is already fresh
bash code/Tessyn.Web/deploy/redeploy.sh         # Git Bash; optional argument: path to the tarball
```

- `publish.ps1` runs `npm ci` and `npm run build` in `ClientApp`, then `dotnet publish -c Release -r linux-x64 --self-contained true` (the server has no .NET 10 runtime; the app ships its own) and packs `code/Tessyn.Web/artifacts/tessyn-web.tar.gz` (about 48 MB). It refuses to pack when `wwwroot/index.html` is missing.
- `redeploy.sh` (host from `TESSYN_DEPLOY_HOST`, default `safe`; needs key-based `ssh`/`scp`): uploads the tarball and the unit, creates the `tessyn-web` user if missing, installs the unit and reloads systemd, stops the service, fixes the state and config permissions, empties `/var/www/tessyn` and extracts the new build, restores the permissions (750, files 640, `x` kept), removes the tarball, starts the service, then checks `/healthz` on the box (loopback) and publicly. It ends with `healthz (loopback): {"ok":true,"linkOnline":…}`.
- The public `/healthz` answers only `{"ok":true}`; **`linkOnline` is visible only on the box** (`ssh safe curl http://127.0.0.1:5320/healthz`), so use that to see whether the PC is connected.
- The public check uses `https://tessyn.pro/healthz`.
- The config, the keys and the accounts file are outside `/var/www/tessyn`, so a redeploy does not touch them and users stay logged in.
- There is no `.old` folder: to roll back, check out the previous commit, publish again and redeploy.
- A restart takes a few seconds: the server ends the open streams of browsers and desktops at once instead of waiting for them. The desktop reconnects by itself (backoff up to 30 s), and so do the browsers.
- A new web version reaches the phone on the next launch (`index.html` is fetched network-first).

## 7. Change a password

- Everybody, the administrator too: **Account → Change password**, or **Forgot password** on the sign-in page. A mail link (24 hours, one use) opens the page for the new password.
- **Every device of that account is signed out**, and its notifications stop until the next sign-in. Other accounts are not affected.
- Without working mail: see section 2.

## 8. Replace a link token

1. On the site: **Account → New link token**. The token is shown once. The desktop that uses the old one is disconnected and shows **Error: Link token rejected**.
2. On the desktop: Settings → **Web access**, paste the new token into the (write-only) token box and press **Save**. The status goes to **Connected since …**. An empty token box keeps the stored one.
3. Do not store the token anywhere else.

`Tessyn.Web new-link-token` still prints a token and its hash. It is only needed to put a hash in the config before the very first start.

## 9. Turn web access on or off on the desktop

- **Off:** Settings → Web access → untick Enabled → Save. The Connector stops at once; the site shows **Desktop offline**. The URL and token stay saved.
- **On:** tick Enabled → Save. No restart of TessynDesktop is needed.
- Closing TessynDesktop or putting the PC to sleep has the same effect as Off. When the PC wakes up the Connector reconnects by itself.
- To remove the setting completely, delete `%AppData%\TessynDesktop\web-relay.dat`.

## 10. Logs

- Server: `ssh safe "sudo journalctl -u tessyn-web -n 200 --no-pager"`; follow with `-f`. At Information level the log has no passwords, tokens, prompts or RPC payloads. Failed logins and link connects are logged with the real client IP. Accounts appear by id only: no addresses, names, tokens, links or mail bodies. One known warning at start: `No XML encryptor configured` (the Data Protection keys are stored unencrypted; the directory is readable by `tessyn-web` only).
- nginx: `/var/log/nginx/access.log` and `error.log`.
- Desktop: the TessynDesktop log (`%AppData%\TessynDesktop\logs`); the Connector logs connect, disconnect and the reason for a failure, never the token.
- Service state: `systemctl status tessyn-web`. Certificate: `sudo certbot certificates` (renewal is automatic).

## 11. Troubleshooting

| Symptom | Cause and fix |
|---|---|
| Site says **Desktop offline** | The Daemon Link is down. Check that TessynDesktop runs and the PC is awake; Settings → Web access shows the status. On the box `curl http://127.0.0.1:5320/healthz` shows `linkOnline: false` (the public endpoint no longer says). If the status is **Error**, read its reason, then see the next rows. |
| Desktop status **Error: Link token rejected**, server log shows 401 on `/link/stream` | The token is unknown or was replaced, or the account is not approved. Make a new one (section 8) and check the status of the account. |
| Desktop status **Error**, cannot connect, or **Invalid web server URL** | Wrong URL, DNS, or the server is down: `curl -I https://tessyn.pro`, `systemctl status tessyn-web`. A 502 from nginx means the service is not running. |
| Desktop status **Error: Link closed by the server** | The server restarted, or another link replaced this one. The connector reconnects by itself. |
| **Connected** but the phone stays offline | The phone is signed in to another account, or a second PC with the same account's token replaced this one. One link per account; the last one connected wins. |
| Login gives **429** | Throttled (FR.38.12): per IP, per address or overall, perhaps because of a stranger's wrong passwords. The quick way in is **Forgot password?**: the browser that chooses the new password is let through. Otherwise wait for `Retry-After`. nginx also limits `/api/auth/`. Restarting the service clears the app's counters. |
| Login gives **401** with the right password | The password was changed, or the account is another one than you think. The config hash counts only on the first start (section 2). |
| Login gives **403** | The account is not approved or is suspended. See **Accounts**. |
| No mail arrives | Spam folder; then the server log for mail errors; `Smtp` and `Registration` in the config. More than 5 mails to one address in 24 hours are dropped without an error. |
| Registration answers "This isn't possible right now" | The daily budget of registration mails is used up (50), or the job queue is full. |
| Login or logout gives **400** | The `X-Tessyn-Client: web` header is missing: a stale cached app, or a script calling the API (login and logout need it too). Reload the app. |
| Login gives **413** | The body exceeds 4 KB; not a normal login. |
| Logged out on every device unexpectedly | A logout or password change of that account, a suspension, or the 30-day absolute limit. Sessions idle for 14 days also end. |
| Updates arrive late or in bursts | nginx buffers the stream: check `proxy_buffering off` and `X-Accel-Buffering` on `/api/events` and `/link/stream`. |
| Phone shows old data after switching apps | Expected for a few seconds: the page resyncs when it becomes visible. If it never does, reload; check the server log for a crash. |
| Service will not start or crash-loops | `journalctl -u tessyn-web`: an unreadable `accounts.json` (section 4), an incomplete mail or registration setting while registration is open (section 3), no login on the very first start, or an unreadable config file. Check `sudo ls -l /etc/tessyn-web` (directory `root:tessyn-web` 750, file `root:tessyn-web` 640) and `/var/lib/tessyn-web` (`tessyn-web`, 700). The deploy user cannot list the 750 config directory, so use `sudo test`/`sudo ls`; `redeploy.sh` does. |
| Request fails with `-32002` (timeout) | The daemon took longer than 30 s (60 s for entries, tree and searches). The PC may be busy or the session file very large; retry. |
| Usage strip missing | `usage.get` answered `pending`, `unauthorized` or `unavailable` (the strip is hidden in those states); it appears when the first fetch finishes (`usage.changed`). |
| After a TessynDesktop restart the transcript reloads | Expected: session epochs restart at 0, so the app reloads the open transcript once. |
| A session hidden from the web Recent still shows in the desktop's Recent dropdown | The desktop refreshes its copy when `recent.hide` raises `SessionSettingsChanged`; an app started before that fix needs one restart (FR.25.14). |

## 12. Security notes

- A signed-in account gives remote control of the sessions on that person's PC. Use a long password that is used nowhere else; a second factor (TOTP) is a recommended follow-up (FR.25.39, todo Phase 40).
- **Separation.** Each account has its own relay, link token, uploads and notifications (FR.38.21). The administrator manages accounts but does not reach another account's desktop through the site.
- **Sessions.** The auth cookie `__Host-Tessyn.Auth` slides with a 14-day idle limit and ends 30 days after login at the latest. It carries a security stamp; **logging out or changing the password signs out every device of that account**. A device that signed in successfully also holds `__Host-Tessyn.Device` (180 days), which exempts it from the sign-in limits except 5 wrong passwords per 15 minutes.
- **The server is trusted.** Connections are HTTPS but not end-to-end encrypted: the server could read what passes through it.
- **Isolation.** The service user `tessyn-web` owns the keys and the accounts file and can read the config; `www-data` and the deploy user cannot read the keys. The Data Protection keys are not encrypted at rest (follow-up).
- Keep `appsettings.Production.json` and `accounts.json` out of git and out of backups that others can read.
- A link token is separate from the password. Replace it if the PC's `%AppData%` was exposed. Anyone with the token can pose as that account's desktop and see what its browsers send, but cannot sign in to the account.
- No filesystem paths, agent tokens, Claude session ids or profile directories are sent over the relay (FR.25.07). A logout clears saved drafts from the phone's local storage.
