# Inventor Routing

Case 2.0 is a C# add-in for Autodesk Inventor 2026 on Windows. Choose **Content Center** or **Custom/Fabricated** after confirming a circular connection. Switch sources at each free end.

Step 6 places actual standard members from the active project's fitting libraries. Browse elbows, reducers, tees and flanges. Search by family and filter member rows by size, designation or material. Choose a matching inlet and a continuation port, check the preview, and place the fitting.

The Custom/Fabricated controls retain Step 5 Straight, adjustable elbows and reducers. They also work without a Content Center library.

## Install Step 6.1

1. Download [the Step 6.1 ZIP](Release/Case2.0%20-%20Routing%20Step%206.1%20-%202026.zip) using **Download raw file** on GitHub.
2. Close Inventor. Extract the InventorRouting folder into `%APPDATA%\Autodesk\Inventor 2026\Addins`. Replace the previous Routing manifest if upgrading.
3. Open an assembly and select **Assemble → Routing → Route Start**.

[Using the command and editing the parts](Routing/README.md)

## Earlier releases

- [Step 6 — Content Center integration](Release/Case2.0%20-%20Routing%20Step%206%20-%202026.zip)
- [Step 5 — Concentric and eccentric reducers](Release/Case2.0%20-%20Routing%20Step%205%20-%202026.zip)
- [Step 4 — Adjustable elbow angles and radii](Release/Case2.0%20-%20Routing%20Step%204%20-%202026.zip)
- [Step 3 — Continuous routing and 90° elbows](Release/Case2.0%20-%20Routing%20Step%203%20-%202026.zip)

The working source is Step 6. The ZIPs preserve the original packaged builds. Install one version at a time.

## Build and test

Use Windows x64 with Inventor 2026 and the .NET 8 SDK. The test harness also requires the .NET Framework 4.8 targeting pack. From the repository root, run the following in PowerShell.

```powershell
dotnet build Routing/Routing.csproj -c Release
dotnet build Routing/Tests/Tests.csproj -c Release
```

The add-in output is in `Routing\bin\Release\net8.0-windows`. Inventor supplies its own interop assembly.

The two catalog tests use stock Inventor 2026 DIN, ANSI and ISO families. They generate or reuse standard members in Inventor’s configured Content Center cache. The remaining tests use the separate reference model at `Inventor Samples\Hydraulic Rod Gland.ipt`. UI tests require the installed Step 6 add-in. Run tests from the repository root in an isolated Inventor session.

```powershell
.\Routing\Tests\bin\Release\net48\Tests.exe --catalog
.\Routing\Tests\bin\Release\net48\Tests.exe --catalog-ui
.\Routing\Tests\bin\Release\net48\Tests.exe
.\Routing\Tests\bin\Release\net48\Tests.exe --startup
.\Routing\Tests\bin\Release\net48\Tests.exe --ui
.\Routing\Tests\bin\Release\net48\Tests.exe --reducers
```
