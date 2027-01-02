"""Compile the standalone bootstrap for the .NET Framework built into Windows."""
import os
from pathlib import Path
import subprocess
import sys

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(HERE.parent))
import dotnet11


def build():
    refs = Path(os.environ["ProgramFiles(x86)"]) / "Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.2"
    if not (refs / "PresentationFramework.dll").is_file():
        raise SystemExit("Install the .NET Framework 4.7.2 targeting pack")
    assemblies = ["mscorlib", "System", "System.Core", "System.Web.Extensions", "System.IO.Compression",
                  "System.IO.Compression.FileSystem", "System.Xaml", "WindowsBase", "PresentationFramework",
                  "PresentationCore", "System.Xml"]
    csc = dotnet11.HOME / "sdk" / dotnet11.VERSION / "Roslyn/bincore/csc.dll"
    out = ROOT / "Launchers/Setup.exe"
    subprocess.run([dotnet11.EXE, csc, "/nologo", "/nostdlib", "/noconfig", "/target:winexe",
                    "/platform:x64", "/optimize+", "/deterministic", "/utf8output", "/codepage:65001",
                    "/win32icon:../Desktop/Setup.ico", "/resource:Setup.xaml,Setup.xaml", "/out:" + str(out),
                    *["/reference:" + str(refs / (name + ".dll")) for name in assemblies],
                    "Bootstrap.cs", "App.cs"], check=True, cwd=HERE, env=dotnet11.install())
    print(out)


if __name__ == "__main__":
    build()
