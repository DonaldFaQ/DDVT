using System.Runtime.CompilerServices;
using System.Windows;
using System.Globalization;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

/// <summary>Fits resizable windows to the available work area and remembers their session size.</summary>
internal static class AdaptiveWindowSizing
{
    internal static readonly Size PairingStandard = new(1500, 1000);
    internal static readonly Size L5SingleMinimum = new(485, 510);
    internal static readonly Size L5DualMinimum = new(2 * L5SingleMinimum.Width - 20, L5SingleMinimum.Height + 265);
    internal static readonly Size L5SingleStandard = new(660, 675);
    internal static readonly Size L5DualStandard = new(2 * L5SingleStandard.Width - 20, L5SingleStandard.Height + 265);
    private sealed class State { internal bool Dialog; internal Size Minimum; internal Size Reference; }
    private static readonly ConditionalWeakTable<Window, State> Managed = new();
    private static readonly Dictionary<string, Size> LastSizes = new();

    private static int _layoutGeneration;
    internal static bool SkipMainSizeSave { get; private set; }

    internal static string? ResetSavedLayouts()
    {
        string? error = AppSettings.ResetWindowLayouts();
        if (error is not null) return error;
        _layoutGeneration++;
        LastSizes.Clear();
        SkipMainSizeSave = true;
        return null;
    }
    internal static bool IsManaged(Window window) => Managed.TryGetValue(window, out _);

