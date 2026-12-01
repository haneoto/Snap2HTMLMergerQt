using System.Text;
using Snap2HTMLMerger;

try
{
    Console.OutputEncoding = new UTF8Encoding(false);
}
catch
{
    // 某些重定向环境下无法设置编码，忽略即可
}

string? outputPath = null;
string? rootName = null;
string? pageTitle = null;
var chinese = false;
var positional = new List<string>();

for (var i = 0; i < args.Length; i++)
{
    var arg = args[i];
    if (arg is "-o" or "--output")
    {
        if (i + 1 >= args.Length)
        {
            Console.WriteLine("错误：--output 缺少参数。");
            Environment.ExitCode = 2;
            return;
        }

        outputPath = args[++i];
        continue;
    }

    if (arg.StartsWith("--output=", StringComparison.Ordinal))
    {
        outputPath = arg["--output=".Length..];
        continue;
    }

    if (arg is "-r" or "--root")
    {
        if (i + 1 >= args.Length)
        {
            Console.WriteLine("错误：--root 缺少参数。");
            Environment.ExitCode = 2;
            return;
        }

        rootName = args[++i];
        continue;
    }

    if (arg.StartsWith("--root=", StringComparison.Ordinal))
    {
        rootName = arg["--root=".Length..];
        continue;
    }

    if (arg is "-t" or "--title")
    {
        if (i + 1 >= args.Length)
        {
            Console.WriteLine("错误：--title 缺少参数。");
            Environment.ExitCode = 2;
            return;
        }

        pageTitle = args[++i];
        continue;
    }

    if (arg.StartsWith("--title=", StringComparison.Ordinal))
    {
        pageTitle = arg["--title=".Length..];
        continue;
    }

    if (arg is "--zh" or "--chinese")
    {
        chinese = true;
        continue;
    }

    positional.Add(arg);
}

if (positional.Count < 2)
{
    Console.WriteLine("用法: Snap2HTMLMerger [-o <输出路径>] [--root <根目录名称>] [--title <页面标题>] [--zh] <模板.html> <快照1.html> [快照2.html ...]");
    Environment.ExitCode = 2;
    return;
}

var templateHtml = positional[0];

// Ensure the template file exists
if (!File.Exists(templateHtml))
{
    Console.WriteLine($"错误：找不到模板文件 '{templateHtml}'。");
    Environment.ExitCode = 1;
    return;
}

var htmlFiles = positional.Skip(1).ToArray();
foreach (var htmlFile in htmlFiles)
{
    if (!File.Exists(htmlFile))
    {
        Console.WriteLine($"错误：找不到文件 '{htmlFile}'。");
        Environment.ExitCode = 1;
        return;
    }
}

try
{
    Console.WriteLine($"开始合并，共 {htmlFiles.Length} 个文件。");
    var templateHtmlContent = File.ReadAllText(templateHtml);
    if (!templateHtmlContent.Contains("[DIR DATA]") || !templateHtmlContent.Contains("[DATA VER]"))
    {
        Console.WriteLine("错误：模板文件不是 Snap2HTML 2.5+ 的模板，请使用自带的 template.html。");
        Environment.ExitCode = 1;
        return;
    }

    if (chinese)
    {
        templateHtmlContent = Localization.ToChinese(templateHtmlContent);
    }

    HtmlWriter htmlWriter = new(templateHtmlContent, rootName);
    foreach (var htmlFile in htmlFiles)
    {
        Console.WriteLine($"正在解析 {Path.GetFileName(htmlFile)}");
        try
        {
            var parser = new HtmlParser(htmlFile);
            var data = parser.Parse();
            htmlWriter.AddHtml(data);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"{Path.GetFileName(htmlFile)}: {ex.Message}", ex);
        }
    }

    outputPath ??= $"merged_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.html";

    var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
    if (!string.IsNullOrEmpty(outputDirectory))
    {
        Directory.CreateDirectory(outputDirectory);
    }

    htmlWriter.WriteToFile(outputPath, pageTitle);
    Console.WriteLine($"合并成功，输出已保存到 '{Path.GetFullPath(outputPath)}'。");
}
catch (Exception ex)
{
    Console.WriteLine($"错误：{ex.Message}");
    Environment.ExitCode = 1;
}
