@echo off
setlocal
cd /d "%~dp0"
py -3 Tools\dotnet11.py build Tools\LubanEditor -c Release --nologo
if errorlevel 1 (
  pause
  exit /b 1
)
py -3 Tools\dotnet11.py --launch dotnet "%CD%\Tools\LubanEditor\bin\Release\net11.0-windows\DDove.LubanEditor.dll" %*
