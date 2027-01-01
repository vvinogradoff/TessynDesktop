> Area file of the requirements (index: [README](README.md); old IDs and where they went: [ID-MAP](ID-MAP.md)). **New area, approved by the Architect on 2027-01-01 and live at https://tessyn.pro since that day.** (Commits before the merge call it FR.37, a number that belongs to the follow-ups.) It amends [FR.25](FR.25-Web-Client.md).

### FR.38 — Tessyn Web with accounts

> **Why.** Tessyn Web had one login from the server's configuration and one desktop. It is now opened to other people. Anyone can register, the administrator decides who gets in, and every account reaches only its own desktop. A person who signs in can send messages to the sessions on their PC, and those sessions can run commands there. So registration, sign-in and the separation of accounts are security requirements.

The public address is `https://tessyn.pro`. Use cases: [UC.WA.01](/docs/usecases/UC.WA.01-Web-Accounts.md). Test cases: [TC.WA.01](/docs/testcases/TC.WA.01-Web-Accounts.md). Operations: [web-client](/docs/features/web-client.md). The desktop's side of the relay is unchanged: [tdcp-spec §8](/docs/refactoring/tdcp-spec.md).

**Terms.**
- **Account:** one person's login.
- **Administrator:** an account with the administrator flag. The first one is made from the configuration (FR.38.41).
- **Desktop:** a person's Tessyn daemon that connects with the account's **link token**.
- **Relay:** what passes calls and events between an account's browsers and its desktop.

### Amendments to existing requirements

| Existing | Amended by | Change |
|---|---|---|
| FR.25.01, FR.25.02 | FR.38.20, FR.38.21, FR.38.43 | The server now keeps accounts. There is one Daemon Link per account. |
| FR.25.03 Authentication | FR.38.01–FR.38.11 | Many accounts, registration, approval, password reset by mail. Sign-out ends the sessions of one account. The `auth-epoch` file is gone. |
| FR.25.04 Login throttling | FR.38.12 | New limits per address and overall. |
| FR.25.05 Request protection | FR.38.12, FR.38.32 | 4 KB body limit for the new paths; nginx limits `/api/auth/`; another account on a browser starts with no local data. |
| FR.25.06 Link token and allowlists | FR.38.20 | The token belongs to an account and is made on the site. The allowlists do not change. |
| FR.25.08 Layout ("Login page") | FR.38.30, FR.38.31 | Signed-out pages, "Connect your desktop". |
| FR.25.28, FR.25.29 Live updates | FR.38.21, FR.38.22, FR.38.24 | Events, buffer and limits are per account. |
| FR.25.31 Remote API v1 (server errors) | FR.38.22 | New server error `-32003`. |
| FR.25.35 Relay link protocol | FR.38.20, FR.38.21 | One link per account, not one for the server. |
| FR.25.37 Settings section "Web access" | FR.38.33 | The section names the site and links to the registration. |
| FR.25.38 Deployment and configuration | FR.38.40–FR.38.43 | New address, new settings, mail, accounts file. |
| FR.25.39 Out of scope | FR.38 | A second user is now in. |

### Accounts

**FR.38.01 — Registration.** Anyone can register with a name and an email address. An account works only after the address is confirmed and the administrator has approved it.
- A name is 1 to 80 characters after trimming, with no control characters. It is a stranger's free text. It never appears in a mail to an address that is not confirmed, never in a mail subject, never in a log.
- The person chooses the password **after** confirming, so nobody can register a stranger's address and set its password in advance.
- What the server does with a registration:

| The address | Result |
|---|---|
| unknown | a new `unconfirmed` account with a confirm link; mail *confirm*. With 500 unconfirmed accounts already, a warning is logged and the request is dropped |
| `unconfirmed` | new link (the old one stops working), new name, mail *confirm* |
| `pendingApproval`, `rejected` | mail *waiting* |
| `approved`, `suspended` | mail *already registered* |

**FR.38.02 — Same answer, same time.** The answer to a registration or a password request is the same, in content and in time, whether or not the address has an account. The difference is only in the mail.
- On the request thread the server checks only what does not depend on the address: the form, whether registration is open, the throttles and the overall mail budget.
- The rest is done by a background job from a queue in memory (200 places). A full queue answers 503 `busy`.

