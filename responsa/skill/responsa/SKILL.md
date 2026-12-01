---
name: responsa
description: Search and read the Bar-Ilan Responsa Project (פרויקט השו"ת, שו"ת בר אילן) installed on this PC (any version), through the responsa MCP tools (search, get_results, open_text). Use for finding Torah sources, quotes, halachic discussions in responsa, Talmud, Rambam, Shulchan Aruch, commentaries, and for reading a specific source by reference.
---

# Bar-Ilan Responsa (שו"ת בר אילן) through the `responsa` MCP tools

The tools drive the user's own licensed Responsa program in a private, invisible instance. The user's own Responsa window is never touched. Searches are real Responsa searches: they also appear in Responsa's list of former queries.

## Workflow

1. `search` with an advanced-syntax query. Pass `all_databases: true` unless the question is about specific books; then pass `books` instead (see "Searching only some books").
   - Without `books`, the search covers every database, even when the user limited their own Responsa to some books. The tool selects all databases in its own private instance; the user's own selection is never used or changed. When the user's selection was set aside, the reply has a `scope_note`; tell the user if it matters to them.
   - A `scope_warning` means the tool could not make sure that every database was searched (on this Responsa version, or Responsa still said the search was limited to books). The results may be incomplete: say so, and ask the user to send the output of `responsa-mcp.exe doctor --no-text`.
   - **A leftover limit.** If a search without `books` still has a `scope_warning`, or "החיפוש מוגבל לספרים" in `responsa_messages`, tell the user once that the results may come only from the books chosen in their own Responsa. Do not loop: do not repeat the search, with or without `all_databases`, to get around it. Go on with the results you have, and say they may be incomplete.
2. Look at `total` and `by_database`.
   - `too_many_results: true` (no `total`): Responsa refused the search, more than 32,000 results. This is **not** "no sources": narrow the query.
   - `query_error` (no `total`): Responsa did not run the query; the field is its message, verbatim. This is **not** "no sources": fix the query.
   - `total: 0`: really no results. Broaden the query (prefixes, spellings, abbreviations, synonyms).
3. Read the snippets. Use `get_results` for more (at most 50 per call).
4. To read more of a result than its snippet, call `open_text` with a reference built from its source line (see "References" below). Each call opens one unit: an amud, a chapter, a siman or a teshuva. Open texts sparingly: see "Responsa's weekly save quota" below.
5. **Cite exactly the source line Responsa returned** (`source`). Never invent a reference. Quote the text as returned; do not "fix" it.

Keep extraction small and to the point of the question. Don't page through whole result sets or read whole books.

## Responsa's weekly save quota (`open_text`)

Responsa counts every text the tool saves to read it, per PC, over 7 days. Above its limit Responsa blocks **all** text saving on the PC, the user's own saves in their own Responsa included (its "internal error 430"). The Responsa Project states that the limit protects copyright (license clause 2.4 bars "massive" copying or saving of texts), that it is 200,000 characters per rolling 7 days, and that the block is lifted only by reinstalling Responsa. Searches and `get_results` are not counted.

The tool uses the official 200,000 on every version, except Responsa 34, where 800,000 was measured. When no block entry confirms the figure on this version, `save_quota` has `limit_is_estimate: true`.

**Use it for focused reading, per question:** read the few passages that answer the user's question. Never use `open_text` to copy or collect texts in bulk.

