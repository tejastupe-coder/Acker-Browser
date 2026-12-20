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
    }

    private async Task CreateTabAsync(string address)
    {
        var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(17, 19, 24) };
        var tab = new TabItem { Header = "New tab", Tag = view };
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
                Dispatcher.Invoke(() => AddressBox.Text = e.Uri);
            };
            core.NavigationCompleted += (_, _) => Dispatcher.Invoke(UpdateNavigationState);
            core.DocumentTitleChanged += (_, _) => Dispatcher.Invoke(() =>
            {
                tab.Header = string.IsNullOrWhiteSpace(core.DocumentTitle) ? "New tab" : TrimTitle(core.DocumentTitle);
            });

            if (address == "acker://home")
                view.NavigateToString(HomePage);
            else
                Navigate(view, address);
        }
        catch (Exception ex)
        {
            tab.Header = "Startup error";
            view.NavigateToString(ErrorPage("Acker couldn't initialize the browser engine.", ex.Message));
        }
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

        view.CoreWebView2?.Navigate("https://www.google.com/search?q=" + Uri.EscapeDataString(value));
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
        else
        {
            AddressBox.Text = "";
        }
    }

    private void UpdateNavigationState()
    {
        if (ActiveView?.CoreWebView2 is { } core)
            AddressBox.Text = core.Source;
        BlockCountText.Text = $"Requests blocked: {_adBlocker.BlockedCount}";
    }

    private void Protection_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            $"Acker's starter tracker filter is active.\n\nRequests blocked this session: {_adBlocker.BlockedCount}\n\nThis early denylist is not a replacement for a mature filter engine yet.",
            "Acker Protection", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "Acker Browser settings are being built.\n\nCurrent defaults:\n• Password saving: off\n• Autofill: off\n• Built-in request filtering: on\n• Browser data: stored locally on this PC",
            "Acker Settings", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private const string HomePage = """
<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Acker</title><style>
*{box-sizing:border-box}body{margin:0;background:#111318;color:#f2f4fa;font:15px Segoe UI,Arial;min-height:100vh;display:grid;place-items:center}
main{width:min(680px,90vw);margin-top:-7vh}.mark{width:54px;height:54px;border-radius:17px;background:#8b9dff;color:#111522;display:grid;place-items:center;font-size:32px;font-weight:800;box-shadow:0 12px 45px #8b9dff30}
h1{font-size:42px;letter-spacing:-2px;margin:20px 0 5px}p{color:#9299aa;margin:0 0 30px}.hint{font-size:12px;color:#727b8e;margin-top:18px}
</style></head><body><main><div class="mark">A</div><h1>Browse without the noise.</h1><p>A quieter, more private place for the web.</p><div class="hint">Enter a website or search in the address bar above.</div></main></body></html>
""";

    private static string ErrorPage(string title, string detail) =>
        $"<html><body style='background:#111318;color:#f2f4fa;font:16px Segoe UI;padding:50px'><h2>{System.Net.WebUtility.HtmlEncode(title)}</h2><p style='color:#9299aa'>{System.Net.WebUtility.HtmlEncode(detail)}</p></body></html>";
}