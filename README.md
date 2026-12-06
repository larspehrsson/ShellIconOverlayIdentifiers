# ShellIconOverlayIdentifiers
ShellIconOverlayIdentifiers sort and prioritize your ShellIconOverlayIdentifiers

Windows has a strange 14-16 icon overlay limit. That is a problem when you are using multiple apps that all wants to be the dominant overlay provider. Windows only picks the 16 first entries from Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers so different programs have started adding a lot of spaces in front of the key name to ensure that they get picked first. 

* HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIcon‌OverlayIdentifiers
* HKEY_LOCAL_MACHINE\SOFTWARE\Wow6432Node\Microsoft\Windows\CurrentVersion\explor‌er\ShellIconOverlayIdentifiers

This tools gives an easy access to reorder the entries by drag and drop.

## Download

From the [latest release](../../releases/tag/latest):

- the **.msi** installs it in Program Files with a Start menu shortcut, or
- the **.zip** needs no install: unzip it anywhere and run `ShellIconOverlayIdentifierSorter.exe`.

It's a single self-contained exe (no .NET install needed) and checks for updates itself when it starts.

Besides sorting, it can delete selected overlays, *orphans* (entries whose DLL is missing or not registered, shown in red) and duplicates. Every delete saves a `.reg` backup in `%LOCALAPPDATA%\ShellIconOverlayIdentifierSorter\Backups` first; double-click it to restore.

## Building

Requires the .NET 10 SDK on Windows: `dotnet build`, or open the solution in Visual Studio 2022/2026. The installer is a WiX project in `installer/`; see the comment at the top of `installer/Installer.wixproj` for how to build it. Every push to master is built by GitHub Actions (`.github/workflows/build.yml`) and published to the latest release, which is what the app updates to. Local builds don't update themselves.

![](SellIconOverlayIdentifiers.png)

Resulting registry. Items are added with a number of spaces to make sure that they are sorted properly.
![](registry.png)

Icons are read from each overlay handler itself (the same way Explorer asks for them), so they always match the version of the program you have installed. A few handlers don't report an icon (TortoiseOverlays' unused slots, for example); for those the app falls back to the image files in the "Icons" folder, matched by registry key name. You can add your own there.

Some registry entries might be write protected, so they will be skipped. You can't rename a registry key, so the only way to do reorder them, is to create a new and copy the content to the new registry key and then deleting the old.

![](rearrange.gif)

Drag and drop code by Josh Smith
https://www.codeproject.com/Articles/17266/Drag-and-Drop-Items-in-a-WPF-ListView