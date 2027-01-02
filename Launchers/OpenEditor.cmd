@echo off
setlocal
cd /d "%~dp0.." || exit /b 1
py -3 Tools\desktop.py Versions --editor %*
if errorlevel 1 (
  pause
  exit /b 1
)
