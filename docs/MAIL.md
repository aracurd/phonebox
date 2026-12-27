# Mail

The **Mail** widget shows how many messages are unread in your IMAP accounts: a count for each account and, when you
count more than one folder, for each folder. With its option **Show the latest unread senders and subjects** it also
lists who sent the newest unread messages and their subjects. A **there is unread mail** rule can show a page or a
notification while an account has unread mail.

By default it reads counts only: the agent never opens a folder, never reads a message, a header or a body, and never
marks anything read. With the senders option on, it reads the headers of a few messages as described in
[The latest senders and subjects](#the-latest-senders-and-subjects), still marking nothing read and never reading a body.

## Set it up

1. Make an **app password** for the account. Gmail, iCloud, Yahoo, Fastmail and most other providers need one for IMAP
   when the account has two-step sign-in (Gmail: **Google Account › Security › App passwords**). Use the provider's
   IMAP server name, for example `imap.gmail.com`, `imap.mail.me.com`, `imap.mail.yahoo.com` or `imap.fastmail.com`.
2. In **Settings › General › Mail**, turn on **Count unread mail** and press **Add an account**.
3. Enter a name for the account (it is what the phone shows), the IMAP server, the port (993; 143 with **STARTTLS**),
   your user name (usually the address), the app password and, if you want more than the inbox, the folders separated by
   commas (for example `INBOX, Clients`). Press **Test**: it signs in once and says how many messages are unread.
4. Save, and add a **Mail** widget (Web & data) to a page, or a rule with **there is unread mail**.

Microsoft 365 and Outlook.com accounts need OAuth instead of a password, which is not supported yet.

## What it does, and what reaches the phone

- Every 2 minutes by default (**Count every**, never less than 60 seconds), only while Mail is on and a Mail widget on an
  enabled page shows the account or an enabled rule uses it (one for a sender uses every account), the agent connects to the server over TLS, signs in, asks
  `STATUS folder (UNSEEN)` for each folder and signs out (with the senders option on, it reads a few headers before it
  signs out, see below). One count serves every phone.
- TLS is required: port 993 is TLS from the start, and with **STARTTLS** the upgrade must succeed before the password is
  sent. The server's certificate is always checked, with no way to skip the check, and so is whether it was revoked:
  see [Secure connection failed](#secure-connection-failed).
- `STATUS` does not open the folder, so nothing in it can be marked read, and no message is fetched for a count.
- After the server refuses the password, the account is not counted again until you change the account's settings. Other
  failures are retried after 60 seconds, then twice as long each time, up to **Count every**. Restarting the agent and
  pressing **Test** each sign in once more with the saved password, so a server that locks an account after a few
  refused sign-ins can still lock it: fix the password before you try again.
- An account name cannot hold "," or "|", which separate names in a widget's and a rule's list.
- An account with no name is called "Mail" (then "Mail 2"…), never its user name. When two accounts have the same name,
  the later one gets the first free number, and an account keeps the name a widget or a rule already uses.
- The server, the user name and the password stay on this computer. The password is write-only: the settings page never
  shows it again. None of them reach the phone, the log or an error message.
- The phone gets each account's name, its folders' names and unread counts, the kind of a failure (sign-in refused,
  secure connection failed, server not reachable, folder not found) and when it was counted; senders and subjects only
  with the widget's option on (see below).

## Secure connection failed

**secure connection failed** means the agent did not get a secure connection it could trust, so it never sent the
password: it is not a wrong password, and changing the password will not fix it (a refused password shows **sign-in
refused** instead). The usual causes:

- The certificate could not be checked for revocation. Besides the certificate itself, the agent asks whether it was
  revoked, at the OCSP or CRL addresses the certificate names (servers of the authority that issued it, not of your mail
  provider). On a network that blocks or cannot reach them, such as some company networks, proxies or firewalls, the
  check fails and so does the count. Allow those addresses, or try from another network to confirm it.
  On macOS the system checks revocation only through OCSP and never downloads a CRL, so for a certificate that names
  only a CRL (Gmail's, many Let's Encrypt ones) the answer is "unknown": there, and only for that answer, the agent
  accepts the certificate. A revoked, expired, untrusted or misnamed certificate is still refused.
- The certificate does not match the server name, has expired, or is self-signed.
- With **STARTTLS**, the server does not offer the upgrade.

## Widget options

- **Accounts to show**: account names separated by commas; empty shows every account.
- **Show each folder's count** (on by default): with more than one folder, a line for each under the account.
- **Show the latest unread senders and subjects** (off by default): under each account, its newest unread messages,
  each with the sender, the subject and how long ago it arrived. **How many to show**: 1 to 10, 3 by default.

## The latest senders and subjects

Turn this on only if everyone who can see the phone may read them: **with it on, the senders and subjects of your
newest unread mail are readable by anyone who sees the phone's screen**, and a paired browser panel that shows the
page gets them too.

- For the widget, only the accounts a widget with the option on lists are read this way, and only while that widget is on an enabled
  page. A phone whose own page selection (Settings › Phones) leaves that page out gets none, and so does any widget
  with the option off, even for the same account. Each widget gets as many as its own **How many to show**.
- At each count, for each folder that has unread mail, the agent opens the folder read-only (`EXAMINE`), looks for
  unread messages among the newest 500 (`UID SEARCH … UNSEEN`; once more among the newest 20,000 when there are too
  few), and fetches the envelope and arrival time of the newest few (`UID FETCH … (ENVELOPE INTERNALDATE)`). That marks
  nothing read and reads no body, no attachment and no other header. Recipients and the message id come with the
  envelope and are dropped at once.
- The sender is the display name, or the address when there is none. A display name that is itself an address other
  than the real one shows the real address. Invisible characters that could reorder or hide part of a line are removed,
  senders are cut at 100 characters and subjects at 200.
- They are kept in memory only, never written to disk, the log, a rule's text, a notification or an error message.
- Turning the option off stops reading them at the next count, and the widget stops showing them at once.

## The rule

**there is unread mail** holds while an account it names has unread messages. Its text field takes account names
separated by `|`; empty means any account. The rule's text says how many are unread, never who sent them.

**there is unread mail from a sender** holds while one of the 50 newest unread messages of any account is from a sender
in its text field, again separated by `|`, in any letter case:

- a whole address: `ana@example.com`
- everyone at a domain: `@example.com`
- a part of the sender's name or address: `Ana`

An empty field matches nobody. While such a rule is on, the agent reads the headers of those messages as described in
[The latest senders and subjects](#the-latest-senders-and-subjects), for every account and without the widget's option.
The senders are compared on the computer and stay there: the phone, the log and the rule's text get the number only.
Anyone can write any sender into a mail, so don't let such a rule run a shortcut that would do harm.

## Turning it off

Turn off **Count unread mail**, remove the account, or remove the widget and the rule. The previous password stays in
`config.json.bak` until the next save, so to retire one, revoke the app password at your provider.
