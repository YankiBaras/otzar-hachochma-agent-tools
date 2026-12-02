# Bar-Ilan Responsa for AI agents: `responsa-mcp` (IT-780)

Lets an AI agent (Claude Code, Claude Desktop, or any MCP client) search and read the user's own licensed **Bar-Ilan Responsa Project** (פרויקט השו"ת) in the background, while the user keeps working in their own Responsa. Tested live on Responsa 29; other versions are expected to work (see "Responsa versions").

## How it works

- `responsa-mcp.exe` starts **its own** `RESPONSA.exe` on a private Windows desktop that is never shown, so none of its windows ever appears on the user's screen. Responsa allows several instances, so the user's own Responsa keeps working normally.
- It drives that instance only with Win32 messages to its own process:
  - search dialog, results window, "כתיבת מקורות"
  - the search dialog's database chooser: to limit a search to books (IT-789), a click posted to its own hidden tree window, not real mouse input; and to select every database before a search without books (IT-892)
  - Responsa's own File → Save, which writes Unicode text to the tool's save folder; the tool reads the file and deletes it (see "The Save As window" below). A text is saved page by page, only as much as the call asks for (see "Responsa's weekly save quota" below).
- It never reads Responsa's content files (the books and their indexes) and never drives or ends the user's Responsa. It reads three small files:
  - `Responsa.env`, to find the data folder
  - the workspace autosave `DATA\responsaext1.029` (on Responsa 29; see "Responsa versions" below), which it copies, compares and may put back
  - `Responsa.ini`, **read only**, for Responsa's weekly save counter (IT-933)
- It changes no option through Responsa's Options dialog. It does switch its own instance to advanced search and may tick "search all databases"; Responsa keeps such choices in its workspace autosave, which the tool protects.
- It is a single exe with nothing to install. It is built with the C# compiler that ships with Windows (.NET Framework 4.x), as x86 to match Responsa. MCP runs over stdio only, with no network port.

## Install on a PC

