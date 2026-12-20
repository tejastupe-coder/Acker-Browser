using System.Windows;
using System.Windows.Threading;

namespace AckerBrowser;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.ToString(), "Acker startup exception",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        try
        {
            ThemeManager.LoadAndApply(this);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Acker could not load its saved appearance settings. It will continue with the default interface.\n\n" + ex,
                "Acker appearance warning",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        base.OnStartup(e);
    }
}
