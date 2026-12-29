<p align="center">
  <img src="Documentation/Readme/hero.svg" alt="DDVT Toolset — Dolby Vision Toolset" width="100%">
</p>

<h1 align="center">DDVT-Toolset</h1>
<p align="center">
  A Windows toolkit for Dolby Vision, HDR10+ and HEVC workflows.<br>
  Analyze, extract, generate, edit and mux metadata in one desktop application.
</p>
<p align="center">
  <a href="https://github.com/DonaldFaQ/DDVT/releases/latest"><img alt="GitHub release" src="https://img.shields.io/github/v/release/DonaldFaQ/DDVT"></a>
  <a href="https://github.com/DonaldFaQ/DDVT/releases/latest"><img alt="Latest release downloads" src="https://img.shields.io/github/downloads/DonaldFaQ/DDVT/latest/total.svg"></a>
  <a href="https://github.com/DonaldFaQ/DDVT/releases/latest"><img alt="Download latest release" src="https://img.shields.io/badge/DDVT-download-green?style=flat"></a>
</p>
<p align="center">
  <img alt="Platform" src="https://img.shields.io/badge/Windows-x64-087F9C?style=flat-square">
  <img alt="Interface" src="https://img.shields.io/badge/WPF-.NET%2011-087F9C?style=flat-square">
  <img alt="Languages" src="https://img.shields.io/badge/Language-EN%20%7C%20DE-087F9C?style=flat-square">
</p>

