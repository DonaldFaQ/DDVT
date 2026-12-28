# Command-line reference

## Modes and syntax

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

## Modules

| Module | Options and meaning |
| --- | --- |
| `-inject` | `-i FILE` accepts RPU BIN/XML, EL HEVC/H265 or HDR10+ JSON. `--hdr -i FILE` adds HDR10+ JSON. `--el -i FILE` supplies an enhancement layer. `--custom -i FILE` applies RPU editor JSON. `--last` applies the custom edit last. `--cm 29\|40` selects CM for DV generation from HDR10+. `--nohdr` removes HDR10+. `--nodv` removes DV. |
| `-demux` | `--bl`, `--el`, `--rpu` and `--hdr` select outputs. `--gen` generates DV from HDR10+. `--conv orig\|81\|84` selects RPU conversion. `--crop` clears RPU borders. `--cm 29\|40` selects generation CM. `--skip` skips HDR validation. `--nohdr` removes HDR10+ from the extracted BL. `-o` must point to an existing folder. |
| `-remove` | `--dv` and `--hdr` select metadata to remove. Without either, both are requested. |
| `-hybrid` | `-i FILE` supplies the metadata video. `--dv keep\|meta\|hdr\|mhdr\|off` retains source DV, imports donor DV, generates from source/donor HDR10+, or removes DV. `--hdr keep\|meta\|off` retains, imports or removes HDR10+. `--cm 29\|40` selects generation CM. |
| `-mkvtomp4` | `--audio copy\|eac3\|ac3\|aac` selects audio handling. `--fakep5` enables Fake Profile 5 signaling for supported Profile 8 sources. `--p7-dual-track` saves Profile 7 base and enhancement layers in separate MP4 video tracks. Without it, both layers are stored in one track. |
| `-generate` | `--type dv\|hdr10p` selects metadata generation. `--mux` creates a container. `--plot` adds a plot. `--xml` adds DV XML. `--json` adds HDR10+ JSON when muxing. |
| `-mediainfo` | `--activearea` measures borders. `--playlist PLAYLIST` selects a Blu-ray playlist such as `00800.mpls`. `--scenecuts` compares scene cuts. `-o FILE` saves the MediaInfo report as TXT or JSON, selected by file extension. |

## Shared editing options

Available for `-inject` and `-hybrid`.

| Option | Meaning |
| --- | --- |
| `--delay N` | Frame delay as a signed integer |
| `--area keep\|auto\|L,T,R,B` | Keep borders, use measured borders, or set left, top, right and bottom in pixels |
| `--fps keep\|23.976\|24\|25` | Target frame rate |
| `--l6 keep\|v2r\|r2v` | Keep Level 6, copy video HDR to RPU, or copy RPU Level 6 to video |
| `--scfix` / `--no-scfix` | Enable or disable scene-cut correction |
| `--raw` | Output raw HEVC instead of a container |

## Generator settings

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
| `--validate-xml` | Validate the generated XML with Dolby Metafier before RPU edits |
| `--trim-template FILE` | Use a custom CMv4 trim template JSON. See `Documentation/DV-Trim-Template.json` |
| `--original-rpu FILE` | Transfer generated levels to an original RPU BIN with matching frame count and alignment |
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

## Examples

```bat
DDVT-Toolset.exe -i "source.mkv" -remove --dv -o "no-dv.mkv"
DDVT-Toolset.exe -i "source.mkv" -mkvtomp4 --audio aac -o "output.mp4"
DDVT-Toolset.exe -i "source.mkv" -generate --type hdr10p --plot -o "hdr.json"
DDVT-Toolset.exe -mediainfo -i "source.mkv" -o "mediainfo.txt"
DDVT-Toolset.exe -mediainfo -i "disc.iso" --playlist "00800.mpls" -o "mediainfo.txt"
rem Without --playlist, the longest Blu-ray playlist is selected.
```

## Errors

The console reports unknown or unsupported switches, duplicate options, missing values, invalid values, conflicting options, missing inputs and existing output files. Check the module-specific options above and run `--cli /?` for the built-in reference.
