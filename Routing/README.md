# Routing 1.5.1 for Autodesk Inventor

## Routing library

Choose **Assemble → Routing → Update Content Center** after installation or when the project library changes. The first fitting request also starts indexing if no index exists. Straight placement needs no library. A cancelled or failed update leaves the last complete index in place.

The scanner skips Fasteners, Structural Shapes, Features, IDF, Other Parts, Shaft Parts and Sheet Metal including all descendants. This also applies to manual updates.

The index stores active-project family identifiers, names and library names, plus standards for fitting categories. It lives under `%LOCALAPPDATA%\InventorRouting\Library-v1` per user, project configuration, language and Inventor version. Size lists are cached when a family is opened and invalidated when the index is refreshed. Inventor provides each thumbnail and resolves the selected member. Availability, permissions and project configuration still apply to Vault and local libraries. Refreshing the index does not edit saved assemblies or overwrite member files. Use Inventor's normal standard component refresh process for existing designs.

Choose **Straight**, **Reducer**, **Elbow**, **Tee** or **Flange**. For library fittings, choose **Standard**, **Family** and **Size**, then **Select**. Family names include their library. Confirm **Inlet**, **Continue from** and **Roll** before placing. Check the branch direction on tees. **Fabricated** opens the previous reducer or elbow editor.

**Undo** removes the most recent placement from this open run. Repeat to return to the initial connection. Undoing the first placement detaches the new IAM and resets the name. Existing IPT and IAM files remain on disk. Undo cannot cross Finish or the first replacement that trims a previous route.

### Hygienic fittings

