using System.Windows;
using System.Windows.Input;

namespace DDVT.Toolset;

public partial class RawFrameCountPrompt : Window
{
    public RawFrameCountPrompt()
    {
        InitializeComponent();
        AdaptiveWindowSizing.InitializeDialog(this);
        YesButton.ToolTip = OptionTooltips.Text("ScanRaw");
        NoButton.ToolTip = OptionTooltips.Text("DialogNo");
        CloseButton.ToolTip = OptionTooltips.Text("DialogNo");

        Title = DialogTitleText.Text = T("RAW stream analysis");
        DialogMessageText.Text = T("This is a RAW video stream without container timing information. This analysis must scan the entire video stream and may take a very long time. Do you want to continue?");
        YesButton.Content = T("Yes");
        NoButton.Content = T("No");
    }

    private void Yes_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void No_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }
}
