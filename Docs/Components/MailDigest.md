# Mail digest

`MailDigestService`, `MailDigestAi`, `DailySchedule` and the `JsonFile` the digest is kept in.

## Making a digest

The digest is made in two steps, in separate AI sessions that are deleted again afterwards.

First the mail is listed. The AI reads it itself, but a week of mail in one read was more than a session got through (it stopped part way and said so), so the server asks for one day at a time: seven sessions for the seven days before now, three at a time, each with the Gmail connector and a Gmail search of the form `after:<epoch> before:<epoch> -in:sent -in:drafts` (so archived mail and promotions count and sent mail does not) and a limit of 80 messages, the newest when a day has more. A session answers with the messages (the identifier the Gmail tools gave, sender, subject, date, a short preview, whether it is unread), or with a problem sentence when the Gmail tools are missing or fail; the instructions say that a long list is not a problem. A day that fails is read once more, and a second failure fails the digest: the problem becomes the error of the state, nothing is saved and the older digest stays. The messages of all days are joined, once per identifier, newest first.

Then the mail is grouped. A session with no connectors and no web is given the listed messages and the background instructions and answers with topics (a title, importance and the identifiers of its messages; the title is the whole entry on screen, one line that says what the user needs to know, so there is no separate summary). Having no connectors means that the session that reads the text of the emails cannot act on anything an email says. `Arrange` checks the answer against the listed messages: identifiers the AI invented are dropped, a message goes into the first topic that names it, a topic left with no message is dropped, and messages the AI left out become one `Other mail` topic of low importance, so nothing is lost. Topics are ordered by importance (critical, high, normal, low, junk) and then by their newest message; the identifiers `t1`, `t2` follow that order. The client shows the first three importances in the list and collapses low and junk. With no mail the AI is not asked to group.

A message opens through `MailReader`: a session of its own, fast and low effort, with the Gmail connector fetches the message by identifier and answers with its headers and body, which is cut at 20,000 characters and kept in memory (100 messages) so the second opening is instant.

## When

`Start` runs `DailySchedule`: a digest is made when none was saved, then a day after the last one, so a restart does not make a new one early, and an hour after an attempt that made nothing new. `Get` returns the state at once; it starts a generation only when there is no digest at all or the caller asks to refresh (the refresh of Settings), and one generation runs at a time (a second request while one runs just reports it). The state is pushed to every client as `MailDigestChanged` when a generation starts and when it ends, with the last error (a connector that is not connected, an AI that failed) while the older digest stays. The digest is saved through a temporary file, and reactions are marked on the topics when the state is built, by title.

## What is trusted

The model is asked for structure and the server keeps the guarantees the screen relies on (every message once, only listed messages, a stable order). The identifiers of the listed messages cannot be checked against the mailbox, so a wrong one shows as an error when the message is opened.