- **Prefer snippets.** Answer from `search` and `get_results` snippets when they are enough. Open a text only when the question needs more of it.
- **Ask for little.** `open_text` saves only the start of the text, page by page, up to `max_chars` (default 5,000, at least 500), at most 10 pages a call. Give a small `max_chars` (2,000–5,000) unless the whole unit is really needed. A short unit that `max_chars` covers is saved whole at once.
- **Long texts.** If `more` says only the first 10 pages were saved, the rest was not saved and cannot be read with a larger `max_chars`. Quote from what you have, or search for the part you need.
- **Read the reply.** `saved` says how it was saved (`window, N pages` or `all`). `truncated: true` with `more` means only the start was saved; ask again with a larger `max_chars` only if needed. `save_quota` shows what this call added and the use of the last 7 days.
- **Near the limit.** A `quota_warning` means the quota is 75% used or more. Tell the user, and open texts only when essential.
- **`quota_stop`.** A reply with `quota_stop` saved some pages, then stopped because the next page could reach the quota (or Responsa refused it). The text is only the start (`truncated`), and its `more` says not to ask again. Use it, tell the user what `quota_stop` says, and do not call `open_text` again with a larger `max_chars`.
- **No text is never a result.** When Responsa refuses a text save it may still write a file with only a line of asterisks and say "הקובץ נשמר". The tool never returns that as a text. With the quota blocked, the error says so (as below); otherwise the error says "Responsa saved no text". Do not retry; tell the user, and ask for the output of `responsa-mcp.exe doctor --no-text`.
- **Stopped or blocked.** If `open_text` refuses because the quota could be reached, or Responsa says error 430, tell the user exactly what the message says: saving is blocked for their own Responsa too. The block is permanent; the message names the official remedy (reinstalling Responsa). Mention no other remedy. Do not retry `open_text`; keep using search snippets. `status` shows the quota (`save_quota`).
- **A view that cannot be paged.** If `open_text` says this Responsa version's text view could not be paged, nothing was saved. Use snippets instead. Only if the user needs that text, call `open_text` again with `save_whole_unit: true`: it saves the whole unit at once and counts all of it. Tell the user.
- **Paging stopped.** If `more` says the text view stopped scrolling before the end, the rest cannot be saved; a larger `max_chars` will not help.
- **Reports without using the quota.** When you ask the user for a report, ask for `responsa-mcp.exe doctor --no-text`. It runs every check except saving a text, so it adds nothing to the quota. Plain `doctor` saves one short text.
- The tool only reads this counter. It never changes or works around it, and neither may you: do not suggest editing `Responsa.ini`.

## Query language (advanced search)

Type the query in logical order, the way it is read. Rows marked **(checked)** were tested live on Responsa 29. The other rows come from Responsa's own help and guide.

| Want | Write | Note |
|---|---|---|
| exact word / phrase | `נר שבת` | words separated by single spaces must be adjacent and in order (single words checked) |
| grammatical prefixes (ו ה ב כ ל מ ש...) | `#שבת` | almost always add it (checked) |
| grammatical suffixes | `שבת#` | both: `#שבת#` |
| any letters before / after | `*בית` / `בית*` | noisy (חבית, ערבית) |
| plene/defective spelling | `!יהושוע` | write the fullest spelling; with prefixes `#!ירושלים` |
| with/without gershayim | `+רמב"ם` | |
| root / lemma | `%קדש` / `$מדרגה` | root ⊇ lemma; write a lemma in כתיב חסר; root (checked) |
| Aramaic equivalent | `^עולה` | |
| alternatives | `(משה/אהרן)` | slash, inside parentheses; operators inside or outside: `#(בית/אפטרופ)*` (checked) |
| multi-word alternative | `({{צער בעלי חיים}}/{{צעב"ח}})` | without `{{}}` you get "מילה יכולה להכיל אותיות עבריות וספרות בלבד" (the error is checked) |
| exclude (one component per query) | `יום -(כיפור/הכיפורים)` | (checked, with `[-5:5]`) |
| distance: 2nd word 1..3 words after 1st | `נר [1:3] שבת` | write **min:max**. Responsa 31 wants max:min; the tool retries swapped by itself (see below) |
| either order | `#בה"מ [-5:5] #שבת` | negative min allows the 2nd word before the 1st (checked) |
| every adjacent pair within N, any order | `5: %קדש #שם` | **number then colon**; `:5 ...` fails (checked) |
| same sentence / paragraph / document | `משפט: $מנהג $שבת #ביהכ"נ` | also `פסקה:` and `מסמך:` (`משפט:` checked) |
| wildcards inside a word | `*` any letters, `?` one letter, `~` one or none | `דנ~אל`, `מ?ה` |
| optional / alternative letter | `אירו(ס/ש)ין`, `ה(ע/@)לר` | `@` = no letter |
| saved search / word family | `{name}` / `<name>` | only if the user has them |

What the units mean, by database (doc): Tanach משפט = verse, פסקה/מסמך = chapter. Rambam: פסקה = halacha, מסמך = chapter. Shulchan Aruch: פסקה = se'if, מסמך = siman. Responsa: פסקה = section, מסמך = siman. In the Bavli, מסמך is a whole chapter.