[Quick start](#quick-start) · [Modules](#modules) · [L5 editor](#l5-editor) · [Command line](#command-line) · [Build](#build-from-source)

## Quick start

1. Extract the [Windows x64 release](https://github.com/DonaldFaQ/DDVT/releases/latest) into a writable folder. Keep `tools`, `languages` and `designs` beside the executable.
2. Launch **DDVT-Toolset.exe** and check **Options → Tools** for missing dependencies. Each workflow needs only its own tools.
3. Drop a video into **MediaInfo**. Check the detected tracks, metadata and picture borders before choosing a module.
4. Choose a new output path and start processing. Check the session log if a tool reports an error.

## Modules

<table>
<tr>
<td width="50%" valign="top"><img src="Documentation/Readme/hybrid.svg" width="46" alt=""> <strong>Hybrid</strong><br>Combine Dolby Vision and HDR10+ metadata from source and donor videos. Pair files in folders, review Active Area and scene cuts, and process batches.</td>
<td width="50%" valign="top"><img src="Documentation/Readme/injector.svg" width="46" alt=""> <strong>Injector</strong><br>Inject or edit RPU and HDR10+ metadata, adjust frame delay and Active Area, and mux the result into a container.</td>
</tr>
<tr>
<td valign="top"><img src="Documentation/Readme/demuxer.svg" width="46" alt=""> <strong>Demuxer</strong><br>Extract base and enhancement layers, RPU and HDR10+ JSON. Convert RPU profiles or generate Dolby Vision metadata from HDR10+.</td>
<td valign="top"><img src="Documentation/Readme/generator.svg" width="46" alt=""> <strong>Generator</strong><br>Generate Dolby Vision RPU or HDR10+ metadata from PQ video, with scene, display, analysis and output controls.</td>
</tr>
<tr>
<td valign="top"><img src="Documentation/Readme/remover.svg" width="46" alt=""> <strong>Remover</strong><br>Remove Dolby Vision and/or HDR10+ metadata from supported video files. Process individual files or folders.</td>
<td valign="top"><img src="Documentation/Readme/mkv.svg" width="46" alt=""> <strong>MKV to MP4</strong><br>Convert compatible MKV files to MP4, with optional audio conversion and Dolby Vision compatibility handling.</td>
</tr>
<tr>
<td valign="top"><img src="Documentation/Readme/mediainfo.svg" width="46" alt=""> <strong>MediaInfo</strong><br>Inspect video, audio, subtitles, chapters and HDR metadata. Analyze Active Area and scene cuts, and create supported plots.</td>
<td valign="top"><img src="Documentation/Readme/fileinfo.svg" width="46" alt=""> <strong>FileInfo &amp; analysis</strong><br>Review technical file information and metadata through the shared analysis and reporting tools.</td>
</tr>
</table>

<p align="center"><img src="Documentation/Readme/workflow.svg" alt="Source, analyze, process, output workflow" width="100%"></p>

## L5 editor

Open the preview to inspect the active picture and edit the four borders. In MediaInfo, drop a second compatible video onto the preview to compare sources. The hatched area shows space added by the viewer.

**Frame delay** equals the frame on monitor 1 minus the frame on monitor 2. A match at frames 100 and 1100 gives **−1000 frames**. Check another cut near the end before applying a constant offset. If the offset changes, inspect the edit or frame rate first.

Save measurement points for review or capture matching screenshots. For Dolby Vision Profile 5, SDR screenshot rendering uses libplacebo and can take longer than the preview.

## Command line

Run these examples from the application directory in **Command Prompt**. Replace the sample paths with your files. For the built-in reference, run `DDVT-Toolset.exe --cli /?`.

### Modes and syntax

```bat
DDVT-Toolset.exe -i "video.mkv" -module [options] -o "output"
DDVT-Toolset.exe --cli /?
```

- A module switch alone opens the desktop interface. MediaInfo additionally accepts `--activearea` and `--scenecuts` in the desktop interface.
- `-o PATH` starts console processing. `--cli` explicitly selects console mode.
- `-i FILE` is required for every input file. The first selects the source video. A second selects metadata for Injector or Hybrid. For named inputs use `--custom -i "edit.json"`.
- Options are case-insensitive. Quote paths containing spaces.
- Console processing never approves overwriting existing output files. Use a new destination.
- Exit codes are 0 for success, 1 for an error and 2 for cancellation. Ctrl+C requests cancellation.
- Progress is displayed as an ASCII bar. Redirected output contains separate progress lines.

### Examples by task

Inspect a video and write the measurements to JSON

```bat
DDVT-Toolset.exe -i "source.mkv" -mediainfo --activearea --scenecuts -o "analysis.json"
```

Extract the base layer and RPU into an existing directory

```bat
DDVT-Toolset.exe -i "source.mkv" -demux --bl --rpu -o "C:\Output"
```

Apply an RPU with a negative frame offset

```bat
DDVT-Toolset.exe -i "source.mkv" -inject -i "metadata.bin" --delay -24 -o "adjusted.mkv"
```

Import donor Dolby Vision and keep the original HDR10+

```bat
DDVT-Toolset.exe -i "source.mkv" -hybrid -i "donor.mkv" --dv meta --hdr keep -o "hybrid.mkv"
```

Remove Dolby Vision only

```bat
DDVT-Toolset.exe -i "source.mkv" -remove --dv -o "without-dv.mkv"
```

Create an MP4 with AAC audio

```bat
DDVT-Toolset.exe -i "source.mkv" -mkvtomp4 --audio aac -o "converted.mp4"
```

Generate HDR10+ metadata and a plot

```bat
DDVT-Toolset.exe -i "source.mkv" -generate --type hdr10p --plot -o "hdr.json"
```

Generate Dolby Vision metadata from a scene list

```bat
DDVT-Toolset.exe -i "source.mkv" -generate --type dv --scenes -i "cuts.txt" --xml -o "video.bin"
```

### Module switches


| Module | Options and meaning |
| --- | --- |
| `-inject` | `-i FILE` accepts RPU BIN/XML, EL HEVC/H265 or HDR10+ JSON. `--hdr -i FILE` adds HDR10+ JSON. `--el -i FILE` supplies an enhancement layer. `--custom -i FILE` applies RPU editor JSON. `--last` applies the custom edit last. `--cm 29\|40` selects CM for DV generation from HDR10+. `--nohdr` removes HDR10+. `--nodv` removes DV. |
| `-demux` | `--bl`, `--el`, `--rpu` and `--hdr` select outputs. `--gen` generates DV from HDR10+. `--conv orig\|81\|84` selects RPU conversion. `--crop` clears RPU borders. `--cm 29\|40` selects generation CM. `--skip` skips HDR validation. `--nohdr` removes HDR10+ from the extracted BL. `-o` must point to an existing folder. |
| `-remove` | `--dv` and `--hdr` select metadata to remove. Without either, both are requested. |
| `-hybrid` | `-i FILE` supplies the metadata video. `--dv keep\|meta\|hdr\|mhdr\|off` retains source DV, imports donor DV, generates from source/donor HDR10+, or removes DV. `--hdr keep\|meta\|off` retains, imports or removes HDR10+. `--cm 29\|40` selects generation CM. |
| `-mkvtomp4` | `--audio copy\|eac3\|ac3\|aac` selects audio handling. `--fakep5` enables Fake Profile 5 signaling for supported Profile 8 sources. `--p7-dual-track` stores Profile 7 base and enhancement layers in separate MP4 video tracks. By default both layers use one track. |
| `-generate` | `--type dv\|hdr10p` selects metadata generation. `--mux` creates a container. `--plot` adds a plot. `--xml` adds DV XML. `--json` adds HDR10+ JSON when muxing. |
| `-mediainfo` | `--activearea` measures borders. `--playlist PLAYLIST` selects a Blu-ray playlist such as `00800.mpls`. `--scenecuts` compares scene cuts. `-o FILE` saves the MediaInfo report as TXT or JSON, selected by file extension. |

### Shared editing options

Available for `-inject` and `-hybrid`.

| Option | Meaning |
| --- | --- |
| `--delay N` | Frame delay as a signed integer |
| `--area keep\|auto\|L,T,R,B` | Keep borders, use measured borders, or set left, top, right and bottom in pixels |
| `--fps keep\|23.976\|24\|25` | Target frame rate |
| `--l6 keep\|v2r\|r2v` | Keep Level 6, copy video HDR to RPU, or copy RPU Level 6 to video |
| `--scfix` / `--no-scfix` | Enable or disable scene-cut correction |
| `--raw` | Output raw HEVC instead of a container |

### Generator settings

For `-generate --type dv`:

| Option | Meaning |
| --- | --- |
| `--area auto\|L,T,R,B` | Measure or specify the Active Area |
| `--crop` | Crop the analysis mezzanine using the Active Area |
| `--fps 23.976\|24\|25` | Target frame rate |
| `--display 20\|21\|30\|31\|7\|8` | Mastering display ID |
| `--denoise 1\|2\|3` | FFmpeg noise reduction strength |
| `--tune 1..5` | L1 analysis tuning |
| `--frames` | Per-frame analysis |
| `--l6` | Analyze Level 6 |
| `--nol2` | Remove selected Level 2 trims |
| `--l9` | Transfer Level 9 from the template |
| `--validate-xml` | Validate generated XML with Metafier |
| `--trim-template FILE` | Use a custom CMv4 trim template JSON |
| `--original-rpu FILE` | Transfer generated levels to a frame-aligned original RPU |
| `--scenes -i FILE` | Scene-cut frame list in TXT format |

For `-generate --type hdr10p`:

| Option | Meaning |
| --- | --- |
| `--device auto\|cpu\|cuda` | Analysis device |
| `--metric hist\|hybrid` | Scene detection method |
| `--threshold 0..200` | Scene detection threshold (default 3) |
| `--minlen N` | Minimum scene length in frames (at least 1, default 12) |
| `--probes N` | Crop probes (at least 0, default 7) |
| `--sample 1..8` | Frame sampling interval |
| `--scale 1..4` | Analysis resolution scale |
| `--no-crop` | Disable active picture detection |

### Choosing the metadata source

| Hybrid setting | Dolby Vision source |
| --- | --- |
| `--dv keep` | Original video |
| `--dv meta` | RPU from the second video |
| `--dv hdr` | Generate from HDR10+ in the original video |
| `--dv mhdr` | Generate from HDR10+ in the second video |
| `--dv off` | Remove Dolby Vision |

Use `--hdr keep`, `--hdr meta` or `--hdr off` independently. In Injector, the syntax for an additional JSON file is `--hdr -i "hdr.json"`.

**Reports and exit codes.** Use a JSON destination to retain structured scene-cut results. With explicit `--cli`, MediaInfo can run without an output file if you specify `--activearea` or `--scenecuts`. The other six modules require `-o`. Exit codes are `0` for success, `1` for an error and `2` for cancellation.

## Build from source

Requirements include Windows x64, the .NET 11 SDK and the external tools required by the desired workflows.

```bat
Build.cmd
```

The build publishes a self-contained single-file executable to `dist/DDVT-Toolset.exe`, updates language and design files, and creates release and source archives in the parent folder. The build copies MediaInfo and the portable AviSynth dependencies into `dist/tools`. Supply other workflow tools separately. Use `Build.cmd -SkipArchive` to skip the source archive while keeping the Windows package.

## Project structure

| Path | Contents |
| --- | --- |
| `Core/` | Analysis, processing, settings and external tool integration |
| `Themes/`, `designs/` | WPF styles and design definitions |
| `languages/` | Language packages and flags |
| `Documentation/` | Architecture, language and workflow references |
| `tools/` | Locally supplied external utilities |

## Language packs

Copy `languages/de.localized_text` and its matching PNG flag, rename both files to the new language code, and translate values under `Strings`. Keep English keys and placeholders unchanged. See [Language packs](Documentation/LANGUAGES.md).

## Custom RPU editor JSON

The Injector can apply custom RPU editor JSON files. For supported structures and practical examples, see the upstream [dovi_tool editor examples](https://github.com/quietvoid/dovi_tool/tree/main/assets/editor_examples). Review the example settings before applying them to a video.

## Changelog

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

## Credits and licensing

DDVT-Toolset by **DonaldFaQ / TeamQfG**. The project integrates third-party tools including FFmpeg, MediaInfo, dovi_tool, hdr10plus_tool, MKVToolNix and GPAC. Consult each tool's own license and notices when redistributing it. The bundled [GNU GPL version 3 text](Documentation/gpl-3.0.txt) is available for reference.

---

<p align="center">DDVT-Toolset · <a href="https://github.com/DonaldFaQ/DDVT">Project repository</a></p>
