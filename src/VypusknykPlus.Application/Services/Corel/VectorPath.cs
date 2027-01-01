using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace VypusknykPlus.Application.Services.Corel;

/// <summary>Closed outlines made of lines and Bézier curves</summary>
public sealed class VectorPath
{
    private const byte Start = 0x0c, Line = 0x44, Control = 0xc0, CurveEnd = 0x84, LastLine = 0x48, LastCurve = 0x88;

    private readonly List<(double X, double Y, byte Type)> _points = [];
    private int _start = -1;
    private (double X, double Y) _at;

    /// <summary>Crossing outlines make holes, otherwise only those drawn the other way round do</summary>
    public bool EvenOdd { get; init; }
    public bool White { get; init; }
    public IReadOnlyList<(double X, double Y, byte Type)> Points => _points;

    public void MoveTo(double x, double y)
    {
        Close();
        _start = _points.Count;
        _points.Add((x, y, Start));
        _at = (x, y);
    }

    public void LineTo(double x, double y)
    {
        if ((x, y) == _at) return;
        _points.Add((x, y, Line));
        _at = (x, y);
    }

    public void CurveTo(double x1, double y1, double x2, double y2, double x, double y)
    {
        _points.Add((x1, y1, Control));
        _points.Add((x2, y2, Control));
        _points.Add((x, y, CurveEnd));
        _at = (x, y);
    }

    /// <summary>A closed outline ends in the point where it starts, and that point has a mark of its own</summary>
    public void Close()
    {
        if (_start < 0) return;
        var first = _points[_start];
        if (_points.Count - _start < 3) _points.RemoveRange(_start, _points.Count - _start);
        else
        {
            if (Math.Abs(_at.X - first.X) + Math.Abs(_at.Y - first.Y) > 1e-6) LineTo(first.X, first.Y);
            var last = _points[^1];
            _points[^1] = (first.X, first.Y, last.Type == Line ? LastLine : LastCurve);
        }
        _start = -1;
    }

    public VectorPath Transform(Func<double, double, (double X, double Y)> place)
    {
        var result = new VectorPath { EvenOdd = EvenOdd, White = White };
        result._points.AddRange(_points.Select(p => { var (x, y) = place(p.X, p.Y); return (x, y, p.Type); }));
        return result;
    }
}

/// <summary>Reads the filled shapes of an SVG emblem. Lines without a fill, text and pictures have no outline to take, so they are left out</summary>
public static partial class SvgShapes
{
    private readonly record struct Matrix(double A, double B, double C, double D, double E, double F)
    {
        public static readonly Matrix None = new(1, 0, 0, 1, 0, 0);
        public (double X, double Y) Apply(double x, double y) => (A * x + C * y + E, B * x + D * y + F);
        public Matrix Then(Matrix m) => new( // this one is applied after m
            A * m.A + C * m.B, B * m.A + D * m.B, A * m.C + C * m.D, B * m.C + D * m.D, A * m.E + C * m.F + E, B * m.E + D * m.F + F);
    }

    [GeneratedRegex(@"[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?")]
    private static partial Regex Number();
    [GeneratedRegex(@"([a-zA-Z]+)\s*\(([^)]*)\)")]
    private static partial Regex Transformation();

