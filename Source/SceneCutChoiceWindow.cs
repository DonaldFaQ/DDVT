using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

[Flags]
internal enum SceneCutMetadata { None = 0, Rpu = 1, Hdr10Plus = 2, Both = Rpu | Hdr10Plus }

internal sealed class SceneCutChoiceWindow : Window
{
    private SceneCutMetadata _choice;

    internal static SceneCutMetadata Choose(Window owner, bool rpu, bool hdr)
    {
        if (!rpu) return hdr ? SceneCutMetadata.Hdr10Plus : SceneCutMetadata.None;
        if (!hdr) return SceneCutMetadata.Rpu;
        var dialog = new SceneCutChoiceWindow { Owner = owner };
        return dialog.ShowDialog() == true ? dialog._choice : SceneCutMetadata.None;
    }

    private SceneCutChoiceWindow()
    {
        Title = T("Scene cuts");
        AdaptiveWindowSizing.InitializeDialog(this);
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Bg");
        var body = new StackPanel { Margin = new Thickness(20) };
        var label = new TextBlock { Text = T("Choose metadata for scene-cut analysis."),
            TextWrapping = TextWrapping.Wrap, FontSize = 16, Margin = new Thickness(0,0,0,12) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
        body.Children.Add(label);
        foreach (var (name, choice) in new[] {
            (T("HDR10+"), SceneCutMetadata.Hdr10Plus), (T("RPU"), SceneCutMetadata.Rpu),
            (T("Both"), SceneCutMetadata.Both) })
        {
            var button = new Button { Content = name, Margin = new Thickness(0,0,0,8), MinHeight = 36 };
            button.Click += (_, _) => { _choice = choice; DialogResult = true; };
            body.Children.Add(button);
        }
        body.Children.Add(new Button { Content = T("Cancel"), IsCancel = true, MinHeight = 36 });
        Content = body;
    }
}
