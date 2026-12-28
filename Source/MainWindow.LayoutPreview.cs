#if DDVT_LAYOUT_PREVIEW
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace DDVT.Toolset;

public partial class MainWindow
{
    // Test-build only. Reveal layout containers without checking switches or running work.
    private void ShowLayoutPreview()
    {
        if (Environment.GetEnvironmentVariable("DDVT_LAYOUT_PREVIEW") != "1") return;
        string[] names = _currentModule switch
        {
            "Injector" => ["InjectorOptionsFrame", "InjectorVideoOptionsGroup", "InjectorDolbyOptionsGroup",
                "InjectorDolbyOptions", "ElInjectionOptions", "InjectorManualArea", "InjectorMetadataOptionsGroup",
                "InjectorCustomInputFrame", "InjectorOutputSection"],
            "Hybrid" => ["HybridOptions", "HybridSettingsSection", "HybridVideoOptionsGroup",
                "HybridDelaySection", "HybridDvGroup", "HybridDvEdits", "HybridAreaSection",
                "HybridManualArea", "HybridSceneSection", "HybridHdrGroup", "HybridOutputSection"],
            "Generator" => GeneratorHdrMode ? ["HdrLabOptions", "HdrLabOutputSection"] : ["GeneratorOptionsGrid"],
            "Remover" => ["RemovalPanel", "RemovalOptions"],
            "MKVtoMP4" => ["RemovalPanel", "Mp4Options", "Mp4Audio"],
            _ => []
        };
        if (_currentModule == "Demuxer") Demux.ShowLayoutPreview();

        foreach (string name in names)
            if (FindName(name) is FrameworkElement element)
                element.SetCurrentValue(UIElement.VisibilityProperty, Visibility.Visible);

        foreach (string name in names)
            if (FindName(name) is FrameworkElement element)
                RevealTogglePanels(element);
        if (_currentModule == "Hybrid" && Environment.GetEnvironmentVariable("DDVT_HYBRID_BATCH_PREVIEW") == "1")
        {
            ShowHybridBatchList(
            [
                (@"Preview\Video 01.mkv", @"Preview\Metadata 01.mkv"),
                (@"Preview\Video 02.mkv", @"Preview\Metadata 02.mkv"),
                (@"Preview\Video 03.mkv", @"Preview\Metadata 03.mkv")
            ], processing: false);
        }
    }

    private static void RevealTogglePanels(DependencyObject parent)
    {
        if (parent is FrameworkElement element && (element is Panel || element is Border))
        {
            bool toggleVisibility = element.Style?.Triggers.OfType<DataTrigger>().Any(trigger =>
                trigger.Binding is Binding binding &&
                binding.Path?.Path?.Contains("IsChecked", StringComparison.Ordinal) == true &&
                trigger.Setters.OfType<Setter>().Any(setter => setter.Property == UIElement.VisibilityProperty)) == true;
            if (toggleVisibility)
                element.SetCurrentValue(UIElement.VisibilityProperty, Visibility.Visible);
        }
        foreach (object child in LogicalTreeHelper.GetChildren(parent))
            if (child is DependencyObject dependency)
                RevealTogglePanels(dependency);
    }
}
#endif