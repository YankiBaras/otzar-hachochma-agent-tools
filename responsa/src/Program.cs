// IT-780: responsa-mcp.exe entry point.
//   responsa-mcp.exe            MCP server on stdin/stdout (what MCP clients run)
//   responsa-mcp.exe doctor     start the private instance, run a control search, print a report, stop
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

            if (cmd == "doctor") { try { return Doctor(tools, argv.Length > 1 ? argv[1] : "#שבת [1:2] #חנוכה"); } finally { shutdown(); } }
            if (cmd != "serve") { Console.Error.WriteLine("usage: responsa-mcp.exe [doctor [query] | version]"); return 2; }

            var server = new McpServer(ToolDefs.Build(tools), Console.Error);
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

        static int Doctor(Tools tools, string query)
        {
            var o = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            try
            {
                o.WriteLine("install: " + McpServer.Serialize(Tools.Installation()));   // IT-785: before the instance starts
                o.WriteLine("status: " + McpServer.Serialize(tools.Status()));
                var search = tools.Search(query, 1, null, 3, 180) as Dictionary<string, object>;
                o.WriteLine("search: " + McpServer.Serialize(search));
                // IT-933: one page of a short text; skipped, not failed, when Responsa's weekly save quota does not allow it
                try { o.WriteLine("open_text: " + Trim(McpServer.Serialize(tools.OpenText("בבלי ברכות ב א", 600, 30)))); }
                catch (QuotaError e) { o.WriteLine("open_text: skipped: " + e.Message); }
                o.WriteLine("save_dialog: " + Ui.LastSave);   // IT-827: which Save As window this version showed
                // IT-868: Responsa's error 15 in the control search is a failure, not a pass with 0 results
                if (search != null && search.ContainsKey("hint")) { o.WriteLine("ERROR: " + search["hint"]); return 1; }
                return 0;
            }
            catch (ToolError e) { o.WriteLine("ERROR: " + e.Message); o.WriteLine("save_dialog: " + Ui.LastSave); Windows(o); return 1; }
            // IT-827: anything else is reported too, never a raw exception without the context above
            catch (Exception e) { o.WriteLine("ERROR (internal): " + e.GetType().Name + ": " + e.Message); o.WriteLine("save_dialog: " + Ui.LastSave); Windows(o); return 1; }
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
