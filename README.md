# Code Merge Tool

A WPF desktop utility targeting **.NET 10** that merges a project's source files into text you can give to an AI chat. It scans a project folder, lets you pick and read files, leaves out extensions and folder names, and exports one file or size-limited numbered parts.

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

## Using it
1. Drop a project folder on the window, or press Ctrl+O. F5 scans it again and keeps your selection.
2. Pick files in the tree. Click a name to read the file, press Space to select or clear it, and press Ctrl+F to search.
3. Check the totals at the bottom, then press **Export** (Ctrl+E).

- Files that usually hold secrets, such as `.env` and private keys, start unselected. **Select all** skips them, so select them one by one if you need them.
- Binary files are listed but cannot be selected.
- Files written by an earlier export, and the `CodeMergeOutput` folder in the project root, are left out of the tree.
- The colours follow the Windows light or dark setting when the app starts. The moon button switches them until you close the app.

## Design
- WPF + CommunityToolkit.Mvvm
- Dependency injection via Microsoft.Extensions.DependencyInjection
- Directory scanning and export services are separated from UI state.
- Folder exclusions are configurable by semicolon-separated names and match case-insensitively at every directory depth. Defaults include `bin`, `obj`, `.git`, `.vs`, `.idea`, `node_modules`, and `TestResults`.
- A scan reads text files up to 16 MB to detect binary content and count characters exactly. Larger files are estimated from their size.
- Export reads files again using asynchronous buffered streams.
- Export cancellation is supported.
- Multi-part output is split at the configured UTF-16 character count. File boundaries are preserved unless a source file crosses a part boundary; large files are split automatically.
- Unreadable files are skipped and reported in the completion summary.

## Notes
The WPF TreeView uses recycling virtualization. For very large trees, WPF's built-in TreeView virtualization is constrained by expanded hierarchical containers; collapse large branches when navigating very large repositories.

Output files are overwritten when the same output names already exist. Choose a dedicated output folder to avoid overwriting unrelated files.
