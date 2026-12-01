using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Snap2HTMLMerger;

/// <summary>解析 Snap2HTML 2.5+（数据格式 V2）生成的 HTML。</summary>
public partial class HtmlParser
{
    private const int SupportedDataVersion = 2;

    private readonly string _html;
    private readonly string _fileName;

    public HtmlParser(string htmlPath)
    {
        _html = File.ReadAllText(htmlPath);
        _fileName = Path.GetFileNameWithoutExtension(htmlPath);
    }

    public SnapHtmlInfo Parse()
    {
        return DetectDataVersion() switch
        {
            2 => ParseV2(),
            1 => ParseV1(),
            _ => throw new InvalidDataException("不支持的 Snap2HTML 数据版本。"),
        };
    }

    private SnapHtmlInfo ParseV2()
    {
        var entries = ParseDirEntries();
        if (entries.Count == 0)
            throw new InvalidDataException("未在文件内找到 Snap2HTML 目录数据。");

        for (var i = 1; i < entries.Count; i++)
        {
            if (entries[i].Dir.ParentId == -1)
                throw new InvalidDataException("该文件包含多个根目录，暂不支持合并这类文件。");
        }

        if (entries[0].Dir.ParentId != -1)
            throw new InvalidDataException("Snap2HTML 目录数据格式异常：第一个目录不是根目录。");

        var dirs = entries.Select(x => x.Dir).ToList();
        for (var i = 0; i < dirs.Count; i++)
        {
            if (dirs[i].ParentId < -1 || dirs[i].ParentId >= dirs.Count)
                throw new InvalidDataException($"第 {i + 1} 个目录的父目录 ID 无效。");
            foreach (var subdirId in ParseSubdirIds(dirs[i].SubdirIds))
            {
                if (subdirId < 0 || subdirId >= dirs.Count)
                    throw new InvalidDataException($"第 {i + 1} 个目录的子目录 ID 无效。");
            }
        }

        var meta = entries[0].MetadataJson is { } json ? ParseMetadata(json) : null;

        var (_, rootSizeText, rootDateText) = Util.SplitFolderItem(dirs[0].FolderItem);
        Util.TryParseBase36(rootSizeText, out var rootSize);
        Util.TryParseBase36(rootDateText, out var rootDate);

        return new SnapHtmlInfo
        {
            FileName = _fileName,
            Title = meta?.Title is { Length: > 0 } title ? title : ReadHtmlTitle(),
            NumberOfFiles = meta?.NumFiles ?? dirs.Sum(x => x.Files.Count),
            TotalBytes = meta?.TotBytes ?? (rootSize > 0 ? rootSize : 0),
            Timestamp = meta?.Timestamp is > 0 ? meta.Timestamp : rootDate,
            Dirs = dirs,
        };
    }

    /// <summary>
    /// 解析 Snap2HTML 2.0-2.14（数据格式 V1），并转换为内部结构，
    /// 合并结果统一输出为 V2（2.5+）格式。
    /// </summary>
    private SnapHtmlInfo ParseV1()
    {
        var entries = ParseV1Entries();
        if (entries.Count == 0)
            throw new InvalidDataException("未在文件内找到 Snap2HTML V1 目录数据。");

        var parents = new int[entries.Count];
        var hasParent = new bool[entries.Count];
        parents[0] = -1;
        hasParent[0] = true;

        // V1 中每个目录的最后一个元素列出了其子目录 ID
        for (var i = 0; i < entries.Count; i++)
        {
            foreach (var childId in entries[i].SubdirIds)
            {
                if (childId < 0 || childId >= entries.Count)
                    throw new InvalidDataException($"第 {i + 1} 个目录引用了无效的子目录 ID {childId}。");

                parents[childId] = i;
                hasParent[childId] = true;
            }
        }

        // 极少数目录可能未被任何父目录引用，此时按路径前缀推断
        for (var i = 1; i < entries.Count; i++)
        {
            if (!hasParent[i]) parents[i] = FindParentByPath(entries, i);
        }

        // 按最终的父子关系重建子目录列表，保留原有顺序，并补入推断出的目录
        var children = new List<int>[entries.Count];
        for (var i = 0; i < entries.Count; i++) children[i] = [];

        for (var i = 0; i < entries.Count; i++)
        {
            foreach (var childId in entries[i].SubdirIds)
            {
                if (parents[childId] == i && !children[i].Contains(childId))
                    children[i].Add(childId);
            }
        }

        for (var i = 1; i < entries.Count; i++)
        {
            if (!hasParent[i] && !children[parents[i]].Contains(i))
                children[parents[i]].Add(i);
        }

        var dirs = new List<SnapDirInfo>(entries.Count);
        long fileCount = 0;
        long totalBytes = 0;

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var name = i == 0 ? entry.Path : GetLeafName(entry.Path);

            var files = new List<string>(entry.Files.Count);
            foreach (var file in entry.Files)
            {
                files.Add($"{Util.JavaScriptStringEncode(file.Name)}*{Util.ToBase36(file.Size)}*{Util.ToBase36(file.Modified)}");
                fileCount++;
                if (file.Size > 0) totalBytes += file.Size;
            }

            dirs.Add(new SnapDirInfo
            {
                FolderItem = $"{Util.JavaScriptStringEncode(name)}*{Util.ToBase36(entry.TotalSize)}*{Util.ToBase36(entry.Modified)}",
                ParentId = i == 0 ? -1 : parents[i],
                SubdirIds = string.Join('*', children[i]),
                Files = files,
            });
        }