Tips:
- Text in parentheses or slashes inside the source counts as words. Allow a small distance even for "adjacent" words: `אומר [1:3] עשה`.
- Search abbreviations and synonyms too: `(#ריב"ז/#רבן יוחנן בן זכאי)` won't work (multi-word without `{{}}`); run two searches or use `{{...}}`.
- Hebrew/Aramaic endings (ה/א, ם/ן) have no symbol: use alternatives, e.g. `(מדליקים/מדליקין)`.
- God's name is stored as `יקוק`.
- Responsa echoes queries mirrored (`נר ]1:3[ שבת`); that is display only.
- **Distance order differs between versions.** Responsa 29 and 34 read `[a:b]` as min:max, Responsa 31 as max:min. Write min:max. When Responsa rejects the query with "המרחק המקסימלי קטן מהמרחק המינימלי", the tool swaps the two numbers in every `[a:b]` and searches once more. The result then has `ran_as` (the query as run) and `distance_note`. A negative range swaps the same way (`[-5:5]` runs as `[5:-5]`). Do not swap yourself.

Errors come back in `responsa_messages`, verbatim in Hebrew:
- "שגיאה בהגדרת השאילתה: ..." means the syntax is wrong (the reply has `query_error`). Fix it and search again.
- "נמצאו מעל 32000 תוצאות" means the query is too broad (the reply has `too_many_results`).
- "לא נמצאה כל תוצאה!" means no results (`total: 0`).

## Searching only some books (`books`)

Use `books` when the question names books ("does Daniel mention Edom?", "what does Rashi on Daniel say about…", "in Esther and its commentaries"). Don't read a book chapter by chapter to answer such a question; search it.

```json
{ "query": "#(אדום/עשו)", "books": ["דניאל"] }
```

