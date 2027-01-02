"""Build and start DDove WPF tools with the workspace SDK, independent of the shell's cwd."""
import argparse
import subprocess
import sys

import dotnet11

ROOT = dotnet11.ROOT
TOOLS = ("LubanEditor", "Versions")


def launch(name, args=()):
    if name not in TOOLS:
        raise ValueError("Unknown desktop tool")
    folder = ROOT / "Tools" / name
    env = dotnet11.install()
    subprocess.run([dotnet11.EXE, "build", folder, "-c", "Release", "--nologo"],
                   env=env, cwd=ROOT, check=True)
    exe = folder / "bin/studio/Release/net11.0-windows" / f"DDove.{name}.exe"
    subprocess.Popen([exe, *args], env=env, cwd=ROOT, close_fds=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tool", choices=TOOLS)
    parser.add_argument("args", nargs=argparse.REMAINDER)
    options = parser.parse_args()
    try:
        launch(options.tool, options.args)
    except (OSError, subprocess.CalledProcessError) as exc:
        sys.exit(str(exc))
