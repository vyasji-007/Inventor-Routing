# Routing 2.6.4

**Route Start** builds a route from a pipe end with fabricated parts: Straight, Elbow, Reducer, Tee, Flange, Gasket and Olet. Content Center is not needed.

## Sizes

- Each fitting page has a **Size** list. It shows the rows of the Pipe Fitting Dimensions sheet that fit the OD of the selected end, and fills in the dimensions.
- Type another value in any field, or choose **Custom dimension** in the list, to use your own. The other values stay.
- Every field also accepts an expression or an assembly parameter (fx or F2).
- The rows are in `Dimensions.csv`, in millimetres. `Row` is the row number in the sheet. Rebuild after a change.
- Without a wall in the table, a part keeps the wall of the connected pipe.

## Pipe diameter

The Straight page has a **Size** list, **Pipe OD** and **Pipe ID** next to the length. It starts with the size of the connected end. Another OD is allowed, with a warning, because the two pipes then meet without a transition. Place a Reducer first for a proper joint. **Edit Route Part** changes the length and both diameters of a placed Straight.

## Olets

An olet is a short branch on a Straight, always square to the pipe surface, for an instrument or another fitting. It has a wide base that is rounded into the pipe, a cone and a neck. The pipe gets a hole with the ID of the olet, and the base closes it all around.

- **While routing:** click **Olet** when the free end belongs to a Straight. The route then continues from its own end, so you can add several olets.
- **Later:** click **Add Olet** and select a routed Straight. The route then continues from the olet.
- Enter the distance along the pipe, the angle around it, the size, the base OD and the height above the pipe. With a base OD equal to the olet OD it is a plain stub. The preview shows the result.
- **Continue Route** or **Insert Inline** on an olet adds parts or a component file, such as an instrument.
- **Edit Route Part** moves, turns or resizes a placed olet. The hole follows. When the pipe OD changes, its olets follow.
- To remove an olet, use **Undo** while routing. If you delete it in Inventor, also delete its "Olet hole" in the pipe.
- The pipe needs its own file, because the hole is part of the pipe.
- When Insert Inline cuts a pipe, the olets keep their place. Reroute From removes the olets of the pipes it removes.

## Working in Inventor while routing

Start Measure or any other Inventor command at any time. The Routing window stays open and shows **(paused)**, and the preview is hidden. End the command and click the Routing window to continue. Esc in the model also only pauses. Esc or Cancel in the Routing window closes it and keeps the placed parts. You can switch to another document and come back. Closing the main assembly ends the route.

If you delete or move the last routed part meanwhile, Routing cannot continue from it. Click Finish and use Continue Route.

## Keyboard

In the Routing window **Tab** and **Shift+Tab** go through the fields and buttons of a page. **Enter** presses the focused button, or the main button when you are in a field. After you chose a value with a button, such as 90°, Enter creates the part. **Space** presses the focused button again. **Esc** closes the window.

## Simplified on purpose

- The weld seam of an olet is not drawn. The sheet has no olet dimensions, so check the size, base and height.

- Flanges have no bolt holes or seal grooves. The sheet lists no flange thickness, so check the starting value.
- Gaskets are flat rings that add their thickness to the route. An O-ring really sits in its groove, so leave it out when the length matters.
- The sheet has no EN 1092 flanges, EN 1514 gaskets or EN 10253 reducing tees. Use Custom dimension for those.
- The DN 90 flat gasket of DIN 11851 has no matching pipe OD in the sheet, so the list never offers it.

## Content Center (optional)

1. **Update Content Center** reads your own Content Center and saves every elbow (bend), tee, reducer, flange and gasket of every standard, such as ASME, EN, DIN, ISO, GOST and JIS, with all sizes. The list stays on this computer, in `%LOCALAPPDATA%\InventorRouting\Library-v2`. Routing has no network code and no export. The first update can take long. Later updates read only what changed.
   - Every user runs it once on their own computer, because each Content Center is different.
   - Nominal sizes in inches, such as 1 1/2, are understood.
   - Nothing is filtered by material, end type, schedule or supplier, and there are no warnings. Every saved family can be used.
   - Many flanged, threaded and socket parts give only a DN in their table. They are found by DN, and the OD is checked on the part itself before Finish replaces anything.
   - **By hand** means that the table gives neither a DN nor an OD. Such a part can be placed with **Show every saved size**, but Finish cannot choose it.
   - A family with free values, such as an elbow with any angle, is made with the default values of Content Center.
   - **Also list other parts** adds valves, caps, couplings, nipples and so on to a separate list, by name only. Fasteners, Cable & Harness and other unrelated folders are never read.
