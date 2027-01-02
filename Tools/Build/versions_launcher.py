"""Rebuild the small Windows launcher using the Visual Studio C++ x64 toolchain."""
import os
from pathlib import Path
import shutil
import subprocess

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]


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
    out = ROOT / "Output" / "OpenVersions"
    out.mkdir(parents=True, exist_ok=True)
    target = ROOT / "Launchers" / "OpenVersions.exe"
    target.parent.mkdir(exist_ok=True)

    def run(name, *args):
        exe = shutil.which(name, path=toolchain["PATH"])
        if not exe:
            raise SystemExit(f"Missing {name} in Visual Studio developer environment")
        subprocess.run([exe, *args], env=toolchain, cwd=HERE, check=True)

    resource = out / "OpenVersions.res"
    run("rc.exe", "/nologo", "/fo", resource, "OpenVersions.rc")
    run("cl.exe", "/nologo", "/std:c++17", "/utf-8", "/W4", "/O1", "/MT", "/EHsc", "/Brepro",
        "/Fo" + str(out / "OpenVersions.obj"), "OpenVersions.cpp", resource, "user32.lib",
        "/link", "/SUBSYSTEM:WINDOWS", "/Brepro", "/OUT:" + str(target))
    print(target)


if __name__ == "__main__":
    build()
