using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void SetModuleTip(FrameworkElement element, string key)
    {
        element.ToolTip = T(key);
        ToolTipService.SetShowOnDisabled(element, true);
    }

    private static void SetSharedTip(FrameworkElement element, string key)
    {
        element.ToolTip = OptionTooltips.Text(key);
        ToolTipService.SetShowOnDisabled(element, true);
    }

    private void ResetModuleToolTips()
    {
        InputPath.ToolTip = null;
        BrowseButton.ToolTip = OptionTooltips.Text("BrowseButton");
        RunButton.ToolTip = OptionTooltips.Text("RunButton");
        ClearButton.ToolTip = OptionTooltips.Text("ClearButton");
        ModuleSourceFileResetButton.ToolTip = OptionTooltips.Text("FileReset");
    }

    private void ApplySeiToolTips()
    {
        SetModuleTip(InputPath, "Select a PQ HDR10 source video.");
        SetSharedTip(BrowseButton, "BrowseButton");
        SetSharedTip(ModuleSourceFileResetButton, "FileReset");
        SetModuleTip(GenScenePath, "Optional TXT file containing scene-cut frame numbers for Dolby Vision analysis.");
        SetModuleTip(GenSceneBrowse, "Browse for a scene-cut TXT file.");
        SetSharedTip(GenDisplayEnabled, "GenDisplayEnabled");
        SetSharedTip(GenDisplay, "GenDisplayEnabled");
        SetSharedTip(GenFilterEnabled, "GenFilterEnabled");
        SetSharedTip(GenFilter, "GenFilterEnabled");
        SetSharedTip(GenFrames, "GenFrames");
        SetModuleTip(GenTuning, "Choose how L1 analysis balances highlight detail and mapping.");
        SetModuleTip(GenL9, "When enabled, copy Level 9 from the trim template. When disabled, keep the generated Level 9.");
        SetModuleTip(GenL6, "Analyze MaxCLL and MaxFALL for Level 6 metadata.");
        SetModuleTip(GenRemoveL2, "Remove the 600-nit and 1000-nit Level 2 trims.");
        SetModuleTip(GenValidateXml, "Validate the generated XML with Dolby Metafier before editing the RPU.");
        SetModuleTip(GenCustomTrim, "Use a custom CMv4 JSON template for Level 8, 9 and 10 metadata.");
        SetModuleTip(GenTrimPath, "Select a Dolby Vision trim template.");
        SetModuleTip(GenTrimBrowse, "Select a Dolby Vision trim template.");
        SetModuleTip(GenOriginalRpu, "Transfer generated metadata to an original RPU with matching frame alignment.");
        SetModuleTip(GenOriginalPath, "Select an original RPU BIN file.");
        SetModuleTip(GenOriginalBrowse, "Select an original RPU BIN file.");
        SetSharedTip(GenFpsEnabled, "InjectorChangeFps");
        SetSharedTip(GenFps, "InjectorFps");
        SetSharedTip(GenArea, "GenArea");
        SetSharedTip(GenAreaMode, "InjectorAreaMode");
        foreach (var field in new[] { GenLeft, GenTop, GenRight, GenBottom })
            SetModuleTip(field, "Enter the active-area offset in pixels.");
        SetModuleTip(GenCrop, "Crop the mezzanine using the selected Active Area.");
        SetSharedTip(GenMux, "HybridMux");
        SetModuleTip(GenOutputFolder, "Select output folder");
        SetModuleTip(GenOutputBrowse, "Select output folder");
        SetSharedTip(GenXml, "GenXml");
        SetSharedTip(GenPlot, "GenPlot");
        SetSharedTip(RunButton, "RunButton");
        SetSharedTip(ClearButton, "ClearButton");
    }

    private void ApplyHdrLabToolTips()
    {
        SetModuleTip(InputPath, "Select a PQ HDR10 source video.");
        SetSharedTip(BrowseButton, "BrowseButton");
        SetSharedTip(ModuleSourceFileResetButton, "FileReset");
        SetModuleTip(HdrLabDevice, "Select the analysis device. Automatic tries CUDA and falls back to CPU; NVIDIA CUDA requires a supported GPU.");
        SetModuleTip(HdrLabAuto, "Automatic uses NVIDIA CUDA when available and falls back to CPU.");
        SetModuleTip((FrameworkElement)HdrLabDevice.Items[1], "Analyze scenes using the CPU.");
        SetModuleTip((FrameworkElement)HdrLabDevice.Items[2], "Analyze scenes using NVIDIA CUDA. Fail if CUDA is unavailable.");
        SetModuleTip(HdrLabMetric, "Choose how scene cuts are detected.");
        SetModuleTip(HdrLabHistogram, "Detect scene cuts using histogram differences.");
        SetModuleTip(HdrLabHybrid, "Combine histogram differences and motion for scene detection. This mode is experimental.");
        SetModuleTip(HdrLabThreshold, "Increase or decrease the scene-change threshold. Higher values require a larger change to mark a new scene.");
        SetModuleTip(HdrLabLength, "Set the minimum number of frames between detected scene cuts to avoid very short scenes.");
        SetModuleTip(HdrLabCrop, "Detect the active picture and exclude black borders from HDR10+ luminance analysis.");
        SetModuleTip(HdrLabProbes, "Set how many positions are probed for black borders. Zero uses in-stream detection.");
        SetModuleTip(HdrLabSampling, "Higher sampling values can miss scene cuts between sampled frames.");
        SetModuleTip(HdrLabScale, "Lower analysis resolutions can miss small highlights.");
        SetModuleTip(HdrLabMux, "Generate HDR10+ dynamic metadata from the PQ video and mux it into a new container.");
        SetModuleTip(HdrLabJson, "Save the generated HDR10+ metadata as a separate JSON file alongside the container.");
        SetModuleTip(HdrLabPlot, "Render a PNG plot of the generated HDR10+ scene luminance values.");
        SetModuleTip(HdrLabOutputBrowse, "Select the output folder for HDR10+ JSON, plots and the optional container.");
        SetModuleTip(GeneratorTypeSwitch, "Choose between HDR10+ and Dolby Vision RPU generation.");
        SetModuleTip(RunButton, "Generate HDR10+ JSON from the source video.");
        SetSharedTip(ClearButton, "ClearButton");
    }
}
