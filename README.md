# Code Merge Tool

A WPF desktop utility targeting **.NET 10**. It scans a working directory, lets you select source files, excludes extensions and folder names, and exports a merged text stream as one file or size-limited numbered parts.

## Requirements
- Windows 10/11
- .NET 10 SDK
- Visual Studio 2026 or `dotnet` CLI with Windows Desktop workload

## Build and run
```powershell
dotnet restore CodeMergeTool.sln
dotnet build CodeMergeTool.sln -c Release
dotnet run --project src/CodeMergeTool/CodeMergeTool.csproj
```

## Design
- WPF + CommunityToolkit.Mvvm
- Dependency injection via Microsoft.Extensions.DependencyInjection
- Directory scanning and export services are separated from UI state.
- Folder exclusions are configurable by semicolon-separated names and match case-insensitively at every directory depth. Defaults include `bin`, `obj`, `.git`, `.vs`, `.idea`, `node_modules`, and `TestResults`.
- File content is read only during export using asynchronous buffered streams.
- Export cancellation is supported.
- Multi-part output is split at the configured UTF-16 character count. File boundaries are preserved unless a source file crosses a part boundary; large files are split automatically.
- Unreadable files are skipped and reported in the completion summary.

## Notes
The WPF TreeView uses recycling virtualization. For very large trees, WPF's built-in TreeView virtualization is constrained by expanded hierarchical containers; collapse large branches when navigating very large repositories.

Output files are overwritten when the same output names already exist. Choose a dedicated output folder to avoid overwriting unrelated files.
