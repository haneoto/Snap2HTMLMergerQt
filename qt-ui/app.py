"""Snap2HTML 合并工具（Qt 图形界面）

把多个 Snap2HTML 生成的 HTML 拖进窗口，点击“开始合并”即可。
界面会记住上次拖入的文件、输出目录和窗口位置。
"""

from __future__ import annotations

import datetime
import os
import subprocess
import sys
import tempfile
import time

from PySide6.QtCore import QEvent, QSettings, Qt, QThread, QUrl, Signal
from PySide6.QtGui import (
    QDesktopServices,
    QDragEnterEvent,
    QDropEvent,
    QIcon,
    QPainter,
    QPalette,
)
from PySide6.QtWidgets import (
    QAbstractItemView,
    QApplication,
    QCheckBox,
    QFileDialog,
    QGroupBox,
    QHBoxLayout,
    QLabel,
    QLineEdit,
    QListWidget,
    QListWidgetItem,
    QMainWindow,
    QMessageBox,
    QPlainTextEdit,
    QProgressBar,
    QPushButton,
    QVBoxLayout,
    QWidget,
)

APP_TITLE = "Snap2HTML 快照合并器"
ORG_NAME = "Snap2HTMLMerger"
APP_NAME = "Snap2HTMLMergerQt"
HTML_EXTENSIONS = {".html", ".htm"}
SETTINGS_FILES = "files"
SETTINGS_OUTPUT_DIR = "outputDir"
SETTINGS_OUTPUT_NAME = "outputName"
SETTINGS_ROOT_NAME = "rootName"
SETTINGS_TITLE = "pageTitle"
SETTINGS_ZH = "localizeZh"
SETTINGS_OPEN_AFTER = "openAfter"
SETTINGS_ALWAYS_ON_TOP = "alwaysOnTop"
SETTINGS_GEOMETRY = "geometry"


# ---------------------------------------------------------------------------
# 路径与后端调用
# ---------------------------------------------------------------------------

def bundle_dir() -> str:
    """打包运行时的资源目录，开发时为本文件所在目录。"""
    if getattr(sys, "frozen", False):
        return getattr(sys, "_MEIPASS", os.path.dirname(sys.executable))
    return os.path.dirname(os.path.abspath(__file__))


def app_icon() -> QIcon:
    """应用图标，打包后从资源目录读取。"""
    path = os.path.join(bundle_dir(), "assets", "app.ico")
    return QIcon(path) if os.path.exists(path) else QIcon()


def locate_backend() -> tuple[str | None, str | None]:
    """找到合并后端 exe 与模板文件。"""
    base = bundle_dir()
    candidates: list[tuple[str, str]] = []

    if getattr(sys, "frozen", False):
        # 目录版：优先使用 exe 旁的 backend，其次使用打包内嵌的 backend
        exe_dir = os.path.dirname(sys.executable)
        candidates.append(
            (
                os.path.join(exe_dir, "backend", "Snap2HTMLMerger.exe"),
                os.path.join(exe_dir, "backend", "template.html"),
            )
        )
        candidates.append(
            (
                os.path.join(base, "backend", "Snap2HTMLMerger.exe"),
                os.path.join(base, "backend", "template.html"),
            )
        )
    else:
        root = os.path.dirname(base)
        candidates.append(
            (
                os.path.join(root, "dist", "backend", "Snap2HTMLMerger.exe"),
                os.path.join(root, "dist", "backend", "template.html"),
            )
        )
        candidates.append(
            (
                os.path.join(
                    root,
                    "Snap2HTMLMerger-main",
                    "src",
                    "Snap2HTMLMerger",
                    "bin",
                    "Release",
                    "net9.0",
                    "Snap2HTMLMerger.exe",
                ),
                os.path.join(
                    root, "Snap2HTMLMerger-main", "src", "Snap2HTMLMerger", "template.html"
                ),
            )
        )

    for backend, template in candidates:
        if os.path.isfile(backend) and os.path.isfile(template):
            return backend, template
    return None, None


