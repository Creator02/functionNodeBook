#!/usr/bin/env bash
set -euo pipefail

# Git Bash and WSL both delegate the Windows-only build to Windows PowerShell.
script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
build_script="$script_dir/../build.ps1"
if command -v cygpath >/dev/null 2>&1; then
    build_script="$(cygpath -w "$build_script")"
elif command -v wslpath >/dev/null 2>&1; then
    build_script="$(wslpath -w "$build_script")"
else
    printf '%s\n' 'Run this script in Git Bash or WSL on Windows.' >&2
    exit 1
fi

if ! command -v powershell.exe >/dev/null 2>&1; then
    printf '%s\n' 'Windows PowerShell (powershell.exe) was not found in PATH.' >&2
    exit 1
fi

# Avoid inheriting incompatible PowerShell 7 modules through CMD/Bash.
unset PSModulePath
exec powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "$build_script" -Configuration Release -Test -Installer "$@"