**FR.38.03 — Confirmation link.** 24 hours, one use, one open link per account. Opening it changes nothing; the person chooses a password on the page and sends it.
- The token is in the URL fragment (`#/set-password/<token>`), so it reaches no server log and no referrer. The server keeps only its hash.
- A missing, used, replaced or expired link answers 410 `linkExpired`; they look the same.
- A weak password answers 400 and leaves the link usable.
- The server checks the token again in the one change that uses it. Of two parallel requests exactly one wins.
- Every hour, and at start, unconfirmed accounts whose link has expired are removed.

**FR.38.04 — The administrator is told.** When an address has been confirmed, the administrator gets a mail (configured address) with name, address, time and a link to the Accounts page. It is sent again after a restart if it had not gone out. The mail comes after confirmation, not after registration, so that invented addresses do not reach the administrator.

**FR.38.05 — Administration.** The administrator approves, rejects, suspends and deletes accounts on the Accounts page. Only administrators reach it. The administrator flag is read from the store on every request, never from the cookie.

| Action | Allowed from | Effect |
|---|---|---|
| approve | `pendingApproval`, `rejected`, `suspended` | `approved`; mail *approved* |
| reject | `pendingApproval` | `rejected`; no mail |
| suspend | `approved` | `suspended`; browsers and desktop are disconnected (FR.38.23) |
| delete | any | the account is removed (FR.38.23) |

Any other change answers 409 `invalidState`. An `unconfirmed` account can only be deleted. An administrator cannot suspend their own account, and cannot delete their own or another administrator's account (409 `ownAccount`).

**FR.38.06 — What the person is told.** Approval is mailed to the person. A rejection is not: sign-in and mails keep saying that the account waits for approval.

**FR.38.07 — Who gets in.** Only approved accounts can sign in or connect a desktop. Where an account stands is told only after the right password (403 `notApproved` or `suspended`). A wrong password answers 401 in every case.

**FR.38.08 — Forgotten password.** Link valid 24 hours, one use. A new password signs the account out on every device and is confirmed by a mail.
- An unknown address gets nothing. An `unconfirmed` address gets a new confirm link. All others get a reset link.
- The old password keeps working until the new one is set.
- The link lives as long as the window of the mail limit (5 per address in 24 hours, FR.38.12). A stranger who uses up the mails of an address therefore always leaves its owner a link that works.
- Whoever opens the link owns the address. The browser that chose the password becomes a trusted device of the account, and the wrong passwords from its IP for this address are forgotten. This is the way in for somebody whose address is throttled because of a stranger.
- The desktop stays connected. The mail about the change says how to replace the link token, in case somebody else was in the account.
- A sign-in with the old password that is being checked while the new one is set does not count (401).

**FR.38.09 — Passwords.** 12 to 1024 characters, not the email address; kept as PBKDF2-SHA256 (format of FR.25.03).

**FR.38.10 — Sign-out.** Signing out signs out every device of that account and stops its notifications until the next sign-in. Other accounts are not affected. A new password, a suspension and a deletion do the same. An open event stream also ends when the absolute lifetime of its sign-in is over. A message the server has already accepted is still delivered.

**FR.38.11 — Own account.** A person can delete their account with their password. The password check counts against the sign-in limits. The administrator's account cannot be deleted (409 `adminAccount`). The same address can register again and gets a new, empty account.

**FR.38.12 — Limits for people.** Attempts, registrations, mails and password checks are limited. An address is throttled the same way whether or not it has an account. The defaults can be configured under `TessynWeb:Auth:Throttle` and `TessynWeb:Registration`.

| What | Default limit |
|---|---|
| failed sign-ins per IP (IPv6 /64) | 5 per 15 min |
| failed sign-ins per IP and day, for all addresses together | 30 per 24 h |
| failed sign-ins per address, known or not | 20 per 60 min |
| failed sign-ins overall | 300 per 60 min |
| a trusted device of the account (it has signed in, or chosen the password, before) | exempt from all of these except the first |
| after a successful sign-in | that attempt and this IP's earlier failures for the same address are forgotten, nothing else |
| register and forgot per IP, together | 5 per 60 min and 10 per 24 h |
| set-password per IP | 20 per 60 min |
| mails to one address (confirm, waiting, already registered, reset) | 5 per 24 h; more are dropped silently |
| registration mails overall | 50 per 24 h, then `register` answers 503 `busy` |
| reset mails overall | 50 per 24 h to approved accounts, and another 50 to all others; then dropped silently |
| password hashing | 2 at the same time; a request waits up to 5 s, then 429 with `Retry-After: 5` |

