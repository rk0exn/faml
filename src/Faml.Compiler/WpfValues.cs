using System.Globalization;
using System.Text;
using static FamlText;

// Converts an attribute literal to a C# expression of the property's type, at build time. The conversion is chosen by
// the property type and its [TypeConverter] (the property's own first, as XAML does), read from the reference
// assemblies. The common WPF converters (lengths, Thickness, GridLength, colors, brushes, fonts, enums, primitives) are
// evaluated here and emitted as constructors and constants; any other converter is called directly
// (new XConverter().ConvertFromInvariantString), so the generated code never uses TypeDescriptor or reflection.
static class WpfValues
{
    // baseUri: the markup's base URI (relative image and font locations resolve against it); uriContext: the target
    // object implements IUriContext (ResourceDictionary.Source, BitmapImage.UriSource), so a relative Uri resolves too.
    public static string Convert(FamlTypeSystem types, FamlType type, string? propertyConverter, string text, string property, string? baseUri = null, bool uriContext = false)
    {
        text = text.Replace("@@", "@", StringComparison.Ordinal);
        if (type.NullableUnderlying is { } underlying) type = underlying;
        string converter = propertyConverter ?? type.Converter ?? "";
        string value = text.Trim();
        try
        {
            switch (type.FullName)
            {
                case "System.String" or "System.Object": return Quote(text);
                case "System.Boolean": return bool.TryParse(value, out bool b) ? (b ? "true" : "false") : throw Invalid(property, text);
                case "System.Double" when converter is "System.Windows.LengthConverter" or "System.Windows.FontSizeConverter":
                    return Double(Length(value, allowAuto: converter == "System.Windows.LengthConverter"));
                case "System.Double": return Double(Number(value));
                case "System.Single":
                {
                    double f = Number(value);
                    if (Finite(f) && !Finite((float)f)) throw new OverflowException();
                    return Finite(f) ? ((float)f).ToString("R", CultureInfo.InvariantCulture) + "f" : "float." + (double.IsNaN(f) ? "NaN" : f > 0 ? "PositiveInfinity" : "NegativeInfinity");
                }
                case "System.Decimal": return decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) + "m";
                case "System.Int32": return int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                case "System.Int64": return long.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) + "L";
                case "System.UInt32": return uint.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) + "u";
                case "System.UInt64": return ulong.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) + "ul";
                case "System.Int16": return "(" + type.CSharp + ")(" + short.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) + ")";
                case "System.UInt16": return "(" + type.CSharp + ")" + ushort.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                case "System.Byte": return "(" + type.CSharp + ")" + byte.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                case "System.SByte": return "(" + type.CSharp + ")(" + sbyte.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) + ")";
                case "System.Char": return text.Length == 1 ? Char(text[0]) : throw Invalid(property, text);
                case "System.TimeSpan": return TimeSpanExpr(value);
                case "System.Uri":
                    if (uriContext && baseUri != null && !Uri.TryCreate(value, UriKind.Absolute, out _)) return "new global::System.Uri(" + Quote(Resolve(baseUri, value)) + ", global::System.UriKind.Absolute)";
                    return "new global::System.Uri(" + Quote(value) + ", global::System.UriKind.RelativeOrAbsolute)";
            }
            if (type.IsEnum)
            {
                // Numbers are enum values only for the plain EnumConverter: an enum with its own converter reads them
                // itself (KeyConverter: "1" is Key.D1).
                bool plain = converter.Length == 0 || converter == "System.ComponentModel.EnumConverter";
                var e = Enum(type, value, numbers: plain);
                if (e != null) return e;
                if (plain) throw Invalid(property, text);
            }
            switch (converter)
            {
                case "System.Windows.ThicknessConverter":
                {
                    var p = Parts(value);
                    if (p.Length is not (1 or 2 or 4)) throw Invalid(property, text);
                    var l = p.Select(x => Double(Length(x, true))).ToArray();
                    if (l.Length == 1) l = [l[0], l[0], l[0], l[0]];
                    else if (l.Length == 2) l = [l[0], l[1], l[0], l[1]];
                    return "new global::System.Windows.Thickness(" + string.Join(", ", l) + ")";
                }
                case "System.Windows.CornerRadiusConverter":
                {
                    var p = Parts(value);
                    if (p.Length is not (1 or 4)) throw Invalid(property, text);
                    return "new global::System.Windows.CornerRadius(" + string.Join(", ", p.Select(x => Double(Number(x)))) + ")";
                }
                case "System.Windows.GridLengthConverter":
                    if (value.Equals("Auto", StringComparison.OrdinalIgnoreCase)) return "global::System.Windows.GridLength.Auto";
                    if (value.EndsWith('*')) return "new global::System.Windows.GridLength(" + Double(value.Length == 1 ? 1 : Number(value[..^1])) + ", global::System.Windows.GridUnitType.Star)";
                    return "new global::System.Windows.GridLength(" + Double(Length(value, false)) + ", global::System.Windows.GridUnitType.Pixel)";
                case "System.Windows.Controls.DataGridLengthConverter":
                    if (value is "Auto" or "SizeToCells" or "SizeToHeader") return "global::System.Windows.Controls.DataGridLength." + value;
                    if (value.EndsWith('*')) return "new global::System.Windows.Controls.DataGridLength(" + Double(value.Length == 1 ? 1 : Number(value[..^1])) + ", global::System.Windows.Controls.DataGridLengthUnitType.Star)";
                    return "new global::System.Windows.Controls.DataGridLength(" + Double(Length(value, false)) + ")";
                case "System.Windows.PointConverter" or "System.Windows.VectorConverter":
                {
                    var p = Parts(value);
                    if (p.Length != 2) throw Invalid(property, text);
                    return "new " + type.CSharp + "(" + Double(Number(p[0])) + ", " + Double(Number(p[1])) + ")";
                }
                case "System.Windows.SizeConverter" or "System.Windows.RectConverter":
                {
                    if (value == "Empty") return type.CSharp + ".Empty";
                    var p = Parts(value);
                    if (p.Length != (converter.EndsWith("SizeConverter", StringComparison.Ordinal) ? 2 : 4)) throw Invalid(property, text);
                    return "new " + type.CSharp + "(" + string.Join(", ", p.Select(x => Double(Number(x)))) + ")";
                }
                case "System.Windows.Media.ColorConverter":
                    return Color(types, value) ?? "(global::System.Windows.Media.Color)global::System.Windows.Media.ColorConverter.ConvertFromString(" + Quote(value) + ")";
                case "System.Windows.Media.BrushConverter":
                    if (value.StartsWith('#') && Color(types, value) is { } color) return "new global::System.Windows.Media.SolidColorBrush(" + color + ")";
                    if (StaticMember(types, "System.Windows.Media.Brushes", value) is { } brush) return brush;
                    break;
                case "System.Windows.Media.FontFamilyConverter":
                    // A font location ("./Fonts/#Name", "/Assembly;component/Fonts/#Name") resolves against the markup's URI.
                    if (baseUri != null && value.Contains('#')) return "new global::System.Windows.Media.FontFamily(new global::System.Uri(" + Quote(baseUri) + "), " + Quote(value) + ")";
                    return "new global::System.Windows.Media.FontFamily(" + Quote(value) + ")";
                case "System.Windows.FontWeightConverter":
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int weight))
                        return weight is >= 1 and <= 999 ? "global::System.Windows.FontWeight.FromOpenTypeWeight(" + weight.ToString(CultureInfo.InvariantCulture) + ")" : throw Invalid(property, text);
                    return StaticMember(types, "System.Windows.FontWeights", value) ?? throw Invalid(property, text);
                case "System.Windows.FontStyleConverter": return StaticMember(types, "System.Windows.FontStyles", value) ?? throw Invalid(property, text);
                case "System.Windows.FontStretchConverter": return StaticMember(types, "System.Windows.FontStretches", value) ?? throw Invalid(property, text);
                case "System.Windows.Input.CursorConverter":
                    if (StaticMember(types, "System.Windows.Input.Cursors", value) is { } cursor) return cursor;
                    break;
                case "System.Windows.DurationConverter":
                    if (value == "Automatic") return "global::System.Windows.Duration.Automatic";
                    if (value == "Forever") return "global::System.Windows.Duration.Forever";
                    return "new global::System.Windows.Duration(" + TimeSpanExpr(value) + ")";
                case "System.Windows.Media.ImageSourceConverter":
                    // Like XAML with the markup file's base URI: a relative path refers to a resource next to the markup
                    // ("/x.png": from the application root).
                    if (!Uri.TryCreate(value, UriKind.Absolute, out _)) text = Resolve(baseUri ?? "pack://application:,,,/", value);
                    break;
            }
            if (type.FullName == "System.Windows.Input.ICommand" && Command(types, value) is { } command) return command;
            if (converter.Length != 0 && types.Find(converter) is { HasPublicDefaultConstructor: true } c)
                return "((" + type.CSharp + ")new " + c.CSharp + "().ConvertFromInvariantString(" + Quote(text) + "))";
        }
        catch (Exception ex) when (ex is FormatException or OverflowException) { throw Invalid(property, text); }
        throw new FamlException(L($"'{property}' ({type.FullName}) のリテラル '{text}' が不正か、対応していません。", $"Unsupported or invalid literal '{text}' for '{property}' ({type.FullName})."));
    }

    // Commands as XAML's CommandConverter reads them: Class.Member, or a member of the built-in command classes.
    static string? Command(FamlTypeSystem types, string value)
    {
        string[] owners = ["System.Windows.Input.ApplicationCommands", "System.Windows.Input.NavigationCommands", "System.Windows.Input.MediaCommands",
            "System.Windows.Input.ComponentCommands", "System.Windows.Documents.EditingCommands"];
        int dot = value.LastIndexOf('.');
        if (dot > 0)
        {
            string owner = value[..dot], member = value[(dot + 1)..];
            var t = types.FindInXmlns("http://schemas.microsoft.com/winfx/2006/xaml/presentation", owner) ?? types.Find(owner);
            if (t?.StaticPropertyName(member, false) is { } n) return t.CSharp + "." + n;
            if (t?.StaticFieldOwner(member) is { } f) return f.CSharp + "." + member;
            return null;
        }
        foreach (var o in owners)
            if (types.Find(o) is { } t && t.StaticPropertyName(value, false) is { } n) return t.CSharp + "." + n;
        return null;
    }

    // A relative location resolved against a base URI ("/x" from the base's application root).
    // (Pack URIs are resolved as text: System.Uri cannot parse them outside a WPF process.)
    static string Resolve(string baseUri, string relative)
    {
        relative = relative.Replace('\\', '/');
        const string root = "pack://application:,,,";
        if (relative.StartsWith('/')) return root + relative;
        var segments = new List<string>(baseUri.Substring(root.Length).Split('/', StringSplitOptions.RemoveEmptyEntries));
        foreach (var part in relative.Split('/'))
        {
            if (part is "" or ".") continue;
            if (part == "..") { if (segments.Count > 1) segments.RemoveAt(segments.Count - 1); continue; }
            segments.Add(part);
        }
        return root + "/" + string.Join("/", segments);
    }

    static string? Enum(FamlType type, string value, bool numbers)
    {
        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n))
        {
            if (!numbers) return null;
            // Within the underlying type's range (Enum.Parse rejects the others, and C# cannot convert them).
            (long min, long max) = type.EnumUnderlyingType switch
            {
                "System.Byte" => (byte.MinValue, byte.MaxValue), "System.SByte" => (sbyte.MinValue, sbyte.MaxValue),
                "System.Int16" => (short.MinValue, short.MaxValue), "System.UInt16" => (ushort.MinValue, ushort.MaxValue),
                "System.UInt32" => (uint.MinValue, uint.MaxValue), "System.UInt64" => (0L, long.MaxValue), "System.Int64" => (long.MinValue, long.MaxValue),
                _ => (int.MinValue, int.MaxValue),
            };
            if (n < min || n > max) throw new OverflowException();
            return "((" + type.CSharp + ")(" + n.ToString(CultureInfo.InvariantCulture) + "))";
        }
        var names = value.Split(',').Select(x => x.Trim()).ToArray();
        if (names.Length > 1 && !type.IsFlags) return null;
        var resolved = new List<string>();
        foreach (var name in names)
        {
            var match = type.EnumNames.FirstOrDefault(x => x == name) ?? type.EnumNames.FirstOrDefault(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
            if (match == null) return null;
            resolved.Add(type.CSharp + "." + match);
        }
        return resolved.Count == 1 ? resolved[0] : "(" + string.Join(" | ", resolved) + ")";
    }

    static string? StaticMember(FamlTypeSystem types, string owner, string name)
    {
        var t = types.Find(owner);
        return t != null && Identifier(name) && t.StaticPropertyName(name, true) is { } n ? t.CSharp + "." + n : null;
    }

    public static string? Color(FamlTypeSystem types, string value)
    {
        if (!value.StartsWith('#')) return StaticMember(types, "System.Windows.Media.Colors", value);
        string h = value[1..];
        if (h.Length is not (3 or 4 or 6 or 8) || h.Any(c => !Uri.IsHexDigit(c))) throw new FamlException(L($"色 '{value}' が不正です。", $"Invalid color '{value}'."));
        if (h.Length is 3 or 4) h = string.Concat(h.Select(c => new string(c, 2)));
        if (h.Length == 6) h = "FF" + h;
        return "global::System.Windows.Media.Color.FromArgb(0x" + h[..2] + ", 0x" + h[2..4] + ", 0x" + h[4..6] + ", 0x" + h[6..8] + ")";
    }

    static string[] Parts(string value) => value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();

    static double Number(string value)
    {
        if (!double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) throw new FormatException();
        return n;
    }

    // LengthConverter: a number with an optional unit (px, in, cm, pt); "Auto" is NaN.
    static double Length(string value, bool allowAuto)
    {
        if (allowAuto && value.Equals("Auto", StringComparison.OrdinalIgnoreCase)) return double.NaN;
        (string unit, double factor)[] units = [("px", 1), ("in", 96), ("cm", 96 / 2.54), ("pt", 96 / 72.0)];
        foreach (var (unit, factor) in units)
            if (value.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) return Number(value[..^unit.Length]) * factor;
        return Number(value);
    }

    static string Double(double n) =>
        double.IsNaN(n) ? "double.NaN" : double.IsPositiveInfinity(n) ? "double.PositiveInfinity" : double.IsNegativeInfinity(n) ? "double.NegativeInfinity"
        : n.ToString("R", CultureInfo.InvariantCulture) + "d";

    static string TimeSpanExpr(string value) =>
        "new global::System.TimeSpan(" + TimeSpan.Parse(value, CultureInfo.InvariantCulture).Ticks.ToString(CultureInfo.InvariantCulture) + "L)";

    static bool Identifier(string value) => value.Length > 0 && (AsciiLetter(value[0]) || value[0] == '_') && value.All(c => AsciiLetter(c) || c is >= '0' and <= '9' || c == '_');
    static bool AsciiLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
    // Neither NaN nor infinite (double.IsFinite, which .NET Framework lacks).
    internal static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    static FamlException Invalid(string prop, string value) => new(L($"'{prop}' のリテラル '{value}' が不正か、対応していません。", $"Unsupported or invalid literal '{value}' for '{prop}'."));
    static string Char(char c) => c switch { '\\' => "'\\\\'", '\'' => "'\\''", _ when char.IsControl(c) => "'\\u" + ((int)c).ToString("x4") + "'", _ => "'" + c + "'" };

    public static string Quote(string value)
    {
        var b = new StringBuilder("\"");
        foreach (char c in value)
            b.Append(c switch
            {
                '\\' => "\\\\", '"' => "\\\"", '\r' => "\\r", '\n' => "\\n", '\t' => "\\t",
                // Control characters and the line separators C# does not allow inside a string literal (U+0085, U+2028, U+2029).
                _ when char.IsControl(c) || c is '\u2028' or '\u2029' => "\\u" + ((int)c).ToString("x4"),
                _ => c.ToString(),
            });
        return b.Append('"').ToString();
    }
}