    /// <summary>The shapes moved into a field of this size, in the middle of it</summary>
    public static List<VectorPath> Read(string svg, double width, double height)
    {
        var root = XDocument.Parse(svg).Root!;
        var box = Numbers(root.Attribute("viewBox")?.Value);
        var (left, top, w, h) = box.Count == 4 ? (box[0], box[1], box[2], box[3]) : (0, 0, Size("width", width), Size("height", height));
        if (w <= 0 || h <= 0) return [];
        var scale = Math.Min(width / w, height / h);
        var fit = new Matrix(scale, 0, 0, scale, (width - w * scale) / 2 - left * scale, (height - h * scale) / 2 - top * scale);

        var result = new List<VectorPath>();
        foreach (var e in root.Elements()) Walk(e, fit, Style(root, "fill") ?? "", Style(root, "fill-rule") ?? "", 0);
        return result;

        double Size(string name, double other) => Numbers(root.Attribute(name)?.Value) is [var n, ..] ? n : other;

        void Walk(XElement e, Matrix m, string fill, string rule, int depth)
        {
            var name = e.Name.LocalName;
            if (depth > 50 || result.Count > 2000 || name is "defs" or "symbol" or "clipPath" or "mask" or "pattern" or "marker" or "style" || Style(e, "display") == "none") return;
            fill = Style(e, "fill") ?? fill;
            rule = Style(e, "fill-rule") ?? rule;
            m = Transform(e.Attribute("transform")?.Value).Aggregate(m, (a, b) => a.Then(b));

            if (name == "use")
            {
                var id = e.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value.TrimStart('#');
                var target = id is null ? null : root.Descendants().FirstOrDefault(d => d.Attribute("id")?.Value == id);
                var moved = m.Then(new(1, 0, 0, 1, N(e, "x"), N(e, "y")));
                foreach (var t in target is null ? [] : target.Name.LocalName == "symbol" ? target.Elements() : [target]) Walk(t, moved, fill, rule, depth + 1);
                return;
            }
            if (fill != "none")
            {
                var path = new VectorPath { EvenOdd = rule == "evenodd", White = fill.ToLowerInvariant() is "#fff" or "#ffffff" or "white" };
                Draw(e, path);
                path.Close();
                if (path.Points.Count > 0) result.Add(path.Transform((x, y) => m.Apply(x, y)));
            }
            foreach (var child in e.Elements()) Walk(child, m, fill, rule, depth + 1);
        }
    }

    private static void Draw(XElement e, VectorPath path)
    {
        switch (e.Name.LocalName)
        {
            case "path":
                DrawPath(e.Attribute("d")?.Value ?? "", path);
                break;
            case "polygon" or "polyline":
                var p = Numbers(e.Attribute("points")?.Value);
                for (var i = 0; i + 1 < p.Count; i += 2)
                    if (i == 0) path.MoveTo(p[0], p[1]);
                    else path.LineTo(p[i], p[i + 1]);
                break;
            case "circle":
                Oval(N(e, "cx") - N(e, "r"), N(e, "cy") - N(e, "r"), N(e, "r") * 2, N(e, "r") * 2, N(e, "r"), N(e, "r"));
                break;
            case "ellipse":
                Oval(N(e, "cx") - N(e, "rx"), N(e, "cy") - N(e, "ry"), N(e, "rx") * 2, N(e, "ry") * 2, N(e, "rx"), N(e, "ry"));
                break;
            case "rect":
                double w = N(e, "width"), h = N(e, "height"), rx = N(e, "rx"), ry = N(e, "ry");
                if (rx == 0) rx = ry;
                if (ry == 0) ry = rx;
                Oval(N(e, "x"), N(e, "y"), w, h, Math.Min(rx, w / 2), Math.Min(ry, h / 2));
                break;
        }

        // A rectangle with round corners: a circle is one where nothing but the corners is left
        void Oval(double x, double y, double w, double h, double rx, double ry)
        {
            if (w <= 0 || h <= 0) return;
            const double k = 0.5522847498;
            var (r, b) = (x + w, y + h);
            path.MoveTo(x + rx, y);
            path.LineTo(r - rx, y);
            Corner(r - rx + rx * k, y, r, y + ry - ry * k, r, y + ry);
            path.LineTo(r, b - ry);
            Corner(r, b - ry + ry * k, r - rx + rx * k, b, r - rx, b);
            path.LineTo(x + rx, b);
            Corner(x + rx - rx * k, b, x, b - ry + ry * k, x, b - ry);
            path.LineTo(x, y + ry);
            Corner(x, y + ry - ry * k, x + rx - rx * k, y, x + rx, y);

            void Corner(double x1, double y1, double x2, double y2, double x3, double y3)
            {
                if (rx > 0) path.CurveTo(x1, y1, x2, y2, x3, y3);
            }
        }
    }

