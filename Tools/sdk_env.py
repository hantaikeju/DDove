"""Build SDK environments without leaking case-insensitive Windows variables."""
import os

import tool_paths

RESET = {"DOTNET_HOST_PATH", "MSBUILDSDKSPATH", "DOTNET_ROLL_FORWARD", "DDOVEUSENET11",
         "DDOVELEANCLR", "DDOVELEANTARGET", "DOTNET_ROOT", "DOTNET_ROOT_X64"}


def isolated(root):
    env = {k: v for k, v in os.environ.items() if k.upper() not in RESET}
    env.update(tool_paths.environment(env))
    env.update(DOTNET_ROOT=str(root), DOTNET_ROOT_X64=str(root),
               PATH=str(root) + os.pathsep + env["PATH"], DOTNET_CLI_UI_LANGUAGE="en-US")
    return env


def activate(env):
    # Use only in a dedicated build process. Preserve unrelated empty Windows variables.
    for key in RESET:
        os.environ.pop(key, None)
    os.environ.update({k: v for k, v in env.items() if os.environ.get(k) != v})
