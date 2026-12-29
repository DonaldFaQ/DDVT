# DDVT-Toolset · Download

> **Dolby Vision · HDR10+ · HEVC**  
> Analyze, extract, edit and mux HDR metadata on Windows.

<!-- BUILD:START -->
![Version](https://img.shields.io/badge/Version-1.0.1-087F9C?style=flat-square) ![Windows x64](https://img.shields.io/badge/Windows-x64-087F9C?style=flat-square) ![Languages](https://img.shields.io/badge/Language-EN%20%7C%20DE-087F9C?style=flat-square)

| Build | Details |
| --- | --- |
| Version | 1.0.1 |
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

## 1.0.1

### HDR analysis
- Added selectable HDR analysis backends, including Dolby CM Analyze, and report fallback use in plot headers.
- Refined PQ luminance measurement and added selectable luminance, MaxRGB and pixel-peak plot views.

### L5 editor and Hybrid
- Improved L5 monitor scaling, frame navigation and measurement-point handling.
- Refined scene-cut analysis and metadata comparisons.
- Improved Hybrid batch pairing and mixed MKV/MP4 output options. MP4-specific labels identify options in mixed batches.

### Reliability
- Improved adaptive window sizing, progress reporting and process status handling.
- Refined MediaInfo integration and localized tooltips.

## 1.0.0

First Release
<!-- CHANGELOG:END -->
