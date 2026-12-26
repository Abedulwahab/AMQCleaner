# AMQ Cleaner

**A Windows storage monitor and developer cache cleanup tool built with C# and WPF.**

AMQ Cleaner helps users identify unnecessary cache data, review estimated cleanup sizes, and selectively clean supported user cache locations. It was developed as a practical desktop application that combines Windows file-system operations, object-oriented programming, WPF data binding, and asynchronous processing.

**Version:** 1.0

## Screenshots

### Application dashboard

![AMQ Cleaner dashboard](Screenshots/AMQCleaner_Dashboard.webp)

### Scan results

![AMQ Cleaner scan results](Screenshots/AMQCleaner_ScanResults.webp)

### Cleanup confirmation

![AMQ Cleaner cleanup confirmation](Screenshots/AMQCleaner_CleanupConfirmation.webp)

## Features

- Discover available drives and display total, used, and available storage.
- Scan predefined temporary-file and developer-cache locations.
- Display both total logical size and estimated cleanup candidate size.
- Select individual eligible categories or select all eligible categories.
- Review selected locations and confirm before performing a cleanup.
- Run scanning and cleanup operations asynchronously to keep the interface responsive.
- Report completed, skipped, and failed cleanup operations.
- Maintain a local cleanup history and provide an isolated Temp rules self-test.
- Dark-themed WPF desktop interface.

## Supported cleanup categories

| Category | Cleanup scope |
| --- | --- |
| Old temporary files | Direct .tmp files in the user's local Temp directory, created and last modified at least 7 days ago |
| NVIDIA shader cache | Eligible files directly inside NVIDIA DXCache |
| npm package cache | Official npm cache cleaning command |
| pip package cache | Official pip cache purge command |
| VS Code extension installers | Cached VSIX installation packages, not installed extensions |
| VS Code cached data | Files in the CachedData directory |
| Dart analysis cache | Files in the Dart analysis-driver cache |
| Dart package details cache | Cached Dart package metadata |

## Technology stack

- C#
- WPF (Windows Presentation Foundation)
- XAML
- .NET
- System.IO and System.Diagnostics
- LINQ, data binding, object-oriented programming, and async/await
- Visual Studio 2026 and Git

## Getting started

### 1. Requirements

- Windows (WPF is Windows-only).
- Visual Studio 2026 with the **.NET desktop development** workload, or a compatible version of Visual Studio.
- .NET SDK compatible with the target framework declared in `AMQCleaner/AMQCleaner.csproj`. The project was developed on a machine with the .NET 10 SDK.
- Git, if cloning from the command line.
- Node.js/npm and Python/pip available on PATH only if you intend to use their respective cleanup functions.

No database or external NuGet dependency is required by the cleanup code. A standard Windows user account is recommended; administrative elevation is not necessary for the intended user-cache locations.

### 2. Clone the repository

Open PowerShell and run:

```powershell
git clone https://github.com/Abedulwahab/AMQCleaner.git
cd AMQCleaner
```

Alternatively, use GitHub's **Code → Download ZIP** option and extract the project.

### 3. Run using Visual Studio

1. Open the file `AMQCleaner.slnx`.
2. Allow Visual Studio to restore and load the project.
3. Select **AMQCleaner** as the startup project if necessary.
4. Press **F5** to build and run with debugging, or **Ctrl + F5** to run without debugging.

### 4. Run using PowerShell

From the root of the cloned repository:

```powershell
dotnet restore AMQCleaner.slnx
dotnet build AMQCleaner.slnx -c Release
dotnet run --project AMQCleaner/AMQCleaner.csproj
```

If the build reports a missing SDK, install the version required by the project's target framework.

## How to use the application

1. Select a drive to view its storage information.
2. Click **Scan junk files** to scan the eight predefined user-cache categories.
3. Select the eligible categories you want to review. The selected disk is used for disk information only; the cache scan targets the known user-cache locations independently of that selection.
4. Click **Review selected** to inspect the selected locations and estimated sizes.
5. Close relevant applications and wait for active installations, package downloads, or updates to finish.
6. Click **Clean selected** and confirm the operation only if you accept permanent file removal.
7. Review the cleanup report and updated scan results.
8. Use **Cleanup history** to view the local record of cleanup operations.

## Testing

The **Test Temp rules** button runs an isolated self-test using generated files in a separate temporary test directory, rather than cleaning the user's real Temp directory.

| Test case | Expected result |
| --- | --- |
| Old .tmp file | Deleted |
| Recently created .tmp file | Retained |
| Old .txt file | Retained |
| Old .tmp file in a nested folder | Retained |

All four checks passed during development. A multi-category cleanup test also reported a **535.97 MiB reduction**, with five selected categories completed, no reported category failures, and 13 NVIDIA cache files skipped.

These results describe one test environment and are not a performance guarantee.

## Project structure

```text
AMQCleaner/
├── AMQCleaner.slnx
├── .gitignore
├── README.md
├── Screenshots/
│   ├── AMQCleaner_Dashboard.webp
│   ├── AMQCleaner_ScanResults.webp
│   └── AMQCleaner_CleanupConfirmation.webp
└── AMQCleaner/
    ├── AMQCleaner.csproj
    ├── App.xaml
    ├── App.xaml.cs
    ├── AssemblyInfo.cs
    ├── MainWindow.xaml
    ├── MainWindow.xaml.cs
    ├── CleanupEngine.cs
    └── ScanResult.cs
```

- **MainWindow.xaml:** application interface.
- **MainWindow.xaml.cs:** event handling, disk information, scan results, selection, and cleanup workflow.
- **CleanupEngine.cs:** scanning rules, cache cleanup, command execution, testing, and history.
- **ScanResult.cs:** data models and selection state used by the WPF interface.

## Safety and limitations

AMQ Cleaner is a targeted user-cache cleaner, not a general-purpose Windows repair or full-disk indexing tool. It does not intentionally remove installed applications, installed VS Code extensions, projects, databases, or Windows system directories.

The application uses predefined paths, explicit confirmation, restricted temporary-file rules, best-effort checks for active programs, and exclusions for protected or redirected files. It skips files when access or deletion fails. These checks reduce risk but cannot guarantee every file is unused or prevent all concurrent file changes.

**Cleanup is permanent.** Close relevant applications and complete updates before cleaning. Cached packages and shader data may need to be downloaded or rebuilt afterward. The reported sizes are logical file sizes or observed cache-folder reductions; actual physical free-space changes can differ. A zero candidate size does not necessarily mean a directory is empty.

Cleanup history is stored locally under the user's local application data directory.

## Author

**Abdalwahab Al-Qatawneh**

GitHub: [Abedulwahab](https://github.com/Abedulwahab)

## License

No license has been specified for this repository.