1. Build once (on any Windows PC): `powershell -File responsa\build.ps1`. The result is `responsa\dist\responsa-mcp.exe`, about 90 KB.
2. Copy `responsa-mcp.exe` to a folder of your own, for example `%LOCALAPPDATA%\ResponsaMcp\bin\`.
3. Register it:
   - **Claude Code:** `claude mcp add responsa -- "%LOCALAPPDATA%\ResponsaMcp\bin\responsa-mcp.exe"`
   - **Claude Desktop** (`claude_desktop_config.json`):
     ```json
     { "mcpServers": { "responsa": { "command": "C:\\Users\\<you>\\AppData\\Local\\ResponsaMcp\\bin\\responsa-mcp.exe" } } }
     ```
   - **Claude Desktop from the Microsoft Store** (IT-945, as reported by a pilot on Windows 11; not checked here): the Store version did not read `%APPDATA%\Claude\claude_desktop_config.json`. The pilot had to put the same `mcpServers` entry in the `claude_desktop_config.json` of each of these folders:
     - `%APPDATA%\Claude\`
     - `%LOCALAPPDATA%\Packages\Claude_*\LocalCache\Roaming\Claude\`
     - `%LOCALAPPDATA%\Claude-Data\Claude_*\`

     `Claude_*` is the Store package's folder name, which differs per PC. If the server does not appear in Claude Desktop, look for `claude_desktop_config.json` under these folders, and restart Claude Desktop after the change.
4. Install the skill: copy `skill\responsa` to `%USERPROFILE%\.claude\skills\`, or upload it as a skill in Claude.
5. Check: `responsa-mcp.exe doctor` first prints the Responsa version, the workspace file it found, every Responsa install found and the environment Responsa will get (`install:`). It then starts the private instance, runs a control search, opens one text, prints how the Save As window went (`save_dialog:`) and stops. It takes about 15 seconds. When something fails on your Responsa version, send this output.
   - **`responsa-mcp.exe doctor --no-text`** (IT-934) runs every check except saving a text, so it adds nothing to Responsa's weekly save quota (see below). **Use it to send a report.** Plain `doctor` saves one page of a short text (measured on 29: 1,457 of the quota). Both forms take an optional control query: `doctor --no-text "#שבת [1:2] #חנוכה"`.
   - Both forms open one short text in the private instance **without saving it**, to find the save commands in that Responsa version's menus (`text_menu:`). `save_commands:` says how each save command was found (see "Command ids" below), and `menus_not_matched:` lists a menu in which one was not found.
   - `doctor` also lists every kept workspace copy by path (`kept_workspace_backups:`); `status` gives only their number and folder.
   - `doctor` prints `search_window:`: how long Responsa took to show its search window on this PC, and the switch to "חיפוש מתקדם" (IT-944). It is printed after a failure too.
   - When a step gets stuck, `doctor` also prints `windows:`: every visible window of the private instance as it was at that moment, with its title, window class and button labels, and the titles of its inner (MDI) windows (IT-892). No other text of a window is printed. The same list ends the tool's error message.

The Responsa disk (Disk-on-Key) must be connected, exactly as when the user runs Responsa.

## Tools

| Tool | Does |
|---|---|
| `status` | Starts the private instance if needed; reports install, version (`responsa_version`, `version_tested`), every install found (`responsa_installs`, the one used marked), the workspace file it protects (`workspace_file`), whether Responsa's environment had to be completed (`environment`), open searches, Responsa's weekly save quota (`save_quota`, IT-933), and the number and folder of kept workspace copies (`kept_workspace_backups`, `kept_workspace_backups_folder`; IT-934: never every path, a pilot had 35). |
| `search` | Advanced-syntax query. Returns the total, results per database, and the first results (source line + snippet), up to 50. Optional `books`: search only named books (see below). IT-934: when Responsa refuses the search, the reply has `too_many_results: true` (more than 32,000) or `query_error` (Responsa's message), and no `total`; `total: 0` means no results. IT-944: the first search of an instance also has `search_window_seconds`, how long Responsa took to show its search window. |
| `get_results` | Another page of a search (≤ 50). The last 3 searches are kept. Each result has its real number `n` in the search. If Responsa's save holds anything but exactly the asked results, nothing is returned: the call fails and the instance is restarted (earlier `search_id`s are gone). |
| `open_text` | One unit of text by reference (`בבלי ברכות כז ב`, `שוע אוח רסג`), up to `max_chars` (default 5,000, at most 60,000). Only that much is saved, page by page (IT-933): `saved`, `saved_part`, `truncated` and `save_quota` say what was saved and what Responsa counted. `source` is never empty. When several sources match, `candidates` (first 20) and `opened` name them. |
| `close_windows` | Closes the result and text windows of the private instance. |

## Searching only some books (IT-789)

`search` takes an optional `books`: up to 20 names from Responsa's database tree, e.g. `["דניאל"]` or `["רש\"י ומפרשיו / רש\"י / דניאל", "מצודת דוד"]`.

- **Names.** Each item is matched against the tree's categories, sub-categories and books (the top three levels). Quotation marks and gershayim are ignored, and so is word order, because Responsa stores some names in visual order. A deeper node (for example Rashi on one book) is reached through a path, parts separated by `/`.
  - No match, or two matches at the same level: an error with the candidates (as paths). Nothing is searched.
  - One match higher in the tree than the others (e.g. `בראשית` the book and the `בראשית` parts of Hasidic books): that one is taken and `books_note` names the others.
- **Selecting.** The tool opens its instance's database chooser and presses "התחל שוב" (clear). It then posts a click to each named node of its own hidden tree. Each node is verified: its icon turns green (image 0).
  - The click is posted in the tree's own DPI awareness (IT-794). Responsa's windows are system-DPI-aware; posted from the DPI-unaware tool, Windows scaled the click point with the display scaling (at 125% a click landed one or more rows lower, or below the tree).
  - It reads the result back from Responsa's own "רשימת המאגרים שנבחרו" view. The search runs only if that view shows exactly the named nodes; otherwise the instance is restarted and an error is returned. The search never runs wider than asked.
  - The reply's `scope` is that read-back.
- **Afterwards.** The selection lives only in the tool's instance's memory. Measured on Responsa 29: confirming it writes nothing to the data folder, and the instance is never closed normally, so it is never saved. The user's own selection on disk is untouched.
  - A later search without `books` runs on every database again (next section). The instance is not restarted, and earlier `search_id`s stay.
- **Speed.** The first search with `books` reads the tree names once per server (measured 6–24 s, about 10,000 nodes); later ones add about 1–5 s. Narrowing to books does not make Responsa's search itself faster.

## A search without `books` covers every database (IT-892)

A pilot reported that when he chose a list of books in his own Responsa, the agent's searches were limited to the same books. Measured on Responsa 29:

- A new instance reads the database selection saved in Responsa's data folder (`DATA\responsahgb.029` and the `[Hagbala]` part of `Responsa.ini`): the user's own choice.
- "חיפוש בכל המאגרים" (`all_databases: true`) does not lift a books limit. With `דניאל` selected, `שבת חנוכה` found nothing, and Responsa said "החיפוש מוגבל לספרים. האם ברצונך לחפש בכל המאגרים?".

So before a search without `books`, the tool opens its own instance's database chooser:

- **Already everything:** every top-level node of the tree is selected (green). The chooser is cancelled, and nothing changes. This takes about 0.7 s, once per instance.
- **Otherwise:** the tool presses the chooser's "בחר הכל", found by its label. If a node is still not selected after that, it is clicked, and each node is checked. Then the tool presses OK. This took 0.9 s on Responsa 29; clicking all 20 nodes took 8 s.
  - The tool does this again after a search with `books`. Once it has selected everything on an instance, it does not open the chooser again until the next search with `books`.
- **Measured on Responsa 29:** after this, `שבת חנוכה` found 193 results in 16 databases, with no limit message.
- **The user's own selection is never used and never changed.** The chooser's OK changes only the instance's memory. Responsa saves the selection when it exits normally, and the tool's instance never does (it is terminated).
  - Measured on Responsa 29, by hashing the data folder before and after: `responsahgb.029` keeps its bytes and time. In `Responsa.ini` only the `Report=` line changed, which Responsa writes on its own (see below); the `[Hagbala]` part did not change.
  - The only other changes are the history lists listed below.
- **What the reply says:**
  - When the user's own Responsa was limited to books, the reply has a `scope_note` saying that the search ran on all databases and that the user's selection was not used or changed.
  - If Responsa still says "מוגבל לספרים" after this, the reply has a `scope_warning`. That has not been seen.
- **If the chooser cannot be used on a version** (it was measured on Responsa 29 only): the instance is restarted once, the search runs as before IT-892, and its reply has a `scope_warning` that names the problem. That server does not try the chooser again, so one difference never turns every search into an error.
- A search **with** `books` behaves as before (previous section).

### Responsa 33: "בחר במאגר אחד לפחות" and results limited to the user's books (IT-945)

A pilot on Responsa 33 got this on every search: "Responsa showed '': אזהרה | בחר במאגר אחד לפחות. while the books were selected". His own Responsa was limited to one book (the Mordechai), so `#שבת [1:2] #חנוכה` found 2 results; on Responsa 34 the same query finds 2,110. Searches with `books` failed the same way. There is no Responsa 33 here, so the cause is not known. The tool now:

