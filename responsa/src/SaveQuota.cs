// IT-933: Responsa's weekly text-save counter, READ ONLY.
//
// HARD RULE (Yanki and the development manager, 2026-11-30): the tool never writes, resets, edits or works around this
// counter or any other quota data, and never tries to make Responsa skip or miscount a save. It may only read the
// counter, save less, and stop before the limit. Nothing in this file opens Responsa.ini for writing.
//
// What is known (a pilot on Responsa 34; the format and the counting were measured here on Responsa 29):
//  - Responsa.ini, section [FileSavingParams], key Report=: comma-separated entries DDMMYY<amount>, one per day, the day's
//    total updated in place (29: "3011261457," became "3011263516," after one save).
//  - Before each TEXT save Responsa adds up the last 7 days; above about 800,000 it adds "99MMYY800000" and refuses every
//    text save (the user's own too) with internal error 430 until the window passes. Results saves are not counted.
//  - The amount is not the characters saved: on 29 it was about the same for a Talmud page (3,167 chars, +3,122) and
//    2.3 times it for a Shulchan Aruch siman with its commentary marks (5,430 chars, +12,283). So the tool measures what
//    each of its saves added, never assumes it.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ResponsaMcp
{
    internal sealed class SaveQuota
    {
        public const long DefaultLimit = 800000;
        public const int WindowDays = 7;
        public const double NearShare = 0.75;
        /// <summary>What one "חלון" save may add before anything was measured (largest measured on 29: 6,220; with room).</summary>
        public const long FirstPageEstimate = 15000;

        /// <summary>none (no counter yet), ok, near, blocked, unknown (format not understood), unreadable.</summary>
        public string State;
        public long Used;            // the last 7 days, today included
        public long Limit = DefaultLimit;
        public bool BlockEntry;      // a 99MMYY... entry is in the counter
        public bool BlockInWindow;   // IT-934: a block entry of the month and year of a day in the 7-day window
        public bool Blocked;
        public DateTime? FreesOn;    // blocked: the day the saves now in the window have all left it
        public string Raw;           // the Report= value as read (digits and commas)
        public string Note;
        public string IniPath;
        public DateTime Today;
        public List<KeyValuePair<DateTime, long>> Entries = new List<KeyValuePair<DateTime, long>>();

        /// <summary>True when the counter was read and understood (only then can it stop a save).</summary>
        public bool Known { get { return State == "none" || State == "ok" || State == "near" || State == "blocked"; } }
        public long Remaining { get { return Math.Max(0, Limit - Used); } }

        // ------------------------------------------------------------------ reading
        /// <summary>Reads Responsa.ini of the install in use, shared for reading and writing so Responsa is never blocked.</summary>
        public static SaveQuota Read(string dataDir)
        {
            string ini = Path.Combine(dataDir ?? "", "Responsa.ini");
            SaveQuota q;
            string text = null, error = null;
            for (int i = 0; i < 5 && text == null; i++)
            {
                try
                {
                    if (!File.Exists(ini)) break;
                    using (var f = new FileStream(ini, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var r = new StreamReader(f, Encoding.Default, true))   // BOM decides: Responsa 29 writes UTF-16 LE
                        text = r.ReadToEnd();
                }
                catch (IOException e) { error = e.Message; System.Threading.Thread.Sleep(100); }
                catch (UnauthorizedAccessException e) { error = e.Message; break; }
            }
            if (text == null)
            {
                q = new SaveQuota { State = "unreadable", Today = DateTime.Today };
                q.Note = File.Exists(ini) ? "Responsa.ini could not be read (" + error + ")" : "Responsa.ini was not found";
            }
            else q = Parse(text, DateTime.Today);
            q.IniPath = ini;
            return q;
        }

        static readonly Regex Entry = new Regex(@"^(\d{2})(\d{2})(\d{2})(\d{1,12})$");

        /// <summary>The counter in an ini text, as of `today`. Never guesses: anything not understood is "unknown".</summary>
        public static SaveQuota Parse(string iniText, DateTime today)
        {
            var q = new SaveQuota { Today = today.Date };
            string value = null, section = null;
            foreach (var raw in (iniText ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("[") && line.EndsWith("]")) { section = line.Substring(1, line.Length - 2).Trim(); continue; }
                int eq = line.IndexOf('=');
                if (eq <= 0 || !string.Equals(section, "FileSavingParams", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(line.Substring(0, eq).Trim(), "Report", StringComparison.OrdinalIgnoreCase)) { value = line.Substring(eq + 1).Trim(); break; }
            }
            if (value == null) { q.State = "none"; q.Note = "Responsa has not counted any text save yet (no Report= in [FileSavingParams])"; return q; }
            q.Raw = value.Length > 300 ? value.Substring(0, 300) + "..." : value;
            var parts = value.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count == 0) { q.State = "none"; q.Note = "Report= is empty"; return q; }
            long blockAmount = 0;
            var blockMonths = new List<KeyValuePair<int, int>>();   // IT-934: (month, year) of each block entry
            foreach (var p in parts)
            {
                var m = Entry.Match(p);
                if (!m.Success) return Unknown(q, "entry '" + Short(p) + "' is not DDMMYY<amount>");
                int dd = int.Parse(m.Groups[1].Value), mm = int.Parse(m.Groups[2].Value), yy = int.Parse(m.Groups[3].Value);
                long amount = long.Parse(m.Groups[4].Value);
                if (dd == 99)
                {
                    if (mm < 1 || mm > 12) return Unknown(q, "block entry '" + Short(p) + "' has no valid month");
                    q.BlockEntry = true; blockAmount = Math.Max(blockAmount, amount);
                    blockMonths.Add(new KeyValuePair<int, int>(mm, 2000 + yy));
                    continue;
                }
                DateTime d;
                if (!DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value + "20" + m.Groups[3].Value, "ddMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                    return Unknown(q, "entry '" + Short(p) + "' has no valid date");
                q.Entries.Add(new KeyValuePair<DateTime, long>(d, amount));
            }
            // the limit the block entry names (800000 on the pilot's 34); else the one observed
            if (blockAmount > 0) q.Limit = blockAmount;
            q.Used = q.SumFor(q.Today);
            bool recent = q.Entries.Any(e => InWindow(e.Key, q.Today));
            // IT-934 (finding 11, Itamar Levi's review): a block entry counts only when its month and year are those of a
            // day in the 7-day window; an old block entry plus a recent save is not a block
            q.BlockInWindow = blockMonths.Any(b => BlockMonthInWindow(b.Key, b.Value, q.Today));
            if (q.Used >= q.Limit || (q.BlockInWindow && recent))
            {
                q.State = "blocked"; q.Blocked = true;
                // the saves now in the window have all left it the day after the newest is 7 days old
                var newest = q.Entries.Where(e => InWindow(e.Key, q.Today)).Select(e => e.Key).DefaultIfEmpty(q.Today).Max();
                q.FreesOn = newest.AddDays(WindowDays);
                q.Note = "Responsa blocks every text save on this PC, the user's own saves included (internal error 430), until the 7-day window passes";
            }
            else
            {
                q.State = q.Used >= NearShare * q.Limit ? "near" : "ok";
                if (q.BlockEntry) q.Note = q.BlockInWindow
                    ? "the counter still holds Responsa's block entry (99MMYY...), but no save of the last 7 days; Responsa is expected to save again (if not, it says error 430)"
                    : "the counter holds an old block entry (99MMYY..., of a month before the last 7 days); it is not taken as a block now (if Responsa still refuses, it says error 430)";
            }
            return q;
        }

        static SaveQuota Unknown(SaveQuota q, string why)
        {
            q.State = "unknown"; q.Entries.Clear(); q.Used = 0;
            q.Note = "the format of Responsa's save counter (Report=) is not understood on this version (" + why + "); usage is not shown and nothing is stopped because of it";
            return q;
        }
        static string Short(string s) { return s.Length > 24 ? s.Substring(0, 24) + "..." : s; }

        /// <summary>IT-934: whether a block entry of month/year is of the month of a day in the 7 days ending on `today`.</summary>
        public static bool BlockMonthInWindow(int month, int year, DateTime today)
        {
            for (int k = 0; k < WindowDays; k++)
            {
                var d = today.Date.AddDays(-k);
                if (d.Month == month && d.Year == year) return true;
            }
            return false;
        }

        /// <summary>The window Responsa adds up: the 7 days ending on `day` (a date after it, from a changed clock, counts too).</summary>
        public static bool InWindow(DateTime entry, DateTime day) { return entry >= day.AddDays(-(WindowDays - 1)); }
        public long SumFor(DateTime day) { return Entries.Where(e => InWindow(e.Key, day)).Sum(e => e.Value); }

        /// <summary>The first day after today on which `amount` more fits under the limit, as the entries read now leave the window.</summary>
        public DateTime FitsOn(long amount)
        {
            for (int k = 1; k <= WindowDays + 1; k++)
            {
                var d = Today.AddDays(k);
                long inWindow = Entries.Where(e => e.Key >= d.AddDays(-(WindowDays - 1))).Sum(e => e.Value);
                if (inWindow + amount < Limit) return d;
            }
            return Today.AddDays(WindowDays + 1);
        }

        // ------------------------------------------------------------------ the stop-before-limit rule
        /// <summary>
        /// Null when a save estimated to add `estimate` may go ahead; else why not. Only a counter that was read and
        /// understood stops a save: "unknown" and "unreadable" never do (no blocking on a guess).
        /// </summary>
        public string CheckSave(long estimate)
        {
            if (!Known) return null;
            if (Blocked)
                return "Responsa's weekly text-save quota is used up on this PC (" + N(Used) + " of " + N(Limit) + " in the last 7 days). "
                    + "Responsa refuses every text save until the 7-day window passes, the user's own saves in their Responsa included; "
                    + "expected again by " + Day(FreesOn) + ". The tool did not save anything. Search results and get_results still work.";
            if (Used + estimate >= Limit)
                return "Saving this text could reach Responsa's weekly text-save quota (" + N(Used) + " of " + N(Limit) + " used in the last 7 days; "
                    + "this save may add about " + N(estimate) + "). Above the limit Responsa blocks every text save for days, the user's own saves "
                    + "in their Responsa included, so the tool stopped before it. Room for this is expected by " + Day(FitsOn(estimate))
                    + ". Use the search snippets and get_results meanwhile, or a smaller max_chars.";
            return null;
        }

        // ------------------------------------------------------------------ error 430
        static readonly Regex Error430 = new Regex(@"(?<!\d)430(?!\d)");
        /// <summary>
        /// Responsa's own message for a refused text save ("תקלה פנימית מס' 430"). IT-934 (finding 8): applied only to the
        /// text of a Responsa dialog (Ui.DialogError), and it needs Responsa's own word "תקלה": a tool message such as
        /// "Responsa ... the range 430-449" is not it.
        /// </summary>
        public static bool Is430(string dialogText) { return dialogText != null && Error430.IsMatch(dialogText) && dialogText.Contains("תקלה"); }

        public string Explain430(string original)
        {
            string usage = Known && State != "none" ? " The counter shows " + N(Used) + " of " + N(Limit) + " used in the last 7 days." : "";
            string until = Blocked && FreesOn.HasValue ? " Expected to work again by " + Day(FreesOn) + "." :
                Known && Entries.Count > 0 ? " Expected to work again by " + Day(Entries.Max(e => e.Key).AddDays(WindowDays)) + " at the latest." : "";
            return "Responsa refused to save the text with its internal error 430: its weekly text-save quota is used up on this PC." + usage
                + " Until the 7-day window passes Responsa refuses every text save, the user's own saves in their Responsa included." + until
                + " The tool never changes this counter. Search results and get_results still work. (Responsa said: " + original + ")";
        }

        // ------------------------------------------------------------------ reporting
        public Dictionary<string, object> Report()
        {
            var r = new Dictionary<string, object>();
            r["state"] = State;
            if (Known)
            {
                r["used_last_7_days"] = Used;
                r["limit"] = Limit;
                r["remaining"] = Remaining;
                r["blocked"] = Blocked;
                if (FreesOn.HasValue) r["frees_on"] = Day(FreesOn);
                var days = Entries.Where(e => InWindow(e.Key, Today)).OrderBy(e => e.Key).Select(e => (object)(e.Key.ToString("yyyy-MM-dd") + ": " + e.Value)).ToList();
                if (days.Count > 0) r["days"] = days;
            }
            if (Raw != null) r["report_value"] = Raw;
            if (Note != null) r["note"] = Note;
            if (IniPath != null) r["ini"] = IniPath;
            r["about"] = "Responsa counts text saves (not results) per day and blocks all text saving on this PC above the limit for 7 days. Read only: the tool never changes it.";
            return r;
        }

        /// <summary>A line for a reply when the quota is near or blocked; null otherwise.</summary>
        public string Warning()
        {
            if (State == "near")
                return "Responsa's weekly text-save quota is " + (100 * Used / Math.Max(1, Limit)) + "% used (" + N(Used) + " of " + N(Limit) + " in the last 7 days). "
                    + "Above it Responsa blocks all text saving on this PC, the user's own included. Prefer search snippets; open texts only when needed, with a small max_chars. Tell the user.";
            if (State == "blocked") return CheckSave(0);
            return null;
        }

        /// <summary>IT-934: "686,981 of 800,000".</summary>
        public string UsedText() { return N(Used) + " of " + N(Limit); }

        static string N(long v) { return v.ToString("N0", CultureInfo.InvariantCulture); }
        static string Day(DateTime? d) { return d.HasValue ? d.Value.ToString("yyyy-MM-dd") : "an unknown date"; }
    }
}

namespace ResponsaMcp
{
    /// <summary>IT-933: a text save the tool did not make, or Responsa refused, because of the weekly quota.</summary>
    internal sealed class QuotaError : ToolError
    {
        public QuotaError(string message) : base(message) { }
    }
}
