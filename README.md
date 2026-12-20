# Acker Browser

Acker is an experimental Windows desktop browser focused on privacy, a polished interface, fast browsing, and practical resource use.

> **Status: early development.** This repository is a starter application, not yet a secure daily-driver browser. The current ad/tracker filter is a small demonstration denylist. Do not rely on it as comprehensive protection.

## Current foundation

- C# / WPF desktop application for Windows.
- Microsoft Edge WebView2 runtime for Chromium-based page rendering.
- Custom HTML/CSS/JavaScript browser chrome hosted in WebView2, with SVG controls and glass-inspired styling.
- Multiple tabs with independent WebView2 controls.
- Midnight, Graphite, AMOLED, and Light themes.
- Six accent colors, saved locally between sessions.
- Address/search bar, back/forward/reload/home controls, tab close and keyboard shortcuts.
- HTTPS navigation and rejection of non-HTTP(S) top-level navigation.
- Password autosave and general autofill disabled by default.
- Starter request-blocking service.
- Browser profile and preferences stored locally in the current Windows user profile.

## Requirements

- Windows 10 or Windows 11.
- .NET 8 SDK.
- Microsoft Edge WebView2 Runtime (Evergreen).

## Run locally

1. Install the .NET 8 SDK and WebView2 Runtime.
2. Clone or download this repository.
3. Open PowerShell in the extracted repository folder and run:

```powershell
dotnet restore .\AckerBrowser\AckerBrowser.csproj
dotnet run --project .\AckerBrowser\AckerBrowser.csproj
```

## Security direction

Security is a release requirement, not a marketing label. Before Acker is suitable for sensitive daily browsing, the project needs:

- A maintained, automatically updated Chromium/WebView2 runtime.
- A real filter-list engine with signed/verified list updates and per-site controls.
- Clear permission prompts and persistent permission management.
- Safe download handling and download reputation checks.
- Cookie, site-data, history, and profile controls.
- Strong isolation between sites and safe handling of external protocols.
- Security-focused tests, dependency scanning, and a vulnerability reporting process.
- A documented privacy policy and a clear explanation of what data stays local.

Acker currently does not implement all of these protections. Do not enter sensitive credentials into this development build.

## Roadmap

1. **Experience:** settings, bookmarks, downloads, history, vertical tabs, shortcuts, and polished new-tab page.
2. **Privacy:** mature content filtering, tracker controls, cookie/site permissions, private sessions, and clear privacy indicators.
3. **Security:** safe downloads, protocol handling, secure defaults, dependency/update checks, and threat-model review.
4. **Performance:** startup and navigation benchmarks, memory profiling, background-tab suspension, and regression tests.

## Design principles

- No hidden telemetry.
- No dark patterns or forced search-provider choices.
- Security and compatibility take priority over arbitrary RAM targets.
- Performance claims must be backed by repeatable measurements.
- Browser engine updates must never be sacrificed for cosmetic customization.

## License

A license has not yet been selected. Until one is added, standard copyright restrictions apply.
