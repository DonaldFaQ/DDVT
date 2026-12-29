using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DDVT.Toolset;

public partial class SceneDelayWindow : Window
{
    private readonly long? _measured;
    public int Delay { get; private set; }

    public SceneDelayWindow(long? measured, string measurement)
    {
        InitializeComponent();
        AdaptiveWindowSizing.InitializeDialog(this);
        _measured = measured;
        Title = T("Scene-cut delay");
        Measurement.Text = measurement;
        DelayLabel.Text = T("Delay (frames)");
        Question.Text = measured is null ? T("Continue with the manually entered delay?") : T("Correct the RPU delay?");
        No.Content = T("No");
        Yes.Content = T("Yes");
        DdvtAreaSteps.RestrictIntegerInput(DelayBox, signed: true);
        DelayBox.Text = (measured ?? 0).ToString(CultureInfo.InvariantCulture);
        DelayBox.TextChanged += (_, _) => Refresh();
        Refresh();
    }

    private void Refresh()
    {
        if (StateText is null || Notice is null || Yes is null) return;
        int.TryParse(DelayBox.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value);
        bool valid = DelayBox.Text.Length == 0 || int.TryParse(DelayBox.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);
        bool match = valid && _measured.HasValue && value == _measured;
        bool noCorrectionNeeded = valid && value == 0 && _measured == 0;
        Question.Visibility = CorrectionButtons.Visibility = noCorrectionNeeded
            ? Visibility.Collapsed : Visibility.Visible;
        var color = DdvtPalette.Get(noCorrectionNeeded ? "SuccessText" : "WarningText");
        StateBorder.BorderBrush = StateText.Foreground = Notice.Foreground = color;
        StateBorder.BorderThickness = new Thickness(1);
        StateText.Text = _measured is long offset && offset != 0
            ? T("⚠ Offset of {0} frames detected", offset.ToString("+0;-0;0", CultureInfo.InvariantCulture))
            : noCorrectionNeeded ? T("✓ Delay is correct") : _measured is null ? T("⚠ Delay could not be determined.") : T("⚠ Delay differs from the measurement");
        Notice.Text = !valid ? "" : noCorrectionNeeded ? "" : _measured is null ? T("⚠ No reliable delay was detected.") : match
            ? T("The entered delay matches the detected offset.")
            : T("⚠ The entered delay differs from the detected offset.");
        Yes.IsEnabled = valid;
    }

    private void Step(int delta)
    {
        if (!int.TryParse(DelayBox.Text, out int n)) n = 0;
        DelayBox.Text = Math.Clamp((long)n + delta, int.MinValue, int.MaxValue).ToString(CultureInfo.InvariantCulture);
    }

    private void Minus_Click(object sender, RoutedEventArgs e) => Step(-1);
    private void Plus_Click(object sender, RoutedEventArgs e) => Step(1);
    private void Delay_Wheel(object sender, MouseWheelEventArgs e) { Step(Math.Sign(e.Delta)); e.Handled = true; }
    private void No_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void Yes_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(DelayBox.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)) value = 0;
        Delay = value;
        DialogResult = true;
    }
}