def run_merge(
    backend: str,
    template: str,
    files: list[str],
    output: str,
    root: str = "",
    title: str = "",
    zh: bool = False,
) -> tuple[int, str]:
    """同步调用后端，返回 (退出码, 输出日志)。"""
    command = [backend, "-o", output]
    if root:
        command += ["--root", root]
    if title:
        command += ["--title", title]
    if zh:
        command += ["--zh"]
    command += [template, *files]
    creation_flags = 0
    if os.name == "nt":
        creation_flags = getattr(subprocess, "CREATE_NO_WINDOW", 0)

    proc = subprocess.run(
        command,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        creationflags=creation_flags,
    )
    log = (proc.stdout or b"").decode("utf-8", "replace")
    log += (proc.stderr or b"").decode("utf-8", "replace")
    return proc.returncode, log.strip()


class MergeWorker(QThread):
    succeeded = Signal(str, str)
    failed = Signal(str, str)

    def __init__(
        self,
        backend: str,
        template: str,
        files: list[str],
        output: str,
        root: str = "",
        title: str = "",
        zh: bool = False,
    ) -> None:
        super().__init__()
        self._backend = backend
        self._template = template
        self._files = list(files)
        self._output = output
        self._root = root
        self._title = title
        self._zh = zh

    def run(self) -> None:  # noqa: D102
        try:
            code, log = run_merge(
                self._backend,
                self._template,
                self._files,
                self._output,
                self._root,
                self._title,
                self._zh,
            )
        except OSError as exc:
            self.failed.emit(f"无法启动合并程序：{exc}", "")
            return

        if code == 0 and os.path.isfile(self._output):
            self.succeeded.emit(self._output, log)
        else:
            self.failed.emit(f"合并失败（退出码 {code}）。", log)


# ---------------------------------------------------------------------------
# 界面
# ---------------------------------------------------------------------------

def paths_from_mime(mime) -> list[str]:
    """从拖放数据中取出本地 HTML 文件路径。"""
    if not mime.hasUrls():
        return []
    result: list[str] = []
    for url in mime.urls():
        if not url.isLocalFile():
            continue
        path = os.path.normpath(url.toLocalFile())
        if os.path.splitext(path)[1].lower() in HTML_EXTENSIONS:
            result.append(path)
    return result


class FileListWidget(QListWidget):
    """文件列表，同时作为拖放区域。"""

    filesDropped = Signal(list)
    clickedEmpty = Signal()

    def __init__(self) -> None:
        super().__init__()
        self.setAcceptDrops(True)
        self.setDragDropMode(QAbstractItemView.DropOnly)
        self.setDropIndicatorShown(False)
        self.setDefaultDropAction(Qt.CopyAction)
        self.setToolTip("可直接拖入 Snap2HTML 生成的 HTML 文件")

    def dragEnterEvent(self, event) -> None:  # noqa: N802
        if paths_from_mime(event.mimeData()):
            event.acceptProposedAction()
        else:
            event.ignore()

    def dragMoveEvent(self, event) -> None:  # noqa: N802
        if paths_from_mime(event.mimeData()):
            event.acceptProposedAction()
        else:
            event.ignore()

    def dropEvent(self, event) -> None:  # noqa: N802
        paths = paths_from_mime(event.mimeData())
        if not paths:
            event.ignore()
            return
        self.filesDropped.emit(paths)
        event.acceptProposedAction()

    def mouseReleaseEvent(self, event) -> None:  # noqa: N802
        super().mouseReleaseEvent(event)
        if self.count() == 0 and event.button() == Qt.LeftButton:
            self.clickedEmpty.emit()

    def paintEvent(self, event) -> None:  # noqa: N802
        super().paintEvent(event)
        if self.count():
            return
        painter = QPainter(self.viewport())
        painter.setPen(self.palette().color(QPalette.PlaceholderText))
        painter.drawText(
            self.viewport().rect().adjusted(24, 24, -24, -24),
            Qt.AlignCenter | Qt.TextWordWrap,
            "将 Snap2HTML 生成的 HTML 拖到这里\n或点击此处添加文件",
        )
        painter.end()


