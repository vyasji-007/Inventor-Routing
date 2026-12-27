# Routing 1.4

Routing is a C# add-in for Autodesk Inventor 2026 on Windows. Choose **Content Center** or **Custom/Fabricated** after confirming a circular connection. Switch sources at each free end.

Routing 1.4 creates a separate IAM for each run. Enter a name at **Start point** or leave it blank for **Route-001**, **Route-002** and so on. Choose **Custom component** for IPT or IAM valves and instruments. After finishing, double-click a routed part to edit it or use the **Edit Route Part**, **Change Size** and **Insert Inline** ribbon commands.

Routing loads Content Center when browsing or matching fittings on Finish. It reuses a per-project library index across routes and sessions. Use **Refresh libraries** after a library change. Finish the run to save placements after the initial IAM. Filter available families by library, category path, organization or standard, then search the size and material rows. Use standard members directly or supply custom parameters and save a new IPT. Verify both ports before placement, especially when Routing identifies them from geometry.

The Custom/Fabricated controls include Straight, adjustable elbows and reducers. They also work without a Content Center library.

## Finish parts

Choose **Finish** to check new fabricated elbows and reducers. Straights, existing library components and the retained section of a reroute are excluded. A custom component defaults to **Keep custom part**. For a custom fitting, choose its type on the port page to include it. This supports tees, flanges, bends, wyes and crosses supplied as components. Keep valves and instruments unclassified.

Use **Finish parts…** at the first component or a free end to narrow the search for this run.

- Choose a fitting type, then **Content Center**. Select **Use family** to search a standard family, or select a specific size using **Show sizes** and **Check ports**. Custom families require an explicit row and values.
- **Company IPTs…** accepts one or more trusted local parts, including files retrieved through Vault. Specific parts replace a family choice for that type and vice versa. Choose **Apply** to retain the list for this run.
- Without a selection, Routing searches matching English categories in the active project. When the starting part or a later Content Center member supplies a Standards Organization, automatic lookup checks only families of that organization, even after a Straight. A previous member of the same type takes priority if its ports fit. With no known organization, all standards in the relevant category remain eligible. Explicit selections override this filter. Use an explicit family or part for localized or company-specific category names. The automatic table filter looks for OD values in numeric data and limits generation to 12 candidate rows per size and type. If the search is too broad, select an approved family or a specific part. Content Center retrieval can create files in its configured cache.

Finish saves the route before trying replacements. It checks the outside diameters, positions, directions and number of circular ports. ID and wall thickness may differ. A match must preserve the route without resizing adjacent parts. A generated Straight may roll around its own axis while its origin and axial direction stay fixed. A missing, ambiguous or unsolved match leaves the fabricated fitting in place with a warning. Review the specification, material, end preparation and clearance before use. Original IPT files remain on disk. Save the main assembly separately.

**Cancel**, Esc and closing the routing panel discard the pending preview and keep placed components. Only **Finish** starts library replacement. Cancel during matching stops at the next safe point between operations. Already committed replacements remain. A running Inventor API call must return first.

## Edit fx

Open **fx** from the routing panel or press F2 in a dimension field. Select a numeric user parameter in the main assembly, edit the expression and choose **Apply to assembly**. Inventor evaluates the expression and updates dependents. The other numeric parameter types are available for insertion only. **Insert** adds the parameter name to the active field. Cancel discards unapplied edits. A confirmed assembly edit is independent of route cancellation.

## Install Routing 1.4

1. Download [the Routing 1.4 ZIP](Release/Routing%201.4.zip) using **Download raw file** on GitHub.
2. Close Inventor. Extract the InventorRouting folder into `%APPDATA%\Autodesk\Inventor 2026\Addins`. Use the matching year folder for another installation. Keep only one active Routing manifest per host. Follow your organization’s add-in trust policy.
3. Open an assembly and select **Assemble → Routing → Route Start**.

[Using the command and editing the parts](Routing/README.md)

## Editing and rerouting from the main assembly