        var declaredFiles = ReadV1NumberOfFiles();
        var rootSize = entries[0].TotalSize > 0 ? entries[0].TotalSize : totalBytes;

        return new SnapHtmlInfo
        {
            FileName = _fileName,
            Title = ReadHtmlTitle(),
            NumberOfFiles = declaredFiles > 0 ? declaredFiles : fileCount,
            TotalBytes = rootSize,
            Timestamp = entries[0].Modified,
            Dirs = dirs,
        };
    }

    private List<V1Entry> ParseV1Entries()
    {
        var result = new List<V1Entry>();
        using var reader = new StringReader(_html);
        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("D.p([", StringComparison.Ordinal) || !line.EndsWith("])", StringComparison.Ordinal))
                continue;

            var elements = ParseArrayElements(line[5..^2]);
            if (elements.Count < 3
                || elements[0] is not string folderItem
                || elements[^1] is not string subdirIds)
            {
                throw new InvalidDataException($"V1 目录数据格式异常：{Truncate(line)}");
            }

            long totalSize = 0;
            if (elements[^2] is long numericSize)
                totalSize = numericSize;
            else if (elements[^2] is string sizeText)
                TryParseV1Size(sizeText, out totalSize);

            var (path, modified) = ParseV1FolderItem(folderItem);
            var files = new List<V1File>();
            for (var i = 1; i < elements.Count - 2; i++)
            {
                if (elements[i] is not string fileItem)
                    throw new InvalidDataException($"V1 目录数据格式异常：{Truncate(line)}");
                files.Add(ParseV1File(fileItem));
            }

            result.Add(new V1Entry(path, modified, totalSize, files, ParseSubdirIds(subdirIds).ToList()));
        }

        return result;
    }

    private static (string Path, long Modified) ParseV1FolderItem(string item)
    {
        var parts = item.Split('*');
        if (parts.Length < 2)
            throw new InvalidDataException($"V1 目录项格式异常：{item}");

        // 与 Snap2HTML 模板一致：路径取第 1 段，日期取第 3 段（允许后面还有 created 等额外字段）
        var path = Util.JavaScriptStringDecode(parts[0]).Replace('\\', '/');
        var date = parts.Length >= 3 ? parts[2] : string.Empty;
        return (path, Util.ParseSnapshotDate(date));
    }

    private static V1File ParseV1File(string item)
    {
        var parts = item.Split('*');

        // 标准布局："名称*大小*日期"，后面可能还有 created 等额外字段
        if (parts.Length >= 2 && TryParseV1Size(parts[1], out var size))
        {
            var date = parts.Length >= 3 ? parts[2] : string.Empty;
            return new V1File(Util.JavaScriptStringDecode(parts[0]), size, Util.ParseSnapshotDate(date));
        }

        // 兼容不同版本的字段布局：在后续字段中寻找第一个可解析为大小的字段
        for (var i = 2; i < parts.Length; i++)
        {
            if (!TryParseV1Size(parts[i], out size)) continue;

            var date = i + 1 < parts.Length ? parts[i + 1] : string.Empty;
            var name = string.Join('*', parts[..i]);
            return new V1File(Util.JavaScriptStringDecode(name), size, Util.ParseSnapshotDate(date));
        }

        // 名称本身含 * 时，退回到从末尾解析
        if (parts.Length >= 3 && TryParseV1Size(parts[^2], out size))
        {
            return new V1File(
                Util.JavaScriptStringDecode(string.Join('*', parts[..^2])),
                size,
                Util.ParseSnapshotDate(parts[^1]));
        }

        // 实在无法识别大小时按 0 处理，避免整个合并失败
        var fallbackDate = parts.Length >= 3 ? parts[2] : string.Empty;
        return new V1File(Util.JavaScriptStringDecode(parts[0]), 0, Util.ParseSnapshotDate(fallbackDate));
    }

    private static bool TryParseV1Size(string text, out long size)
    {
        text = text.Trim()
            .Replace(",", string.Empty)
            .Replace(" ", string.Empty)
            .Replace("\u00A0", string.Empty)
            .Replace("\u202F", string.Empty);
        return long.TryParse(text, out size);
    }

    private static string GetLeafName(string path)
    {
        var normalized = path.Replace('\\', '/').TrimEnd('/');
        var slash = normalized.LastIndexOf('/');
        return slash >= 0 && slash < normalized.Length - 1 ? normalized[(slash + 1)..] : normalized;
    }

    private static int FindParentByPath(List<V1Entry> entries, int index)
    {
        var path = entries[index].Path.Replace('\\', '/').TrimEnd('/');
        var best = 0;
        var bestLength = -1;

        for (var i = 0; i < entries.Count; i++)
        {
            if (i == index) continue;

            var candidate = entries[i].Path.Replace('\\', '/').TrimEnd('/');
            if (candidate.Length == 0 || candidate.Length >= path.Length) continue;

            if (path.StartsWith(candidate + "/", StringComparison.OrdinalIgnoreCase) && candidate.Length > bestLength)
            {
                best = i;
                bestLength = candidate.Length;
            }
        }

        return best;
    }

    private long ReadV1NumberOfFiles()
    {
        var match = NumberOfFilesRegex().Match(_html);
        return match.Success && long.TryParse(match.Groups[1].Value, out var value) ? value : 0;
    }

    private int DetectDataVersion()
    {
        var match = DataVersionRegex().Match(_html);
        if (match.Success)
        {
            var version = int.Parse(match.Groups[1].Value);
            if (version != SupportedDataVersion)
                throw new InvalidDataException(
                    $"不支持的数据版本 {version}，当前支持数据版本 2（Snap2HTML 2.5+）和 V1（Snap2HTML 2.0-2.14）。");
            return 2;
        }

        if (_html.Contains("D.p([", StringComparison.Ordinal)
            || _html.Contains("var sourceRoot", StringComparison.Ordinal))
        {
            return 1;
        }

        throw new InvalidDataException("未找到 Snap2HTML 数据，可能不是 Snap2HTML 生成的 HTML 文件。");
    }

    private List<ParsedDir> ParseDirEntries()
    {
        var result = new List<ParsedDir>();
        using var reader = new StringReader(GetDataRegion());
        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("p([", StringComparison.Ordinal) || !line.EndsWith("])", StringComparison.Ordinal))
                continue;

            var elements = ParseArrayElements(line[3..^2]);
            if (elements.Count < 3
                || elements[0] is not string folderItem
                || elements[1] is not long parentId
                || elements[2] is not string subdirIds)
            {
                throw new InvalidDataException($"目录数据格式异常：{Truncate(line)}");
            }

            var files = new List<string>();
            string? metadataJson = null;
            for (var i = 3; i < elements.Count; i++)
            {
                switch (elements[i])
                {
                    case string file:
                        files.Add(file);
                        break;
                    case RawJson json when i == elements.Count - 1:
                        metadataJson = json.Text;
                        break;
                    default:
                        throw new InvalidDataException($"目录数据格式异常：{Truncate(line)}");
                }
            }

            result.Add(new ParsedDir(new SnapDirInfo
            {
                FolderItem = folderItem,
                ParentId = parentId,
                SubdirIds = subdirIds,
                Files = files,
            }, metadataJson));
        }

        return result;
    }

    private string GetDataRegion()
    {
        const string startMarker = "// [SNAPDATA]";
        const string endMarker = "// [/SNAPDATA]";

        var start = _html.IndexOf(startMarker, StringComparison.Ordinal);
        if (start < 0) return _html;

        start += startMarker.Length;
        var end = _html.IndexOf(endMarker, start, StringComparison.Ordinal);
        return end < 0 ? _html[start..] : _html[start..end];
    }

    private static List<object> ParseArrayElements(string content)
    {
        var result = new List<object>();
        var index = 0;
        SkipWhitespace(content, ref index);

        while (index < content.Length)
        {
            var c = content[index];
            if (c == ',')
            {
                index++;
                SkipWhitespace(content, ref index);
                continue;
            }

            if (c == '"')
            {
                result.Add(ReadStringRaw(content, ref index));
            }
            else if (c == '{')
            {
                result.Add(new RawJson(ReadObjectRaw(content, ref index)));
            }
            else
            {
                result.Add(ReadNumber(content, ref index));
            }

            SkipWhitespace(content, ref index);
        }

        return result;
    }

    /// <summary>读取字符串内容（不含首尾引号），保留原有的 JavaScript 转义序列。</summary>
    private static string ReadStringRaw(string content, ref int index)
    {
        index++; // 跳过起始引号
        var start = index;

        while (index < content.Length)
        {
            switch (content[index])
            {
                case '\\':
                    index += 2;
                    continue;
                case '"':
                    var value = content[start..index];
                    index++;
                    return value;
                default:
                    index++;
                    continue;
            }
        }

        throw new InvalidDataException("字符串未闭合。");
    }

    private static string ReadObjectRaw(string content, ref int index)
    {
        var start = index;
        var depth = 0;
        var inString = false;

        while (index < content.Length)
        {
            var c = content[index];
            if (inString)
            {
                if (c == '\\')
                {
                    index += 2;
                    continue;
                }
                if (c == '"') inString = false;
                index++;
                continue;
            }

            if (c == '"')
            {
                inString = true;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    index++;
                    return content[start..index];
                }
            }

            index++;
        }

        throw new InvalidDataException("JSON 对象未闭合。");
    }

    private static long ReadNumber(string content, ref int index)
    {
        var start = index;
        if (content[index] == '-') index++;
        while (index < content.Length && content[index] is >= '0' and <= '9') index++;

        if (start == index) throw new InvalidDataException("无法解析数字。");
        if (!long.TryParse(content.AsSpan(start, index - start), out var value))
            throw new InvalidDataException($"无法解析数字：\"{content[start..Math.Min(content.Length, start + 20)]}\"");
        return value;
    }

    internal static IEnumerable<int> ParseSubdirIds(string text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        foreach (var raw in text.Split('*'))
        {
            var part = raw.Trim();
            if (part.Length == 0) continue;
            if (!int.TryParse(part, out var id))
                throw new InvalidDataException($"子目录 ID 格式异常：\"{part}\"");
            yield return id;
        }
    }

    private static void SkipWhitespace(string content, ref int index)
    {
        while (index < content.Length && char.IsWhiteSpace(content[index])) index++;
    }

    private static SnapMetadata? ParseMetadata(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            return new SnapMetadata
            {
                Title = GetString(root, "title"),
                Timestamp = GetInt64(root, "timestamp"),
                NumFiles = GetInt64(root, "numFiles"),
                NumDirs = GetInt64(root, "numDirs"),
                TotBytes = GetInt64(root, "totBytes"),
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string GetString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static long GetInt64(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value)
               && value.ValueKind == JsonValueKind.Number
               && value.TryGetInt64(out var number)
            ? number
            : 0;
    }

    private string ReadHtmlTitle()
    {
        var match = TitleRegex().Match(_html);
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value) : _fileName;
    }

    private static string Truncate(string text) => text.Length <= 200 ? text : text[..200] + "...";

    private sealed record ParsedDir(SnapDirInfo Dir, string? MetadataJson);

    private sealed record RawJson(string Text);

    private sealed record V1Entry(string Path, long Modified, long TotalSize, List<V1File> Files, List<int> SubdirIds);

    private sealed record V1File(string Name, long Size, long Modified);

    private sealed class SnapMetadata
    {
        public string Title { get; init; } = string.Empty;
        public long Timestamp { get; init; }
        public long NumFiles { get; init; }
        public long NumDirs { get; init; }
        public long TotBytes { get; init; }
    }

    [GeneratedRegex(@"dataVersion\s*:\s*(\d+)")]
    private static partial Regex DataVersionRegex();

    [GeneratedRegex(@"var\s+numberOfFiles\s*=\s*(\d+)\s*;")]
    private static partial Regex NumberOfFilesRegex();

    [GeneratedRegex(@"<title>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex TitleRegex();
}