**Hygienic standards** filters published family labels for EN 10357, DIN 11850, DIN 11852, DIN 11864, DIN 11866, DIN 32676, ISO 2037, ASME BPE and sanitary descriptions. It does not certify a part. Verify the series, material, surface finish, seal and end preparation against the project specification. See [Alfa Laval's fitting guide](https://assets.alfalaval.com/documents/p1d5118c5/alfa-laval-hygienic-fittings-din-en-10357-a-product-leaflets-en-gb.pdf), [GEA's connection series](https://www.gea.com/assets/250726/) and the [SPX FLOW valve manual](https://www.spxflow.com/assets/original/apv-valves-ap1-gb.pdf).

## Finish parts

Choose **Finish** to check new fabricated elbows and reducers. Straights, existing library components and the retained section of a reroute are excluded. Custom components are handled manually after Finish.

Use **Finish parts…** at a free end to narrow the search for this run.

- Choose a fitting type, then **Content Center**. Select **Use family** to search a standard family, or select a specific size using **Show sizes** and **Check ports**. Custom families require an explicit row and values.
- **Company IPTs…** accepts one or more trusted local parts, including files retrieved through Vault. Specific parts replace a family choice for that type and vice versa. Choose **Apply** to retain the list for this run.
- Without a selection, Routing searches matching English categories in the active project. When the starting part or a later Content Center member supplies a Standards Organization, automatic lookup checks only families of that organization, even after a Straight. A previous member of the same type takes priority if its ports fit. With no known organization, all standards in the relevant category remain eligible. Explicit selections override this filter. Use an explicit family or part for localized or company-specific category names. The automatic table filter looks for OD values in numeric data and limits generation to 12 candidate rows per size and type. If the search is too broad, select an approved family or a specific part. Content Center retrieval can create files in its configured cache.

Finish saves the route before trying replacements. It checks the outside diameters, positions, directions and number of circular ports. ID and wall thickness may differ. A match must preserve the route without resizing adjacent parts. A generated Straight may roll around its own axis while its origin and axial direction stay fixed. A missing, ambiguous or unsolved match leaves the fabricated fitting in place with a warning. Review the specification, material, end preparation and clearance before use. Original IPT files remain on disk. Save the main assembly separately.

**Cancel**, Esc and closing the routing panel discard the pending preview and keep placed components. Only **Finish** starts library replacement. Cancel during matching stops at the next safe point between operations. Already committed replacements remain. A running Inventor API call must return first.

## Edit fx

Open **fx** from the routing panel or press F2 in a dimension field. Select a numeric user parameter in the main assembly, edit the expression and choose **Apply to assembly**. Inventor evaluates the expression and updates dependents. The other numeric parameter types are available for insertion only. **Insert** adds the parameter name to the active field. Cancel discards unapplied edits. A confirmed assembly edit is independent of route cancellation.

Drag an edge or corner of the Routing panel or Content Center browser to resize it. Routing keeps your chosen width as you move between steps. Increase the browser height to show more families and member rows.

## Editing and rerouting from the main assembly

- Double-click a routed Straight, elbow, reducer or Content Center part to edit it. If Inventor selects the whole route and cannot identify a single part, choose the part from the list.
- Enter arithmetic such as `(800+120)/2` in numeric fields. Use **fx** or **F2** in dimension fields to insert a main assembly parameter, for example `RunLength / 2`. Use **fx Parameter** for numeric custom member values. Include units where needed, for example `RunLength + 25 mm`. Routing applies the evaluated value when you place or edit a component. Later parameter changes do not update placed components automatically.
- Matching inlets appear first. Check the amber **OD MISMATCH** warning before using **Place anyway** or **Insert anyway**. A placement override does not resize either end or verify fabrication suitability.
- Save and update the assembly. Select the last part to keep and choose **Reroute From**. Review the downstream list and choose **Continue**. Selecting part 6 in a ten-part chain keeps 1–6. Placing the first replacement removes occurrences 7–10 from the same IAM. Finish before placement to cancel. The original component files remain on disk.
- Rerouting requires a single connected unbranched route with identifiable Routing components and a zero-gap outlet. It checks for shared occurrences and other open referencing assemblies. Verify that other closed assemblies do not reuse the IAM before modifying it.

## Create a connected run

1. In a top-level assembly, choose **Assemble → Routing → Route Start**. Select either full circular rim of a flat annular face. You can also preselect one rim.
2. Enter a filename in **Route name** or leave the field blank for the next available name such as **Route-001.iam**. Check OD and ID in millimetres. The orange arrow starts at the common center. Use **Flip direction** if needed. A dot points toward you and a cross points away.
3. Choose **Confirm direction**. Press Enter for **Straight**, enter the length in millimetres and choose **Create Straight**. Alternatively, choose a fitting.
4. At each free end select the next component. The panel reads the actual outlet position, direction and diameters.
5. **Back** discards the current preview. **Finish** tries library replacement. Cancel, Esc or closing the panel keeps placed parts without replacement. Save the assembly to retain the connections.

The first placement creates a new route IAM beside the saved parent assembly. For an unsaved parent, choose a destination folder. The first child is grounded within the route. Its inlet attaches to the source in the parent. Further components belong to the same route until you finish. The first placement saves the route IAM. Subsequent edits stay in memory until Finish, Esc or closing the panel. Finish before leaving Inventor to avoid losing placements in a crash. Individual fabricated IPTs are still saved at creation. Save the parent assembly yourself to retain the route occurrence. Cancelling before any placement creates no route. A failed attachment can leave separate files on disk.

## Valves and instruments

- Choose **Custom Library → Choose folder** to remember a trusted folder of IPT and IAM files. Subfolders are included except hidden, system, linked and OldVersions folders. **Update Custom Library** refreshes this list. Indexing does not open the files.
- On a completed route, select the **Straight** immediately upstream of the joint. Choose **Insert Inline** and select a component with coaxial, opposed ports. Choose its orientation and apply. Downstream parts move by its face-to-face length. The command requires a single outgoing zero-gap insert connection. It does not cut the middle of a Straight or shorten adjacent parts.
- Reference files stay in their original locations. Keep those files and all assembly dependencies available in the active project.

## Edit a completed route

Double-click a generated Straight or reducer to edit its length, or an elbow to edit its radius and angle. **Edit Route Part** also accepts an individual component selection. Changes to a shared IPT affect all references to it. Review the result and save the edited documents.

Double-click a routed Content Center occurrence or choose **Change Size**. Search for a row in the original family. For a custom family, provide the parameters and choose a new file. The change applies to the selected occurrence in the route. Adjacent diameters stay unchanged. Check each mating connection and the member specification before saving.

These editors identify components by attributes written by Routing 1.5, Routing 1.4, Routing 1.3, Routing 1.2, Routing 1.1, Routing 1.0 and Step 6.3. Earlier flat assemblies are left as they are. To edit imported valves or instruments, use the original component document.

## Content Center

1. The four library buttons use the matching English category name. For company-specific or localized category names, use an explicit selection in **Finish parts** for fabricated fittings.
2. Inventor supplies thumbnails when available. The library picker lists all sizes in the chosen family, including sizes with a different OD.
3. The original full browser remains available under **Finish parts** for replacement overrides. It shares the same persistent index.
4. Standard members use Inventor’s configured cache without refreshing existing files. For custom families, check the family inputs in the units shown, then choose a new IPT file. Inventor generates the part before port inspection. The IPT remains on disk if placement is cancelled or no port matches. A custom member is a separate part. It does not retain the standard member link.
5. Confirm the **Inlet**, select **Continue from**, and set **Roll**. For a tee, choose the branch or through outlet. Orange rings show candidate ends and the arrow identifies the selected exit. Verify the specification, end treatment and mating faces before **Place fitting**.
6. Save the assembly to retain the member reference. Make sure the same referenced files are available on any other machine opening the assembly. The release ZIP contains no library data or member IPTs.

### Supported connections

OD comparisons use a tolerance of 0.0001 mm. ID and wall thickness can differ. A 42.4 mm OD valve with a 37.2 mm ID accepts the 42.4 mm end of a 42.4 × 21.3 mm reducer. Routing uses the measured outlet dimensions for the next part. Check bore transitions and end preparation separately. A member must have a single solid and at least two flat ends bounded by concentric full circles. Routing prefers ends with a matching work point and axis. When fewer than two are available it also lists candidates from the solid geometry, marked **geometry**. Check them carefully. Shoulders and recesses can have the same shape. Off-center bolt holes are excluded. Adjacent parts are joined by a zero-offset insert and the roll is held by an angle constraint.

Use this workflow for face-to-face connections. Matching diameters alone cannot establish a compatible standard, pressure rating, thread, seal, flange bolt pattern or engagement depth. Socket insertion, threaded engagement, gasket allowance, interference checks and automatic fitting substitution in completed routes are outside this release. Split or spline-shaped rims may have no recognized port. For example, use **Reducer → Fabricated → Eccentric** if a DIN 2616 member has spline-shaped bores.

### Example

On a 21.3 mm OD and 18.1 mm ID end, try **Elbows → DIN 2605 90 Deg Elbow Type 5** with designation 21.3 - 1.6S, if available. After placement, select **Tee → DIN 2615-1 Tee** and check the matching ends. Family names and row order depend on library version and language.

## Custom/Fabricated — Reducer options

1. Choose **Concentric** for a common axis or **Eccentric** for a parallel offset.
2. Enter **Axial length**, **Outlet OD** and **Outlet ID** in millimetres. The outlet OD must differ from the inlet OD. The outlet ID must be positive and smaller than the outlet OD. Either end can be the larger one.
3. For **Eccentric**, the outlet axis moves by half the absolute difference between the outside diameters. This leaves one side flush. **Roll** sets the direction of the shift. Use **+90°** twice to reverse it. Check the orange outlines and arrow before choosing **Create reducer**.
4. The OD and ID shown at the top now describe the new outlet.

Each reducer has an outer loft and a bore cut. The IPT parameters are InletOD, InletID, OutletOD, OutletID and ReducerLength. The eccentric version derives ReducerOffset from the two outside diameters. Use the assembly angle constraint to adjust the roll.

## Custom/Fabricated — Elbow options

- **Bend angle** — Choose 22.5°, 30°, 45°, 60°, 90°, 135° or 180°, or type any angle greater than 0° and up to 180°. The first elbow defaults to 90°. A 180° return reverses the outlet direction and offsets it by twice the centerline radius.
- **Centerline radius** — Use **Short** for 1 × the measured OD or **Long** for 1.5 × OD (default). You can also type a radius in millimetres greater than half the OD. For a measured 62 mm OD, the two presets give 62 mm and 93 mm. These are geometric shortcuts. Verify the required fitting dimensions against the applicable catalog before fabrication.
- **Roll** — Use **+90°** for quarter turns or enter a rotation in degrees. Zero points toward assembly +Z projected onto the connection plane, using +X near a vertical inlet. Positive rotation follows the right-hand rule about the incoming direction.
- **Preview** — Check the orange centerline arc and outlet arrow as you change the angle, radius or roll. The active preset is highlighted. The panel accepts a decimal point or comma in the angle and radius fields. The last confirmed angle, radius and roll are reused during the same run.

## Custom/Fabricated — Parts and geometry

Parts use the next unused filenames Straight-001.ipt, Reducer-001.ipt, Elbow-001.ipt and so on alongside the saved assembly. For an unsaved assembly, choose the first part path. Subsequent parts use that folder for the rest of the run. Undoing a placement leaves its IPT on disk.

A Straight part contains a two-circle sketch and a hollow extrusion with StraightOD, StraightID and StraightLength. Each elbow contains a hollow revolve with ElbowOD, ElbowID, BendAngle and BendRadius. Edit these model parameters in the IPT. The diameters are copied from the actual connection at placement. Changing one diameter later does not resize other parts.

Insert constraints join adjacent rims. An additional angle constraint holds each elbow or eccentric reducer relative to its upstream part. The command checks the outlet geometry before committing each placement. A shoulder or recess may also be a valid annulus. Verify the face, clearance, radius and specification before fabrication. No catalog, material, DIN designation or interference check is applied. Extra loops, split arcs and ambiguous openings cannot drive creation.

## Installation

With Inventor closed, copy the InventorRouting folder from the Routing 1.5 archive to %APPDATA%\Autodesk\Inventor 2026\Addins. For Inventor 2027 use the corresponding 2027 folder. Keep only one active Routing manifest for each host. The three runtime files are InventorRouting.addin, InventorRouting.dll and InventorRouting.deps.json. This build is unsigned. Validate compatibility on a non-production assembly first. Automatic DIN elbow replacement and command release were tested in Inventor 2026. Inventor 2027 remains untested. Routing loads at startup and adds its command to the assembly ribbon. Open an assembly. If the command is missing, check Routing in the Add-In Manager and follow your organization’s policy for unsigned add-ins.

## File handling

Use trusted project folders and Content Center libraries. Select regular IPT or IAM files, including accessible project shares. Routing rejects device paths, alternate data streams and linked input files. If a placement fails after saving, its file may remain on disk. Review unreferenced files before removing them.

## Tests

Build Routing.csproj in Release with the .NET 8 Windows targeting pack and Inventor 2026 interop. Build Tests/Tests.csproj with the .NET Framework 4.8 targeting pack. Use --offline for route naming checks without starting Inventor. Use --library for a full active-project refresh. Use --finish-ui for automatic DIN replacement between two Straights and command release. Use --catalog and --catalog-ui for the stock DIN, ANSI and ISO library and picker checks. Use --custom to verify family inputs, geometry-only connections, placement and reopening. The other tests require a separate Inventor Samples\Hydraulic Rod Gland.ipt reference model in the repository root. Run Routing\Tests\bin\Release\net48\Tests.exe from the root to check all seven presets and a custom 73.25° bend in connected runs. Use --reducers to test the installed reducer controls and edits, --ui for Straight and elbow checks, or --startup to check automatic loading.

### Finish matching review

If replacement cannot be completed, the review identifies the affected mating edges and explains why the fabricated fitting was retained. Straight components remain unchanged.
