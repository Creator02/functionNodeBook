# Repository Guidelines

## Project Status & Architecture
This Windows file manager uses C#/WPF, .NET Framework 4.8, and System.Data.SQLite. It supports virtual groups, previews, SQLite tags, and global screenshot shortcuts. Windows 7 SP1, 10, and 11 are target systems. Verify compatibility on each system before claiming support.

## Project Structure & Module Organization
Repository layout:

- `src/FileManagerTool/`: WPF views, view models, application services, and persistence.
- `tests/FileManagerTool.Tests/`: automated tests for grouping, file associations, and SQLite operations.
- `assets/`: icons and other bundled resources.
- `installer/`: installer scripts and uninstall behavior.
- `docs/`: architecture decisions and manual verification steps.

Keep filesystem operations, database access, and preview adapters separate from UI code. Preserve open editors and unsaved changes during navigation refreshes.

## Build, Test, and Development Commands
Use PowerShell with Visual Studio desktop build components installed:

- `msbuild FileManagerTool.sln /restore /p:Configuration=Debug`: restore dependencies and build.
- `msbuild FileManagerTool.sln /restore /p:Configuration=Release`: produce release binaries.
- `.\build.ps1 -Test -Installer`: locate MSBuild, build, run behavior checks, and generate the EXE installer under `artifacts/`.
- `.\tests\InstallerSmoke.ps1`: verify installation, upgrade, and uninstall using an isolated installation directory.

Use Visual Studio F5 for debugging.

## Coding Style & Naming Conventions
Use four-space indentation, PascalCase for types and public members, camelCase for parameters and locals, and `_camelCase` for private fields. Match XAML view names with view models, such as `MainWindow` and `MainWindowViewModel`. Keep UI operations responsive and parameterize SQL. No formatter or linter is configured yet.

## Testing Guidelines
Tests use a console behavior harness with no external test framework or coverage threshold. Name checks `Method_Scenario_ExpectedResult`. Use temporary directories and isolated databases. Cover external file moves, missing files, duplicate group names, and deletion boundaries. Run `tests/FileManagerTool.Tests/bin/Release/FileManagerTool.Tests.exe`. Manually verify previews, screenshot shortcuts, installation, and uninstallation on each supported Windows version.

## Data Safety & Configuration
Virtual groups reference original files without moving them. Store managed files under installation-directory `data/`, organized by group; ensure the installation location is writable. Store tags in SQLite. Removing a group must preserve source files. Uninstallation removes application state with notice that tags will be lost, while preserving user documents and saved screenshots, including those inside `data/`. Never commit user files or runtime databases.

## Commit & Pull Request Guidelines
Use imperative commit subjects, such as `Add virtual group persistence`. PRs should describe behavior changes, validation performed, compatibility effects, and data migration or uninstall implications. Link relevant issues and include screenshots for UI changes.
