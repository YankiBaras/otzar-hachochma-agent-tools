// IT-780: responsa-mcp.exe entry point.
//   responsa-mcp.exe            MCP server on stdin/stdout (what MCP clients run)
//   responsa-mcp.exe doctor     start the private instance, run a control search, print a report, stop
//   responsa-mcp.exe doctor --no-text   IT-934: the same without open_text, so nothing is counted against Responsa's
//                               weekly text-save quota
//   responsa-mcp.exe version
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ResponsaMcp
{
    internal static class Program
    {
        static int Main(string[] argv)
        {
            string cmd = argv.Length > 0 ? argv[0].ToLowerInvariant() : "serve";
            if (cmd == "version" || cmd == "--version") { Console.WriteLine(McpServer.Name + "-mcp " + McpServer.Version); return 0; }

            string stateDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ResponsaMcp");
            Directory.CreateDirectory(stateDir);
            Instance.CleanupOrphans(stateDir);   // copies it cannot settle stay as *.kept.* and are listed by `status`
            CleanupTemp(stateDir);

            // One private desktop per server process, so two MCP clients never share a window.
            // IT-933: Responsa (34, a pilot) remembers the folder of its last save (Sh_private in Responsa.ini) and opens the
            // user's own Save As there. A per-process temp folder is deleted when the server stops, so the user's Save As
            // opened in a folder that no longer exists. Saves now go to one folder that stays; every save has its own GUID
            // name, so servers never share a file, and each file is deleted right after it is read (Tools.DeleteSaves).
            string tmpDir = Path.Combine(stateDir, SaveFolderName);
            var ui = new UiThread("ResponsaMcp-" + Process.GetCurrentProcess().Id);
            ui.Start();
            var inst = new Instance(ui, stateDir);
            var tools = new Tools(ui, inst, tmpDir);
            bool stopped = false;
            Action shutdown = delegate
            {
                if (stopped) return;
                stopped = true;
                try { inst.Stop(); } catch { }
                try { ui.Shutdown(); } catch { }
            };
            AppDomain.CurrentDomain.ProcessExit += delegate { shutdown(); };

            if (cmd == "doctor")
            {
                bool noText; string query;
                if (!DoctorArgs(argv, out noText, out query)) { Console.Error.WriteLine(Usage); return 2; }
                try { return Doctor(tools, query, noText); } finally { shutdown(); }
            }
            if (cmd != "serve") { Console.Error.WriteLine(Usage); return 2; }

            var server = new McpServer(ToolDefs.Build(tools), Console.Error);
            // IT-934: the instructions name the version installed here (read from RESPONSA.exe, nothing is started)
            server.ResponsaVersion = delegate { var ins = Install.Find(); return ins.Version == "?" ? null : "Responsa " + ins.Version; };
            var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            var stdout = Console.OpenStandardOutput();
            var utf8 = new UTF8Encoding(false);
            string line;
            while ((line = stdin.ReadLine()) != null)
            {
                if (line.Trim().Length == 0) continue;
                string resp = server.Handle(line);
                if (resp == null) continue;
                byte[] b = utf8.GetBytes(resp + "\n");
                stdout.Write(b, 0, b.Length); stdout.Flush();
            }
            shutdown();
            return 0;
        }

        const string Usage = "usage: responsa-mcp.exe [doctor [--no-text] [query] | version]";
        const string DefaultQuery = "#שבת [1:2] #חנוכה";
        const string DoctorText = "בבלי ברכות ב א";

        /// <summary>IT-934: doctor's arguments: an optional --no-text and an optional query, in either order.</summary>
        internal static bool DoctorArgs(string[] argv, out bool noText, out string query)
        {
            noText = false; query = null;
            for (int i = 1; i < argv.Length; i++)
            {
                string a = argv[i];
                if (string.Equals(a, "--no-text", StringComparison.OrdinalIgnoreCase)) { noText = true; continue; }
                if (a.StartsWith("--") || query != null) return false;
                query = a;
            }
            if (query == null) query = DefaultQuery;
            return true;
        }

        static int Doctor(Tools tools, string query, bool noText)
        {
            var o = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            try
            {
                o.WriteLine("install: " + McpServer.Serialize(Tools.Installation()));   // IT-785: before the instance starts
                o.WriteLine("status: " + McpServer.Serialize(tools.Status()));
                var search = tools.Search(query, 1, null, 3, 180) as Dictionary<string, object>;
                o.WriteLine("search: " + McpServer.Serialize(search));
                SearchWindow(o);   // IT-944
                Chooser(o);        // IT-945
                // IT-934: the save commands by their menu text. The text is opened and closed, never saved: nothing counted.
                bool menuFailed = false;
                try { o.WriteLine("text_menu: " + McpServer.Serialize(tools.CheckTextMenu(DoctorText))); }
                catch (ToolError e) { menuFailed = true; o.WriteLine("text_menu: ERROR: " + e.Message); }
                o.WriteLine("text_scroll: " + (Tools.LastTextScroll ?? "not read (the text window did not open)"));   // IT-949
                // IT-933: one page of a short text; skipped, not failed, when Responsa's weekly save quota does not allow it
                if (noText) o.WriteLine("open_text: skipped (--no-text: no text saved, nothing counted against Responsa's weekly text-save quota)");
                else
                {
                    try { o.WriteLine("open_text: " + Trim(McpServer.Serialize(tools.OpenText(DoctorText, 600, 30)))); }
                    catch (QuotaError e) { o.WriteLine("open_text: skipped: " + e.Message); }
                }
                o.WriteLine("save_commands: " + McpServer.Serialize(MenuCommands.Last));   // IT-934: how each save command was found
                if (MenuCommands.Unmatched.Count > 0) o.WriteLine("menus_not_matched: " + McpServer.Serialize(MenuCommands.Unmatched));
                o.WriteLine("save_dialog: " + Ui.LastSave);   // IT-827: which Save As window this version showed
                Kept(o, tools);
                // IT-868: Responsa's error 15 in the control search is a failure, not a pass with 0 results
                if (search != null && search.ContainsKey("hint")) { o.WriteLine("ERROR: " + search["hint"]); return 1; }
                return menuFailed ? 1 : 0;
            }
            catch (ToolError e) { o.WriteLine("ERROR: " + e.Message); SearchWindow(o); Chooser(o); o.WriteLine("save_dialog: " + Ui.LastSave); Windows(o); Kept(o, tools); return 1; }
            // IT-827: anything else is reported too, never a raw exception without the context above
            catch (Exception e) { o.WriteLine("ERROR (internal): " + e.GetType().Name + ": " + e.Message); SearchWindow(o); Chooser(o); o.WriteLine("save_dialog: " + Ui.LastSave); Windows(o); return 1; }
        }

        /// <summary>
        /// IT-944: how long Responsa took to show its search window on this PC (Responsa 34 builds its database tree
        /// first), so a pilot on another version reports the real number. Printed after a failure too.
        /// </summary>
        static void SearchWindow(StreamWriter o)
        {
            var t = Ui.LastSearchWindow;
            o.WriteLine("search_window: " + (t != null ? t.Report() : "not measured (no search step reached the Search command)"));
        }

        /// <summary>
        /// IT-945: what the database chooser did in the control search (steps, top-level names and images, the "בחר הכל"
        /// button, the selected view) and how "חיפוש בכל המאגרים" was set. Names, images and labels only, no book text.
        /// </summary>
        static void Chooser(StreamWriter o)
        {
            var t = Ui.LastChooser;
            o.WriteLine("chooser: " + (t != null ? t.Report() : "not used (no step reached the database chooser)"));
            o.WriteLine("all_databases_box: " + (Ui.LastAllDatabasesBox ?? "not set (no search reached the advanced search window)"));
        }

        /// <summary>IT-934: every kept workspace copy, by path (status gives only their count and folder).</summary>
        static void Kept(StreamWriter o, Tools tools)
        {
            try
            {
                var kept = tools.KeptBackups();
                if (kept.Count > 0) o.WriteLine("kept_workspace_backups: " + McpServer.Serialize(kept));
            }
            catch { }
        }

        /// <summary>
        /// IT-892: the private instance's windows as they were when the step got stuck (title, class, button labels), so
        /// an unknown window of another Responsa version is diagnosed from this one output. They are listed when the
        /// error happens, before the instance is restarted.
        /// </summary>
        static void Windows(StreamWriter o)
        {
            o.WriteLine("windows: " + (Ui.LastWindows ?? "(not listed: the error came before or outside a Responsa window step)"));
        }

        /// <summary>IT-933: the folder every save goes to; it stays, so Responsa's remembered save folder always exists.</summary>
        public const string SaveFolderName = "save";
        /// <summary>IT-933: a save file older than this was left by a server that stopped mid-save; it is removed.</summary>
        static readonly TimeSpan StaleSave = TimeSpan.FromHours(6);

        /// <summary>Removes temp folders of servers that are gone (a crash may have left extracted text there).</summary>
        static void CleanupTemp(string stateDir)
        {
            // IT-933: files in the save folder that no running server can still be reading; the folder itself stays
            string saves = Path.Combine(stateDir, SaveFolderName);
            if (Directory.Exists(saves))
                foreach (var f in Directory.GetFiles(saves))
                    try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > StaleSave) File.Delete(f); } catch { }
            string root = Path.Combine(stateDir, "tmp");
            if (!Directory.Exists(root)) return;
            foreach (var f in Directory.GetFiles(root)) { try { File.Delete(f); } catch { } }   // files of version 1.0
            foreach (var d in Directory.GetDirectories(root))
            {
                var parts = Path.GetFileName(d).Split('-');
                int pid; long start;
                bool alive = parts.Length == 2 && int.TryParse(parts[0], out pid) && long.TryParse(parts[1], out start) && Proc.IsSame(pid, start);
                if (!alive) { try { Directory.Delete(d, true); } catch { } }
            }
        }
        static string Trim(string s) { return s.Length > 1500 ? s.Substring(0, 1500) + "..." : s; }
    }
}
