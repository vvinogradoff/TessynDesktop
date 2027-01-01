# UC.WA.01 — Tessyn Web accounts

Related requirements: [FR.38](/docs/requirements/FR.38-Web-Accounts.md). Related: [UC.WEB.01](/docs/usecases/UC.WEB.01-Web-Client.md) (using the web client once signed in). Test cases: [TC.WA.01](/docs/testcases/TC.WA.01-Web-Accounts.md).

Approved by the Architect on 2027-01-01.

## Actors

- **Person** — somebody who uses Tessyn on their PC and wants to reach it from a browser.
- **Administrator** — the account that decides who gets in.
- **Web app** — the single-page app in the browser.
- **Server** — Tessyn.Web: accounts, mail, relay.
- **Desktop** — the person's Tessyn daemon.

## Preconditions (common)

- The server runs and mail is configured.
- Terms: Account, Administrator, Link Token, Relay, Daemon Link (see the glossary).

---

## UC.WA.01 — Register and get approved

**Actors:** Person, Administrator, Web app, Server.
**Preconditions:** Registration is open. The Person has no account.

**Main flow:**
1. The Person opens `https://tessyn.pro`. The start page says what Tessyn Web does and offers **Create an account** and **Sign in**.
2. The Person enters name and email.
3. The Web app shows **Check your mail**. The Server mails a confirm link (24 hours, one use).
4. The Person opens the link and chooses a password of at least 12 characters.
5. The page says that the email is confirmed and the account waits for approval.
6. The Administrator gets a mail with name, address, time and a link to the Accounts page.
7. The Administrator signs in (if needed), the Accounts page opens, and they press **Approve**.
8. The Person gets a mail with the sign-in link and signs in.

**Alternative flows:**
- **A1 — The address already has an account:** step 3 looks the same. The mail says that the account waits for approval, or that it already exists, with links to sign in and to a new password.
- **A2 — The link expired or was used:** the page says so and offers to ask for a new one.
- **A3 — Registered twice before confirming:** only the newest link works.
- **A4 — Registration closed:** the start page has no **Create an account** and says that registration is closed.
- **A5 — Weak password:** the page shows the rule; the link stays usable.
- **A6 — Signing in too early:** with the right password the Web app says that the account is not approved yet. With a wrong password it says only that email or password is wrong.
- **A7 — Never confirmed:** the account is removed after the link has expired.
- **A8 — Too many attempts:** the Web app says to try again later.

**Postconditions:** an approved account without a link token.
**Covers:** FR.38.01–FR.38.07, FR.38.09, FR.38.12, FR.38.13, FR.38.30, FR.38.42.

---

## UC.WA.02 — Connect a desktop

**Actors:** Person, Web app, Server, Desktop.
**Preconditions:** The Person has an approved account and Tessyn on their PC.

**Main flow:**
1. The Person signs in. The account has no link token, so **Connect your desktop** opens.
2. In Tessyn on the PC the Person opens Settings, **Web access**, which names the site.
3. The Person ticks **Enable web access** and enters the web server URL (the page shows it with a copy button).
4. On the site the Person presses **Create link token** and copies the token. It is shown only once.
5. The Person pastes it into **Link token** and presses **Save**.
6. The page changes from "Waiting for your desktop…" to "Connected" by itself. The Person presses **Open my sessions**.

**Alternative flows:**
- **A1 — Later:** the Person skips the page and finds the token under **Account**.
- **A2 — New token:** under **Account**, **New link token** asks for confirmation. The desktop that uses the old one is disconnected and shows that the token is rejected until the new one is saved.
- **A3 — Another account signed in on this browser before:** nothing of it is shown; its local data was removed.

**Postconditions:** the account's browsers reach this desktop and no other.
**Covers:** FR.38.20, FR.38.21, FR.38.31–FR.38.33.

---

## UC.WA.03 — Forgotten password

**Actors:** Person, Web app, Server.
**Preconditions:** The Person has an account.

**Main flow:**
1. On the sign-in page the Person chooses **Forgot password** and enters the email address.
2. The Web app says: if this address has an account, a link is on its way.
3. The Person opens the link (24 hours, one use) and chooses a new password.
4. Every device of the account is signed out and its notifications stop.
5. The Person gets a mail saying that the password was changed, and signs in.

**Alternative flows:**
- **A1 — Unknown address:** step 2 looks the same; no mail.
- **A2 — The address was never confirmed:** the mail is a confirm link instead.
- **A3 — Link not used:** the old password keeps working.
- **A4 — Account not approved:** the new password is set; signing in still says where the account stands.
- **A5 — A stranger has locked the address with wrong passwords:** signing in says to try again later and points to **Forgot password?**. After choosing a new password the Person can sign in on that browser at once.
- **A6 — Somebody else was in the account:** the mail about the new password says to make a new link token under **Account** as well.

**Postconditions:** the old password and all old sessions are dead. Notifications start again after the next sign-in.
**Covers:** FR.38.02, FR.38.08–FR.38.10, FR.38.34.

---

## UC.WA.04 — The administrator decides, suspends, deletes

**Actors:** Administrator, Web app, Server.
**Preconditions:** The Administrator is signed in.

**Main flow:**
1. The Administrator opens **Accounts**. Waiting accounts come first.
2. The Administrator approves or rejects a waiting account. Approval is mailed; a rejection is not.
3. Later the Administrator suspends an approved account and confirms. The person's browsers are signed out and the desktop is disconnected at once.
4. The Administrator can approve it again.
5. The Administrator deletes an account and confirms. Its data is removed; the same address can register again.

**Alternative flows:**
- **A1 — Not an administrator:** the page is not offered and the server answers 403.
- **A2 — The account changed in the meantime:** the Web app says so and reloads the list.
- **A3 — Own account:** it cannot be suspended or deleted.

**Postconditions:** the list shows the new state.
**Covers:** FR.38.05, FR.38.06, FR.38.23.

---

## UC.WA.05 — Delete the own account

**Actors:** Person, Web app, Server.
**Preconditions:** The Person is signed in and is not the administrator.

**Main flow:**
1. The Person opens **Account** and chooses **Delete account**.
2. The page says what is deleted and asks for the password.
3. The Person confirms. The account, its link token and its notification addresses are removed; browsers and desktop are disconnected.
4. The Web app shows the start page.

**Alternative flows:**
- **A1 — Wrong password:** nothing is deleted; repeated wrong passwords are throttled.

**Postconditions:** the cookie and the link token are dead. The same address can register again and gets an empty account.
**Covers:** FR.38.11, FR.38.23.
