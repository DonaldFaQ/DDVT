# DDVT Demuxer · Ported on 15 December 2026

## Usage

Select or drop an MKV, MP4, M2TS, HEVC, H265 or RPU BIN file. After analysis, the available options and a preview of the output files appear. Extract starts the selected exports. Cancel stops running tool processes. If a filename collision occurs, choose another destination folder. The original file remains unchanged.

## Script mapping

The original implementation is based on `Scripts/DDVT_DEMUXER.cmd`, with 1,763 lines. The older version in `dist` sampled one second. The source version and shared container analyzer sample one frame.

| Section | WPF behavior |
| --- | --- |
| 1–197, 1719–1763 | File selection, drag and drop, required executable checks and a unique working directory. ToolMessageDialog provides German and English dialogs. |
| CHECK 198–468, ANALYSESTREAMS 1627–1649 | VideoAnalysisSession uses VideoAnalyzer with RpuSampleAnalyzer and RpuAnalyzer. StreamAnalyzer supplies absolute HEVC indices for separate BL and EL tracks. File identity includes the path, size, modification time and sample hash. |
| START and STARTRPU 469–536 | The detected profile determines the available options. A BIN file passes through RpuAnalyzer directly to the XML and JSON preview. |
| HDR10Plus 537–652 | Save BL, remove HDR10+ from BL, save JSON, skip validation or generate an RPU with CM 4.0 or 2.9. |
| DV8 653–832 | BL and RPU, retaining the profile or selecting 8.1/8.4. The default is the source profile, or 8.1 for HLG. HDR10+ options appear for applicable sources. |
| DV7 833–1039 | BL, EL, RPU and, where available, HDR10+. Selecting EL initially enables separate EL output and disables RPU. RPU can then be enabled again. A standalone EL hides the video track switches. |
| DV5 1040–1108 | RPU output with profile selection and cropping. |
| SWITCHES 1109–1139 | 8.1 uses mode 2, or mode 3 when converting from Profile 5. 8.4 uses mode 4. Crop sets RPU borders to zero via `-c`. Shared letterbox detection is unnecessary for this operation. |
| DEMUX and DEMUX_BLEL 1140–1411 | FFmpeg copies the selected HEVC stream without re-encoding. For a combined track, dovi_tool separates BL and EL. Separate tracks may have nonconsecutive indices. |
| RPU_DEMUX 1412–1454 | RpuExtractor processes RAW directly and containers through the FFmpeg pipeline. |
| RPU_EXTRACT 1455–1515 | dovi_meta converts BIN to XML, dovi_tool exports all RPUs, and System.Text.Json formats the JSON frame by frame. |
| SAVE_HDR10P and CHG_HDR10P 1516–1626 | hdr10plus_tool extracts the JSON once. dovi_tool generate uses the CM version and mastering, MaxCLL and MaxFALL values from the shared result. |
| LOGFILESTART to EXIT 1650–1718 | The DDVT session log in `logs` records commands and exit codes. Outputs are checked for existence and size before acceptance. |

## Native workflow decisions

- The status bar shows progress for the **current step**. Colors remain unchanged. For direct HEVC input, DDVT reads the actual percentages from the console output of dovi_tool and hdr10plus_tool through an invisible Windows pseudoconsole. Executables start directly without a batch file or shell.
- For FFmpeg pipelines, DDVT calculates progress from the current FFmpeg frame and the total frame count of the selected video track. The badge shows both values. If the total is unavailable, the bar remains animated and the badge shows only the current FFmpeg values. Duration and file size are not used for estimation. RPU JSON formatting reports processed frames. 100% appears only after successful output verification.
- The destination follows the current source until another folder is selected manually. Selecting the source folder again clears the global override. The shared setting is stored as `OutputFolder` in `DDVT-Toolset.settings`. The Demuxer GUI needs no batch or INI file. Temporary exports are stored in a dedicated subfolder at the destination.
- Container processing uses FFmpeg throughout with explicit track selection. The native Demuxer does not require mkvextract, MP4Box, jq, cecho or sfk.
- The script remains reference material. RPU BIN is exported after preview and start. For HDR10+, CM selection is also available with Dolby Vision. Disabling BL clears the option to remove HDR10+. Start remains disabled when no output is selected.

## Test results

| Sample | Observation |
| --- | --- |
| P7 MEL with HDR10+ in MKV | EL of 15,973,937 bytes with SHA-256 identical to the existing batch reference. Combined export of BL, EL, P8.1 RPU, HDR10+ JSON and generated RPU with 1,444 frames. |
| Dual-layer MKV | BL at index 0, EL at index 9. Profile 7 MEL. BL checked without HDR10+. Three video tracks are rejected. |
| P5 and P8 | P5 to P8.1 with crop and 1,502 RPU frames. P8 targeting 8.4 with 1,414 frames. Generated RPU with 0.0050/1000 nits and MaxCLL/MaxFALL 366/105. |
| HEVC and BIN | Standalone EL, HDR10+ without DV, CM 2.9 and 4.0, and BIN to XML and JSON tested. |
| MP4 | Short remuxed clip with Dolby Vision and HDR10+ exported via the WPF controls. |
| M2TS with Profile 7 FEL | The shortened sample starts with invalid picture parameters. MediaInfo reports 1,439/1,438 frames, FFprobe 1,433/1,432 packets. FFmpeg delivers 1,423 EL frames from the usable entry point. RPU extracted from EL and direct RPU export have identical SHA-256 values. The UI warns when reported BL/EL frame counts differ. |
| WPF | DE/EN, options, preview, reset, cancellation, shared analysis and collision protection tested. |

The byte-for-byte batch comparison applies to the P7 MEL EL reference. Additional useful comparison samples would be an original HLG source and an uncut dual-layer M2TS.
