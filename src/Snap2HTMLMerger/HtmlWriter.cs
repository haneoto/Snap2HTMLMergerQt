using System.Net;
using System.Text;

namespace Snap2HTMLMerger;

/// <summary>
/// 把多个 Snap2HTML 2.5+ 快照合并为一个（数据格式 V2）
/// </summary>
public class HtmlWriter(string templateHtml, string? rootName = null)
{
    private const string DefaultRoot = "Z:/";
    private const string AppName = "Snap2HTML";
    private const string AppVersion = "2.52";
    private const string AppLink = "https://www.rlvision.com";

    private readonly string _root = string.IsNullOrWhiteSpace(rootName) ? DefaultRoot : rootName;

    private long _allFilesCount;
    private long _allDirCount;
    private long _totalBytes;
    private long _maxModified;

    private readonly List<SnapDirInfo> _allDirs = [];
    private readonly List<(long Index, string Name)> _rootSnapshots = [];

    // 索引 0 留给虚拟根目录
    private long _indexOffset = 1;

    public void AddHtml(SnapHtmlInfo htmlInfo)
    {
        if (htmlInfo.Dirs.Count == 0) return;

        _allFilesCount += htmlInfo.NumberOfFiles;
        _allDirCount += htmlInfo.Dirs.Count;
        _totalBytes += htmlInfo.TotalBytes;
        _rootSnapshots.Add((_indexOffset, htmlInfo.FileName));

        // Snap2HTML 2.5+ 的目录项里存的是目录的递归总大小，而旧版（V1）的目录项大小恒为 0。
        // 这里统一按文件列表重新计算递归大小，保证合并后的目录大小显示正常。
        var deepSizes = ComputeDeepSizes(htmlInfo.Dirs);

        // 默认排序与 Snap2HTML 2.52 一致：目录与文件都按名称自然排序（EX2 排在 EX10 前面）
        var sortedSubdirs = new List<int>[htmlInfo.Dirs.Count];
        for (var i = 0; i < htmlInfo.Dirs.Count; i++)
        {
            sortedSubdirs[i] = SortSubdirs(htmlInfo.Dirs, htmlInfo.Dirs[i].SubdirIds);
        }

        var offset = _indexOffset;
        for (var i = 0; i < htmlInfo.Dirs.Count; i++)
        {
            var dir = htmlInfo.Dirs[i];
            var (name, size, date) = Util.SplitFolderItem(dir.FolderItem);
            var fixedSize = deepSizes[i] < 0 ? size : Util.ToBase36(deepSizes[i]);
            var files = SortFiles(dir.Files);

            if (i == 0)
            {
                // 快照根目录改用文件名，方便在同级中区分各快照
                dir = new SnapDirInfo
                {
                    FolderItem = $"{(Util.JavaScriptStringEncode(htmlInfo.FileName))}*{fixedSize}*{date}",
                    ParentId = 0,
                    SubdirIds = RemapSubdirIds(sortedSubdirs[i], offset),
                    Files = files,
                };

                if (Util.TryParseBase36(date, out var rootDate) && rootDate > _maxModified)
                    _maxModified = rootDate;
            }
            else
            {
                dir = new SnapDirInfo
                {
                    FolderItem = $"{name}*{fixedSize}*{date}",
                    ParentId = dir.ParentId + offset,
                    SubdirIds = RemapSubdirIds(sortedSubdirs[i], offset),
                    Files = files,
                };
            }

            _allDirs.Add(dir);
        }

        _indexOffset += htmlInfo.Dirs.Count;
    }

    public void WriteToFile(string outputPath, string? title = null)
    {
        if (_allDirs.Count == 0)
            throw new InvalidOperationException("没有可合并的目录数据。");

        var htmlTitle = string.IsNullOrWhiteSpace(title) ? "MergedSnaps" : title;
        var now = DateTimeOffset.Now;
        var timestamp = now.ToUnixTimeSeconds();

        var dirData = BuildDirData(htmlTitle, timestamp);
        var html = templateHtml
            .Replace("[PAGE TITLE]", WebUtility.HtmlEncode(htmlTitle))
            .Replace("[PAGE TITLE JS]", Util.JavaScriptStringEncode(htmlTitle))
            .Replace("[BODY TITLE]", WebUtility.HtmlEncode(htmlTitle).Replace("\\", "\\<wbr>"))
            .Replace("[APP LINK]", AppLink)
            .Replace("[APP NAME]", AppName)
            .Replace("[APP VER]", AppVersion)
            .Replace("[DATA VER]", "2")
            .Replace("[GEN TIME]", now.ToString("t"))
            .Replace("[GEN DATE]", now.ToString("d"))
            .Replace("[GEN TIMESTAMP]", timestamp.ToString())
            .Replace("[NUM FILES]", _allFilesCount.ToString())
            .Replace("[NUM DIRS]", _allDirCount.ToString())
            .Replace("[TOT SIZE]", Util.BytesToFilesize(_totalBytes))
            .Replace("[TOT BYTES]", _totalBytes.ToString())
            .Replace("[DIR DATA]", dirData);

        File.WriteAllText(outputPath, html, new UTF8Encoding(false));
    }