    private static void DrawPath(string d, VectorPath path)
    {
        var at = 0;
        char command = ' ', previous = ' ';
        double x = 0, y = 0, startX = 0, startY = 0, cx = 0, cy = 0;
        var open = false;

        while (true)
        {
            while (at < d.Length && (char.IsWhiteSpace(d[at]) || d[at] == ',')) at++;
            if (at >= d.Length) return;
            if (char.IsLetter(d[at])) command = d[at++];
            else if (command is ' ' or 'z' or 'Z') return;

            var relative = char.IsLower(command);
            double ox = relative ? x : 0, oy = relative ? y : 0;
            var kind = char.ToUpperInvariant(command);
            if (kind == 'Z')
            {
                path.Close();
                (x, y, open) = (startX, startY, false);
                previous = kind;
                continue;
            }

            var n = new double[kind switch { 'M' or 'L' or 'T' => 2, 'H' or 'V' => 1, 'S' or 'Q' => 4, 'C' => 6, 'A' => 7, _ => 0 }];
            for (var i = 0; i < n.Length; i++)
                if (!Next(out n[i], flag: kind == 'A' && i is 3 or 4)) return;
            if (n.Length == 0) return;

            if (kind == 'M')
            {
                (x, y) = (ox + n[0], oy + n[1]);
                (startX, startY) = (x, y);
                path.MoveTo(x, y);
                open = true;
                command = relative ? 'l' : 'L'; // pairs that follow are lines
                previous = kind;
                continue;
            }
            if (!open) { path.MoveTo(x, y); open = true; }

            switch (kind)
            {
                case 'L': (x, y) = (ox + n[0], oy + n[1]); path.LineTo(x, y); break;
                case 'H': x = ox + n[0]; path.LineTo(x, y); break;
                case 'V': y = oy + n[0]; path.LineTo(x, y); break;
                case 'C':
                    (cx, cy) = (ox + n[2], oy + n[3]);
                    path.CurveTo(ox + n[0], oy + n[1], cx, cy, ox + n[4], oy + n[5]);
                    (x, y) = (ox + n[4], oy + n[5]);
                    break;
                case 'S':
                    var (sx, sy) = previous is 'C' or 'S' ? (2 * x - cx, 2 * y - cy) : (x, y);
                    (cx, cy) = (ox + n[0], oy + n[1]);
                    path.CurveTo(sx, sy, cx, cy, ox + n[2], oy + n[3]);
                    (x, y) = (ox + n[2], oy + n[3]);
                    break;
                case 'Q' or 'T':
                    (cx, cy) = kind == 'Q' ? (ox + n[0], oy + n[1]) : previous is 'Q' or 'T' ? (2 * x - cx, 2 * y - cy) : (x, y);
                    var (qx, qy) = (ox + n[^2], oy + n[^1]);
                    path.CurveTo(x + (cx - x) * 2 / 3, y + (cy - y) * 2 / 3, qx + (cx - qx) * 2 / 3, qy + (cy - qy) * 2 / 3, qx, qy);
                    (x, y) = (qx, qy);
                    break;
                case 'A':
                    Arc(path, x, y, n[0], n[1], n[2], n[3] != 0, n[4] != 0, ox + n[5], oy + n[6]);
                    (x, y) = (ox + n[5], oy + n[6]);
                    break;
            }
            previous = kind;
        }

        // Flags of an arc may stand without spaces: "a5 5 0 013 4"
        bool Next(out double value, bool flag)
        {
            while (at < d.Length && (char.IsWhiteSpace(d[at]) || d[at] == ',')) at++;
            value = 0;
            if (flag && at < d.Length && d[at] is '0' or '1') { value = d[at++] - '0'; return true; }
            var m = Number().Match(d, at);
            if (!m.Success || m.Index != at) return false;
            at += m.Length;
            return double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        }
    }

