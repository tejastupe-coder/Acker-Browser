using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AckerBrowser;

public partial class MainWindow : Window
{
    private readonly string _userDataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AckerBrowser", "User Data");
    private readonly AdBlockService _adBlocker = new();
    private CoreWebView2Environment? _environment;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await CreateTabAsync("acker://home");
        PreviewKeyDown += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.L)
            {
                AddressBox.Focus();
                AddressBox.SelectAll();
                e.Handled = true;
            }
            else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.T)
            {
                _ = CreateTabAsync("acker://home");
                e.Handled = true;
            }
        };
    }

    private async Task CreateTabAsync(string address)
    {
        var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(16, 21, 30) };
        var title = new TextBlock { Text = "Home", VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        var close = new Button { Content = "×", FontSize = 15, Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(8, 0, -4, 0), Tag = null };
        var header = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(title);
        header.Children.Add(close);
        var tab = new TabItem { Header = header, Tag = view };
        close.Tag = tab;
        close.Click += CloseTab_Click;
        Tabs.Items.Add(tab);
        Tabs.SelectedItem = tab;

        try
        {
            Directory.CreateDirectory(_userDataFolder);
            _environment ??= await CoreWebView2Environment.CreateAsync(null, _userDataFolder);
            await view.EnsureCoreWebView2Async(_environment);

            var core = view.CoreWebView2;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = true;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = true;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = true;

            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) => _adBlocker.HandleRequest(core, e);
            core.NavigationStarting += (_, e) =>
            {
                if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    e.Cancel = true;
                    return;
                }
                Dispatcher.Invoke(() => { if (Tabs.SelectedItem == tab) AddressBox.Text = e.Uri; });
            };
            core.NavigationCompleted += (_, _) => Dispatcher.Invoke(UpdateNavigationState);
            core.DocumentTitleChanged += (_, _) => Dispatcher.Invoke(() =>
            {
                title.Text = string.IsNullOrWhiteSpace(core.DocumentTitle) ? "New tab" : TrimTitle(core.DocumentTitle);
            });

            if (address == "acker://home")
                view.NavigateToString(HomePage);
            else
                Navigate(view, address);
        }
        catch (Exception ex)
        {
            title.Text = "Startup error";
            view.NavigateToString(ErrorPage("Acker couldn't initialize the browser engine.", ex.Message));
        }
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TabItem tab }) return;
        var view = tab.Tag as WebView2;
        Tabs.Items.Remove(tab);
        view?.Dispose();
        if (Tabs.Items.Count == 0) _ = CreateTabAsync("acker://home");
    }

    private static string TrimTitle(string title) => title.Length > 22 ? title[..22] + "…" : title;

    private static void Navigate(WebView2 view, string input)
    {
        var value = input.Trim();
        if (string.IsNullOrWhiteSpace(value)) return;

        if (!value.Contains(' ') && Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            view.CoreWebView2?.Navigate(uri.AbsoluteUri);
            return;
        }

        if (!value.Contains(' ') && value.Contains('.') &&
            !value.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
        {
            view.CoreWebView2?.Navigate("https://" + value);
            return;
        }

        view.CoreWebView2?.Navigate("https://duckduckgo.com/?q=" + Uri.EscapeDataString(value));
    }

    private WebView2? ActiveView => (Tabs.SelectedItem as TabItem)?.Tag as WebView2;

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (ActiveView is { } view) Navigate(view, AddressBox.Text);
        Keyboard.ClearFocus();
    }

    private void Back_Click(object sender, RoutedEventArgs e) { if (ActiveView?.CoreWebView2?.CanGoBack == true) ActiveView.CoreWebView2.GoBack(); }
    private void Forward_Click(object sender, RoutedEventArgs e) { if (ActiveView?.CoreWebView2?.CanGoForward == true) ActiveView.CoreWebView2.GoForward(); }
    private void Reload_Click(object sender, RoutedEventArgs e) => ActiveView?.CoreWebView2?.Reload();
    private void Home_Click(object sender, RoutedEventArgs e) => ActiveView?.NavigateToString(HomePage);
    private async void NewTab_Click(object sender, RoutedEventArgs e) => await CreateTabAsync("acker://home");

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Tabs) return;
        BrowserHost.Children.Clear();
        if (ActiveView is { } view)
        {
            BrowserHost.Children.Add(view);
            AddressBox.Text = view.CoreWebView2?.Source ?? "";
        }
        else AddressBox.Text = "";
    }

    private void UpdateNavigationState()
    {
        if (ActiveView?.CoreWebView2 is { } core) AddressBox.Text = core.Source;
        BlockCountText.Text = $"{_adBlocker.BlockedCount:N0} requests blocked";
    }

    private void Protection_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            $"Acker's starter tracker filter is active.\n\nRequests blocked this session: {_adBlocker.BlockedCount}\n\nThis early denylist is not a replacement for a mature filter engine yet.",
            "Acker Protection", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var settings = new SettingsWindow { Owner = this };
        settings.ShowDialog();
    }

    private const string HomePage = """
<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Acker</title><style>
*{box-sizing:border-box}body{margin:0;background:#10151e;color:#f2f5f9;font:15px Segoe UI,Arial;min-height:100vh;display:grid;place-items:center}
main{width:min(680px,90vw);margin-top:-7vh;text-align:center}.mark{width:74px;height:74px;border-radius:24px;background:#26313e;color:#a7b5ff;display:grid;place-items:center;font-size:48px;font-weight:300;margin:auto;box-shadow:0 12px 45px #8b9dff20}
h1{font-size:39px;font-weight:300;letter-spacing:-1.5px;margin:22px 0 5px}p{color:#9aa8b8;margin:0 0 30px}.hint{font-size:12px;color:#8995a5;margin-top:18px}
</style></head><body><main><div class="mark">A</div><h1>A quieter place for the web.</h1><p>Search, discover, and browse with less noise.</p><div class="hint">Press Ctrl + L to search or enter a website address.</div></main></body></html>
""";

    private static string ErrorPage(string title, string detail) =>
        $"<html><body style='background:#10151e;color:#f2f5f9;font:16px Segoe UI;padding:50px'><h2>{System.Net.WebUtility.HtmlEncode(title)}</h2><p style='color:#9aa8b8'>{System.Net.WebUtility.HtmlEncode(detail)}</p></body></html>";
}