    private string BuildDirData(string title, long timestamp)
    {
        var builder = new StringBuilder();

        // 虚拟根目录，每个快照的根目录挂到它下面
        builder.Append("p([\"")
            .Append(Util.JavaScriptStringEncode(_root))
            .Append('*').Append(Util.ToBase36(_totalBytes))
            .Append('*').Append(Util.ToBase36(_maxModified))
            .Append("\",-1,\"")
            .Append(string.Join('*', _rootSnapshots
                .OrderBy(x => x.Name, Util.NaturalNameComparer)
                .Select(x => x.Index)))
            .Append("\",")
            .Append(BuildMetadata(title, timestamp))
            .Append("])");

        foreach (var dir in _allDirs)
        {
            builder.AppendLine();
            builder.Append("p([\"").Append(dir.FolderItem).Append("\",")
                .Append(dir.ParentId)
                .Append(",\"").Append(dir.SubdirIds).Append('"');

            foreach (var file in dir.Files)
            {
                builder.Append(",\"").Append(file).Append('"');
            }

            builder.Append("])");
        }

        return builder.ToString();
    }

    private string BuildMetadata(string title, long timestamp)
    {
        return $"{{\"linkRoot\":\"\",\"numDirs\":{_allDirCount},\"numFiles\":{_allFilesCount}," +
               $"\"sourceDir\":\"{Util.JavaScriptStringEncode(_root)}\",\"timestamp\":{timestamp}," +
               $"\"title\":\"{Util.JavaScriptStringEncode(title)}\",\"totBytes\":{_totalBytes}}}";
    }

    /// <summary>
    /// 按文件列表自底向上计算每个目录的递归总大小（含所有子目录）。
    /// 源目录项大小为 -1（目录读取失败）时保留 -1。
    /// </summary>
    private static long[] ComputeDeepSizes(List<SnapDirInfo> dirs)
    {
        var count = dirs.Count;
        var ownSizes = new long[count];
        var parents = new int[count];

        for (var i = 0; i < count; i++)
        {
            var (_, sizeText, _) = Util.SplitFolderItem(dirs[i].FolderItem);
            var markedError = Util.TryParseBase36(sizeText, out var originalSize) && originalSize < 0;

            long own = 0;
            foreach (var file in dirs[i].Files)
            {
                try
                {
                    var (_, fileSizeText, _) = Util.SplitFolderItem(file);
                    if (Util.TryParseBase36(fileSizeText, out var fileSize) && fileSize > 0) own += fileSize;
                }
                catch (FormatException)
                {
                    // 忽略无法解析的文件项，不影响整体合并
                }
            }

            ownSizes[i] = markedError ? -1 : own;
            parents[i] = dirs[i].ParentId is >= 0 and < int.MaxValue ? (int)dirs[i].ParentId : -1;
        }

        var children = new List<int>[count];
        for (var i = 0; i < count; i++) children[i] = [];
        for (var i = 0; i < count; i++)
        {
            var parent = parents[i];
            if (parent >= 0 && parent < count) children[parent].Add(i);
        }

        var pendingChildren = new int[count];
        var queue = new Queue<int>();
        for (var i = 0; i < count; i++)
        {
            pendingChildren[i] = children[i].Count;
            if (pendingChildren[i] == 0) queue.Enqueue(i);
        }

        var result = new long[count];
        var resolved = new bool[count];

        while (queue.Count > 0)
        {
            var index = queue.Dequeue();
            resolved[index] = true;

            var total = ownSizes[index];
            if (total >= 0)
            {
                foreach (var child in children[index])
                {
                    if (result[child] > 0) total += result[child];
                }
            }

            result[index] = total;

            var parent = parents[index];
            if (parent < 0 || parent >= count || resolved[parent]) continue;

            if (--pendingChildren[parent] == 0) queue.Enqueue(parent);
        }

        // 理论上不会出现环；如遇异常数据，退回目录自身的文件大小总和
        for (var i = 0; i < count; i++)
        {
            if (!resolved[i]) result[i] = ownSizes[i];
        }

        return result;
    }

    /// <summary>取出 "name*size36*date36" 中的名称并还原 JavaScript 转义，用于排序比较。</summary>
    private static string ItemName(string item)
    {
        try
        {
            return Util.JavaScriptStringDecode(Util.SplitFolderItem(item).Name);
        }
        catch (FormatException)
        {
            return item;
        }
    }

    private static List<int> SortSubdirs(List<SnapDirInfo> dirs, string subdirIds)
    {
        return HtmlParser.ParseSubdirIds(subdirIds)
            .Distinct()
            .OrderBy(id => id >= 0 && id < dirs.Count ? ItemName(dirs[id].FolderItem) : string.Empty,
                Util.NaturalNameComparer)
            .ThenBy(id => id)
            .ToList();
    }

    private static List<string> SortFiles(List<string> files)
    {
        return files.OrderBy(ItemName, Util.NaturalNameComparer).ToList();
    }

    private static string RemapSubdirIds(List<int> subdirIds, long offset)
    {
        return string.Join('*', subdirIds.Select(x => x + offset));
    }
}
