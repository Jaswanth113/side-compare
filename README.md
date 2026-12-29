<div align="center">

<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/banner-dark.png">
    <img alt="Side-Compare" src="docs/images/banner-light.png" width="420">
  </picture>
</h1>

### See what changed. Copy what you need.

**Side-Compare is a free, open-source app to compare and merge files and folders on Windows, Mac and Linux.**<br>
It is a visual diff and merge tool for text, code, folders, CSV and Excel tables, pictures, binary files and more.

<a href="../../stargazers"><img alt="Star on GitHub" src="https://img.shields.io/badge/Star-on%20GitHub-f59e0b?style=flat&logo=github&labelColor=24292f"></a>
<a href="../../releases/latest"><img alt="Download the latest release" src="https://img.shields.io/badge/Download-latest%20release-0ea5e9?style=flat&logo=github&labelColor=24292f"></a>
<a href="#download"><img alt="Works on Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%C2%B7%2011-0078D4?style=flat&labelColor=24292f"></a>
<a href="#download"><img alt="Works on macOS 14 or later, as a preview" src="https://img.shields.io/badge/macOS-14%2B%20preview-8b5cf6?style=flat&labelColor=24292f"></a>
<a href="#download"><img alt="Works on Linux, 64-bit Intel, AMD and Arm" src="https://img.shields.io/badge/Linux-x64%20%C2%B7%20arm64-f97316?style=flat&labelColor=24292f"></a>
<a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/License-MIT-10b981?style=flat&labelColor=24292f"></a>

