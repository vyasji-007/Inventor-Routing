# Routing 1.2

Routing is a C# add-in for Autodesk Inventor 2026 on Windows. Choose **Content Center** or **Custom/Fabricated** after confirming a circular connection. Switch sources at each free end.

Routing 1.2 creates a separate IAM for each run. Enter a name at **Start point** or leave it blank for **Route-001**, **Route-002** and so on. Choose **Custom component** for IPT or IAM valves and instruments. After finishing, double-click a routed part to edit it or use the **Edit Route Part**, **Change Size** and **Insert Inline** ribbon commands.

Routing loads Content Center only when you open the browser. It reuses a per-project library index across routes and sessions. Use **Refresh libraries** after a library change. Finish the run to save placements after the initial IAM. Filter available families by library, category path, organization or standard, then search the size and material rows. Use standard members directly or supply custom parameters and save a new IPT. Verify both ports before placement, especially when Routing identifies them from geometry.

The Custom/Fabricated controls include Straight, adjustable elbows and reducers. They also work without a Content Center library.

## Install Routing 1.2

1. Download [the Routing 1.2 ZIP](Release/Routing%201.2.zip) using **Download raw file** on GitHub.
2. Close Inventor. Extract the InventorRouting folder into `%APPDATA%\Autodesk\Inventor 2026\Addins`. Use the matching year folder for another installation. Keep only one active Routing manifest per host. Follow your organization’s add-in trust policy.
3. Open an assembly and select **Assemble → Routing → Route Start**.

[Using the command and editing the parts](Routing/README.md)

Routing 1.2 matches by outside diameter only for Content Center fittings, custom components and inline connections. The bore and wall thickness can differ across a joint.

## Earlier releases

- [Routing 1.1](Release/Routing%201.1.zip)
- [Routing 1.0](Release/Routing%201.0.zip)

- [Step 6.2 — Active project library discovery](Release/Case2.0%20-%20Routing%20Step%206.2%20-%202026.zip)

## Compatibility and security

Routing 1.2 uses the Inventor 2026 API and targets .NET 8 on Windows x64. It also compiles against .NET 10 using the same API reference. [Autodesk expects .NET 8 add-ins to remain compatible with Inventor 2027](https://blog.autodesk.io/net-compatibility-for-autodesk-inventor-2027-add-ins-what-developers-need-to-know/). No Inventor runtime tests were performed for 1.2. Validate each target host, project and library before production use.

The package is unsigned. Verify the ZIP against the [SHA-256 checksum](Release/Routing%201.2.zip.sha256) published with this revision. Use trusted CAD files, templates and libraries. Existing files can contain rules or external references that Inventor processes. The add-in does not change Inventor security settings. Do not place untrusted DLLs in the add-in folder.

## Build and test

Use Windows x64 with Inventor 2026 and the .NET 8 SDK. The test harness also requires the .NET Framework 4.8 targeting pack. From the repository root, run the following in PowerShell.

```powershell
dotnet build Routing/Routing.csproj -c Release
dotnet build Routing/Tests/Tests.csproj -c Release
```

Set `-p:InventorYear=2027` or `-p:InventorBin=<path>` when building against another installed interop assembly. The add-in output is in `Routing\bin\Release\net8.0-windows`. Inventor supplies its own interop assembly.

Run `Tests.exe --offline` to check route naming without launching Inventor. The catalog tests use English stock Inventor 2026 libraries including DIN, ANSI, ISO, GOST and AFNOR. They generate or reuse standard members in Inventor’s configured Content Center cache. The remaining tests use the separate reference model at `Inventor Samples\Hydraulic Rod Gland.ipt`. UI tests require the installed Routing 1.2 add-in. Run tests from the repository root in an isolated Inventor session.

```powershell
.\Routing\Tests\bin\Release\net48\Tests.exe --catalog
.\Routing\Tests\bin\Release\net48\Tests.exe --custom
.\Routing\Tests\bin\Release\net48\Tests.exe --catalog-ui
.\Routing\Tests\bin\Release\net48\Tests.exe
.\Routing\Tests\bin\Release\net48\Tests.exe --startup
.\Routing\Tests\bin\Release\net48\Tests.exe --ui
.\Routing\Tests\bin\Release\net48\Tests.exe --reducers
```
