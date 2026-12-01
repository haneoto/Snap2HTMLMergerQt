namespace Snap2HTMLMerger;

/// <summary>
/// 一个由 Snap2HTML 2.5+ 生成的快照文件（数据格式 V2）
/// </summary>
public class SnapHtmlInfo
{
    public required string FileName { get; set; }
    public required string Title { get; set; }
    public required long NumberOfFiles { get; set; }
    public required long TotalBytes { get; set; }
    public required long Timestamp { get; set; }
    public List<SnapDirInfo> Dirs { get; set; } = [];
}

/// <summary>
/// 数据格式 V2 中的一个目录项，索引即该目录在快照内的 ID。
/// 字符串均保留源文件中的 JavaScript 转义形式，合并时原样写出。
/// </summary>
public class SnapDirInfo
{
    /// <summary>"name*size36*date36"（不含首尾引号）</summary>
    public required string FolderItem { get; set; }
    /// <summary>父目录在快照内的 ID，根目录为 -1</summary>
    public required long ParentId { get; set; }
    /// <summary>"1*2*3" 形式的子目录 ID 列表，可能为空字符串</summary>
    public required string SubdirIds { get; set; }
    /// <summary>每个文件为 "name*size36*date36"（不含首尾引号）</summary>
    public List<string> Files { get; set; } = [];
}
