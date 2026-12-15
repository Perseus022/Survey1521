using System.Globalization;
using System.Text;

namespace Survey1521.Survey;

public enum SavMeasure { Nominal = 1, Ordinal = 2, Scale = 3 }

/// <summary>A column of an SPSS file. <see cref="Width"/> 0 = numeric, otherwise a string of that many bytes (UTF-8).</summary>
public sealed class SavVariable
{
    public required string Name { get; init; }
    public string? Label { get; init; }
    public int Width { get; set; }
    /// <summary>Numeric print/write format: (type &lt;&lt; 16) | (width &lt;&lt; 8) | decimals. Strings get A format automatically.</summary>
    public int Format { get; init; } = SavWriter.F(8, 0);
    public SavMeasure Measure { get; init; } = SavMeasure.Nominal;
    public IReadOnlyList<(double Value, string Label)>? ValueLabels { get; init; }
}

/// <summary>
/// Writes an SPSS system file (.sav): uncompressed, little-endian, UTF-8 (code page 65001), with long variable names,
/// variable and value labels, measurement levels and very long strings (over 255 bytes). Values are double? for
/// numeric variables (null = system-missing) and string? for string variables.
/// Format reference: the PSPP manual, "System File Format".
/// </summary>
public static class SavWriter
{
    public static int F(int width, int decimals) => (5 << 16) | (width << 8) | decimals;
    public static int DateTime20 => (22 << 16) | (20 << 8);

    static readonly DateTime SpssEpoch = new(1582, 10, 14);
    public static double ToSpssDateTime(DateTime t) => (t - SpssEpoch).TotalSeconds;

    // A string wider than 255 bytes is stored as several segments, as PSPP and SPSS do: the number of segments and
    // their declared widths count 252 bytes per segment, but each segment holds up to 255 bytes of the text.
    static int Segments(int width) => width < 256 ? 1 : (width + 251) / 252;
    static int SegmentWidth(int width, int i) => width < 256 ? width : i < Segments(width) - 1 ? 255 : width - i * 252;
    static int SegmentUsed(int width, int i) => width < 256 ? width : Math.Max(0, Math.Min(width - i * 255, 255));
    static int Slots(int width) => width == 0 ? 1 : (width + 7) / 8; // 8-byte units

    sealed record Segment(SavVariable Var, int Index, string ShortName, int Width, int Used, int Offset, int Position);