Every 429 carries `Retry-After`. The daily limits per IP are there so that one computer cannot keep an address throttled all day, close the registration for everybody, or use up the password mails.

**FR.38.13 — Closing registration.** Registration can be closed in the configuration (`register` answers 403 `registrationClosed` and the site hides the buttons). Everything else keeps working. Forgot password and approvals work whenever mail and `Registration:PublicBaseUrl` are configured (the links in the mails start with it).

### Relay

**FR.38.20 — Link token.** Each account has one link token, made on the site and shown once. A new one replaces the old one and disconnects the desktop that uses it. The server keeps only the SHA-256.

**FR.38.21 — Separation.** An account's browsers reach only that account's desktop, and an account's desktop reaches only that account's browsers: calls, replies, events, request status, uploads and notifications.
- An endpoint reaches a relay only through the account it has just authenticated. After every connect or subscribe the authentication is checked once more.
- A reply id of another account means nothing. A claim of another account's upload answers 404 like an unknown id and does not use the claim up.
- A notification subscription belongs to the account that last sent it.

**FR.38.22 — Limits per account.** Everything an account can make the server hold is limited per account. Another account does not notice when one reaches a limit.

| What | Limit | Beyond it |
|---|---|---|
| open browser streams | 20 | the oldest one ends (its browser reconnects) |
| calls in flight to the desktop | 64 | JSON-RPC error `-32003` "Too many requests at once" |
| frames waiting for the desktop | 256 and 16 MB in total | as if offline (`-32001`) |
| parameters of unfinished requests | 16 MB in total | `-32003` |
| one event | 1 MB of JSON | not kept; browsers get `resync` |
| event buffer | the configured count and minutes, and 8 MB in total | oldest dropped |
| frames waiting for one browser | 2,000 and 8 MB in total | the stream ends; the browser reconnects |
| remembered requests (`/api/requests`) | 200, and 8 MB of results in total | oldest finished ones dropped; if all are unfinished, `-32003` |
| request bodies read at the same time | 16 from browsers (`/api/rpc`), 8 from the desktop (`/link/*`) | the next one waits |
| uploads at the same time | 2 | 429 |
| bytes of waiting uploads | 400 MB, and 1 GB for all accounts | 507 |
| notification addresses | 20 | 409 |

**FR.38.23 — Suspending and deleting.** Suspending or deleting an account ends its browser streams and its desktop link at once. Deleting also stops the account's unfinished deliveries and removes its uploads and notification addresses. The account is changed first and disconnected afterwards.

**FR.38.24 — Nothing is kept.** Session content is only ever in memory, for at most about 10 minutes; uploads wait on disk until fetched, at most an hour.
- Housekeeping runs once a minute for every relay: old buffered events, finished requests and expired uploads go even when nothing happens.
- A relay without desktop, browsers, buffered events and requests is removed. A new relay starts its event sequence higher than any earlier one, so a returning browser gets `resync` and cannot silently miss events. The same holds after a server restart.

**Health.** `GET /healthz` answers `{ ok }`. A loopback caller gets `{ ok, linkOnline, desktopsOnline }`.

**Push services.** A notification address must be an https URL on the default port whose host is a known push service: `fcm.googleapis.com`, `*.push.apple.com`, `*.push.services.mozilla.com`, `*.notify.windows.com`. The option `TessynWeb:Push:AllowedHosts` replaces the list. Anything else answers 400: otherwise a stranger could make the server send requests anywhere. The merging of notification bursts is per account.

### Site

**FR.38.30 — Signed-out pages.** Start, register, sign in, forgot password, choose password, privacy, terms.

| Route (hash) | Who |
|---|---|
| `#/`, `#/login`, `#/register`, `#/forgot` | signed out |
| `#/set-password/<token>`, `#/privacy`, `#/terms` | signed in and signed out |
| `#/account`, `#/admin`, `#/connect` and the routes of FR.25 | signed in |

