using System.Globalization;
using System.Text;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.Reports;

/// <summary>Charts drawn as SVG for the PDF reports: deterministic, same layout every time.</summary>
public static class SvgCharts
{
    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    public static string SliceColor(int index, string key) => key == "__other" ? Palette.Other : Palette.Series(index);

    public static string Donut(IReadOnlyList<Slice> slices, double size)
    {
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(size)}\" height=\"{F(size)}\" viewBox=\"0 0 {F(size)} {F(size)}\">");
        var cx = size / 2;
        var r = size / 2 - 2;
        var inner = r * 0.62;
        var total = slices.Sum(s => (double)s.Amount);
        if (total <= 0)
        {
            sb.Append($"<circle cx=\"{F(cx)}\" cy=\"{F(cx)}\" r=\"{F((r + inner) / 2)}\" fill=\"none\" stroke=\"{Palette.Hairline}\" stroke-width=\"{F(r - inner)}\"/>");
        }
        else if (slices.Count == 1)
        {
            sb.Append($"<circle cx=\"{F(cx)}\" cy=\"{F(cx)}\" r=\"{F((r + inner) / 2)}\" fill=\"none\" stroke=\"{SliceColor(0, slices[0].Key)}\" stroke-width=\"{F(r - inner)}\"/>");
        }
        else
        {
            var angle = -Math.PI / 2;
            for (var i = 0; i < slices.Count; i++)
            {
                var sweep = (double)slices[i].Amount / total * Math.PI * 2;
                if (sweep <= 0) continue;
                var a0 = angle;
                var a1 = angle + sweep;
                angle = a1;
                var large = sweep > Math.PI ? 1 : 0;
                double X(double rad, double a) => cx + rad * Math.Cos(a);
                double Y(double rad, double a) => cx + rad * Math.Sin(a);
                sb.Append($"<path d=\"M{F(X(r, a0))} {F(Y(r, a0))} A{F(r)} {F(r)} 0 {large} 1 {F(X(r, a1))} {F(Y(r, a1))} L{F(X(inner, a1))} {F(Y(inner, a1))} A{F(inner)} {F(inner)} 0 {large} 0 {F(X(inner, a0))} {F(Y(inner, a0))} Z\" fill=\"{SliceColor(i, slices[i].Key)}\" stroke=\"#ffffff\" stroke-width=\"2\" stroke-linejoin=\"round\"/>");
            }
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>The income and the expenses (and the deferred purchases, when there are any) of each day, month or year side by side, with a hairline grid and a few axis labels.</summary>
    public static string Bars(IReadOnlyList<Bar> bars, double width, double height, string currency)
    {
        const double left = 52, bottom = 18, top = 6, right = 4;
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(width)}\" height=\"{F(height)}\" viewBox=\"0 0 {F(width)} {F(height)}\" font-family=\"Inter\">");
        var max = bars.Count == 0 ? 0 : (double)bars.Max(b => Math.Max(Math.Max(b.Expenses, b.Earnings), b.Deferred));
        // Two bars a day, month or year: the income, then the expenses; a third for the deferred purchases.
        var sets = bars.Any(b => b.Deferred > 0) ? 3 : 2;
        var niceMax = NiceCeiling(max);
        var plotW = width - left - right;
        var plotH = height - top - bottom;
        for (var i = 0; i <= 4; i++)
        {
            var v = niceMax * i / 4;
            var y = top + plotH - plotH * i / 4;
            sb.Append($"<line x1=\"{F(left)}\" x2=\"{F(width - right)}\" y1=\"{F(y)}\" y2=\"{F(y)}\" stroke=\"{(i == 0 ? "#d6d5d0" : "#eeede9")}\" stroke-width=\"0.5\"/>");
            sb.Append($"<text x=\"{F(left - 6)}\" y=\"{F(y + 2.5)}\" font-size=\"7\" fill=\"{Palette.InkMuted}\" text-anchor=\"end\">{Escape(Formatting.Money((decimal)v, currency, whole: true))}</text>");
        }
        if (bars.Count > 0)
        {
            var band = plotW / bars.Count;
            var barW = Math.Max(0.8, Math.Min(band * 0.72 / sets, 13));
            var gap = Math.Min(1, barW / 4);
            // Every day of a month is labelled, 1 to the last; longer series keep about twelve labels.
            var labelEvery = bars.Count <= 31 ? 1 : (int)Math.Ceiling(bars.Count / 12.0);
            for (var i = 0; i < bars.Count; i++)
            {
                var start = left + band * i + (band - barW * sets - gap * (sets - 1)) / 2;
                foreach (var (v, x, color) in new[] { ((double)bars[i].Earnings, start, Palette.Positive), ((double)bars[i].Expenses, start + barW + gap, Palette.Negative),
                    ((double)bars[i].Deferred, start + (barW + gap) * 2, Palette.DeferredBar) })
                {
                    if (v <= 0 || niceMax <= 0) continue;
                    var h = Math.Max(1, plotH * v / niceMax);
                    var y = top + plotH - h;
                    var rad = Math.Min(2, Math.Min(barW / 2, h));
                    sb.Append($"<path d=\"M{F(x)} {F(top + plotH)} L{F(x)} {F(y + rad)} Q{F(x)} {F(y)} {F(x + rad)} {F(y)} L{F(x + barW - rad)} {F(y)} Q{F(x + barW)} {F(y)} {F(x + barW)} {F(y + rad)} L{F(x + barW)} {F(top + plotH)} Z\" fill=\"{color}\"/>");
                }
                var showLabel = labelEvery == 1 || i == 0 || (i + 1) % labelEvery == 0;
                if (showLabel)
                    sb.Append($"<text x=\"{F(left + band * i + band / 2)}\" y=\"{F(height - 5)}\" font-size=\"7\" fill=\"{Palette.InkMuted}\" text-anchor=\"middle\">{Escape(bars[i].Label)}</text>");
            }
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>A line of the chart of the expenses per category: its colour, its value at each point, how thick it is.</summary>
    public sealed record Line(string Color, double[] Values, double Width);

    /// <summary>The chart of the expenses per category: what a point stands for ("day" or "month"), the label of each point, the lines.</summary>
    public sealed record LineSet(string Unit, string[] Labels, List<Line> Lines);

    /// <summary>
    /// The expenses of the five largest categories (<paramref name="categories"/>, largest first: the colours of the pie)
    /// and of the five together, one point a day for a period within one month, else one a month (the screen's axis).
    /// Nested categories count in their first-level one when <paramref name="topLevel"/>. <paramref name="deferred"/>: the
    /// purchases of a deferred debit card instead of the expenses.
    /// </summary>
    public static LineSet CategoryLines(PeriodSummary s, IReadOnlyList<TransactionView> operations, IReadOnlyList<Slice> categories, bool topLevel, bool deferred = false)
    {
        var from = DateOnly.ParseExact(s.From, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var to = DateOnly.ParseExact(s.To, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var byDay = s.From[..7] == s.To[..7];
        var points = new List<string>();
        if (byDay) for (var d = from; d <= to; d = d.AddDays(1)) points.Add(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        else for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1)) points.Add(m.ToString("yyyy-MM", CultureInfo.InvariantCulture));
        var index = points.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i, StringComparer.Ordinal);
        var top = categories.Take(5).Select(c => c.Key).ToList();
        var values = top.ToDictionary(k => k, _ => new double[points.Count], StringComparer.Ordinal);
        var together = new double[points.Count];
        foreach (var t in operations)
        {
            // Expenses only, in the currency of the period (an operation without a rate for its day is outside every
            // total, and so is a deferred purchase).
            if (t.Deferred != deferred || t.Currency != s.Currency || (!deferred && (t.Amount >= 0 || Model.Categories.IsTransfer(t.CategoryId)))) continue;
            var key = topLevel ? Model.Categories.Root(t.CategoryId).Id : t.CategoryId;
            if (!values.TryGetValue(key, out var line) || !index.TryGetValue(byDay ? t.Date : t.Date[..7], out var i)) continue;
            line[i] -= (double)t.Amount;
            together[i] -= (double)t.Amount;
        }
        var years = s.From[..4] != s.To[..4];
        var labels = points.Select(p => byDay ? int.Parse(p[8..], CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
            : new DateOnly(int.Parse(p[..4], CultureInfo.InvariantCulture), int.Parse(p[5..7], CultureInfo.InvariantCulture), 1).ToString(years ? "MMM yyyy" : "MMM", Formatting.English)).ToArray();
        var lines = new List<Line> { new(Palette.Ink, together, 2.2) };
        lines.AddRange(top.Select((k, i) => new Line(SliceColor(i, k), values[k], 1.4)));
        return new LineSet(byDay ? "day" : "month", labels, lines);
    }

    /// <summary>The lines of <see cref="CategoryLines"/> over a hairline grid, the first (the five together) drawn last, on top.</summary>
    public static string Lines(LineSet set, double width, double height, string currency)
    {
        const double left = 52, bottom = 18, top = 6, right = 8;
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(width)}\" height=\"{F(height)}\" viewBox=\"0 0 {F(width)} {F(height)}\" font-family=\"Inter\">");
        var max = set.Lines.Count == 0 ? 0 : set.Lines.Max(l => l.Values.DefaultIfEmpty(0).Max());
        var niceMax = NiceCeiling(max);
        var plotW = width - left - right;
        var plotH = height - top - bottom;
        for (var i = 0; i <= 4; i++)
        {
            var v = niceMax * i / 4;
            var y = top + plotH - plotH * i / 4;
            sb.Append($"<line x1=\"{F(left)}\" x2=\"{F(width - right)}\" y1=\"{F(y)}\" y2=\"{F(y)}\" stroke=\"{(i == 0 ? "#d6d5d0" : "#eeede9")}\" stroke-width=\"0.5\"/>");
            sb.Append($"<text x=\"{F(left - 6)}\" y=\"{F(y + 2.5)}\" font-size=\"7\" fill=\"{Palette.InkMuted}\" text-anchor=\"end\">{Escape(Formatting.Money((decimal)v, currency, whole: true))}</text>");
        }
        var n = set.Labels.Length;
        double X(int i) => n == 1 ? left + plotW / 2 : left + plotW * i / (n - 1);
        double Y(double v) => top + plotH - (niceMax > 0 ? plotH * v / niceMax : 0);
        var every = n <= 31 ? 1 : (int)Math.Ceiling(n / 12.0);
        for (var i = 0; i < n; i++)
            if (every == 1 || i % every == 0)
                sb.Append($"<text x=\"{F(X(i))}\" y=\"{F(height - 5)}\" font-size=\"7\" fill=\"{Palette.InkMuted}\" text-anchor=\"middle\">{Escape(set.Labels[i])}</text>");
        foreach (var line in set.Lines.Skip(1).Append(set.Lines.FirstOrDefault()))
        {
            if (line is null || n == 0) continue;
            sb.Append($"<polyline fill=\"none\" stroke=\"{line.Color}\" stroke-width=\"{F(line.Width)}\" stroke-linejoin=\"round\" stroke-linecap=\"round\" points=\"{string.Join(' ', line.Values.Select((v, i) => $"{F(X(i))},{F(Y(v))}"))}\"/>");
            // A point on each month, as on the screen (a day each is too close together).
            if (n <= 60 && set.Unit == "month")
                for (var i = 0; i < n; i++) sb.Append($"<circle cx=\"{F(X(i))}\" cy=\"{F(Y(line.Values[i]))}\" r=\"{F(line.Width * 0.9)}\" fill=\"#ffffff\" stroke=\"{line.Color}\" stroke-width=\"0.9\"/>");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>
    /// The money-moved diagram as laid out by the engine (<see cref="Services.FlowDiagram"/>): bank boxes (their name at
    /// the top) holding their account boxes (name, then type), the outside box (the size of an account, orange), and
    /// arrows pointing where the money went with their amounts.
    /// Blue between own accounts, orange to or from the outside.
    /// </summary>
    public static string FlowDiagram(Services.FlowDiagram d, double width, double height, string currency)
    {
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(width)}\" height=\"{F(height)}\" viewBox=\"0 0 {F(d.Width)} {F(d.Height)}\" preserveAspectRatio=\"xMidYMid meet\" font-family=\"Inter\">");
        // Banks behind everything: the shape of an account box, larger, their name at the top.
        foreach (var b in d.Banks)
        {
            sb.Append($"<rect x=\"{F(b.X - b.W / 2)}\" y=\"{F(b.Y - b.H / 2)}\" width=\"{F(b.W)}\" height=\"{F(b.H)}\" rx=\"18\" fill=\"{Palette.Surface}\" stroke=\"{Palette.InkMuted}\" stroke-width=\"1.5\"/>");
            sb.Append($"<text x=\"{F(b.X)}\" y=\"{F(b.Y - b.H / 2 + 29)}\" font-size=\"15\" font-weight=\"700\" fill=\"{Palette.InkSecondary}\" text-anchor=\"middle\">{Escape(Services.FlowDiagram.Fit(b.Name, b.W))}</text>");
        }
        foreach (var a in d.Arrows)
        {
            var color = a.Outside ? Palette.OutsideInk : Palette.Accent;
            sb.Append($"<path d=\"{a.Path}\" fill=\"none\" stroke=\"{color}\" stroke-opacity=\"0.8\" stroke-width=\"{F(a.Width)}\" stroke-linecap=\"round\"/>");
        }
        // Arrowheads on top of every line, so none is hidden.
        foreach (var a in d.Arrows)
            sb.Append($"<path d=\"{a.Head}\" fill=\"{(a.Outside ? Palette.OutsideInk : Palette.Accent)}\" stroke=\"#ffffff\" stroke-width=\"1\"/>");
        foreach (var a in d.Arrows)
        {
            var text = Formatting.Money(a.Amount, currency);
            var w = text.Length * 7.4 + 14;
            sb.Append($"<rect x=\"{F(a.LabelX - w / 2)}\" y=\"{F(a.LabelY - 11)}\" width=\"{F(w)}\" height=\"22\" rx=\"11\" fill=\"#ffffff\" stroke=\"{(a.Outside ? Palette.OutsideInk : Palette.Accent)}\" stroke-width=\"1\"/>");
            sb.Append($"<text x=\"{F(a.LabelX)}\" y=\"{F(a.LabelY + 4.5)}\" font-size=\"12.5\" font-weight=\"600\" fill=\"{Palette.Ink}\" text-anchor=\"middle\">{Escape(text)}</text>");
        }
        foreach (var n in d.Nodes)
        {
            // The outside box: same size as the accounts, in orange.
            var (fill, stroke, ink) = n.Outside ? (Palette.OutsideSoft, Palette.OutsideInk, Palette.OutsideInk) : ("#ffffff", Palette.Ink, Palette.Ink);
            sb.Append($"<rect x=\"{F(n.X - n.W / 2)}\" y=\"{F(n.Y - n.H / 2)}\" width=\"{F(n.W)}\" height=\"{F(n.H)}\" rx=\"12\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"1.5\"/>");
            sb.Append($"<text x=\"{F(n.X)}\" y=\"{F(n.Y - 3)}\" font-size=\"15\" font-weight=\"700\" fill=\"{ink}\" text-anchor=\"middle\">{Escape(Services.FlowDiagram.Fit(n.Name, n.W))}</text>");
            sb.Append($"<text x=\"{F(n.X)}\" y=\"{F(n.Y + 16)}\" font-size=\"12\" fill=\"{Palette.InkMuted}\" text-anchor=\"middle\">{Escape(n.Type)}</text>");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    public static double NiceCeiling(double v)
    {
        if (v <= 0) return 4;
        var exp = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var m in new[] { 1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 })
            if (m * exp >= v) return m * exp;
        return 10 * exp;
    }

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