2. **Routing Library** shows the saved list and lets you correct the columns of a family. **Leave out** and **Left out** remove a fitting and bring it back. **Other parts** shows the separate list. **Add selected** reads the sizes of the parts you need. If one of them is really a fitting, choose its type first. These choices survive later updates.
3. In Route Start, check **Use Content Center** to place saved fittings directly. Only those of the pipe specification are offered. **Other Content Center part…** places a part that you added. It needs two open circular ends.

## Pipe specifications

Each route follows one specification. Choose it on the first page of Route Start. It is fixed once the route has its first part, and it is stored in the route assembly.

- **Routing table (EN, DIN)** is the earlier list of standards: DIN 11865, EN 10253 and EN 10374 for elbows, tees and reducers, DIN 11864, EN 1092, DIN 32676, EN 1514, DIN 11851 and DIN 11853 for flanges and gaskets, and ISO 2852 for gaskets. Routes from earlier versions use it until you choose another one.
- **ASME, EN, DIN, ISO, GOST, JIS (all standards)** appear when your Content Center has fittings of that body. A route then takes only parts of that body. DIN EN and BS EN count as EN.
- **Pipe Specifications** in the ribbon makes your own. Start from one of the above, then check the standards for each kind of part. **Family name contains** narrows a kind to one class or series, such as Class 150 or PN 16. A route remembers the name of its specification, so a saved name cannot change.
- The note in the Routing window names the kinds that your Content Center does not have for the chosen specification. They stay fabricated.
- The Straight page lists the pipe sizes of the specification first. Use them, because a fitting only replaces a part with the same outside diameter.
- Specifications are saved on this computer. A route with a specification that this computer does not have can be opened and continued, and its fittings stay fabricated.

## Replace fittings on Finish

When **Replace fittings from Content Center on Finish** is checked, Finish replaces every fabricated Elbow, Tee, Reducer, Flange and Gasket of the route with parts of its specification, and never with parts of another one. It is checked at every start and needs **Update Content Center** once.

- The size comes from the saved list, by outside diameter, then standard, wall, angle and length. Content Center is not searched. Butt-welding fittings come first, parts that give only a DN later, and parts with free values last.
- A flange must have the OD of the pipe. Welding neck flanges come first, then the one with the nearest dimensions. Blind flanges are never used. A gasket takes the DN and the pressure class of its flange. **Check the pressure class** of every flange and gasket. The message lists them. To fix the class, enter it in the pipe specification.
- Each different size is created once. All parts are then replaced together, and the assemblies are updated at the end.
- When a Content Center part has another length, the pipe next to it is adjusted and the rest of the route stays in place. An end that touches another component, such as the flange where a route ends, stays there too. A gasket of another thickness moves one of its flanges, and the pipe behind that flange is adjusted. Without such a pipe the part stays fabricated.
- A message lists the parts that stay fabricated, with the reason, differences in wall thickness, and the time taken.
- Straights and olets are not replaced. The fabricated files stay in the folder.
- For an older route, use Continue Route and then Finish.

## Other commands

- **Edit Route Part** changes the dimensions of a placed part. You can also **double-click** the part in the model. This works on a whole route assembly too, because Routing looks for the part under the mouse.
  - Tee: **Connect at port**, **Continue from port** and **Roll**. Everything after the tee moves along. With parts on both other ports, the second one takes the port that is left. A port with another OD gives a warning first.
  - Elbow: **Roll**.
  - Content Center tees and elbows: the same, with **Change size** for another size.
- **Continue Route** adds more parts to a finished route, in the same route assembly. Select the part at the free end, or a Tee with a free branch. After a flange face it offers a gasket or the mating flange.
- **Insert Inline** adds a component file, such as a valve or an instrument. Select any routed part, then choose the position:
  - between that part and the next or previous one
  - at an open end
  - at the route start
  - at a distance along a pipe, measured from either end. The pipe is cut in two. By default the component takes its length out of the pipe, so that the parts after it stay in place.
- **Reroute From** keeps a part and replaces everything after it. At a Tee with two used ends it asks which branch to replace.

Continue Route and Insert Inline need a route that is placed once, directly in the open assembly, or the route opened by itself. A pipe whose file is used more than once cannot be cut.

## What was checked

Straight, Elbow, Reducer and Tee were placed in Inventor 2026, and editing a Tee, double-click and the keyboard were used there. Pipe specifications, other parts, and the replacement of flanges and gaskets are new and were checked offline only. Every row of the table was checked offline against the routing window. Replace fittings on Finish, Continue Route, the new Insert Inline positions, Flange, Gasket, the Content Center option, olets, pipe diameters, pausing for other commands, and turning an Elbow still need a check in Inventor.

## Build and install

Needs Inventor 2026 or newer and .NET 8. Build in Visual Studio with Inventor 2026 installed. Close Inventor and copy `InventorRouting.dll`, `InventorRouting.deps.json` and `InventorRouting.addin` to
`%APPDATA%\Autodesk\Inventor 2026\Addins\InventorRouting`.
