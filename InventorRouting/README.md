# Routing 2.6.1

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

1. Only Tube & Pipe elbows (bends), tees, reducers, flanges and gaskets are ever saved. No option adds other parts. **Update Content Center** saves every elbow, tee, reducer, flange and gasket whose DN and OD match your table on this computer, in `%LOCALAPPDATA%\InventorRouting\Library-v2`. Routing has no network code and no export. Check **Left out** in the Routing Library to see each fitting that was not saved, with the reason. **Include selected** and **Include all shown** save it anyway, after you choose one of the five types if the name does not say it, and **Leave out** does the opposite. These choices survive later updates.
   - A different standard, material, end type or schedule only gives a warning. The family is highlighted and can still be used.
   - These fittings are always saved when they follow a listed standard, in any library, even when their sizes are not recognised.
   - **Save every elbow, tee, reducer, flange and gasket, no matter what** ignores standard, DN, OD and material, and keeps all sizes. Update Content Center asks for it each time and remembers the choice. A large Content Center can take much longer the first time.
   - Fasteners, Cable & Harness and other unrelated folders are never read. Without that option, JIS, GOST and Parker libraries are read only for listed standards.
2. In Route Start, check **Use Content Center**. Fittings then come from the saved list. The checkbox is off at every Route Start. **Show every saved size** also lists sizes that do not fit. The Route window shows the warning of the chosen part.

**Routing Library** shows the saved list and lets you correct the columns of a family.

## Replace fittings on Finish

When **Replace fittings from Content Center on Finish** is checked, Finish replaces every fabricated Elbow, Tee and Reducer of the route. It is checked at every start and needs **Update Content Center** once. Parts with a warning, or of another standard, are used only when no other part is a match, and the message names them.

- The size comes from the saved list, by standard and OD, then wall, angle and length. Content Center is not searched.
- Each different size is created once. All fittings are then replaced together, and the assemblies are updated at the end.
- When a Content Center part has another length, the pipe next to it is adjusted and the rest of the route stays in place. Without such a pipe the fitting stays fabricated.
- A message lists the fittings that stay fabricated, with the reason, differences in wall thickness, and the time taken.
- Straights, flanges and gaskets are not replaced. The fabricated files stay in the folder.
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

Straight, Elbow, Reducer and Tee were placed in Inventor 2026, and editing a Tee, double-click and the keyboard were used there. Every row of the table was checked offline against the routing window. Replace fittings on Finish, Continue Route, the new Insert Inline positions, Flange, Gasket, the Content Center option, olets, pipe diameters, pausing for other commands, and turning an Elbow still need a check in Inventor.

## Build and install

Needs Inventor 2026 or newer and .NET 8. Build in Visual Studio with Inventor 2026 installed. Close Inventor and copy `InventorRouting.dll`, `InventorRouting.deps.json` and `InventorRouting.addin` to
`%APPDATA%\Autodesk\Inventor 2026\Addins\InventorRouting`.
