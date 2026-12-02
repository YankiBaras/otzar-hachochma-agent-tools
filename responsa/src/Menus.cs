// IT-934: Responsa's command ids found by their menu text, with the id measured on Responsa 29 as the fallback.
//
// The save commands (text "הכל" 32836, text "חלון" 32834, marked results 32837) were measured on Responsa 29. Another
// version may number them differently. So before a save the tool reads the menu bar of its own instance's main window
// (read only: no menu is opened, chosen or changed) while the window to save is the active one, because MFC shows the
// active window's menu there, and finds the item by its text path, e.g. "שמור" → "הכל". Only when no item, or items
// with different ids, match, the measured id is used. Every error of a save names which way the id was found.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ResponsaMcp
{
    /// <summary>IT-934: a command looked up by the end of its menu path (e.g. "שמור", "הכל"), with a fallback id.</summary>
    internal sealed class MenuCommand
    {
        public readonly string Name;
        public readonly int Fallback;
        public readonly string[] Path;
        public MenuCommand(string name, int fallback, params string[] path) { Name = name; Fallback = fallback; Path = path; }
    }

    /// <summary>IT-934: one item of a menu: its text as shown, its id (popups: -1) and its items.</summary>
    internal sealed class MenuNode
    {
        public string Text;
        public int Id = -1;
        public List<MenuNode> Kids = new List<MenuNode>();
        public MenuNode Add(string text, int id) { var k = new MenuNode { Text = text, Id = id }; Kids.Add(k); return this; }
        public MenuNode Popup(string text, MenuNode sub) { sub.Text = text; sub.Id = -1; Kids.Add(sub); return this; }
    }

    /// <summary>IT-934: how one command was found, for errors and `doctor`.</summary>
    internal sealed class Resolved
    {
        public int Id;
        public bool ByText;
        public string How;
    }

    internal static class MenuCommands
    {
        /// <summary>How each command was last found (name → how), for `doctor`.</summary>
        public static readonly Dictionary<string, string> Last = new Dictionary<string, string>();
        /// <summary>For a command not found by its text: every command item of that menu ("path = id"), for `doctor`.</summary>
        public static readonly Dictionary<string, object> Unmatched = new Dictionary<string, object>();

        /// <summary>An item's text as compared: '&amp;' marks removed, the shortcut after a tab cut off, "..." and spaces trimmed.</summary>
        public static string Clean(string raw)
        {
            string s = raw ?? "";
            int tab = s.IndexOf('\t');
            if (tab >= 0) s = s.Substring(0, tab);
            s = s.Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&");
            s = s.Trim().TrimEnd('.', '…').Trim();
            return s;
        }

        /// <summary>
        /// The id of the command item whose path ends with `path` (each part compared after Clean): the item named
        /// path[last], in a popup named path[last-1], in a popup named path[last-2], and so on, at any depth. Returns -1
        /// when none matches, or when matches have different ids (never a guess); `found` then says why.
        /// </summary>
        public static int Find(MenuNode root, string[] path, out string found)
        {
            var hits = new List<KeyValuePair<int, string>>();
            Walk(root, new List<string>(), path.Select(Clean).ToArray(), hits, 0);
            var ids = hits.Select(h => h.Key).Distinct().ToList();
            if (ids.Count == 1) { found = hits[0].Value; return ids[0]; }
            found = hits.Count == 0 ? "no menu item '" + string.Join(" > ", path) + "'"
                : "menu items '" + string.Join(" > ", path) + "' with different ids (" + string.Join(", ", hits.Select(h => h.Value + " = " + h.Key).ToArray()) + ")";
            return -1;
        }

        static void Walk(MenuNode node, List<string> trail, string[] want, List<KeyValuePair<int, string>> hits, int depth)
        {
            if (node == null || depth > 6) return;
            foreach (var k in node.Kids)
            {
                string t = Clean(k.Text);
                trail.Add(t);
                if (k.Kids.Count > 0) Walk(k, trail, want, hits, depth + 1);
                else if (k.Id > 0 && trail.Count >= want.Length)
                {
                    bool ok = true;
                    for (int i = 0; i < want.Length && ok; i++) ok = trail[trail.Count - want.Length + i] == want[i];
                    if (ok) hits.Add(new KeyValuePair<int, string>(k.Id, string.Join(" > ", trail.ToArray())));
                }
                trail.RemoveAt(trail.Count - 1);
            }
        }

        /// <summary>The id to send: found by text, else the fallback; `how` says which, and why.</summary>
        public static Resolved Choose(MenuNode menu, MenuCommand cmd)
        {
            var r = new Resolved();
            if (menu == null || menu.Kids.Count == 0)
            {
                r.Id = cmd.Fallback;
                r.How = cmd.Fallback + " (the id measured on Responsa 29: the window had no readable menu)";
                return r;
            }
            string found;
            int id = Find(menu, cmd.Path, out found);
            if (id > 0)
            {
                r.Id = id; r.ByText = true;
                r.How = id + " (found by its menu text '" + found + "'" + (id == cmd.Fallback ? ", the same as measured on Responsa 29)" : "; Responsa 29 had " + cmd.Fallback + ")");
            }
            else
            {
                r.Id = cmd.Fallback;
                r.How = cmd.Fallback + " (the id measured on Responsa 29: " + found + " in this version's menu)";
            }
            return r;
        }

        /// <summary>
        /// The menu bar of `window` (Responsa's main window) as a tree, read only. Text by position, so a popup's text is
        /// read too; an item without text (separator, bitmap) has an empty text and is never matched.
        /// </summary>
        public static MenuNode Read(IntPtr window)
        {
            IntPtr bar = Native.GetMenu(window);
            if (bar == IntPtr.Zero) return null;
            return ReadMenu(bar, 0);
        }

        static MenuNode ReadMenu(IntPtr menu, int depth)
        {
            var node = new MenuNode();
            int n = Native.GetMenuItemCount(menu);
            for (int i = 0; i < n && i < 200; i++)
            {
                var sb = new StringBuilder(256);
                Native.GetMenuString(menu, (uint)i, sb, 256, Native.MF_BYPOSITION);
                IntPtr sub = Native.GetSubMenu(menu, i);
                if (sub != IntPtr.Zero && depth < 6) node.Popup(sb.ToString(), ReadMenu(sub, depth + 1));
                else node.Add(sb.ToString(), unchecked((int)Native.GetMenuItemID(menu, i)));
            }
            return node;
        }

        /// <summary>Every command item of a menu as "path = id" (for measuring and for `doctor` when a command is not found).</summary>
        public static List<string> Describe(MenuNode root)
        {
            var r = new List<string>();
            Action<MenuNode, string> walk = null;
            walk = (node, prefix) =>
            {
                foreach (var k in node.Kids)
                {
                    string p = prefix.Length > 0 ? prefix + " > " + Clean(k.Text) : Clean(k.Text);
                    if (k.Kids.Count > 0) walk(k, p);
                    else if (k.Id > 0) r.Add(p + " = " + k.Id);
                }
            };
            if (root != null) walk(root, "");
            return r;
        }

        /// <summary>
        /// IT-952: whether a menu item can show what the user has open, so `doctor` leaves it out of `menus_not_matched`
        /// (pilots post that output on a public forum; a pilot's Responsa 33 listed "חלון > 1 תלמוד בבלי ..." and
        /// "חלון > 8 נמצאו 2068 תוצאות"): MFC's numbered list of open windows (ids 0xFF00 and up, AFX_IDM_FIRST_MDICHILD),
        /// any item in a "חלון" menu whose text starts with a digit, and any item that reads as a result count.
        /// Command names, such as "חלון > סדר", stay.
        /// </summary>
        public static bool ShowsOpenWindow(string path, int id)
        {
            if (id >= 0xFF00 && id <= 0xFFFF) return true;
            var parts = (path ?? "").Split(new[] { " > " }, StringSplitOptions.None);
            string last = parts[parts.Length - 1];
            if (parts.Length > 1 && parts[parts.Length - 2] == "חלון" && last.Length > 0 && char.IsDigit(last[0])) return true;
            return System.Text.RegularExpressions.Regex.IsMatch(path ?? "", @"נמצא(ו|ה)\s|\d+\s*תוצאות");
        }

        /// <summary>IT-952: Describe without the items of ShowsOpenWindow; a last line says how many were left out.</summary>
        public static List<string> DescribePublic(MenuNode root)
        {
            var r = new List<string>();
            int left = 0;
            foreach (var line in Describe(root))
            {
                int eq = line.LastIndexOf(" = ", StringComparison.Ordinal);
                int id; int.TryParse(eq >= 0 ? line.Substring(eq + 3) : "", out id);
                if (ShowsOpenWindow(eq >= 0 ? line.Substring(0, eq) : line, id)) left++;
                else r.Add(line);
            }
            if (left > 0) r.Add("(" + left + " item(s) naming open windows left out)");
            return r;
        }

        /// <summary>Resolves `cmd` in the menu of pid's main window now (the window to act on must be the active one).</summary>
        public static Resolved Resolve(uint pid, MenuCommand cmd)
        {
            MenuNode menu = null;
            try { menu = Read(Ui.MainWindow(pid)); } catch { }
            var r = Choose(menu, cmd);
            Last[cmd.Name] = r.How;
            // what the menu held when a command was not found by its text, for `doctor` (menu texts and ids only)
            // IT-952: without the titles of open windows (DescribePublic)
            if (!r.ByText && menu != null) Unmatched[cmd.Name] = DescribePublic(menu).Cast<object>().ToList();
            Ui.Trace("command " + cmd.Name + ": " + r.How);
            return r;
        }
    }
}
