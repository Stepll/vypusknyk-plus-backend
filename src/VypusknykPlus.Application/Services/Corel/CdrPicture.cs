using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace VypusknykPlus.Application.Services.Corel;

/// <summary>Draws objects of a CorelDRAW file as SVG, to choose a template by eye. Fonts are not the ones of the file, so the letters look different</summary>
public static class CdrPicture
{
    private const double Scale = 10;      // units of the picture in a millimetre
    private const double ThinLine = 0.25; // a hairline would not be seen at all
    private const int ImageSide = 300;    // pixels: enough for a picture on a screen

    /// <summary>What the picture shows: its left top corner is the corner of this box</summary>
    public static CdrBox Frame(IEnumerable<CdrObject> objects)
    {
        var box = CdrBox.Around(objects.Select(o => o.Box));
        return new(box.Left - 2, box.Top + 2, box.Right + 2, box.Bottom - 2);
    }

    public static string Draw(CdrFile file, IReadOnlyCollection<CdrObject> objects)
    {
        var frame = Frame(objects);
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {N(frame.Width)} {N(frame.Height)}" width="{N(frame.Width)}" height="{N(frame.Height)}">""");
        // The first object of a file lies on top of the others
        var leaves = objects.SelectMany(o => o.Leaves).Reverse().ToList();
        var images = leaves.Select(ImageId).Where(i => i != 0).ToHashSet();
        if (images.Count > 0)
        {
            svg.Append("<defs>");
            foreach (var chunk in file.Tree.All().Where(c => c.Id == "bmp " && images.Contains(CdrFile.U32(c.Data, 0))))
                if (Png(chunk.Data) is { } png)
                    svg.Append($"""<image id="i{CdrFile.U32(chunk.Data, 0)}" width="1" height="1" preserveAspectRatio="none" href="data:image/png;base64,{Convert.ToBase64String(png)}"/>""");
            svg.Append("</defs>");
        }
        foreach (var o in leaves) Draw(svg, o, frame);
        return svg.Append("</svg>").ToString();
    }

    private static void Draw(StringBuilder svg, CdrObject o, CdrBox frame)
    {
        var style = o.Properties.StyleJson;
        var fill = style.Number("fill", "type") == 0 ? null : Colour(style.Text("fill", "primaryColor"));
        var width = style.Number("outline", "width");
        var line = width > 0 ? Colour(style.Text("outline", "color")) : null;
        var look = $" fill=\"{fill ?? "none"}\"" + (line is null ? "" : $" stroke=\"{line}\" stroke-width=\"{N(Math.Max(width / 10_000, ThinLine))}\"");
        var (x, y) = (o.Box.Left - frame.Left, frame.Top - o.Box.Top);

        if (ImageId(o) is not 0 and var image)
        {
            var m = o.Matrix;
            var (w, h) = (o.Box.Width, o.Box.Height);
            var (left, right) = m.A < 0 ? (x + w, -w) : (x, w);
            var (top, down) = m.D < 0 ? (y + h, -h) : (y, h);
            svg.Append($"""<use href="#i{image}" transform="matrix({N(right)} 0 0 {N(down)} {N(left)} {N(top)})"/>""");
        }
        else if (o.Text is { } text)
        {
            var (m, letters) = (o.Matrix, text.Style);
            var size = letters.Number("character", "latin", "size") / 10_000;
            var flat = Math.Abs(m.B) < 1e-3 && Math.Abs(m.C) < 1e-3;
            // A paragraph hangs from the top of its frame, other texts stand on their line
            var (left, baseline) = o.Properties.Kind == CdrObject.ParagraphText ? (x, y + size * 0.9) : (m.X / 10_000 - frame.Left, frame.Top - m.Y / 10_000);
            var length = flat && m.A != 0 && o.Properties.Kind == CdrObject.ArtisticText ? $" textLength=\"{N(o.Box.Width / Math.Abs(m.A))}\" lengthAdjust=\"spacingAndGlyphs\"" : "";
            string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
            svg.Append($"""<text transform="matrix({F(m.A)} {F(-m.C)} {F(-m.B)} {F(m.D)} {N(left)} {N(baseline)})" font-size="{N(size)}"{length}""");
            svg.Append($" font-family=\"{SecurityElement.Escape(letters.Text("character", "latin", "font"))}, Georgia, serif\"");
            if (letters.Number("character", "latin", "weight") > 400) svg.Append(" font-weight=\"bold\"");
            if (letters.Number("character", "latin", "italic") == 1) svg.Append(" font-style=\"italic\"");
            svg.Append($"{look}>{SecurityElement.Escape(text.Value)}</text>");
        }
        else if (o.Properties.Kind == CdrObject.Curve && o.Properties[CdrProperties.Shape] is { Length: > 4 } shape)
        {
            if (fill is null && line is null) return;
            svg.Append("<path");
            if (style.Text("fill", "winding") != "1") svg.Append(" fill-rule=\"evenodd\"");
            svg.Append(look).Append(" d=\"");
            Path(svg, shape, o.Matrix, frame);
            svg.Append("\"/>");
        }
        else if (o.Properties.Kind is CdrObject.Rectangle or CdrObject.Ellipse)
            svg.Append($"""<rect x="{N(x)}" y="{N(y)}" width="{N(o.Box.Width)}" height="{N(o.Box.Height)}"{(o.Properties.Kind == CdrObject.Ellipse ? " rx=\"50%\" ry=\"50%\"" : "")}{look}/>""");
    }

    /// <summary>The type of a point has 0x40 for a line and 0x80 for the end of a curve, both for a control point, 0x08 when the outline is closed</summary>
    private static void Path(StringBuilder svg, byte[] shape, CdrMatrix m, CdrBox frame)
    {
        var count = (int)CdrFile.U32(shape, 0);
        if (shape.Length < 4 + 9L * count) return;
        int atX = 0, atY = 0;
        var command = ' ';
        for (var i = 0; i < count; i++)
        {
            var type = shape[4 + 8 * count + i];
            var next = (type & 0xc0) switch { 0 => 'm', 0x40 => 'l', _ => 'c' };
            var steps = next == 'c' ? 3 : 1; // two control points and the end
            if (i + steps > count) break;
            if (next != command || next == 'm') svg.Append(command = next);
            else svg.Append(' ');
            int x = 0, y = 0;
            for (var k = 0; k < steps; k++)
            {
                var (px, py) = m.Apply((int)CdrFile.U32(shape, 4 + 8 * (i + k)), (int)CdrFile.U32(shape, 8 + 8 * (i + k)));
                (x, y) = ((int)Math.Round((px / 10_000 - frame.Left) * Scale), (int)Math.Round((frame.Top - py / 10_000) * Scale));
                if (k > 0) svg.Append(' ');
                svg.Append(x - atX).Append(y - atY < 0 ? "" : " ").Append(y - atY);
            }
            (atX, atY) = (x, y);
            i += steps - 1;
            if (next != 'm' && (shape[4 + 8 * count + i] & 0x08) != 0)
            {
                // "z" goes back to the start, and a closed outline already ends there
                svg.Append('z');
                command = 'z';
            }
        }
    }

    private static uint ImageId(CdrObject o) =>
        o.Properties.Kind == CdrObject.Picture && o.Properties[CdrProperties.Shape] is { Length: >= 52 } v ? CdrFile.U32(v, 48) : 0;

    private static string N(double mm) => (mm * Scale).ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>"CMYK,USER,0,0,0,100,…": the parts are out of 100 in CMYK and out of 255 in the other models. A Pantone colour has its RGB further on</summary>
    private static string? Colour(string? value)
    {
        value ??= "";
        if (value.StartsWith("SPOT") && value.IndexOf("RGB255", StringComparison.Ordinal) is > 0 and var rgbAt) value = value[rgbAt..];
        var parts = value.Split(',');
        double V(int i) => i + 2 < parts.Length && double.TryParse(parts[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v / (parts[0] == "CMYK" ? 100 : 255) : 0;
        double[]? rgb = parts[0] switch
        {
            "CMYK" or "CMYK100" or "CMYK255" => [(1 - V(0)) * (1 - V(3)), (1 - V(1)) * (1 - V(3)), (1 - V(2)) * (1 - V(3))],
            "RGB255" => [V(0), V(1), V(2)],
            "GRAY255" => [V(0), V(0), V(0)],
            "" => null,
            _ => [0, 0, 0],
        };
        return rgb is null ? null : "#" + string.Concat(rgb.Select(c => ((int)Math.Round(Math.Clamp(c, 0, 1) * 255)).ToString("x2")));
    }

    /// <summary>A 24-bit bitmap with its transparency, made smaller. Null for a kind we don't know</summary>
    private static byte[]? Png(byte[] b)
    {
        const int pixels = 118, maskHeader = 78;
        int width = (int)CdrFile.U32(b, 62), height = (int)CdrFile.U32(b, 66), bits = BitConverter.ToUInt16(b, 74), stride = (int)CdrFile.U32(b, 78);
        if (bits != 24 || width <= 0 || height <= 0 || b.Length < pixels + (long)stride * height) return null;
        var mask = pixels + stride * height + maskHeader;
        var maskStride = (width + 3) / 4 * 4;
        if (b.Length < mask + (long)maskStride * height) mask = -1;

        var step = Math.Max(1, (int)Math.Ceiling(Math.Max(width, height) / (double)ImageSide));
        int w = width / step, h = height / step;
        if (w == 0 || h == 0) return null;
        var rows = new byte[h * (1 + 4 * w)];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                // The rows go from the bottom, the colours are blue, green, red
                int row = height - 1 - y * step, column = x * step, from = pixels + row * stride + 3 * column, to = y * (1 + 4 * w) + 1 + 4 * x;
                (rows[to], rows[to + 1], rows[to + 2]) = (b[from + 2], b[from + 1], b[from]);
                rows[to + 3] = mask < 0 ? (byte)255 : b[mask + row * maskStride + column];
            }

        var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
        Part("IHDR", [.. Big(w), .. Big(h), 8, 6, 0, 0, 0]);
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal)) z.Write(rows);
        Part("IDAT", packed.ToArray());
        Part("IEND", []);
        return png.ToArray();

        void Part(string name, byte[] data)
        {
            byte[] named = [.. Encoding.ASCII.GetBytes(name), .. data];
            png.Write(Big(data.Length));
            png.Write(named);
            png.Write(Big((int)Crc(named)));
        }
        static byte[] Big(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
        static uint Crc(byte[] data)
        {
            var crc = uint.MaxValue;
            foreach (var value in data)
            {
                crc ^= value;
                for (var i = 0; i < 8; i++) crc = (crc & 1) == 1 ? crc >> 1 ^ 0xedb88320 : crc >> 1;
            }
            return ~crc;
        }
    }
}
