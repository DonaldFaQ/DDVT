namespace DDVT.Toolset;

public partial class MainWindow
{
    private void ShowOutputInputWarning(string message)
    {
        var target = _currentModule switch
        {
            "Hybrid" => HybridOutputWarning,
            "Injector" => InjectorOutputWarning,
            "Remover" or "MKVtoMP4" => RemovalOutputWarning,
            "Generator" => GenOutputWarning,
            _ => null
        };
        if (target is not null) SetInputWarning(target, message);
        else ToolMessageDialog.Show(this, message, T("Output file"), ToolMessageKind.Warning);
    }
    // Null means the user cancelled. Only files explicitly approved here may be replaced.
    private HashSet<string>? ConfirmOutputFiles(IEnumerable<string> outputs, params string?[] inputs) =>
        ConfirmOutputFilesCore(outputs, inputs, checkSpace: true);

    private HashSet<string>? ConfirmOutputFilesCore(IEnumerable<string> outputs, string?[] inputs, bool checkSpace)
    {
        var paths = outputs.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var protectedPaths = inputs.Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.GetFullPath(p!)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (paths.Any(protectedPaths.Contains))
        {
            ShowOutputInputWarning(T("An output file cannot replace an input file. Choose a different output path."));
            return null;
        }
        if (paths.Any(Directory.Exists))
        {
            ShowOutputInputWarning(T("Check the file path"));
            return null;
        }
        if (checkSpace && !CheckOperationSpace(paths, inputs)) return null;
        var existing = paths.Where(File.Exists).ToArray();
        if (existing.Length > 0 && !ToolMessageDialog.Show(this,
            T("The following output files already exist:\n\n{0}\n\nDo you want to overwrite them? Their existing contents will be replaced.",
                string.Join(Environment.NewLine, existing)),
            T("Overwrite output files?"), ToolMessageKind.Question, ToolMessageButtons.YesNo, overwrite: true))
            return null;
        return existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string StageOutputPath(string output) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!,
            $".ddvt-{Guid.NewGuid():N}{Path.GetExtension(output)}");
}
