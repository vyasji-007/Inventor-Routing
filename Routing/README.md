# Routing for Inventor 2026 — Case 2.0, Step 4

## Create a connected run

1. In a top-level assembly, choose **Assemble → Routing → Route Start**. Select either full circular rim of a flat annular face. You can also preselect one rim.
2. Check OD and ID in millimetres. The orange arrow starts at the common center. Use **Flip direction** if needed. A dot points toward you and a cross points away.
3. Choose **Confirm direction**, enter the first length in millimetres and choose **Create spool**.
4. At the new free end, choose **Add spool** or **Add elbow**. Enter the next length or set the elbow options below. Choose **Create spool** or **Create elbow** to place the part and advance to its outlet.
5. **Back** discards the current preview. **Finish**, Esc or closing the panel ends the command and keeps placed parts. Save the assembly to retain the connections.

## Elbow options

- **Bend angle** — Choose 22.5°, 30°, 45°, 60°, 90°, 135° or 180°, or type any angle greater than 0° and up to 180°. The first elbow defaults to 90°. A 180° return reverses the outlet direction and offsets it by twice the centerline radius.
- **Centerline radius** — Use **Short** for 1 × the measured OD or **Long** for 1.5 × OD (default). You can also type a radius in millimetres greater than half the OD. For a measured 62 mm OD, the two presets give 62 mm and 93 mm. These are geometric shortcuts. Verify the required fitting dimensions against the applicable catalog before fabrication.
- **Roll** — Use **+90°** for quarter turns or enter a rotation in degrees. Zero points toward assembly +Z projected onto the connection plane, using +X near a vertical inlet. Positive rotation follows the right-hand rule about the incoming direction.
- **Preview** — Check the orange centerline arc and outlet arrow as you change the angle, radius or roll. The active preset is highlighted. The panel accepts a decimal point or comma in the angle and radius fields. The last confirmed angle, radius and roll are reused during the same run.

## Parts and geometry

Parts use the next unused filenames Spool-001.ipt, Elbow-001.ipt and so on alongside the saved assembly. For an unsaved assembly, choose the first part path. Subsequent parts use that folder for the rest of the run. Undoing a placement leaves its IPT on disk.

Each spool contains a two-circle sketch and a hollow extrusion with SpoolOD, SpoolID and SpoolLength. Each elbow contains a hollow revolve with ElbowOD, ElbowID, BendAngle and BendRadius. Edit these model parameters in the IPT. The diameters are copied from the actual connection at placement. Changing one diameter later does not resize other parts.

Insert constraints join adjacent rims. An additional angle constraint holds each elbow turn relative to its upstream part. The command checks the outlet geometry before committing each placement. A shoulder or recess may also be a valid annulus. Verify the face, clearance, radius and specification before fabrication. No catalog, material, DIN designation or interference check is applied. Extra loops, split arcs and ambiguous openings cannot drive creation.

## Installation

With Inventor closed, copy the InventorRouting folder from the Step 4 archive to %APPDATA%\Autodesk\Inventor 2026\Addins. Replace the existing Routing manifest when upgrading. Routing loads at startup and adds its command to the assembly ribbon. Open an assembly. If the command is missing, check Routing in the Add-In Manager and follow your organization’s policy for unsigned add-ins.

## Tests

Build Routing.csproj in Release with the .NET 8 Windows targeting pack and Inventor 2026 interop. Build Tests/Tests.csproj with the .NET Framework 4.8 targeting pack. The integration tests require a separate Inventor Samples\Hydraulic Rod Gland.ipt reference model in the repository root. Run Routing\Tests\bin\Release\net48\Tests.exe from the root to check all seven presets and a custom 73.25° bend in connected runs. Use --ui for the installed workflow and saved assembly checks or --startup to check load behavior.