    internal static void Initialize(Window window, double? aspectRatio = null)
    {
        if (IsManaged(window)) return;
        Managed.Add(window, new State { Minimum = window switch
        {
            MainWindow => new Size(700, 500),
            L5EditorWindow => L5SingleMinimum,
            HybridPairingWindow => new Size(720, 440),
            DdvtHelpWindow => new Size(600, 360),
            ToolConsoleWindow => new Size(400, 300),
            _ => new Size(400, 280)
        } });
        var work = SystemParameters.WorkArea;
        if (work.Width <= 0 || work.Height <= 0) return;
        int generation = _layoutGeneration;
        string key = window.GetType().Name;
        ApplyLimits(window, work.Width, work.Height, 1);
        double initialWidth = window switch { MainWindow => 1400, HybridPairingWindow => PairingStandard.Width, L5EditorWindow => L5SingleStandard.Width, DdvtHelpWindow => 1200, ChangelogWindow => 1065, ToolConsoleWindow => 800, _ => work.Width * .9 };
        double initialHeight = window switch { MainWindow => 1000, HybridPairingWindow => PairingStandard.Height, L5EditorWindow => L5SingleStandard.Height, DdvtHelpWindow => 720, ChangelogWindow => 756, ToolConsoleWindow => 600, _ => work.Height * .9 };
        if (aspectRatio is > 0)
        {
            initialWidth = Math.Min(initialWidth, initialHeight * aspectRatio.Value);
            initialHeight = initialWidth / aspectRatio.Value;
        }
        Managed.GetValue(window, _ => new State()).Reference = new Size(initialWidth, initialHeight);
        Size size = LastSizes.TryGetValue(key, out var saved) ? saved : new Size(initialWidth, initialHeight);
        if (window is MainWindow)
        {
            var stored = DDVT.Toolset.Core.Settings.AppSettings.LoadModule("Window");
            if (double.TryParse(stored["Width"]?.ToString(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double width) &&
                double.TryParse(stored["Height"]?.ToString(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double height) &&
                double.IsFinite(width) && double.IsFinite(height) && width >= 100 && height >= 100)
                size = new Size(width, height);
        }
        else
        {
            var stored = AppSettings.LoadModule("AuxiliaryWindows");
            bool Read(string suffix, out double value) =>
                double.TryParse(stored[key + "." + suffix]?.ToString(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
            if (Read("Width", out double width) && Read("Height", out double height) && width >= 100 && height >= 100)
                size = new Size(width, height);
            if (Read("Left", out double left) && Read("Top", out double top))
            {
                var savedBounds = new Rect(left, top, Math.Min(size.Width, work.Width), Math.Min(size.Height, work.Height));
                var virtualScreen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                    SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                var visible = Rect.Intersect(savedBounds, virtualScreen);
                if (!visible.IsEmpty && visible.Width >= 80 && visible.Height >= 40)
                {
                    // Some window constructors set CenterOwner after initialization.
                    window.SourceInitialized += (_, _) =>
                    {
                        window.WindowStartupLocation = WindowStartupLocation.Manual;
                        window.Left = savedBounds.Left;
                        window.Top = savedBounds.Top;
                    };
                }
            }
            window.Closing += (_, _) =>
            {
                if (generation != _layoutGeneration) return;
                Rect bounds = window.RestoreBounds;
                if (bounds.IsEmpty || bounds.Width < 100 || bounds.Height < 100) return;
                string? error = AppSettings.SaveModuleValues("AuxiliaryWindows", new Dictionary<string, object>
                {
                    [key + ".Width"] = bounds.Width, [key + ".Height"] = bounds.Height,
                    [key + ".Left"] = bounds.Left, [key + ".Top"] = bounds.Top
                });
                if (error is not null) System.Diagnostics.Debug.WriteLine(error);
            };
        }
        window.Width = Math.Clamp(size.Width, window.MinWidth, work.Width);
        window.Height = Math.Clamp(size.Height, window.MinHeight, work.Height);
        if (window.Owner is null)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = work.Left + (work.Width - window.Width) / 2;
            window.Top = work.Top + (work.Height - window.Height) / 2;
        }
        window.Closed += (_, _) =>
        {
            if (generation != _layoutGeneration) return;
            if (window.RestoreBounds is { IsEmpty: false } bounds && bounds.Width > 0 && bounds.Height > 0)
                LastSizes[key] = bounds.Size;
        };
    }

    internal static void InitializeDialog(Window window, bool wide = false)
    {
        if (IsManaged(window)) return;
        Managed.Add(window, new State { Dialog = true, Minimum = new Size(320, 0) });
        var work = SystemParameters.WorkArea;
        if (work.Width <= 0 || work.Height <= 0) return;
        window.MinWidth = 0;
        window.MinHeight = 0;
        window.MaxWidth = work.Width;
        window.MaxHeight = work.Height;
        window.Width = work.Width * (wide ? .6 : .45);
    }
    private static void ApplyLimits(Window window, double width, double height, double scale)
    {
        if (!Managed.TryGetValue(window, out var state) || width <= 0 || height <= 0) return;
        // A small screen always wins over a logical minimum.
        double minWidth = Math.Min(width, state.Minimum.Width * scale);
        double minHeight = Math.Min(height, state.Minimum.Height * scale);
        window.MinWidth = 0;
        window.MinHeight = 0;
        window.MaxWidth = width;
        window.MaxHeight = height;
        window.MinWidth = minWidth;
        window.MinHeight = minHeight;
    }

    internal static Size? ReferenceSize(Window window) =>
        Managed.TryGetValue(window, out var state) && !state.Dialog && state.Reference.Width > 0
            ? state.Reference : null;

    internal static void SetReferenceSize(Window window, Size reference)
    {
        if (Managed.TryGetValue(window, out var state)) state.Reference = reference;
    }

    internal static void SetMinimum(Window window, Size minimum)
    {
        if (!Managed.TryGetValue(window, out var state)) return;
        state.Minimum = minimum;
        ApplyLimits(window, window.MaxWidth, window.MaxHeight, DdvtDisplayScaling.Factor(window));
    }

    internal static void FitToWorkArea(Window window, double width, double height, double scale)
    {
        if (width <= 0 || height <= 0) return;
        ApplyLimits(window, width, height, scale);
        if (window.WindowState != WindowState.Normal) return;
        if (double.IsFinite(window.Width)) window.Width = Math.Clamp(window.Width, window.MinWidth, width);
        if (double.IsFinite(window.Height)) window.Height = Math.Clamp(window.Height, window.MinHeight, height);
    }
}
