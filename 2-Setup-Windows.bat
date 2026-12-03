@echo off
chcp 65001 >nul
title Codex + Refuseless - Setup
cd /d "%~dp0"
if not exist "%~dp0files\setup.ps1" (
  echo [X] Extract the whole ZIP first ^(Right click - Extract All^), then run this file again.
  pause
  exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\setup.ps1"
if errorlevel 9009 pause