- **Ticks "חיפוש בכל המאגרים" by a real click.** Before, it set the box with `BM_SETCHECK`, which changes only how the box looks. A pilot (Yoskovitz) measured on Responsa 34 that Responsa then still searched only the user's books. The tool now sends `BM_CLICK`, only when the box's state differs from the one asked, and waits until the box shows it. A box that is disabled or does not change is an error that names the version.
  - After the chooser failed, a search without `books` ticks the box even when `all_databases` was not given, since it is the only way left to lift the user's selection.
- **Checks the chooser in Responsa's own "selected" view before OK.** The tree's green icons were taken as proof that a database was selected. On the pilot's Responsa 33 every icon looked selected, and OK still said that nothing was. So the tool now reads "רשימת המאגרים שנבחרו" (the list OK applies) before it presses OK, and before it believes "already everything".
  - A database that the view does not list is clicked once more, and the view is read again. If it is still missing, OK is never pressed, and the tool goes on as when the chooser cannot be used (above).
  - A version whose selected view cannot be switched to keeps the old check by the icons, and the diagnostics say so.
- **Answers "בחר במאגר אחד לפחות" in the middle of a selection.** One possible cause is a version that warns the moment its selection is empty: after "התחל שוב" (clear, used for `books`), or after a "בחר הכל" that clears instead of selecting. Before OK the tool answers that warning with its own "אישור", notes the step, and goes on. The result is checked in the selected view as always. At OK the warning still stops the selection, because there it means that nothing is selected.
- **Says it plainly.** When every database could not be selected, `scope_warning` starts with "Results may be limited to the books selected in your own Responsa", so the agent knows why it got 2 results instead of 2,110. If Responsa itself said "מוגבל לספרים", the reply also has `limited_to_your_books: true`.
  - A search with `books` on a version other than 29, whose chooser fails, returns an error that says book-limited search does not work on that version yet, and asks for `doctor --no-text`.
- **Diagnostics.** The error and the first `scope_warning` carry what the chooser saw: the step that got the message (after "בחר הכל", after a node click, in the selected view, or at OK), the top-level database names with their icon numbers before and after, the "בחר הכל" button (id, label, enabled, state, before and after its press), and what the selected view listed. `doctor` prints the same as `chooser:`, and `all_databases_box:` says how "חיפוש בכל המאגרים" was set. Database names, icon numbers and button labels only, never a book's text.
- **What is a guess:** whether the click on the box lifts the user's selection on Responsa 33, and which of the changes above fixes the chooser there. The next `doctor --no-text` from Responsa 33 will show which step fails, if one still does.
- Thanks to Yechiel Itamar, who reported this from Responsa 33, and to Yosef Michael Yoskovitz, whose measurement on Responsa 34 showed that the box needs a real click.

## Responsa's weekly save quota (IT-933)

Responsa limits how much text can be saved on one PC in 7 days. A pilot on Responsa 34 found this; the format was checked here on Responsa 29:

- **The counter:** `Responsa.ini`, section `[FileSavingParams]`, key `Report=`: entries `DDMMYY<amount>`, one per day. Responsa updates the day's total after each text save (on 29, `3011261457,` became `3011263516,` after one save).
- **The limit:** before each **text** save Responsa adds up the last 7 days. Above its limit it adds an entry `99MMYY<limit>` and refuses every text save with "תקלה פנימית מס' 430". **This blocks the user's own saves in their own Responsa too.** Saving search results is not counted (`test/live-mcp.ps1` checks this).
- **The official position (IT-937).** The Responsa Project's staff stated it on the project's official forum (threads t=126 and t=2569):
  - **Why:** the limit protects copyright. License clause 2.4 bars "massive" printing, copying or saving of texts ("הדפסה והפקת (העתקה או שמירה) טכסטים באופן מסיבי"), and lets the company cancel copying and saving.
  - **The limit:** 200,000 characters per rolling 7 days.
  - **The block is permanent (item 14):** error 430 goes away only after Responsa is reinstalled. That is the official remedy, and the only one the tool names.
