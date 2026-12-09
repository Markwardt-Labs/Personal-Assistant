# User files

`AgentWorkspace` (the User folder), `UserFileService`, the instructions that keep the assistant to the rules of the folder, and the files tab of the client (`FilesViewModel`, `FileViewModel`, `FilesView`, `FilePageView`, `MarkdownView`).

## What the folder is for

The workspace of the agent has two kinds of content. Everything the agent keeps for itself (the `Preferences` folder, what it learned from reactions) is its memory, which it reads, writes and reorganizes as it sees fit. The `User` folder is the opposite: it holds only files that the user told the assistant, in the chat, to create, change or delete (a shopping list, a draft, a note), so its content is always something the user asked for and never something the agent decided to keep. Keeping the two apart is what lets the user trust the folder: nothing in it appears, changes or disappears unless they said so, and the agent's own bookkeeping never clutters it.

The rule is kept by instruction, not by a technical barrier, since the agent's file tools reach the whole workspace: the instructions of the assistant say to write there only on request, to name the file in the answer, to write markdown unless asked otherwise, and never to put memory or notes there. The paragraph that every session gets about the workspace says that the User folder is not memory, and the sessions that only read (mail, calendar, events, news) are told never to create, change or delete a file anywhere in the workspace. `AgentWorkspace.Prepare` makes the folder, empty, next to `Preferences`, and writes nothing into it.

## What the server shows

`UserFileService` answers two commands and pushes one event. `GetUserFiles` lists everything in the folder, subfolders included, as a flat list of relative paths (with `/`), sizes and times, ordered by path; names that start with a dot and links are left out, and the list stops at 2,000 entries and says so. `ReadUserFile` reads one file: the path has to be relative, may not contain `..`, and no part of it may be a link, so a link the agent or anyone else made cannot lead out of the folder; a folder, a missing file and a bad path each fail with a message. A file is read up to 256 KB, and a longer one is marked as cut (cut cleanly between characters). Text is decoded as UTF-8 without the byte order mark; a file with a zero byte near its start or that is not valid UTF-8 is reported as not text and sent without content, since the client shows nothing for it.

The server watches the folder (a `FileSystemWatcher` over the subfolders) and, 400 ms after the last change, lists it again and pushes `UserFilesChanged` with the whole list to every client. That is what makes the tab follow the chat: when the assistant writes a file because the user asked, the list and an open file change on the phone by themselves, without a refresh button. Whoever changes a file, the assistant or the user in a text editor on the PC, the effect is the same. If the folder cannot be watched (for example the system's limit on watches is used up) the server logs it, and the tab still reads the list each time it is selected.

## The tab

The tab is the fifth, before the chat. It lists one folder at a time, folders first and then files by name, with the number of items or the size and time under each name. A folder opens in place, and the list then has a bar with a back arrow and the folder's name; the back gesture steps up one folder. A file opens on its own page, with its name in a bar with a back arrow. Nothing in the tab changes a file: the user changes files by telling the assistant to.

A file whose name ends in `.md` or `.markdown` is shown rendered by `MarkdownView`, and every other text file as it is, in a fixed-width font. A file that is not text shows a short note instead, and a cut long file says that only its start is shown. The list follows `UserFilesChanged`: a folder that disappears moves the view up to the nearest folder that still exists, and an open file is read again when its size or time changed, or marked as deleted (its last text stays on screen) when it is gone, and read again if it comes back.

## Markdown

`MarkdownView` parses the text with Markdig and builds native Avalonia controls from the result: headings, paragraphs with bold, italic, strikethrough, inline code and links, nested bullet and numbered lists, task lists (a box instead of a bullet), quotes, code blocks that scroll sideways, rules and tables. Text can be selected. Links are drawn as links but not followed, and images are shown as their description in brackets, since a file in the User folder is a note and not a web page; raw HTML shows as the text it is. If the parser fails on a document the text is shown as it is.
