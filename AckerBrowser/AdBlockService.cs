using Microsoft.Web.WebView2.Core;

namespace AckerBrowser;

public sealed class AdBlockService
{
    // Starter denylist. A production release must use maintained filter lists,
    // update them securely, and provide transparent per-site controls.
    private static readonly string[] BlockedHosts =
    [
        "doubleclick.net",
        "googlesyndication.com",
        "googleadservices.com",
        "adservice.google.com",
        "adnxs.com",
        "adsrvr.org",
        " تبلیغات.ir",
        "scorecardresearch.com",
        "adform.net",
        " taboola.com",
        "outbrain.com",
        "criteo.com",
        "amazon-adsystem.com",
        "googletagmanager.com"
    ];

    private long _blockedCount;
    public long BlockedCount => Interlocked.Read(ref _blockedCount);

    public void HandleRequest(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)) return;
        var host = uri.Host;

        if (!BlockedHosts.Any(domain =>
                host.Equals(domain.Trim(), StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + domain.Trim(), StringComparison.OrdinalIgnoreCase)))
            return;

        Interlocked.Increment(ref _blockedCount);
        e.Response = core.Environment.CreateWebResourceResponse(
            null, 204, "Blocked by Acker", "Content-Type: text/plain");
    }
}