**[Download](../../releases/latest)** &nbsp;·&nbsp; **[Features](#features)** &nbsp;·&nbsp; **[Use it](#use-it)** &nbsp;·&nbsp; **[Git setup](#with-git)** &nbsp;·&nbsp; **[Report a bug](../../issues/new/choose)** &nbsp;·&nbsp; **[Contribute](CONTRIBUTING.md)**

<sub>Do you like Side-Compare? Give it a ⭐ <a href="../../stargazers"><b>star on GitHub</b></a> so that more people can find it.</sub>

<img src="docs/images/text-compare.png" width="900" alt="Two versions of a config file side by side. Changes are red on both sides, with a yellow arrow beside each one">

</div>

## Why Side-Compare

- **See exactly what changed.** Changed lines are red on both sides, and the characters that differ stand out inside each line.
- **Copy a change with one click.** Every change has an arrow on each side that copies it to the other file.
- **Twelve tools in one app.** Compare, merge, sync and edit. On Windows it is a single exe of about 360 KB with nothing to install.
- **Careful with your files.** Merges and syncs show their plan first, and deleted files go to the Recycle Bin or Trash.
- **Private.** It makes no network connections of its own and has no telemetry.
- **Fast.** In our tests, a file of 100,000 lines opened in under a second.

## Features

| Compare | Merge and sync | Edit and automate |
| --- | --- | --- |
| [Text](#compare-text) | [Merge text](#merge-text) | [Edit text](#more-tools) |
| [Folders](#compare-folders) | [Merge folders](#more-tools) | [Git diff and merge tool](#with-git) |
| [Tables](#more-tools): CSV, TSV and Excel | [Sync folders](#more-tools) | [Command line](#from-a-command-line) |
| [Pictures](#more-tools) | | HTML reports and patch files |
| [Hex](#more-tools), [Media](#more-tools), [Registry](#more-tools), [Versions](#more-tools) | | Dark and light themes |

### Compare text

Shows two files side by side and marks what changed inside each line. You can edit both sides, copy changes across, and find and replace. Rules decide what counts as a minor change, such as spacing, upper and lower case, blank lines, or anything that matches a regular expression. Save the result as an HTML report or a patch file.

<img src="docs/images/text-compare.png" alt="Text compare with changed, added and removed lines">

### Compare folders

Finds files that changed or are missing, by contents, by size, or by size and time. Copy, move, rename and delete from either side, filter by name, and open any pair of files to see the details.

<img src="docs/images/folder-compare.png" alt="Folder compare with changed files in red and files on one side in violet">

### Merge text

Merges two versions of a file, using the version they both came from if you have it. Changes that do not clash are merged for you. For each conflict, take the left, the right, the base or both, or type the result yourself.

<img src="docs/images/merge-text.png" alt="Merge text with left, base and right on top and the result below, showing one conflict">

### More tools

<table>
<tr>
<td width="50%" valign="top">

**Tables**<br>
Compares CSV, TSV and Excel files. Rows are matched by key columns, so a moved row is not a change. A numeric tolerance ignores tiny differences.

<img src="docs/images/tables.png" alt="Two price lists with the changed cells marked">

</td>
<td width="50%" valign="top">

**Pictures**<br>
Shows both pictures and a map of the pixels that differ. Set a tolerance, zoom, rotate or flip.

<img src="docs/images/pictures.png" alt="Two pictures of a lake and the difference between them">

</td>
</tr>
<tr>
<td width="50%" valign="top">

**Hex**<br>
Compares and edits any file byte by byte. Find text or bytes, go to an offset, and copy differences across.

<img src="docs/images/hex.png" alt="Two binary files with the changed bytes marked">

</td>
<td width="50%" valign="top">

**Registry**<br>
Compares <code>.reg</code> files and, on Windows, live registry keys. Copies values from one side to the other.

<img src="docs/images/registry.png" alt="Two registry files with changed and missing values">

</td>
</tr>
<tr>
<td width="50%" valign="top">

**Media**<br>
Compares the tags of music and video files, and tells you whether the sound or video itself is the same.

<img src="docs/images/media.png" alt="Two songs with different titles and the same sound">

</td>
<td width="50%" valign="top">

**Versions**<br>
Compares the version details and headers of exe and dll files.

<img src="docs/images/versions.png" alt="The 64-bit and 32-bit versions of cmd.exe">

</td>
</tr>
<tr>
<td width="50%" valign="top">

**Merge folders**<br>
Merges two folders, with a common base if you have one. Every action and conflict is listed before anything is written.

<img src="docs/images/merge-folders.png" alt="Left, base, right and output folders with an action for each file">

</td>
<td width="50%" valign="top">

**Sync folders**<br>
Updates one side, updates both, or mirrors one side to the other. Arrows show what will be copied, and nothing happens until you agree.

<img src="docs/images/sync-folders.png" alt="Two folders with arrows for the files that will be copied">

</td>
</tr>
<tr>
<td width="50%" valign="top">

**Edit text**<br>
A simple editor with syntax colours, find and replace, and control of encoding and line endings.

<img src="docs/images/edit-text.png" alt="A JavaScript file in the editor">

</td>
<td width="50%" valign="top">

**Light theme**<br>
Every tool works in dark and light. Switch under <b>Tools</b>.

<img src="docs/images/light-theme.png" alt="Text compare in the light theme">

</td>
</tr>
</table>

## Download

| Your computer | Download |
| --- | --- |
| **Windows** 10 or 11, any kind | [Side-Compare.exe](../../releases/latest/download/Side-Compare.exe) (recommended) |
| **Windows**, only 64-bit (x64) | [Side-Compare-windows-x64.exe](../../releases/latest/download/Side-Compare-windows-x64.exe) |
| **Windows** 10, only 32-bit (x86) | [Side-Compare-windows-x86.exe](../../releases/latest/download/Side-Compare-windows-x86.exe) |
| **Mac** with Apple silicon (M1 or later) | [Side-Compare-mac-apple-silicon.zip](../../releases/latest/download/Side-Compare-mac-apple-silicon.zip) (preview) |
| **Mac** with an Intel processor | [Side-Compare-mac-intel.zip](../../releases/latest/download/Side-Compare-mac-intel.zip) (preview) |
| **Ubuntu, Debian, Mint** on Intel or AMD | [side-compare-linux-amd64.deb](../../releases/latest/download/side-compare-linux-amd64.deb) |
| **Ubuntu, Debian** on Arm | [side-compare-linux-arm64.deb](../../releases/latest/download/side-compare-linux-arm64.deb) |
| **Other Linux** | [x64 tar.gz](../../releases/latest/download/side-compare-linux-x64.tar.gz) or [arm64 tar.gz](../../releases/latest/download/side-compare-linux-arm64.tar.gz) |

### Windows

Open `Side-Compare.exe`. There is nothing to install. The exe is not code-signed, so Windows SmartScreen may warn you the first time. Choose **More info**, then **Run anyway**. Some antivirus programs also guess that new, unsigned apps are unsafe. If you are not sure, [check your download](#check-your-download) or [build it yourself](#build-it).

### Mac

You need macOS 14 or later. To see which Mac you have, open the Apple menu and choose **About This Mac**.

1. Open the zip and move **Side-Compare** to your **Applications** folder.
2. Open it. macOS says that it cannot check the app, because the app is not registered with Apple. Close that message.
3. Open **System Settings > Privacy & Security**, scroll down, and choose **Open Anyway** next to Side-Compare. The button is there for about an hour after you try to open the app. You only do this once.

The Mac version is a preview. It passed its checks on other systems but has not been tried on a real Mac yet, so please [report](../../issues/new/choose) anything that looks wrong.

### Linux

On Ubuntu, Debian or Mint, install the `.deb` from the folder you downloaded it to, and then open Side-Compare from your apps:

```
sudo apt install ./side-compare-linux-amd64.deb
```

Elsewhere, unpack the `.tar.gz` and run `side-compare` inside it. You need a desktop with X11 or XWayland.

### Check your download

GitHub shows a SHA-256 fingerprint next to each file on the [release page](../../releases/latest). If the fingerprint of your copy is the same, the file was not damaged or changed on the way. You can also [build it yourself](#build-it).

## Use it

1. Drop two files or folders on the window, or choose them under **From** and **To**.
2. Side-Compare chooses the type from the files. You can also pick a card to choose it yourself.
3. Use **Next** and **Previous** to step through the changes. Press F1 to see every keyboard shortcut.

<img src="docs/images/home.png" alt="Home screen with recent comparisons on the left, two path boxes, and a card for each type">

Past comparisons are listed on the left. Drag the edge of the list to make it wider, point at an entry to remove it, or choose **Clear** to empty the list. Right-click an entry to save it with a name.

### Reading the differences

The left side is what you compare **from**, and the right side is what you compare **to**.

| Colour | Meaning |
| --- | --- |
| Red | The line differs. The exact characters that changed are a stronger red |
| Blue | A minor difference, such as spacing |
| Hatched | The line is missing on this side |
| Violet | In a folder, a file or folder that is only on one side |

Each change has a yellow arrow next to the line numbers on both sides. Click the arrow on the left to copy the change to the right, or the arrow on the right to copy it to the left. The line under an arrow shows how far the change goes.

### From a command line

```
Side-Compare.exe left right
Side-Compare.exe left right base result
Side-Compare.exe /type=hex left right
```

On Linux the command is `side-compare`. On a Mac it is `/Applications/Side-Compare.app/Contents/MacOS/side-compare`.

### With Git

Choose **Tools > Copy Git setup commands** and paste them into a terminal. Then use `git difftool` and `git mergetool`.

## How it treats your files

- Deleted files go to the Recycle Bin on Windows and to the Trash on Mac and Linux.
- Sync folders shows its plan and asks before it changes anything. It never deletes files hidden by a filter, or files in folders it could not read.
- Folder scans do not follow links and do not download cloud-only files.
- Settings and recent paths are kept in `%APPDATA%\Side-Compare` on Windows, `~/Library/Application Support/Side-Compare` on a Mac and `~/.config/Side-Compare` on Linux. File contents are never stored there.
- Side-Compare makes no network connections of its own. There is no telemetry and no update check.

## Known limits

- Hex lines files up by position, so one inserted byte makes everything after it differ.
- Excel files are read-only, and only the first sheet is compared.
- Media tags can be compared but not edited.
- Files over 1 GB (200 MB on 32-bit Windows) and pictures over 150 megapixels cannot be opened.
- Archives, FTP and cloud storage accounts are not supported.
- Screen readers cannot read the window on Mac and Linux yet.
- The Mac and Linux downloads are 30 to 45 MB, because they bring the .NET runtime with them.

## Questions

**How do I compare two folders and see which files are different?**<br>
Drop both folders on the window. Files that differ are red, and files that are only on one side are violet. Open a pair to see the lines that changed.

**How do I compare two Excel or CSV files?**<br>
Drop both files on the window. Pick the key columns, and rows are matched by them even when they are in a different order.

**Can I use it as a Git diff and merge tool?**<br>
Yes. Choose **Tools > Copy Git setup commands**, paste them into a terminal, and run `git difftool` or `git mergetool`.

**Is it free, and does it send my files anywhere?**<br>
It is free and open source under the MIT license, also for work. Your files stay on your computer.

## Build it

**Windows.** The build uses the C# compiler that comes with Windows, so you do not need an SDK or any packages.

```
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Test
```

The exe is written to `dist\Side-Compare.exe`. Leave out `-Test` to skip the tests. Add `-Platform x64` or `-Platform x86` to make the 64-bit or 32-bit version.

**Mac and Linux.** Install the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Python 3.9 or later.

```
dotnet run --project desktop/tests -c Release
python3 desktop/package.py linux-x64
```

The first command runs the tests. The second writes the downloads to `dist`. The other targets are `linux-arm64`, `osx-arm64` and `osx-x64`.

See [CONTRIBUTING.md](CONTRIBUTING.md) for the source layout and how to send a change.

## License

[MIT](LICENSE). Side-Compare is an independent project, written from scratch, and is not affiliated with any other comparison tool. The page colours are based on GitHub's [Primer](https://github.com/primer/primitives) palette, which is also under the MIT license. The Mac and Linux versions include other open-source software, listed in [THIRD-PARTY-NOTICES.txt](desktop/THIRD-PARTY-NOTICES.txt).
