# CodeMergeTool

A .NET 10 WPF utility for scanning a source folder and exporting selected files into one or multiple text files.

## Source package

The complete source package, including the folder-exclusion feature, is available as `CodeMergeTool-updated.zip` in this repository. Download and extract it to get the solution, application project, and tests.

## Stack
- .NET 10
- WPF
- CommunityToolkit.Mvvm
- xUnit

Build and test with a .NET 10 SDK on Windows:

```powershell
dotnet build CodeMergeTool.sln
dotnet test CodeMergeTool.sln
```

Note: build and test have not been verified in the publishing environment.
