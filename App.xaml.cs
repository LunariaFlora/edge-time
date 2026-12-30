using System.Threading;
using System.Windows;
namespace EdgeTime;
public partial class App : Application {
 private Mutex? mutex;
 protected override void OnStartup(StartupEventArgs e) { mutex = new Mutex(true, "Local\\EdgeTime.SingleInstance", out bool first); if (!first) { Shutdown(); return; } EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,new RoutedEventHandler((sender,args)=>{if(sender is Window window)DesktopVisibility.ToolWindow(window);}));
  // These small, mostly static layered windows do not need a WPF GPU device.
  // The native panel blur still runs through Windows Composition.
  System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
  base.OnStartup(e); }
 protected override void OnExit(ExitEventArgs e) { mutex?.Dispose(); base.OnExit(e); }
}
