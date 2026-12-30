# Routing 2.0

**Route Start** builds a route from a pipe end with fabricated parts: Straight, Elbow, Reducer, Tee, Flange and Gasket. Content Center is not needed.

## Sizes

- Each fitting page has a **Size** list. It shows the rows of the Pipe Fitting Dimensions sheet that fit the OD of the selected end, and fills in the dimensions.
- Type another value in any field, or choose **Custom dimension** in the list, to use your own. The other values stay.
- Every field also accepts an expression or an assembly parameter (fx or F2).
- The rows are in `Dimensions.csv`, in millimetres. `Row` is the row number in the sheet. Rebuild after a change.
- Without a wall in the table, a part keeps the wall of the connected pipe.

## Simplified on purpose

- Flanges have no bolt holes or seal grooves. The sheet lists no flange thickness, so check the starting value.
- Gaskets are flat rings that add their thickness to the route. An O-ring really sits in its groove, so leave it out when the length matters.
- The sheet has no EN 1092 flanges, EN 1514 gaskets or EN 10253 reducing tees. Use Custom dimension for those.
- The DN 90 flat gasket of DIN 11851 has no matching pipe OD in the sheet, so the list never offers it.

## Content Center (optional)

1. **Update Content Center** saves the families of the listed standards on this computer, in `%LOCALAPPDATA%\InventorRouting\Library-v2`. Routing has no network code and no export.
2. In Route Start, check **Use Content Center**. Fittings then come from the saved list. The checkbox is off at every Route Start.

**Routing Library** shows the saved list and lets you correct the columns of a family.

## Other commands

- **Edit Route Part** changes the dimensions of a placed part.
- **Insert Inline** adds a component, such as a valve, after a Straight.
- **Reroute From** keeps a part and replaces everything after it.

## What was checked

Straight, Elbow, Reducer and Tee were placed in Inventor 2026. Every row of the table was checked offline against the routing window. Flange, Gasket and the Content Center option still need a check in Inventor.

## Build and install

Needs Inventor 2026 or newer and .NET 8. Build in Visual Studio with Inventor 2026 installed. Close Inventor and copy `InventorRouting.dll`, `InventorRouting.deps.json` and `InventorRouting.addin` to
`%APPDATA%\Autodesk\Inventor 2026\Addins\InventorRouting`.
