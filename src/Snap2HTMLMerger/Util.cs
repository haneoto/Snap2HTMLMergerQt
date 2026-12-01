using System.Globalization;
using System.Text;

namespace Snap2HTMLMerger;

public static class Util
{
    private const string Base36Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>
    /// Snap2HTML 把大小和时间戳存为 36 进制字符串（见 Utils.DecimalToArbitrarySystem）
    /// </summary>
    public static long ParseBase36(string text)
    {
        var value = text.Trim();
        var negative = value.StartsWith('-');
        if (negative) value = value[1..];
        if (value.Length == 0) throw new FormatException($"无法解析 36 进制数值：\"{text}\"");

        long result = 0;
        foreach (var c in value)
        {
            var digit = Base36Digits.IndexOf(char.ToUpperInvariant(c));
            if (digit < 0) throw new FormatException($"无法解析 36 进制数值：\"{text}\"");
            checked { result = result * 36 + digit; }
        }
        return negative ? -result : result;
    }

    public static bool TryParseBase36(string text, out long value)
    {
        try
        {
            value = ParseBase36(text);
            return true;
        }
        catch (FormatException)
        {
            value = 0;
            return false;
        }
    }

    /// <summary>
    /// 把 V1 中可能出现的时间值转换为 Unix 秒。
    /// V1 既可能是 10 位 Unix 时间戳，也可能是 Snap2HTML 输出的本地格式化日期（如 2020/5/16 14:23）。
    /// </summary>
    public static long ParseSnapshotDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        text = text.Trim();

