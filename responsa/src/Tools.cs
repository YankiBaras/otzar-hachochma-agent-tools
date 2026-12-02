// IT-780: the MCP tools. Small, per-question extraction only (hard caps below).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ResponsaMcp
{
    /// <summary>
    /// IT-868: the order of a distance range differs between Responsa versions. Measured: Responsa 29 (here) and 34 (a
    /// pilot's doctor) take [min:max] and reject [3:1]; Responsa 31 (a pilot) rejects [1:3] with "המרחק המקסימלי קטן
    /// מהמרחק המינימלי" and takes [3:1]. So 31 reads the first number as the maximum. Swapping both numbers of every
    /// [a:b] gives the same range in that version's order, also with a negative part: [-5:5] (from 5 before to 5 after)
    /// becomes [5:-5], i.e. max 5, min -5 on 31. A range of one number ([3]) or with equal numbers is left as it is.
    /// </summary>
    internal static class Distance
    {
        public const string OrderError = "המרחק המקסימלי קטן מהמרחק המינימלי";
        static readonly System.Text.RegularExpressions.Regex Range = new System.Text.RegularExpressions.Regex(@"\[\s*(-?\d+)\s*:\s*(-?\d+)\s*\]");

        public static bool IsOrderError(IEnumerable<string> messages)
        {
            return messages != null && messages.Any(m => m != null && m.Replace("  ", " ").Contains(OrderError));
        }

        /// <summary>Every [a:b] as [b:a]; the rest of the query unchanged.</summary>
        public static string Swap(string query)
        {
            return Range.Replace(query, m => "[" + m.Groups[2].Value + ":" + m.Groups[1].Value + "]");
        }

        public static string Note(string ranAs, List<string> first, bool worked)
        {
            string said = first != null && first.Count > 0 ? " (Responsa: " + first[0] + ")" : "";
            return worked
                ? "this Responsa version wants the other order in [a:b]" + said + ": Responsa 31 reads [max:min], 29 and 34 [min:max]. "
                  + "The numbers of every [a:b] were swapped, and the search ran as: " + ranAs
                : "Responsa rejected the distance range in both orders" + said + "; check the numbers in [a:b] (ran last as: " + ranAs + ")";
        }
    }

    internal sealed class Tools
    {
        public const int MaxResultsPerCall = 50;
        public const int MaxTextChars = 60000;
        const int KeepSearchWindows = 3;

        readonly UiThread ui;
        readonly Instance inst;
        readonly string tmpDir;
        readonly List<SearchState> searches = new List<SearchState>();
        int nextSearchId = 1;
        bool restartNeeded;
        // IT-892: the instance's database selection is known to be every database (the tool selected them all). False on
        // a new instance (it read the user's own saved selection) and after a search with books.
        bool allSelected;
        bool toolBooks;                                           // the selection that is not "all" is the tool's own books scope
        string chooserProblem;                                    // IT-892: selecting every database failed on this server (never tried again)
        string chooserProblemShort;                               // IT-945: the same without the chooser trace, for later warnings
        bool warnedAtOk;                                          // IT-952: this instance's chooser warned at OK and still applied (Ui.ChooserTrace.WarnedAtOk)
        readonly BookIndexCache bookIndex = new BookIndexCache(); // IT-789: names of the database tree, read once

        sealed class SearchState { public int Id; public string Query; public int Total; public IntPtr Window; }

        public Tools(UiThread ui, Instance inst, string tmpDir)
        {
            this.ui = ui; this.inst = inst; this.tmpDir = tmpDir;
        }

        // ------------------------------------------------------------------ common wrapper (review 1, findings 4 and 5)
        /// <summary>
        /// Runs one tool operation on a ready instance. A stuck operation (timeout, a window that did not open) or an
        /// internal Responsa error restarts the instance at once, so nothing late from that operation (a search still
        /// running, a broken dialog) can leak into the next call. After any other failure the instance is checked for an
        /// internal-error box too.
        /// </summary>
        T Op<T>(Func<T> f)
        {
            Ready();
            try
            {
                T r = f();
                CheckHealth();
                return r;
            }
            catch (StuckError e)
            {
                Restart();
                throw new ToolError(e.Message + ". The private Responsa instance was restarted; try again.");
            }
            catch (ToolError)
            {
                CheckHealth();
                throw;
            }
        }
        void Ready()
        {
            if (restartNeeded) Restart();
            if (restartNeeded) throw new ToolError("the previous private Responsa has not exited yet; try again in a moment");
            if (!inst.Alive) { searches.Clear(); allSelected = false; toolBooks = false; warnedAtOk = false; }
            inst.EnsureRunning();
        }
        void Restart()
        {
            searches.Clear();
            allSelected = false; toolBooks = false; warnedAtOk = false;
            restartNeeded = !inst.Stop();
        }
        void CheckHealth()
        {
            try
            {
                if (!inst.Alive) return;
                int pid = (int)inst.Pid;
                if (ui.Run(delegate () { return Ui.FatalDialog((uint)pid); }, 10000) != null) restartNeeded = true;
            }
            catch { restartNeeded = true; }
        }

        // ------------------------------------------------------------------ temp files (review 1, finding 6)
        string TempFile()
        {
            Directory.CreateDirectory(tmpDir);
            return Path.Combine(tmpDir, Guid.NewGuid().ToString("N") + ".txt");
        }
        static void Delete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
        /// <summary>IT-871: removes the temp file of a save and the fresh names it may have used (Ui.SavePaths).</summary>
        static void DeleteSaves(string path) { foreach (var p in Ui.SavePaths(path)) Delete(p); }

        // ------------------------------------------------------------------ status
        public object Status()
        {
            return Op(delegate ()
            {
                var r = new Dictionary<string, object>();
                r["responsa_exe"] = inst.Install.Exe;
                foreach (var kv in VersionReport(inst.Install, inst.Workspace)) r[kv.Key] = kv.Value;
                r["data_folder"] = inst.Install.DataDir;
                r["responsa_installs"] = inst.Install.Report();   // IT-827: every install found, the one used marked
                r["instance_pid"] = (long)inst.Pid;
                r["private_desktop"] = ui.DesktopName;
                r["environment"] = ResponsaEnv.Get().Report();   // IT-868
                r["editor_responsa_running"] = inst.EditorInstances();
                r["save_quota"] = Quota().Report();   // IT-933: read only
                r["open_searches"] = searches.Select(s => (object)new Dictionary<string, object> { { "search_id", s.Id }, { "query", s.Query }, { "total", s.Total } }).ToList();
                r["startup"] = inst.StartupLog.ToList();
                // IT-934: the count and the folder only (a pilot had 35 paths in every status); doctor lists them
                foreach (var kv in KeptSummary(inst.KeptBackups(), inst.KeptFolder)) r[kv.Key] = kv.Value;
                return (object)r;
            });
        }

        /// <summary>
        /// IT-934: kept workspace copies in `status`: how many and where, never every path (a pilot had 35, which cost the
        /// agent's context on every call). They are the user's workspace history and are never deleted by the tool
        /// (WorkspaceGuard); `responsa-mcp.exe doctor` lists each path.
        /// </summary>
        public static Dictionary<string, object> KeptSummary(IList<string> kept, string folder)
        {
            var r = new Dictionary<string, object>();
            if (kept == null || kept.Count == 0) return r;
            r["kept_workspace_backups"] = kept.Count;
            r["kept_workspace_backups_folder"] = folder;
            return r;
        }

        /// <summary>IT-934: the kept copies' paths, for `doctor`.</summary>
        public List<string> KeptBackups() { return inst.KeptBackups(); }

        /// <summary>
        /// IT-785: the Responsa version and the workspace file, without starting the instance (used by `doctor`, so it is
        /// shown even when the instance cannot start).
        /// </summary>
        public static Dictionary<string, object> Installation()
        {
            var ins = Install.Find();
            var r = new Dictionary<string, object>();
            r["responsa_exe"] = ins.Exe;
            foreach (var kv in VersionReport(ins, WorkspaceFile.Find(ins.DataDir, ins.Major))) r[kv.Key] = kv.Value;
            r["data_folder"] = ins.DataDir;
            r["responsa_installs"] = ins.Report();   // IT-827
            r["environment"] = ResponsaEnv.Get().Report();   // IT-868: what RESPONSA.exe will be started with
            r["save_quota"] = SaveQuota.Read(ins.DataDir, ins.Major).Report();   // IT-933: read only, before the instance starts
            return r;
        }

        /// <summary>IT-785: version, whether it was tested, and the workspace file (found, none or several).</summary>
        public static Dictionary<string, object> VersionReport(Install ins, WorkspaceFile ws)
        {
            var r = new Dictionary<string, object>();
            r["responsa_version"] = ins.Version;
            bool tested = ins.Major == WorkspaceFile.TestedMajor;
            r["version_tested"] = tested;
            if (!tested)
                r["version_note"] = "responsa-mcp was tested live on Responsa " + WorkspaceFile.TestedMajor + " only. Other versions are expected to work; if something fails, report it with the output of responsa-mcp.exe doctor.";
            if (ws == null) return r;
            if (ws.State == "found") r["workspace_file"] = ws.Path;
            else if (ws.State == "none") r["workspace_file"] = "none yet (protected as a new file: " + ws.Path + ")";
            else
            {
                r["workspace_file"] = "several";
                r["workspace_files"] = ws.Matches.Cast<object>().ToList();
            }
            return r;
        }

        // ------------------------------------------------------------------ search
        /// <summary>IT-789: books and all_databases: true contradict each other.</summary>
        public static void CheckScope(int allDatabases, IList<string> books)
        {
            if (books == null) return;
            if (allDatabases == 1) throw new ToolError("books and all_databases: true cannot be used together; leave all_databases out (or false) to search only the named books");
            if (books.Count == 0) throw new ToolError("books: give at least one book name, or leave books out");
            if (books.Count > BookMatch.MaxBooks) throw new ToolError("books: at most " + BookMatch.MaxBooks + " names per search");
        }

        /// <summary>
        /// IT-892: a search without books runs on every database, whatever the instance's selection was: the user's own
        /// (a new instance reads the selection saved in Responsa's data folder: a pilot who chose books in his Responsa got
        /// agent searches limited to them), or the books of the tool's previous search (IT-789: in the instance's memory;
        /// "חיפוש בכל המאגרים" does not lift either). So every database is selected first in the instance's chooser
        /// (Ui.SelectAllDatabases), unless the tool already did so on this instance. Never saved (see there).
        /// </summary>
        public static bool NeedsAllDatabases(bool allSelected, IList<string> books)
        {
            return books == null && !allSelected;
        }

        /// <summary>IT-892: what the result says when the instance's selection had to be widened (null: nothing to say).</summary>
        public static string ScopeNote(int widened, bool fromToolBooks)
        {
            if (widened <= 0 || fromToolBooks) return null;
            return "Your own Responsa limits searches to the books you chose there. This search ran on all databases in the tool's private Responsa; your own selection was not used and was not changed.";
        }

        /// <summary>
        /// IT-892: what a search without books says when every database could not be selected on this version.
        /// IT-945: it says first, plainly, that the results may be limited to the user's own books (a pilot's agent got 2
        /// results instead of 2,110 and could not tell why), and that the total may be far too small.
        /// IT-945 (review round 1): what it says about "חיפוש בכל המאגרים" follows the value the search really passed to
        /// Ui.Search (`box`: 1 ticked, 0 unticked, -1 left as it was) and how Ui.SetAllDatabases found the box
        /// (`boxLine`, Ui.LastAllDatabasesBox of that search: "was already ...", or null), so it is built after the search.
        /// </summary>
        public static string ChooserWarning(string problem, int box, string boxLine)
        {
            return "Results may be limited to the books selected in your own Responsa, so the total may be far smaller than on all databases. "
                + "The tool could not select every database in its private Responsa on this version (" + problem + "); " + BoxPhrase(box, boxLine) + ". "
                + "To search everything, choose all databases in your own Responsa ('ניהול המאגרים') and confirm, then restart the tool. "
                + "Please report this with the output of responsa-mcp.exe doctor --no-text.";
        }

        /// <summary>IT-945 (review round 1): the part of ChooserWarning about "חיפוש בכל המאגרים", from the value used.</summary>
        public static string BoxPhrase(int box, string boxLine)
        {
            bool already = boxLine != null && boxLine.Contains("was already");
            if (box == 1)
                return (already ? "'חיפוש בכל המאגרים' was already ticked" : "it ticked 'חיפוש בכל המאגרים' instead")
                    + ", which on some versions does not lift a book selection";
            if (box == 0)
                return (already ? "'חיפוש בכל המאגרים' was already unticked and was left so" : "it unticked 'חיפוש בכל המאגרים'")
                    + ", as asked (all_databases: false), so nothing lifted a book selection";
            return "'חיפוש בכל המאגרים' was left as it was";
        }

        /// <summary>IT-945: every database was selected, and Responsa still said the search was limited to books.</summary>
        public const string LimitedWarning = "Results may be limited to the books selected in your own Responsa: Responsa said this search was limited to books although the tool selected every database, so the total may be far too small. "
            + "Please report this with the output of responsa-mcp.exe doctor --no-text.";

        /// <summary>
        /// IT-945: the state for "חיפוש בכל המאגרים": as the agent asked, except that a search without books, after the
        /// chooser failed, ticks it when the agent did not say (-1). Books: as given (Search sets 0 for books).
        /// </summary>
        public static int AllDatabasesFor(int asked, IList<string> books, bool chooserFailed)
        {
            if (books == null && chooserFailed && asked < 0) return 1;
            return asked;
        }

        /// <summary>IT-945: a books search when the chooser failed on a version other than the tested one.</summary>
        public static string BooksChooserError(string problem)
        {
            return "Searching only some books (books) does not work yet on " + Ui.Version + ": the tool could not set the book selection in its private Responsa ("
                + problem + "). Nothing was searched; the private Responsa instance was restarted. Search without books instead, and please report this with the output of responsa-mcp.exe doctor --no-text.";
        }

        /// <summary>IT-945: the instance is the version responsa-mcp was tested on (its chooser was measured there).</summary>
        bool Tested() { return inst.Install != null && inst.Install.Major == WorkspaceFile.TestedMajor; }

        /// <summary>IT-892: Responsa still said the search was limited to books ("החיפוש מוגבל לספרים").</summary>
        public static bool SaysLimited(IEnumerable<string> messages)
        {
            return messages != null && messages.Any(m => m != null && m.Contains("מוגבל לספרים"));
        }

        /// <summary>
        /// IT-934 (finding 6): why a search that opened no results window found nothing. "too_many_results" (Responsa's
        /// "נמצאו מעל 32000 תוצאות"), Responsa's first message when it did not run the query (a syntax error such as
        /// "שגיאה בהגדרת השאילתה" or a distance error), or null for a real "no results" ("לא נמצאה כל תוצאה") or no message.
        /// </summary>
        public static string Refusal(IList<string> messages)
        {
            if (messages == null || messages.Count == 0) return null;
            var tooMany = new System.Text.RegularExpressions.Regex(@"מעל\s*32[,.]?000");
            if (messages.Any(m => m != null && tooMany.IsMatch(m))) return "too_many_results";
            if (messages.Any(m => m != null && m.Contains("לא נמצאה כל תוצאה"))) return null;
            var first = messages.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
            return first == null ? null : first.Trim();
        }

        /// <summary>
        /// IT-944: the seconds the search window took to open in this instance, once (the first search reply that sees
        /// the measurement marks it reported); -1 when it was not measured in this instance or was already reported.
        /// </summary>
        internal static double FirstSearchWindowSeconds(Ui.SearchWindowTiming t, uint pid)
        {
            if (t == null || t.Pid != pid || t.Reported || t.Seconds < 0) return -1;
            t.Reported = true;
            return t.Seconds;
        }

        public object Search(string query, int allDatabases, List<string> books, int limit, int timeoutSec)
        {
            CheckScope(allDatabases, books);
            return Op(delegate ()
            {
                int pid = (int)inst.Pid;
                BookSelection scope = null;
                string scopeNote = null, restarted = null;
                if (books != null)
                {
                    try
                    {
                        scope = ui.Run(delegate () { return Ui.SelectBooks((uint)pid, books, bookIndex, delegate { allSelected = false; toolBooks = true; }); }, 240000 + Ui.OpenAdvancedMs);   // IT-944
                    }
                    catch (Ui.ChooserError e)
                    {
                        // IT-945: on the tested version a chooser failure is a passing fault (Op restarts, "try again");
                        // on another version it is said plainly that book-limited search does not work there yet
                        if (Tested()) throw;
                        Restart();
                        throw new ToolError(BooksChooserError(e.Message));
                    }
                    allDatabases = 0;
                }
                else if (NeedsAllDatabases(allSelected, books) && chooserProblem == null)
                {
                    try
                    {
                        int widened = ui.Run(delegate () { return Ui.SelectAllDatabases((uint)pid); }, 120000 + Ui.OpenAdvancedMs);   // IT-944
                        scopeNote = ScopeNote(widened, toolBooks);
                        allSelected = true; toolBooks = false;
                        warnedAtOk = Ui.LastChooser != null && Ui.LastChooser.WarnedAtOk;   // IT-952
                    }
                    catch (StuckError e)
                    {
                        // IT-944: the search window itself did not open: not the chooser's fault, so no lasting scope
                        // warning; Op restarts the instance as for any stuck step.
                        if (e is Ui.SearchWindowError) throw;
                        // The chooser was measured on Responsa 29 only. On a version where it differs, searches still run
                        // (as before IT-892), on a fresh instance, with a warning; the chooser is not tried again by this
                        // server, so one difference never turns every search into an error.
                        chooserProblem = e.Message;
                        var ce = e as Ui.ChooserError;   // IT-945: later warnings give the problem and the step only
                        chooserProblemShort = (ce != null ? ce.Problem : e.Message) + (Ui.LastChooser != null ? " (" + Ui.LastChooser.Step + ")" : "");
                        restarted = " The private Responsa instance was restarted once for this; earlier search_ids are gone.";
                        Restart();
                        Ready();
                        pid = (int)inst.Pid;
                    }
                }
                // IT-945: without the chooser, "חיפוש בכל המאגרים" (now a real click) is the only way left to lift the
                // user's own selection; it is ticked unless the agent asked for it unticked
                // IT-952: also after the warning at OK that was answered (31 and 33): the selection was applied by the
                // evidence, and the box is ticked as well, unless the agent asked otherwise (on those versions the box
                // lifted a pilot's own book selection: 219 and 2,068 results on a restarted instance)
                int all = AllDatabasesFor(allDatabases, books, chooserProblem != null || warnedAtOk);
                Func<string, Ui.SearchOutcome> run = q => ui.Run(delegate () { return Ui.Search((uint)pid, q, all, timeoutSec); }, (timeoutSec + 30) * 1000 + Ui.OpenAdvancedMs);   // IT-944: timeoutSec starts after the search window is open
                Ui.LastAllDatabasesBox = null;   // IT-945 (review round 1): the line of this search only, for the warning below
                var outcome = run(query);
                // IT-945 (review round 1): built after the search, from the box value it used and how the box was found
                string scopeWarning = books == null && chooserProblem != null
                    ? ChooserWarning(restarted != null ? chooserProblem : chooserProblemShort, all, Ui.LastAllDatabasesBox) + restarted : null;
                // IT-868: Responsa 31 reads [a:b] as [max:min], 29 and 34 as [min:max]. Rejected for that: once more, swapped.
                string ranAs = null; List<string> firstMessages = null;
                if (outcome.Window == IntPtr.Zero && Distance.IsOrderError(outcome.Messages))
                {
                    string swapped = Distance.Swap(query);
                    if (swapped != query) { firstMessages = outcome.Messages; ranAs = swapped; outcome = run(swapped); }
                }
                var r = new Dictionary<string, object>();
                r["query"] = query;
                if (ranAs != null)
                {
                    r["ran_as"] = ranAs;
                    r["distance_note"] = Distance.Note(ranAs, firstMessages, outcome.Window != IntPtr.Zero || !Distance.IsOrderError(outcome.Messages));
                }
                if (scope != null)
                {
                    r["scope"] = scope.Nodes.Select(b => (object)b.Display).ToList();
                    if (scope.Notes.Count > 0) r["books_note"] = scope.Notes;
                }
                if (scopeNote != null) r["scope_note"] = scopeNote;
                // IT-892: every database was selected, and Responsa still said the search was limited: never silent
                if (scopeWarning != null) r["scope_warning"] = scopeWarning;
                else if (books == null && SaysLimited(outcome.Messages))
                    r["scope_warning"] = LimitedWarning;
                if (r.ContainsKey("scope_warning") && SaysLimited(outcome.Messages)) r["limited_to_your_books"] = true;   // IT-945: Responsa said so itself
                if (outcome.ByDatabaseWindow) r["by_database_window"] = "confirmed Responsa's results-by-database window (אישור)";
                r["seconds"] = outcome.Seconds;
                // IT-944: on the first search of an instance, how long Responsa took to show its search window
                double windowSeconds = FirstSearchWindowSeconds(Ui.LastSearchWindow, (uint)pid);
                if (windowSeconds >= 0) r["search_window_seconds"] = windowSeconds;
                if (outcome.Messages.Count > 0) r["responsa_messages"] = outcome.Messages;
                foreach (var m in outcome.Messages)
                {
                    string hint = ResponsaEnv.Hint(m);   // IT-868: error 15
                    if (hint != null) { r["hint"] = hint; break; }
                }
                if (outcome.Breakdown.Count > 0)
                    r["by_database"] = outcome.Breakdown.OrderByDescending(kv => kv.Value).Select(kv => (object)new Dictionary<string, object> { { "database", kv.Key }, { "results", kv.Value } }).ToList();
                if (outcome.Window == IntPtr.Zero)
                {
                    // IT-934 (finding 6): "too many results" and a query error are not "no results"
                    string refused = r.ContainsKey("hint") ? null : Refusal(outcome.Messages);
                    if (refused == "too_many_results")
                    {
                        r["too_many_results"] = true;
                        r["note"] = "Responsa refused the search: more than 32,000 results. This is not 'no results'; narrow the query.";
                    }
                    else if (refused != null)
                    {
                        r["query_error"] = refused;
                        r["note"] = "Responsa did not run the query (see query_error). This is not 'no results'; fix the query.";
                    }
                    else r["total"] = 0;
                    return (object)r;
                }

                var st = new SearchState { Id = nextSearchId++, Query = ranAs ?? query, Total = outcome.Total, Window = outcome.Window };
                searches.Add(st);
                TrimSearchWindows();
                r["search_id"] = st.Id;
                r["total"] = st.Total;
                int n = Math.Min(limit, st.Total);
                if (n > 0) r["results"] = Page(st, 1, n);
                if (st.Total > n) r["more"] = string.Format("results {0}-{1} of {2}; use get_results with search_id {3} for more", 1, n, st.Total, st.Id);
                return (object)r;
            });
        }

        void TrimSearchWindows()
        {
            while (searches.Count > KeepSearchWindows)
            {
                var old = searches[0]; searches.RemoveAt(0);
                int pid = (int)inst.Pid;
                ui.Run(delegate () { Ui.CloseWindow((uint)pid, old.Window); return 0; }, 15000);   // no-op unless still ours
            }
        }

        List<object> Page(SearchState st, int from, int count)
        {
            int to = Math.Min(st.Total, from + count - 1);
            string path = TempFile();
            int pid = (int)inst.Pid;
            List<ResultItem> items;
            try
            {
                // IT-871: the save may end at a fresh name beside `path` (Ui.SaveVia); every one of them is removed.
                string saved = ui.Run(delegate () { return Ui.SaveResultRange((uint)pid, st.Window, st.Total, from, to, path); }, 150000);
                string q;
                items = SaveParse.ParseResults(SaveParse.ReadSaved(saved), out q);
            }
            catch (WindowGone) { searches.Remove(st); throw; }
            catch (Responsa430Error e)
            {
                // IT-933: results saves are not counted, but a version may still refuse them while text saving is blocked.
                // IT-934 (finding 8): only Responsa's own dialog text marks 430, never the tool's own messages.
                throw new QuotaError(Quota().Explain430(e.DialogText));
            }
            finally { DeleteSaves(path); }
            // IT-793: the save carries each result's real number. Anything but exactly from..to (marks of an earlier
            // save left over, a missing result) is never returned; the instance is restarted, which drops every mark.
            string wrong = SaveParse.CheckRange(items, from, to);
            if (wrong != null) throw new StuckError("Responsa saved other results than asked (" + wrong + "); nothing was returned, and earlier search_ids are gone");
            return items.Select(it => (object)new Dictionary<string, object> { { "n", it.Number }, { "source", it.Source }, { "snippet", it.Snippet } }).ToList();
        }

        public object GetResults(int searchId, int from, int count)
        {
            return Op(delegate ()
            {
                var st = searches.FirstOrDefault(s => s.Id == searchId);
                if (st == null) throw new ToolError("unknown search_id " + searchId + " (only the last " + KeepSearchWindows + " searches are kept, and none survive a restart); run search again");
                if (from > st.Total) throw new ToolError("this search has only " + st.Total + " results");
                var r = new Dictionary<string, object>();
                r["search_id"] = st.Id; r["query"] = st.Query; r["total"] = st.Total;
                r["results"] = Page(st, from, count);
                return (object)r;
            });
        }

        // ------------------------------------------------------------------ open text
        // IT-933: a text is saved page by page ("חלון"), at most this many pages per call (each save takes seconds)
        public const int MaxTextPages = 10;
        public const int DefaultTextChars = 5000;
        // IT-933: lines a page of the maximized text window, measured by a page down on this server's instance; used
        // when a text is too short to measure it on (the window keeps its size)
        int pageLines = -1;

        /// <summary>IT-933: the quota as it is now, read only (Responsa.ini of the install in use).</summary>
        SaveQuota Quota() { var ins = inst.Install ?? Install.Find(); return SaveQuota.Read(ins.DataDir, ins.Major); }   // IT-937 (item 15): the limit of this version

        /// <summary>
        /// IT-933: Responsa counts every text save against a weekly quota (SaveQuota), and the whole text ("הכל") of a
        /// long source counts many times what an agent usually needs. So the text window is maximized and saved one page
        /// at a time ("חלון"), paging down between saves, until max_chars is reached, the text ends, or MaxTextPages pages
        /// were saved (then truncated; the rest is never saved). One "הכל" save is used only when decided before any save:
        /// a short text that max_chars covers (SaveParse.AllAtOnce), or a view that cannot be paged. After a page has
        /// been saved, never "הכל" of the same text (review round 1: that counts the page and the whole source).
        /// Before every save the counter is read: a save that could reach the limit is not made. What each save added is
        /// measured (counter before and after), never assumed.
        /// </summary>
        public object OpenText(string reference, int maxChars, int timeoutSec) { return OpenText(reference, maxChars, timeoutSec, false); }

        /// <summary>IT-934 (finding 7): what open_text says when this version's text view cannot be paged.</summary>
        public const string NotPagedError = "this Responsa version's text view could not be paged, so the tool cannot save only the start of the text. "
            + "Nothing was saved. Saving the whole unit at once counts all of it against Responsa's weekly text-save quota, and its size is not known beforehand. "
            + "Prefer search snippets and get_results. Only if the user needs this text, call open_text again with save_whole_unit: true. "
            + "Please report this with the output of responsa-mcp.exe doctor --no-text.";

        public object OpenText(string reference, int maxChars, int timeoutSec, bool wholeUnit)
        {
            return Op(delegate ()
            {
                var q0 = Quota();
                string stop = q0.CheckSave(SaveQuota.FirstPageEstimate);
                if (stop != null) throw new QuotaError(stop);

                int pid = (int)inst.Pid;
                var t = ui.Run(delegate () { return Ui.OpenReference((uint)pid, reference, timeoutSec); }, (timeoutSec + 30) * 1000);
                var paths = new List<string>();
                var pages = new List<string>();
                string text = null, title = null, firstHeader = null, lastHeader = null, how, stopped = null;
                bool complete = false, capped = false, pagingStopped = false; long estimatedTotal = -1; long added = 0; bool addedKnown = q0.Known;
                long lastDelta = -1; int chars1 = 0; string scrollStop = null;
                SaveQuota qNow = q0;
                // one save of `command` (window or all), guarded by the counter and measured by it
                Func<int, long, string> save = (command, estimate) =>
                {
                    var before = Quota();
                    string why = before.CheckSave(estimate);
                    if (why != null) throw new QuotaError(why);
                    string path = TempFile(); paths.Add(path);
                    string saved;
                    // IT-937 (finding 12): the counter read again before a second round of the same save (Ui.SaveVia)
                    Func<string> again = () => Quota().CheckSave(estimate);
                    try
                    {
                        saved = ui.Run(delegate ()
                        {
                            return command == Ids.TextSaveAll ? Ui.SaveText((uint)pid, t.Window, path, again) : Ui.SaveTextWindow((uint)pid, t.Window, path, again);
                        }, 150000);
                    }
                    catch (Responsa430Error e) { throw new QuotaError(Quota().Explain430(e.DialogText)); }   // IT-934 (finding 8)
                    catch (QuotaError)
                    {
                        // IT-937 (finding 12): no second round; what the first one may have counted is still reported
                        qNow = Quota();
                        long d = before.Known && qNow.Known && qNow.Today == before.Today ? qNow.Used - before.Used : -1;
                        if (d < 0) addedKnown = false; else added += d;
                        throw;
                    }
                    string content = SaveParse.ReadSaved(saved);
                    qNow = Quota();
                    long delta = before.Known && qNow.Known && qNow.Today == before.Today ? qNow.Used - before.Used : -1;
                    if (delta < 0) addedKnown = false; else { added += delta; lastDelta = delta; }
                    // IT-934: a file with no text (only the closing asterisks) is never a page or a result
                    if (SaveParse.SavedNothing(content)) throw EmptySave(reference, qNow);
                    return content;
                };
                try
                {
                    Ui.TextScroll sc = ui.Run(delegate ()
                    {
                        Ui.MaximizeText((uint)pid, t.Window);
                        return Ui.ReadScroll(Ui.TextView((uint)pid, t.Window));
                    }, 15000);
                    // how many lines a page is, before anything is saved: one page down and back (scrolling saves nothing)
                    int probeLines = -1; bool fits = false;
                    if (sc != null && !sc.AtEnd)
                    {
                        var start = sc;
                        var down = ui.Run(delegate () { return Ui.PageDown((uint)pid, t.Window, start.View); }, 15000);
                        if (down != null && down.Pos > start.Pos && !down.AtEnd) pageLines = probeLines = down.Pos - start.Pos;
                        // a text of under two pages stops the page down at its end: the page height measured before
                        else if (down != null && down.AtEnd && pageLines >= down.Pos - start.Pos) probeLines = pageLines;
                        // IT-949: a standard scroll bar gives the lines a page shows (nPage); on 29 nPage is 0 and this is skipped
                        else if (down != null && down.AtEnd && start.Page > 0 && start.Page >= down.Pos - start.Pos) probeLines = start.Page;
                        // IT-949: a text that fits (on 29: Max 1, no scroll moves it): one page is all of it, no second page down
                        else if (down != null && down.Pos == start.Pos && SaveParse.EndReached(start, down)) fits = true;
                        var back = ui.Run(delegate () { return Ui.ScrollTop((uint)pid, t.Window, start.View); }, 15000);
                        // IT-934 (finding 7): not back at the start is an error, never a "הכל" save: that saved the whole
                        // unit whatever max_chars was. Nothing has been saved yet; the instance is restarted.
                        if (back == null || back.Pos != start.Pos)
                            throw new StuckError("the text view did not scroll back to its start after measuring a page (at line " + (back != null ? back.Pos.ToString() : "unknown") + " of " + start.Last + "; " + start.Report() + "); nothing was saved");
                        sc = back;
                    }
                    if (sc == null)
                    {
                        // IT-934 (finding 7): a view that cannot be paged (no readable scroll bar; seen on no version so far).
                        // Its size is unknown, so it is saved whole only when the caller asked for it explicitly.
                        if (!wholeUnit) throw new ToolError(NotPagedError);
                        text = SaveParse.ParseText(save(Ids.TextSaveAll, SaveQuota.FirstPageEstimate * 4), out title);
                        how = "all (this Responsa's text view could not be paged; save_whole_unit: true)";
                        complete = true;
                    }
                    else if (probeLines > 0 && SaveParse.AllAtOnce(sc.Last, probeLines, maxChars))
                    {
                        // decided before any save (review round 1): a short text that max_chars covers (one "הכל" counts less
                        // than its pages). Its estimate comes from the view's size (Last), measured before anything was saved.
                        long allEst = Math.Max(SaveQuota.FirstPageEstimate, (long)(sc.Last + probeLines) * SaveParse.CharsPerLine * 4);
                        text = SaveParse.ParseText(save(Ids.TextSaveAll, allEst), out title);
                        how = "all (a short text that max_chars covers: one save counts least)";
                        complete = true;
                    }
                    else
                    {
                        how = "window";
                        while (true)
                        {
                            long est = lastDelta > 0 ? Math.Max(3000, lastDelta * 3 / 2) : SaveQuota.FirstPageEstimate;
                            try { pages.Add(save(Ids.TextSaveWindow, est)); }
                            catch (QuotaError e) { if (pages.Count == 0) throw; stopped = e.Message; break; }
                            if (pages.Count == 1) { string h; chars1 = SaveParse.PageBody(pages[0], out h).Length; }
                            text = SaveParse.MergePages(pages, out firstHeader, out lastHeader);
                            if (sc.AtEnd || fits) { complete = true; break; }
                            if (text.Length >= maxChars) break;
                            var prev = sc;
                            sc = ui.Run(delegate () { return Ui.PageDown((uint)pid, t.Window, prev.View); }, 15000);
                            // IT-934 (finding 9): a page down that did not move is the end only if the view is at its end
                            if (sc == null || sc.Pos <= prev.Pos)
                            {
                                complete = SaveParse.EndReached(prev, sc);
                                // IT-949: where the view stopped, for the report (scroll numbers only, no text)
                                if (!complete) { pagingStopped = true; scrollStop = "before: " + prev.Report() + "; after the page down: " + (sc != null ? sc.Report() : "no scroll bar"); }
                                break;
                            }
                            if (pages.Count == 1 && !sc.AtEnd)
                            {
                                // the first page down tells how many lines a page is: the size of the text, and whether the
                                // page cap stops the call first. Never "הכל" after a page (review round 1).
                                int more;
                                if (SaveParse.PlanRest(chars1, sc.Pos - prev.Pos, prev.Pos, sc.Last, maxChars, 1, MaxTextPages, out more, out estimatedTotal) == "cap") capped = true;
                                pageLines = sc.Pos - prev.Pos;
                            }
                            if (pages.Count >= MaxTextPages) { capped = true; break; }
                        }
                        if (pages.Count > 0)
                        {
                            title = firstHeader;
                            how = "window, " + pages.Count + (pages.Count == 1 ? " page" : " pages");
                        }
                    }
                }
                finally
                {
                    foreach (var p in paths) DeleteSaves(p);
                    ui.Run(delegate () { Ui.CloseWindow((uint)pid, t.Window); return 0; }, 15000);
                }
                // IT-934: never an empty text as a result, whichever way it was saved
                if (SaveParse.IsBlank(text)) throw EmptySave(reference, Quota());
                var r = new Dictionary<string, object>();
                r["reference"] = reference;
                foreach (var kv in SourceFields(t.Title, title, t.Chosen, t.Candidates, t.Names)) r[kv.Key] = kv.Value;
                bool cut = text.Length > maxChars;
                r["text"] = cut ? text.Substring(0, maxChars) : text;
                r["saved"] = how;
                if (pages.Count > 0 && firstHeader != null)
                    r["saved_part"] = firstHeader == lastHeader || lastHeader == null ? firstHeader : firstHeader + " … " + lastHeader;
                if (cut || !complete)
                {
                    r["truncated"] = true;
                    if (complete) r["chars_total"] = text.Length;
                    else if (estimatedTotal > 0) r["chars_total_estimate"] = estimatedTotal;
                    r["more"] = More(complete, capped, stopped != null, Math.Min(text.Length, maxChars), maxChars, pagingStopped);
                    if (scrollStop != null) r["text_view_scroll"] = scrollStop;   // IT-949: for a report
                }
                else r["chars_total"] = text.Length;
                if (stopped != null) r["quota_stop"] = stopped;
                if (qNow.Known && qNow.State != "none" || addedKnown)
                {
                    var qr = new Dictionary<string, object>();
                    if (addedKnown) qr["added_by_this_call"] = added;
                    if (qNow.Known) { qr["used_last_7_days"] = qNow.Used; qr["limit"] = qNow.Limit; }
                    r["save_quota"] = qr;
                }
                string warn = qNow.Warning();
                if (warn != null) r["quota_warning"] = warn;
                return (object)r;
            });
        }

        /// <summary>
        /// The `more` line of a truncated open_text. IT-934 (IT-933 review round 2): a call that stopped because of the
        /// quota (`quota_stop`) never suggests a larger max_chars; that would only reach the quota.
        /// </summary>
        internal static string More(bool complete, bool capped, bool quotaStopped, int chars, int maxChars) { return More(complete, capped, quotaStopped, chars, maxChars, false); }

        /// <summary>IT-934 (finding 9): `pagingStopped`: the view stopped scrolling before its end; a larger max_chars cannot help.</summary>
        internal static string More(bool complete, bool capped, bool quotaStopped, int chars, int maxChars, bool pagingStopped)
        {
            if (quotaStopped)
                return "only the start of the text was saved (" + chars + " chars): the call stopped because the next page could reach Responsa's weekly text-save quota (see quota_stop). "
                    + "The rest was not saved. Do not ask again with a larger max_chars; quote from what is here, or use search snippets.";
            if (complete) return "the text is longer than max_chars";
            if (pagingStopped)
                return "only the start of the text was saved (" + chars + " chars): Responsa's text view stopped scrolling before the end of the text, so the rest could not be saved. "
                    + "A larger max_chars will not get more; quote from what is here, or search for the part you need.";
            if (capped && chars < maxChars)
                return "only the first " + MaxTextPages + " pages of this long text were saved (" + chars + " chars), the most one call saves; the rest was not saved. Responsa counts every saved text against a weekly quota: quote from what is here, or search for the part you need.";
            return "only the start of the text was saved (" + chars + " chars). Responsa counts every saved text against a weekly quota, so ask for more (a larger max_chars) only if it is needed.";
        }

        /// <summary>
        /// IT-934: Responsa saved a file with no text. When the counter shows the quota blocked, that is Responsa's refusal
        /// (it writes the asterisks and says "הקובץ נשמר" before or instead of error 430): a QuotaError that says so.
        /// Otherwise an error that names the quota as the likely cause and asks for a report. Never a result.
        /// </summary>
        internal static ToolError EmptySave(string reference, SaveQuota q)
        {
            if (q != null && q.Blocked)
                return new QuotaError("Responsa saved no text for '" + reference + "' (a file with only its closing asterisks): " + q.CheckSave(0));
            string usage = q != null && q.Known && q.State != "none" ? " The counter shows " + q.UsedText() + " used in the last 7 days." : "";
            return new ToolError("Responsa saved no text for '" + reference + "' (an empty file, or only its closing asterisks); nothing was returned. "
                + "Responsa does this when it refuses a text save because its weekly text-save quota is used up (internal error 430), but the counter read now does not show that "
                + "(state: " + (q != null ? q.State : "not read") + ")." + usage + " Do not retry; please report this with the output of responsa-mcp.exe doctor --no-text.");
        }

        /// <summary>
        /// IT-934: for `doctor`: opens a short text WITHOUT saving it (nothing is counted against the quota), finds the text
        /// save commands by their menu text in its window, and closes it. Returns name -> how each was found.
        /// </summary>
        public Dictionary<string, object> CheckTextMenu(string reference)
        {
            return Op(delegate ()
            {
                int pid = (int)inst.Pid;
                var t = ui.Run(delegate () { return Ui.OpenReference((uint)pid, reference, 30); }, 60000);
                try
                {
                    var found = ui.Run(delegate ()
                    {
                        Ui.Activate((uint)pid, t.Window);
                        var r = new Dictionary<string, object>();
                        foreach (var c in new[] { Ids.TextSaveAllCmd, Ids.TextSaveWindowCmd })
                        {
                            var how = MenuCommands.Resolve((uint)pid, c);
                            r[c.Name] = how.How;
                        }
                        return r;
                    }, 15000);
                    // IT-949: the text view's scroll bar, as open_text sees it (maximized), one page down and back.
                    // Scrolling saves nothing; numbers only, no text. A failure here never fails the menu check.
                    LastTextScroll = null;
                    try { LastTextScroll = ui.Run(delegate () { return TextScrollReport((uint)pid, t.Window); }, 30000); }
                    catch (Exception e) { LastTextScroll = "not read: " + e.Message; }
                    return found;
                }
                finally { ui.Run(delegate () { Ui.CloseWindow((uint)pid, t.Window); return 0; }, 15000); }
            });
        }

        /// <summary>IT-949: the last CheckTextMenu's scroll report, for `doctor` (`text_scroll:`).</summary>
        public static string LastTextScroll;

        /// <summary>IT-949: the scroll values of a text window at its start, after one page down, and back at its start.</summary>
        static string TextScrollReport(uint pid, IntPtr window)
        {
            Ui.MaximizeText(pid, window);
            var view = Ui.TextView(pid, window);
            var start = Ui.ReadScroll(view);
            if (start == null) return "no readable vertical scroll bar in the text view" + (view == IntPtr.Zero ? " (no view with WS_VSCROLL)" : "");
            if (start.AtEnd) return "at the start: " + start.Report() + "; the text fits one window, no page down";
            var down = Ui.PageDown(pid, window, view);
            var back = Ui.ScrollTop(pid, window, view);
            string moved = down == null ? "" : down.Pos != start.Pos ? " (moved)"
                : SaveParse.EndReached(start, down) ? " (did not move: the text fits, open_text takes it as complete)" : " (did not move, short of its end: open_text would report it truncated)";
            return "at the start: " + start.Report() + "; after one page down: " + (down != null ? down.Report() : "no scroll bar") + moved
                + "; back at the start: " + (back != null ? back.Report() : "no scroll bar");
        }

        /// <summary>
        /// IT-868: `source` is never empty. It is the text window's title; without one, the item opened from the choice
        /// list, else the title line of the saved text (`source_from` says which). With several matches, the list
        /// (`candidates`) and the item opened (`opened`) are given as well.
        /// </summary>
        internal static Dictionary<string, object> SourceFields(string windowTitle, string savedTitle, string chosen, int candidates, List<string> names)
        {
            var r = new Dictionary<string, object>();
            windowTitle = (windowTitle ?? "").Trim(); savedTitle = string.IsNullOrEmpty(savedTitle) ? null : savedTitle.Trim();
            chosen = string.IsNullOrEmpty(chosen) ? null : chosen.Trim();
            if (windowTitle.Length > 0) r["source"] = windowTitle;
            else if (chosen != null) { r["source"] = chosen; r["source_from"] = "the window had no title; this is the item opened from Responsa's choice list"; }
            else if (savedTitle != null) { r["source"] = savedTitle; r["source_from"] = "the window had no title; this is the title line of the saved text"; }
            else { r["source"] = "(Responsa gave no title for this text)"; }
            if (savedTitle != null && savedTitle != (string)r["source"]) r["source_short"] = savedTitle;
            if (candidates > 1)
            {
                var listed = (names ?? new List<string>()).Where(n => !string.IsNullOrEmpty(n)).ToList();
                if (listed.Count > 0) r["candidates"] = listed.Cast<object>().ToList();
                if (chosen != null) r["opened"] = chosen;
                r["note"] = "Responsa matched " + candidates + " sources and opened its first choice" + (chosen != null ? " ('" + chosen + "')" : "")
                    + (listed.Count > 0 ? "; the others are in 'candidates'" + (candidates > listed.Count ? " (first " + listed.Count + ")" : "") : "")
                    + ". Give a more specific reference for another one.";
            }
            return r;
        }

        // ------------------------------------------------------------------ housekeeping
        public object CloseWindows()
        {
            if (!inst.Alive) { searches.Clear(); return new Dictionary<string, object> { { "closed", 0 } }; }
            return Op(delegate ()
            {
                int pid = (int)inst.Pid;
                int n = ui.Run(delegate () { return Ui.CloseAllMdi((uint)pid); }, 60000);
                searches.Clear();
                return (object)new Dictionary<string, object> { { "closed", n } };
            });
        }
    }
}
