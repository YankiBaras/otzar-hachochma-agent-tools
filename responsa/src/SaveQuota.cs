// IT-933: Responsa's weekly text-save counter, READ ONLY.
//
// HARD RULE (Yanki and the development manager, 2026-11-30): the tool never writes, resets, edits or works around this
// counter or any other quota data, and never tries to make Responsa skip or miscount a save. It may only read the
// counter, save less, and stop before the limit. Nothing in this file opens Responsa.ini for writing.
//
// What is known (a pilot on Responsa 34; the format and the counting were measured here on Responsa 29):
//  - Responsa.ini, section [FileSavingParams], key Report=: comma-separated entries DDMMYY<amount>, one per day, the day's
//    total updated in place (29: "3011261457," became "3011263516," after one save).
//  - Before each TEXT save Responsa adds up the last 7 days; above its limit it adds "99MMYY<limit>" and refuses every
//    text save (the user's own too) with internal error 430. Results saves are not counted.
//  - IT-937: the Responsa Project's official position (its staff account on the project's official forum, threads t=126
//    and t=2569): the limit exists because of copyright and license clause 2.4, which bars "massive" printing, copying or
//    saving of texts; it is 200,000 characters per rolling 7 days; error 430 goes away only after a reinstall.
//  - IT-937 (item 14): so the block is permanent and any block entry reads as blocked. The tool names no other remedy.
//  - IT-937 (item 15): the official 200,000 is the limit on every version, except where a block entry or a measurement on
//    that version shows another value: on Responsa 34 a pilot measured 800,000 (its block entry). Where no block entry
//    confirms the figure on this version, limit_is_estimate stays true and the note cites the official source.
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
        /// <summary>IT-937 (item 15): the version whose limit was measured (800,000), and the Responsa Project's official limit, used on every other version.</summary>
        public const int MeasuredMajor = 34;
        public const long EstimatedLimit = 200000;
        /// <summary>IT-937 (item 15): the measured limit of a version, or the official EstimatedLimit (then `estimate` is true: not confirmed on this version).</summary>
        public static long LimitFor(int major, out bool estimate)
        {
            estimate = major != MeasuredMajor;
            return estimate ? EstimatedLimit : DefaultLimit;
        }
        public const int WindowDays = 7;
        public const double NearShare = 0.75;
        /// <summary>What one "חלון" save may add before anything was measured (largest measured on 29: 6,220; with room).</summary>
        public const long FirstPageEstimate = 15000;

        /// <summary>none (no counter yet), ok, near, blocked, unknown (format not understood), unreadable.</summary>
        public string State;
        public long Used;            // the last 7 days, today included
        public long Limit = DefaultLimit;
        public bool LimitEstimated;  // IT-937 (item 15): the official figure, not confirmed on this version by a measurement or a block entry
        public int Major;            // IT-937 (item 15): the Responsa version the limit is for (0: unknown)
        public bool BlockEntry;      // a 99MMYY... entry is in the counter
        public bool BlockInWindow;   // IT-934: a block entry of the month and year of a day in the 7-day window
        public bool Blocked;         // IT-937 (item 14): any block entry, or a counter at the limit
        public bool OldBlockOnly;    // IT-937 (item 14): blocked only by a block entry of an earlier month; a save is still tried
        // IT-937 (item 14): no `frees_on` any more: the Responsa Project states the block lasts until a reinstall, so no date is given
        public string Raw;           // the Report= value as read (digits and commas)
        public string Note;
        public string IniPath;
        public DateTime Today;
        public List<KeyValuePair<DateTime, long>> Entries = new List<KeyValuePair<DateTime, long>>();

        /// <summary>True when the counter was read and understood (only then can it stop a save).</summary>
        public bool Known { get { return State == "none" || State == "ok" || State == "near" || State == "blocked"; } }
        public long Remaining { get { return Math.Max(0, Limit - Used); } }

        // ------------------------------------------------------------------ reading
        /// <summary>
        /// Reads Responsa.ini of the install in use, shared for reading and writing so Responsa is never blocked.
        /// IT-937 (item 15): `major` is that install's version, for its limit.
        /// </summary>
        public static SaveQuota Read(string dataDir, int major)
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
                q = new SaveQuota { State = "unreadable", Today = DateTime.Today, Major = major };
                q.Note = File.Exists(ini) ? "Responsa.ini could not be read (" + error + ")" : "Responsa.ini was not found";
            }
            else q = Parse(text, DateTime.Today, major);
            q.IniPath = ini;
            return q;
        }

        static readonly Regex Entry = new Regex(@"^(\d{2})(\d{2})(\d{2})(\d{1,12})$");

        /// <summary>The counter as on Responsa 34, the version whose limit was measured (most offline tests use it).</summary>
        public static SaveQuota Parse(string iniText, DateTime today) { return Parse(iniText, today, MeasuredMajor); }

        /// <summary>The counter in an ini text, as of `today`, for Responsa `major`. Never guesses: anything not understood is "unknown".</summary>
        public static SaveQuota Parse(string iniText, DateTime today, int major)
        {
            bool est;
            var q = new SaveQuota { Today = today.Date, Major = major };
            q.Limit = LimitFor(major, out est); q.LimitEstimated = est;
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
            // the limit the block entry names (800000 on the pilot's 34) is this Responsa's own: no longer an estimate
            if (blockAmount > 0) { q.Limit = blockAmount; q.LimitEstimated = false; }
            q.Used = q.SumFor(q.Today);
            q.BlockInWindow = blockMonths.Any(b => BlockMonthInWindow(b.Key, b.Value, q.Today));
            // IT-937 (item 14): any block entry reads as blocked, whatever its month. This reverses IT-934's old-entry rule:
            // the Responsa Project states the block is lifted only by a reinstall. An entry of an earlier month only (OldBlockOnly) does not stop a save:
            // if Responsa saves, no error 430 comes and the tool goes on; if it refuses, error 430 says why.
            // At an estimated limit (item 15) without a block entry nothing is known to be blocked: the state stays "near",
            // and CheckSave still stops every save there (Used + estimate reaches the limit).
            if (q.BlockEntry || (q.Used >= q.Limit && !q.LimitEstimated))
            {
                q.State = "blocked"; q.Blocked = true;
                q.OldBlockOnly = q.BlockEntry && !q.BlockInWindow && q.Used < q.Limit;
                q.Note = q.BlockEntry ? BlockText : "the counter is at Responsa's limit: the next text save would make Responsa block text saving on this PC. " + BlockText;
                if (q.OldBlockOnly)
                    q.Note += ". The block entry looks old (" + string.Join(", ", blockMonths.Select(b => b.Key.ToString("00") + "/" + b.Value).ToArray())
                        + ", before the last 7 days), so the tool still tries a text save; if Responsa refuses it, it says error 430";
            }
            else q.State = q.Used >= NearShare * q.Limit ? "near" : "ok";
            if (q.LimitEstimated)
                q.Note = (q.Note != null ? q.Note + ". " : "") + LimitNote(q.Major);
            return q;
        }

        /// <summary>IT-937 (item 14): what the block is, as the Responsa Project states it. No other remedy is named.</summary>
        public const string BlockText = "Responsa itself blocks every text save on this PC, the user's own saves included (internal error 430). "
            + "The Responsa Project states that this limit protects copyright (license clause 2.4 bars massive copying or saving of texts) "
            + "and that the block is lifted only by reinstalling Responsa";

        /// <summary>IT-937 (item 15): where the limit comes from, when no block entry confirms it on this version.</summary>
        static string LimitNote(int major)
        {
            return "the limit (" + N(EstimatedLimit) + " per rolling 7 days) is the Responsa Project's official figure, stated by its staff on the project's official forum "
                + "(the reason: copyright, license clause 2.4). It is not confirmed on Responsa " + (major > 0 ? major.ToString() : "of this version")
                + " by a measurement or a block entry, so limit_is_estimate is true. On Responsa " + MeasuredMajor + " a pilot measured " + N(DefaultLimit) + ".";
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
            if (Blocked && !OldBlockOnly)
                return "Responsa's text-save quota is used up on this PC (" + UsedText() + " in the last 7 days" + (BlockEntry ? ", and Responsa wrote its block entry" : "") + "). "
                    + BlockText + ". The tool did not save anything. Search results and get_results still work.";
            if (Used + estimate >= Limit)
                return "Saving this text could reach Responsa's text-save quota (" + UsedText() + " used in the last 7 days; "
                    + "this save may add about " + N(estimate) + "). Above the limit Responsa blocks every text save on this PC, the user's own saves "
                    + "in their Responsa included, and the Responsa Project states that only a reinstall lifts that block, "
                    + "so the tool stopped before it. As older saves leave the 7-day window there is room again; for this save by " + Day(FitsOn(estimate))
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
            string usage = Known && State != "none" ? " The counter shows " + UsedText() + " used in the last 7 days." : "";
            // IT-937 (item 14): no date; the Responsa Project states the block lasts until a reinstall, the only remedy named
            return "Responsa refused to save the text with its internal error 430: its text-save quota is used up on this PC." + usage
                + " " + BlockText + ". The tool never changes this counter. Search results and get_results still work. (Responsa said: " + original + ")";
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
                if (LimitEstimated) r["limit_is_estimate"] = true;   // IT-937 (item 15)
                r["remaining"] = Remaining;
                r["blocked"] = Blocked;
                var days = Entries.Where(e => InWindow(e.Key, Today)).OrderBy(e => e.Key).Select(e => (object)(e.Key.ToString("yyyy-MM-dd") + ": " + e.Value)).ToList();
                if (days.Count > 0) r["days"] = days;
            }
            if (Raw != null) r["report_value"] = Raw;
            if (Note != null) r["note"] = Note;
            if (IniPath != null) r["ini"] = IniPath;
            r["about"] = "Responsa counts text saves (not results) per day over a rolling 7 days, and above the limit blocks all text saving on this PC until it is reinstalled (the Responsa Project's official position: copyright, license clause 2.4). Read only: the tool never changes it.";
            return r;
        }

        /// <summary>A line for a reply when the quota is near or blocked; null otherwise.</summary>
        public string Warning()
        {
            if (State == "near")
                return "Responsa's weekly text-save quota is " + (100 * Used / Math.Max(1, Limit)) + "% used (" + N(Used) + " of " + N(Limit) + " in the last 7 days). "
                    + "Above it Responsa blocks all text saving on this PC, the user's own included. Prefer search snippets; open texts only when needed, with a small max_chars. Tell the user.";
            if (State == "blocked") return CheckSave(0) ?? ("Responsa's save counter holds a block entry: " + Note);
            return null;
        }

        /// <summary>IT-934: "686,981 of 800,000"; IT-937 (item 15): "... (the official limit)" when it is not confirmed on this version.</summary>
        public string UsedText() { return N(Used) + " of " + N(Limit) + (LimitEstimated ? " (the Responsa Project's official limit)" : ""); }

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
