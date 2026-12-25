# Routing for Inventor 2026 — Case 2.0, Step 3

## Create a connected run

1. In a top-level assembly, choose **Assemble → Routing → Route Start**. Select either full circular rim of a flat annular face. You can also preselect one rim.
2. Check OD and ID in millimetres. The orange arrow starts at the common center. Use **Flip direction** if needed. A dot points toward you and a cross points away.
3. Choose **Confirm direction**, enter the first length in millimetres and choose **Create spool**.
4. At the new free end, choose **Add spool** or **90° elbow**. Enter a length or a centerline radius in millimetres. For an elbow, use **+90°** or type a roll angle in degrees. Check the orange curve and outlet arrow. Choose **Create spool** or **Create elbow** and repeat at the next free end.
5. **Back** discards the current preview. **Finish**, Esc or closing the panel ends the command and keeps placed parts. Save the assembly to retain the connections.

## Parts and geometry

Parts use the next unused filenames Spool-001.ipt, Elbow-001.ipt and so on alongside the saved assembly. For an unsaved assembly, choose the first part path. Subsequent parts use that folder for the rest of the run. Undoing a placement leaves its IPT on disk.

Each spool contains a two-circle sketch and a hollow extrusion with SpoolOD, SpoolID and SpoolLength. Each elbow contains a hollow 90° revolve with ElbowOD, ElbowID and BendRadius. Edit these model parameters in the IPT. The diameters are copied from the actual connection at placement. Changing one diameter later does not resize other parts.

The first suggested centerline radius is 1.5 times the measured OD. It must exceed half the OD. Roll starts toward assembly +Z projected onto the connection plane, using +X near a vertical inlet. Positive rotation follows the right-hand rule about the incoming direction. The panel reuses the last length, radius and roll during the run.

Insert constraints join adjacent rims. An additional angle constraint holds each elbow turn relative to its upstream part. The command checks the outlet geometry before committing each placement. A shoulder or recess may also be a valid annulus. Verify the face, clearance, radius and specification before fabrication. No catalog, material, DIN designation or interference check is applied. Extra loops, split arcs and ambiguous openings cannot drive creation.

## Installation

With Inventor closed, copy the InventorRouting folder from the Step 3 archive to %APPDATA%\Autodesk\Inventor 2026\Addins. Replace the existing Routing manifest when upgrading. Routing loads at startup and adds its command to the assembly ribbon. Open an assembly. If the command is missing, check Routing in the Add-In Manager and follow your organization’s policy for unsigned add-ins.

## Tests

Build Routing.csproj in Release with the .NET 8 Windows targeting pack and Inventor 2026 interop. Build Tests/Tests.csproj with the .NET Framework 4.8 targeting pack. Run Routing\Tests\bin\Release\net48\Tests.exe from the project root to check connected runs. Use --ui for the installed workflow and saved assembly checks or --startup to check load behavior.
