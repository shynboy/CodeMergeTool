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
1. Drop one or more project folders on the window, or press Ctrl+O. Dropping more folders, or Ctrl+Shift+O, adds them to the open project. F5 scans again and keeps your selection.
2. Pick files under **Import files**. Click a name to read the file, press Space to select or clear it, and press Ctrl+F to search. **File types** selects or clears every file with an extension.
3. Check the size and the rough token count at the bottom. Click a name under **Output files** to read that output before it is written. The tree then marks the files it contains, and a click in the text shows that file in the tree. Clicking a file in the tree highlights the output file it goes into; open that output next and it starts at the file.
4. Untick the output files you do not need. All are ticked at first, and again when the files in them change.
5. Press **Copy** (Ctrl+Shift+C) and paste into the chat, or **Export** (Ctrl+E) to write files. The arrow between the two lists also exports. When the output is split, each press of **Copy** takes the next ticked part.

- The preview colors code the way VS Code does, for source files and for the code inside output files. Copied and exported text stays plain. A long text appears piece by piece as you scroll.
- The bottom bar also counts every export and its tokens, for all projects together. The count is kept in `%AppData%\CodeMergeTool\export-totals.json`.
- Point at the tokens or output files total to outline the places that change it.
- Drag a handle beside the arrow to share the height between the two lists; double-click it for the usual 7 to 3. The size is kept for the next start.
- Output is plain text (.txt) or Markdown (.md), starts with the folder structure if you want it, and names files by their path inside the project. With several folders, paths start with the folder name.
- A folder inside another chosen folder is not added separately, so no file is merged twice.
- Files ignored by Git are left out unless you clear that box. Nested `.gitignore` files count, as do those above the folder in the same repository. `.git/info/exclude` and global ignore files are not read.
- Each project's settings and selection are remembered for the last eight projects, in `%AppData%\CodeMergeTool\settings.json`. File contents are never stored there.
- The tree shows estimated tokens for each file, and for each folder the total of its text files, selected or not.
- Token counts are estimated from the number of characters. Every AI model counts differently.

- Files that usually hold secrets, such as `.env` and private keys, start unselected. **Select all** skips them, so select them one by one if you need them.
- Binary files are listed but cannot be selected.
- Files written by an earlier export, and the `CodeMergeOutput` folder in the project root, are left out of the tree.
- The colours follow the Windows light or dark setting when the app starts. The moon button switches them and remembers your choice.

## Design
- WPF + CommunityToolkit.Mvvm
- Dependency injection via Microsoft.Extensions.DependencyInjection
- Directory scanning and export services are separated from UI state.
- Folder exclusions are configurable by semicolon-separated names and match case-insensitively at every directory depth. Defaults include `bin`, `obj`, `.git`, `.vs`, `.idea`, `node_modules`, and `TestResults`.
- A scan reads text files up to 16 MB to detect binary content and count characters exactly. Larger files are estimated from their size.
- Export reads files again using asynchronous buffered streams.
- Export cancellation is supported.
- Output split into a number of files gives each an even share of the characters. A file may run a tenth over or under its share so that a source file is not divided needlessly.
- Output with a size limit stays within the configured UTF-16 character count. A file moves whole to the next part when it does not fit, and is divided only when it is larger than a part.
- Unreadable files are skipped and reported in the completion summary.

## Notes
The WPF TreeView uses recycling virtualization. For very large trees, WPF's built-in TreeView virtualization is constrained by expanded hierarchical containers; collapse large branches when navigating very large repositories.

Output files are overwritten when the same output names already exist. Choose a dedicated output folder to avoid overwriting unrelated files.