- **The limit per version (IT-937, item 15).** On Responsa 34 a pilot measured 800,000 (his block entry `991126800000`), and the tool uses that there. On every other version it uses the official 200,000. Where no block entry confirms the figure on that version, `save_quota` has `limit_is_estimate: true`, and its note cites the official source. A block entry in the counter names that Responsa's own limit, which is then used. Responsa's counter does not count plain characters (see the next point), so the tool compares the counter with the limit as Responsa does.
- **What the tool is for.** Focused reading, one question at a time: a few short passages that answer it. It is not a way to copy or save texts in bulk, and it saves as little as it can (below).
- **What is counted is not the characters saved.** Measured on 29: a Talmud page, 3,167 characters saved, added 3,122; a Shulchan Aruch siman with its commentary marks, 5,430 characters, added 12,283.

**Hard rule.** The quota is set by Bar-Ilan, the rights holder, and relates to the license's limits on bulk extraction. The tool never writes, resets, edits or works around `Report=` or any other quota data, and never tries to make Responsa skip or miscount a save. It only reads the counter, saves less, and stops before the limit. Yanki and the development manager agreed on this on 2026-11-30.

What the tool does:

- **Saves less.** Responsa's text window offers Save → "הקטע הנבחר" (the selection), "חלון" (what the window shows) and "הכל" (all). Before IT-933, `open_text` saved "הכל" every time. Now it maximizes its own text window and saves "חלון", one page at a time, paging down between saves, until `max_chars` is reached or the text ends. The pages are joined where they repeat each other. On 29 the joined pages of `שוע אוח רסג` were exactly the text of one "הכל" save.
  - A short text that `max_chars` covers anyway is saved with one "הכל" save. That counts less than its pages, because each page after the first repeats part of the one before. This is decided **before any save**: the page height is measured by a page down and back (scrolling saves nothing), and the text is estimated at about 92 characters a line (measured on 29). After a page has been saved, the tool never saves "הכל" of the same text, which would count that page again with the whole source (review round 1).
  - At most 10 pages are saved in one call. A longer text stops there, `truncated`, and the rest is not saved.
  - The default `max_chars` is 5,000 (it was 20,000).
  - Measured on 29: a maximized "חלון" page is about 2,600 characters, and for a Shulchan Aruch siman it counted 5,000 to 6,200. "הכל" of that siman counted 12,283.