- The start page is for browsers. The installed Home Screen app goes straight to sign in.
- Signed out on any other route: sign in first, then the wanted route opens.
- The operator name and contact address of the privacy and terms pages come from `GET /api/site`; a sentence whose value is missing is left out.

**FR.38.31 — Connect your desktop.** An account without a link token is shown "Connect your desktop" after signing in; it notices by itself when the desktop is online.

**FR.38.32 — Another account on the same browser.** When a different account signs in on a browser, everything stored locally for the previous one is removed first. The same account keeps its settings.

**FR.38.33 — The desktop names the site.** Tessyn on the desktop (Settings, Web access) names the site and links to the registration.

**FR.38.34 — Notifications after a sign-in.** After a sign-in the client sends an existing notification subscription to the server again. The server forgets it at sign-out (FR.38.10).

### Operations

**FR.38.40 — Address.** The public address is `https://tessyn.pro`; `www` and `http` redirect to it. The address used before is switched off once the Architect's phone and desktop have moved (decision of 2027-01-01).

**FR.38.41 — First start.** On the first start without an accounts file the configured login and link token become the administrator's account; later the configured values are ignored. The configured link token is optional: the administrator can make one on the site. Notification addresses from before there were accounts belong to the administrator.

**FR.38.42 — Mail.** Mail goes out over SMTP, from a background queue with retries.
- One mail at a time, 30 s timeout. A failed mail is tried again after 1, 5 and 30 minutes, then dropped with a logged error (mail kind and account id only).
- At start, every `pendingApproval` account whose administrator mail has not gone out gets it queued.
- Plain text, UTF-8. Links start with `Registration:PublicBaseUrl`, never with the request's host. Every mail to a person ends with the contact address when one is configured.

| Mail | Sent when |
|---|---|
| confirm | registration of a new or unconfirmed address; forgot password on an unconfirmed address |
| waiting | registration of a pending or rejected address |
| already registered | registration of an approved or suspended address |
| reset | forgot password |
| password changed | a new password was set with a reset link |
| approved | the administrator approved the account |
| administrator | an address was confirmed (to the administrator) |

**FR.38.43 — Accounts file.** Accounts are kept in `accounts.json` in the state directory (atomic writes, mode 600, one backup). An unreadable file stops the start with a clear message.
- The state directory is `TessynWeb:StatePath`, or else the parent of `DataProtectionKeysPath`. With neither, accounts live in memory only.
- The file is read at start. The server is the only writer.
- When an account is removed, the backup gets the new content first and the file after it, so neither keeps the removed person's data. A removal that cannot be written has not happened.
- A missing `accounts.json` next to an existing `accounts.json.bak` stops the start with a message too. Otherwise the server would begin again with only the configured administrator.
- Format: `{ "version": 1, "accounts": [ … ] }` with `id`, `email`, `name`, `status`, `isAdmin`, `passwordHash`, `epoch`, `linkTokenSha256`, `linkTokenCreatedUtc`, `mailTokenSha256`, `mailTokenPurpose`, `mailTokenExpiresUtc`, `createdUtc`, `confirmedUtc`, `adminNotifiedUtc`, `decidedUtc`, `lastSignInUtc`. Secrets are kept only as hashes.

**Logs.** The log names account ids, never addresses, names, tokens, links or mail bodies. IP addresses are logged as before.

### HTTP API

All bodies are JSON. Every POST needs `X-Tessyn-Client: web`. Errors are `{ "error": "<sentence for the user>", "code": "<code>" }`; the client decides on `code` and shows `error`. The body limit under `/api/auth/`, `/api/account` and `/api/admin` is 4 KB. Dates are ISO 8601 UTC, enums are camelCase, missing values are left out.

`AccountResponse` = `{ email, name, isAdmin, hasLinkToken }`.

