# Code Merge Tool

A Windows desktop app that merges the source files of a project into text for an AI prompt chat, so the AI can read and analyze your code. Pick the files, check the estimated tokens, preview the result, then copy it or export it as one or more `.txt` or `.md` files. Everything runs on your computer.

## Requirements
- Windows 10 or 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

## Build and run
```powershell
git clone https://github.com/shynboy/CodeMergeTool.git
cd CodeMergeTool
dotnet run -c Release --project src/CodeMergeTool
```

Run the tests with `dotnet test`.