    // The way from the SVG specification, appendix B.2.4, a quarter of a turn at most in one curve
    private static void Arc(VectorPath path, double x1, double y1, double rx, double ry, double angle, bool large, bool sweep, double x2, double y2)
    {
        (rx, ry) = (Math.Abs(rx), Math.Abs(ry));
        if (rx == 0 || ry == 0) { path.LineTo(x2, y2); return; }
        if (x1 == x2 && y1 == y2) return;
        var (sin, cos) = Math.SinCos(angle * Math.PI / 180);
        double dx = (x1 - x2) / 2, dy = (y1 - y2) / 2, px = cos * dx + sin * dy, py = cos * dy - sin * dx;
        var grow = Math.Sqrt(px * px / (rx * rx) + py * py / (ry * ry));
        if (grow > 1) (rx, ry) = (rx * grow, ry * grow);
        var k = Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - rx * rx * py * py - ry * ry * px * px) / (rx * rx * py * py + ry * ry * px * px)));
        if (large == sweep) k = -k;
        double qx = k * rx * py / ry, qy = -k * ry * px / rx;
        double cx = cos * qx - sin * qy + (x1 + x2) / 2, cy = sin * qx + cos * qy + (y1 + y2) / 2;
        double from = Math.Atan2((py - qy) / ry, (px - qx) / rx), turn = Math.Atan2((-py - qy) / ry, (-px - qx) / rx) - from;
        if (sweep && turn < 0) turn += 2 * Math.PI;
        if (!sweep && turn > 0) turn -= 2 * Math.PI;

        var steps = (int)Math.Ceiling(Math.Abs(turn) / (Math.PI / 2) - 1e-9);
        var step = turn / steps;
        var t = 4.0 / 3 * Math.Tan(step / 4);
        for (var i = 0; i < steps; i++)
        {
            var (s1, c1) = Math.SinCos(from + step * i);
            var (s2, c2) = Math.SinCos(from + step * (i + 1));
            var a = On(c1 - t * s1, s1 + t * c1);
            var b = On(c2 + t * s2, s2 - t * c2);
            var end = i == steps - 1 ? (x2, y2) : On(c2, s2);
            path.CurveTo(a.X, a.Y, b.X, b.Y, end.Item1, end.Item2);
        }

        (double X, double Y) On(double u, double v) => (cos * rx * u - sin * ry * v + cx, sin * rx * u + cos * ry * v + cy);
    }

    private static IEnumerable<Matrix> Transform(string? text)
    {
        foreach (Match m in Transformation().Matches(text ?? ""))
        {
            var n = Numbers(m.Groups[2].Value);
            double V(int i, double other = 0) => i < n.Count ? n[i] : other;
            var (sin, cos) = Math.SinCos(V(0) * Math.PI / 180);
            switch (m.Groups[1].Value)
            {
                case "matrix" when n.Count == 6: yield return new(n[0], n[1], n[2], n[3], n[4], n[5]); break;
                case "translate": yield return new(1, 0, 0, 1, V(0), V(1)); break;
                case "scale": yield return new(V(0, 1), 0, 0, V(1, V(0, 1)), 0, 0); break;
                case "rotate":
                    yield return new(cos, sin, -sin, cos, V(1) - V(1) * cos + V(2) * sin, V(2) - V(1) * sin - V(2) * cos);
                    break;
                case "skewX": yield return new(1, 0, Math.Tan(V(0) * Math.PI / 180), 1, 0, 0); break;
                case "skewY": yield return new(1, Math.Tan(V(0) * Math.PI / 180), 0, 1, 0, 0); break;
            }
        }
    }

    private static string? Style(XElement e, string name) =>
        Regex.Match(e.Attribute("style")?.Value ?? "", $@"(?:^|;)\s*{name}\s*:\s*([^;]+)") is { Success: true } m ? m.Groups[1].Value.Trim() : e.Attribute(name)?.Value.Trim();

    private static double N(XElement e, string name) => Numbers(e.Attribute(name)?.Value) is [var n, ..] ? n : 0;

    private static List<double> Numbers(string? text) =>
        [.. Number().Matches(text ?? "").Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture))];
}
