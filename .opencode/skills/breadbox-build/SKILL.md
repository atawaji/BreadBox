---
name: BreadBox Build
description: Build, test, and locate the BreadBox .NET solution and its native WPF executable (Bread.exe) on Windows. Use when asked to build BreadBox, run the full or targeted test suite, diagnose build warnings/errors, or prepare a fresh executable for desktop QA.
---

# BreadBox Build

Builds the BreadBox solution with the local .NET SDK and reports the exact results and the
Desktop executable path. It never installs dependencies, commits, pushes, or launches the app.

## Workflow

Run from the repository root (`KeyboardSplitterXbox-master`):

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-build/scripts/build-bread.ps1
```

Useful options:

```powershell
# Debug build
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-build/scripts/build-bread.ps1 -Configuration Debug

# Build Release, then run the full test suite with --no-build
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-build/scripts/build-bread.ps1 -RunTests
```

The script runs:

1. `dotnet build Bread.sln -c <Configuration> --nologo -v minimal`
2. optionally `dotnet test Bread.sln -c <Configuration> --no-build --nologo`
3. Locates the newest `Bread.exe` under `src/Bread.Desktop/bin/<Configuration>/**` (including
   `bin/x64/<Configuration>/**`).

Output fields: `BUILD_EXIT_CODE`, `TEST_EXIT_CODE` (if `-RunTests`), `EXE_PATH`, `EXE_LENGTH`,
`EXE_LAST_WRITE_UTC`, `EXE_SHA256`, `LOG` (full transcript under `C:\Temp\opencode\bread-qa`).
Exit code is non-zero if the build (or requested tests) fail.

## Manual equivalent

```powershell
dotnet build Bread.sln -c Release
dotnet test Bread.sln -c Release --no-build
```

Expected Desktop executable locations (newest wins; Release build shown):

- `src/Bread.Desktop/bin/Release/net10.0-windows10.0.26100.0/Bread.exe` (default `dotnet build`)
- `src/Bread.Desktop/bin/x64/Release/net10.0-windows10.0.26100.0/Bread.exe` (x64 solution build)

## Rules

- Report the real exit code and warning/error counts. A successful build is not a GUI pass.
- Do not install dependencies, change SDKs, commit, push or modify source as part of a build task.
- Keep at most 4 concurrent heavy build/test/profiling jobs across the company unless the
  Director explicitly monitors more.
- To launch the built app, take screenshots or drive the WPF UI, load the
  `breadbox-desktop-control` skill next. That skill backs up `%LocalAppData%\Bread` before launch
  and restores it afterwards.
- If `dotnet` is unavailable or the build fails, report the exact error output; never claim a
  different result. Mark GUI/hardware validation `not tested` unless it actually ran.
