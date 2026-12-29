using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace SideCompare
{
    public static class Report
    {
        const string Css = "body{font:14px 'Segoe UI',sans-serif;margin:24px;color:#222}table{border-collapse:collapse;width:100%;font:13px Consolas,monospace}"
            + "td,th{padding:2px 8px;vertical-align:top;border:1px solid #ddd;text-align:left}td.c{white-space:pre-wrap;word-break:break-all;width:48%}td.n{color:#888;text-align:right}"
            + ".d{background:#ffecec}.m{background:#e8f0fc}.g{background:#f6f8fa}mark{background:#ffc4c4}h1{font-size:20px}";

        static string E(string s) { return WebUtility.HtmlEncode(s); }

        public static string Head(string title, params string[] facts)
        {
            StringBuilder sb = new StringBuilder("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><title>" + E(title) + "</title><style>" + Css + "</style></head><body>\n<h1>" + E(title) + "</h1>\n");
            foreach (string f in facts) sb.Append("<p>").Append(E(f)).Append("</p>\n");
            return sb.ToString();
        }

        public static string TextHtml(TextDoc l, TextDoc r, IList<DiffRow> rows, CompareRules rules)
        {
            StringBuilder sb = new StringBuilder(Head("Text comparison", "From (left): " + l.Path, "To (right): " + r.Path, "Created: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm")));
            sb.Append("<table>\n");
            foreach (DiffRow d in rows)
            {
                string cls = d.Kind == RowKind.Same ? "" : d.Kind == RowKind.Minor ? " m" : " d";
                List<Span> a = null, b = null;
                if (d.Kind == RowKind.Diff) InlineDiff.Compute(l[d.L], r[d.R], rules.IgnoreCase, out a, out b);
                sb.Append("<tr>");
                Side(sb, l, d.L, a, cls); Side(sb, r, d.R, b, cls);
                sb.Append("</tr>\n");
            }
            return sb.Append("</table></body></html>\n").ToString();
        }

        static void Side(StringBuilder sb, TextDoc doc, int line, List<Span> marks, string cls)
        {
            if (line < 0) { sb.Append("<td class=\"n\"></td><td class=\"c g\"></td>"); return; }
            sb.Append("<td class=\"n\">").Append(line + 1).Append("</td><td class=\"c").Append(cls).Append("\">");
            string s = doc[line]; int p = 0;
            if (marks != null) foreach (Span m in marks)
            {
                sb.Append(E(s.Substring(p, m.Start - p))).Append("<mark>").Append(E(s.Substring(m.Start, m.Length))).Append("</mark>");
                p = m.End;
            }
            sb.Append(E(s.Substring(p))).Append("</td>");
        }

        /// <summary>A patch that git apply and patch accept. Rows must come from an exact comparison.</summary>
        public static string Unified(TextDoc l, TextDoc r, string leftName, string rightName, int context)
        {
            CompareRules exact = new CompareRules { IgnoreLeading = false, IgnoreTrailing = false };
            // Line endings are part of the compared text, so changes to them appear in the patch too.
            List<string> a = Records(l), b = Records(r);
            List<DiffRow> rows = LineAligner.Align(a, b, exact);
            StringBuilder sb = new StringBuilder();
            int i = 0, counted = 0, l0 = 0, r0 = 0;
            while (i < rows.Count)
            {
                while (i < rows.Count && rows[i].Kind == RowKind.Same) i++;
                if (i == rows.Count) break;
                int start = Math.Max(0, i - context), end = i, same = 0;
                for (int k = i; k < rows.Count && same <= context * 2; k++) { if (rows[k].Kind == RowKind.Same) same++; else { same = 0; end = k; } }
                end = Math.Min(rows.Count, end + context + 1);

                int la = 0, ra = 0;
                for (; counted < start; counted++) { if (rows[counted].L >= 0) l0++; if (rows[counted].R >= 0) r0++; }
                StringBuilder body = new StringBuilder(), adds = new StringBuilder();
                for (int k = start; k < end; k++)
                {
                    DiffRow d = rows[k];
                    if (d.L >= 0) la++;
                    if (d.R >= 0) ra++;
                    if (d.Kind == RowKind.Same) { body.Append(adds); adds.Clear(); Emit(body, ' ', a[d.L]); continue; }
                    if (d.L >= 0) Emit(body, '-', a[d.L]);
                    if (d.R >= 0) Emit(adds, '+', b[d.R]);
                }
                body.Append(adds);
                if (sb.Length == 0) sb.Append("--- ").Append(leftName).Append("\n+++ ").Append(rightName).Append('\n');
                sb.Append("@@ -").Append(la == 0 ? l0 : l0 + 1).Append(',').Append(la).Append(" +").Append(ra == 0 ? r0 : r0 + 1).Append(',').Append(ra).Append(" @@\n").Append(body);
                i = end;
            }
            return sb.ToString();
        }

        static List<string> Records(TextDoc d)
        {
            // Patches know only LF as a line break, so a lone CR stays inside its record.
            List<string> r = new List<string>();
            string open = "";
            for (int i = 0; i < d.Count; i++)
            {
                Line x = d.GetLine(i);
                open += x.Text + TextDoc.EolText(x.End);
                if (x.End == Eol.Cr) continue;
                if (open.Length > 0) r.Add(open);
                open = "";
            }
            return r;
        }

        static void Emit(StringBuilder sb, char mark, string record)
        {
            sb.Append(mark).Append(record);
            if (!record.EndsWith("\n")) sb.Append("\n\\ No newline at end of file\n");
        }

        public static string Grid(string title, string[] facts, string[] columns, IEnumerable<KeyValuePair<string, string[]>> rows)
        {
            StringBuilder sb = new StringBuilder(Head(title, facts));
            sb.Append("<table>\n<tr>");
            foreach (string c in columns) sb.Append("<th>").Append(E(c)).Append("</th>");
            sb.Append("</tr>\n");
            foreach (KeyValuePair<string, string[]> r in rows)
            {
                sb.Append("<tr class=\"").Append(r.Key).Append("\">");
                foreach (string c in r.Value) sb.Append("<td>").Append(E(c)).Append("</td>");
                sb.Append("</tr>\n");
            }
            return sb.Append("</table></body></html>\n").ToString();
        }
    }
}
