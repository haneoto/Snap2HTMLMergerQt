namespace Snap2HTMLMerger;

/// <summary>
/// 把 Snap2HTML 官方模板中的英文界面文字替换为中文（只改界面文案，不改动数据与结构）。
/// </summary>
public static class Localization
{
    private static readonly (string Old, string New)[] ChineseRules =
    [
        // 表头
        ("<th>Name</th>", "<th>名称</th>"),
        ("<th>Size</th>", "<th>大小</th>"),
        ("<th>Modified</th>", "<th>修改时间</th>"),
        ("<th>Folder</th>", "<th>位置</th>"),

        // 顶部搜索与统计
        ("placeholder=\"search\" id=\"search_text\" title=\"Search Box\"",
            "placeholder=\"搜索\" id=\"search_text\" title=\"搜索框\""),
        (@"Search Tips:\n\nUse * and ? as wildcards. * matches zero or more characters, ? matches exactly one character.\n\nPrefix your search with &gt; to search only the current folder, or &gt;&gt; to search the current folder including sub folders.\n\nPrefix with f: to limit your search to only files, or d: for dirs.",
            @"搜索提示：\n\n* 和 ? 是通配符：* 匹配任意多个字符，? 匹配单个字符。\n\n以 &gt; 开头只搜索当前文件夹，以 &gt;&gt; 开头同时搜索子文件夹。\n\n以 f: 开头只搜索文件，以 d: 开头只搜索文件夹。"),
        ("[NUM FILES] files in [NUM DIRS] folders (<span id=\"tot_size\">[TOT SIZE]</span>)<br>Generated [GEN DATE] by",
            "共 [NUM FILES] 个文件、[NUM DIRS] 个文件夹（<span id=\"tot_size\">[TOT SIZE]</span>）<br>生成于 [GEN DATE]，由"),

        // 加载与页脚
        ("Loading...", "正在加载…"),
        ("JavaScript is required to view the content", "需要启用 JavaScript 才能查看内容"),
        ("Export this View", "导出此视图"),

        // 列表与搜索状态
        ("❌ The contents of this folder could not be read", "❌ 无法读取此文件夹的内容"),
        ("var sFiles = \" files\"; if (countFiles === 1) sFiles = \" file\";",
            "var sFiles = \" 个文件\";"),
        ("var sDirs = \" folders\"; if (countDirs === 1) sDirs = \" folder\";",
            "var sDirs = \" 个文件夹\";"),
        ("return bytes + ' bytes';", "return bytes + ' 字节';"),
        ("\"Searching...\"", "\"正在搜索…\""),
        ("\"No results found for '\" + currentSearch.query + \"'...\"",
            "\"未找到“\" + currentSearch.query + \"”\""),
        ("\"Search Results <span class='path-divider'>/</span>\"",
            "\"搜索结果 <span class='path-divider'>/</span>\""),
        ("\"Search found \" + (countFiles + countDirs) + \" files.\\n\\nShowing large number of files takes a lot of time and the browser might become unresponsive or even crash.\\n\\nDo you want to continue?\"",
            "\"搜索到 \" + (countFiles + countDirs) + \" 个文件。\\n\\n显示大量文件会花费很长时间，浏览器可能无响应甚至崩溃。\\n\\n是否继续？\""),

        // 导出面板
        ("</b> Close</a>", "</b> 关闭</a>"),
        ("<span>Show:</span>", "<span>显示：</span>"),
        (">Files</label>", ">文件</label>"),
        (">Folders</label>", ">文件夹</label>"),
        (">Full path</label>", ">完整路径</label>"),
        (">Plain</label>", ">纯文本</label>"),
        ("<span>Columns:</span>", "<span>列：</span>"),
        (">Path</label>", ">路径</label>"),
        (">Type</label>", ">类型</label>"),
        (">Size</label>", ">大小</label>"),
        (">Date</label>", ">日期</label>"),
        ("💾 Save</a>", "💾 保存</a>"),
        ("<div id=\"export-tip\">Tip: Search for * to export all files and folders</div>",
            "<div id=\"export-tip\">提示：搜索 * 可导出全部文件和文件夹</div>"),

        // 日期按中文习惯显示
        ("dateFormatLocale: undefined,", "dateFormatLocale: \"zh-CN\","),
    ];

    public static string ToChinese(string html)
    {
        foreach (var (oldValue, newValue) in ChineseRules)
        {
            html = html.Replace(oldValue, newValue);
        }

        return html;
    }
}
