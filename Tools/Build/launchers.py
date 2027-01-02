"""Rebuild the Windows launchers using the Visual Studio C++ x64 toolchain."""
import os
from pathlib import Path
import shutil
import subprocess
from string import Template
import sys

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(HERE.parent))
from desktop import TOOLS


def build():
    vswhere = Path(os.environ["ProgramFiles(x86)"]) / "Microsoft Visual Studio/Installer/vswhere.exe"
    install = subprocess.check_output([vswhere, "-latest", "-products", "*", "-requires",
                                       "Microsoft.VisualStudio.Component.VC.Tools.x86.x64",
                                       "-property", "installationPath", "-utf8"], encoding="utf-8").strip()
    if not install:
        raise SystemExit("Install Visual Studio with the C++ desktop workload")
    result = subprocess.check_output("cmd.exe /d /u /c call vcvars64.bat >nul && set",
                                     cwd=Path(install) / "VC/Auxiliary/Build", encoding="utf-16le")
    toolchain = {key.upper(): value for line in result.splitlines()
                 for key, sep, value in [line.partition("=")] if key and sep}
    out = ROOT / "Output" / "Launchers"
    out.mkdir(parents=True, exist_ok=True)
    (ROOT / "Launchers").mkdir(exist_ok=True)

    def run(name, *args):
        exe = shutil.which(name, path=toolchain["PATH"])
        if not exe:
            raise SystemExit(f"Missing {name} in Visual Studio developer environment")
        subprocess.run([exe, *args], env=toolchain, cwd=HERE, check=True)

    obj = out / "Launcher.obj"
    run("cl.exe", "/nologo", "/std:c++20", "/utf-8", "/W4", "/O1", "/MT", "/EHsc", "/Brepro",
        "/c", "/Fo" + str(obj), "Launcher.cpp")
    template = Template((HERE / "Launcher.rc.in").read_text(encoding="utf-8"))
    for tool, (description, icon) in TOOLS.items():
        name = "Open" + tool
        target = ROOT / "Launchers" / (name + ".exe")
        rc = out / (name + ".rc")
        resource = out / (name + ".res")
        rc.write_text(template.substitute(tool=tool, description=description, icon=icon), encoding="utf-8")
        run("rc.exe", "/nologo", "/c65001", "/fo", resource, rc)
        run("link.exe", "/nologo", "/SUBSYSTEM:WINDOWS", "/Brepro", "/OUT:" + str(target),
            obj, resource, "kernel32.lib", "user32.lib", "windowsapp.lib")
        print(target)


if __name__ == "__main__":
    build()