- Double-click a routed Straight, elbow, reducer or Content Center part to edit it. If Inventor selects the whole route and cannot identify a single part, choose the part from the list.
- Enter arithmetic such as `(800+120)/2` in numeric fields. Use **fx** or **F2** in dimension fields to insert a main assembly parameter, for example `RunLength / 2`. Use **fx Parameter** for numeric custom member values. Include units where needed, for example `RunLength + 25 mm`. Routing applies the evaluated value when you place or edit a component. Later parameter changes do not update placed components automatically.
- Matching inlets appear first. Check the amber **OD MISMATCH** warning before using **Place anyway** or **Insert anyway**. A placement override does not resize either end or verify fabrication suitability.
- Save and update the assembly. Select the last part to keep and choose **Reroute From**. Review the downstream list and choose **Continue**. Selecting part 6 in a ten-part chain keeps 1–6. Placing the first replacement removes occurrences 7–10 from the same IAM. Finish before placement to cancel. The original component files remain on disk.
- Rerouting requires a single connected unbranched route with identifiable Routing components and a zero-gap outlet. It checks for shared occurrences and other open referencing assemblies. Verify that other closed assemblies do not reuse the IAM before modifying it.

## Earlier releases

- [Routing 1.3 working version](Release/Routing%201.3.zip) · [Source](https://github.com/vyasji-007/Inventor-Routing/tree/v1.3)
- [Routing 1.2](Release/Routing%201.2.zip)

- [Routing 1.1](Release/Routing%201.1.zip)
- [Routing 1.0](Release/Routing%201.0.zip)

- [Step 6.2 — Active project library discovery](Release/Case2.0%20-%20Routing%20Step%206.2%20-%202026.zip)

## Compatibility and security

Routing 1.4 uses the Inventor 2026 API and targets .NET 8 on Windows x64. [Autodesk expects .NET 8 add-ins to remain compatible with Inventor 2027](https://blog.autodesk.io/net-compatibility-for-autodesk-inventor-2027-add-ins-what-developers-need-to-know/). Automatic DIN elbow replacement and command release were tested in Inventor 2026. Inventor 2027 remains untested. Validate each target host, project and library before production use.

The package is unsigned. Verify the ZIP against the [SHA-256 checksum](Release/Routing%201.4.zip.sha256) published with this revision. Use trusted CAD files, templates and libraries. Existing files can contain rules or external references that Inventor processes. The add-in does not change Inventor security settings. Do not place untrusted DLLs in the add-in folder.

## Build and test

Use Windows x64 with Inventor 2026 and the .NET 8 SDK. The test harness also requires the .NET Framework 4.8 targeting pack. From the repository root, run the following in PowerShell.

```powershell
dotnet build Routing/Routing.csproj -c Release
dotnet build Routing/Tests/Tests.csproj -c Release
```

Set `-p:InventorYear=2027` or `-p:InventorBin=<path>` when building against another installed interop assembly. The add-in output is in `Routing\bin\Release\net8.0-windows`. Inventor supplies its own interop assembly.

Run `Routing/Tests/bin/Release/net48/Tests.exe --offline` and `dotnet run --project Routing/Tests/Panel/Panel.csproj -c Release` for geometry, input, cache, reroute and hidden panel tests without launching Inventor. The catalog tests use English stock Inventor 2026 libraries including DIN, ANSI, ISO, GOST and AFNOR. They generate or reuse standard members in Inventor’s configured Content Center cache. The remaining tests use the separate reference model at `Inventor Samples\Hydraulic Rod Gland.ipt`. UI tests require the installed Routing 1.4 add-in. Run tests from the repository root in an isolated Inventor session.

```powershell
.\Routing\Tests\bin\Release\net48\Tests.exe --catalog
.\Routing\Tests\bin\Release\net48\Tests.exe --custom
.\Routing\Tests\bin\Release\net48\Tests.exe --catalog-ui
.\Routing\Tests\bin\Release\net48\Tests.exe --finish-ui
.\Routing\Tests\bin\Release\net48\Tests.exe
.\Routing\Tests\bin\Release\net48\Tests.exe --startup
.\Routing\Tests\bin\Release\net48\Tests.exe --ui
.\Routing\Tests\bin\Release\net48\Tests.exe --reducers
```
