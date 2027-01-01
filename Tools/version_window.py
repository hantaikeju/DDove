"""Local Windows launcher. All work runs in a separate Python process."""
import os
import queue
import subprocess
import threading
import tkinter as tk
from tkinter import filedialog, messagebox, ttk

import versions

INK = "#172d43"
BLUE = "#165cc6"
MUTED = "#546b81"
PAPER = "#ffffff"
BG = "#eef3f8"
FONT = "Microsoft YaHei UI"


class Window:
    def __init__(self, root):
        self.root = root
        root.title("DDove  ·  引擎与 .NET 版本")
        root.configure(bg=BG)
        root.option_add("*Font", (FONT, 10))
        root.protocol("WM_DELETE_WINDOW", self.close)
        self.running = False
        self.controls = []
        self.events = queue.Queue()
        error = ""
        try:
            prefs = versions.load()
        except (ValueError, OSError) as exc:
            prefs = versions.Selection()
            error = f"配置读取失败，已显示默认值。保存后才会覆盖旧配置。\n{exc}"
        self.dev = tk.StringVar(value=prefs.development)
        self.release = tk.StringVar(value=prefs.release)
        self.project = tk.StringVar(value="选择客户端的 project.godot")
        self.selected_path = None
        self.status = tk.StringVar(value="就绪")
        self.note = tk.StringVar()
        self.choices = []

        banner = tk.Frame(root, bg=INK, padx=24, pady=17)
        banner.pack(fill="x")
        self.label(banner, "DDove  /  版本管理", 16, PAPER, True).pack(side="left")
        self.label(banner, "Godot 4.8 .NET   ·   Windows x64   ·   已锁定", 10, "#c9e3ff").pack(side="right")

        body = tk.Frame(root, bg=BG, padx=20, pady=15)
        body.pack(fill="both", expand=True)
        head = tk.Frame(body, bg=BG)
        head.pack(fill="x", pady=(0, 10))
        self.label(head, "快速切换", 11, INK, True).pack(side="left")
        for label, dev, release in [("推荐  11 / 10", "11", "10"), ("统一  11", "11", "11"), ("回退  10", "10", "10")]:
            self.button(head, label, lambda d=dev, r=release: self.choose(d, r)).pack(side="left", padx=(8, 0))
        self.button(head, "保存为本机默认", self.save, True).pack(side="right")

        panel = tk.Frame(body, bg=PAPER, padx=16, pady=12)
        panel.pack(fill="x")
        for name, var, desc in [("开发", self.dev, "官方编辑器和 Debug 构建"),
                                ("发布", self.release, "LeanCLR 原生运行时与 Windows 样例")]:
            row = tk.Frame(panel, bg=PAPER)
            row.pack(fill="x", pady=4)
            self.label(row, name, 11, INK, True).pack(side="left", padx=(0, 16))
            for value in ("10", "11"):
                button = self.button(row, ".NET " + value, lambda v=var, n=value: self.select(v, n))
                button.configure(width=10)
                button.pack(side="left", padx=(0, 5))
                self.choices.append((button, var, value))
            self.label(row, desc, 10, MUTED).pack(side="left", padx=10)
        self.warning = tk.Label(panel, textvariable=self.note, anchor="w", justify="left", wraplength=655,
                                bg=BG, padx=10, pady=8, font=(FONT, 10))
        self.warning.pack(fill="x", pady=(9, 0))

        actions = tk.Frame(body, bg=PAPER, padx=16, pady=12)
        actions.pack(fill="x", pady=(12, 0))
        actions.columnconfigure(1, weight=1)
        self.label(actions, "开发项目", 10, INK, True).grid(row=0, column=0, padx=(0, 12))
        self.path = ttk.Entry(actions, textvariable=self.project, width=30, state="readonly")
        self.path.grid(row=0, column=1, sticky="ew", ipady=4)
        self.button(actions, "选择工程", self.browse).grid(row=0, column=2, padx=6, sticky="ew")
        self.button(actions, "构建并打开编辑器", lambda: self.start("editor"), True).grid(row=0, column=3, sticky="ew")
        self.label(actions, "切换前请保存场景并退出旧编辑器。此处只启动所选项目。", 9, MUTED).grid(
            row=1, column=1, columnspan=3, sticky="w", pady=(3, 12))
        self.label(actions, "框架样例", 10, INK, True).grid(row=2, column=0, padx=(0, 12))
        self.sample = ttk.Combobox(actions, values=list(versions.SAMPLES.values()), state="readonly")
        self.sample.current(0)
        self.sample.grid(row=2, column=1, sticky="ew", ipady=3)
        self.button(actions, "打开产物", self.open_output).grid(row=2, column=2, padx=6, sticky="ew")
        self.button(actions, "发布并运行样例", lambda: self.start("publish"), True).grid(row=2, column=3, sticky="ew")
        line = tk.Frame(actions, bg=PAPER)
        line.grid(row=3, column=1, columnspan=3, sticky="w", pady=(10, 0))
        self.button(line, "验证开发环境", lambda: self.start("verify")).pack(side="left")
        self.button(line, "验证 LeanCLR", lambda: self.start("runtime")).pack(side="left", padx=7)
        self.label(line, "验证仅使用框架样例", 9, MUTED).pack(side="left", padx=5)

        bar = tk.Frame(body, bg=BG)
        bar.pack(fill="x", pady=(12, 6))
        self.label(bar, "运行记录", 10, INK, True).pack(side="left")
        self.badge = tk.Label(bar, textvariable=self.status, bg=BG, fg=BLUE)
        self.badge.pack(side="right")
        self.log = tk.Text(body, width=82, height=8, font=("Consolas", 10), wrap="word", state="disabled",
                           bg="#102334", fg="#deecfa", relief="flat", padx=12, pady=9)
        self.log.pack(fill="both", expand=True)
        self.log.configure(inactiveselectbackground="#526c86")
        self.append(error or "开发和发布共用已锁定的 Godot 4.8。选择即时生效，保存后供下次启动和命令行使用。\n"
                    "首次使用可能下载并校验本地 SDK 或 Godot。构建日志保存在 Output/versions.log。")
        self.refresh()
        root.update_idletasks()
        root.minsize(root.winfo_reqwidth(), root.winfo_reqheight() - 70)

    def label(self, parent, text, size, color, bold=False):
        return tk.Label(parent, text=text, font=(FONT, size, "bold" if bold else "normal"),
                        bg=parent["bg"], fg=color, anchor="w")

    def button(self, parent, text, command, primary=False):
        button = tk.Button(parent, text=text, command=command, cursor="hand2", padx=12, pady=5,
                           relief="flat", bd=0, fg=PAPER if primary else INK,
                           bg=BLUE if primary else "#e1eaf4", activeforeground=PAPER, activebackground="#124c9d")
        self.controls.append(button)
        return button

    def selection(self):
        return versions.Selection(self.dev.get(), self.release.get())

    def choose(self, dev, release):
        self.dev.set(dev)
        self.release.set(release)
        self.refresh()

    def select(self, var, value):
        var.set(value)
        self.refresh()

    def refresh(self):
        prefs = self.selection()
        for button, var, value in self.choices:
            active = value == var.get()
            button.configure(bg=BLUE if active else BG, fg=PAPER if active else MUTED,
                             text=("✓  " if active else "    ") + ".NET " + value)
        self.warning.configure(bg="#fff1d8" if prefs.release == "11" else "#eaf3fe",
                               fg="#854300" if prefs.release == "11" else "#1a5288")
        self.note.set(prefs.notice)
        self.status.set(f"开发 .NET {prefs.development}    /    发布 .NET {prefs.release}")

    def save(self):
        try:
            prefs = self.selection()
            prefs.save()
            self.append(f"已保存本机配置   开发 .NET {prefs.development}   发布 .NET {prefs.release}")
        except OSError as exc:
            messagebox.showerror("保存失败", str(exc))

    def browse(self):
        path = filedialog.askopenfilename(title="选择 Godot 客户端", initialdir=versions.ROOT,
                                         filetypes=[("Godot 工程", "project.godot")])
        if path:
            self.selected_path = path
            self.project.set(path)
            self.path.xview_moveto(1)

    def open_output(self):
        output = self.selection().output
        if output.is_dir():
            os.startfile(output)
        else:
            self.append("当前版本尚无产物，请先发布样例。")

    def append(self, text):
        self.log.configure(state="normal")
        self.log.insert("end", text.rstrip() + "\n")
        self.log.delete("1.0", "end-600lines")
        self.log.see("end")
        self.log.configure(state="disabled")

    def start(self, action):
        if self.running:
            return
        if action == "editor" and not self.selected_path:
            self.browse()
            if not self.selected_path:
                return
        prefs = self.selection()
        cmd = [versions.PYTHON, "-u", versions.ROOT / "Tools/versions.py", action,
               "--development", prefs.development, "--release", prefs.release]
        if action == "editor":
            cmd.extend(["--project", self.selected_path])
        if action == "publish":
            cmd.extend(["--sample", list(versions.SAMPLES)[self.sample.current()]])
        self.running = True
        self.status.set("正在执行…")
        self.badge.configure(fg=BLUE)
        for widget in [*self.controls, self.sample]:
            widget.configure(state="disabled")
        threading.Thread(target=self.worker, args=(cmd,), daemon=True).start()
        self.root.after(100, self.poll)

    def worker(self, cmd):
        try:
            folder = versions.ROOT / "Output"
            folder.mkdir(exist_ok=True)
            env = dict(os.environ, PYTHONUTF8="1", PYTHONUNBUFFERED="1", DOTNET_CLI_UI_LANGUAGE="en-US")
            with (folder / "versions.log").open("w", encoding="utf-8") as log, subprocess.Popen(
                    cmd, cwd=versions.ROOT, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                    encoding="utf-8", errors="replace", creationflags=subprocess.CREATE_NO_WINDOW) as child:
                for line in child.stdout:
                    log.write(line)
                    self.events.put(line)
                code = child.wait()
        except OSError as exc:
            self.events.put(str(exc))
            code = 1
        self.events.put(code)

    def poll(self):
        lines = []
        while not self.events.empty():
            item = self.events.get_nowait()
            if isinstance(item, int):
                self.running = False
                self.status.set(f"失败 · 退出码 {item}" if item else "执行成功")
                self.badge.configure(fg="#b13d24" if item else "#087759")
                for button in self.controls:
                    button.configure(state="normal")
                self.sample.configure(state="readonly")
                break
            lines.append(item)
        if lines:
            self.append("".join(lines))
        if self.running:
            self.root.after(100, self.poll)

    def close(self):
        if self.running:
            messagebox.showinfo("正在执行", "请等待构建完成，以免中断正在写入的发布包。")
        else:
            self.root.destroy()


def show():
    root = tk.Tk()
    Window(root)
    root.mainloop()