- **Reads the counter, read only.** `SaveQuota` reads `Report=` of the install in use (shared, never locked), adds up the last 7 days and detects the block entry. `status` and `doctor` show it as `save_quota`: `state` (`none`, `ok`, `near` from 75%, `blocked`, `unknown`, `unreadable`), the use of the last 7 days, and the limit (`limit_is_estimate` when no block entry or measurement confirms the official figure on this version). IT-937: no date of release is given any more.
- **Stops before the limit.** Before each save it reads the counter again. A save that could reach the limit is not made. The message says that the user's own saving would be blocked too, that only a reinstall lifts the block (the official position), and when older saves leave the 7-day window so this save fits. Pages already saved are returned, with `quota_stop` (and `truncated`). A page is estimated at what the last page of the same call added, times 1.5; the first page at 15,000.
- **Measures, never assumes.** Every `open_text` reply has `save_quota.added_by_this_call`, read from the counter before and after.
- **Explains error 430.** If Responsa still refuses with error 430, the error says that the quota is used up, for the user's own Responsa too, the official reason (copyright, license clause 2.4), and that only a reinstall lifts the block (IT-937). It gives no date and names no other remedy.
- **No text is never a success (IT-934).** When Responsa refuses a text save it may still write the file with only its closing line of asterisks and say "הקובץ נשמר", before or instead of error 430. A saved page or text that is empty, or only asterisks and whitespace, is never returned. With the counter blocked, the error is the quota's (pages already saved are returned with `quota_stop`). Otherwise the error says Responsa saved no text, names the quota as the likely cause, and asks for `doctor --no-text`. A real text with a line of asterisks in it is a text.
- **`more` after a quota stop (IT-934).** A call stopped by the quota never suggests a larger `max_chars`; its `more` points to `quota_stop`.
- **A view that cannot be paged** (no readable scroll bar, seen on no version so far): IT-934 (finding 7 of Itamar Levi's review) no longer saves "הכל" by itself. `open_text` returns an error and saves nothing. With `save_whole_unit: true`, asked for explicitly, it saves the whole unit at once; its size is unknown before saving, so the estimate (60,000) is a guess, and Responsa's own error 430, explained as above, is the backstop.
- **The probe must come back (IT-934).** The page height is measured by a page down and back before anything is saved. If the view does not come back to its start, the call fails with nothing saved and the instance is restarted. Before IT-934 this fell back to one "הכל" save, whatever `max_chars` was.
- **Paging that stops (IT-934).** A page down that does not move the view before its end is not "complete": the text is `truncated`, and `more` says a larger `max_chars` will not help.
- **Error 430 only from Responsa's own words (IT-934).** A save error counts as error 430 only when a Responsa dialog's own text has 430 and "תקלה". The tool's own messages (e.g. a range "430-449") never turn into a quota error.
- **A block entry (IT-937, item 14; this reverses IT-934's old-entry rule).** Any `99MMYY` block entry reads as `blocked`, whatever its month. An entry of the month of a day in the 7-day window stops every text save, as before. An entry of an earlier month only also reads as `blocked`, and the note says it looks old, but a text save is still tried: if Responsa saves, no error 430 comes and the call goes on; if it refuses, error 430 is explained as above.
- **At the official limit (IT-937).** On a version where no block entry confirms the limit, a counter at 200,000 reads as `near`, not `blocked` (no block is known), and every text save still stops there.
- **Unknown format.** If the counter's format is not understood on a version, `state` is `unknown`. Nothing is shown as usage, nothing is guessed, and nothing is stopped because of it.

**Credit.** Yosef Michael Yoskovitz, a pilot user on Responsa 34, found the weekly quota and error 430, and reviewed responsa-mcp (2026-11-30). The blocked `Report=` value he measured is used in the offline tests (`test/OfflineTests.cs`, IT-934), with this credit.

## What it leaves behind, and what it protects

- **Search history:** the agent's searches go into Responsa's former-queries list (`DATA\responsahst.029`), and opened texts into the former-texts list (`responsahis.029`). These lists are shared with the user's Responsa; that is how Responsa works.
- **Workspace autosave (`DATA\responsaext1.029` on Responsa 29).** Responsa writes this file every few minutes and when it exits normally, and reopens those windows on the next start. The tool's instance writes it too. The tool keeps the user's version safe as follows:
  - **Before start:** the tool keeps a copy of the user's version, one copy per server and per instance (`%LOCALAPPDATA%\ResponsaMcp\workspace\`). A crash, a restart or another server never overwrites it.
  - **A second server** (another MCP client) never copies the file as it is on disk while another server's instance is alive, because that instance may have just written it. It takes that server's copy instead, so all servers put back the same bytes. If two live servers keep different copies, a third does not start its instance and says so.
  - **While its instance is alive:** the tool checks the file every 1.5 s and whether the user's Responsa is running.
    - **The user's Responsa is not running:** a change can only come from a tool instance, so the user's version is put back at once. If the file did not exist before, it is removed. If another live server keeps a different copy, nothing is written.
    - **The user's Responsa is open:** a change in that time cannot be attributed. The tool leaves it, and the user's own later autosave or exit save decides. The tool remembers the last bytes it saw in that time.
    - **The user's Responsa exits:** Responsa writes its exit save when it is asked to close, and the process ends 2 to 6 seconds later (measured on Responsa 29). If the file was last written no later than the moment the user's Responsa exited, it is that exit save, and it becomes the version the tool protects. If it was written after that moment, the tool's instance wrote it: the last bytes seen while the user's Responsa was running become the protected version and are put back.
    - **The user's Responsa crashes or is ended** (exit code not 0, so there is no exit save): the file may hold the tool's autosave from the overlap, or the user's own last autosave, and the tool cannot tell which. It writes nothing. If the file differs from the protected version, that version is kept aside as `*.kept.bak` (listed in `status`), and the file as it is becomes the version protected from then on.
  - **If the tool's instance crashes:** the tool settles the file first, then keeps a new copy and starts a new instance.
  - **When the tool's instance ends,** and **at the next server start for a server that died:** the copy is removed only if the workspace file equals it. Otherwise the tool writes nothing to the workspace file. It keeps the copy intact as `*.kept.bak` (with `*.kept.meta`) and lists it under `kept_workspace_backups` in `status`, so it can be restored by hand.
    - This happens, for example, when the server is killed after the tool's instance autosaved while the user's Responsa was open, or when the instance ends while the user's Responsa is open and the file changed.
    - Kept copies are never deleted by the tool. They are small (a few KB to a few hundred KB) and can be deleted by hand once the user's Responsa shows the right windows.
  - **To restore a kept copy by hand:** close every Responsa, then copy the `*.kept.bak` file over the workspace file named in `status` (`DATA\responsaext1.029` on Responsa 29). The `file=` line of the `*.kept.meta` next to it names the file it was kept from.
  - **Residual case:** after the user's Responsa crashes during an overlap in which the tool's instance autosaved, the next Responsa the user opens may show the tool's windows. The user's previous layout is not lost: it is the kept copy listed in `status`.
  - **At start:** the tool closes any windows its instance restored from the file.
- **Ending the instance:** the tool terminates its own process through the handle it got when starting it, so its PID is never confused with a reused one. There is no Responsa exit routine, so Responsa's exit save of its settings never overwrites the user's. The instance record and the copy are released only after the process has actually exited. If it does not exit within 15 s, everything is kept and no new instance is started. At start-up Responsa itself adds a `Report=` key to `Responsa.ini`.
- **When the instance ends:** when the MCP client closes the server (stdin closes). An instance left by a server that crashed is ended the next time a server starts. Only instances the tool recorded are ended, after checking that the same process is still `RESPONSA.exe` with the recorded creation time. If that check cannot be read (the name or creation time of a running process), nothing is ended and the record is kept for the next start.
- **Errors:**
  - If an operation gets stuck (a search or window that does not finish in time), or Responsa shows an internal error or an unknown window, the tool restarts its instance at once and says so. Nothing late from that operation can leak into the next call.
  - A search that does not finish, and a Save As window that does not open, end their error message with the windows the instance showed: title, class and button labels (IT-892).
  - `open_text` never takes a results window, or a results-by-database window, that an earlier search opened late as its text. It saves only while its own text window is the active one (IT-892).
  - A stored results window is used only while it is still a window of the tool's own instance.
- **Temp files:** extracted text is deleted in the same call, even when saving fails. Every save goes to one folder that stays, `%LOCALAPPDATA%\ResponsaMcp\save`, under its own GUID file name, so two servers never share a file. At the next start, files there older than 6 hours (left by a server that stopped mid-save) are removed, and so are the per-server temp folders of earlier versions.
  - **Why the folder stays (IT-933):** Responsa remembers the folder of its last save (`Sh_private` in `Responsa.ini`) and opens the user's own Save As there. A pilot on Responsa 34 found it left on the tool's per-server temp folder, which the tool had deleted. Measured on Responsa 29, `Sh_private` did not change after the tool's saves. The tool never edits that key; Responsa writes it itself.

## Limits

- Per call: at most 50 results and 60,000 characters of text (at most 10 pages). Extraction is meant to be small and per question.
- Responsa's weekly text-save quota (see above). Search results are not counted.
- Responsa refuses searches with more than 32,000 results.
- One search at a time per server. Each MCP client process gets its own private instance.
- Tested live on Responsa 29.0 (ResponsaCD29C, "29 ragil DISKLESS") on Windows 11. Other versions: see below.

## Responsa versions

- **The server instructions name the version found (IT-934).** The MCP `initialize` reply says which Responsa is installed on this PC (read from `RESPONSA.exe`, nothing is started), or no version when none is found. It used to say "v29" on every PC.

- **Tested live:** Responsa 29 only. On that version every data file ends in `.029`, so the suffix is taken to be the version number. That is an inference, not checked on another version.
- **Other versions are expected to work, and are not refused.** `status` and `doctor` show `version_tested: false` and a note. Pilot users reported Responsa 31 and 34; the Save As handling below was changed for what they saw (IT-827).
- **Report problems with the output of `responsa-mcp.exe doctor`.** Where a window of another version differs from Responsa 29 (a control the tool measured on 29 is missing, the Save As window is not recognized, or Responsa saves elsewhere), the tool returns an error that names the version and the step. It never returns a raw exception or text from another file.
- **Several versions installed:** the tool collects every install it finds (the uninstall registry and `Program Files\Responsa*`) and uses the newest by file version. Its data folder (`Responsa.env`) and workspace file are those of that install. `status` and `doctor` list every install found under `responsa_installs`, with the one used marked `used: true`.
  - `RESPONSA_MCP_EXE` still overrides the choice. If it is set to a path that does not exist, the tool says so instead of falling back to another install.
- **The results-by-database window (IT-892):** Responsa 29 shows the results per database in a dialog titled "N תוצאות", which the tool reads and confirms by the id it measured. A Responsa 33 pilot's search never finished: after the search, his Responsa shows a window titled "רשימת תוצאות לפי מאגרים", with a table, a pie chart and the buttons אישור / הרחבה / צמצום. The results window opens only after אישור, and the tool did not know that window.
  - Its class and control ids were never measured. The tool recognizes it by its title alone, in any window class, as a top-level window or an inner (MDI) window.
  - **אישור:** the tool reads the table if it is a list, and returns its rows as `by_database`. In each row, the first whole number is the count and the first other text is the name. It then presses the one button labelled "אישור" (or "OK"), and the window must close. The reply has `by_database_window`.
  - **No single such button, or the window stays open:** the search stops with an error listing the windows. "הרחבה" and "צמצום" are never pressed.
  - Tested against a scratch window with those parts (`build.ps1 -DialogTest`), not on Responsa 33 itself.
- **Save As after a search with 0 results (Responsa 33, IT-892):** the same pilot's `doctor "שבת חנוכה"` found nothing, because his own selection limited the search to books. Then `open_text` failed: "the Save As window did not open".
  - Not reproduced on Responsa 29: in the same order (books limit, a search with 0 results, then `open_text`), the text saved normally, and no late window appeared.
  - The search without `books` is no longer limited (above).
  - `open_text` now saves only while its own window is active, and ignores late results windows.
  - If Save As still does not open, the error lists the instance's windows, so the next `doctor` output shows what was there instead.
- **Distance order (IT-868):** Responsa 29 and 34 read `[a:b]` as min:max; Responsa 31 (measured by a pilot) as max:min and rejects `[1:3]` with "המרחק המקסימלי קטן מהמרחק המינימלי". On that message `search` swaps the two numbers of every `[a:b]` and runs the query once more, and says so in `ran_as` and `distance_note`. `doctor`'s control search goes through the same retry.
- **A slow search window (IT-944):** Responsa 34 builds its database tree before it shows its search window. A pilot measured 7 to 16 seconds. The tool waited 10 seconds, so `responsa-v0.2.5-pilot` restarted the instance on every search on his PC.
  - The tool now waits up to 60 seconds (`Ui.SearchWindowMs`) for the search window after the Search command, and up to 60 seconds more for its switch to "חיפוש מתקדם". Each wait ends as soon as the window is there, so a version that shows it at once is not slowed.
  - A timeout names the version and the wait: "Responsa 34.0.0.0: the search window did not open after the Search command within 60 s", followed by the instance's windows. The instance is restarted, as for any stuck step.
  - That timeout is not taken for a problem of the database chooser, so it leaves no lasting `scope_warning`.
  - `search` and `doctor` report how long the window took (above), so pilots on other versions show the real number.
  - Thanks to Yosef Michael Yoskovitz, who measured the delay and confirmed a 60-second wait on Responsa 34.
- **A short text reported as "stopped scrolling" (IT-949):** pilots on Responsa 34 (a short mishna, ב"ק ו, ו) and Responsa 31 (רמבם גירושין ט, לח) got the whole text back, but marked `truncated`, with "Responsa's text view stopped scrolling before the end of the text".
  - **Measured on Responsa 29:** a text that fits the window has `nMax` 1 (not 0, as an earlier note here assumed), and no scroll message moves it. The tool read that as a view stuck one line short of its end. The same mishna does this on 29. A text two lines longer than the window has `nMax` 2 and pages normally.
  - **Now:** a page down that does not move, with at most one line to the view's end and the same scroll range, is the end: the text is `complete`. A view that stops more than a line short is still `truncated` (IT-934).
  - **Standard scroll bars:** the end check now also counts `nPage` (the lines shown). Responsa 29 reports `nPage` 0; a version whose bar reports the lines shown would otherwise never reach its end. Whether 31 or 34 does this is not known.
  - `doctor` (with or without `--no-text`) prints `text_scroll:` for the text it opens without saving: `nMin`, `nMax`, `nPage` and `nPos` at the start, after one page down and back. Numbers only, no text, and nothing is counted against the quota. An `open_text` that stops short has the same numbers in `text_view_scroll`.

### The environment Responsa is started with (IT-868)

Responsa needs the `TMP` variable and does not fall back to `TEMP`. MCP clients start servers with a reduced environment; Claude Desktop passes no `TMP`. Measured on Responsa 29: with only that environment a search fails with "שגיאה מס' 15: לא ניתן לפתוח את הקובץ" and "שגיאה מס' 9: בעיית קלט/פלט"; a Responsa 31 pilot got error 15 already at start-up. From cmd everything works, because the full environment is there.

- The tool starts its `RESPONSA.exe` with its own environment, plus every variable of the user's default environment (`CreateEnvironmentBlock`, what a new logon of this user gets) that the client did not pass. If `TMP` is still missing or empty, it is set from `TEMP` or the system temp path.
- A variable the client set is never removed or changed (`PATH`, `RESPONSA_MCP_EXE`, ...). Nothing of the user's own environment or registry is written.
- `status` and `doctor` show `environment`: "complete", or that `TMP` was missing and how many variables were added. Only well-known Windows names are listed; the user's own variables are counted, never named.
- If Responsa still reports error 15, the result carries a `hint` with the `TMP` it got and what to check, and `doctor` ends with `ERROR`.

### The Save As window (IT-827)

The tool gets text out through Responsa's own File → Save, so it must fill Responsa's Save As window. Windows has two kinds:

- **The common item dialog** (folder tree, address bar). Responsa 29 on Windows 11 shows this one, as does Responsa 34 (pilot report).
- **The classic dialog**, which older programs or other settings may show.

The tool recognizes both by their parts: the file-name field (the one visible edit inside a combo box outside the address bar), the type box and the Save button. Then it does the following:

1. It waits until the window has finished putting in its default name.
2. If the type box has a "UNICODE" entry and another type is chosen, it chooses the Unicode one, the way a pick from the list would.
3. It types the tool's path into the file-name field and checks that the field still holds exactly that path a moment later.
4. It presses Save. The save counts only if the file appears at the tool's own path. A file Responsa wrote elsewhere (for example `respsrch` in Responsa's own `TEMP` folder) is never read.
5. If Responsa saved elsewhere, the save is repeated once, with the path put in by `WM_SETTEXT` instead of typed, and to a new file name (IT-871). If that also fails, the error names the version and says what the window did (also printed by `doctor` as `save_dialog`).

Why typing: a pilot user's Responsa 34 saved to its default name `respsrch` even though the tool had put its path in the field. A scratch program on this PC shows the same with the item dialog: after its type changes, the dialog resets the name to its default. It then saves under that internal name, even while the field shows a path put in by `WM_SETTEXT`. A typed path is taken. Measured on Responsa 29: both ways work, and 16 saves in a row went through on the typed first round. Once in a live run, the typed round did not reach the tool's path and the second round saved correctly; IT-871 found the cause (next section).

### Slow saves and the "file exists" prompt (IT-871)

About once per full live test, a save showed Responsa's prompt "קיים כבר קובץ בשם שבחרת … הוסף / שכתב" for the tool's own temp file, and the instance was restarted. Measured on Responsa 29 (`RESPONSA_MCP_SAVE_TRACE`, below): saving results 101-102 can take Responsa more than 6 s before the file even appears. During that time it uses about a full CPU core, while its window still answers messages. The tool used to decide "saved elsewhere" after 6 s without a file and tried again **with the same path**. That second round then deleted the file Responsa was still writing, or found it in use (an internal error), or Responsa found it and asked whether to append or overwrite.

Now:

- Every round of a save gets a file name never used before in that call (`<name>-2.txt`, ...). The tool never deletes a file before a save, and removes all of them after reading.
- "Saved elsewhere" needs Responsa to be idle: its window answers and it has used almost no CPU for a second. Then it needs either 3 s after Responsa's "saved" box with no file, or 15 s with no file and no box. While Responsa is busy, the tool waits, up to 45 s.
- A late "הקובץ נשמר" box from an earlier save is closed, never taken as a refusal.
- If the prompt still appears, "הוסף" (append) is never pressed. The first time, the tool presses "ביטול". Responsa then shows the Save As window again, and the tool saves to a new name, pressing Save once. A second prompt in the same save is answered "שכתב" only if it names that new file, which only this save can have written. Anything else cancels both windows and returns an error. The instance is not restarted and the searches stay.

`RESPONSA_MCP_SAVE_TRACE=<file>` (optional, for measuring) appends every save step to that file: the path, when Save was pressed, the windows Responsa showed, the file's size and times, and Responsa's CPU and I/O while the tool waits.

`build.ps1 -DialogTest` drives this code against a scratch program's Save As windows on a private desktop: both kinds, a type that starts on the non-Unicode entry, a name reset after the window is shown, a program that saves elsewhere, a window that never keeps the path, and (IT-871) Responsa's "file exists" prompt: once, twice, and with a name that is not the tool's. No Responsa is needed.

The same test (IT-892) shows a window like Responsa 33's "רשימת תוצאות לפי מאגרים", in a class that is not a dialog, with a list and the buttons אישור / הרחבה / צמצום. It checks three cases:

- Only אישור is pressed, the window closes, and the list is read in name-first order.
- A window without אישור: nothing is pressed, and the error lists its buttons.
- A window that stays open: אישור is pressed twice, never another button, and then the search stops with an error.
- **Which workspace file is protected:** the tool looks in `DATA\` for `responsaext1.0NN` (three digits, the first `0`; a longer name such as `responsaext1.029_` does not count). It decides once, each time its instance starts:
  - **One such file:** that file is protected, as described above.
  - **None:** the name this version is expected to create (`responsaext1.030` for Responsa 30; `.029` if the version cannot be read) is protected as a file that did not exist before, so a file only the tool's instance creates there is removed.
  - **Several** (for example `.029` and `.030` left by an upgrade): the tool does not guess. It does not start its instance and returns an error naming the files. The user can move the file of a version that is no longer installed out of `DATA\`, with every Responsa closed.
  - **Two servers that found different files** (one started before the file appeared): the second does not start its instance until the first has stopped.
- **Command ids (IT-934).** The save commands (a text's "שמור → הכל" and "שמור → חלון", the results' "שמור → הכל (המסומנים)") and "סמן טווח" are found by their menu text in the private instance's menu bar, read only, while the window to act on is active. The ids measured on Responsa 29 (32836, 32834, 32837, 33438) are the fallback: when no item matches, or items with different ids match. Measured on 29 with `doctor --no-text`: the text path finds the same ids. Every save error names the command id and how it was found.
- **To see what the tool uses:** `responsa-mcp.exe doctor` prints `responsa_version`, `version_tested` and `workspace_file` before it starts anything; `status` shows the same.

## Development

- `src/`: the server.
  - `Program.cs`: entry point (`serve`, `doctor [--no-text]`, `version`)
  - `ToolDefs.cs`: tool definitions and input schemas
  - `Books.cs`: the books scope (IT-789): name matching, the database tree reader
  - `Mcp.cs`: JSON-RPC and argument validation
  - `Tools.cs`: tools and caps
  - `Instance.cs`: install discovery, the workspace file (`WorkspaceFile`, IT-785), lifecycle, orphans
  - `WorkspaceGuard.cs`: workspace protection
  - `Proc.cs`: process identity (handle + creation time)
  - `Ui.cs`: Responsa UI operations and the measured command/control IDs
  - `SaveDialog.cs`: recognizing and filling the Save As window, both kinds (IT-827)
  - `UiThread.cs`: the private desktop and the error types
  - `Native.cs`: Win32
  - `SaveParse.cs`: parsing the saved files; joining the pages of a text (IT-933)
  - `SaveQuota.cs`: Responsa's weekly save counter, read only (IT-933)
  - `Menus.cs`: command ids found by their menu text, the ids measured on 29 as fallback (IT-934)
- `build.ps1 -Test`: builds and runs the offline tests (`test/OfflineTests.cs`, synthetic samples in `test/samples`).
- `build.ps1 -DialogTest`: builds `test/SaveAsHost.cs` (a scratch program with a Save As window, never shipped) and `test/SaveDialogTest.cs`, and drives the Save As code against it on a private desktop. It needs no Responsa, shows nothing on screen and takes about a minute.
- `test/live-mcp.ps1`: end-to-end test through MCP. It needs Responsa. Run it with PowerShell 7 (`pwsh`): the file is UTF-8 without a BOM. IT-892: right after the `דניאל` scope, a search without `books` must find results in every database, with no limit message and no restart, and the `דניאל` `search_id` must still work. IT-933: it reads today's `Report=` entry (read only) before and after every call. Searches and `get_results` must add nothing, each `open_text` must report what the counter shows, and `שוע אוח רסג` saved page by page must equal one "הכל" save. One run adds about 50,000 to the counter on 29.
- Design notes and the measurements behind the IDs are in `docs/responsa-mcp-plan.md`. That file is local and not committed.
