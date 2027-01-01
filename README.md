# Routing 2.6.4

**Milestone 1** (version 2.6.1, commit `2de57e1`): the first complete version, with the security rules in place.

C# add-in for Autodesk Inventor 2026. **Route Start** builds a route from a pipe end with fabricated parts: Straight, Elbow, Reducer, Tee, Flange, Gasket and Olet. Content Center is optional.

[Installation ZIP](Release/Routing%202.6.4.zip) · [SHA-256](Release/Routing%202.6.4.zip.sha256) · [Instructions and limitations](InventorRouting/README.md) · [Security rules](SECURITY.md)

## New in 2.6.4

- A fitting at the target of a route, such as the reducer between DN 65 and DN 100, stays on the target when Finish replaces it. The pipe before it takes up the other length. Before, a gap could appear, for example 12.4 mm.

## New in 2.6.3

- Every saved fitting can be used. The warnings and filters for material, end type, schedule and supplier are gone.
- Fittings that give only a DN in their Content Center table are found by DN. Before, they showed **Choose columns** and were not used.
- Saved sizes are recognised again without another scan, when the library is opened for the first time.
- The text at the bottom of the Routing Library is always complete.

## New in 2.6.2

- **Update Content Center** saves every elbow, tee, reducer, flange and gasket of every standard in your Content Center. Inch sizes are understood.
- **Pipe Specifications:** each route uses one specification, such as ASME, EN, DIN, ISO, GOST or JIS, or your company's own choice of standards and classes. Only parts of that specification are offered and used.
- **Finish** also replaces flanges and gaskets.
- **Other parts**, such as valves and caps, have a list of their own and never mix with the fittings.

## New in 2.6.1

- [Security rules](SECURITY.md) for this and every later version. Each build checks them and stops when a file breaks one.
- Saved lists are checked before use, and errors in Routing windows become a message.

## New in 2.6

- **Edit Route Part** changes the ports and roll of a Tee and the roll of an Elbow. Everything after the part moves along.
- **Double-click** a routed part to edit it.
- **Enter**, **Tab** and **Shift+Tab** work in the Routing window.

## New in 2.4 and 2.5

- **Add Olet** places a small branch on a pipe and cuts the hole.
- Pipe OD and ID can change while routing and in Edit Route Part.
- You can measure or use other Inventor commands while routing.

## New in 2.3

- **Update Content Center** saves elbows, tees, reducers, flanges and gaskets whose DN and OD match the table. These fittings are always saved when they follow a listed standard. No other parts are ever saved.
- An option saves all of these five kinds, whatever their standard, DN, OD or material. **Show every saved size** lists them when you pick a fitting.
- A different standard, material, end type or schedule only gives a warning. The Routing Library highlights these families, and the Route window shows the warning when you pick a part.
- **Left out** shows what was not saved and why, and can include it.
- Finish uses a part with a warning only when no other part is a match, and names it.

## New in 2.2

- **Finish** replaces fabricated elbows, tees and reducers with Content Center parts from the saved list. A checkbox in the Route window turns this off.
- Each different size is created once, and all fittings are replaced together. A pipe next to a fitting takes up a difference in length.
- Fittings without a match stay fabricated, and a message gives the reason.

## New in 2.1

- **Continue Route** adds parts to a finished route from a free end or a free Tee branch, in the same route assembly.
- **Insert Inline** works after any routed part: between two parts, at an open end, at the route start, or at a distance along a pipe.
- **Reroute From** also works on routes that branch at a Tee.

## New in 2.0

- Each fitting has a **Size** list with the table rows that fit the connected pipe. The table is in [Dimensions.csv](InventorRouting/Dimensions.csv).
- Type over any value, or choose **Custom dimension**, to use your own size.
- Fabricated Tee with ports 1, 2 and 3, elbows with straight ends, Flange and Gasket.
- **Use Content Center** is a checkbox that is off by default. It works from a list that **Update Content Center** saves on your computer.
- These standards are preferred: DIN 11865, EN 10253 and EN 10374 for elbows, tees and reducers. DIN 11864, EN 1092, DIN 32676, EN 1514, DIN 11851 and DIN 11853 for flanges and gaskets. ISO 2852 for gaskets only.
- The Finish replacement of 1.4 and 1.5 was removed. Version 2.2 has a new one.

## Earlier releases

- [Routing 2.2](Release/Routing%202.2.zip) · [Source](https://github.com/vyasji-007/Inventor-Routing/tree/ebf6d8f)
- [Routing 2.1](Release/Routing%202.1.zip) · [Source](https://github.com/vyasji-007/Inventor-Routing/tree/0df7984)
- [Routing 2.0](Release/Routing%202.0.zip) · [Source](https://github.com/vyasji-007/Inventor-Routing/tree/7b5ebd6)
- [Routing 1.5.1](Release/Routing%201.5.1.zip) · [Source](https://github.com/vyasji-007/Inventor-Routing/tree/6a02d3478c71c8074febd8bfef7c06b0feff0420)
- [Routing 1.5](Release/Routing%201.5.zip)

- [Routing 1.4](Release/Routing%201.4.zip)
- [Routing 1.3 working version](Release/Routing%201.3.zip) · [Source](https://github.com/vyasji-007/Inventor-Routing/tree/v1.3)
- [Routing 1.2](Release/Routing%201.2.zip)

- [Routing 1.1](Release/Routing%201.1.zip)
- [Routing 1.0](Release/Routing%201.0.zip)

- [Step 6.2 — Active project library discovery](Release/Case2.0%20-%20Routing%20Step%206.2%20-%202026.zip)

## Compatibility and security

Routing 2.3 uses the Inventor 2026 API and targets .NET 8 on Windows x64. Straight, Elbow, Reducer and Tee were placed in Inventor 2026. Replacing fittings on Finish, Continue Route, the new Insert Inline positions, branched Reroute From, Flange, Gasket and the Content Center option were checked offline only. Inventor 2027 is untested.

The package is unsigned. Verify the ZIP against the SHA-256 file. The add-in has no network code. Use trusted CAD files, templates and libraries, and do not place untrusted DLLs in the add-in folder.

## Build and test

Use Windows x64 with Inventor 2026 and the .NET 8 SDK. From the repository root:

```powershell
dotnet build InventorRouting/InventorRouting.csproj -c Release
dotnet run --project Tests/Tests.csproj -c Release
```

The tests do not start Inventor. They check the table, the routing window and the Content Center rules with stand-in data.
