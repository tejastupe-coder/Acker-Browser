using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AckerBrowser;

public partial class MainWindow : Window
{
    private readonly string _userDataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AckerBrowser", "User Data");
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AckerBrowser", "settings.json");
    private readonly AdBlockService _adBlocker = new();
    private readonly List<BrowserTab> _tabs = [];
    private CoreWebView2Environment? _environment;
    private BrowserTab? _activeTab;
    private string _theme = "midnight";
    private string _accent = "violet";
    private bool _shellReady;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_userDataFolder);
            LoadPreferences();
            _environment = await CoreWebView2Environment.CreateAsync(null, _userDataFolder);
            await ChromeView.EnsureCoreWebView2Async(_environment);
            ChromeView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            ChromeView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            ChromeView.CoreWebView2.WebMessageReceived += Shell_WebMessageReceived;
            var shellLoaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnShellNavigationCompleted(object? s, CoreWebView2NavigationCompletedEventArgs args)
            {
                ChromeView.CoreWebView2.NavigationCompleted -= OnShellNavigationCompleted;
                if (args.IsSuccess) shellLoaded.TrySetResult(true);
                else shellLoaded.TrySetException(new InvalidOperationException($"Browser toolbar failed to load: {args.WebErrorStatus}"));
            }
            ChromeView.CoreWebView2.NavigationCompleted += OnShellNavigationCompleted;
            ChromeView.NavigateToString(ShellHtml);
            await shellLoaded.Task.WaitAsync(TimeSpan.FromSeconds(20));
            _shellReady = true;
            SendTheme();
            await CreateTabAsync();
            SendState();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Acker couldn't start its interface.\n\n{ex.Message}", "Acker startup error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LoadPreferences()
    {
        try
        {
            if (!File.Exists(_settingsPath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(_settingsPath));
            if (doc.RootElement.TryGetProperty("theme", out var theme)) _theme = theme.GetString() ?? "midnight";
            if (doc.RootElement.TryGetProperty("accent", out var accent)) _accent = accent.GetString() ?? "violet";
        }
        catch { }
    }

    private void SavePreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new { theme = _theme, accent = _accent }));
        }
        catch { }
    }

    private async Task CreateTabAsync(string? address = null)
    {
        if (_environment is null) return;
        var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(16, 21, 30) };
        var tab = new BrowserTab(Guid.NewGuid().ToString("N"), view);
        _tabs.Add(tab);

        try
        {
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
            core.WebResourceRequested += (_, args) => _adBlocker.HandleRequest(core, args);
            core.NavigationStarting += (_, args) =>
            {
                // NavigateToString uses about:blank internally for Acker's own new-tab page.
                // Permit that internal document, while keeping external top-level navigation HTTP(S)-only.
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps &&
                     !uri.AbsoluteUri.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase)))
                {
                    args.Cancel = true;
                    return;
                }
                Dispatcher.Invoke(() => { if (_activeTab == tab) SendState(); });
            };
            core.NavigationCompleted += (_, _) => Dispatcher.Invoke(SendState);
            core.DocumentTitleChanged += (_, _) => Dispatcher.Invoke(() =>
            {
                tab.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) || core.DocumentTitle == "Acker"
                    ? "New tab" : TrimTitle(core.DocumentTitle);
                SendState();
            });
            core.SourceChanged += (_, _) => Dispatcher.Invoke(() => { if (_activeTab == tab) SendState(); });
        }
        catch (Exception ex)
        {
            tab.Title = "Browser error";
            view.NavigateToString($"<html><body style='background:#10151e;color:white;font:16px Segoe UI;padding:40px'>Browser engine error: {System.Net.WebUtility.HtmlEncode(ex.Message)}</body></html>");
        }

        SelectTab(tab);
        if (!string.IsNullOrWhiteSpace(address)) Navigate(tab, address);
        else ShowHome(tab);
    }

    private void SelectTab(BrowserTab tab)
    {
        if (!_tabs.Contains(tab)) return;
        _activeTab = tab;
        BrowserHost.Children.Clear();
        BrowserHost.Children.Add(tab.View);
        SendState();
    }

    private void CloseTab(string id)
    {
        var tab = _tabs.FirstOrDefault(x => x.Id == id);
        if (tab is null) return;
        var index = _tabs.IndexOf(tab);
        _tabs.Remove(tab);
        BrowserHost.Children.Remove(tab.View);
        tab.View.Dispose();
        if (_tabs.Count == 0) _ = CreateTabAsync();
        else SelectTab(_tabs[Math.Clamp(index - 1, 0, _tabs.Count - 1)]);
    }

    private void ShowHome(BrowserTab tab)
    {
        tab.Title = "New tab";
        tab.View.NavigateToString(HomeHtml);
        SendState();
    }

    private static string TrimTitle(string value) => value.Length > 26 ? value[..26] + "…" : value;

    private void Navigate(BrowserTab tab, string input)
    {
        var value = input.Trim();
        if (string.IsNullOrWhiteSpace(value)) return;
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            tab.View.CoreWebView2?.Navigate(uri.AbsoluteUri);
            return;
        }
        if (!value.Contains(' ') && value.Contains('.') &&
            !value.Contains("://", StringComparison.Ordinal))
        {
            tab.View.CoreWebView2?.Navigate("https://" + value);
            return;
        }
        tab.View.CoreWebView2?.Navigate("https://duckduckgo.com/?q=" + Uri.EscapeDataString(value));
    }

    private void Shell_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            var type = root.GetProperty("type").GetString();
            var value = root.TryGetProperty("value", out var v) ? v.GetString() : null;
            switch (type)
            {
                case "navigate":
                    if (_activeTab is not null && value is not null) Navigate(_activeTab, value);
                    break;
                case "newTab": _ = CreateTabAsync(); break;
                case "windowMinimize": WindowState = WindowState.Minimized; break;
                case "windowToggleMaximize": WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; break;
                case "windowClose": Close(); break;
                case "windowDrag":
                    if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
                    try { DragMove(); } catch { }
                    break;
                case "closeTab": if (value is not null) CloseTab(value); break;
                case "selectTab":
                    var selected = _tabs.FirstOrDefault(x => x.Id == value);
                    if (selected is not null) SelectTab(selected);
                    break;
                case "back": if (_activeTab?.View.CoreWebView2?.CanGoBack == true) _activeTab.View.CoreWebView2.GoBack(); break;
                case "forward": if (_activeTab?.View.CoreWebView2?.CanGoForward == true) _activeTab.View.CoreWebView2.GoForward(); break;
                case "reload": _activeTab?.View.CoreWebView2?.Reload(); break;
                case "home": if (_activeTab is not null) ShowHome(_activeTab); break;
                case "theme":
                    if (value is not null && new[] { "midnight", "graphite", "light", "amoled" }.Contains(value)) _theme = value;
                    SavePreferences(); SendTheme();
                    break;
                case "accent":
                    if (value is not null && new[] { "violet", "blue", "teal", "rose", "amber", "green" }.Contains(value)) _accent = value;
                    SavePreferences(); SendTheme();
                    break;
            }
        }
        catch { }
    }

    private void SendTheme()
    {
        if (!_shellReady) return;
        var payload = JsonSerializer.Serialize(new { type = "theme", theme = _theme, accent = _accent });
        _ = ChromeView.CoreWebView2.ExecuteScriptAsync($"window.ackerReceive({payload})");
    }

    private void SendState()
    {
        if (!_shellReady) return;
        var tabs = _tabs.Select(t => new { id = t.Id, title = t.Title }).ToArray();
        var payload = JsonSerializer.Serialize(new
        {
            type = "state", tabs, active = _activeTab?.Id,
            address = _activeTab?.View.CoreWebView2?.Source ?? "",
            blocked = _adBlocker.BlockedCount
        });
        _ = ChromeView.CoreWebView2.ExecuteScriptAsync($"window.ackerReceive({payload})");
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (e.Key == Key.L || e.Key == Key.K)
        {
            _ = ChromeView.CoreWebView2?.ExecuteScriptAsync("document.getElementById('address').focus();document.getElementById('address').select();");
            e.Handled = true;
        }
        else if (e.Key == Key.T) { _ = CreateTabAsync(); e.Handled = true; }
        else if (e.Key == Key.W && _activeTab is not null) { CloseTab(_activeTab.Id); e.Handled = true; }
        else if (e.Key == Key.R) { _activeTab?.View.CoreWebView2?.Reload(); e.Handled = true; }
    }

    private sealed class BrowserTab(string id, WebView2 view)
    {
        public string Id { get; } = id;
        public WebView2 View { get; } = view;
        public string Title { get; set; } = "New tab";
    }

    private const string HomeHtml = """
<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Acker</title>
<style>
*{box-sizing:border-box}html,body{margin:0;width:100%;height:100%;overflow:hidden}
body{font:13px 'Segoe UI',Arial,sans-serif;color:#e8edf5;background:radial-gradient(ellipse at 13% 5%,rgba(65,53,111,.34),transparent 43%),radial-gradient(ellipse at 94% 96%,rgba(18,91,82,.30),transparent 44%),linear-gradient(120deg,#111722,#0b151b 68%,#0d2022)}
main{position:relative;width:100%;height:100%;display:grid;place-items:center}
.center{display:flex;flex-direction:column;align-items:center;transform:translateY(-2px)}
.logo{width:124px;height:124px;display:grid;place-items:center}
.logo svg{width:124px;height:124px;filter:drop-shadow(0 8px 22px rgba(105,204,195,.12))}
.hint{margin-top:14px;padding:10px 17px;border:1px solid rgba(255,255,255,.10);border-radius:24px;background:linear-gradient(110deg,rgba(255,255,255,.075),rgba(255,255,255,.035));box-shadow:inset 0 1px rgba(255,255,255,.05);color:#9ba7b7;font-size:12px;letter-spacing:.1px}
kbd{font:11px 'Segoe UI';padding:3px 7px;margin:0 3px;border-radius:6px;background:rgba(255,255,255,.09);border:1px solid rgba(255,255,255,.10);color:#c8d0dc}
.status{position:absolute;bottom:16px;left:50%;transform:translateX(-50%);white-space:nowrap;padding:10px 17px;border:1px solid rgba(255,255,255,.10);border-radius:24px;background:linear-gradient(110deg,rgba(255,255,255,.075),rgba(255,255,255,.035));box-shadow:inset 0 1px rgba(255,255,255,.05);color:#9aa6b5;font-size:11px;letter-spacing:.1px}
.spark{position:absolute;right:4.3%;bottom:7.2%;width:52px;height:52px;opacity:.66}
@media(max-height:520px){.logo,.logo svg{width:90px;height:90px}.hint{margin-top:6px}.status{bottom:7px}}
</style></head><body>
<main>
 <div class="center">
  <div class="logo"><svg viewBox="0 0 120 120" fill="none" xmlns="http://www.w3.org/2000/svg">
   <defs><linearGradient id="a" x1="20" y1="100" x2="84" y2="13" gradientUnits="userSpaceOnUse"><stop stop-color="#54BDAF"/><stop offset=".48" stop-color="#82BFC5"/><stop offset="1" stop-color="#A7A8D7"/></linearGradient><linearGradient id="b" x1="73" y1="67" x2="105" y2="101" gradientUnits="userSpaceOnUse"><stop stop-color="#819DBE"/><stop offset="1" stop-color="#B6A3D5"/></linearGradient></defs>
   <path d="M13 101 58 14 71 39 37 101H13Z" fill="url(#a)"/><path d="m63 68 20-11 24 44H82L63 68Z" fill="url(#b)"/><path d="m49 83 45-26-12 17-33 9Z" fill="#D2D8E8" fill-opacity=".78"/>
  </svg></div>
  <div class="hint">Press <kbd>Ctrl+K</kbd> to browse the web</div>
 </div>
 <div class="status">Acker request filter active&nbsp; • &nbsp;WebView2 engine&nbsp; • &nbsp;Local profile</div>
 <svg class="spark" viewBox="0 0 64 64" fill="none"><path d="M32 2C37 19 45 27 62 32 45 37 37 45 32 62 27 45 19 37 2 32 19 27 27 19 32 2Z" fill="#B9C8CC"/></svg>
</main></body></html>
""";

    private const string ShellHtml = """
<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<style>
:root{color-scheme:dark;--bg:#111923;--surface:rgba(255,255,255,.055);--surface2:rgba(255,255,255,.105);--line:rgba(255,255,255,.105);--text:#e8edf5;--muted:#8995a5;--accent:#a99bff;--green:#68cda5}
*{box-sizing:border-box}html,body{margin:0;width:100%;height:110px;overflow:hidden;background:transparent;color:var(--text);font:13px 'Segoe UI',Arial,sans-serif;user-select:none}
body{background:linear-gradient(112deg,rgba(74,61,116,.17),transparent 38%,rgba(25,103,96,.12)),rgba(17,25,35,.94);border-bottom:1px solid rgba(255,255,255,.09)}
#top{height:53px;display:flex;align-items:center;padding:6px 10px 3px;gap:9px;background:rgba(25,32,44,.40);border-bottom:1px solid rgba(255,255,255,.045)}
.brand{height:33px;display:flex;align-items:center;gap:8px;padding:0 12px;border-radius:20px;background:rgba(0,0,0,.16);border:1px solid var(--line);font-size:11px;font-weight:700;letter-spacing:.7px;flex:none}
.brandmark{width:8px;height:8px;border-radius:50%;background:#5cc994;box-shadow:0 0 10px #5cc99466}
#tabs{display:flex;align-items:center;gap:7px;min-width:0;flex:1;height:100%;overflow:hidden}
.tab{height:34px;min-width:90px;max-width:220px;flex:1;display:flex;align-items:center;gap:9px;padding:0 11px;border-radius:18px;background:rgba(255,255,255,.055);border:1px solid transparent;color:var(--muted);cursor:pointer;transition:.16s}
.tab:hover{background:var(--surface2);color:var(--text)}.tab.active{background:rgba(255,255,255,.13);border-color:rgba(255,255,255,.15);color:var(--text);box-shadow:inset 0 1px rgba(255,255,255,.09)}
.favicon{width:17px;height:17px;display:grid;place-items:center;flex:none;color:var(--accent)}.favicon svg{width:16px;height:16px}.tabtitle{overflow:hidden;text-overflow:ellipsis;white-space:nowrap;flex:1;font-size:12px}
.close{width:18px;height:18px;border-radius:50%;display:grid;place-items:center;color:var(--muted);font-size:15px;opacity:0;flex:none}.tab:hover .close,.tab.active .close{opacity:.8}.close:hover{background:var(--surface2);color:var(--text)}
.iconbtn{width:33px;height:32px;border:0;border-radius:11px;background:transparent;color:var(--muted);display:grid;place-items:center;cursor:pointer;flex:none}.iconbtn:hover{background:var(--surface2);color:var(--text)}.iconbtn svg{width:17px;height:17px;stroke:currentColor;fill:none;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
#windowbuttons{display:flex;align-items:center;gap:1px;margin-left:4px;flex:none}.winbtn{width:39px;height:32px;border:0;border-radius:8px;background:transparent;color:#c5ccd6;font:17px 'Segoe UI';cursor:pointer}.winbtn:hover{background:rgba(255,255,255,.10)}.winbtn.closewin:hover{background:#c64250;color:white}
#toolbar{height:56px;display:flex;align-items:center;gap:4px;padding:6px 12px 8px}
.nav{width:31px;height:34px;border:0;border-radius:10px;background:transparent;color:var(--muted);display:grid;place-items:center;cursor:pointer}.nav:hover{background:var(--surface2);color:var(--text)}.nav svg{width:18px;height:18px;stroke:currentColor;fill:none;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
#addresswrap{height:40px;display:flex;align-items:center;gap:9px;flex:1;max-width:700px;margin:0 auto 0 clamp(10px,7vw,90px);padding:0 13px;border-radius:24px;background:linear-gradient(110deg,rgba(255,255,255,.105),rgba(255,255,255,.055));border:1px solid rgba(255,255,255,.13);box-shadow:0 7px 22px #0002,inset 0 1px rgba(255,255,255,.08);backdrop-filter:blur(22px);transition:.18s}
#addresswrap:focus-within{border-color:color-mix(in srgb,var(--accent) 65%,transparent);box-shadow:0 0 0 3px color-mix(in srgb,var(--accent) 13%,transparent),0 7px 22px #0002}
#addresswrap>svg{width:17px;height:17px;stroke:var(--muted);fill:none;stroke-width:1.8;flex:none}
#address{flex:1;min-width:0;background:transparent;border:0;outline:0;color:var(--text);font:13px 'Segoe UI';user-select:text}#address::placeholder{color:#9aa5b5}
#shield{display:flex;align-items:center;gap:5px;padding:6px 10px;border-radius:18px;background:rgba(80,190,145,.13);color:var(--green);font-size:11px;white-space:nowrap}
#right{display:flex;align-items:center;gap:2px;margin-left:7px}#stats{font-size:11px;color:var(--muted);padding:8px 11px;border:1px solid var(--line);border-radius:18px;white-space:nowrap;background:var(--surface)}
#menu{position:absolute;z-index:20;right:12px;top:47px;width:244px;padding:9px;border-radius:16px;background:rgba(25,32,44,.98);border:1px solid var(--line);box-shadow:0 18px 50px #0008;backdrop-filter:blur(26px);display:none}#menu.open{display:block}
.menuhead{font-size:10px;color:var(--muted);letter-spacing:1px;font-weight:700;padding:9px 9px 7px}.option{width:100%;display:flex;align-items:center;justify-content:space-between;padding:10px 9px;border:0;border-radius:9px;background:transparent;color:var(--text);font:12px 'Segoe UI';cursor:pointer;text-align:left}.option:hover{background:var(--surface2)}
select{background:#252e3b;color:var(--text);border:1px solid var(--line);border-radius:8px;padding:5px 7px;font:11px 'Segoe UI';outline:0}.swatches{display:flex;gap:9px;padding:7px 9px 11px}.swatch{width:19px;height:19px;border:2px solid transparent;border-radius:50%;cursor:pointer}.swatch.selected{outline:2px solid var(--text);outline-offset:3px}
@media(max-width:950px){#stats{display:none}#addresswrap{margin-left:8px}.brand{padding:0 9px}.tab{min-width:70px}.tabtitle{font-size:11px}.winbtn{width:30px}}
</style></head><body>
<div id="top">
 <div class="brand"><span class="brandmark"></span>ACKER</div><div id="tabs"></div>
 <button class="iconbtn" title="New tab (Ctrl+T)" onclick="send('newTab')" style="font-size:22px">＋</button>
 <div id="windowbuttons"><button class="winbtn" title="Minimize" onclick="send('windowMinimize')">−</button><button class="winbtn" title="Maximize" onclick="send('windowToggleMaximize')">□</button><button class="winbtn closewin" title="Close" onclick="send('windowClose')">×</button></div>
</div>
<div id="toolbar">
 <button class="nav" title="Back" onclick="send('back')"><svg viewBox="0 0 24 24"><path d="m15 18-6-6 6-6M9 12h12"/></svg></button>
 <button class="nav" title="Forward" onclick="send('forward')"><svg viewBox="0 0 24 24"><path d="m9 18 6-6-6-6m6 6H3"/></svg></button>
 <button class="nav" title="Reload" onclick="send('reload')"><svg viewBox="0 0 24 24"><path d="M20 7v5h-5M4 17v-5h5"/><path d="M5.5 9A7 7 0 0 1 18 6l2 6M4 12l2 6a7 7 0 0 0 12.5-3"/></svg></button>
 <button class="nav" title="Home" onclick="send('home')"><svg viewBox="0 0 24 24"><path d="m3 10 9-7 9 7v10a1 1 0 0 1-1 1h-6v-7h-4v7H4a1 1 0 0 1-1-1z"/></svg></button>
 <div id="addresswrap"><svg viewBox="0 0 24 24"><circle cx="11" cy="11" r="7"/><path d="m16 16 4 4"/></svg><input id="address" spellcheck="false" autocomplete="off" placeholder="Search, type URL, or command… (Ctrl+K)"/>
 <span id="shield"><svg viewBox="0 0 24 24" style="width:14px;height:14px;stroke:currentColor"><path d="M12 3 20 6v5c0 5-3.5 8-8 10-4.5-2-8-5-8-10V6z"/><path d="m8.5 12 2.2 2.2 4.8-5"/></svg>Shield Active</span></div>
 <div id="right"><button class="iconbtn" title="Reload" onclick="send('reload')"><svg viewBox="0 0 24 24"><path d="M20 7v5h-5M4 17v-5h5"/><path d="M5.5 9A7 7 0 0 1 18 6l2 6M4 12l2 6a7 7 0 0 0 12.5-3"/></svg></button>
 <button class="iconbtn" title="Extensions" onclick="toggleMenu()"><svg viewBox="0 0 24 24"><path d="M8 3h3a2 2 0 1 1 4 0h3v5a2 2 0 1 1 0 4v3h-5a2 2 0 1 1-4 0H6v-5a2 2 0 1 1 0-4h2z"/></svg></button>
 <button class="iconbtn" title="Settings and menu" onclick="toggleMenu()" style="font-size:20px">⋮</button><div id="stats">0 requests blocked</div></div>
</div>
<div id="menu"><div class="menuhead">APPEARANCE</div>
 <div class="option"><span>Color theme</span><select id="theme" onchange="send('theme',this.value)"><option value="midnight">Midnight</option><option value="graphite">Graphite</option><option value="amoled">AMOLED</option><option value="light">Light</option></select></div>
 <div class="option"><span>Accent color</span><span style="color:var(--muted)">Choose below</span></div>
 <div class="swatches"><button class="swatch" style="background:#a99bff" data-accent="violet" onclick="accent('violet')"></button><button class="swatch" style="background:#8bbaff" data-accent="blue" onclick="accent('blue')"></button><button class="swatch" style="background:#67d9c7" data-accent="teal" onclick="accent('teal')"></button><button class="swatch" style="background:#f09ab8" data-accent="rose" onclick="accent('rose')"></button><button class="swatch" style="background:#e9be78" data-accent="amber" onclick="accent('amber')"></button><button class="swatch" style="background:#91d7a7" data-accent="green" onclick="accent('green')"></button></div>
 <div class="menuhead">BROWSER</div><button class="option" onclick="send('newTab');toggleMenu()">New tab <span>Ctrl + T</span></button><button class="option" onclick="send('home');toggleMenu()">Home page</button>
</div>
<script>
const $=id=>document.getElementById(id);function send(type,value){if(window.chrome&&chrome.webview)chrome.webview.postMessage({type,value})}
$('address').addEventListener('keydown',e=>{if(e.key==='Enter'){send('navigate',$('address').value);$('address').blur()}});
function toggleMenu(){$('menu').classList.toggle('open')}document.addEventListener('click',e=>{if(!$('menu').contains(e.target)&&!e.target.closest('[title="Settings and menu"]')&&!e.target.closest('[title="Extensions"]'))$('menu').classList.remove('open')});
function accent(name){send('accent',name)}const colors={violet:'#a99bff',blue:'#8bbaff',teal:'#67d9c7',rose:'#f09ab8',amber:'#e9be78',green:'#91d7a7'};
window.ackerReceive=data=>{
 if(data.type==='theme'){ $('theme').value=data.theme;document.documentElement.style.setProperty('--accent',colors[data.accent]||colors.violet);
 document.querySelectorAll('.swatch').forEach(x=>x.classList.toggle('selected',x.dataset.accent===data.accent));
 const light=data.theme==='light',amoled=data.theme==='amoled',graphite=data.theme==='graphite',r=document.documentElement;
 r.style.setProperty('--bg',light?'#edf1f6':amoled?'#050608':graphite?'#17191f':'#111923');r.style.setProperty('--surface',light?'rgba(20,30,45,.06)':'rgba(255,255,255,.055)');r.style.setProperty('--surface2',light?'rgba(20,30,45,.11)':'rgba(255,255,255,.105)');r.style.setProperty('--line',light?'rgba(20,30,45,.13)':'rgba(255,255,255,.105)');r.style.setProperty('--text',light?'#1b2430':'#e8edf5');r.style.setProperty('--muted',light?'#667386':'#8995a5');
 document.body.style.background=light?'linear-gradient(115deg,#dfe6f4,#edf1f6 55%,#dcece8)':'linear-gradient(112deg,rgba(74,61,116,.17),transparent 38%,rgba(25,103,96,.12),var(--bg))';}
 if(data.type==='state'){$('tabs').innerHTML='';(data.tabs||[]).forEach(t=>{const el=document.createElement('div');el.className='tab'+(t.id===data.active?' active':'');const icon=document.createElement('span');icon.className='favicon';icon.innerHTML='<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7"><circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18"/></svg>';const title=document.createElement('span');title.className='tabtitle';title.textContent=t.title||'New tab';const close=document.createElement('span');close.className='close';close.textContent='×';close.onclick=e=>{e.stopPropagation();send('closeTab',t.id)};el.append(icon,title,close);el.onclick=()=>send('selectTab',t.id);$('tabs').append(el)});$('address').value=data.address&&data.address!=='about:blank'?data.address:'';$('stats').textContent=(data.blocked||0).toLocaleString()+' Requests Blocked';}
};
document.getElementById('top').addEventListener('dblclick',e=>{if(!e.target.closest('button,.tab'))send('windowToggleMaximize')});\ndocument.getElementById('top').addEventListener('mousedown',e=>{if(e.button===0&&!e.target.closest('button,.tab'))send('windowDrag')});
</script></body></html>
""";
}
