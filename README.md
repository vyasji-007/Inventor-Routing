# Inventor Routing

Case 2.0 is a C# add-in for Autodesk Inventor 2026 on Windows. Select an annular end in an assembly, create a straight pipe spool, then keep adding spools or elbows at the free end.

Step 4 adds 22.5°, 30°, 45°, 60°, 90°, 135° and 180° presets and custom bends up to 180°. Set a short, long or custom centerline radius and adjust the roll. The orange curve shows the centerline and the arrow shows the next connection.

## Install Step 4

1. Download [the Step 4 ZIP](Release/Case2.0%20-%20Routing%20Step%204%20-%202026.zip) using **Download raw file** on GitHub.
2. Close Inventor. Extract the InventorRouting folder into `%APPDATA%\Autodesk\Inventor 2026\Addins`. Replace the previous Routing manifest if upgrading.
3. Open an assembly and select **Assemble → Routing → Route Start**.

[Using the command and editing the parts](Routing/README.md)

## Earlier releases

- [Step 3 — Continuous routing and 90° elbows](Release/Case2.0%20-%20Routing%20Step%203%20-%202026.zip)
- [Step 2 — Straight spool creation](Release/Case2.0%20-%20Routing%20Step%202%20-%202026.zip)
- [Step 1 — Circular edge recognition and direction preview](Release/Case2.0%20-%20Routing%202026.zip)

The working source is Step 4. The ZIPs preserve the original packaged builds. Install one version at a time.

## Build and test

Use Windows x64 with Inventor 2026 and the .NET 8 SDK. The test harness also requires the .NET Framework 4.8 targeting pack. From the repository root, run the following in PowerShell.

```powershell
dotnet build Routing/Routing.csproj -c Release
dotnet build Routing/Tests/Tests.csproj -c Release
```

The add-in output is in `Routing\bin\Release\net8.0-windows`. Inventor supplies its own interop assembly.

The integration tests require the separate reference model at `Inventor Samples\Hydraulic Rod Gland.ipt`. It is excluded from this repository and is only used by the test harness. The UI tests also require the installed Step 4 add-in.

```powershell
.\Routing\Tests\bin\Release\net48\Tests.exe
.\Routing\Tests\bin\Release\net48\Tests.exe --startup
.\Routing\Tests\bin\Release\net48\Tests.exe --ui
```
