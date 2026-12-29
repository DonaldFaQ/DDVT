using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using static DDVT.Toolset.Core.Settings.LanguageCatalog;

namespace DDVT.Toolset;

internal static class HybridPairTitle
{
    internal static void Update(TextBlock title, HybridPair pair)
    {
        title.BeginAnimation(UIElement.OpacityProperty, null);
        title.Text = (pair.IsValid ? "" : "⚠ ") + pair.Title;
        title.SetResourceReference(TextBlock.ForegroundProperty, pair.IsValid ? "TextMain" : "WarningText");
        title.Opacity = 1;
        if (!pair.IsValid)
            title.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, .55, TimeSpan.FromMilliseconds(850))
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
    }

    internal static void EnableRename(TextBlock title, HybridPair pair, Panel parent, Action? onRenamed = null)
    {
        title.FontSize += 2;
        title.Cursor = Cursors.IBeam;
        title.ToolTip = T("Rename pair");
        title.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            int index = parent.Children.IndexOf(title);
            if (index < 0) return;
            var edit = new TextBox { Text = pair.Title, MinWidth = 160, VerticalAlignment = VerticalAlignment.Center,
                FontSize = title.FontSize, FontWeight = title.FontWeight, FontFamily = title.FontFamily,
                FontStyle = title.FontStyle, FontStretch = title.FontStretch };
            edit.SetResourceReference(Control.BackgroundProperty, "Panel2");
            edit.SetResourceReference(Control.ForegroundProperty, "TextMain");
            bool done = false;
            void Finish(bool save)
            {
                if (done) return;
                done = true;
                bool renamed = save && !string.IsNullOrWhiteSpace(edit.Text) && pair.Title != edit.Text.Trim();
                if (renamed) pair.DisplayName = edit.Text.Trim();
                int position = parent.Children.IndexOf(edit);
                if (position >= 0)
                {
                    parent.Children.RemoveAt(position);
                    parent.Children.Insert(position, title);
                    DockPanel.SetDock(title, Dock.Left);
                    Update(title, pair);
                    if (renamed) onRenamed?.Invoke();
                }
            }
            if (parent is Grid) Grid.SetColumn(edit, Grid.GetColumn(title));
            parent.Children.RemoveAt(index);
            parent.Children.Insert(index, edit);
            DockPanel.SetDock(edit, Dock.Left);
            edit.LostFocus += (_, _) => Finish(true);
            edit.KeyDown += (_, key) =>
            {
                if (key.Key == Key.Enter || key.Key == Key.Escape)
                { key.Handled = true; Finish(key.Key == Key.Enter); }
            };
            edit.Focus();
            edit.SelectAll();
        };
        title.Unloaded += (_, _) => title.BeginAnimation(UIElement.OpacityProperty, null);
        title.Loaded += (_, _) => Update(title, pair);
    }
}
