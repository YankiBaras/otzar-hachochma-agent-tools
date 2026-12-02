// IT-780: Responsa UI operations. Everything here runs on the UI thread (the private desktop).
// Command and control ids were measured on Responsa 29 (see docs/responsa-mcp-plan.md, section 13).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace ResponsaMcp
{
    internal static class Ids
    {
        // main menu commands
        public const int Search = 32857, Iyun = 32781;
        // results window
        public const int MarkRange = 33438, SaveAllMarked = 32837;
        // text window
        public const int TextSaveAll = 32836;
        // IT-933 (menu read on Responsa 29): קובץ → שמור → "הקטע הנבחר" 32828, "חלון" 32834, "הכל" 32836
        public const int TextSaveWindow = 32834;
        // IT-934: the save commands are found by their menu text in the active window's menu (MenuCommands.Resolve);
        // the ids above are the fallback, measured on Responsa 29
        public static readonly MenuCommand TextSaveAllCmd = new MenuCommand("text_save_all", TextSaveAll, "שמור", "הכל");
        public static readonly MenuCommand TextSaveWindowCmd = new MenuCommand("text_save_window", TextSaveWindow, "שמור", "חלון");
        // measured on 29 (doctor --no-text): results window: קובץ → שמור → "הכל (המסומנים)" 32837, תצוגה → "סמן טווח" 33438
        public static readonly MenuCommand ResultsSaveCmd = new MenuCommand("results_save_marked", SaveAllMarked, "שמור", "הכל (המסומנים)");
        public static readonly MenuCommand MarkRangeCmd = new MenuCommand("results_mark_range", MarkRange, "סמן טווח");
        // search dialog
        public const int AdvancedType = 1209, AdvQuery = 1233, AllDatabases = 1024, RunSearch = 1;
        // "סימון טווח תוצאות"
        public const int RangeFrom = 1618, RangeTo = 1619, RangeMark = 1620, RangeUnmark = 1061, RangeInvert = 1062, RangeOk = 1;
        // "עיון" → "כתיבת מקורות" page
        public const int RefEdit = 1021, RefFind = 1187, RefList = 1617, RefShow = 1;
        // IT-789: search dialog → databases (1210) → "ניהול המאגרים", page "עץ מקורות"
        public const int Databases = 1210, DbTree = 1002, DbSelectedView = 1199, DbReset = 1136, DbTitle = 1212, DbOk = 1649, DbCancel = 1651;
    }

    internal static class Ui
    {
        static readonly IntPtr Z = IntPtr.Zero;

        public static IntPtr MainWindow(uint pid)
        {
            foreach (var h in Win.Tops(pid)) if (Win.Class(h) == "ResponsaProject") return h;
            return Z;
        }
        static IntPtr MdiClient(uint pid) { return Win.KidOfClass(MainWindow(pid), "MDIClient"); }
        public static List<IntPtr> MdiChildren(uint pid)
        {
            IntPtr mdi = MdiClient(pid);
            return Win.Kids(mdi).Where(k => Native.GetParent(k) == mdi).ToList();
        }
        /// <summary>
        /// Review 1, finding 3: a stored window handle is used only while it is still an MDI child of our own instance.
        /// Handles are recycled; a stale one could belong to the editor's Responsa or to another program.
        /// </summary>
        public static bool Owned(uint pid, IntPtr child)
        {
            return child != Z && Native.IsWindow(child) && Win.Pid(child) == pid && Native.GetParent(child) == MdiClient(pid);
        }
        public static void Activate(uint pid, IntPtr child)
        {
            if (!Owned(pid, child)) throw new WindowGone();
            Win.Send(MdiClient(pid), Native.WM_MDIACTIVATE, child.ToInt64(), 0); Thread.Sleep(150);
        }
        public static void Command(uint pid, int id) { Native.PostMessage(MainWindow(pid), Native.WM_COMMAND, (IntPtr)id, Z); }

        /// <summary>Closes one of our MDI windows; does nothing if the handle is no longer ours.</summary>
        public static void CloseWindow(uint pid, IntPtr child)
        {
            if (!Owned(pid, child)) return;
            Native.PostMessage(child, Native.WM_CLOSE, Z, Z);
            var sw = Stopwatch.StartNew();
            while (Native.IsWindow(child) && Win.Pid(child) == pid && sw.ElapsedMilliseconds < 5000) Thread.Sleep(100);
        }
        public static int CloseAllMdi(uint pid)
        {
            int n = 0;
            foreach (var c in MdiChildren(pid)) { CloseWindow(pid, c); n++; }
            return n;
        }

        public static IntPtr WaitDialog(uint pid, Func<IntPtr, bool> match, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                foreach (var d in Win.Dialogs(pid)) if (match(d)) return d;
                Thread.Sleep(150);
            }
            return Z;
        }
        static IntPtr WaitTitle(uint pid, string contains, int ms) { return WaitDialog(pid, d => Win.Text(d).Contains(contains), ms); }

        /// <summary>
        /// Answers a message box by the label of its own button: "No"/"לא" if it asks, otherwise OK/אישור.
        /// Review 1, finding 4: an internal-error box, or a box with no button we know, is never clicked; it throws
        /// FatalDialog so the instance is restarted instead (spike 11: a guessed button breaks the instance).
        /// </summary>
        public static void Dismiss(IntPtr d)
        {
            string fatal = FatalText(d);
            // IT-934 (finding 8): an error box that is Responsa's 430 is the quota, not left for a restart's message only
            if (fatal != null && SaveQuota.Is430(fatal)) throw new Responsa430Error("Responsa reported: ", fatal);
            if (fatal != null) throw new FatalDialogError(fatal);
            int ok = -1, no = -1;
            foreach (var k in Win.Kids(d))
            {
                if (Win.Class(k) != "Button") continue;
                string t = Win.Text(k).Replace("&", "").Trim();
                if (t == "No" || t == "לא") no = Native.GetDlgCtrlID(k);
                else if (t == "OK" || t == "אישור") ok = Native.GetDlgCtrlID(k);
            }
            if (no >= 0) { Win.Press(d, no); return; }
            if (ok >= 0) { Win.Press(d, ok); return; }
            throw new FatalDialogError("unexpected Responsa window '" + Win.Text(d) + "': " + Win.DialogMessage(d));
        }
        /// <summary>
        /// IT-937 (finding 2): Responsa's "saved" box ("הקובץ נשמר"), which can come late, after the save that caused it
        /// has returned. It never ends or fails a later search or open_text.
        /// </summary>
        public static bool IsSavedBox(string message) { return (message ?? "").Contains("נשמר"); }

        /// <summary>
        /// IT-937 (findings 2 and 3): answers the message boxes an earlier call left (a late "הקובץ נשמר" or "לא נמצאה כל
        /// תוצאה!"), as OpenChooser does, so a search or open_text never takes them as its own. An internal error or a box
        /// without a known button still throws (Dismiss).
        /// </summary>
        static void ClearLateBoxes(uint pid)
        {
            foreach (var d in Win.Dialogs(pid))
                if (!IsSearchDialog(d) && !IsIyun(d) && !IsChooser(d) && Win.Text(d).Length > 0 && SaveDialog.Find(d) == null) Dismiss(d);
        }

        /// <summary>
        /// IT-827: a control whose id was measured on Responsa 29. Missing on this version: a StuckError that names the
        /// version and the step (the instance is restarted), never an action on a window that is not there.
        /// </summary>
        static IntPtr Need(IntPtr dlg, int id, string step)
        {
            IntPtr h = Win.Kid(dlg, id);
            if (h == Z) throw new StuckError(Version + ": the " + step + " has no control " + id + " (the ids were measured on Responsa 29)");
            return h;
        }
        static bool IsSearchDialog(IntPtr d) { return Win.Text(d).StartsWith("חיפוש"); }
        static bool IsIyun(IntPtr d) { return Win.Text(d).Contains("עיון"); }
        static bool IsBreakdown(IntPtr d) { return Regex.IsMatch(Win.Text(d), @"^\d+ תוצאות") && Win.KidOfClass(d, "SysListView32") != Z; }

        /// <summary>
        /// IT-892: Responsa 33 (a pilot's screenshots) shows its per-database results as a window titled "רשימת תוצאות לפי
        /// מאגרים" (a table, a pie chart, and the buttons אישור / הרחבה / צמצום); the results window opens only after
        /// אישור. Its window class and control ids were never measured, so it is recognized by its title alone, in any
        /// class, as a top-level window or as an MDI child.
        /// </summary>
        public const string ByDatabaseTitle = "תוצאות לפי מאגרים";
        public static bool IsByDatabaseTitle(string title) { return (title ?? "").Contains(ByDatabaseTitle); }
        /// <summary>IT-892: a results window's title ("נמצאו 12 תוצאות ..."); open_text never takes such a window as its text.</summary>
        public static bool IsResultsTitle(string title) { return Regex.IsMatch(title ?? "", @"נמצאו\s+\d+\s+תוצאות"); }

        /// <summary>
        /// IT-892: what the instance shows, for errors and `doctor`: every visible top-level window (title, class, button
        /// labels) and every MDI child (title, class). Titles and button labels only, never a window's other text.
        /// </summary>
        public static string DescribeWindows(uint pid)
        {
            var parts = new List<string>();
            try
            {
                IntPtr main = MainWindow(pid);
                foreach (var w in Win.VisibleTops(pid))
                {
                    if (w == main) { parts.Add("main window '" + Short(Win.Text(w)) + "'"); continue; }
                    var b = Win.Buttons(w).Select(k => k.Value).Where(t => t.Length > 0).ToArray();
                    parts.Add("'" + Short(Win.Text(w)) + "' [" + Win.Class(w) + "]" + (b.Length > 0 ? " buttons: " + string.Join(" / ", b) : " no buttons"));
                }
                foreach (var c in MdiChildren(pid))
                    parts.Add("MDI '" + Short(Win.Text(c)) + "' [" + Win.Class(c) + "]" + (Native.IsWindowVisible(c) ? "" : " hidden"));
            }
            catch (Exception e) { parts.Add("(could not list the windows: " + e.Message + ")"); }
            LastWindows = parts.Count > 0 ? string.Join("; ", parts.ToArray()) : "no visible window";
            return LastWindows;
        }
        /// <summary>IT-892: the last DescribeWindows, for `doctor` (the instance may be restarted before it prints).</summary>
        public static string LastWindows;
        static string Short(string s) { s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); return s.Length > 80 ? s.Substring(0, 80) + "..." : s; }

        /// <summary>
        /// IT-934 (finding 8): the error for a Responsa dialog's own text: Responsa430Error when that text is Responsa's
        /// error 430, otherwise a ToolError. Only this, never a match on a final message, marks 430.
        /// </summary>
        public static ToolError DialogError(string prefix, string dialogText)
        {
            if (SaveQuota.Is430(dialogText)) return new Responsa430Error(prefix, dialogText);
            return new ToolError(prefix + dialogText);
        }

        /// <summary>MFC error boxes (title "RESPONSA", e.g. "Encountered an improper argument.") mean the instance is no longer reliable.</summary>
        static string FatalText(IntPtr d)
        {
            string m = Win.DialogMessage(d);
            if (Win.Text(d) == "RESPONSA" || m.Contains("improper argument") || m.StartsWith("Encountered")) return m.Length > 0 ? m : Win.Text(d);
            return null;
        }
        public static string FatalDialog(uint pid)
        {
            foreach (var d in Win.Dialogs(pid)) { string f = FatalText(d); if (f != null) return f; }
            return null;
        }

        // ------------------------------------------------------------------ search
        /// <summary>
        /// IT-944: how long each of OpenAdvanced's two waits may take: the search window after the Search command, and
        /// its switch to "חיפוש מתקדם". Responsa 34 builds its database tree before it shows the search window; a pilot
        /// measured 7-16 s ("חיפוש קל"), and the old 10 s wait restarted the instance on every search. Each wait ends as
        /// soon as the window is there, so a version that shows it at once is not slowed.
        /// </summary>
        public const int SearchWindowMs = 60000;
        /// <summary>IT-944: what OpenAdvanced may add to a step that opens the search window (both waits), for the
        /// budget of the ui.Run around that step.</summary>
        public const int OpenAdvancedMs = 2 * SearchWindowMs;

        /// <summary>IT-944: the timeout error of a wait on a window: the version, what did not happen, and the wait.</summary>
        internal static string WaitTimeout(string version, string what, int ms)
        {
            return version + ": " + what + " within " + (ms / 1000) + " s";
        }

        /// <summary>IT-944: how long the search window took to open on this PC, for `doctor` and the first search reply.</summary>
        public sealed class SearchWindowTiming
        {
            public uint Pid;
            public string Version;
            public double OpenSeconds = -1;     // the search window after the Search command; -1: it was already open
            public double SwitchSeconds = -1;   // the switch to "חיפוש מתקדם"; -1: not reached
            public bool TimedOut;
            public bool Reported;               // already given in a search reply of this instance
            /// <summary>Both waits together, in seconds (what a pilot compares), or -1 when nothing was measured.</summary>
            public double Seconds
            {
                get
                {
                    if (OpenSeconds < 0 && SwitchSeconds < 0) return -1;
                    return Math.Round(Math.Max(OpenSeconds, 0) + Math.Max(SwitchSeconds, 0), 1);
                }
            }
            public string Report()
            {
                string open = OpenSeconds >= 0 ? string.Format(CultureInfo.InvariantCulture, "opened in {0:0.0} s", OpenSeconds) : "was already open";
                string sw = SwitchSeconds >= 0 ? string.Format(CultureInfo.InvariantCulture, "; switch to 'חיפוש מתקדם' {0:0.0} s", SwitchSeconds) : "";
                return Version + ": the search window " + open + sw + (TimedOut ? " (TIMED OUT)" : "") + "; each wait is up to " + SearchWindowMs / 1000 + " s";
            }
        }
        /// <summary>IT-944: the last measured opening of the search window (it stays open after that, so it is measured
        /// once per instance).</summary>
        public static SearchWindowTiming LastSearchWindow;

        /// <summary>IT-944: the search window did not open or did not switch in time. Not a database-chooser problem.</summary>
        internal sealed class SearchWindowError : StuckError
        {
            public SearchWindowError(string message) : base(message) { }
        }

        static IntPtr OpenAdvanced(uint pid)
        {
            IntPtr a = Win.Dialogs(pid).FirstOrDefault(d => Win.Text(d) == "חיפוש מתקדם");
            if (a != Z) return a;
            var timing = new SearchWindowTiming { Pid = pid, Version = Version };
            IntPtr s = Win.Dialogs(pid).FirstOrDefault(IsSearchDialog);
            if (s == Z)
            {
                LastSearchWindow = timing;
                Command(pid, Ids.Search);
                var sw = Stopwatch.StartNew();
                s = WaitDialog(pid, IsSearchDialog, SearchWindowMs);
                timing.OpenSeconds = Math.Round(sw.Elapsed.TotalSeconds, 1);
                if (s == Z)
                {
                    timing.TimedOut = true;
                    throw new SearchWindowError(WaitTimeout(Version, "the search window did not open after the Search command", SearchWindowMs)
                        + ". Windows of the private instance: " + DescribeWindows(pid));
                }
            }
            var sw2 = Stopwatch.StartNew();
            if (Win.Text(s) != "חיפוש מתקדם") { Need(s, Ids.AdvancedType, "search window"); Win.Press(s, Ids.AdvancedType); }
            a = WaitTitle(pid, "חיפוש מתקדם", SearchWindowMs);
            if (timing.OpenSeconds >= 0 || a == Z)
            {
                timing.SwitchSeconds = Math.Round(sw2.Elapsed.TotalSeconds, 1);
                LastSearchWindow = timing;
            }
            if (a == Z)
            {
                timing.TimedOut = true;
                throw new SearchWindowError(WaitTimeout(Version, "the search window did not switch to 'חיפוש מתקדם'", SearchWindowMs)
                    + ". Windows of the private instance: " + DescribeWindows(pid));
            }
            return a;
        }

        /// <summary>
        /// IT-945: sets "חיפוש בכל המאגרים" (Ids.AllDatabases) by a real click, only when its state differs from `on`, and
        /// waits until the box shows the new state. BM_SETCHECK only changed how the box looks: Responsa 34 (measured by
        /// a pilot, Yoskovitz) still searched only the user's books, because Responsa never got BN_CLICKED. BM_CLICK
        /// sends the button's own mouse down/up, so its parent gets BN_CLICKED as from a user's click. A box that is
        /// disabled, or does not take the click, is a StuckError that names the version (the instance is restarted).
        /// </summary>
        internal static void SetAllDatabases(IntPtr dlg, bool on)
        {
            IntPtr box = Need(dlg, Ids.AllDatabases, "advanced search window");
            Func<bool> isOn = () => (long)Win.Send(box, Native.BM_GETCHECK, 0, 0) == 1;
            bool was = isOn();
            if (was == on) { LastAllDatabasesBox = Version + ": 'חיפוש בכל המאגרים' was already " + (on ? "ticked" : "unticked"); return; }
            if (!Native.IsWindowEnabled(box))
            {
                LastAllDatabasesBox = Version + ": 'חיפוש בכל המאגרים' is disabled";
                throw new StuckError(Version + ": the box 'חיפוש בכל המאגרים' is disabled, so the tool cannot " + (on ? "tick" : "untick") + " it");
            }
            Win.Click(box);
            var sw = Stopwatch.StartNew();
            while (isOn() != on && sw.ElapsedMilliseconds < 3000) Thread.Sleep(100);
            if (isOn() != on)
            {
                LastAllDatabasesBox = Version + ": 'חיפוש בכל המאגרים' did not take the click";
                throw new StuckError(Version + ": the box 'חיפוש בכל המאגרים' did not take the click (it stayed " + (was ? "ticked" : "unticked") + ")");
            }
            LastAllDatabasesBox = Version + ": 'חיפוש בכל המאגרים' " + (on ? "ticked" : "unticked") + " by a click in " + sw.ElapsedMilliseconds + " ms";
        }
        /// <summary>IT-945: how the last search set "חיפוש בכל המאגרים", for `doctor`.</summary>
        public static string LastAllDatabasesBox;

        public sealed class SearchOutcome
        {
            public IntPtr Window; public int Total; public string Title;
            public List<KeyValuePair<string, int>> Breakdown = new List<KeyValuePair<string, int>>();
            public List<string> Messages = new List<string>();
            public double Seconds;
            public bool ByDatabaseWindow;   // IT-892: Responsa 33's results-by-database window was confirmed
        }

        /// <summary>IT-937 (finding 2): seconds after a message at which a search ends even if Responsa never looks idle.</summary>
        public const double MessageNotIdle = 20;

        public static SearchOutcome Search(uint pid, string query, int allDatabases, int timeoutSec)
        {
            var res = new SearchOutcome();
            var before = new HashSet<long>(MdiChildren(pid).Select(h => h.ToInt64()));
            IntPtr a = OpenAdvanced(pid);
            if (allDatabases >= 0) SetAllDatabases(a, allDatabases == 1);
            IntPtr q = Need(a, Ids.AdvQuery, "advanced search window");
            IntPtr run = Need(a, Ids.RunSearch, "advanced search window");
            Win.SetText(q, query);
            // IT-827: the query is read back before the search runs, so a field that did not take it never runs another query.
            if (Win.Text(q) != query) throw new StuckError(Version + ": the advanced search window did not take the query");
            ClearLateBoxes(pid);   // IT-937 (finding 2): boxes of an earlier call are never this search's
            var sw = Stopwatch.StartNew();
            Win.Click(run);
            double messageAt = -1;
            var idle = new IdleWatch(pid);
            IntPtr main = MainWindow(pid);
            while (sw.Elapsed.TotalSeconds < timeoutSec)
            {
                Thread.Sleep(250);
                foreach (var d in Win.VisibleTops(pid))
                {
                    if (d == main) continue;
                    bool dialog = Win.Class(d) == "#32770";
                    // IT-892: Responsa 33's "רשימת תוצאות לפי מאגרים", in whatever class it comes
                    if (IsByDatabaseTitle(Win.Text(d))) { ConfirmByDatabase(pid, d, res); continue; }
                    if (!dialog) continue;   // tooltips, menus and the like: not a message
                    if (IsSearchDialog(d) || IsIyun(d)) continue;
                    if (IsBreakdown(d)) { ReadBreakdown(d, res); Win.Press(d, 1); continue; }
                    string title = Win.Text(d), msg = Win.DialogMessage(d);
                    // IT-937 (finding 2): a late "saved" box of an earlier save is answered, never this search's message
                    if (IsSavedBox(msg)) { Dismiss(d); continue; }
                    res.Messages.Add((title.Length > 0 ? title + ": " : "") + msg);
                    Dismiss(d);
                    if (messageAt < 0) messageAt = sw.Elapsed.TotalSeconds;
                }
                var nw = MdiChildren(pid).Where(h => !before.Contains(h.ToInt64())).ToList();
                // IT-892: the same window as an MDI child (not measured; the pilot's search waited on it for 180 s)
                foreach (var c in nw.Where(c => IsByDatabaseTitle(Win.Text(c))).ToList()) { ConfirmByDatabase(pid, c, res); nw.Remove(c); }
                IntPtr results = nw.FirstOrDefault(c => IsResultsTitle(Win.Text(c)));
                if (results != Z)
                {
                    string t = Win.Text(results);
                    var m = Regex.Match(t, @"נמצאו\s+(\d+)\s+תוצאות");
                    res.Window = results; res.Title = t; res.Total = int.Parse(m.Groups[1].Value);
                    // the per-database breakdown sometimes appears just after the title
                    var late = Stopwatch.StartNew();
                    while (late.ElapsedMilliseconds < 1200)
                    {
                        IntPtr b = Win.VisibleTops(pid).FirstOrDefault(d => d != main && (IsByDatabaseTitle(Win.Text(d)) || (Win.Class(d) == "#32770" && IsBreakdown(d))));
                        if (b != Z)
                        {
                            if (IsByDatabaseTitle(Win.Text(b))) ConfirmByDatabase(pid, b, res);
                            else { ReadBreakdown(b, res); Win.Press(b, 1); }
                            break;
                        }
                        Thread.Sleep(150);
                    }
                    break;
                }
                // a message (error, too many results, nothing found) and no results window: the search is over.
                // IT-937 (finding 2): only once Responsa is idle (IdleWatch, as a save waits): a box that came while the
                // search still ran (an early note such as "מוגבל לספרים", or a late box of an earlier call) no longer
                // ends a slow search with total 0, whose results window a later search could then take. A Responsa
                // that never looks idle ends it MessageNotIdle s after the message, as before only later.
                if (messageAt >= 0 && sw.Elapsed.TotalSeconds - messageAt > 2.5 && nw.Count == 0
                    && (sw.Elapsed.TotalSeconds - messageAt > MessageNotIdle || idle.Idle())) break;
            }
            res.Seconds = Math.Round(sw.Elapsed.TotalSeconds, 1);
            // IT-892: what the instance shows, so the next unknown window is diagnosed from one error (or `doctor`)
            if (res.Window == Z && res.Messages.Count == 0)
                throw new StuckError("the search did not finish within " + timeoutSec + " s (" + Version + "). Windows of the private instance: " + DescribeWindows(pid));
            return res;
        }

        /// <summary>
        /// IT-892: Responsa 33's "רשימת תוצאות לפי מאגרים". Its table is read if it is a list view; then its "אישור" is
        /// pressed, found by its label (no control id of it was ever measured), and the window must close. A window
        /// with no single "אישור"/"OK" button, or one that stays open, stops the search with a StuckError that lists
        /// the instance's windows: another button (הרחבה, צמצום) is never guessed.
        /// </summary>
        internal static void ConfirmByDatabase(uint pid, IntPtr w, SearchOutcome res)
        {
            try { if (Win.KidOfClass(w, "SysListView32") != Z) ReadBreakdown(w, res); } catch { }   // a table we cannot read is left out
            var ok = Win.Buttons(w).Where(b => IsOkLabel(b.Value)).ToList();
            if (ok.Count != 1)
                throw new StuckError(Version + " showed '" + Win.Text(w) + "' and the tool found " + (ok.Count == 0 ? "no" : ok.Count + "") + " 'אישור' button in it. Windows of the private instance: " + DescribeWindows(pid));
            res.ByDatabaseWindow = true;
            IntPtr button = ok[0].Key;
            Win.PressButton(button);
            if (Closes(w, 5000)) return;
            Win.Click(button);   // the same button, by BM_CLICK
            if (Closes(w, 5000)) return;
            throw new StuckError(Version + ": '" + Win.Text(w) + "' did not close after 'אישור'. Windows of the private instance: " + DescribeWindows(pid));
        }
        public static bool IsOkLabel(string label) { string t = (label ?? "").Replace("&", "").Trim(); return t == "אישור" || t == "OK"; }
        static bool Closes(IntPtr w, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { if (!Native.IsWindow(w) || !Native.IsWindowVisible(w)) return true; Thread.Sleep(150); }
            return !Native.IsWindow(w) || !Native.IsWindowVisible(w);
        }

        static void ReadBreakdown(IntPtr d, SearchOutcome res)
        {
            res.Breakdown.Clear();
            res.Breakdown.AddRange(ParseBreakdown(Win.ListView(Win.KidOfClass(d, "SysListView32"), 3)));
        }

        /// <summary>
        /// The rows of a per-database table: count and database name. Responsa 29 puts the count first and the name
        /// second; IT-892: Responsa 33's column order is not known, so in each row the first whole number is the count
        /// and the first other text the name. Rows with 0, without a number or name, and a total row are left out.
        /// </summary>
        public static List<KeyValuePair<string, int>> ParseBreakdown(IEnumerable<string[]> rows)
        {
            var r = new List<KeyValuePair<string, int>>();
            foreach (var row in rows)
            {
                int n = -1; string name = null;
                foreach (var cell in row)
                {
                    string c = (cell ?? "").Trim();
                    if (c.Length == 0) continue;
                    int v;
                    if (n < 0 && int.TryParse(c.Replace(",", ""), out v)) { n = v; continue; }
                    if (name == null && !Regex.IsMatch(c, @"^[\d.,%\s]+$")) name = c;
                }
                if (n <= 0 || name == null) continue;
                if (Regex.IsMatch(name, "^סה[\"״']?כ")) continue;
                r.Add(new KeyValuePair<string, int>(FixBidi(name), n));
            }
            return r;
        }

        /// <summary>Responsa stores some names visually: "(תלמוד ירושלמי (וילנא" → "תלמוד ירושלמי (וילנא)".</summary>
        public static string FixBidi(string s)
        {
            if (s.StartsWith("(") && !s.EndsWith(")") && s.IndexOf('(', 1) > 0) return s.Substring(1) + ")";
            return s;
        }

        // ------------------------------------------------------------------ book scope (IT-789, see Books.cs)
        static bool IsChooser(IntPtr d) { return Win.Text(d) == "ניהול המאגרים"; }
        static IntPtr TreePage(IntPtr sheet)
        {
            foreach (var k in Win.Kids(sheet)) if (Win.Class(k) == "#32770" && Win.Text(k) == "עץ מקורות" && Native.IsWindowVisible(k)) return k;
            return Z;
        }
        static bool SelectedView(IntPtr page) { return Win.Text(Win.Kid(page, Ids.DbTitle)).Contains("שנבחרו"); }

        /// <summary>IT-945: Responsa's "select at least one database" warning ("אזהרה | בחר במאגר אחד לפחות.", a pilot's v33).</summary>
        public static bool IsAtLeastOneWarning(string message) { return (message ?? "").Contains("בחר במאגר אחד לפחות"); }

        /// <summary>
        /// IT-952: the warning is exactly Responsa's "בחר במאגר אחד לפחות" (DialogMessage parts, with an optional "אזהרה"
        /// heading and a final dot), and nothing else: a longer or another message is never taken for it.
        /// </summary>
        public static bool IsExactlyAtLeastOne(string message)
        {
            var parts = (message ?? "").Split('|').Select(p => p.Trim()).Where(p => p.Length > 0 && p != "אזהרה").ToList();
            return parts.Count == 1 && parts[0].TrimEnd('.', ' ') == "בחר במאגר אחד לפחות";
        }

        /// <summary>
        /// IT-952: whether "בחר במאגר אחד לפחות" at the chooser's OK is answered instead of failing. Pilots' Responsa 31 and
        /// 33 showed it at OK although Responsa's own selected view, read just before, listed every database. It is
        /// accepted only then (viewListedAll: the view was read and CompareSelectedView found no difference), only the
        /// exact message, and only once (OkWarning.Box); the chooser must then close by itself without another message
        /// (ApplyChooser), or it stays a failure.
        /// </summary>
        public static bool AcceptAtOkWarning(string message, bool viewListedAll)
        {
            return viewListedAll && IsExactlyAtLeastOne(message);
        }

        /// <summary>IT-952: what ApplyChooser allows at OK, and the warning box it answered (Z: none).</summary>
        internal sealed class OkWarning
        {
            public bool ViewListedAll;
            public IntPtr Box = Z;
            public bool Answered { get { return Box != Z; } }
        }

        /// <summary>
        /// A dialog of ours other than the search dialog and the chooser (a warning): fatal for this operation.
        /// IT-945: except Responsa's "בחר במאגר אחד לפחות" before OK (atOk false). A version that warns the moment its
        /// selection is empty (after "התחל שוב", or a "בחר הכל" that clears) shows it in the middle of a selection the tool
        /// is still making; it is answered (its own OK) and noted in the trace, and the selection is read back from the
        /// selected view before OK as always. At OK it stays fatal: there it means the selection really is empty.
        /// </summary>
        internal static void CheckNoMessage(uint pid, bool atOk = false, OkWarning okWarning = null)
        {
            foreach (var d in Win.Dialogs(pid))
            {
                // IT-952: a window closed since the list was taken (the chooser, once the warning at OK was answered,
                // reads as an untitled box with no text: a dialog test caught it taken for a message)
                if (!Native.IsWindow(d)) continue;
                if (IsSearchDialog(d) || IsIyun(d) || IsChooser(d)) continue;
                // IT-952: the warning already answered at OK, while it is still closing
                if (okWarning != null && d == okWarning.Box) continue;
                // Measured: the "הקובץ נשמר" box of an earlier save can still appear after SaveVia returned. Harmless.
                if (Win.DialogMessage(d).Contains("הקובץ נשמר")) { Dismiss(d); continue; }
                string fatal = FatalText(d);
                if (fatal != null) throw new FatalDialogError(fatal);
                var t = LastChooser;
                // IT-952: at OK, the one "בחר במאגר אחד לפחות" of Responsa 31 and 33 when the selected view had listed every
                // database (AcceptAtOkWarning): answered by its own button and noted; the caller still needs the chooser to close
                if (atOk && okWarning != null && okWarning.Box == Z && AcceptAtOkWarning(Win.DialogMessage(d), okWarning.ViewListedAll))
                {
                    okWarning.Box = d;
                    Dismiss(d);
                    if (t != null) t.Answered.Add("at OK");
                    Thread.Sleep(300);
                    continue;
                }
                if (!atOk && t != null && !t.Finished && IsAtLeastOneWarning(Win.DialogMessage(d)))
                {
                    Dismiss(d);
                    t.Answered.Add(t.Step);
                    Thread.Sleep(300);
                    continue;
                }
                // IT-945: the step that got the message (a pilot's Responsa 33 said "בחר במאגר אחד לפחות" at an unknown step)
                var tr = LastChooser;
                throw new StuckError("Responsa showed '" + Win.Text(d) + "': " + Win.DialogMessage(d) + " while the books were selected"
                    + (tr != null && !tr.Finished ? " (" + tr.Step + ")" : ""));
            }
        }

        /// <summary>
        /// IT-945: what one use of the database chooser saw, for errors, `scope_warning` and `doctor`: the step it reached
        /// (or that got a message), the top-level database names with their tree images before and after, the "בחר הכל"
        /// button (id, label, enabled, state, before and after its press) and what Responsa's own "selected" view
        /// listed. Database names, images and button labels only, never a book's text.
        /// </summary>
        public sealed class ChooserTrace
        {
            public string Operation, Step = "opening the chooser", Before, After, SelectAll, SelectedView, Result;
            public bool Finished;
            public bool WarnedAtOk;   // IT-952: "בחר במאגר אחד לפחות" at OK was answered as allowed, and the chooser closed
            public readonly List<string> Answered = new List<string>();   // steps after which "בחר במאגר אחד לפחות" was answered
            public ChooserTrace(string operation) { Operation = operation; }
            public string Report()
            {
                var p = new List<string> { Version + ", " + Operation, "step: " + Step };
                if (Answered.Count > 0) p.Add("answered 'בחר במאגר אחד לפחות' " + string.Join(", ", Answered.Select(s => "(" + s + ")").ToArray()));
                if (Before != null) p.Add("top-level nodes before (name:image): " + Before);
                if (After != null) p.Add("images after: " + After);
                if (SelectAll != null) p.Add("'בחר הכל': " + SelectAll);
                if (SelectedView != null) p.Add("selected view: " + SelectedView);
                if (Result != null) p.Add("result: " + Result);
                return string.Join("; ", p.ToArray());
            }
        }
        /// <summary>IT-945: the last chooser use (kept after the instance is restarted), for `doctor`.</summary>
        public static ChooserTrace LastChooser;

        /// <summary>IT-945: a chooser step failed; the message carries the trace (ChooserTrace.Report).</summary>
        internal sealed class ChooserError : StuckError
        {
            public readonly string Problem;
            public ChooserError(string problem, ChooserTrace trace) : base(problem + " [chooser: " + trace.Report() + "]") { Problem = problem; }
        }

        /// <summary>IT-945: "name:image" of every top-level node, for the trace (images only with names = false).</summary>
        internal static string Nodes(IEnumerable<KeyValuePair<string, int>> nodes, bool names)
        {
            return string.Join(names ? ", " : ",", nodes.Select(n => names ? n.Key + ":" + n.Value : n.Value.ToString()).ToArray());
        }
        static List<KeyValuePair<string, int>> TopNodes(RemoteTree t)
        {
            return t.Children(Z).Select(i => { int img; string s = t.Text(i, out img); return new KeyValuePair<string, int>(s, img); }).ToList();
        }
        /// <summary>IT-945: a button's id, label, enabled and BM_GETSTATE, for the trace.</summary>
        static string ButtonInfo(IntPtr b)
        {
            if (b == Z || !Native.IsWindow(b)) return "gone";
            return "id " + Native.GetDlgCtrlID(b) + " '" + Win.Text(b).Replace("&", "").Trim() + "' " + (Native.IsWindowEnabled(b) ? "enabled" : "disabled")
                + ", state 0x" + ((long)Win.Send(b, Native.BM_GETSTATE, 0, 0)).ToString("X");
        }

        /// <summary>
        /// IT-945: compares Responsa's own "selected" view ("רשימת המאגרים שנבחרו", what OK will apply) with the full
        /// tree's top-level names. Null when every name is listed, all with one image that is not Responsa 29's
        /// "partly"; otherwise what differs. A pilot's Responsa 33 showed every node with the "selected" image and still
        /// said at OK that nothing was selected: the image alone is not proof.
        /// </summary>
        internal static string CompareSelectedView(IList<string> full, IList<KeyValuePair<string, int>> listed)
        {
            if (full.Count == 0) return "the database tree had no top-level nodes";
            var missing = full.Where(n => !listed.Any(l => l.Key == n)).ToList();
            if (missing.Count > 0)
                return "Responsa's selected view lists " + listed.Count + " of " + full.Count + " databases (not listed: "
                    + string.Join(", ", missing.Take(8).ToArray()) + (missing.Count > 8 ? ", ..." : "") + ")";
            var images = listed.Select(l => l.Value).Distinct().ToList();
            if (images.Count > 1 || images[0] == RemoteTree.Partly)
                return "Responsa's selected view lists every database, but not all fully selected (images " + Nodes(listed, false) + ")";
            return null;
        }
        /// <summary>IT-945: switches the chooser to its selected view and reads its top-level nodes (it stays there).</summary>
        static List<KeyValuePair<string, int>> ReadSelectedView(IntPtr page, RemoteTree tree, IList<string> full, ChooserTrace tr)
        {
            Win.Press(page, Ids.DbSelectedView);
            WaitView(page, true);
            var listed = TopNodes(tree);
            tr.SelectedView = listed.Count + " of " + full.Count + " listed" + (listed.Count > 0 ? ", images " + Nodes(listed, false) : "");
            return listed;
        }

        /// <summary>
        /// Opens the database chooser on its "עץ מקורות" page (sheet: the chooser window). Late message boxes of an
        /// earlier call are answered first (see SelectBooks).
        /// </summary>
        static IntPtr OpenChooser(uint pid, out IntPtr sheet)
        {
            // Measured: a message box of an earlier call can appear late ("לא נמצאה כל תוצאה!" after a failed open_text,
            // "הקובץ נשמר" after a save). Before anything is changed, such boxes are answered by their own button, as
            // Search does; an internal error or a box without a known button still throws (Dismiss).
            foreach (var d in Win.Dialogs(pid))
                if (!IsSearchDialog(d) && !IsIyun(d) && !IsChooser(d) && Win.Text(d).Length > 0) Dismiss(d);
            IntPtr adv = OpenAdvanced(pid);
            sheet = Win.Dialogs(pid).FirstOrDefault(IsChooser);
            if (sheet == Z) { Need(adv, Ids.Databases, "advanced search window"); Win.Press(adv, Ids.Databases); sheet = WaitDialog(pid, IsChooser, 10000); }
            if (sheet == Z) throw new StuckError("the Responsa database chooser did not open");
            IntPtr page = TreePage(sheet);
            if (page == Z) { Win.Send(sheet, Native.PSM_SETCURSEL, 0, 0); Thread.Sleep(600); page = TreePage(sheet); }
            if (page == Z) throw new StuckError("the 'עץ מקורות' page of the database chooser did not open");
            foreach (int id in new[] { Ids.DbTree, Ids.DbSelectedView, Ids.DbReset, Ids.DbTitle, Ids.DbOk }) Need(page, id, "database chooser");
            return page;
        }

        /// <summary>
        /// Presses the chooser's OK and waits for it to close, with no message shown. IT-952: `ok` (null: none) allows
        /// the one "בחר במאגר אחד לפחות" of AcceptAtOkWarning; returns whether it was answered.
        /// </summary>
        static bool ApplyChooser(uint pid, IntPtr sheet, IntPtr page, OkWarning ok = null)
        {
            Win.Press(page, Ids.DbOk);
            return WaitChooserClosed(pid, sheet, ok);
        }

        /// <summary>
        /// IT-952: after OK, waits up to 8 s for the chooser (sheet) to close. Any message is a StuckError, except the one
        /// warning `ok` allows. A chooser still open after that warning was answered is a failure: the selection was not
        /// shown to be applied, and nothing else (Cancel, another OK) is tried. Internal for the dialog test.
        /// </summary>
        internal static bool WaitChooserClosed(uint pid, IntPtr sheet, OkWarning ok)
        {
            var sw = Stopwatch.StartNew();
            while (Native.IsWindow(sheet) && Native.IsWindowVisible(sheet) && sw.ElapsedMilliseconds < 8000) { Thread.Sleep(150); CheckNoMessage(pid, true, ok); }
            bool answered = ok != null && ok.Answered;
            if (Native.IsWindow(sheet) && Native.IsWindowVisible(sheet))
                throw new StuckError("the database chooser did not close" + (answered ? " after Responsa's 'בחר במאגר אחד לפחות' at OK was answered" : ""));
            Thread.Sleep(200);
            CheckNoMessage(pid, true, ok);
            return answered;
        }

        /// <summary>Closes the chooser without applying it (Cancel), if it is still open.</summary>
        static void CancelChooser(IntPtr sheet, IntPtr page)
        {
            if (!(Native.IsWindow(sheet) && Native.IsWindowVisible(sheet) && Native.IsWindow(page))) return;
            Win.Press(page, Ids.DbCancel);
            var sw = Stopwatch.StartNew();
            while (Native.IsWindow(sheet) && Native.IsWindowVisible(sheet) && sw.ElapsedMilliseconds < 5000) Thread.Sleep(150);
        }

        /// <summary>
        /// IT-892: makes the instance's database selection "everything": every top-level node of the database tree
        /// selected, then OK. A new instance reads the selection saved in Responsa's data folder, which is the user's
        /// own (books chosen in their Responsa), and "חיפוש בכל המאגרים" does not lift it (measured, IT-789). The chooser's
        /// OK changes the instance's memory only: Responsa saves the selection on a normal exit, and the tool's instance
        /// never exits normally (TerminateProcess). Measured on Responsa 29 by hashing the data folder: the selection file
        /// (DATA\responsahgb.029) keeps its bytes and time, and Responsa.ini's [Hagbala] part does not change. Returns how
        /// many top-level nodes were not fully selected (0: nothing was changed, and the chooser was
        /// cancelled). A node that cannot be selected, or a message, is a StuckError (the instance is restarted).
        /// </summary>
        public static int SelectAllDatabases(uint pid)
        {
            var tr = new ChooserTrace("select every database");
            LastChooser = tr;
            IntPtr sheet = Z, page = Z;
            bool done = false;
            try
            {
                page = OpenChooser(pid, out sheet);
                tr.Step = "switching to the full tree";
                if (SelectedView(page)) { Win.Press(page, Ids.DbSelectedView); WaitView(page, false); }
                int changed;
                ViewCheck check;
                using (var tree = new RemoteTree(Win.Kid(page, Ids.DbTree)))
                {
                    tr.Step = "reading the tree";
                    WaitTree(tree, t => t.Count > 0, "show its tree");
                    var before = TopNodes(tree);
                    var names = before.Select(n => n.Key).ToList();
                    tr.Before = Nodes(before, true);
                    changed = before.Count(n => n.Value != RemoteTree.Selected);
                    // The chooser's own "בחר הכל", found by its label (one press; clicking 20 nodes took 8 s on 29).
                    var all = Win.Buttons(page).Where(k => k.Value == "בחר הכל").ToList();
                    tr.SelectAll = all.Count == 1 ? ButtonInfo(all[0].Key) : all.Count + " buttons with this label (not pressed)";
                    if (changed == 0)
                    {
                        // IT-945: "already everything" by the images is checked in the selected view before it is believed
                        tr.Step = "checking the selected view (the tree showed every database selected)";
                        check = TryReadSelectedView(page, tree, names, tr);
                        if (check.Diff == null)
                        {
                            tr.Result = "already every database" + (check.Read ? "" : " (by the tree images only)");
                            tr.Finished = true;
                            return 0;   // nothing changed: Cancel (finally)
                        }
                        changed = ClickMissing(pid, page, tree, names, check, tr);
                    }
                    else
                    {
                        if (all.Count == 1)
                        {
                            tr.Step = "after 'בחר הכל'";
                            Win.PressButton(all[0].Key);
                            var sw = Stopwatch.StartNew();
                            while (sw.ElapsedMilliseconds < 3000 && !tree.Children(Z).All(i => tree.Image(i) == RemoteTree.Selected)) Thread.Sleep(100);
                            tr.SelectAll += "; after the press: " + ButtonInfo(all[0].Key);
                            tr.After = Nodes(TopNodes(tree), false);
                            CheckNoMessage(pid);
                        }
                        // Without that button, or if it did not select everything, every top-level node is clicked.
                        tr.Step = "after clicking a database node";
                        foreach (var item in tree.Children(Z))
                        {
                            if (tree.Image(item) == RemoteTree.Selected) continue;
                            SelectItem(tree, item);
                            CheckNoMessage(pid);
                        }
                        WaitTree(tree, t => t.Children(Z).All(i => t.Image(i) == RemoteTree.Selected), "select every database");
                        tr.After = Nodes(TopNodes(tree), false);
                        tr.Step = "checking the selected view";
                        check = TryReadSelectedView(page, tree, names, tr);
                        if (check.Diff != null) ClickMissing(pid, page, tree, names, check, tr);
                    }
                }
                // IT-952: the view listed every database (ClickMissing throws otherwise), when it could be read at all
                bool listedAll = check.Read;
                // IT-952: OK from the full tree, as a person presses it (a pilot's Responsa 33 gave no warning so) and as
                // before IT-945; the tool was pressing it in the selected view, where 31 and 33 warned
                if (SelectedView(page))
                {
                    tr.Step = "back to the full tree before OK";
                    Win.Press(page, Ids.DbSelectedView);
                    WaitView(page, false);
                    CheckNoMessage(pid);
                }
                tr.Step = "at OK";
                var ok = new OkWarning { ViewListedAll = listedAll };
                bool warned = ApplyChooser(pid, sheet, page, ok);
                done = true;
                tr.WarnedAtOk = warned;
                tr.Result = "every database selected (" + changed + " changed)" + (check.Read ? "" : "; the selected view could not be read")
                    + (warned ? "; Responsa said 'בחר במאגר אחד לפחות' at OK although its selected view listed every database: answered, and the chooser closed" : "");
                tr.Finished = true;
                return changed;
            }
            catch (SearchWindowError) { throw; }   // IT-944: the search window, not the chooser
            catch (ChooserError) { throw; }
            catch (StuckError e) { tr.Result = "failed"; throw new ChooserError(e.Message, tr); }
            finally { if (!done && page != Z) CancelChooser(sheet, page); }
        }

        /// <summary>IT-945: what the selected view showed: the difference (null: every database), the names it did not
        /// list, and whether it could be read at all.</summary>
        internal sealed class ViewCheck { public string Diff; public List<string> Missing = new List<string>(); public bool Read; }

        /// <summary>
        /// IT-945: reads the selected view (ReadSelectedView). A view that does not switch on this version (its title was
        /// measured on 29 only) is noted in the trace and gives no difference with Read false: the caller keeps the
        /// image check, as before IT-945. Leaves the chooser in the selected view when it switched.
        /// </summary>
        static ViewCheck TryReadSelectedView(IntPtr page, RemoteTree tree, IList<string> names, ChooserTrace tr)
        {
            var r = new ViewCheck();
            try
            {
                var listed = ReadSelectedView(page, tree, names, tr);
                r.Read = true;
                r.Diff = CompareSelectedView(names, listed);
                r.Missing = names.Where(n => !listed.Any(l => l.Key == n)).ToList();
            }
            catch (StuckError e)
            {
                if (!e.Message.Contains("did not switch its view")) throw;
                tr.SelectedView = "could not be read on this version (its title '" + Short(Win.Text(Win.Kid(page, Ids.DbTitle))) + "' did not change as on 29)";
            }
            return r;
        }

        /// <summary>
        /// IT-945: the selected view did not list databases that the tree images called selected. Back in the full tree,
        /// each of them is clicked once, without waiting for an image (on such a version the image is what misled), and
        /// the selected view is read again. Anything still not as asked, or nothing to click (a database listed but not
        /// fully selected): a ChooserError, so OK is never pressed on a selection known to be incomplete. Returns how
        /// many nodes were clicked; leaves the chooser in the selected view.
        /// </summary>
        static int ClickMissing(uint pid, IntPtr page, RemoteTree tree, IList<string> names, ViewCheck check, ChooserTrace tr)
        {
            if (check.Missing.Count == 0) throw new ChooserError(check.Diff, tr);
            tr.Step = "clicking the databases the selected view did not list";
            string first = tr.SelectedView;
            Win.Press(page, Ids.DbSelectedView); WaitView(page, false);
            WaitTree(tree, t => t.Count > 0, "show its tree");
            int clicked = 0;
            foreach (var item in tree.Children(Z))
            {
                if (!check.Missing.Contains(tree.Text(item))) continue;
                tree.Click(item);
                Thread.Sleep(400);
                CheckNoMessage(pid);
                clicked++;
            }
            tr.After = Nodes(TopNodes(tree), false) + " (after clicking " + clicked + " node(s) again)";
            tr.Step = "checking the selected view again";
            var listed = ReadSelectedView(page, tree, names, tr);
            tr.SelectedView = "first " + first + "; then " + tr.SelectedView;
            string again = CompareSelectedView(names, listed);
            if (again != null) throw new ChooserError(again + " (also after clicking those databases again)", tr);
            return clicked;
        }

        /// <summary>IT-892: clicks one tree item until it shows as selected (as Toggle, without a book path).</summary>
        static void SelectItem(RemoteTree t, IntPtr item)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (t.Image(item) == RemoteTree.Selected) return;
                t.Click(item);
                var sw = Stopwatch.StartNew();
                while (t.Image(item) != RemoteTree.Selected && sw.ElapsedMilliseconds < 1500) Thread.Sleep(100);
            }
            if (t.Image(item) != RemoteTree.Selected) throw new StuckError("could not select '" + t.Text(item) + "' in Responsa's database chooser");
        }

        /// <summary>
        /// IT-789: selects exactly the named books in the instance's database chooser and confirms it. `changing` is called
        /// just before the instance's selection is first changed (a name error leaves it untouched). Returns the selected
        /// nodes as Responsa's "selected" view shows them, and notes on names taken from several places. Throws ToolError
        /// for a name that matches nothing or several places, StuckError if the selection could not be made or read back
        /// as asked (the caller then restarts the instance, which drops whatever was selected).
        /// IT-945: every step is traced (LastChooser); a StuckError leaves as a ChooserError that carries the trace.
        /// </summary>
        public static BookSelection SelectBooks(uint pid, IList<string> entries, BookIndexCache cache, Action changing)
        {
            var tr = new ChooserTrace("select books");   // IT-945
            LastChooser = tr;
            IntPtr sheet = Z, page = Z;
            bool done = false;
            try
            {
                page = OpenChooser(pid, out sheet);
                tr.Step = "switching to the full tree";
                if (SelectedView(page)) { Win.Press(page, Ids.DbSelectedView); WaitView(page, false); }
                List<BookNode> asked, shown; List<string> notes;
                using (var tree = new RemoteTree(Win.Kid(page, Ids.DbTree)))
                {
                    tr.Step = "finding the books in the tree";
                    var live = new LiveBookTree(tree, cache);
                    try { asked = BookMatch.ResolveAll(live, entries, out notes); }
                    catch (BookTreeChanged) { cache.Top = null; asked = BookMatch.ResolveAll(live, entries, out notes); }
                    tr.Before = Nodes(TopNodes(tree), true);

                    changing();
                    tr.Step = "after 'התחל שוב'";
                    Win.Press(page, Ids.DbReset);
                    WaitTree(tree, t => t.Count > 0 && t.Children(IntPtr.Zero).All(i => t.Image(i) == RemoteTree.NotSelected), "clear the selection");
                    Thread.Sleep(300);   // IT-945: a "select at least one" warning of a version that warns on an empty selection
                    CheckNoMessage(pid);
                    tr.After = Nodes(TopNodes(tree), false);
                    tr.Step = "after clicking a book";
                    foreach (var n in asked) Toggle(tree, n);
                    CheckNoMessage(pid);
                }
                // Read back what is selected, from Responsa's own "selected" view.
                tr.Step = "reading the selected view";
                Win.Press(page, Ids.DbSelectedView);
                WaitView(page, true);
                CheckNoMessage(pid);
                using (var tree = new RemoteTree(Win.Kid(page, Ids.DbTree))) shown = ReadSelected(tree, asked);
                tr.SelectedView = shown.Count + " node(s) listed";
                string diff = BookMatch.Compare(asked, shown);
                if (diff != null) throw new StuckError("Responsa did not select the books as asked (" + diff + ")");

                tr.Step = "at OK";
                ApplyChooser(pid, sheet, page);
                done = true;
                tr.Result = "the books selected";
                tr.Finished = true;
                return new BookSelection { Nodes = shown, Notes = notes };
            }
            catch (BookTreeChanged) { cache.Top = null; throw; }   // read the tree names again next time
            catch (SearchWindowError) { throw; }                    // IT-944: the search window, not the chooser
            catch (StuckError e) { tr.Result = "failed"; throw new ChooserError(e.Message, tr); }   // IT-945: with the trace
            finally
            {
                // A name error (or anything before OK): close the chooser without applying it.
                if (!done && page != Z) CancelChooser(sheet, page);
            }
        }

        static void WaitView(IntPtr page, bool selected)
        {
            var sw = Stopwatch.StartNew();
            while (SelectedView(page) != selected && sw.ElapsedMilliseconds < 5000) Thread.Sleep(100);
            if (SelectedView(page) != selected) throw new StuckError("the database chooser did not switch its view");
            Thread.Sleep(300);
        }

        static void WaitTree(RemoteTree t, Func<RemoteTree, bool> ok, string what)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 15000) { if (ok(t)) return; Thread.Sleep(150); }
            throw new StuckError("Responsa's database chooser did not " + what);
        }

        /// <summary>Selects one node: found by its position, checked by name, clicked unless already selected, verified.</summary>
        static void Toggle(RemoteTree t, BookNode n)
        {
            IntPtr item = t.At(n.Path);
            if (item == IntPtr.Zero || t.Text(item) != n.Name) throw new BookTreeChanged();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (t.Image(item) == RemoteTree.Selected) return;
                t.Click(item);
                var sw = Stopwatch.StartNew();
                while (t.Image(item) != RemoteTree.Selected && sw.ElapsedMilliseconds < 1500) Thread.Sleep(100);
            }
            if (t.Image(item) != RemoteTree.Selected) throw new StuckError("could not select '" + n.Display + "' in Responsa's database chooser");
        }

        /// <summary>
        /// Walks the "selected" view: a node with image Selected is taken whole; a partly selected one is opened. Its nodes
        /// are mapped back to positions in the full tree through the asked nodes' names (the view keeps only the selected
        /// branches, so positions differ); a node no asked path explains gets a negative position, so it never matches.
        /// </summary>
        static List<BookNode> ReadSelected(RemoteTree t, List<BookNode> asked)
        {
            var shown = new List<BookNode>();
            int unknown = 0;
            Action<IntPtr, string[], int> walk = null;
            walk = delegate (IntPtr parent, string[] names, int depth)
            {
                if (parent != IntPtr.Zero) t.Expand(parent);
                foreach (var k in t.Children(parent))
                {
                    int img; string text = t.Text(k, out img);
                    var path = names.Concat(new[] { text }).ToArray();
                    if (img == RemoteTree.Selected || depth >= 6)
                    {
                        // same names as an asked node, or as an ancestor of one: that node's position
                        var m = asked.FirstOrDefault(a => a.Names.Length >= path.Length && a.Names.Take(path.Length).SequenceEqual(path));
                        int[] pos = m != null ? m.Path.Take(path.Length).ToArray() : new[] { -(++unknown) };
                        shown.Add(new BookNode { Path = pos, Names = path });
                    }
                    else if (img == RemoteTree.Partly) walk(k, path, depth + 1);
                }
            };
            walk(IntPtr.Zero, new string[0], 0);
            return shown;
        }

        // ------------------------------------------------------------------ saving
        /// <summary>
        /// Marks results [from..to] of a results window (clearing earlier marks) and saves the marked ones.
        /// IT-793 (measured on Responsa 29): in "סימון טווח תוצאות", "סמן" (1620), "בטל סימון" (1061) and "הפוך סימון"
        /// (1062) are auto radio buttons; the chosen action is applied to From..To only by "אישור" (1). A WM_COMMAND to a
        /// radio does not check it, so the old "unmark" press left "סמן" chosen and marks of earlier saves stayed. Unmark
        /// acts only on its range and marks persist in the window between saves. So: unmark 1..total, then mark from..to,
        /// each as its own dialog closed by "אישור". Tools.Page then checks the saved file (SaveParse.CheckRange).
        /// </summary>
        public static string SaveResultRange(uint pid, IntPtr window, int total, int from, int to, string path)
        {
            if (!Owned(pid, window)) throw new WindowGone();
            Activate(pid, window);
            // The dialog and the save act on the active MDI child; never mark or save another search's window.
            if (Win.Send(MdiClient(pid), Native.WM_MDIGETACTIVE, 0, 0) != window) throw new StuckError("the Responsa results window could not be made active");
            ApplyRange(pid, 1, total, Ids.RangeUnmark);
            ApplyRange(pid, from, to, Ids.RangeMark);
            if (Win.Send(MdiClient(pid), Native.WM_MDIGETACTIVE, 0, 0) != window) throw new StuckError("the Responsa results window is no longer the active one");
            return SaveVia(pid, Ids.ResultsSaveCmd, path, null);   // results saves are not counted (IT-933)
        }

        /// <summary>
        /// IT-793: one use of "סימון טווח תוצאות": opens it, fills From/To, chooses the action radio by BM_CLICK, reads
        /// all of it back, and applies it with "אישור". Anything not as set, or a dialog that does not close, is a
        /// StuckError (the instance is restarted, which drops every mark).
        /// </summary>
        static void ApplyRange(uint pid, int from, int to, int action)
        {
            IntPtr r = Win.Dialogs(pid).FirstOrDefault(d => Win.Text(d).Contains("סימון טווח"));
            Resolved how = null;
            if (r == Z) { how = MenuCommands.Resolve(pid, Ids.MarkRangeCmd); Command(pid, how.Id); r = WaitTitle(pid, "סימון טווח", 10000); }
            if (r == Z) throw new StuckError("the Responsa range-marking window did not open (command " + (how != null ? how.How : "?") + ")");
            foreach (int id in new[] { Ids.RangeFrom, Ids.RangeTo, Ids.RangeMark, Ids.RangeUnmark, Ids.RangeInvert }) Need(r, id, "range-marking window");
            Win.SetText(Win.Kid(r, Ids.RangeFrom), from.ToString());
            Win.SetText(Win.Kid(r, Ids.RangeTo), to.ToString());
            Win.Click(Win.Kid(r, action));
            int[] radios = { Ids.RangeMark, Ids.RangeUnmark, Ids.RangeInvert };
            Func<bool> set = () =>
                Win.Text(Win.Kid(r, Ids.RangeFrom)).Trim() == from.ToString() && Win.Text(Win.Kid(r, Ids.RangeTo)).Trim() == to.ToString()
                && radios.All(id => (long)Win.Send(Win.Kid(r, id), Native.BM_GETCHECK, 0, 0) == (id == action ? 1 : 0));
            var sw = Stopwatch.StartNew();
            while (!set() && sw.ElapsedMilliseconds < 3000) Thread.Sleep(100);
            if (!set()) throw new StuckError("the Responsa range-marking window did not take the range " + from + "-" + to);
            Win.Press(r, Ids.RangeOk);
            sw.Restart();
            while (Native.IsWindow(r) && Native.IsWindowVisible(r) && sw.ElapsedMilliseconds < 15000) Thread.Sleep(100);
            if (Native.IsWindow(r) && Native.IsWindowVisible(r)) throw new StuckError("the Responsa range-marking window did not close");
            foreach (var d in Win.Dialogs(pid))
            {
                if (IsSearchDialog(d) || IsIyun(d)) continue;
                // As in CheckNoMessage: the "הקובץ נשמר" box of an earlier save can come late. Harmless.
                if (Win.DialogMessage(d).Contains("הקובץ נשמר")) { Dismiss(d); continue; }
                // Any other message after "אישור" (none was seen when measuring): the marks are unknown.
                string fatal = FatalText(d);
                if (fatal != null) throw new FatalDialogError(fatal);
                throw new StuckError("Responsa showed '" + Win.Text(d) + "': " + Win.DialogMessage(d) + " while marking results");
            }
        }

        /// <summary>
        /// IT-892: saves the whole text of an open_text window. As SaveResultRange does, the save is sent only while that
        /// window is the active one, so the Save command never goes to another window (e.g. one an earlier search left).
        /// </summary>
        public static string SaveText(uint pid, IntPtr window, string path, Func<string> beforeRetry)
        {
            Activate(pid, window);
            if (Win.Send(MdiClient(pid), Native.WM_MDIGETACTIVE, 0, 0) != window)
                throw new StuckError("the Responsa text window could not be made active. Windows of the private instance: " + DescribeWindows(pid));
            return SaveVia(pid, Ids.TextSaveAllCmd, path, beforeRetry);
        }

        // ------------------------------------------------------------------ IT-933: saving a text page by page
        /// <summary>
        /// IT-933: where the text view of an open_text window is scrolled. Measured on Responsa 29: the view is the MDI
        /// child's descendant with its own vertical scroll bar; nPos is the first line shown and nMax the last first-line
        /// it can reach (nPage is 0), so the window shows the end of the text when Pos &gt;= Max. IT-949 (measured on 29): a
        /// text that fits the window has Max 1 and cannot be scrolled at all (SaveParse.EndReached), not Max 0.
        /// IT-949: a standard scroll bar (nPage &gt; 0, the lines shown) has nMax as the last line of the text, so the last
        /// first-line it can reach is nMax - nPage + 1 (never below nMin), and Pos never reaches Max. Pilots on Responsa 31
        /// and 34 got "stopped scrolling" for a complete short text; that is the suspected cause (not measured there).
        /// `Last` is the last first-line for both kinds; every end check and size estimate uses it, never Max.
        /// </summary>
        public sealed class TextScroll
        {
            public IntPtr View; public int Min, Pos, Max, Page;
            /// <summary>The last first-line the view can reach: Max on a bar with nPage 0 (Responsa 29), else Max - Page + 1.</summary>
            public int Last { get { return Page > 0 ? Math.Max(Min, Max - Page + 1) : Max; } }
            public bool AtEnd { get { return Pos >= Last; } }
            /// <summary>The raw values, for diagnostics (numbers only, no text).</summary>
            public string Report() { return "nMin " + Min + ", nMax " + Max + ", nPage " + Page + ", nPos " + Pos + " (last first-line " + Last + (AtEnd ? ", at the end" : "") + ")"; }
        }

        public static TextScroll ReadScroll(IntPtr view)
        {
            if (view == Z || !Native.IsWindow(view)) return null;
            var si = new Native.SCROLLINFO { cbSize = 28, fMask = 0x17 };   // SIF_ALL
            if (!Native.GetScrollInfo(view, Native.SB_VERT, ref si)) return null;
            return new TextScroll { View = view, Min = si.nMin, Pos = si.nPos, Max = si.nMax, Page = (int)Math.Min(si.nPage, (uint)int.MaxValue) };
        }

        /// <summary>IT-933: the text view of a text window (the largest descendant with WS_VSCROLL), or zero.</summary>
        public static IntPtr TextView(uint pid, IntPtr window)
        {
            if (!Owned(pid, window)) throw new WindowGone();
            IntPtr best = Z; long area = -1;
            foreach (var k in Win.Kids(window))
            {
                if ((Native.GetWindowLong(k, Native.GWL_STYLE) & Native.WS_VSCROLL) == 0 || !Native.IsWindowVisible(k)) continue;
                var r = Win.Rect(k); long a = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
                if (a > area) { area = a; best = k; }
            }
            return best;
        }

        /// <summary>
        /// IT-933: maximizes the text window inside the private instance, so one "חלון" save holds more of the text
        /// (measured on 29: 2,647 instead of 1,935 chars of the same text). Nothing of it is saved by Responsa: the tool
        /// never exits its instance normally.
        /// </summary>
        public static void MaximizeText(uint pid, IntPtr window)
        {
            if (!Owned(pid, window)) throw new WindowGone();
            Win.Send(MdiClient(pid), Native.WM_MDIMAXIMIZE, window.ToInt64(), 0);
            Thread.Sleep(500);
        }

        /// <summary>
        /// IT-933: saves only the part of the text the window shows ("שמור → חלון"). As SaveText does, only while that
        /// window is the active one.
        /// </summary>
        public static string SaveTextWindow(uint pid, IntPtr window, string path, Func<string> beforeRetry)
        {
            Activate(pid, window);
            if (Win.Send(MdiClient(pid), Native.WM_MDIGETACTIVE, 0, 0) != window)
                throw new StuckError("the Responsa text window could not be made active. Windows of the private instance: " + DescribeWindows(pid));
            return SaveVia(pid, Ids.TextSaveWindowCmd, path, beforeRetry);
        }

        /// <summary>
        /// IT-933: scrolls the text view one page down (nothing is saved) and returns where it is now. Measured on 29:
        /// a page moves by the lines the window shows, so the next "חלון" save starts where the last one ended (or
        /// repeats its last, partly shown line); at the end, the view stops at its last first-line (TextScroll.Last; Max on
        /// 29) and the last save overlaps.
        /// </summary>
        public static TextScroll PageDown(uint pid, IntPtr window, IntPtr view)
        {
            if (!Owned(pid, window)) throw new WindowGone();
            var before = ReadScroll(view);
            if (before == null) return null;
            Native.PostMessage(view, Native.WM_VSCROLL, (IntPtr)Native.SB_PAGEDOWN, Z);
            var sw = Stopwatch.StartNew();
            TextScroll now = before;
            while (sw.ElapsedMilliseconds < 3000)
            {
                Thread.Sleep(150);
                now = ReadScroll(view);
                if (now == null || now.Pos != before.Pos) break;
            }
            Thread.Sleep(300);   // let it repaint before the next save
            return ReadScroll(view) ?? now;
        }

        /// <summary>IT-933: scrolls the text view back to its first line (nothing is saved); returns where it is now.</summary>
        public static TextScroll ScrollTop(uint pid, IntPtr window, IntPtr view)
        {
            if (!Owned(pid, window)) throw new WindowGone();
            Native.PostMessage(view, Native.WM_VSCROLL, (IntPtr)Native.SB_TOP, Z);
            var sw = Stopwatch.StartNew();
            TextScroll now = ReadScroll(view);
            while (now != null && now.Pos != 0 && sw.ElapsedMilliseconds < 3000) { Thread.Sleep(150); now = ReadScroll(view); }
            Thread.Sleep(300);
            return ReadScroll(view) ?? now;
        }

        /// <summary>True when no process has the file open (it can be opened with no sharing).</summary>
        static bool Closed(string path)
        {
            try { using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) return true; }
            catch (IOException) { return false; }
        }

        /// <summary>IT-827: "Responsa 34.0.0.0", set when the instance starts; named in errors of steps measured on 29.</summary>
        public static string Version = "Responsa (version unknown)";
        /// <summary>IT-827: how the last save went (dialog kind, type, method), for `doctor`.</summary>
        public static string LastSave;

        // IT-871 (measurement): with RESPONSA_MCP_SAVE_TRACE set to a file path, every save step is appended there.
        static readonly string TracePath = Environment.GetEnvironmentVariable("RESPONSA_MCP_SAVE_TRACE");
        static readonly Stopwatch TraceClock = Stopwatch.StartNew();
        public static void Trace(string what)
        {
            if (string.IsNullOrEmpty(TracePath)) return;
            try { File.AppendAllText(TracePath, string.Format("{0:HH:mm:ss.fff} +{1,8} {2}" + Environment.NewLine, DateTime.Now, TraceClock.ElapsedMilliseconds, what), System.Text.Encoding.UTF8); } catch { }
        }
        static string FileState(string path)
        {
            try
            {
                if (!File.Exists(path)) return "absent";
                var fi = new FileInfo(path);
                return "present " + fi.Length + " B, created " + fi.CreationTime.ToString("HH:mm:ss.fff") + ", written " + fi.LastWriteTime.ToString("HH:mm:ss.fff");   // never opened here: Responsa may be writing it
            }
            catch (Exception e) { return "unknown (" + e.Message + ")"; }
        }

        /// <summary>
        /// A window that looks like a Save As window that is still being built: an item-dialog view, or an Edit in a
        /// combo box. It is waited for, never answered like a message box.
        /// </summary>
        static bool LooksLikeFileDialog(IntPtr d)
        {
            return Win.Kids(d).Any(k => Win.Class(k) == "DUIViewWndClassName" || (Win.Class(k) == "Edit" && Win.Class(Native.GetParent(k)).StartsWith("ComboBox")));
        }

        /// <summary>IT-934: SaveVia with the command found by its menu text (MenuCommands), its errors naming how.</summary>
        public static string SaveVia(uint pid, MenuCommand command, string path, Func<string> beforeRetry)
        {
            // IT-934: the id by the active window's menu text, else the one measured on 29; errors name which
            var how = MenuCommands.Resolve(pid, command);
            try { return SaveVia(pid, how.Id, path, beforeRetry); }
            catch (FatalDialogError) { throw; }
            catch (Responsa430Error) { throw; }
            catch (StuckError e) { throw new StuckError(e.Message + " (save command " + how.How + ")"); }
            catch (WindowGone) { throw; }
            catch (QuotaError) { throw; }
            catch (ToolError e) { throw new ToolError(e.Message + " (save command " + how.How + ")"); }
        }

        /// <summary>
        /// Sends a Save command to the active window, fills the Save As window with path, waits for the file there.
        /// IT-827: a pilot user's Responsa 34 saved to its default name ("respsrch" in its TEMP folder) instead of the
        /// tool's path. Reproduced with a scratch program's item dialog: after its type changes, the dialog resets the
        /// name to its default and then saves with that internal name even while the field shows a path put in with
        /// WM_SETTEXT; a path typed in character by character is taken. So the path is typed first, must stay in the
        /// field before Save is pressed, and the save counts only if the file appears at the tool's own path; a file
        /// elsewhere is never read. If Responsa saved elsewhere, the save is tried once more with WM_SETTEXT (the
        /// method measured on Responsa 29); then it is an error naming the version.
        /// IT-871 (measured on Responsa 29 with RESPONSA_MCP_SAVE_TRACE): saving results 101-102 took Responsa over 6 s
        /// before the file even appeared. The old fixed 6 s "saved elsewhere" then fired and the retry used the same
        /// path: it deleted the file Responsa was still writing, or Responsa found it and asked "קיים כבר קובץ בשם
        /// שבחרת" (and the instance was restarted), or the file was in use (an internal error). Now every round has a
        /// path never used before in this request, nothing here deletes a file, and "elsewhere" needs Responsa to be
        /// idle (SaveOutcome). Returns the path the text was saved to; the caller removes every path of this save
        /// (SavePaths).
        /// IT-937 (finding 12): a first round that saved "elsewhere" may still have been counted against the weekly
        /// text-save quota. So before the second round `beforeRetry` (for text saves: the quota read again) is asked;
        /// a reason it returns stops the save with a QuotaError, and nothing is saved again. Null: no check.
        /// </summary>
        public static string SaveVia(uint pid, int command, string path, Func<string> beforeRetry)
        {
            var rounds = new List<string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int round = 0; round < 2; round++)
            {
                if (round > 0 && beforeRetry != null)
                {
                    string why = beforeRetry();
                    if (why != null) { Trace("round " + round + " not made: " + why); throw new QuotaError(why); }
                }
                string p = round == 0 && !File.Exists(path) ? path : FreshPath(path, used);
                used.Add(p);
                Trace("round " + round + ": command " + command + ", path " + p + " " + FileState(p));
                Command(pid, command);
                string r;
                try { r = FillAndSave(pid, p, round == 0, used); }
                catch (Exception e) { Trace("round " + round + " threw " + e.GetType().Name + ": " + e.Message); throw; }
                finally { rounds.Add(LastSave); LastSave = string.Join("; then ", rounds.ToArray()); }
                if (r != null) return r;
            }
            throw new ToolError(Version + " did not save to the tool's path (it saved under another name, or not at all). " +
                "Nothing was read. Save As window: " + LastSave + ". Please report this with the output of responsa-mcp.exe doctor.");
        }

        /// <summary>
        /// IT-871: a path for another save of the same request: "&lt;name&gt;-2.txt", "-3", ... beside `first`, never one that
        /// exists or was already used (a slow earlier save may still write to it).
        /// </summary>
        public static string FreshPath(string first, ICollection<string> used)
        {
            string dir = Path.GetDirectoryName(first), stem = Path.GetFileNameWithoutExtension(first), ext = Path.GetExtension(first);
            for (int k = 2; ; k++)
            {
                string p = Path.Combine(dir, stem + "-" + k + ext);
                if (!File.Exists(p) && !used.Contains(p)) return p;
            }
        }

        /// <summary>IT-871: every file a save that started at `first` may have written (`first` and its FreshPath names).</summary>
        public static List<string> SavePaths(string first)
        {
            var r = new List<string> { first };
            string dir = Path.GetDirectoryName(first), stem = Path.GetFileNameWithoutExtension(first), ext = Path.GetExtension(first);
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, stem + "-*" + ext))
                {
                    int k; string tail = Path.GetFileNameWithoutExtension(f).Substring(stem.Length + 1);
                    if (int.TryParse(tail, out k) && k >= 2 && tail == k.ToString()) r.Add(f);
                }
            return r;
        }

        /// <summary>IT-871: what the wait after Save has seen so far. SaveOutcome decides from it, so it is tested offline.</summary>
        public sealed class SaveState
        {
            public bool Here;          // a non-empty file at the tool's current path
            public bool Open;          // the Save As window is still shown
            public bool OurBox;        // Responsa's "הקובץ נשמר" box named the tool's current path
            public bool OtherBox;      // a "saved" box that named no path of this save (Responsa saved elsewhere)
            public bool FileClosed;    // nobody has the file open
            public bool Idle;          // Responsa's main window answers at once (it is not busy writing)
            public double SinceClosed = -1, SinceBox = -1, Unchanged;   // seconds; -1: not yet
        }
        public const double QuietSaved = 2, BoxElsewhere = 3, IdleElsewhere = 15;

        /// <summary>
        /// IT-871: "saved", "elsewhere" or "wait". A file and Responsa's box for it: saved (Responsa shows the box only
        /// after writing). Without the box (a version that shows none): saved once Responsa is idle and the file is
        /// closed and unchanged for QuietSaved s. No file: "elsewhere" BoxElsewhere s after a box, or IdleElsewhere s
        /// after the window closed; both only while Responsa is idle, never while it is busy (the slow save of IT-871).
        /// </summary>
        public static string SaveOutcome(SaveState s)
        {
            if (s.Here && s.OurBox) return "saved";
            if (s.Here && !s.Open && s.SinceClosed >= QuietSaved && s.FileClosed && s.Idle && s.Unchanged >= QuietSaved) return "saved";
            if (!s.Here && !s.Open && s.Idle && (s.OurBox || s.OtherBox) && s.SinceBox > BoxElsewhere) return "elsewhere";
            if (!s.Here && !s.Open && s.Idle && s.SinceClosed > IdleElsewhere) return "elsewhere";
            return "wait";
        }

        /// <summary>
        /// IT-871: whether Responsa has finished working on a save. Measured on Responsa 29 (trace of a slow save of
        /// results 101-102): for about 5 s before the file appeared, Responsa used about one full core (0.8-1.3 s of CPU
        /// per second) and hundreds of thousands of I/O operations, while its main window still answered WM_NULL. So it
        /// counts as idle only when its main window answers WM_NULL within 500 ms AND it has used under 20% of a core
        /// for the last QuietMs.
        /// </summary>
        sealed class IdleWatch
        {
            const double BusyShare = 0.2; const long QuietMs = 1000;
            readonly uint pid; readonly Stopwatch clock = Stopwatch.StartNew();
            double lastCpu = -1; long lastAt, quietSince;
            public IdleWatch(uint pid) { this.pid = pid; Sample(); quietSince = 0; }
            void Sample()
            {
                double cpu, io; Activity(pid, out cpu, out io);
                long now = clock.ElapsedMilliseconds;
                // CPU time that cannot be read is not counted (WM_NULL still is)
                if (cpu >= 0 && lastCpu >= 0 && now > lastAt && (cpu - lastCpu) / (now - lastAt) > BusyShare) quietSince = now;
                lastCpu = cpu; lastAt = now;
            }
            public bool Idle()
            {
                Sample();
                IntPtr main = MainWindow(pid), r;
                // the scratch program of the dialog test has no main window: only its CPU counts
                bool answers = main == Z || Native.SendMessageTimeout(main, 0 /* WM_NULL */, Z, Z, 0x0002, 500, out r) != Z;
                if (!answers) quietSince = clock.ElapsedMilliseconds;
                return clock.ElapsedMilliseconds - quietSince >= QuietMs;
            }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr h, out IoCounters c);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
        /// <summary>IT-871: Responsa's CPU time (ms) and I/O operations so far; -1 if they could not be read.</summary>
        static void Activity(uint pid, out double cpuMs, out double ioOps)
        {
            cpuMs = -1; ioOps = -1;
            IntPtr h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED, false, pid);
            if (h == Z) return;
            try
            {
                long c, e, k, u; IoCounters io;
                if (Native.GetProcessTimes(h, out c, out e, out k, out u)) cpuMs = (k + u) / 10000.0;
                if (GetProcessIoCounters(h, out io)) ioOps = io.ReadOps + io.WriteOps + io.OtherOps;
            }
            finally { Native.CloseHandle(h); }
        }

        /// <summary>IT-871: the path a box is about (measured: Responsa titles its "saved" and "exists" boxes with it), or null.</summary>
        public static string BoxPath(string title)
        {
            string t = (title ?? "").Trim();
            return t.Length > 3 && t[1] == ':' && t[2] == '\\' ? t : null;
        }

        /// <summary>For the dialog test: FillAndSave with only `path` used so far.</summary>
        public static string FillAndSave(uint pid, string path, bool typed)
        {
            return FillAndSave(pid, path, typed, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { path });
        }

        /// <summary>
        /// IT-827: the Save As part of SaveVia, for any process `pid` (the offline dialog test drives a scratch program
        /// with it). Waits for the window, lets it settle, chooses the Unicode type, puts `path` in (typed or not) and
        /// checks it held, presses Save once, and waits. Returns the path the file is at; null when the window closed
        /// and no file came (Responsa saved elsewhere). Throws ToolError if Responsa refused with a message,
        /// StuckError if the window was not recognized, did not keep the path, or did not close.
        /// IT-871: Responsa's own "קיים כבר קובץ בשם שבחרת" prompt (measured on 29: buttons הוסף 1056, שכתב 1, עזרה,
        /// ביטול 2; "ביטול" brings the Save As window back) is never answered "הוסף". The first time it is cancelled,
        /// and the Save As window that comes back gets a fresh path (FreshPath). A second prompt in the same save is
        /// answered "שכתב" only when it names that fresh path, which only this save can have written; otherwise it is
        /// cancelled and the save fails. `used` collects the paths of this request.
        /// </summary>
        public static string FillAndSave(uint pid, string path, bool typed, HashSet<string> used)
        {
            LastSave = "no Save As window recognized";
            IntPtr sv = Z, seen = Z; SaveDialog.Parts parts = null; var sw = Stopwatch.StartNew();
            while (sv == Z && sw.ElapsedMilliseconds < 15000)
            {
                foreach (var d in Win.Dialogs(pid))
                {
                    if (IsSearchDialog(d) || IsIyun(d)) continue;
                    parts = SaveDialog.Find(d);
                    if (parts != null) { sv = d; break; }
                    if (LooksLikeFileDialog(d)) { seen = d; continue; }   // still being built: wait
                    string msg = Win.DialogMessage(d);
                    // IT-871: the "הקובץ נשמר" box of an earlier, slow save can come now. Harmless (as in CheckNoMessage).
                    if (msg.Contains("הקובץ נשמר")) { Trace("late box before Save As: '" + Win.Text(d) + "'"); Dismiss(d); continue; }
                    if (msg.Length > 0) { Dismiss(d); throw DialogError("Responsa refused to save: ", msg); }
                }
                if (sv == Z) Thread.Sleep(150);
            }
            if (sv == Z && seen != Z && Native.IsWindow(seen))
                throw new StuckError("the Save As window of " + Version + " was not recognized (" + SaveDialog.Describe(seen) + ")");
            // IT-892: what the instance showed instead (a Responsa 33 pilot got this after a search with 0 results)
            if (sv == Z) throw new StuckError("the Save As window did not open (" + Version + "). Windows of the private instance: " + DescribeWindows(pid));

            Fill(sv, parts, path, typed, true);
            string cur = path;
            int prompts = 0;
            bool reopening = false; var reopenWait = new Stopwatch();

            sw.Restart();
            var traced = new HashSet<long>(); var answered = new HashSet<long>();
            double closedAt = -1, boxAt = -1; bool ourBox = false, otherBox = false;
            long lastTraced = -1; double tCpu, tIo; Activity(pid, out tCpu, out tIo);
            var idle = new IdleWatch(pid);
            long lastLen = -2; DateTime lastWrite = DateTime.MinValue; double unchangedSince = 0;
            while (sw.ElapsedMilliseconds < 45000)
            {
                Thread.Sleep(200);
                foreach (var d in Win.Dialogs(pid))
                {
                    if (IsSearchDialog(d) || IsIyun(d) || d == sv) continue;
                    var again = SaveDialog.Find(d);
                    if (again != null && reopening)
                    {
                        // IT-871: the Save As window Responsa shows again after "ביטול": a fresh path, Save pressed once.
                        sv = d; parts = again; reopening = false;
                        cur = FreshPath(path, used); used.Add(cur);
                        LastSave += "; Responsa said the file exists: cancelled, then saved to a new name";
                        Fill(sv, parts, cur, typed, false);
                        closedAt = -1; boxAt = -1; ourBox = otherBox = false; lastLen = -2; idle = new IdleWatch(pid);
                        sw.Restart();
                        break;
                    }
                    if (again != null || LooksLikeFileDialog(d) || answered.Contains(d.ToInt64())) continue;
                    string msg = Win.DialogMessage(d), about = BoxPath(Win.Text(d));
                    var labels = Win.Kids(d).Where(k => Win.Class(k) == "Button").Select(k => new KeyValuePair<int, string>(Native.GetDlgCtrlID(k), Win.Text(k))).ToList();
                    if (traced.Add(d.ToInt64()))
                        Trace("after Save +" + sw.ElapsedMilliseconds + " ms: dialog '" + Win.Text(d) + "': " + msg + " [" + string.Join(", ", labels.Select(l => l.Key + "='" + l.Value + "'").ToArray()) + "]; Save As " + (Native.IsWindow(sv) && Native.IsWindowVisible(sv) ? "open" : "closed") + "; file " + FileState(cur));
                    if (SaveDialog.IsExistsPrompt(msg, labels))
                    {
                        prompts++; answered.Add(d.ToInt64());
                        int cancel = SaveDialog.PromptButton(labels, "ביטול"), overwrite = SaveDialog.PromptButton(labels, "שכתב");
                        // Never "הוסף". First prompt: cancel; the Save As window that comes back gets a fresh path.
                        if (prompts == 1 && cancel >= 0)
                        {
                            Win.Press(d, cancel); reopening = true; reopenWait.Restart();
                            Trace("exists prompt for '" + about + "': pressed ביטול");
                            continue;
                        }
                        // Again: overwrite only the fresh path of this save (nothing but this save can have written it).
                        if (overwrite >= 0 && cur != path && about != null && string.Equals(about, cur, StringComparison.OrdinalIgnoreCase))
                        {
                            Win.Press(d, overwrite);
                            LastSave += "; Responsa said the new name exists too: overwrote the tool's own new file";
                            Trace("exists prompt for '" + about + "': pressed שכתב");
                            continue;
                        }
                        // Anything else: cancel the prompt and the Save As window it brings back; the instance and its
                        // searches stay. Only if that cannot be done is it a StuckError (the instance is restarted).
                        string why = Version + " said the tool's temp file already exists ('" + about + "'), " + prompts + " time(s) in one save; nothing was appended or overwritten and nothing was read";
                        if (cancel >= 0) { Win.Press(d, cancel); CancelSaveAs(pid, d, why); throw new ToolError(why + "; please try again"); }
                        throw new StuckError(Version + " said the tool's temp file already exists ('" + about + "'), " + prompts + " time(s) in one save; nothing was appended or overwritten and nothing was read (" + LastSave + ")");
                    }
                    if (msg.Contains("נשמר") || about != null)
                    {
                        Dismiss(d);
                        if (about != null && string.Equals(about, cur, StringComparison.OrdinalIgnoreCase)) ourBox = true;
                        else if (about != null && used.Contains(about)) { Trace("late box of an earlier path of this save: " + about); continue; }
                        else otherBox = true;
                        if (boxAt < 0) boxAt = sw.Elapsed.TotalSeconds;
                        continue;
                    }
                    if (msg.Length > 0) { Dismiss(d); throw DialogError("Responsa did not save: ", msg); }
                }
                if (reopening)
                {
                    if (reopenWait.ElapsedMilliseconds > 10000) throw new StuckError("the Save As window of " + Version + " did not come back after its 'file exists' prompt was cancelled");
                    continue;
                }
                bool open = Native.IsWindow(sv) && Native.IsWindowVisible(sv);
                if (!open && closedAt < 0) { closedAt = sw.Elapsed.TotalSeconds; Trace("Save As closed +" + sw.ElapsedMilliseconds + " ms; file " + FileState(cur)); }
                var fi = new FileInfo(cur);
                bool exists = fi.Exists;
                long len = exists ? fi.Length : -1; DateTime wt = exists ? fi.LastWriteTimeUtc : DateTime.MinValue;
                if (len != lastLen || wt != lastWrite) { lastLen = len; lastWrite = wt; unchangedSince = sw.Elapsed.TotalSeconds; }
                var st = new SaveState
                {
                    Here = exists && len > 0, Open = open, OurBox = ourBox, OtherBox = otherBox,
                    SinceClosed = closedAt < 0 ? -1 : sw.Elapsed.TotalSeconds - closedAt,
                    SinceBox = boxAt < 0 ? -1 : sw.Elapsed.TotalSeconds - boxAt,
                    Unchanged = sw.Elapsed.TotalSeconds - unchangedSince,
                };
                // Idle and Closed are asked only when they can decide something (Idle can take up to 500 ms).
                if (!open && !(st.Here && ourBox)) st.Idle = idle.Idle();
                // Opened (with no sharing) only when it can decide: Responsa may still open the file to write more.
                if (st.Here && !ourBox && st.Idle && st.SinceClosed >= QuietSaved && st.Unchanged >= QuietSaved) st.FileClosed = Closed(cur);
                string outcome = SaveOutcome(st);
                if (TracePath != null && sw.ElapsedMilliseconds / 1000 != lastTraced)
                {
                    lastTraced = sw.ElapsedMilliseconds / 1000; double cpu, io; Activity(pid, out cpu, out io);
                    Trace("waiting +" + sw.ElapsedMilliseconds + " ms: cpu +" + (cpu - tCpu).ToString("0") + " ms, io +" + (io - tIo) + " ops; Save As " + (open ? "open" : "closed") + ", idle " + (open ? "?" : st.Idle.ToString()) + ", box " + (boxAt >= 0) + ", file " + FileState(cur) + " -> " + outcome);
                    tCpu = cpu; tIo = io;
                }
                if (outcome == "saved") { LastSave += ": saved"; Trace("saved (" + (ourBox ? "box" : "quiet") + ") +" + sw.ElapsedMilliseconds + " ms to " + cur); return cur; }
                if (outcome == "elsewhere")
                {
                    LastSave += ": no file at the tool's path (" + (boxAt >= 0 ? "Responsa said it saved" : "no message") + ", " + (exists ? "an empty file" : "no file") + ")";
                    Trace("elsewhere +" + sw.ElapsedMilliseconds + " ms; file " + FileState(cur));
                    return null;
                }
            }
            if (Native.IsWindow(sv) && Native.IsWindowVisible(sv)) throw new StuckError("the Save As window of " + Version + " did not close after Save");
            throw new StuckError("saving did not finish");
        }

        /// <summary>IT-871: after a cancelled "file exists" prompt, closes the Save As window Responsa shows again.</summary>
        static void CancelSaveAs(uint pid, IntPtr prompt, string why)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 10000)
            {
                Thread.Sleep(150);
                var sv = Win.Dialogs(pid).FirstOrDefault(d => d != prompt && SaveDialog.Find(d) != null);
                if (sv == Z) continue;
                Win.Press(sv, 2);   // IDCANCEL
                while (Native.IsWindow(sv) && Native.IsWindowVisible(sv) && sw.ElapsedMilliseconds < 15000) Thread.Sleep(150);
                if (!Native.IsWindow(sv) || !Native.IsWindowVisible(sv)) return;
                break;
            }
            throw new StuckError(why + ", and its Save As window could not be closed");
        }

        /// <summary>Settles the Save As window, chooses the Unicode type, puts `path` in and checks it held, presses Save once.</summary>
        static void Fill(IntPtr sv, SaveDialog.Parts parts, string path, bool typed, bool first)
        {
            SaveDialog.Settle(parts, 500, 4000);
            string defaultName = Win.Text(parts.Name), typeBefore = parts.Type != Z ? Win.Text(parts.Type) : null;
            string type = SaveDialog.EnsureUnicode(parts, Version);
            // Measured: a type change makes the item dialog reset the file name to its default, a moment later.
            if (type != typeBefore) SaveDialog.Settle(parts, 500, 4000);
            if (first) LastSave = parts.Kind + ", type '" + (type ?? "none") + "', default name '" + defaultName + "', path " + (typed ? "typed" : "set");
            else LastSave += " (type '" + (type ?? "none") + "')";
            bool held = SaveDialog.PutName(parts, path, typed, 700);
            // Typed but not kept (a field that changes typed input): WM_SETTEXT in the same window before giving up.
            if (!held && typed) { LastSave += " (did not hold), then set"; held = SaveDialog.PutName(parts, path, false, 700); }
            if (!held)
                throw new StuckError("the Save As window of " + Version + " did not keep the tool's file name (it shows '" + Win.Text(parts.Name) + "'; " + LastSave + ")");
            Trace("Save As " + parts.Kind + " shows '" + Win.Text(parts.Name) + "'; pressing Save; file " + FileState(path));
            SaveDialog.PressSave(sv, parts);
        }

        // ------------------------------------------------------------------ open text by reference
        public sealed class TextOutcome
        {
            public IntPtr Window; public string Title; public int Candidates;
            public List<string> Names = new List<string>();   // IT-868: the choice list's items (at most MaxNames), when several matched
            public string Chosen;                              // IT-868: the item that was opened, as the list shows it
        }
        const int MaxNames = 20;

        static IntPtr RefPage(IntPtr iyun)
        {
            foreach (var k in Win.Kids(iyun)) if (Win.Class(k) == "#32770" && Win.Text(k) == "כתיבת מקורות") return k;
            return Z;
        }

        public static TextOutcome OpenReference(uint pid, string reference, int timeoutSec)
        {
            var before = new HashSet<long>(MdiChildren(pid).Select(h => h.ToInt64()));
            IntPtr iyun = Win.Dialogs(pid).FirstOrDefault(IsIyun);
            if (iyun == Z) { Command(pid, Ids.Iyun); iyun = WaitDialog(pid, IsIyun, 10000); }
            if (iyun == Z) throw new StuckError("the Responsa text (עיון) window did not open");
            IntPtr page = RefPage(iyun);
            if (page == Z) { Win.Send(iyun, Native.PSM_SETCURSEL, 1, 0); Thread.Sleep(600); page = RefPage(iyun); }
            if (page == Z) throw new StuckError("the 'כתיבת מקורות' page did not open");
            IntPtr list = Need(page, Ids.RefList, "'כתיבת מקורות' page");
            IntPtr refEdit = Need(page, Ids.RefEdit, "'כתיבת מקורות' page");
            Need(page, Ids.RefFind, "'כתיבת מקורות' page");
            ClearLateBoxes(pid);   // IT-937 (finding 2): a late box of an earlier call is never this reference's answer
            // IT-937 (finding 3): the list still holds the candidates of the previous reference. It is emptied before Find,
            // so "הצג" is pressed only on a list that Find filled for this reference, never on the previous one's first item.
            Win.Send(list, Native.LB_RESETCONTENT, 0, 0);
            if ((int)Win.Send(list, Native.LB_GETCOUNT, 0, 0) != 0) throw new StuckError(Version + ": the 'כתיבת מקורות' list could not be emptied before Find");
            Win.SetText(refEdit, reference);
            // IT-827: read back, so a field that did not take the reference never opens another text.
            if (Win.Text(refEdit) != reference) throw new StuckError(Version + ": the 'כתיבת מקורות' page did not take the reference");
            Win.Press(page, Ids.RefFind);
            var res = new TextOutcome();
            var sw = Stopwatch.StartNew(); bool shown = false; int lastCount = -1; double stableSince = 0;
            while (sw.Elapsed.TotalSeconds < timeoutSec)
            {
                Thread.Sleep(250);
                // IT-892: a results or results-by-database window that an earlier search opened late is never the text
                var nw = MdiChildren(pid).Where(h => !before.Contains(h.ToInt64()))
                    .Where(h => { string t = Win.Text(h); return !IsResultsTitle(t) && !IsByDatabaseTitle(t); }).ToList();
                if (nw.Count > 0)
                {
                    // IT-868: a Responsa 34 pilot got an empty title after a choice from the list (on 29 it was filled at
                    // once). The window's caption can come late, so it is read again for up to 4 s before giving up.
                    Thread.Sleep(800);
                    res.Window = nw[0]; res.Title = Win.Text(nw[0]).Trim();
                    var tw = Stopwatch.StartNew();
                    while (res.Title.Length == 0 && tw.ElapsedMilliseconds < 4000 && Native.IsWindow(nw[0])) { Thread.Sleep(200); res.Title = Win.Text(nw[0]).Trim(); }
                    return res;
                }
                foreach (var d in Win.Dialogs(pid))
                {
                    if (IsSearchDialog(d) || IsIyun(d)) continue;
                    string msg = Win.DialogMessage(d);
                    // IT-937 (finding 2): a late "saved" box of an earlier save is answered; open_text goes on
                    if (IsSavedBox(msg)) { Dismiss(d); continue; }
                    Dismiss(d);
                    throw new ToolError("Responsa: " + (msg.Length > 0 ? msg : Win.Text(d)));
                }
                if (shown || !Native.IsWindow(list)) continue;
                int count = (int)Win.Send(list, Native.LB_GETCOUNT, 0, 0);
                if (count != lastCount) { lastCount = count; stableSince = sw.Elapsed.TotalSeconds; continue; }
                if (count > 0 && sw.Elapsed.TotalSeconds - stableSince > 0.8)
                {
                    res.Candidates = count;
                    if ((int)Win.Send(list, Native.LB_GETCURSEL, 0, 0) < 0) Win.Send(list, Native.LB_SETCURSEL, 0, 0);
                    // IT-868: what was found and what is opened, so a missing title never leaves the agent guessing
                    for (int i = 0; i < Math.Min(count, MaxNames); i++) res.Names.Add(Win.ListBoxItem(list, i));
                    int sel = (int)Win.Send(list, Native.LB_GETCURSEL, 0, 0);
                    res.Chosen = Win.ListBoxItem(list, sel < 0 ? 0 : sel);
                    Win.Press(page, Ids.RefShow);
                    shown = true;
                }
            }
            if (lastCount == 0) throw new ToolError("Responsa found no source for this reference");
            throw new StuckError("the text did not open in time");
        }
    }
}
