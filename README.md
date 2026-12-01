# Snap2HTMLMergerQt

> Snap2HTML 快照合并器

把多个 [Snap2HTML](https://github.com/rlv-dan/Snap2HTML) 生成的快照 HTML 合并成**一个**可浏览、可搜索、可导出的树形页面，附带一个 Qt 前端（Windows 桌面）。

- 后端 .NET 9，单文件发布，无运行时依赖
- 前端 Python + PySide6，拖放即用
- 兼容 Snap2HTML 2.5+（V2 数据格式）与 2.0–2.14 旧格式（V1）

本项目 Fork 自 [nilaoda/Snap2HTMLMerger](https://github.com/nilaoda/Snap2HTMLMerger)，沿用 **GPLv3** 许可证。

---

## 相比原版的改动

| 改动 | 说明 |
| --- | --- |
| 快照格式 | 支持 Snap2HTML 2.5+ 的新版快照（V2，含 2.52），并兼容 2.0–2.14 的旧版快照（V1），旧格式内部转换为 V2 输出 |
| Qt 前端 | 新增 Qt 前端（PySide6）：拖放、上移/下移、记忆配置、窗口置顶、日志面板、完成后自动打开 |
| 模板汉化 | 可选把结果页的官方英文界面替换为中文（表头、统计、搜索、导出面板），默认关闭 |
| 输出可控 | 自定义输出文件名、虚拟根名称、页面标题 |

---

## 格式支持

| Snap2HTML 版本 | 数据格式 | 状态 | 说明 |
| --- | --- | --- | --- |
| 2.5 / 2.51 / 2.52 | V2 | 支持 | 直接合并，输出也是 V2 |
| 2.0 – 2.14 | V1 | 支持 | 解析后自动转换为 V2 输出 |

模板使用仓库自带的 `template.html`（Snap2HTML 2.52 官方模板）。命令行也接受自己修改过的模板，但必须是 2.5+ 的 V2 模板。

---

## 快速开始

1. 从 [Releases](https://github.com/haneoto/Snap2HTMLMergerQt/releases) 下载 `Snap2HTMLMergerQt-<日期>-win-x64.zip`（如 `Snap2HTMLMergerQt-2026.12.01-win-x64.zip`）。
2. 解压到任意目录，**保持 `_internal` 文件夹与 `Snap2HTMLMergerQt.exe` 同级**。
3. 双击 `Snap2HTMLMergerQt.exe`，把快照 HTML 拖进窗口，选好输出目录，点“开始合并”。

程序是目录版加载，不会向系统临时目录释放后端程序，首次启动稍慢属正常。

---

## 图形界面

列表区本身就是拖放区，一次拖入多个 HTML 即可。

| 操作 | 说明 |
| --- | --- |
| 拖放 / 添加文件… | 只接收 `.html`、`.htm`，重复文件不会重复加入 |
| `Delete` / 移除选中 / 清空 | 从列表移除，不动磁盘文件 |
| 上移 / 下移 | 调整合并顺序（只影响顶层节点排列） |
| 输出目录 | 留空则输出到第一个文件所在目录 |
| 输出文件名 | 留空则自动命名 `merged_yyyy-MM-dd_HH-mm-ss.html`，省略扩展名自动补 `.html` |
| 根目录名称 | 结果页顶层节点名称，留空为 `Z:/` |
| 页面标题 | 结果页标题，留空为 `MergedSnaps` |
| 窗口置顶 | 方便从资源管理器往窗口里拖文件 |
| 汉化官方模板 | 把结果页界面文字换成中文，默认关闭 |
| 合并后打开 | 合并成功自动用默认浏览器打开结果 |

窗口位置、大小、上次的文件列表、输出目录、文件名、根目录名、标题、两个勾选项都会被记住，下次启动直接接着用。

合并过程、输出完整路径、耗时和错误详情都打在“任务信息”面板里，可选中复制。

---

## 命令行

GUI 调用的就是这个后端，也可以单独使用：

```
Snap2HTMLMerger [选项] <模板.html> <快照1.html> [快照2.html ...]
```

| 参数 | 说明 |
| --- | --- |
| `-o`, `--output <路径>` | 输出文件路径，支持 `--output=<路径>`；省略时在当前目录生成 `merged_时间戳.html` |
| `-r`, `--root <名称>` | 结果页虚拟根名称，默认 `Z:/` |
| `-t`, `--title <标题>` | 结果页标题，默认 `MergedSnaps` |
| `--zh`, `--chinese` | 汉化结果页界面文字 |

第一个位置参数必须是模板，后面至少跟一个快照文件，否则按用法错误退出。

示例（cmd）：

```bat
Snap2HTMLMerger -o D:\out\all.html --root "备份总览" --title "2026 年 11 月快照" --zh ^
  template.html D:\snaps\NAS.html D:\snaps\Work.html
```

退出码：`0` 成功，`1` 运行/解析错误，`2` 参数错误。错误信息写到标准输出，便于脚本捕获。

---

## 目录结构

```
src/Snap2HTMLMerger/          后端（C# / .NET 9）
  Program.cs                  命令行入口与参数解析
  HtmlParser.cs               V1 / V2 快照解析
  HtmlWriter.cs               合并输出、子树大小汇总、自然排序
  Localization.cs             官方模板界面中文化
  template.html               Snap2HTML 2.52 官方模板
  Entity.cs / Util.cs         数据结构与编码工具
qt-ui/                        图形界面（Python / PySide6）
  app.py                      主窗口、拖放、配置记忆、后台合并线程
  assets/app.ico | app.png    图标
```

---

## 许可证与致谢

- 本项目基于 [nilaoda/Snap2HTMLMerger](https://github.com/nilaoda/Snap2HTMLMerger)，遵循 **GNU GPL v3**，全文见 [LICENSE](LICENSE)。
- 快照格式与页面模板来自 [Snap2HTML](https://github.com/rlv-dan/Snap2HTML)（作者 rlvision，GPLv3）。
- 二次分发请保留许可证与版权声明，并提供对应源代码。
