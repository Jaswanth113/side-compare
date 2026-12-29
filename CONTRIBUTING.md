# Contributing

Bug reports, ideas and pull requests are welcome. For a large change, please open an issue first so we can agree on it before you spend time.

## Build and test

For the Windows version you need Windows 10 or 11 and nothing else.

```
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Test
```

The tests use temporary folders and their own settings. They put a few small files in your Recycle Bin, and briefly create one key under `HKEY_CURRENT_USER\Software`.

To run some of the tests, give part of a name after a build with `-Test`:

```
bin\Side-Compare.Tests.exe TestFolder
```

To save pictures of every view, set `SIDECOMPARE_SHOTS` to an existing folder before you run the tests.

The Mac and Linux version needs the .NET 10 SDK. It can also be built and tested on Windows:

```
dotnet run --project desktop/tests -c Release
```

To make the downloads, run `python desktop/package.py`. Its first lines explain the options.

## Source layout

| Folder | Contents |
| --- | --- |
| `src/Core` | Comparing, merging and file handling. No user interface code |
| `src/UI` | Main window, theme, icons and shared controls |
| `src/Views` | One view for each comparison type, and the home screen |
| `src/Windows` | The parts that only work on Windows |
| `desktop` | The Mac and Linux version. It compiles the files in `src`, except `src/Windows`, on top of its own small copy of the Windows Forms controls in `desktop/Compat`, which draws with Avalonia and Skia |
| `tests` | Core tests, and UI tests that drive every view off screen. Both versions run them |
| `docs/images` | Pictures for the README |

## Guidelines

- The code in `src` and `tests` must compile with the compiler in Windows, which supports **C# 5**. That rules out `$"text"`, `?.`, `nameof` and `out var`.
- Do not add dependencies. The Windows app stays a single small exe.
- Code that differs between systems goes in the `Os` class, which has one version in `src/Windows` and one in `desktop`.
- Warnings are errors.
- Add a test for each bug you fix and each behaviour you add.
- Anything that deletes or overwrites a user's file must ask first, and must send deleted files to the Recycle Bin or Trash.
- Take colours from `Theme`, and check both the dark and light themes. Red always means a difference, blue a minor one, and yellow arrows show which way a change is copied.
- Draw icons in code, in `Icons`. Do not copy artwork, text or code from other comparison tools.

## Releases

1. Update the version in `src/AssemblyInfo.cs`, `src/app.manifest` and `desktop/Side-Compare.csproj`, and add an entry to `CHANGELOG.md`.
2. Push a tag such as `v1.0.0`. GitHub Actions builds, tests and publishes the release.