- Each item is a name from Responsa's own database tree: a category (`תנ"ך`, `מפרשי תנ"ך`), a book (`דניאל`, `משנה ברורה`) or a commentator (`מצודת דוד`). Up to 20 items. Quotation marks and gershayim are optional (`רשי` = `רש"י`).
- A name in several places gives an error that lists them as paths. Repeat the search with a path, parts separated by `/`. Any ancestors are enough to tell them apart, e.g. `רש"י ומפרשיו / רש"י`.
- A commentary on one book is commentator, then book: `רש"י ומפרשיו / רש"י / דניאל`, `מפרשי תנ"ך / מצודת דוד`. A bare book name is never looked up under a commentator.
- A name that is a book and also a part of other books (e.g. `בראשית`, `תנ"ך`) is taken at its highest place in the tree, and `books_note` names the other places.
- A name that matches nothing gives an error with close names, if any. Nothing is searched after any name error.
- The reply's `scope` lists exactly what was searched, read back from Responsa. Quote it when you say where you looked.
- `books` cannot be combined with `all_databases: true`.
- The first search with `books` can take up to half a minute longer (the tool reads Responsa's tree once). Give it `timeout_sec` as usual; the tree reading has its own time limit.
- The next search **without** `books` covers every database again. The tool selects them all first, in its own instance, in about a second. The instance is not restarted, and earlier `search_id`s stay.

## References for `open_text`

Write references the way Responsa's "כתיבת מקורות" accepts them:
- no commas, and no ע"א / ע"ב
- quotation marks optional

| Source | Write |
|---|---|
| Bavli | `בבלי ברכות כז ב` (also `גמ שבת כ ב`; amud ב: `בבלי שבת לג:`) |
| Rashi / Tosafot | `רשי ברכות ב א`, `תוס במ ה ב` |
| Mishnah | `משנה ברכות א א` |
| Rambam | `רמבם תפילה ד א`, `רמבם מאכלות` |
| Shulchan Aruch | `שוע אוח רסג`, `שוע יוד כ א` |
| Mishnah Berurah | `מב תרמב` |
| Responsa | `יביע א אוח לד`, `אגמ יוד א ג`, `נובי קמא אוח לב` |

Rules:
- Never write `פ"א` for chapter 1: it is read as 81. Write `א` or `פרק א`.
- Ambiguous references open Responsa's first choice. The result then has a `note`, `opened` (the item opened) and `candidates` (Responsa's list, first 20). `source` says what was actually opened; it is never empty (`source_from` says when it was taken from the list or the text's title line). Make the reference more specific (`בבלי`, `מסכת`, `דף`), or use one of `candidates`, if it is not what you wanted.
- Shulchan Aruch text includes the commentary reference letters, e.g. `(א') א (א)`. These are not part of the text.
- Text markers:
  - `=...=` explains an abbreviation.
  - `/.../` is a note from the Responsa Project.
  - `%...%` stands for the original's square brackets.

## When something fails

- **"Responsa was not found":** the user must have Responsa installed. Setting `RESPONSA_MCP_EXE` to the full path of `RESPONSA.exe` overrides the search for it.
- **"did not save to the tool's path"**, **"the Save As window ... was not recognized"** or **"... did not keep the tool's file name"**: this Responsa version's Save As window behaved in a way the tool does not handle. Nothing was read, so no wrong text was returned. Do not retry more than once. Ask the user to run `responsa-mcp.exe doctor --no-text` and send its output (its `save_dialog` line says what the Save As window did, and `save_commands` how each save command was found in this version's menus).
- **An error naming a control "measured on Responsa 29":** a window of this version differs from Responsa 29. Do not retry; ask the user to report it with the output of `responsa-mcp.exe doctor --no-text`.
- **A start-up message about the disk:** the Responsa Disk-on-Key must be connected.
- **"שגיאה מס' 15: לא ניתן לפתוח את הקובץ" (error 15), with a `hint`:** Responsa could not open a file. Seen when Responsa had no `TMP` variable (Claude Desktop does not pass it); the tool now completes the environment itself (`environment` in `status`). Do not retry more than once. Tell the user the `hint`: check the temp folder it names and the Responsa disk, and send the output of `responsa-mcp.exe doctor`.
- **"the search did not finish"** or **"the Save As window did not open"**, ending with "Windows of the private instance: …": the tool met a window of this Responsa version that it does not know. The list names each window's title, type and buttons. Do not retry more than once. Ask the user to run `responsa-mcp.exe doctor` and send its output: its `windows:` line shows the same list.
- **"the search window did not open ... within 60 s"** or **"did not switch to 'חיפוש מתקדם' within 60 s":** this Responsa did not show its search window within a minute (Responsa 34 takes 7 to 16 seconds; the tool waits up to 60). The instance was restarted. Retry once; if it fails again, ask the user to run `responsa-mcp.exe doctor --no-text` and send its output (its `search_window:` line shows how long the window took).
- **"weekly text-save quota" / error 430:** see "Responsa's weekly save quota" above. Do not retry; tell the user what the message says.
- **"unknown search_id":** only the last 3 searches are kept, and none survive a restart. Search again.
- `close_windows` cleans up the private instance if things look stuck.
- **Automatic restart.** If an operation gets stuck (a search that does not finish within `timeout_sec`, a window that does not open), or Responsa shows an internal error or an unknown window, the tool restarts its private instance at once. The error message then ends with "The private Responsa instance was restarted; try again."
  - Earlier `search_id`s are gone after a restart: search again.
  - Give slow searches a larger `timeout_sec` rather than retrying with a small one.
- **"several workspace files":** Responsa's data folder holds workspace files of more than one version (for example `responsaext1.029` and `responsaext1.030`), and the tool does not start rather than guess. Do not retry. Tell the user the file names from the error; they can move the one of a version that is no longer installed out of the `DATA` folder, with every Responsa closed.

## Responsa versions

- With several Responsa versions installed, the tool uses the newest. `status` lists every install found under `responsa_installs`; the one used has `used: true`.
- The tools were tested live on Responsa 29. Other versions are expected to work and are not refused; `status` shows `responsa_version` and `version_tested`. When `version_tested` is false, the query syntax and references above are expected to work, but say so if something behaves unlike this skill.
- Responsa 33 shows a window "רשימת תוצאות לפי מאגרים" after each search. The tool confirms it by its "אישור" button, and the reply then has `by_database_window`. This was built from a pilot's screenshots, not tested on Responsa 33 itself.
- `status` also shows `workspace_file`: the workspace autosave the tool protects. The user can run `responsa-mcp.exe doctor` to see the same before anything starts.
