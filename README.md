# Plain Files

A small, fast file manager for Windows, made for people who find File Explorer confusing.

## Download

Get **PlainFiles-Setup.exe** from the [Releases](../../releases/latest) page and double-click it. No admin rights needed.
The app isn't code-signed, so Windows may say "Windows protected your PC". If you trust this download, choose **More info**, then **Run anyway**.
For 64-bit Windows 10 and 11.

## What it does

- **Easy places:** big buttons for Desktop, Downloads, Documents, Pictures, Videos and Music, plus your own pinned folders.
- **Smart categories:** recent files, photos, documents, installers and large files gathered in one click.
- **Plain English:** "Word Document", "Today at 2:15 PM", "120 GB free of 500 GB".
- **Safe actions:** delete goes to the Recycle Bin, nothing is overwritten, and Ctrl+Z undoes your changes.
- **Tidy Up:** sorts a messy folder into subfolders, after showing you exactly what will move.
- **Preview pane:** pictures, PDFs, text, music and video without opening another program.
- **Also:** instant search, drag and drop, Zip and Unzip, folder sizes, light and dark mode.

Written in C# and WPF on the .NET Framework 4.8 that ships with Windows.

## Build and install

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -Test
```

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1
```

Uninstall with `install.ps1 -Remove`. No SDK is needed to build.

The build also makes `dist\PlainFiles-Setup.exe`, a single installer to share (Windows 10/11, 64-bit).

## Layout

    src/Core   listing, type names, Shell file operations, undo, Tidy Up
    src/UI     window, sidebar, toolbar, preview, dialogs, theme
    lib        Microsoft WebView2 1.0.4443.33 from NuGet (see its LICENSE.txt), for PDF previews
    tests      file engine tests (real Recycle Bin round trip on throwaway files)

## Keys

Ctrl+C / X / V copy, cut, paste. Ctrl+Z undo. F2 rename. Delete sends to the Recycle Bin.
Backspace up a folder. Alt+Left / Right back, forward. Ctrl+F search. Ctrl+L type a path.
Ctrl+Shift+N new folder. F5 refresh. Alt+P preview pane.

## Behaviour and limits

- Nothing is ever overwritten: a clashing name gets " (2)".
- Shift+Delete also goes to the Recycle Bin. Windows asks first if an item is too big to be recycled.
- Undo covers changes made since the app was opened (last 50).
- Tidy Up moves only loose files, never folders, shortcuts or unknown types, and always shows a preview.
- Smart Categories cover Desktop, Downloads, Documents, Pictures, Videos and Music.
- "Search entire PC" reads the drives each time (no index), so it can take a while.
- PDF preview uses the Microsoft Edge WebView2 Runtime already on the PC.
- Drag onto a folder to move (same drive) or copy (another drive). Ctrl copies, Shift moves.
- Unzip handles .zip only, always into a new folder. Password-protected zips are not supported.
- File Explorer stays as it is; this runs alongside it.
