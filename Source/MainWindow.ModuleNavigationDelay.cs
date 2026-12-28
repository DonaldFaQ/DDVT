namespace DDVT.Toolset;

public partial class MainWindow
{
    private int _moduleViewVersion;

    private void AfterModuleSwitch(Action start)
    {
        int version = _moduleViewVersion;
        string module = _currentModule;
        var inputs = NavigationInputSnapshot();
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (_moduleViewVersion != version || _currentModule != module || NavigationInputSnapshot() != inputs) return;
            start();
        });
    }

    private (string Source, string Hybrid, string Rpu, string Hdr, string Custom) NavigationInputSnapshot() =>
        (InputPath.Text, HybridSource.Text, InjectorRpuPath.Text, InjectorHdr10PlusPath.Text, InjectorCustomJson.Text);
}
