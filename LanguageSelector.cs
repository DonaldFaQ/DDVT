using DDVT.Toolset.Core.Settings;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private sealed record LanguageItem(LanguageCatalog.Pack Pack, ImageSource? Flag)
    {
        public string Name => Pack.Name;
        public string RegionLabel => Flag == null ? Pack.Region : "";
        public override string ToString() => Name;
    }

    private void InitializeLanguages()
    {
        if (LanguageCatalog.Languages.Count < 2) return;
        var items = LanguageCatalog.Languages.Select(p => new LanguageItem(p, LoadFlag(p))).ToList();
        LanguageSelector.ItemsSource = items;
        LanguageSelector.SelectedItem = items.First(item => item.Pack == LanguageCatalog.Current);
        LanguageSelector.Visibility = Visibility.Visible;
        LanguageSelector.SelectionChanged += LanguageChanged;
    }

    private bool _languageChangeInProgress;

    private void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_languageChangeInProgress || _activeOperationCount > 0 || LanguageSelector.SelectedItem is not LanguageItem item ||
            item.Pack == LanguageCatalog.Current) return;
        _languageChangeInProgress = true;
        try
        {
        var previous = LanguageCatalog.Current;
        LanguageCatalog.Select(item.Pack);
        string? error = AppSettings.SaveLanguage(item.Pack.Code);

        RefreshVisibleLanguage(previous);
        ApplyLanguage();


        if (error != null)
            ToolMessageDialog.Show(this, T("The language was changed, but could not be saved beside the EXE.\n\nDetails:\n{0}", error),
                T("Language preference"), ToolMessageKind.Warning);
        }
        finally { _languageChangeInProgress = false; }
    }

    private static ImageSource? LoadFlag(LanguageCatalog.Pack pack)
    {
        if (pack.Code == "en") return EnglishFlag();
        string file = Path.Combine(AppSettings.ExecutableDirectory, "languages", pack.Code + ".png");
        try
        {
            if (!File.Exists(file)) return null;
            using var input = File.OpenRead(file);
            var decoder = new PngBitmapDecoder(input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var image = decoder.Frames[0];
    
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private static ImageSource EnglishFlag()
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            void Rect(string hex, double x, double y, double width, double height) =>
                dc.DrawRectangle(DdvtPalette.Get(hex),
                    null, new Rect(x, y, width, height));
            Rect("FlagWhite", 0, 0, 30, 18);
            for (int i = 0; i < 13; i += 2) Rect("FlagStripeRed", 0, i * 18.0 / 13, 30, 18.0 / 13);
            Rect("FlagCantonBlue", 0, 0, 12, 7 * 18.0 / 13);
            for (int row = 0; row < 9; row++)
                for (int col = 0; col < 6 - row % 2; col++)
                    dc.DrawEllipse(DdvtPalette.Get("FlagWhite"), null, new Point(1 + 2 * col + row % 2, 0.85 + row), 0.39, 0.39);
        }
        var image = new DrawingImage(group);

        return image;
    }
}
