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