class MainWindow(QMainWindow):
    def __init__(self, initial_files: list[str] | None = None) -> None:
        super().__init__()
        self.settings = QSettings(ORG_NAME, APP_NAME)
        self.last_output: str | None = None
        self.worker: MergeWorker | None = None
        self._merge_started: float | None = None

        self.setWindowTitle(APP_TITLE)
        self.setWindowIcon(app_icon())
        self.resize(860, 700)
        self.setMinimumSize(660, 540)
        self.setAcceptDrops(True)

        self._build_ui()
        self._restore_state()

        if initial_files:
            self.add_files(initial_files, save=False)
        self._update_state()

    # -- 界面构建 ---------------------------------------------------------
    def _build_ui(self) -> None:
        central = QWidget(self)
        self.setCentralWidget(central)

        root = QVBoxLayout(central)
        root.setContentsMargins(14, 14, 14, 10)
        root.setSpacing(10)

        self.list_widget = FileListWidget()
        self.list_widget.setSelectionMode(QListWidget.ExtendedSelection)
        self.list_widget.itemSelectionChanged.connect(self._update_state)
        self.list_widget.filesDropped.connect(self._handle_dropped_files)
        self.list_widget.clickedEmpty.connect(self.choose_files)
        self.list_widget.installEventFilter(self)
        root.addWidget(self.list_widget, 1)

        buttons = QHBoxLayout()
        buttons.setSpacing(6)

        self.btn_add = QPushButton("添加文件…")
        self.btn_remove = QPushButton("移除选中")
        self.btn_clear = QPushButton("清空")
        self.btn_up = QPushButton("上移")
        self.btn_down = QPushButton("下移")

        self.btn_add.clicked.connect(self.choose_files)
        self.btn_remove.clicked.connect(self.remove_selected)
        self.btn_clear.clicked.connect(self.clear_files)
        self.btn_up.clicked.connect(lambda: self.move_selected(-1))
        self.btn_down.clicked.connect(lambda: self.move_selected(1))

        for button in (
            self.btn_add,
            self.btn_remove,
            self.btn_clear,
            self.btn_up,
            self.btn_down,
        ):
            button.setMinimumHeight(30)
            buttons.addWidget(button)
        buttons.addStretch(1)
        root.addLayout(buttons)

        output_row = QHBoxLayout()
        output_row.setSpacing(6)
        output_label = QLabel("输出目录：")
        self.output_edit = QLineEdit()
        self.output_edit.setPlaceholderText("留空则输出到第一个文件所在目录")
        self.output_edit.setClearButtonEnabled(True)
        self.btn_browse = QPushButton("选择…")
        self.btn_browse.clicked.connect(self.choose_output_dir)
        output_row.addWidget(output_label)
        output_row.addWidget(self.output_edit, 1)
        output_row.addWidget(self.btn_browse)
        root.addLayout(output_row)

        name_row = QHBoxLayout()
        name_row.setSpacing(6)
        name_label = QLabel("输出文件名：")
        self.name_edit = QLineEdit()
        self.name_edit.setPlaceholderText("留空则自动命名 merged_时间戳.html")
        self.name_edit.setClearButtonEnabled(True)
        self.name_edit.setToolTip("可自定义输出文件名，省略扩展名时自动补 .html")
        name_row.addWidget(name_label)
        name_row.addWidget(self.name_edit, 1)
        root.addLayout(name_row)

        root_row = QHBoxLayout()
        root_row.setSpacing(6)
        root_label = QLabel("根目录名称：")
        self.root_edit = QLineEdit()
        self.root_edit.setPlaceholderText("留空则使用 Z:/")
        self.root_edit.setClearButtonEnabled(True)
        self.root_edit.setToolTip("合并结果页面顶层节点显示的名称")
        root_row.addWidget(root_label)
        root_row.addWidget(self.root_edit, 1)
        root.addLayout(root_row)

        title_row = QHBoxLayout()
        title_row.setSpacing(6)
        title_label = QLabel("页面标题：")
        self.title_edit = QLineEdit()
        self.title_edit.setPlaceholderText("留空则使用 MergedSnaps")
        self.title_edit.setClearButtonEnabled(True)
        self.title_edit.setToolTip("合并结果页面的标题")
        title_row.addWidget(title_label)
        title_row.addWidget(self.title_edit, 1)
        root.addLayout(title_row)

        action_row = QHBoxLayout()
        action_row.setSpacing(8)
        self.open_after = QCheckBox("合并完成后打开结果")
        self.open_after.setChecked(True)
        self.always_on_top = QCheckBox("窗口置顶")
        self.always_on_top.setToolTip("窗口保持在其他窗口上方，方便从资源管理器拖放文件")
        self.always_on_top.toggled.connect(self._toggle_always_on_top)
        self.localize_zh = QCheckBox("汉化官方模板")
        self.localize_zh.setToolTip("把结果页面的官方模板界面文字替换为中文")
        self.btn_open = QPushButton("打开结果")
        self.btn_open.setEnabled(False)
        self.btn_open.clicked.connect(self.open_result)
        self.progress = QProgressBar()
        self.progress.setRange(0, 0)
        self.progress.setVisible(False)
        self.progress.setFixedWidth(120)
        self.btn_merge = QPushButton("开始合并")
        self.btn_merge.setMinimumHeight(34)
        self.btn_merge.setMinimumWidth(120)
        self.btn_merge.clicked.connect(self.start_merge)
        self.btn_merge.setDefault(True)

        action_row.addWidget(self.open_after)
        action_row.addWidget(self.always_on_top)
        action_row.addWidget(self.localize_zh)
        action_row.addWidget(self.btn_open)
        action_row.addWidget(self.progress)
        action_row.addStretch(1)
        action_row.addWidget(self.btn_merge)
        root.addLayout(action_row)

        log_group = QGroupBox("任务信息")
        log_layout = QVBoxLayout(log_group)
        log_layout.setContentsMargins(8, 6, 8, 8)
        self.log_view = QPlainTextEdit()
        self.log_view.setReadOnly(True)
        self.log_view.setMaximumBlockCount(3000)
        self.log_view.setFixedHeight(120)
        self.log_view.setPlaceholderText("合并过程、输出路径和错误信息会显示在这里，可选中复制")
        log_layout.addWidget(self.log_view)
        root.addWidget(log_group)

        self.status_label = QLabel("")
        self.status_label.setObjectName("statusLabel")
        root.addWidget(self.status_label)

        self.setStyleSheet(
            """
            QLabel#statusLabel {
                color: #5b6b7a;
            }
            """
        )

    # -- 文件列表 ---------------------------------------------------------
    def current_files(self) -> list[str]:
        files: list[str] = []
        for row in range(self.list_widget.count()):
            item = self.list_widget.item(row)
            path = item.data(Qt.UserRole)
            if path:
                files.append(path)
        return files

    @staticmethod
    def _key(path: str) -> str:
        return os.path.normcase(os.path.abspath(path))

    def add_files(self, paths: list[str], save: bool = True) -> int:
        existing = {self._key(path) for path in self.current_files()}
        added = 0

        for raw in paths:
            if not raw:
                continue
            path = os.path.abspath(raw)
            if not os.path.isfile(path):
                continue
            if os.path.splitext(path)[1].lower() not in HTML_EXTENSIONS:
                continue
            key = self._key(path)
            if key in existing:
                continue

            item = QListWidgetItem(os.path.basename(path))
            item.setData(Qt.UserRole, path)
            item.setToolTip(path)
            self.list_widget.addItem(item)
            existing.add(key)
            added += 1

        if added and save:
            self._save_files()
        self._update_state()
        return added

    def choose_files(self) -> None:
        paths, _ = QFileDialog.getOpenFileNames(
            self,
            "选择 Snap2HTML 生成的 HTML",
            os.path.dirname(self.current_files()[0]) if self.current_files() else "",
            "Snap2HTML 网页 (*.html *.htm);;所有文件 (*)",
        )
        if paths:
            self.add_files(paths)
            self.status_label.setText(f"已添加 {len(paths)} 个文件。")

    def remove_selected(self) -> None:
        rows = sorted({index.row() for index in self.list_widget.selectedIndexes()}, reverse=True)
        for row in rows:
            self.list_widget.takeItem(row)
        if rows:
            self._save_files()
            self._update_state()

    def eventFilter(self, watched, event) -> bool:  # noqa: N802
        if (
            watched is self.list_widget
            and event.type() == QEvent.KeyPress
            and event.key() == Qt.Key_Delete
            and self.worker is None
        ):
            self.remove_selected()
            return True
        return super().eventFilter(watched, event)

    def clear_files(self) -> None:
        if self.list_widget.count() == 0:
            return
        self.list_widget.clear()
        self._save_files()
        self._update_state()

    def move_selected(self, delta: int) -> None:
        rows = sorted(index.row() for index in self.list_widget.selectedIndexes())
        if not rows:
            return

        if delta < 0:
            if rows[0] == 0:
                return
            order = rows
        else:
            if rows[-1] == self.list_widget.count() - 1:
                return
            order = list(reversed(rows))

        for row in order:
            item = self.list_widget.takeItem(row)
            self.list_widget.insertItem(row + delta, item)
            item.setSelected(True)

        self._save_files()

    # -- 输出与合并 -------------------------------------------------------
    def choose_output_dir(self) -> None:
        start = self.output_edit.text().strip()
        if not start and self.current_files():
            start = os.path.dirname(self.current_files()[0])
        directory = QFileDialog.getExistingDirectory(self, "选择输出目录", start)
        if directory:
            self.output_edit.setText(directory)
            self.settings.setValue(SETTINGS_OUTPUT_DIR, directory)

    def start_merge(self) -> None:
        files = self.current_files()
        if not files:
            QMessageBox.information(self, APP_TITLE, "请先添加或拖入要合并的 HTML 文件。")
            self._log("未开始合并：文件列表为空。")
            return

        missing = [path for path in files if not os.path.isfile(path)]
        if missing:
            QMessageBox.warning(
                self,
                APP_TITLE,
                "以下文件已不存在，请先移除后再合并：\n" + "\n".join(missing[:10]),
            )
            self._log("未开始合并，以下文件不存在：")
            for path in missing:
                self._log(f"  缺失: {path}")
            return

        backend, template = locate_backend()
        if not backend or not template:
            QMessageBox.critical(
                self,
                APP_TITLE,
                "未找到合并组件（backend\\Snap2HTMLMerger.exe 与 template.html）。\n"
                "请确认程序目录完整，或重新解压发布包。",
            )
            self._log("未开始合并：未找到合并组件 backend\\Snap2HTMLMerger.exe 或 template.html。")
            return

        output_dir = self.output_edit.text().strip()
        if not output_dir:
            output_dir = os.path.dirname(files[0])
        try:
            os.makedirs(output_dir, exist_ok=True)
        except OSError as exc:
            QMessageBox.critical(self, APP_TITLE, f"无法创建输出目录：\n{exc}")
            self._log(f"未开始合并：无法创建输出目录 {output_dir}：{exc}")
            return

        name = self.name_edit.text().strip()
        if name:
            if any(ch in name for ch in '\\/:*?"<>|'):
                QMessageBox.warning(
                    self, APP_TITLE, '输出文件名不能包含下列字符：\\ / : * ? " < > |'
                )
                self._log("未开始合并：输出文件名包含非法字符。")
                return
            name = name.rstrip(" .")
            if not name:
                QMessageBox.warning(self, APP_TITLE, "输出文件名不能为空。")
                self._log("未开始合并：输出文件名为空。")
                return
            if not name.lower().endswith((".html", ".htm")):
                name += ".html"
            self.name_edit.setText(name)
            self.settings.setValue(SETTINGS_OUTPUT_NAME, name)
        else:
            stamp = datetime.datetime.now().strftime("%Y-%m-%d_%H-%M-%S")
            name = f"merged_{stamp}.html"
            self.settings.remove(SETTINGS_OUTPUT_NAME)

        output = os.path.join(output_dir, name)
        if os.path.exists(output):
            answer = QMessageBox.question(
                self,
                APP_TITLE,
                f"文件已存在，是否覆盖？\n{output}",
                QMessageBox.Yes | QMessageBox.No,
                QMessageBox.No,
            )
            if answer != QMessageBox.Yes:
                self._log(f"未开始合并：已取消覆盖 {output}")
                return

        self.settings.setValue(SETTINGS_OUTPUT_DIR, output_dir)
        self._set_busy(True)
        self.status_label.setText(f"正在合并 {len(files)} 个文件…")

        self._merge_started = time.monotonic()
        self._log(f"开始合并：{len(files)} 个文件")
        for path in files:
            self._log(f"  输入: {path}")
        self._log(f"  输出: {output}")
        self._log(f"  合并组件: {backend}")
        root_name = self.root_edit.text().strip()
        self._log(f"  根目录: {root_name or 'Z:/'}")
        title = self.title_edit.text().strip()
        self._log(f"  页面标题: {title or 'MergedSnaps'}")
        zh = self.localize_zh.isChecked()
        self._log(f"  汉化官方模板: {'是' if zh else '否'}")

        self.worker = MergeWorker(backend, template, files, output, root_name, title, zh)
        self.worker.succeeded.connect(self._on_merge_succeeded)
        self.worker.failed.connect(self._on_merge_failed)
        self.worker.finished.connect(self._on_worker_finished)
        self.worker.start()

    def _on_merge_succeeded(self, output: str, _log: str) -> None:
        self.last_output = output
        self.btn_open.setEnabled(True)
        self.status_label.setText(f"合并完成：{output}")

        elapsed = self._elapsed_text()
        try:
            size_text = human_size(os.path.getsize(output))
        except OSError:
            size_text = "未知大小"
        self._log(f"合并成功（{elapsed}），结果 {size_text}：{output}")

        if self.open_after.isChecked():
            QDesktopServices.openUrl(QUrl.fromLocalFile(output))

    def _on_merge_failed(self, message: str, log: str) -> None:
        self.status_label.setText("合并失败。")
        elapsed = self._elapsed_text()
        self._log(f"合并失败（{elapsed}）：{message}")
        self._log_backend_output(log)

        detail = log.strip() or message
        box = QMessageBox(self)
        box.setIcon(QMessageBox.Critical)
        box.setWindowTitle(APP_TITLE)
        box.setText("合并失败，详细信息见下方“显示详细信息”或窗口中的“任务信息”。")
        box.setDetailedText(detail[:8000])
        box.exec()

    def _log_backend_output(self, log: str) -> None:
        for line in (log or "").splitlines():
            line = line.rstrip()
            if line:
                self._log(f"  {line}")

    def _elapsed_text(self) -> str:
        if self._merge_started is None:
            return "用时未知"
        seconds = time.monotonic() - self._merge_started
        self._merge_started = None
        return f"用时 {seconds:.1f} 秒"

    def _log(self, text: str) -> None:
        stamp = datetime.datetime.now().strftime("%H:%M:%S")
        self.log_view.appendPlainText(f"[{stamp}] {text}")

    def _toggle_always_on_top(self, checked: bool) -> None:
        # setWindowFlag 会隐藏窗口，因此必须先记录原来的可见状态，再决定是否重新显示
        was_visible = self.isVisible()
        was_maximized = self.isMaximized()
        self.setWindowFlag(Qt.WindowStaysOnTopHint, checked)
        self.settings.setValue(SETTINGS_ALWAYS_ON_TOP, checked)

        if was_visible:
            if was_maximized:
                self.showMaximized()
            else:
                self.show()
            self.raise_()

    def _on_worker_finished(self) -> None:
        self._set_busy(False)
        if self.worker is not None:
            self.worker.deleteLater()
            self.worker = None
        self._update_state()

    def open_result(self) -> None:
        if self.last_output and os.path.isfile(self.last_output):
            QDesktopServices.openUrl(QUrl.fromLocalFile(self.last_output))
        else:
            self.btn_open.setEnabled(False)

    def _set_busy(self, busy: bool) -> None:
        self.progress.setVisible(busy)
        self.btn_merge.setEnabled(not busy and self.list_widget.count() > 0)
        for button in (
            self.btn_add,
            self.btn_remove,
            self.btn_clear,
            self.btn_up,
            self.btn_down,
            self.btn_browse,
        ):
            button.setEnabled(not busy)

    def _update_state(self) -> None:
        count = self.list_widget.count()
        total_size = 0
        for path in self.current_files():
            try:
                total_size += os.path.getsize(path)
            except OSError:
                pass

        if count:
            self.status_label.setText(f"共 {count} 个文件，合计 {human_size(total_size)}。")
        else:
            self.status_label.setText("尚未添加文件。")

        running = self.worker is not None
        self.btn_merge.setEnabled(count > 0 and not running)
        has_selection = bool(self.list_widget.selectedIndexes())
        self.btn_remove.setEnabled(has_selection and not running)
        self.btn_clear.setEnabled(count > 0 and not running)
        self.btn_up.setEnabled(has_selection and not running)
        self.btn_down.setEnabled(has_selection and not running)

    # -- 持久化 -----------------------------------------------------------
    def _save_files(self) -> None:
        self.settings.setValue(SETTINGS_FILES, self.current_files())
        self.settings.sync()

    def _restore_state(self) -> None:
        geometry = self.settings.value(SETTINGS_GEOMETRY)
        if geometry:
            self.restoreGeometry(geometry)

        self.output_edit.setText(str(self.settings.value(SETTINGS_OUTPUT_DIR, "") or ""))
        self.name_edit.setText(str(self.settings.value(SETTINGS_OUTPUT_NAME, "") or ""))
        self.root_edit.setText(str(self.settings.value(SETTINGS_ROOT_NAME, "") or ""))
        self.title_edit.setText(str(self.settings.value(SETTINGS_TITLE, "") or ""))
        self.open_after.setChecked(
            self.settings.value(SETTINGS_OPEN_AFTER, True, type=bool)
        )
        self.localize_zh.setChecked(
            self.settings.value(SETTINGS_ZH, False, type=bool)
        )

        always_on_top = self.settings.value(SETTINGS_ALWAYS_ON_TOP, False, type=bool)
        self.always_on_top.blockSignals(True)
        self.always_on_top.setChecked(always_on_top)
        self.always_on_top.blockSignals(False)
        self.setWindowFlag(Qt.WindowStaysOnTopHint, always_on_top)

        saved_files = self.settings.value(SETTINGS_FILES, [], type=list) or []
        existing = [path for path in saved_files if isinstance(path, str) and os.path.isfile(path)]
        if existing:
            self.add_files(existing, save=False)
            if len(existing) < len(saved_files):
                self._save_files()

    def closeEvent(self, event) -> None:  # noqa: N802
        self.settings.setValue(SETTINGS_FILES, self.current_files())
        self.settings.setValue(SETTINGS_OUTPUT_DIR, self.output_edit.text().strip())
        name = self.name_edit.text().strip()
        if name:
            self.settings.setValue(SETTINGS_OUTPUT_NAME, name)
        else:
            self.settings.remove(SETTINGS_OUTPUT_NAME)
        root_name = self.root_edit.text().strip()
        if root_name:
            self.settings.setValue(SETTINGS_ROOT_NAME, root_name)
        else:
            self.settings.remove(SETTINGS_ROOT_NAME)
        title = self.title_edit.text().strip()
        if title:
            self.settings.setValue(SETTINGS_TITLE, title)
        else:
            self.settings.remove(SETTINGS_TITLE)
        self.settings.setValue(SETTINGS_OPEN_AFTER, self.open_after.isChecked())
        self.settings.setValue(SETTINGS_ZH, self.localize_zh.isChecked())
        self.settings.setValue(SETTINGS_ALWAYS_ON_TOP, self.always_on_top.isChecked())
        self.settings.setValue(SETTINGS_GEOMETRY, self.saveGeometry())
        self.settings.sync()
        super().closeEvent(event)

    # -- 拖放 -------------------------------------------------------------
    def _handle_dropped_files(self, paths: list[str]) -> None:
        added = self.add_files(paths)
        if added:
            self.status_label.setText(f"已添加 {added} 个文件。")
        else:
            self.status_label.setText("拖入的文件已在列表中，或不是 .html/.htm 文件。")

    def dragEnterEvent(self, event: QDragEnterEvent) -> None:  # noqa: N802
        if paths_from_mime(event.mimeData()):
            event.acceptProposedAction()
        else:
            event.ignore()

    def dragMoveEvent(self, event) -> None:  # noqa: N802
        if paths_from_mime(event.mimeData()):
            event.acceptProposedAction()
        else:
            event.ignore()

    def dropEvent(self, event: QDropEvent) -> None:  # noqa: N802
        paths = paths_from_mime(event.mimeData())
        if not paths:
            event.ignore()
            return

        self._handle_dropped_files(paths)
        event.acceptProposedAction()


