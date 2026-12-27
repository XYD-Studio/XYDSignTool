# XYDSignTool AutoCAD 2018-2026 Packaging

This folder contains the reproducible packaging flow for the multi-version
AutoCAD installer.

The package uses root `Blocks/XYD_Blocks.dwg`, `Blocks/XYD_TitleBlocks.dwg` and
`PMPFiles/XYD_PaperSizes.pmp` as the authoritative resources for all four
payloads. Missing required resources fail packaging explicitly. Older ignored
`Installer/Contents` and `bin` resources cannot overwrite these inputs.
Signature libraries and user mapping profiles are never included in the package.
The managed assembly version is `2.2.0.0`. The installer version is `2.2.0`.

## Build

Install the Visual Studio 2022 Desktop development with C++ workload (MSVC v143 and a Windows SDK), the .NET 8 SDK and the .NET Framework targeting packs. To compile the Simplified Chinese installer, the Inno Setup installation must include `Languages/ChineseSimplified.isl`. Run from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Packaging\Build-AutoCADPackage.ps1
```

The script builds these payloads:

- `AutoCAD2018` using ObjectARX 2018 references
- `AutoCAD2019-2020` using ObjectARX 2020 references
- `AutoCAD2021-2024` using an installed AutoCAD 2021-2024 reference directory
- `AutoCAD2025-2026` using ObjectARX 2025 or 2026 .NET 8 references

The script builds `Native/XYDImageEmbed.vcxproj` and `Native/Rail/XYDRail.vcxproj` for x64 and places both native DLLs beside `XYDSignTool.dll` in each payload. Keep all three files together for direct `NETLOAD` testing. The retired batch image LSP is excluded from all payloads.

Rail layouts are compiled into `XYDRail.dll` from the tracked resource `Native/Rail/RailData.bin`. Normal builds need neither CorelDRAW nor Python. For source changes, see the [rail sign handoff](../Docs/铁路标识AI交接.md).

The final installer is written to:

```text
Installer\Output\XYD_Toolkit_V2.2.0_AutoCAD2018-2026_Setup.exe
```

## SDK Inputs

ObjectARX 2018 and 2020 are downloaded automatically from Autodesk's official
legacy direct links and cached under:

```text
%LOCALAPPDATA%\XYDSignTool\ObjectARX
```

Autodesk gates ObjectARX 2025/2026 behind a license agreement and reCAPTCHA on
the official SDK page:

```text
https://aps.autodesk.com/developer/overview/autocad-objectarx-sdk-licensing
```

The script will not bypass that challenge. Use either:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Packaging\Build-AutoCADPackage.ps1 -OpenSdkDownloadPage -WaitForSdkDownloadMinutes 15
```

or download/extract the SDK from Autodesk and pass its location:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Packaging\Build-AutoCADPackage.ps1 -ObjectArx2026Root "D:\SDKs\ObjectARX2026"
```

The script also searches `%USERPROFILE%\Downloads`, `%USERPROFILE%\Desktop`, and
the cache folder for official ObjectARX 2025/2026 SFX installers.

## Partial Validation

To validate only the .NET Framework payloads and bundle layout when the
2025/2026 SDK is not available:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Packaging\Build-AutoCADPackage.ps1 -ContinueWithoutNet8 -SkipInstaller
```

This creates:

```text
Installer\Build\XYDSignTool.bundle
```
