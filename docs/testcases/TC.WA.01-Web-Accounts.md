# TC.WA.01 — Tessyn Web accounts

Related requirements: [FR.38](/docs/requirements/FR.38-Web-Accounts.md). Related use cases: [UC.WA.01](/docs/usecases/UC.WA.01-Web-Accounts.md) (UC.WA.01–UC.WA.05).

Approved by the Architect on 2027-01-01. An automated test names its case id in the method name, title or comment.

**Levels.**
- **server** — xUnit in `code/Tessyn.Web.Tests` (`WebApplicationFactory`, fake daemon, mails written to a pickup folder, manual clock).
- **stack** — xUnit in `code/Tessyn.Web.E2E.Tests` (real server, real daemons with their own data roots, fake `claude`).
- **client** — Vitest and Playwright in `code/Tessyn.Web/ClientApp`.
- **manual** — on the live server, `https://tessyn.pro`.

## Registration and password (server)

| ID | Precondition | Steps | Expected | Level |
|---|---|---|---|---|
| TC.WA.01 | Registration open, mail to a pickup folder | Register; open the confirm link from the mail; set a password; administrator approves; sign in | Every step succeeds; the mails are confirm, administrator, approved | server |
| TC.WA.02 | A new, an unconfirmed, a pending, a rejected, an approved and a suspended address | Register each | The answers are byte-identical; each gets its own mail | server |
| TC.WA.03 | Registration open, then closed | Send bad forms; a name with control characters; register while closed; read the confirm mail | 400 with `invalidEmail` or `invalidName`; 403 `registrationClosed`; the name is never in the confirm mail | server |
| TC.WA.04 | A confirm link | Open it; use it twice; use it after 24 h; use a link replaced by a newer one; use it twice in parallel | Opening changes nothing; the second use, the late use and the old link answer 410; parallel use has one winner | server |
| TC.WA.05 | A confirm link | Send a password that is too short, too long, or the email address; then a good one | 400 `weakPassword`; the link stays usable and the good password works | server |
| TC.WA.06 | An approved account, signed in, with an open stream and a notification subscription | Ask for a reset; use the link after 24 h and in time; sign in with the old password while the new one is being set; try the old password before and after; ask for an unknown address | The old password works until the new one is set; then every device is signed out, streams end, subscriptions are gone, a notice mail goes out that also names the link token; the link works once and only for 24 h; the overlapping sign-in is refused; the unknown address gets nothing | server |
| TC.WA.07 | Pending, rejected and suspended accounts | Sign in with right and wrong passwords; register them again | Pending and rejected look the same at sign-in and in mails; suspended is told apart; a wrong password never tells | server |
| TC.WA.08 | Default limits | Run past each limit of FR.38.12, also with parallel guesses | Each limit holds; every 429 carries `Retry-After`; an unknown address is throttled like a known one; a trusted device is exempt from all of them except 5 per 15 min | server |
| TC.WA.09 | One IP with failures for two addresses | Sign in successfully to one of them | Only that address's failures from this IP are forgotten; the other counter stays | server |
| TC.WA.10 | A confirmed registration | Read the administrator mail; restart while it has not gone out; restart after it has | Name, address, time and Accounts link are in it; it is sent again after a restart; never twice | server |
| TC.WA.11 | A mail server that fails | Register; advance the clock | The browser gets the normal answer; retries after 1, 5 and 30 minutes, then a logged error; no address, name, token or link in the log | server |
| TC.WA.12 | `PublicBaseUrl` set | Register with a foreign `Host` header | The link starts with the configured address | server |
| TC.WA.13 | Unconfirmed accounts, some expired | Start the server; advance an hour | Only the expired ones are removed | server |
| TC.WA.14 | An address that strangers have throttled with wrong passwords; then the same with the person's own wrong passwords | Sign in with the right password; choose a new password through a mail link; sign in from that browser and from another one; let one IP guess all day | Refused first; after the link that browser gets in, the other one does not; one IP can hold an address up for less than an hour a day | server |
| TC.WA.15 | Registration open | Register invented addresses from one IP, five an hour | The eleventh in 24 h answers 429 with `Retry-After`, `forgot` too; another IP can still register | server |
| TC.WA.16 | Approved and unapproved accounts | Use up the password mails with unapproved accounts; use up the five mails of one approved address, then its owner asks | Approved people still get theirs; the owner's last mail holds a link that works until new mails are possible | server |

## Administration and account (server)

| ID | Precondition | Steps | Expected | Level |
|---|---|---|---|---|
| TC.WA.20 | Accounts in every state | List; make every allowed change; make every refused change; use an unknown id | Newest first; allowed changes answer the account; refused ones 409 `invalidState`; unknown id 404 | server |
| TC.WA.21 | Signed out; a normal account; an administrator | Call `/api/admin/*`; take the administrator flag away in the store and call again | 401; 403; 403 at once with the same cookie | server |
| TC.WA.22 | A signed-in account with a desktop, a stream and a subscription | Suspend; try the cookie and the link token; approve again | Signed out, stream ended, desktop dropped and refused, subscriptions gone; after approval both can connect again | server |
| TC.WA.23 | Two accounts | Delete one by the administrator, one by the person; try cookie and token; register the same address again | Cookie and token are dead; the new account is empty | server |
| TC.WA.24 | An administrator | Suspend or delete their own account | 409 `ownAccount`; deleting through `/api/account/delete` answers 409 `adminAccount` | server |
| TC.WA.25 | An account with a connected desktop | Make a link token; make another one | Shown once; the old one is refused and its desktop dropped; only the hash is on disk | server |

## Relay (server)

Two accounts, A and B, each with a fake desktop.