        if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var numeric))
        {
            if (text.Length == 13) return numeric / 1000; // 毫秒
            if (text.Length >= 9) return numeric;         // Unix 秒（兼容 9 位的早期时间戳）
        }

        string[] formats =
        [
            "yyyy/M/d H:mm", "yyyy/M/d HH:mm",
            "yyyy/M/d H:mm:ss", "yyyy/M/d HH:mm:ss",
            "yyyy-M-d H:mm", "yyyy-M-d HH:mm",
            "yyyy-M-d H:mm:ss", "yyyy-M-d HH:mm:ss",
            "yyyy.M.d H:mm", "yyyy.M.d HH:mm",
            "yyyy.M.d H:mm:ss", "yyyy.M.d HH:mm:ss",
            "yyyy/M/d", "yyyy-M-d", "yyyy.M.d",
            "yyyyMMdd", "yyyyMMddHHmmss",
            "M/d/yyyy H:mm", "M/d/yyyy h:mm tt", "M/d/yyyy H:mm:ss",
        ];

        if (DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeLocal, out var exact))
        {
            return new DateTimeOffset(exact).ToUnixTimeSeconds();
        }

        if (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var parsed)
            || DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out parsed))
        {
            return new DateTimeOffset(parsed).ToUnixTimeSeconds();
        }

        return 0;
    }

    /// <summary>拆开 "name*size36*date36"，返回原始（仍带转义的）片段</summary>
    public static (string Name, string Size, string Date) SplitFolderItem(string item)
    {
        var firstStar = item.IndexOf('*');
        var lastStar = item.LastIndexOf('*');
        if (firstStar < 0 || firstStar == lastStar)
            throw new FormatException($"无法解析目录/文件项：\"{item}\"");
        return (item[..firstStar], item[(firstStar + 1)..lastStar], item[(lastStar + 1)..]);
    }

    public static string ToBase36(long value)
    {
        if (value == 0) return "0";

        var negative = value < 0;
        // 避免 long.MinValue 直接取反溢出
        var current = negative ? (ulong)(-(value + 1)) + 1 : (ulong)value;
        Span<char> buffer = stackalloc char[16];
        var index = buffer.Length;
        while (current > 0)
        {
            buffer[--index] = Base36Digits[(int)(current % 36)];
            current /= 36;
        }

        var text = new string(buffer[index..]);
        return negative ? "-" + text : text;
    }

    /// <summary>
    /// 与 .NET 的 HttpUtility.JavaScriptStringEncode 保持一致（Snap2HTML 用后者写数据）
    /// </summary>
    public static string JavaScriptStringEncode(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        StringBuilder? builder = null;
        var start = 0;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (!CharRequiresJavaScriptEncoding(c)) continue;

            builder ??= new StringBuilder(value.Length + 8);
            if (i > start) builder.Append(value, start, i - start);
            switch (c)
            {
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case '\n': builder.Append("\\n"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                default:
                    builder.Append("\\u");
                    builder.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    break;
            }
            start = i + 1;
        }

        if (builder is null) return value;
        if (start < value.Length) builder.Append(value, start, value.Length - start);
        return builder.ToString();
    }

    /// <summary>
    /// 解析 JavaScript 字符串字面量中的转义（输入不含首尾引号）
    /// </summary>
    public static string JavaScriptStringDecode(string value)
    {
        if (value.IndexOf('\\') < 0) return value;

        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c != '\\' || i == value.Length - 1)
            {
                builder.Append(c);
                continue;
            }

            var escaped = value[++i];
            switch (escaped)
            {
                case 'r': builder.Append('\r'); break;
                case 'n': builder.Append('\n'); break;
                case 't': builder.Append('\t'); break;
                case 'b': builder.Append('\b'); break;
                case 'f': builder.Append('\f'); break;
                case 'v': builder.Append('\v'); break;
                case '0': builder.Append('\0'); break;
                case 'u' when i + 4 < value.Length:
                    if (int.TryParse(value.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var unicode))
                    {
                        builder.Append((char)unicode);
                        i += 4;
                    }
                    else
                    {
                        builder.Append('u');
                    }
                    break;
                case 'x' when i + 2 < value.Length:
                    if (int.TryParse(value.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
                    {
                        builder.Append((char)hex);
                        i += 2;
                    }
                    else
                    {
                        builder.Append('x');
                    }
                    break;
                default:
                    // \" \\ \/ \' 等
                    builder.Append(escaped);
                    break;
            }
        }
        return builder.ToString();
    }

    /// <summary>与 Snap2HTML 的 Utils.BytesToFilesize 保持一致</summary>
    public static string BytesToFilesize(long bytes)
    {
        double kilobyte = 1024;
        double megabyte = kilobyte * 1024;
        double gigabyte = megabyte * 1024;
        double terabyte = gigabyte * 1024;

        if (bytes >= 0 && bytes < kilobyte) return bytes + " bytes";
        if (bytes >= kilobyte && bytes < megabyte) return Math.Round(bytes / kilobyte, 0) + " KB";
        if (bytes >= megabyte && bytes < gigabyte) return Math.Round(bytes / megabyte, 1) + " MB";
        if (bytes >= gigabyte && bytes < terabyte) return Math.Round(bytes / gigabyte, 2) + " GB";
        if (bytes >= terabyte) return Math.Round(bytes / terabyte, 2) + " TB";
        return bytes + " bytes";
    }

    public static readonly IComparer<string> NaturalNameComparer = new NaturalStringComparer();

    private sealed class NaturalStringComparer : IComparer<string>
    {
        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
            {
                if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
                {
                    var startX = i;
                    var startY = j;
                    while (i < x.Length && char.IsDigit(x[i])) i++;
                    while (j < y.Length && char.IsDigit(y[j])) j++;

                    var nx = x.AsSpan(startX, i - startX).TrimStart('0');
                    var ny = y.AsSpan(startY, j - startY).TrimStart('0');

                    if (nx.Length != ny.Length) return nx.Length < ny.Length ? -1 : 1;
                    var digits = nx.SequenceCompareTo(ny);
                    if (digits != 0) return digits;

                    // 数值相同时，前导零少的排在前面
                    var zeros = (i - startX).CompareTo(j - startY);
                    if (zeros != 0) return zeros;
                }
                else
                {
                    var cx = char.ToUpperInvariant(x[i]);
                    var cy = char.ToUpperInvariant(y[j]);
                    if (cx != cy) return cx < cy ? -1 : 1;
                    i++;
                    j++;
                }
            }

            return (x.Length - i).CompareTo(y.Length - j);
        }
    }

    private static bool CharRequiresJavaScriptEncoding(char c)
    {
        return c < 0x20
               || c == '"'
               || c == '\\'
               || c == '\''
               || c == '<'
               || c == '>'
               || c == '&'
               || c == '\u0085'
               || c == '\u2028'
               || c == '\u2029';
    }
}
