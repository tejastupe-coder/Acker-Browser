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
<html lang="en">
<head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Acker</title>
<style>
*{box-sizing:border-box}body{margin:0;min-height:100vh;display:grid;place-items:center;overflow:auto;background:radial-gradient(ellipse at 18% 5%,#37305c66,transparent 42%),radial-gradient(ellipse at 90% 95%,#12514b55,transparent 42%),#10151e;color:#f3f5fa;font:15px 'Segoe UI',Arial}
main{text-align:center;width:min(620px,90vw);padding:50px 0 70px}.logo{width:104px;height:104px;border-radius:31px;border:1px solid #ffffff24;background:linear-gradient(145deg,#ffffff1b,#ffffff05);box-shadow:0 22px 70px #0006,inset 0 1px #ffffff25;display:grid;place-items:center;margin:auto;backdrop-filter:blur(22px)}
.logo svg{width:76px;height:76px;filter:drop-shadow(0 8px 18px #a99bff44)}
h1{font-size:42px;font-weight:350;letter-spacing:-1.8px;margin:22px 0 6px}p{color:#9aa8b8;font-size:14px;letter-spacing:.15px;margin:0}
.search{height:54px;margin:32px auto 25px;display:flex;align-items:center;gap:12px;padding:0 19px;border:1px solid #ffffff20;border-radius:28px;background:linear-gradient(110deg,#ffffff13,#ffffff08);box-shadow:0 12px 35px #0003,inset 0 1px #ffffff12;backdrop-filter:blur(22px);max-width:560px}
.search svg{width:19px;height:19px;stroke:#9aa8b8;fill:none;stroke-width:1.8;flex:none}.search input{flex:1;min-width:0;background:transparent;border:0;outline:0;color:#f3f5fa;font:14px 'Segoe UI';user-select:text}.search input::placeholder{color:#929eae}.search button{border:0;border-radius:20px;padding:8px 13px;background:#a99bff;color:#171523;font:600 12px 'Segoe UI';cursor:pointer}
.shortcuts{display:flex;justify-content:center;gap:14px;flex-wrap:wrap;margin:22px auto 0}.shortcut{width:84px;display:flex;flex-direction:column;align-items:center;gap:9px;text-decoration:none;color:#aeb8c7;font-size:11px}.shortcut:hover{color:#fff}.tile{width:48px;height:48px;border-radius:17px;border:1px solid #ffffff19;background:#ffffff0b;display:grid;place-items:center;color:#c4bbff;font-size:18px;transition:.18s}.shortcut:hover .tile{transform:translateY(-3px);background:#ffffff16;border-color:#ffffff30}
.tip{display:inline-flex;align-items:center;gap:8px;margin-top:43px;padding:11px 17px;border:1px solid #ffffff16;border-radius:30px;background:#ffffff08;color:#9da9b9;font-size:11px}
.key{padding:3px 7px;border-radius:6px;background:#ffffff12;border:1px solid #ffffff18;color:#d8deea}
</style>
</head>
<body>
<main>
<div class="logo"><svg viewBox="0 0 100 100" fill="none" xmlns="http://www.w3.org/2000/svg"><defs><linearGradient id="a" x1="18" y1="82" x2="72" y2="12" gradientUnits="userSpaceOnUse"><stop stop-color="#67D9C7"/><stop offset=".52" stop-color="#8BBAFF"/><stop offset="1" stop-color="#B8A6FF"/></linearGradient><linearGradient id="b" x1="47" y1="58" x2="87" y2="90" gradientUnits="userSpaceOnUse"><stop stop-color="#8BBAFF"/><stop offset="1" stop-color="#C4A4FF"/></linearGradient></defs><path d="M13 82 48 14 58 33 32 82H13Z" fill="url(#a)"/><path d="m51 54 17-9 21 37H67L51 54Z" fill="url(#b)"/><path d="m43 67 35-20-9 14-26 6Z" fill="#D8E0FF" fill-opacity=".8"/></svg></div>
<h1>Acker</h1><p>A quieter place for the web.</p>
<form class="search" action="https://duckduckgo.com/" method="get"><svg viewBox="0 0 24 24"><circle cx="11" cy="11" r="7"/><path d="m16 16 4 4"/></svg><input name="q" autofocus autocomplete="off" placeholder="Search the web with DuckDuckGo…"><button type="submit">Search</button></form>
<div class="shortcuts">
<a class="shortcut" href="https://www.youtube.com"><span class="tile">▶</span><span>YouTube</span></a>
<a class="shortcut" href="https://github.com"><span class="tile">⌘</span><span>GitHub</span></a>
<a class="shortcut" href="https://www.wikipedia.org"><span class="tile">W</span><span>Wikipedia</span></a>
<a class="shortcut" href="https://mail.google.com"><span class="tile">✉</span><span>Gmail</span></a>
<a class="shortcut" href="https://www.reddit.com"><span class="tile">◉</span><span>Reddit</span></a>
</div>
<div class="tip"><span class="key">Ctrl</span> + <span class="key">L</span><span>to focus the address bar</span></div>
</main>
</body>
</html>
""";

    private const string ShellHtml = """
<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<style>
:root{color-scheme:dark;--bg:#10151e;--panel:rgba(25,33,45,.91);--surface:rgba(255,255,255,.065);--surface2:rgba(255,255,255,.105);--line:rgba(255,255,255,.105);--text:#edf1f7;--muted:#929eae;--accent:#a99bff;--green:#78d9b2}
*{box-sizing:border-box}html,body{margin:0;width:100%;height:126px;overflow:hidden;background:var(--bg);font:13px 'Segoe UI',Arial,sans-serif;color:var(--text);user-select:none}
body{background:linear-gradient(115deg,rgba(80,66,125,.10),transparent 35%,rgba(34,111,104,.09)),var(--bg);border-bottom:1px solid var(--line)}
#top{height:55px;display:flex;align-items:center;padding:7px 13px 4px;gap:10px;background:rgba(21,28,39,.55);border-bottom:1px solid rgba(255,255,255,.055)}
.brand{height:34px;display:flex;align-items:center;gap:8px;padding:0 13px;border-radius:20px;background:var(--surface);border:1px solid var(--line);font-size:11px;font-weight:750;letter-spacing:1.2px;flex:none}
.brandmark{width:8px;height:8px;border-radius:50%;background:#63d6a1;box-shadow:0 0 12px #63d6a177}
#tabs{display:flex;align-items:center;gap:7px;min-width:0;flex:1;height:100%;overflow:hidden}
.tab{height:34px;min-width:115px;max-width:210px;flex:1;display:flex;align-items:center;gap:9px;padding:0 11px;border-radius:18px;background:var(--surface);border:1px solid transparent;color:var(--muted);cursor:pointer;transition:.16s ease}
.tab:hover{background:var(--surface2);color:var(--text)}.tab.active{background:rgba(255,255,255,.13);border-color:var(--line);color:var(--text);box-shadow:inset 0 1px rgba(255,255,255,.08)}
.favicon{width:17px;height:17px;display:grid;place-items:center;flex:none;color:var(--accent)}.favicon svg{width:16px;height:16px}
.tabtitle{overflow:hidden;text-overflow:ellipsis;white-space:nowrap;flex:1;font-size:12px}
.close{width:19px;height:19px;border-radius:50%;display:grid;place-items:center;color:var(--muted);font-size:15px;opacity:.0;flex:none}.tab:hover .close,.tab.active .close{opacity:.8}.close:hover{background:var(--surface2);color:var(--text)}
.iconbtn{width:36px;height:34px;border:0;border-radius:12px;background:transparent;color:var(--muted);display:grid;place-items:center;cursor:pointer;flex:none;transition:.15s}.iconbtn:hover{background:var(--surface2);color:var(--text)}.iconbtn svg{width:18px;height:18px;stroke:currentColor;fill:none;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
#toolbar{height:71px;display:flex;align-items:center;gap:5px;padding:8px 14px 11px}
.nav{width:34px;height:36px;border:0;border-radius:11px;background:transparent;color:var(--muted);display:grid;place-items:center;cursor:pointer}.nav:hover{background:var(--surface2);color:var(--text)}.nav svg{width:19px;height:19px;stroke:currentColor;fill:none;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
#addresswrap{height:42px;display:flex;align-items:center;gap:10px;flex:1;max-width:760px;margin:0 auto 0  min(8vw,105px);padding:0 14px;border-radius:24px;background:linear-gradient(110deg,rgba(255,255,255,.105),rgba(255,255,255,.065));border:1px solid rgba(255,255,255,.13);box-shadow:0 8px 24px #0002,inset 0 1px rgba(255,255,255,.08);backdrop-filter:blur(24px);transition:.18s}
#addresswrap:focus-within{border-color:color-mix(in srgb,var(--accent) 65%,transparent);box-shadow:0 0 0 3px color-mix(in srgb,var(--accent) 13%,transparent),0 8px 24px #0002}
#addresswrap svg{width:18px;height:18px;stroke:var(--muted);fill:none;stroke-width:1.8;flex:none}
#address{flex:1;min-width:0;background:transparent;border:0;outline:0;color:var(--text);font:13px 'Segoe UI',Arial;user-select:text}#address::placeholder{color:#9aa5b5}
#shield{display:flex;align-items:center;gap:6px;padding:7px 11px;border-radius:18px;background:rgba(80,190,145,.12);color:var(--green);font-size:11px;white-space:nowrap}
#right{display:flex;align-items:center;gap:3px;margin-left:8px}
#stats{font-size:11px;color:var(--muted);padding:9px 12px;border:1px solid var(--line);border-radius:18px;white-space:nowrap;background:var(--surface)}
#menu{position:absolute;z-index:20;right:14px;top:48px;width:244px;padding:9px;border-radius:17px;background:rgba(25,32,44,.97);border:1px solid var(--line);box-shadow:0 18px 50px #0008;backdrop-filter:blur(28px);display:none}
#menu.open{display:block;animation:pop .14s ease-out}@keyframes pop{from{opacity:0;transform:translateY(-5px)}to{opacity:1;transform:none}}
.menuhead{font-size:10px;color:var(--muted);letter-spacing:1px;font-weight:700;padding:9px 9px 7px}
.option{width:100%;display:flex;align-items:center;justify-content:space-between;padding:10px 9px;border:0;border-radius:9px;background:transparent;color:var(--text);font:12px 'Segoe UI';cursor:pointer;text-align:left}.option:hover{background:var(--surface2)}
select{background:#252e3b;color:var(--text);border:1px solid var(--line);border-radius:8px;padding:5px 7px;font:11px 'Segoe UI';outline:0}
.swatches{display:flex;gap:9px;padding:7px 9px 11px}.swatch{width:20px;height:20px;border:2px solid transparent;border-radius:50%;cursor:pointer}.swatch.selected{outline:2px solid var(--text);outline-offset:3px}
@media(max-width:900px){#stats{display:none}#addresswrap{margin-left:12px}.brand{padding:0 9px}.tab{min-width:75px}.tabtitle{font-size:11px}}
</style></head>
<body>
<div id="top">
 <div class="brand"><span class="brandmark"></span>ACKER</div>
 <div id="tabs"></div>
 <button class="iconbtn" title="New tab (Ctrl+T)" onclick="send('newTab')" style="font-size:22px">＋</button>
</div>
<div id="toolbar">
 <button class="nav" title="Back" onclick="send('back')"><svg viewBox="0 0 24 24"><path d="m15 18-6-6 6-6M9 12h12"/></svg></button>
 <button class="nav" title="Forward" onclick="send('forward')"><svg viewBox="0 0 24 24"><path d="m9 18 6-6-6-6m6 6H3"/></svg></button>
 <button class="nav" title="Reload" onclick="send('reload')"><svg viewBox="0 0 24 24"><path d="M20 7v5h-5M4 17v-5h5"/><path d="M5.5 9A7 7 0 0 1 18 6l2 6M4 12l2 6a7 7 0 0 0 12.5-3"/></svg></button>
 <button class="nav" title="Home" onclick="send('home')"><svg viewBox="0 0 24 24"><path d="m3 10 9-7 9 7v10a1 1 0 0 1-1 1h-6v-7h-4v7H4a1 1 0 0 1-1-1z"/></svg></button>
 <div id="addresswrap">
  <svg viewBox="0 0 24 24"><circle cx="11" cy="11" r="7"/><path d="m16 16 4 4"/></svg>
  <input id="address" spellcheck="false" autocomplete="off" placeholder="Search, type URL, or command… (Ctrl+K)" />
  <span id="shield"><svg viewBox="0 0 24 24" style="width:14px;height:14px;stroke:currentColor"><path d="M12 3 20 6v5c0 5-3.5 8-8 10-4.5-2-8-5-8-10V6z"/><path d="m8.5 12 2.2 2.2 4.8-5"/></svg> SHIELD</span>
 </div>
 <div id="right">
  <button class="iconbtn" title="Privacy protection" onclick="alert('Acker starter filter is active. This is an early denylist, not a complete tracking protection engine.')"><svg viewBox="0 0 24 24"><path d="M12 3 20 6v5c0 5-3.5 8-8 10-4.5-2-8-5-8-10V6z"/><path d="m8.5 12 2.2 2.2 4.8-5"/></svg></button>
  <button class="iconbtn" title="Settings and themes" onclick="toggleMenu()"><svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="3"/><path d="m19.4 15 .1.1 1.4 1.1-1.4 2.4-1.7-.7a8 8 0 0 1-1.8 1l-.3 1.8h-2.8l-.3-1.8a8 8 0 0 1-1.8-1l-1.7.7-1.4-2.4L7.1 15a8 8 0 0 1 0-2l-1.4-1.1 1.4-2.4 1.7.7a8 8 0 0 1 1.8-1l.3-1.8h2.8l.3 1.8a8 8 0 0 1 1.8 1l1.7-.7 1.4 2.4-1.4 1.1a8 8 0 0 1-.1 2z"/></svg></button>
  <div id="stats">0 requests blocked</div>
 </div>
</div>
<div id="menu">
 <div class="menuhead">APPEARANCE</div>
 <div class="option"><span>Color theme</span><select id="theme" onchange="send('theme',this.value)"><option value="midnight">Midnight</option><option value="graphite">Graphite</option><option value="amoled">AMOLED</option><option value="light">Light</option></select></div>
 <div class="option"><span>Accent color</span><span style="color:var(--muted)">Choose below</span></div>
 <div class="swatches">
  <button class="swatch" style="background:#a99bff" data-accent="violet" title="Violet" onclick="accent('violet')"></button>
  <button class="swatch" style="background:#8bbaff" data-accent="blue" title="Blue" onclick="accent('blue')"></button>
  <button class="swatch" style="background:#67d9c7" data-accent="teal" title="Teal" onclick="accent('teal')"></button>
  <button class="swatch" style="background:#f09ab8" data-accent="rose" title="Rose" onclick="accent('rose')"></button>
  <button class="swatch" style="background:#e9be78" data-accent="amber" title="Amber" onclick="accent('amber')"></button>
  <button class="swatch" style="background:#91d7a7" data-accent="green" title="Green" onclick="accent('green')"></button>
 </div>
 <div class="menuhead">BROWSER</div>
 <button class="option" onclick="send('newTab');toggleMenu()">New tab <span>Ctrl + T</span></button>
 <button class="option" onclick="send('home');toggleMenu()">Home page</button>
</div>
<script>
const $=id=>document.getElementById(id);
function send(type,value){if(window.chrome&&chrome.webview)chrome.webview.postMessage({type,value});}
$('address').addEventListener('keydown',e=>{if(e.key==='Enter'){send('navigate',$('address').value);$('address').blur();}});
function toggleMenu(){$('menu').classList.toggle('open')}
document.addEventListener('click',e=>{if(!$('menu').contains(e.target)&&!e.target.closest('[title="Settings and themes"]'))$('menu').classList.remove('open')});
function accent(name){send('accent',name)}
const colors={violet:'#a99bff',blue:'#8bbaff',teal:'#67d9c7',rose:'#f09ab8',amber:'#e9be78',green:'#91d7a7'};
window.ackerReceive=data=>{
 if(data.type==='theme'){
  $('theme').value=data.theme;
  document.documentElement.style.setProperty('--accent',colors[data.accent]||colors.violet);
  document.querySelectorAll('.swatch').forEach(x=>x.classList.toggle('selected',x.dataset.accent===data.accent));
  const light=data.theme==='light';
  const amoled=data.theme==='amoled';
  const graphite=data.theme==='graphite';
  const root=document.documentElement;
  root.style.setProperty('--bg',light?'#edf1f6':amoled?'#050608':graphite?'#17191f':'#10151e');
  root.style.setProperty('--panel',light?'rgba(255,255,255,.94)':graphite?'rgba(32,35,43,.94)':'rgba(25,33,45,.91)');
  root.style.setProperty('--surface',light?'rgba(20,30,45,.06)':'rgba(255,255,255,.065)');
  root.style.setProperty('--surface2',light?'rgba(20,30,45,.11)':'rgba(255,255,255,.105)');
  root.style.setProperty('--line',light?'rgba(20,30,45,.13)':'rgba(255,255,255,.105)');
  root.style.setProperty('--text',light?'#1b2430':'#edf1f7');
  root.style.setProperty('--muted',light?'#667386':'#929eae');
  document.body.style.background=light?'linear-gradient(115deg,#dfe6f4,#edf1f6 55%,#dcece8)':'linear-gradient(115deg,rgba(80,66,125,.10),transparent 35%,rgba(34,111,104,.09),var(--bg))';
 }
 if(data.type==='state'){
  $('tabs').innerHTML='';
  (data.tabs||[]).forEach(t=>{
   const el=document.createElement('div');el.className='tab'+(t.id===data.active?' active':'');
   const icon=document.createElement('span');icon.className='favicon';icon.innerHTML='<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7"><circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18"/></svg>';
   const title=document.createElement('span');title.className='tabtitle';title.textContent=t.title||'New tab';
   const close=document.createElement('span');close.className='close';close.textContent='×';close.title='Close tab';
   close.onclick=e=>{e.stopPropagation();send('closeTab',t.id)};
   el.append(icon,title,close);el.onclick=()=>send('selectTab',t.id);$('tabs').append(el);
  });
  $('address').value=data.address&&data.address!=='about:blank'?data.address:'';
  $('stats').textContent=(data.blocked||0).toLocaleString()+' requests blocked';
 }
};
</script></body></html>
""";
}