def human_size(size: int) -> str:
    value = float(size)
    for unit in ("B", "KB", "MB", "GB", "TB"):
        if value < 1024 or unit == "TB":
            if unit == "B":
                return f"{int(value)} B"
            return f"{value:.1f} {unit}"
        value /= 1024
    return f"{size} B"


# ---------------------------------------------------------------------------
# 无界面自检：Snap2HTMLMergerQt.exe --selftest a.html b.html
# ---------------------------------------------------------------------------

def run_selftest(files: list[str]) -> int:
    backend, template = locate_backend()
    if not backend or not template:
        print("SELFTEST FAILED: backend not found")
        return 2

    valid = [path for path in files if os.path.isfile(path)]
    if not valid:
        print("SELFTEST FAILED: no input html")
        return 2

    output = os.path.join(tempfile.gettempdir(), "Snap2HTMLMergerQt_selftest.html")
    if os.path.exists(output):
        os.remove(output)

    code, log = run_merge(backend, template, valid, output)
    if code != 0:
        print(log)
        print("SELFTEST FAILED")
        return 1

    if not os.path.isfile(output) or os.path.getsize(output) == 0:
        print("SELFTEST FAILED: output missing")
        return 1

    print(f"SELFTEST OK output={output} size={os.path.getsize(output)}")
    return 0


def main() -> int:
    args = sys.argv[1:]
    if args and args[0] == "--selftest":
        return run_selftest(args[1:])

    initial = [arg for arg in args if os.path.isfile(arg)]

    app = QApplication(sys.argv)
    font = app.font()
    if font.pointSizeF() > 0:
        font.setPointSizeF(font.pointSizeF() + 1)
    else:
        font.setPixelSize(max(font.pixelSize(), 12) + 1)
    app.setFont(font)
    app.setApplicationName(APP_NAME)
    app.setOrganizationName(ORG_NAME)
    app.setApplicationDisplayName(APP_TITLE)
    app.setWindowIcon(app_icon())

    window = MainWindow(initial_files=initial)
    window.show()
    return app.exec()


if __name__ == "__main__":
    sys.exit(main())
