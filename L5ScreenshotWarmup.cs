namespace DDVT.Toolset;

/// <summary>Prepare the currently displayed native frame after navigation settles.</summary>
internal sealed class L5ScreenshotWarmup
{
    private CancellationTokenSource? _pending;

    internal void Cancel()
    {
        var pending = _pending;
        _pending = null;
        pending?.Cancel();
    }

    internal void Schedule(Func<CancellationToken, Task<System.Windows.Media.Imaging.BitmapSource?>> render)
    {
        Cancel();
        var pending = _pending = new CancellationTokenSource();
        _ = PrepareAsync();
        async Task PrepareAsync()
        {
            try
            {
                await Task.Delay(800, pending.Token);
                await render(pending.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or
                System.ComponentModel.Win32Exception or NotSupportedException)
            { System.Diagnostics.Debug.WriteLine(ex); }
            finally
            {
                if (_pending == pending) _pending = null;
                pending.Dispose();
            }
        }
    }
}
