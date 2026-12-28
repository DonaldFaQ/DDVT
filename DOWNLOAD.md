# DDVT-Toolset · Download

> **Dolby Vision · HDR10+ · HEVC**  
> Analyze, extract, edit and mux HDR metadata on Windows.

<!-- BUILD:START -->
![Version](https://img.shields.io/badge/Version-1.0.0-087F9C?style=flat-square) ![Windows x64](https://img.shields.io/badge/Windows-x64-087F9C?style=flat-square) ![Languages](https://img.shields.io/badge/Language-EN%20%7C%20DE-087F9C?style=flat-square)

| Build | Details |
| --- | --- |
| Version | 1.0.0 |
| Platform | Windows x64 |
| Package | Self-contained application |
| Interface | WPF / .NET 11 |
<!-- BUILD:END -->

## Get the release

[![Download latest release](https://img.shields.io/badge/Download-Latest%20release-087F9C?style=for-the-badge)](https://github.com/DonaldFaQ/DDVT/releases/latest)

The Windows x64 ZIP includes the application, language packs, designs and bundled dependencies. The release page lists all available assets.

## Quick start

1. Extract the ZIP to a writable folder.
2. Start `DDVT-Toolset.exe`.
3. Open **Options → Tools** to check or download dependencies for your workflow.
4. Drop a video into **MediaInfo** to inspect its tracks and metadata.

Keep the `tools`, `languages` and `designs` folders beside the executable.

## More information

- [Project README](https://github.com/DonaldFaQ/DDVT#readme)
- [Command-line reference](https://github.com/DonaldFaQ/DDVT/blob/HEAD/Documentation/Readme/CLI.md)
- [All releases](https://github.com/DonaldFaQ/DDVT/releases)

---

<!-- CHANGELOG:START -->
# DDVT-Toolset Changelog

## Current development

### Tools and updates

- Tool installations now use the tools directory beside the running executable.
- Large downloads can use four parallel byte ranges when the server supports them. Unsupported ranges fall back to a single download.
- Solid 7-Zip archives are extracted in one pass. Extraction progress is shown for 7-Zip and UnRAR.
- The static MP4Box compilation displays build progress and checks the resulting executable dependencies.
- Download retries and timeouts handle stalled transfers more reliably.

### Build and maintenance

- Build item discovery excludes generated test builds and tool directories.
- Release builds keep the language packages and README up to date.

## 27 December 2026

### L5 editor and preview

- RPU and HDR10+ scene cuts can be read separately and compared by metadata type.
- Linked monitors respect the configured delay. Measurement points are retained for identical sources within the session.
- Delay calculation and TXT export include Active Area and IMAX information.
- Compatible sources can be handed to Hybrid with their Active Area and delay.
- Preview scaling and generated border markings were improved.

### Screenshots and analysis

- Screenshot processing was optimized. SDR tone mapping for Dolby Vision Profile 5 is optional and enabled by default.
- A bitrate badge can display the selected frame's bitrate when it can be determined.
- Multi-track MKV stream selection and frame counting were improved.
- Analysis results can be reused for identical sources during a session.

### Processing tools

- Progress reporting was improved for dovi_tool, FFmpeg and MKVToolNix.
- Supported dovi_tool operations can process MKV directly, with existing fallback paths retained.
- Archive extraction uses 7-Zip first and UnRAR as a fallback.
- Temporary working directory cleanup was improved.
<!-- CHANGELOG:END -->
