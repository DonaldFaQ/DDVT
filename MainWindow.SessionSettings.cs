using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Text.Json.Nodes;
using DDVT.Toolset.Core.Settings;
namespace DDVT.Toolset;
public partial class MainWindow
{
 private bool RememberPositions => bool.TryParse(AppSettings.LoadModule("Options")["RememberPositions"]?.ToString(), out bool b) && b;
 private bool RememberedToggle(string name, bool fallback)
 {
  if (!RememberPositions) return fallback;
  var value = AppSettings.LoadModule("Positions")["Modules"]?[_currentModule]?[name];
  return bool.TryParse(value?.ToString(), out bool selected) ? selected : fallback;
 }
 private DependencyObject PositionRoot() => _currentModule switch
 {
  "Demuxer" => Demux,
  "Remover" or "MKVtoMP4" => RemovalPanel,
  "Hybrid" => HybridPanel,
  "Injector" => InjectorPanel,
  "Generator" => GeneratorHdrMode ? HdrLabOptions : GeneratorPanel,
  _ => ModulePanel
 };
 private IEnumerable<FrameworkElement> PositionControls(DependencyObject root)
 {
  if(root is FrameworkElement e && !string.IsNullOrEmpty(e.Name) && e.Name != "GeneratorTypeSwitch" && e is ToggleButton or ComboBox or Slider) yield return e;
  foreach(object child in LogicalTreeHelper.GetChildren(root)) if(child is DependencyObject d) foreach(var item in PositionControls(d)) yield return item;
 }
 private void SaveModulePositions()
 {
  if(!IsInitialized || !RememberPositions || _currentModule is "Home" or "Options" or "Logs" or "About" or "MediaInfo") return;
  var values = AppSettings.LoadModule("Positions")["Modules"] as JsonObject ?? new JsonObject();
  var v = values[_currentModule] as JsonObject ?? new JsonObject();
  foreach(var e in PositionControls(PositionRoot())) {
   if(e is ToggleButton t) v[e.Name]=t.IsChecked;
   else if(e is ComboBox c && c.SelectedIndex>=0) v[e.Name]=c.SelectedIndex;
   else if(e is Slider s) v[e.Name]=s.Value;
  }
  if (_currentModule == "Generator") v["GeneratorTypeSwitch"] = GeneratorTypeSwitch.IsChecked;
  if (values[_currentModule] is null) values[_currentModule]=v;
  AppSettings.SaveModuleValue("Positions", "Modules", values);
 }
 private void RestoreGeneratorMode()
 {
  if (RememberPositions && bool.TryParse(AppSettings.LoadModule("Positions")["Modules"]?["Generator"]?["GeneratorTypeSwitch"]?.ToString(), out bool mode))
   GeneratorTypeSwitch.IsChecked = mode;
 }
 private void RestoreModulePositions(DependencyObject? root = null)
 {
  if(!RememberPositions) return;
  var values=AppSettings.LoadModule("Positions")["Modules"]?[_currentModule] as JsonObject;
  if(values is null) return;
  foreach(var e in PositionControls(root ?? PositionRoot())) {
   var n=values[e.Name]; if(n is null) continue;
   if(e is ToggleButton t && bool.TryParse(n.ToString(),out bool b)) t.IsChecked=b;
   else if(e is ComboBox c && int.TryParse(n.ToString(),out int i) && i>=0 && i<c.Items.Count) c.SelectedIndex=i;
   else if(e is Slider s && double.TryParse(n.ToString(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double v)) s.Value=Math.Clamp(v,s.Minimum,s.Maximum);
  }
 }
 private void AddSessionSettingsControls(StackPanel group, JsonObject data)
 {
  var t=new ToggleButton { Style=(Style)FindResource("Rocker"), Content=T("Remember last settings"), IsChecked=bool.TryParse(data["RememberPositions"]?.ToString(),out bool b)&&b, Margin=new Thickness(0,10,0,0), ToolTip=T("Restore the last module settings when available. Automatically detected values remain automatic.") };
  BindOptionToggle(t,"RememberPositions"); group.Children.Add(t);

 }
}
