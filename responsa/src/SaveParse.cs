// IT-780: parsing of the files Responsa writes with File → Save (Unicode text).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ResponsaMcp
{
    internal sealed class ResultItem
    {
        public int Number;
        public string Source;
        public string Snippet;
    }

    internal static class SaveParse
    {
        /// <summary>Reads a saved file: UTF-16 with BOM as Responsa writes it; falls back to UTF-8 / cp1255.</summary>
        public static string ReadSaved(string path) { return ReadSaved(path, 10000); }

        /// <summary>
        /// IT-789 (found by the live test): Ui.SaveVia can return while Responsa still has the file open for writing
        /// ("being used by another process"). The file is read only once it can be opened with no sharing, i.e. once
        /// Responsa has closed it, so a half-written file is never parsed. Waits up to waitMs, then fails as before.
        /// IT-827: both failures are ToolErrors that say what happened (a pilot user got a raw FileNotFoundException).
        /// </summary>
        public static string ReadSaved(string path, int waitMs)
        {
            byte[] b = null;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (b == null)
            {
                try
                {
                    using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                        b = new byte[f.Length];
                        int n = 0;
                        while (n < b.Length) { int r = f.Read(b, n, b.Length - n); if (r <= 0) break; n += r; }
                    }
                }
                catch (IOException)
                {
                    if (!File.Exists(path))
                        throw new ToolError(Ui.Version + " did not save to the tool's path (" + path + "); nothing was read. Please report this with the output of responsa-mcp.exe doctor.");
                    if (sw.ElapsedMilliseconds >= waitMs) throw new ToolError(Ui.Version + " kept the saved file open for more than " + waitMs / 1000.0 + " s; nothing was read");
                    System.Threading.Thread.Sleep(100);
                }
            }
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            return Encoding.GetEncoding(1255).GetString(b);
        }

        static readonly Regex ItemLine = new Regex(@"^\s?(\d+)\.\s{2}(\S.*?)\s*$");

        /// <summary>
        /// Results file:  "החיפוש : &lt;query&gt;", a line of '=', then for each result
        /// " N.  &lt;source line&gt;" followed by snippet lines.
        /// </summary>
        public static List<ResultItem> ParseResults(string text, out string query)
        {
            query = null;
            var items = new List<ResultItem>();
            ResultItem cur = null; var snippet = new StringBuilder();
            foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.TrimEnd();
                if (query == null && line.StartsWith("החיפוש :")) { query = line.Substring("החיפוש :".Length).Trim(); continue; }
                if (cur == null && (line.Trim().Length == 0 || Regex.IsMatch(line.Trim(), "^=+$"))) continue;
                var m = ItemLine.Match(line);
                // IT-937 (finding 5): after the first result, only the next number starts a result. A snippet line that
                // looks like " 57.  text" was taken as a result before, and CheckRange then failed on every retry.
                // A save that skips a number (1,2,3,5) therefore parses short, and CheckRange still refuses it.
                int num;
                if (m.Success && int.TryParse(m.Groups[1].Value, out num) && (cur == null || num == cur.Number + 1))
                {
                    if (cur != null) { cur.Snippet = snippet.ToString().Trim(); items.Add(cur); }
                    cur = new ResultItem { Number = num, Source = m.Groups[2].Value.Trim() };
                    snippet.Length = 0;
                    continue;
                }
                if (cur != null && line.Trim().Length > 0) { if (snippet.Length > 0) snippet.Append(' '); snippet.Append(line.Trim()); }
            }
            if (cur != null) { cur.Snippet = snippet.ToString().Trim(); items.Add(cur); }
            return items;
        }

        /// <summary>
        /// IT-793: a results save must hold exactly results from..to. Measured on Responsa 29: the "N." of each saved
        /// result is its real number in the search (marking only 3 saves " 3."; marking 1-3 and 5-6 saves 1,2,3,5,6),
        /// so the numbers identify the results. Returns null when the numbers are exactly from..to in order, otherwise
        /// what is wrong (the caller fails; it never returns such a save).
        /// </summary>
        public static string CheckRange(IList<ResultItem> items, int from, int to)
        {
            int want = to - from + 1;
            bool ok = items.Count == want;
            for (int i = 0; ok && i < items.Count; i++) ok = items[i].Number == from + i;
            if (ok) return null;
            var nums = new List<string>();
            for (int i = 0; i < items.Count && i < 12; i++) nums.Add(items[i].Number.ToString());
            if (items.Count > 12) nums.Add("...");
            return string.Format("asked for results {0}-{1} ({2}), Responsa saved {3}: {4}", from, to, want, items.Count,
                items.Count == 0 ? "none" : string.Join(",", nums.ToArray()));
        }

        // ------------------------------------------------------------------ IT-933: a text saved page by page
        /// <summary>
        /// IT-933: one "חלון" save split into its header line (Responsa 29 writes the title and the part shown, e.g.
        /// "... סימן רסג הקדמה - סעיף ח"), and its body as saved (the '=' line and the closing '*' line removed, the rest
        /// untouched, so the next page can be joined exactly).
        /// </summary>
        public static string PageBody(string saved, out string header)
        {
            bool startsBlank, endsBlank;
            return PageBody(saved, out header, out startsBlank, out endsBlank);
        }
        static string PageBody(string saved, out string header, out bool startsBlank, out bool endsBlank)
        {
            header = null;
            var lines = new List<string>(Lf(saved ?? "").Split('\n'));
            int start = 0;
            if (lines.Count > 1 && Regex.IsMatch(lines[1].Trim(), "^=+$")) { header = lines[0].Trim(); start = 2; }
            int end = lines.Count;
            while (end > start && lines[end - 1].Trim().Length == 0) end--;
            if (end > start && Regex.IsMatch(lines[end - 1].Trim(), @"^\*[\*\s]*$")) end--;   // the closing '*' line
            // a page that ends or starts with an empty line meets the next or last one at a paragraph break
            endsBlank = end > start && lines[end - 1].Trim().Length == 0;
            startsBlank = end > start && lines[start].Trim().Length == 0;
            while (end > start && lines[end - 1].Trim().Length == 0) end--;
            return string.Join("\n", lines.GetRange(start, end - start).ToArray());
        }

        /// <summary>Overlaps shorter than this are not trusted mid-line (a short repeat is more likely chance than the same line).</summary>
        public const int MinOverlap = 12;

        /// <summary>
        /// IT-933: the longest end of `a` that `b` starts with, compared with every run of spaces and line breaks taken as
        /// one space; returns where in `b` the part after it starts, or -1 if none. Whitespace is not compared because a
        /// page joins the last at a line break where the text has a space.
        /// IT-937 (finding 10): the overlap must start at a word start in `a` and end at a word end in `b`, so a page
        /// ending "...שאמר רבי יוחנן" no longer drops a next page's "אמר רבי יוחנן". It need not start at a line start:
        /// Responsa saves a paragraph as one line, and the measured repeat at the default window size (120 chars, the
        /// partly shown display line, IT-933 spike) starts inside a paragraph. MinOverlap applies to such an overlap. A
        /// shorter one counts only as whole lines (a line start in `a` to a line end in `b`), so a short last line
        /// (a heading such as "סעיף ח") that the next page repeats is kept once.
        /// </summary>
        public static int Overlap(string a, string b)
        {
            List<int> aAt, bAt;
            string na = Squeeze(a, out aAt), nb = Squeeze(b, out bAt);
            for (int k = Math.Min(na.Length, nb.Length); k >= 1; k--)
            {
                int s = na.Length - k;
                if (string.CompareOrdinal(na, s, nb, 0, k) != 0) continue;
                if (na[s] == ' ' || (s > 0 && na[s - 1] != ' ')) continue;          // starts inside a word of `a`
                if (nb[k - 1] == ' ' || (k < nb.Length && nb[k] != ' ')) continue;   // ends inside a word of `b`
                if (k < MinOverlap && !(LineBreakBefore(a, aAt[s]) && LineBreakAfter(b, bAt[k - 1]))) continue;
                return bAt[k - 1] + 1;
            }
            return -1;
        }
        /// <summary>IT-937: only whitespace between the start of `s` or a line break and position i.</summary>
        static bool LineBreakBefore(string s, int i)
        {
            for (int j = i - 1; j >= 0; j--) { if (s[j] == '\n') return true; if (!char.IsWhiteSpace(s[j])) return false; }
            return true;
        }
        /// <summary>IT-937: only whitespace between position i and a line break or the end of `s`.</summary>
        static bool LineBreakAfter(string s, int i)
        {
            for (int j = i + 1; j < s.Length; j++) { if (s[j] == '\n') return true; if (!char.IsWhiteSpace(s[j])) return false; }
            return true;
        }
        /// <summary>Whitespace runs as one space, the ends trimmed; `at[i]` is where character i came from.</summary>
        static string Squeeze(string s, out List<int> at)
        {
            var sb = new StringBuilder(); at = new List<int>();
            bool space = false;
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsWhiteSpace(s[i])) { space = sb.Length > 0; continue; }
                if (space) { sb.Append(' '); at.Add(i - 1); space = false; }
                sb.Append(s[i]); at.Add(i);
            }
            return sb.ToString();
        }

        /// <summary>
        /// IT-933: joins the "חלון" saves of one text, taken one page down from each other. Measured on Responsa 29: a
        /// page starts where the last one ended (then nothing repeats) or repeats its partly shown last line (121 chars
        /// at the default window size); the last page, stopped at the end of the text, repeats more. The repeat is found
        /// as the longest overlap and kept once; without one the pages are adjacent (joined at a paragraph break when
        /// either page shows an empty line there). Joined this way the pages of שו"ע או"ח רסג gave exactly the text of
        /// one "הכל" save. Lines are trimmed and runs of empty lines kept as one.
        /// </summary>
        public static string MergePages(IList<string> saves, out string firstHeader, out string lastHeader)
        {
            firstHeader = lastHeader = null;
            string merged = null; bool lastEndsBlank = false;
            foreach (var s in saves)
            {
                string header; bool startsBlank, endsBlank;
                string body = Clean(PageBody(s, out header, out startsBlank, out endsBlank));
                if (firstHeader == null) firstHeader = header;
                lastHeader = header;
                if (merged == null) merged = body;
                else
                {
                    int cut = Overlap(merged, body);
                    if (cut >= 0) merged = Clean(merged + body.Substring(cut));
                    else merged = merged + (lastEndsBlank || startsBlank ? "\n\n" : "\n") + body;
                }
                lastEndsBlank = endsBlank;
            }
            return merged ?? "";
        }

        /// <summary>Lines trimmed at the end, runs of empty lines kept as one, the whole trimmed.</summary>
        public static string Clean(string text)
        {
            var sb = new StringBuilder(); bool blank = false;
            foreach (var raw in Lf(text).Split('\n'))
            {
                string line = raw.TrimEnd();
                if (line.Length == 0) { if (!blank && sb.Length > 0) sb.Append('\n'); blank = true; continue; }
                blank = false; sb.Append(line).Append('\n');
            }
            return sb.ToString().Trim();
        }
        static string Lf(string s) { return s.Replace("\r\n", "\n"); }

        /// <summary>
        /// IT-933 (review round 1): after the first page, how many more "חלון" pages the request needs, and whether the
        /// page cap stops it first. Returns "pages" or "cap" (more than maxPages in all: the call stops at maxPages
        /// pages, truncated, and the rest is not saved). Never "הכל": once a page of a text is saved and counted, a
        /// "הכל" save of the same text would count that page a second time with the whole source. The whole text is
        /// estimated from the view: `lines` lines a page, `max` the last first line (TextScroll.Last, IT-949), so about
        /// max + lines lines, at chars1 / lines characters a line.
        /// </summary>
        public static string PlanRest(int chars1, int lines, int pos, int max, int maxChars, int pagesSoFar, int maxPages, out int pages, out long estimatedTotal)
        {
            lines = Math.Max(1, lines); chars1 = Math.Max(1, chars1);
            estimatedTotal = (long)chars1 * (max + lines) / lines;
            int toEnd = Math.Max(1, (int)Math.Ceiling((max - pos) / (double)lines));   // more pages to the end (the last one stops at max)
            long want = Math.Min(maxChars, estimatedTotal) - (long)chars1 * pagesSoFar;
            pages = Math.Min(toEnd, Math.Max(1, (int)Math.Ceiling(want / (double)chars1)));
            if (pagesSoFar + pages > maxPages) { pages = Math.Max(0, maxPages - pagesSoFar); return "cap"; }
            return "pages";
        }

        /// <summary>
        /// IT-933 (review round 1): characters in a line of the maximized text window, as measured on Responsa 29
        /// (שו"ע או"ח רסג: 2,659 characters in a page of 29 lines, 91.7 a line).
        /// </summary>
        public const int CharsPerLine = 92;

        /// <summary>
        /// IT-933: before anything is saved, whether one "הכל" save is the cheapest way to answer: the text has more than
        /// one page (max &gt; 0; `max` is TextScroll.Last, IT-949), its page height is known (`lines`, from a page down and back, which saves nothing), and
        /// at CharsPerLine the whole text, about (max + lines) lines, fits in maxChars. Then pages would save all of it
        /// too, and each page past the first repeats part of the last (measured on 29: 3 pages of שו"ע או"ח רסג counted
        /// 17,019, one "הכל" 12,283). This is decided only before the first save; after a page, never "הכל" (PlanRest).
        /// </summary>
        public static bool AllAtOnce(int max, int lines, int maxChars)
        {
            return max > 0 && lines > 0 && (long)(max + lines) * CharsPerLine <= maxChars;
        }

        /// <summary>
        /// IT-934 (finding 9, Itamar Levi's review): after a page down that did not move the view, whether the text was
        /// saved to its end: only when the view is at its end (before or now). A view that stopped short of its end (it did
        /// not move within 3 s) is not the end: the text is truncated, never "complete" with a partial chars_total.
        /// IT-949: "at its end" is TextScroll.AtEnd, which counts nPage, so a standard scroll bar (Responsa 31/34, suspected)
        /// whose page down stops at its last first-line is the end too. And measured on Responsa 29 (2026-12-02): a text
        /// that fits the window has nMax 1, not 0, and no scroll message moves it (SB_PAGEDOWN, SB_LINEDOWN, SB_BOTTOM);
        /// a text two lines longer than the window has nMax 2 and pages to 2. So a view that did not move with at most one
        /// line to its last first-line (and the same range) is the end. A view that stops more than a line short is not.
        /// </summary>
        public static bool EndReached(Ui.TextScroll prev, Ui.TextScroll now)
        {
            if (prev != null && prev.AtEnd) return true;
            if (now == null || prev == null || now.Pos != prev.Pos || now.Max != prev.Max || now.Page != prev.Page) return false;
            return now.AtEnd || now.Last - now.Pos <= 1;
        }

        /// <summary>
        /// IT-934: true when a text has nothing but whitespace and '*'. A pilot on Responsa 34 found that when Responsa
        /// refuses a text save (error 430, its weekly quota), it still writes the file with only its closing line of
        /// asterisks and says "הקובץ נשמר". Such a text is never a result. A real text with a line of asterisks in it
        /// (a section break) has other characters too, so it is not blank.
        /// </summary>
        public static bool IsBlank(string text)
        {
            foreach (char c in text ?? "") if (!char.IsWhiteSpace(c) && c != '*') return false;
            return true;
        }

        /// <summary>IT-934: a saved text file (page or whole) that holds no text: empty, or only its title and asterisks.</summary>
        public static bool SavedNothing(string saved)
        {
            string title;
            return IsBlank(ParseText(saved ?? "", out title));
        }

        /// <summary>Text file: source title, a line of '=', the text, and a closing line of '*'.</summary>
        public static string ParseText(string text, out string title)
        {
            title = null;
            var lines = new List<string>(text.Replace("\r\n", "\n").Split('\n'));
            int start = 0;
            if (lines.Count > 1 && Regex.IsMatch(lines[1].Trim(), "^=+$")) { title = lines[0].Trim(); start = 2; }
            int end = lines.Count;
            while (end > start && (lines[end - 1].Trim().Length == 0 || Regex.IsMatch(lines[end - 1].Trim(), @"^[\*\s]+$"))) end--;
            var sb = new StringBuilder();
            for (int i = start; i < end; i++) sb.Append(lines[i].TrimEnd()).Append('\n');
            return sb.ToString().Trim();
        }
    }
}
