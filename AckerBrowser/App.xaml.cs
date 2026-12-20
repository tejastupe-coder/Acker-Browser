using System.Windows;

namespace AckerBrowser;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        ThemeManager.LoadAndApply(this);
        base.OnStartup(e);
    }
}