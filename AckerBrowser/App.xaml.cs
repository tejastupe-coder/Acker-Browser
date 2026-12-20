using System.Windows;

namespace AckerBrowser;

public partial class App : Application
{
    public App()
    {
        ThemeManager.LoadAndApply(this);
    }
}