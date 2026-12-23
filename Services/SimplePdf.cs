using System.Globalization;
using System.Text;

namespace AeroFlow.Services
{
    /// <summary>
    /// Tiny dependency-free PDF writer (A4, Helvetica). Supports filled rectangles, lines and text, with
    /// several pages. Coordinates use millimetre-like points measured from the TOP-left corner.
    /// Avoids a third-party PDF package (and its licence) for a single-purpose ticket document.
    /// </summary>
    public sealed class SimplePdf
    {
        public const double Width = 595, Height = 842;
        public readonly record struct Rgb(double R, double G, double B);
        public static readonly Rgb Navy = new(.043, .141, .278), Blue = new(.043, .373, 1), Grey = new(.42, .48, .56),
            Light = new(.945, .96, .98), White = new(1, 1, 1), Ink = new(.06, .16, .29), Border = new(.82, .87, .93), Green = new(.07, .5, .29);

        private readonly List<StringBuilder> _pages = new();
        private StringBuilder Cur => _pages[^1];
        public SimplePdf() => NewPage();
        public void NewPage() => _pages.Add(new StringBuilder());

        private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        private static string C(Rgb c) => $"{F(c.R)} {F(c.G)} {F(c.B)}";

        public void Rect(double x, double top, double w, double h, Rgb fill) =>
            Cur.Append($"{C(fill)} rg {F(x)} {F(Height - top - h)} {F(w)} {F(h)} re f\n");

        public void Box(double x, double top, double w, double h, Rgb stroke, double lineWidth = 1) =>
            Cur.Append($"{C(stroke)} RG {F(lineWidth)} w {F(x)} {F(Height - top - h)} {F(w)} {F(h)} re S\n");

        public void Line(double x1, double top1, double x2, double top2, Rgb color, double lineWidth = 1) =>
            Cur.Append($"{C(color)} RG {F(lineWidth)} w {F(x1)} {F(Height - top1)} m {F(x2)} {F(Height - top2)} l S\n");

        public void Text(double x, double top, string text, double size = 10, bool bold = false, Rgb? color = null) =>
            Cur.Append($"BT /{(bold ? "F2" : "F1")} {F(size)} Tf {C(color ?? Ink)} rg {F(x)} {F(Height - top - size)} Td ({Escape(text)}) Tj ET\n");

        /// <summary>Right-aligned text (width estimated from average Helvetica glyph width).</summary>
        public void TextRight(double xRight, double top, string text, double size = 10, bool bold = false, Rgb? color = null) =>
            Text(xRight - text.Length * size * (bold ? 0.56 : 0.52), top, text, size, bold, color);

        private static string Escape(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in s)
            {
                char c = ch switch { '→' => '>', '⇄' => '=', '•' => '-', '–' => '-', '—' => '-', '’' => '\'', '“' => '"', '”' => '"', _ => ch };
                if (c > 255) c = '?';                       // outside WinAnsi/Latin-1
                if (c == '(' || c == ')' || c == '\\') sb.Append('\\');
                sb.Append(c);
            }
            return sb.ToString();
        }

        public byte[] Build()
        {
            var o = new StringBuilder("%PDF-1.4\n");
            var offsets = new List<int>();
            void Obj(string body) { offsets.Add(o.Length); o.Append($"{offsets.Count} 0 obj\n{body}\nendobj\n"); }

            int n = _pages.Count;
            Obj("<< /Type /Catalog /Pages 2 0 R >>");
            Obj($"<< /Type /Pages /Kids [{string.Join(" ", Enumerable.Range(0, n).Select(i => $"{5 + 2 * i} 0 R"))}] /Count {n} >>");
            Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
            Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
            for (int i = 0; i < n; i++)
            {
                Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {F(Width)} {F(Height)}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {6 + 2 * i} 0 R >>");
                var content = _pages[i].ToString();
                Obj($"<< /Length {content.Length} >>\nstream\n{content}endstream");
            }

            int xref = o.Length;
            o.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
            foreach (var off in offsets) o.Append($"{off:D10} 00000 n \n");
            o.Append($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
            return Encoding.Latin1.GetBytes(o.ToString());   // one char = one byte, so the xref offsets are exact
        }
    }
}
