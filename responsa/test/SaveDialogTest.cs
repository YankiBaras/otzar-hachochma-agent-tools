// IT-827: drives the tool's real Save As code (Ui.FillAndSave, SaveDialog) against test/SaveAsHost.cs on a private
// desktop, as the tool drives Responsa. No Responsa needed; nothing is shown on the user's screen; everything is
// written inside one scratch folder under %TEMP%, removed at the end. Built and run by: .\build.ps1 -DialogTest
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace ResponsaMcp
{
    internal static class SaveDialogTest
    {
        static int failed, passed;
        static void Check(bool ok, string name)
        {
            if (ok) { passed++; Console.WriteLine("PASS: " + name); } else { failed++; Console.WriteLine("FAIL: " + name); }
        }

        static int Main(string[] args)
        {
            string host = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "responsa-mcp-savehost.exe");
            string root = Path.Combine(Path.GetTempPath(), "responsa-dialog-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var ui = new UiThread("ResponsaMcpDialogTest-" + Process.GetCurrentProcess().Id);
            ui.Start();
            Ui.Version = "Responsa (dialog test)";
            try
            {
                // mode, typed, expected outcome: "saved" (file at path, Unicode type), "elsewhere" (null), "stuck" (StuckError)
                var cases = new[] {
                    new { Mode = "item", Typed = false, Want = "saved" },
                    new { Mode = "item", Typed = true, Want = "saved" },
                    new { Mode = "classic", Typed = false, Want = "saved" },
                    new { Mode = "classic", Typed = true, Want = "saved" },
                    new { Mode = "item-ansi", Typed = false, Want = "elsewhere" },
                    new { Mode = "item-ansi", Typed = true, Want = "saved" },
                    new { Mode = "classic-ansi", Typed = false, Want = "saved" },
                    new { Mode = "item-late", Typed = false, Want = "saved" },
                    new { Mode = "item-hebrew", Typed = true, Want = "saved" },
                    new { Mode = "classic-hebrew", Typed = true, Want = "saved" },
                    new { Mode = "item-elsewhere", Typed = false, Want = "elsewhere" },
                    new { Mode = "item-stubborn", Typed = false, Want = "stuck" },
                    // IT-871: Responsa's "file exists" prompt is cancelled and the save goes to a fresh name; a second
                    // prompt, for that fresh name, is answered "שכתב"; "הוסף" is never pressed
                    new { Mode = "item-exists", Typed = true, Want = "fresh" },
                    new { Mode = "classic-exists", Typed = true, Want = "fresh" },
                    new { Mode = "item-exists2", Typed = true, Want = "fresh" },
                    // a second prompt that does not name the tool's fresh file: both windows cancelled, an error, no restart
                    new { Mode = "item-existsodd", Typed = true, Want = "error" },
                };
                foreach (var c in cases) Run(ui, host, root, c.Mode, c.Typed, c.Want);
                // IT-892: Responsa 33's results-by-database window
                foreach (var m in new[] { "bydb", "bydb-nook", "bydb-stays" }) ByDatabase(ui, host, root, m);
                // IT-945: "חיפוש בכל המאגרים" by a real click, and Responsa 33's "בחר במאגר אחד לפחות"
                foreach (var m in new[] { "checkbox", "checkbox-disabled", "checkbox-deaf" }) CheckBox(ui, host, root, m);
                AtLeastOne(ui, host, root, false);
                AtLeastOne(ui, host, root, true);
                // IT-952: the warning at the chooser's OK (Responsa 31 and 33): mode, view listed every database, expected
                OkWarn(ui, host, root, "okwarn-closes", true, "applied");
                OkWarn(ui, host, root, "okwarn-closes", false, "stuck");
                OkWarn(ui, host, root, "okwarn-stays", true, "stuck");
                OkWarn(ui, host, root, "okwarn-twice", true, "stuck");
                OkWarn(ui, host, root, "okwarn-other", true, "stuck");
            }
            finally
            {
                ui.Shutdown();
                // The dialogs' folder views can hold a folder open for a moment after the host exits.
                for (int i = 0; i < 10 && Directory.Exists(root); i++)
                {
                    try { Directory.Delete(root, true); } catch { System.Threading.Thread.Sleep(500); }
                }
                if (Directory.Exists(root)) Console.WriteLine("note: could not remove " + root);
            }
            Console.WriteLine(string.Format("{0} passed, {1} failed", passed, failed));
            return failed == 0 ? 0 : 1;
        }

        /// <summary>
        /// IT-892: drives Ui.ConfirmByDatabase against the host's "רשימת תוצאות לפי מאגרים" window (not a dialog class).
        /// bydb: only "אישור" is pressed, the window closes, the table is read. bydb-nook: nothing is pressed, a StuckError
        /// that lists the window and its buttons. bydb-stays: "אישור" twice (WM_COMMAND, then BM_CLICK), then a StuckError.
        /// </summary>
        static void ByDatabase(UiThread ui, string host, string root, string mode)
        {
            string dir = Path.Combine(root, mode);
            Directory.CreateDirectory(dir);
            string log = Path.Combine(dir, "host.log"), name = mode + ": ";
            ui.Run(delegate ()
            {
                var si = new Native.STARTUPINFO(); si.cb = Marshal.SizeOf(si); si.lpDesktop = "WinSta0\\" + ui.DesktopName;
                Native.PROCESS_INFORMATION pi;
                string cmd = "\"" + host + "\" " + mode + " \"" + dir + "\" \"" + log + "\"";
                if (!Native.CreateProcess(host, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, dir, ref si, out pi))
                { Check(false, name + "could not start the host"); return 0; }
                Native.CloseHandle(pi.hThread);
                uint pid = (uint)pi.dwProcessId;
                IntPtr w = IntPtr.Zero; var sw = Stopwatch.StartNew();
                while (w == IntPtr.Zero && sw.ElapsedMilliseconds < 10000)
                {
                    w = Win.VisibleTops(pid).FirstOrDefault(h => Ui.IsByDatabaseTitle(Win.Text(h)));
                    if (w == IntPtr.Zero) System.Threading.Thread.Sleep(100);
                }
                Check(w != IntPtr.Zero && Win.Class(w) != "#32770", name + "the window is shown, not as a dialog class (" + (w != IntPtr.Zero ? Win.Class(w) : "none") + ")");
                var res = new Ui.SearchOutcome(); string outcome; string error = "";
                try { Ui.ConfirmByDatabase(pid, w, res); outcome = "confirmed"; }
                catch (StuckError e) { outcome = "stuck"; error = e.Message; Console.WriteLine("    " + e.Message); }
                bool exited = Native.WaitForSingleObject(pi.hProcess, 3000) == Native.WAIT_OBJECT_0;
                if (!exited) Native.TerminateProcess(pi.hProcess, 1);
                Native.CloseHandle(pi.hProcess);
                string pressed = File.Exists(log) ? string.Join(" ", File.ReadAllLines(log)) : "";
                if (mode == "bydb")
                {
                    Check(outcome == "confirmed" && res.ByDatabaseWindow, name + "confirmed");
                    Check(pressed == "PRESSED|1|&אישור", name + "only אישור was pressed (" + pressed + ")");
                    Check(exited, name + "the window closed");
                    Check(res.Breakdown.Count == 2 && res.Breakdown[0].Key == "תנ\"ך" && res.Breakdown[0].Value == 1234 && res.Breakdown[1].Value == 56,
                        name + "the table was read, name-first order, total row left out (" + string.Join(", ", res.Breakdown.Select(k => k.Key + "=" + k.Value).ToArray()) + ")");
                }
                if (mode == "bydb-nook")
                {
                    Check(outcome == "stuck" && pressed == "", name + "no button was pressed, a StuckError (" + pressed + ")");
                    Check(error.Contains("הרחבה / צמצום") && error.Contains("[Static]"), name + "the error lists the window's class and buttons");
                }
                if (mode == "bydb-stays")
                    Check(outcome == "stuck" && pressed == "PRESSED|1|&אישור PRESSED|1|&אישור" && error.Contains("did not close"), name + "אישור twice, never another button, then a StuckError (" + pressed + ")");
                return 0;
            }, 60000);
        }

        /// <summary>IT-945: starts the host on the private desktop and waits for its window; Zero handles if it failed.</summary>
        static Native.PROCESS_INFORMATION StartHost(UiThread ui, string host, string dir, string mode, string log, Func<IntPtr, bool> match, out IntPtr w)
        {
            w = IntPtr.Zero;
            var si = new Native.STARTUPINFO(); si.cb = Marshal.SizeOf(si); si.lpDesktop = "WinSta0\\" + ui.DesktopName;
            Native.PROCESS_INFORMATION pi;
            string cmd = "\"" + host + "\" " + mode + " \"" + dir + "\" \"" + log + "\"";
            if (!Native.CreateProcess(host, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, dir, ref si, out pi)) return pi;
            Native.CloseHandle(pi.hThread);
            var sw = Stopwatch.StartNew();
            while (w == IntPtr.Zero && sw.ElapsedMilliseconds < 10000)
            {
                w = Win.VisibleTops((uint)pi.dwProcessId).FirstOrDefault(match);
                if (w == IntPtr.Zero) System.Threading.Thread.Sleep(100);
            }
            return pi;
        }
        static void StopHost(Native.PROCESS_INFORMATION pi, int waitMs)
        {
            if (pi.hProcess == IntPtr.Zero) return;
            if (Native.WaitForSingleObject(pi.hProcess, (uint)waitMs) != Native.WAIT_OBJECT_0) Native.TerminateProcess(pi.hProcess, 1);
            Native.CloseHandle(pi.hProcess);
        }
        static string[] Log(string log) { return File.Exists(log) ? File.ReadAllLines(log) : new string[0]; }

        /// <summary>
        /// IT-945: drives Ui.SetAllDatabases against the host's "חיפוש בכל המאגרים". checkbox: ticking clicks once (the
        /// parent gets BN_CLICKED, the box shows ticked), ticking again does not click, unticking clicks once more.
        /// checkbox-disabled: no click, a StuckError that names the version. checkbox-deaf: one click reaches the parent,
        /// the box keeps its state, a StuckError ("did not take the click").
        /// </summary>
        static void CheckBox(UiThread ui, string host, string root, string mode)
        {
            string dir = Path.Combine(root, mode);
            Directory.CreateDirectory(dir);
            string log = Path.Combine(dir, "host.log"), name = mode + ": ";
            ui.Run(delegate ()
            {
                IntPtr w;
                var pi = StartHost(ui, host, dir, mode, log, h => Win.Text(h) == "חיפוש מתקדם", out w);
                if (w == IntPtr.Zero) { Check(false, name + "the host window did not open"); StopHost(pi, 0); return 0; }
                IntPtr box = Win.Kid(w, Ids.AllDatabases);
                Func<long> state = () => (long)Win.Send(box, Native.BM_GETCHECK, 0, 0);
                Func<string, string> error = delegate (string on)
                {
                    try { Ui.SetAllDatabases(w, on == "on"); return null; }
                    catch (StuckError e) { Console.WriteLine("    " + e.Message); return e.Message; }
                };
                if (mode == "checkbox")
                {
                    string e1 = error("on");
                    System.Threading.Thread.Sleep(300);
                    Check(e1 == null && state() == 1 && Log(log).Length == 1, name + "ticked by one click that reached the parent as BN_CLICKED (" + string.Join(" ", Log(log)) + ")");
                    string e2 = error("on");
                    System.Threading.Thread.Sleep(300);
                    Check(e2 == null && state() == 1 && Log(log).Length == 1, name + "already ticked: no click");
                    Check(Ui.LastAllDatabasesBox.Contains("already ticked"), name + "doctor's line says it was already ticked (" + Ui.LastAllDatabasesBox + ")");
                    string e3 = error("off");
                    System.Threading.Thread.Sleep(300);
                    Check(e3 == null && state() == 0 && Log(log).Length == 2, name + "unticked by one more click (" + string.Join(" ", Log(log)) + ")");
                }
                if (mode == "checkbox-disabled")
                {
                    string e = error("on");
                    System.Threading.Thread.Sleep(300);
                    Check(e != null && e.Contains(Ui.Version) && e.Contains("disabled") && Log(log).Length == 0 && state() == 0, name + "a StuckError naming the version, no click");
                }
                if (mode == "checkbox-deaf")
                {
                    string e = error("on");
                    Check(e != null && e.Contains(Ui.Version) && e.Contains("did not take the click") && state() == 0, name + "the box kept its state: a StuckError naming the version");
                    Check(Log(log).Length == 1, name + "the click did reach the parent once, never repeated (" + string.Join(" ", Log(log)) + ")");
                }
                Native.PostMessage(w, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                StopHost(pi, 500);
                return 0;
            }, 60000);
        }

        /// <summary>
        /// IT-945: Ui.CheckNoMessage and Responsa 33's "בחר במאגר אחד לפחות" while a chooser trace is open. Before OK
        /// (atOk false): answered by its own "אישור", the step noted in the trace, no error. At OK: a StuckError that
        /// names the message and the step, and nothing is pressed.
        /// </summary>
        static void AtLeastOne(UiThread ui, string host, string root, bool atOk)
        {
            string mode = "atleastone";
            string dir = Path.Combine(root, mode + (atOk ? "-ok" : "-step"));
            Directory.CreateDirectory(dir);
            string log = Path.Combine(dir, "host.log"), name = mode + (atOk ? " at OK: " : " before OK: ");
            ui.Run(delegate ()
            {
                IntPtr w;
                var pi = StartHost(ui, host, dir, mode, log, h => Win.Class(h) == "#32770" && Win.DialogMessage(h).Contains("לפחות"), out w);
                if (w == IntPtr.Zero) { Check(false, name + "the host window did not open"); StopHost(pi, 0); return 0; }
                var tr = new Ui.ChooserTrace("select every database") { Step = atOk ? "at OK" : "after 'התחל שוב'" };
                Ui.LastChooser = tr;
                string error = null;
                try { Ui.CheckNoMessage((uint)pi.dwProcessId, atOk); }
                catch (StuckError e) { error = e.Message; Console.WriteLine("    " + e.Message); }
                bool exited = Native.WaitForSingleObject(pi.hProcess, 3000) == Native.WAIT_OBJECT_0;
                if (!atOk)
                {
                    Check(error == null && exited && string.Join(" ", Log(log)) == "PRESSED|1", name + "answered by its own אישור (" + string.Join(" ", Log(log)) + ")");
                    Check(tr.Answered.Count == 1 && tr.Report().Contains("answered 'בחר במאגר אחד לפחות' (after 'התחל שוב')"), name + "the trace names the step (" + tr.Report() + ")");
                }
                else
                    Check(error != null && error.Contains("בחר במאגר אחד לפחות") && error.Contains("(at OK)") && Log(log).Length == 0 && !exited,
                        name + "a StuckError with the message and the step, nothing pressed");
                tr.Finished = true;
                StopHost(pi, 0);
                return 0;
            }, 60000);
        }

        /// <summary>
        /// IT-952: Ui.WaitChooserClosed after OK, against the host's chooser ("ניהול המאגרים") and its warning. "applied":
        /// the one exact warning, allowed because the view listed every database, is answered by its own אישור, and the
        /// chooser closes: no error, answered, traced "(at OK)". "stuck": a StuckError, and the warning is never pressed
        /// unless it was the allowed one (then the chooser stayed open, or a second warning came, which is not pressed).
        /// </summary>
        static void OkWarn(UiThread ui, string host, string root, string mode, bool listedAll, string want)
        {
            string dir = Path.Combine(root, mode + (listedAll ? "-listed" : "-notlisted"));
            Directory.CreateDirectory(dir);
            string log = Path.Combine(dir, "host.log"), name = mode + (listedAll ? " (view listed all): " : " (view not read): ");
            ui.Run(delegate ()
            {
                IntPtr w;
                var pi = StartHost(ui, host, dir, mode, log, h => Win.Class(h) == "#32770" && Win.DialogMessage(h).Contains("אזהרה"), out w);
                if (w == IntPtr.Zero) { Check(false, name + "the host window did not open"); StopHost(pi, 0); return 0; }
                IntPtr sheet = Win.Dialogs((uint)pi.dwProcessId).FirstOrDefault(d => Win.Text(d) == "ניהול המאגרים");
                if (sheet == IntPtr.Zero) { Check(false, name + "the host chooser did not open"); StopHost(pi, 0); return 0; }
                var tr = new Ui.ChooserTrace("select every database") { Step = "at OK" };
                Ui.LastChooser = tr;
                var ok = new Ui.OkWarning { ViewListedAll = listedAll };
                string error = null; bool answered = false;
                var sw = Stopwatch.StartNew();
                try { answered = Ui.WaitChooserClosed((uint)pi.dwProcessId, sheet, ok); }
                catch (StuckError e) { error = e.Message; Console.WriteLine("    " + e.Message); }
                string pressed = string.Join(" ", Log(log));
                Console.WriteLine("    pressed: '" + pressed + "', answered " + answered + ", error " + (error ?? "none") + " (" + sw.ElapsedMilliseconds + " ms)");
                if (want == "applied")
                {
                    Check(error == null && answered && pressed == "PRESSED|1", name + "answered by its own אישור, the chooser closed, no error");
                    Check(tr.Report().Contains("answered 'בחר במאגר אחד לפחות' (at OK)"), name + "the trace says it was answered at OK (" + tr.Report() + ")");
                }
                else
                {
                    Check(error != null, name + "a StuckError");
                    if (mode == "okwarn-stays")
                        Check(pressed == "PRESSED|1" && error.Contains("did not close after Responsa's 'בחר במאגר אחד לפחות' at OK was answered"), name + "answered once, then 'did not close' (" + pressed + ")");
                    else if (mode == "okwarn-twice")
                        Check(pressed == "PRESSED|1" && error.Contains("בחר במאגר אחד לפחות") && error.Contains("(at OK)"), name + "the first answered, the second fatal and not pressed (" + pressed + ")");
                    else
                        Check(pressed == "" && error.Contains("(at OK)"), name + "fatal, nothing pressed (" + pressed + ")");
                }
                tr.Finished = true;
                StopHost(pi, 0);
                return 0;
            }, 60000);
        }

        static void Run(UiThread ui, string host, string root, string mode, bool typed, string want)
        {
            // "-hebrew": the path has a Hebrew folder name (as under a Hebrew Windows user name); the host runs as plain mode.
            bool hebrew = mode.EndsWith("-hebrew");
            string dir = Path.Combine(root, mode + (typed ? "-typed" : ""), hebrew ? "משתמש" : "");
            if (hebrew) mode = mode.Substring(0, mode.Length - "-hebrew".Length);
            Directory.CreateDirectory(dir);
            string log = Path.Combine(dir, "host.log"), path = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".txt");
            string name = mode + (typed ? " (typed)" : "") + ": ";
            ui.Run(delegate ()
            {
                var si = new Native.STARTUPINFO(); si.cb = Marshal.SizeOf(si); si.lpDesktop = "WinSta0\\" + ui.DesktopName;
                Native.PROCESS_INFORMATION pi;
                string cmd = "\"" + host + "\" " + mode + " \"" + dir + "\" \"" + log + "\"";
                if (!Native.CreateProcess(host, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, dir, ref si, out pi))
                { Check(false, name + "could not start the host"); return 0; }
                Native.CloseHandle(pi.hThread);
                string outcome; var sw = Stopwatch.StartNew();
                string fresh = Path.Combine(dir, Path.GetFileNameWithoutExtension(path) + "-2.txt"), got = null;
                try { got = Ui.FillAndSave((uint)pi.dwProcessId, path, typed); outcome = got == path ? "saved" : got == fresh ? "fresh" : got == null ? "elsewhere" : "other: " + got; }
                catch (StuckError e) { outcome = "stuck"; Console.WriteLine("    " + e.Message); }
                catch (ToolError e) { outcome = "error"; Console.WriteLine("    " + e.Message); }
                Console.WriteLine("    " + Ui.LastSave + " (" + sw.ElapsedMilliseconds + " ms)");
                if (Native.WaitForSingleObject(pi.hProcess, 5000) != Native.WAIT_OBJECT_0) Native.TerminateProcess(pi.hProcess, 1);
                Native.CloseHandle(pi.hProcess);
                Check(outcome == want, name + "outcome " + outcome + " (expected " + want + ")");
                // Typed cases must be taken as typed, not only through the WM_SETTEXT fallback (a Hebrew path typed
                // through SendMessageTimeoutA did not hold, and the fallback hid it).
                if (typed && want == "saved") Check(Ui.LastSave.Contains("path typed") && !Ui.LastSave.Contains("did not hold"), name + "the typed path held");
                string[] lines = File.Exists(log) ? File.ReadAllLines(log) : new string[0];
                if (want == "saved")
                {
                    Check(lines.Length == 1 && lines[0] == "OK|2|" + path, name + "the host saved to the tool's path with the Unicode type (" + string.Join(" ", lines) + ")");
                    Check(File.Exists(path) && SaveParse.ReadSaved(path).StartsWith("החיפוש : test"), name + "the file at the tool's path reads back");
                }
                if (want == "fresh")
                {
                    bool twice = mode.EndsWith("-exists2");
                    string expect = "EXISTS|2|" + path + (twice ? " EXISTS|1|" + fresh : "") + " OK|2|" + fresh;
                    Check(string.Join(" ", lines) == expect, name + "the prompt was cancelled" + (twice ? ", then overwrote the fresh name" : "") + ", the save went to the fresh name (" + string.Join(" ", lines) + ")");
                    Check(SaveParse.ReadSaved(fresh) == "החיפוש : test " + mode + "\r\n", name + "the fresh file holds exactly the new text (nothing appended)");
                    Check(SaveParse.ReadSaved(path) == "LATE text of an earlier save\r\n", name + "the earlier file was left as it was (not appended to, not overwritten)");
                    Check(!lines.Any(l => l.StartsWith("EXISTS|1056")), name + "\"הוסף\" was never pressed");
                }
                if (want == "error")
                    Check(string.Join(" ", lines) == "EXISTS|2|" + path + " EXISTS|2|" + fresh + " CANCEL|2|" + fresh && Ui.LastSave.Length > 0,
                        name + "both prompts and the Save As window were cancelled, nothing written (" + string.Join(" ", lines) + ")");
                if (want == "elsewhere")
                    Check(!File.Exists(path) && File.Exists(Path.Combine(dir, "respsrch")), name + "nothing at the tool's path; the host's own file was not taken");
                if (want == "stuck")
                    Check(!File.Exists(path) && !File.Exists(Path.Combine(dir, "respsrch")), name + "Save was never pressed");
                return 0;
            }, 120000);
        }
    }
}