| Request | Answers |
|---|---|
| `GET /api/site` (anyone) | 200 `{ registrationOpen, publicUrl, operatorName?, contactEmail? }` |
| `POST /api/auth/register` `{ email, name }` | 202 `{ status: "sent" }` for every well-formed form; 400 `invalidEmail`, `invalidName`; 403 `registrationClosed`; 429 `throttled`; 503 `busy` |
| `POST /api/auth/forgot` `{ email }` | 202 `{ status: "sent" }`; 400 `invalidEmail`; 429 `throttled`; 503 `busy` |
| `POST /api/auth/set-password` `{ token, password }` | 200 `{ status: "approved" \| "pending" }`; 400 `weakPassword`; 410 `linkExpired`; 429 `throttled` |
| `POST /api/auth/login` `{ email, password }` | 200 `AccountResponse` and cookies; 401 `invalidCredentials`; 403 `notApproved`, `suspended`; 429 `throttled` |
| `POST /api/auth/logout` | 204 |
| `GET /api/auth/me` | 200 `AccountResponse`; 401 |
| `GET /api/account` | 200 `{ email, name, isAdmin, createdUtc, hasLinkToken, linkTokenCreatedUtc?, desktopOnline }` |
| `POST /api/account/link-token` | 200 `{ token, url, createdUtc }`; `url` is `Registration:PublicBaseUrl`, or the request's own `https://<host>` without it |
| `POST /api/account/delete` `{ password }` | 204, cookie cleared; 401 `invalidCredentials`; 409 `adminAccount`; 429 `throttled` |
| `GET /api/admin/accounts` | 200 `{ accounts: [ AdminAccount ] }`, newest first |
| `POST /api/admin/accounts/{id}/approve` | 200 `AdminAccount`; 404 `notFound`; 409 `invalidState` |
| `POST /api/admin/accounts/{id}/reject` | as approve |
| `POST /api/admin/accounts/{id}/suspend` | as approve; own account 409 `ownAccount` |
| `POST /api/admin/accounts/{id}/delete` | 204; 404; own or an administrator's account 409 `ownAccount` |

`AdminAccount` = `{ id, email, name, status, isAdmin, createdUtc, confirmedUtc?, decidedUtc?, lastSignInUtc?, hasLinkToken, desktopOnline }`; `status` is `unconfirmed`, `pendingApproval`, `approved`, `rejected` or `suspended`.

`/api/account*` needs a signed-in account. `/api/admin/*` answers 401 when signed out and 403 to an account that is not an administrator.

| `code` | `error` |
|---|---|
| `invalidEmail` | Enter a valid email address. |
| `invalidName` | Enter your name (up to 80 characters). |
| `registrationClosed` | Registration is closed at the moment. |
| `throttled` | Too many attempts. Try again later. (sign-in: "Too many failed attempts") |
| `busy` | This isn't possible right now. Try again later. |
| `weakPassword` | Use at least 12 characters, and not your email address. |
| `linkExpired` | This link is no longer valid. Ask for a new one. |
| `invalidCredentials` | Invalid email or password |
| `notApproved` | Your account isn't approved yet. You'll get an email when it is. |
| `suspended` | This account is suspended. |
| `adminAccount` | The administrator's account can't be deleted. |
| `ownAccount` | You can't do this to this account. |
| `invalidState` | This account has changed in the meantime. Reload the list. |
| `notFound` | There is no such account. |

### Configuration

Section `TessynWeb`, in addition to the settings of FR.25.38.

| Key | Default | Meaning |
|---|---|---|
| `Registration:Enabled` | `false` | open registration |
| `Registration:PublicBaseUrl` | — | start of every link in a mail |
| `Registration:AdminEmail` | — | gets the administrator mail |
| `Registration:ContactEmail` | empty | shown on the site and in mails |
| `Registration:OperatorName` | empty | shown on privacy and terms |
| `Smtp:Host`, `Port` | empty, `587` | mail server |
| `Smtp:User`, `Password` | empty | login at the mail server |
| `Smtp:From`, `FromName` | empty, `Tessyn` | sender |
| `Smtp:EnableSsl` | `true` | STARTTLS |
| `Smtp:PickupDirectory` | empty | write `.eml` files there instead of sending (tests, development) |
| `Push:AllowedHosts` | the list above | allowed push services |
| `Auth:Throttle:…`, `Registration:…PerDay` | FR.38.12 | the limits for people |
| `StatePath` | parent of the keys directory | state directory |

When `Registration:Enabled` is true the start-up check requires: `PublicBaseUrl` is an absolute https URL without a path (http is allowed for localhost), `AdminEmail` is a valid address, mail is configured (`PickupDirectory`, or `Host` and `From`), and there is a state directory. Port 465 is refused, because the mail client does not support implicit TLS.