| ID | Precondition | Steps | Expected | Level |
|---|---|---|---|---|
| TC.WA.30 | Both connected | Send calls with equal ids at the same time | Each browser gets its own desktop's reply | server |
| TC.WA.31 | Both connected | Publish events and drop a link; open A's stream with B's `Last-Event-ID` | Events and `link.status` never cross | server |
| TC.WA.32 | A request of A | B asks `/api/requests/{id}`; both use the same request id | 404 for B; equal ids do not mix | server |
| TC.WA.33 | A blob uploaded by A | B's desktop claims it, then A's | 404 for B; A can still claim it | server |
| TC.WA.34 | Subscriptions of both | Post attention from each desktop; subscribe one endpoint under A, then B; B unsubscribes A's | Notifications go only to the own account; the endpoint moves to the last subscriber; A's is not removed by B | server |
| TC.WA.35 | Both connected | Run A past every limit of FR.38.22 | Each limit behaves as written; B is not affected | server |
| TC.WA.36 | Open stream and link | Sign out, change the password, make a new token, suspend, also between the check and the connect; let the absolute lifetime of the sign-in pass | The connection ends or is refused in every case | server |
| TC.WA.37 | Buffered events, a finished request, an old blob | Advance the clock with no traffic | Housekeeping removes them | server |
| TC.WA.38 | A signed-in account | Subscribe with endpoints inside and outside the list, with a port, user info or an IP address, and a look-alike host | Only the listed services on the default port are accepted; others 400 | server |
| TC.WA.39 | A browser with a `Last-Event-ID` | Let the idle relay be removed, or restart the server; reconnect | The browser gets `resync` | server |

## Files (server)

| ID | Precondition | Steps | Expected | Level |
|---|---|---|---|---|
| TC.WA.40 | An empty state directory and a configured login | Start; change the configuration and start again; damage `accounts.json`; delete an account and read the backup | The configured login becomes the administrator once, and gets the notification addresses from before; later values are ignored; a damaged file stops the start with a clear message; the backup holds no deleted person; a deletion that cannot be written has not happened | server |
| TC.WA.41 | Registration open | Start without a state directory; start with the accounts file missing and its backup there | Both starts are refused with a message that says what to do; no file is made | server |

## Stack

| ID | Precondition | Steps | Expected | Level |
|---|---|---|---|---|
| TC.WA.50 | One server, two real daemons, two accounts | Both read their tree, send a turn, get events, upload a file | Nothing of the other account appears in any answer or event | stack |
| TC.WA.51 | The server with registration open and a mail folder, two real desktops, a real browser | Register; confirm; the administrator approves from the mail's link; make a token; connect the desktop; send a message; make a new token; change the password; delete the account | Every step works through the pages; the administrator never sees the person's sessions; the new token drops the desktop until it has it; nothing is left after the deletion | stack (`TESSYN_FULLSTACK=1`) |

## Client

| ID | Precondition | Steps | Expected | Level |
|---|---|---|---|---|
| TC.WA.60 | Signed out | Start page; register; try with registration closed and when throttled | "Check your mail" with the address; no create button when closed; the server's text when throttled | client |
| TC.WA.61 | A password link | Choose a password: approved, pending, weak, expired | The right result for each; the expired link leads to a new one, for a signed-in person through the account page; the token leaves the address bar | client |
| TC.WA.62 | Signed out on `#/admin` | Sign in: not approved, suspended, throttled, then as administrator | The message for each; a longer wait also points to "Forgot password?"; after success the wanted route opens | client |
| TC.WA.63 | An account without a token | Create a token; copy it; let the desktop come online | Shown once; "Connected" appears by itself | client |
| TC.WA.64 | The account page | New link token; change password; delete with password | A warning before the new token; a mail link for the password; deletion asks for the password; the administrator has no delete | client |
| TC.WA.65 | Accounts in every state | Approve, reject, suspend, delete; make a conflicting change | Waiting first; confirmation names the person; 409 reloads the list | client |
| TC.WA.66 | Local data of account A | Sign in as B; sign in as B again | Nothing of A is left; B keeps its settings | client |
| TC.WA.67 | Notifications granted and subscribed | Sign out and sign in | The subscription is sent again | client |
| TC.WA.68 | Installed app, signed out | Open it | Sign in, not the start page | client |
| TC.WA.69 | Signed out and signed in, with and without operator and contact | Open privacy and terms | Both pages open; sentences with a missing value are left out | client |

## Manual checks on the live server

Status: TC.WA.80, 81, 84 and 85 passed on 2027-01-01; TC.WA.82 and TC.WA.83 are **open**.

| ID | Precondition | Steps | Expected | Level |
|---|---|---|---|---|
| TC.WA.80 | A real mailbox that has no account | Register on `https://tessyn.pro`; open the mail; set a password | The mail arrives (check the spam folder), the link opens on tessyn.pro, the account is pending | manual |
| TC.WA.81 | TC.WA.80 done | Read the administrator's mailbox; approve from the link; read the person's mailbox | The administrator mail has name, address and link; the approval mail arrives | manual |
| TC.WA.82 | The approved account and a PC with Tessyn | Make a link token; save it in Settings, Web access | "Connected"; the sessions of this PC and no other appear; the administrator's own desktop stays connected | manual |
| TC.WA.83 | A phone with the site installed | Switch notifications on; let a session post a Focus item; sign out and in; repeat | A notification arrives both times | manual |
| TC.WA.84 | The phone and the desktop use tessyn.pro | `curl -I` the `www` and `http` forms of tessyn.pro; after the old address is switched off, open it | `www` and `http` redirect to `https://tessyn.pro`; the old address no longer answers, and nothing of the phone or the desktop notices | manual |
| TC.WA.85 | The MCP service that shares the server or domain | Call it before and after the web deploy | It answers the same at its address; Tessyn Web serves nothing there | manual |
