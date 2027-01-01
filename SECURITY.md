# Security rules

These rules apply to version 2.6.1 and to every later version. [Security.targets](InventorRouting/Security.targets) checks the ones marked **build** each time the project is built, in Visual Studio or with `dotnet build`, and stops the build when a file breaks one. The offline tests check the ones marked **test**. The check looks for known names in the source, so it does not replace a review.

## 1. Safe parsing

- Routing does not parse XML. XML classes stop the build. If XML is ever needed, use `XmlReader` with `DtdProcessing.Prohibit` and `XmlResolver = null`, and change the rule in the same commit. (build)
- Saved lists are plain JSON, read with `System.Text.Json` into fixed types. Type names in a file are ignored. `BinaryFormatter` and similar classes stop the build. (build, test)
- Saved files have a size and depth limit, and every entry is checked. A damaged or changed file counts as missing. (test)
- Inventor itself reads `InventorRouting.addin`, which is a fixed file without a DTD.

## 2. Paths, names and commands

- Routing starts no programs and uses no shell. `Process.Start` stops the build. (build)
- File names and paths pass through [CadPath.cs](InventorRouting/CadPath.cs) before a file is created or a component is opened. It refuses relative paths, `..`, device names, data streams, links and hidden characters. (test)
- Names in saved lists that become file names must be the 32 hex digits that Routing wrote itself. (test)
- Names and properties from a model are only shown as text or compared. They never become a command.
- New CAD files never replace an existing one.

## 3. No secrets

- Routing has no API keys, passwords, licence secrets or server addresses, and no network code. Anything that looks like a secret, and network classes, stop the build. (build)
- There is no backend, because there is nothing to protect with one. If a later version needs a licence or another secret, the check belongs on a server with short-lived user tokens, never in the add-in. Anyone can read a secret in a .NET file.
- Company data never belongs in this repository: no family lists, sizes, logs, models or screenshots.

## 4. Memory and crash safety

- Commands, events and window handlers catch errors. Window handlers run through [Safe.cs](InventorRouting/Safe.cs), because an uncaught Windows Forms error inside Inventor offers a Quit button that ends Inventor. (test)
- Model changes run in an Inventor transaction that is undone when a step fails.
- Documents that Routing opens are closed again, events are detached, and all Inventor objects are let go when the add-in unloads.
- `Marshal.ReleaseComObject` is **not** used on Inventor objects. .NET keeps one shared wrapper per COM object in a process, so releasing it can break another add-in, or Routing itself, with "COM object that has been separated from its underlying RCW". Microsoft describes this in [Marshal.ReleaseComObject Considered Dangerous](https://devblogs.microsoft.com/visualstudio/marshal-releasecomobject-considered-dangerous/). It may be used only for an object that Routing created and that nothing else can hold. `FinalReleaseComObject` stops the build. (build)
- Native code and unsafe memory stop the build. (build)
- These steps protect against errors in Routing. They cannot prevent a crash in Inventor's own code.

## 5. Protecting the compiled file

Reminder for each release. **Neither step is done yet.**

- **Sign `InventorRouting.dll`.** A signature shows who published the file and that nobody changed it. It needs a code-signing certificate from a certificate authority, or from your company's IT for use inside the company. Sign after obfuscation and before the ZIP and its SHA-256 are made:
  `signtool sign /fd SHA256 /tr <timestamp address of the certificate authority> /td SHA256 /a InventorRouting.dll`
  Keep the private key in its token or signing service, never in this repository.
- **Obfuscate only if the source becomes private.** This repository is public under the Apache 2.0 licence, so obfuscating the DLL hides nothing now. To protect the code, first make the repository private. Versions that were already published stay available to anyone who has a copy.
- With a tool such as Dotfuscator or ConfuserEx, check first that it supports .NET 8. Do not rename the `Routing.Server` class and its GUID, the interop types, or the records that are saved as JSON in `Library.cs` and `Columns.cs`. Test the result in Inventor. Some virus scanners and IT departments distrust obfuscated files, so ask IT first.

## Checking a download

`Get-FileHash "Routing 2.6.1.zip"` in PowerShell must give the value in the `.sha256` file next to it. This shows that the download is complete and matches this repository. It does not replace a signature.

## Reporting a problem

Open an issue and describe the problem without company data, model files or screenshots of company parts.