    public static byte[] Write(IReadOnlyList<SavVariable> vars, IReadOnlyList<object?[]> rows, string fileLabel, DateTime created)
    {
        foreach (var v in vars)
            if (v.Width is < 0 or > 32767) throw new ArgumentException($"{v.Name}: string width must be 1–32767.");

        // Short (8-byte) names: the variables first, so they keep the most readable ones, then the extra segments.
        var used = new HashSet<string>();
        string Unique(string wanted)
        {
            var b = new string(wanted.ToUpperInvariant().Where(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_').ToArray());
            if (b.Length == 0 || !char.IsLetter(b[0])) b = "V" + b;
            var name = b.Length > 8 ? b[..8] : b;
            for (var n = 1; !used.Add(name); n++)
            {
                var suffix = n.ToString(CultureInfo.InvariantCulture);
                name = (b.Length > 8 - suffix.Length ? b[..(8 - suffix.Length)] : b) + suffix;
            }
            return name;
        }
        var shortNames = vars.Select(v => Unique(v.Name)).ToList();

        var segments = new List<Segment>();
        var position = 1;
        for (var k = 0; k < vars.Count; k++)
        {
            var v = vars[k];
            for (var i = 0; i < Segments(v.Width); i++)
            {
                var w = SegmentWidth(v.Width, i);
                segments.Add(new Segment(v, i, i == 0 ? shortNames[k] : Unique(shortNames[k]), w, SegmentUsed(v.Width, i), i * 255, position));
                position += Slots(w);
            }
        }
        var caseSlots = position - 1;

        using var ms = new MemoryStream();
        using var w8 = new BinaryWriter(ms); // BinaryWriter is always little-endian

        // File header
        w8.Write(Fixed("$FL2", 4));
        w8.Write(Fixed("@(#) SPSS DATA FILE - Survey1521", 60));
        w8.Write(2);                 // layout code
        w8.Write(caseSlots);
        w8.Write(0);                 // not compressed
        w8.Write(0);                 // no weight variable
        w8.Write(rows.Count);
        w8.Write(100.0);             // compression bias
        w8.Write(Fixed(created.ToString("dd MMM yy", CultureInfo.InvariantCulture), 9));
        w8.Write(Fixed(created.ToString("HH:mm:ss", CultureInfo.InvariantCulture), 8));
        w8.Write(Fixed(fileLabel, 64));
        w8.Write(new byte[3]);

        // Variable records (one per 8-byte slot; the extra slots of a string are continuation records)
        foreach (var s in segments)
        {
            var numeric = s.Var.Width == 0;
            var label = s.Index == 0 && !string.IsNullOrEmpty(s.Var.Label) ? Utf8(s.Var.Label, 255) : null;
            var format = numeric ? s.Var.Format : (1 << 16) | (s.Width << 8);
            w8.Write(2);
            w8.Write(numeric ? 0 : s.Width);
            w8.Write(label is null ? 0 : 1);
            w8.Write(0);             // no missing values
            w8.Write(format);
            w8.Write(format);
            w8.Write(Fixed(s.ShortName, 8));
            if (label is not null)
            {
                w8.Write(label.Length);
                w8.Write(label);
                w8.Write(Spaces((4 - label.Length % 4) % 4));
            }
            for (var c = 1; c < Slots(s.Width); c++)
            {
                w8.Write(2); w8.Write(-1); w8.Write(0); w8.Write(0); w8.Write(0); w8.Write(0);
                w8.Write(Fixed("", 8));
            }
        }

        // Value labels (record 3) and the variable they belong to (record 4)
        foreach (var s in segments.Where(s => s.Var.Width == 0 && s.Var.ValueLabels is { Count: > 0 }))
        {
            w8.Write(3);
            w8.Write(s.Var.ValueLabels!.Count);
            foreach (var (value, text) in s.Var.ValueLabels)
            {
                var bytes = Utf8(text, 120);
                w8.Write(value);
                w8.Write((byte)bytes.Length);
                w8.Write(bytes);
                w8.Write(Spaces((8 - (bytes.Length + 1) % 8) % 8));
            }
            w8.Write(4);
            w8.Write(1);
            w8.Write(s.Position);
        }

        // 7.3: machine integer info (version, IEEE floats, little-endian, UTF-8)
        Ext(w8, 3, 4, 8);
        foreach (var x in new[] { 20, 0, 0, -1, 1, 1, 2, 65001 }) w8.Write(x);

        // 7.4: machine floating-point info (system-missing, highest, lowest)
        Ext(w8, 4, 8, 3);
        w8.Write(-double.MaxValue);
        w8.Write(double.MaxValue);
        w8.Write(BitConverter.Int64BitsToDouble(unchecked((long)0xffeffffffffffffeUL)));

        // 7.11: measurement level, display width and alignment, per segment
        Ext(w8, 11, 4, segments.Count * 3);
        foreach (var s in segments)
        {
            w8.Write((int)s.Var.Measure);
            w8.Write(s.Var.Width == 0 ? 10 : Math.Clamp(s.Var.Width, 8, 40));
            w8.Write(s.Var.Width == 0 ? 1 : 0); // right-aligned numbers, left-aligned text
        }

        // 7.13: long variable names
        var longNames = Encoding.UTF8.GetBytes(string.Join('\t', segments.Where(s => s.Index == 0).Select(s => $"{s.ShortName}={s.Var.Name}")));
        Ext(w8, 13, 1, longNames.Length);
        w8.Write(longNames);

        // 7.14: very long strings (true width of strings split into segments)
        var veryLong = segments.Where(s => s.Index == 0 && s.Var.Width > 255).ToList();
        if (veryLong.Count > 0)
        {
            var sb = new StringBuilder();
            foreach (var s in veryLong) sb.Append(s.ShortName).Append('=').Append(s.Var.Width.ToString("D5", CultureInfo.InvariantCulture)).Append('\0').Append('\t');
            var bytes = Encoding.ASCII.GetBytes(sb.ToString());
            Ext(w8, 14, 1, bytes.Length);
            w8.Write(bytes);
        }

        // 7.20: character encoding
        var encoding = Encoding.ASCII.GetBytes("UTF-8");
        Ext(w8, 20, 1, encoding.Length);
        w8.Write(encoding);

        w8.Write(999);
        w8.Write(0);

        // Data
        var varIndex = vars.Select((v, k) => (v, k)).ToDictionary(x => x.v, x => x.k);
        foreach (var row in rows)
        {
            byte[]? text = null;
            SavVariable? textVar = null;
            foreach (var s in segments)
            {
                var value = row[varIndex[s.Var]];
                if (s.Var.Width == 0)
                {
                    w8.Write(value is double d ? d : -double.MaxValue);
                    continue;
                }
                if (!ReferenceEquals(textVar, s.Var))
                {
                    textVar = s.Var;
                    text = Encoding.UTF8.GetBytes(value as string ?? "");
                    if (text.Length > s.Var.Width) text = Utf8((string)value!, s.Var.Width);
                }
                var take = Math.Clamp(text!.Length - s.Offset, 0, s.Used);
                if (take > 0) w8.Write(text, s.Offset, take);
                w8.Write(Spaces(Slots(s.Width) * 8 - take));
            }
        }

        w8.Flush();
        return ms.ToArray();
    }

    static void Ext(BinaryWriter w, int subtype, int size, int count)
    {
        w.Write(7); w.Write(subtype); w.Write(size); w.Write(count);
    }

    /// <summary>UTF-8 bytes, cut at a character boundary so they fit in <paramref name="max"/> bytes.</summary>
    public static byte[] Utf8(string s, int max)
    {
        var b = Encoding.UTF8.GetBytes(s);
        if (b.Length <= max) return b;
        var n = max;
        while (n > 0 && (b[n] & 0xC0) == 0x80) n--;
        return b[..n];
    }

    static byte[] Fixed(string s, int length)
    {
        var b = Utf8(s, length);
        return b.Length == length ? b : b.Concat(Spaces(length - b.Length)).ToArray();
    }

    static byte[] Spaces(int n) => Enumerable.Repeat((byte)' ', n).ToArray();
}
