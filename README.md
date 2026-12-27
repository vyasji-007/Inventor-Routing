# Routing 1.5.1

C# add-in for Autodesk Inventor 2026. Choose **Route Start** for a Straight, Reducer, Elbow, Tee or Flange. Reuse the active project's fitting library and update it manually from the ribbon. Undo recent placements before finishing.

[Installation ZIP](Release/Routing%201.5.1.zip) · [SHA-256](Release/Routing%201.5.1.zip.sha256) · [Instructions and limitations](Routing/README.md)

The library indexes Inventor family references. Size lists load on demand. The scanner skips Fasteners, Structural Shapes, Features, IDF, Other Parts, Shaft Parts and Sheet Metal, including nested categories. Custom Library placement after Finish is experimental. Company Vault access and Inventor 2027 need validation on the target PC.

## Earlier releases

- [Routing 1.5](Release/Routing%201.5.zip)

- [Routing 1.4](Release/Routing%201.4.zip)
- [Routing 1.3 working version](Release/Routing%201.3.zip) · [Source](https://github.com/vyasji-007/Inventor-Routing/tree/v1.3)
- [Routing 1.2](Release/Routing%201.2.zip)

- [Routing 1.1](Release/Routing%201.1.zip)
- [Routing 1.0](Release/Routing%201.0.zip)

- [Step 6.2 — Active project library discovery](Release/Case2.0%20-%20Routing%20Step%206.2%20-%202026.zip)

## Compatibility and security

Routing 1.5.1 uses the Inventor 2026 API and targets .NET 8 on Windows x64. [Autodesk expects .NET 8 add-ins to remain compatible with Inventor 2027](https://blog.autodesk.io/net-compatibility-for-autodesk-inventor-2027-add-ins-what-developers-need-to-know/). DIN elbow and reducer replacement, route reopening, and unmatched fitting review were tested in Inventor 2026. Inventor 2027 remains untested. Validate each target host, project and library before production use.

The package is unsigned. Verify the ZIP against the [SHA-256 checksum](Release/Routing%201.5.1.zip.sha256) published with this revision. Use trusted CAD files, templates and libraries. Existing files can contain rules or external references that Inventor processes. The add-in does not change Inventor security settings. Do not place untrusted DLLs in the add-in folder.

## Build and test

Use Windows x64 with Inventor 2026 and the .NET 8 SDK. The test harness also requires the .NET Framework 4.8 targeting pack. From the repository root, run the following in PowerShell.

```powershell
dotnet build Routing/Routing.csproj -c Release
dotnet build Routing/Tests/Tests.csproj -c Release
```

Set `-p:InventorYear=2027` or `-p:InventorBin=<path>` when building against another installed interop assembly. The add-in output is in `Routing\bin\Release\net8.0-windows`. Inventor supplies its own interop assembly.

Run `Routing/Tests/bin/Release/net48/Tests.exe --offline` and `dotnet run --project Routing/Tests/Panel/Panel.csproj -c Release` for geometry, input, cache, reroute and hidden panel tests without launching Inventor. The catalog tests use English stock Inventor 2026 libraries including DIN, ANSI, ISO, GOST and AFNOR. They generate or reuse standard members in Inventor’s configured Content Center cache. The remaining tests use the separate reference model at `Inventor Samples\Hydraulic Rod Gland.ipt`. UI tests require the installed Routing 1.5.1 add-in. Run tests from the repository root in an isolated Inventor session.

```powershell
.\Routing\Tests\bin\Release\net48\Tests.exe --catalog
.\Routing\Tests\bin\Release\net48\Tests.exe --custom
.\Routing\Tests\bin\Release\net48\Tests.exe --library
.\Routing\Tests\bin\Release\net48\Tests.exe --catalog-ui
.\Routing\Tests\bin\Release\net48\Tests.exe --finish-ui
.\Routing\Tests\bin\Release\net48\Tests.exe
.\Routing\Tests\bin\Release\net48\Tests.exe --startup
.\Routing\Tests\bin\Release\net48\Tests.exe --ui
.\Routing\Tests\bin\Release\net48\Tests.exe --reducers
```
