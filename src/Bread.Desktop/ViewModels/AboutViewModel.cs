namespace Bread.Desktop.ViewModels;

using System.Diagnostics;
using System.IO;
using System.Reflection;
using Bread.Core.Common;
using Bread.Desktop.Commands;

/// <summary>One credit row (reference project, 3D model or runtime dependency).</summary>
public sealed record AboutCredit(
    string Name,
    string Credit,
    string License,
    string Summary,
    string Url = "");

/// <summary>
/// View model for the About page: application name, pre-release label, build version,
/// click-only default-browser links, credits and offline third-party notices.
/// </summary>
public sealed class AboutViewModel : ObservableObject
{
    public const string AppNameValue = "Bread";
    public const string ReleaseLabelValue = "pre-release";
    public const string AuthorUrlValue = "https://github.com/atawaji";
    public const string RepositoryUrlValue = "https://github.com/atawaji/BreadBox";

    private readonly Action<string> _openUrl;

    public AboutViewModel(Action<string>? openUrl = null)
    {
        _openUrl = openUrl ?? OpenInDefaultBrowser;
        BuildVersion = ResolveBuildVersion();

        OpenAuthorCommand = new RelayCommand(() => _openUrl(AuthorUrlValue));
        OpenRepositoryCommand = new RelayCommand(() => _openUrl(RepositoryUrlValue));
        OpenCreditCommand = new RelayCommand<AboutCredit>(
            credit =>
            {
                if (credit is not null && !string.IsNullOrWhiteSpace(credit.Url))
                {
                    _openUrl(credit.Url);
                }
            },
            credit => credit is not null && !string.IsNullOrWhiteSpace(credit.Url));

        ModelCredits = new AboutCredit[]
        {
            new(
                "Mouse model",
                "CaptGalaxyStar",
                "Credit-only reference model. Redistributed with author credit; the original source page supplied no explicit license text.",
                "Bundled under Assets\\Models\\Mouse. The original description reads: \"Credits to CaptGalaxyStar, Randomly found 3D model online.\"",
                "https://www.cgtrader.com/items/6950150/download-page"),
            new(
                "Keyboard model (DAT)",
                "DAT (@gitardat, @mikudatomusic)",
                "Credits as recorded in the bundled info.json",
                "Compact mechanical keyboard model with no numpad; source folder shared by the author.",
                "https://www.youtube.com/@gitardat"),
            new(
                "Xbox One controller model",
                "Larf",
                "Credits as recorded in the bundled info.json",
                "Bundled Xbox One controller model used by the Visual Mapper.",
                "https://sketchfab.com/3d-models/steam-machine-controller-c1fcf77d71984c11818a5e2412816705"),
            new(
                "DualSense controller model",
                "Larf",
                "Credits as recorded in the bundled info.json",
                "Bundled DualSense controller model used by the Visual Mapper.",
                "https://github.com/larfingshnew/3d-controller-overlay")
        };

        ReferenceCredits = new AboutCredit[]
        {
            new(
                "3D Controller Overlay +",
                "Larf; fork maintained by Khyretos",
                "MIT License, Copyright (c) 2024 Larf and 2024-2026 Khyretos",
                "Source of the bundled Keyboard, Xbox One and DualSense model assets and info.json metadata. Continuation of 3D Controller Overlay.",
                "https://github.com/Khyretos/3dco-plus"),
            new(
                "Gamepad Mapping",
                "Maxim (Maxim00191)",
                "MIT License, Copyright (c) 2026 Maxim (Maxim00191)",
                "Reference for visual gamepad mapping and template/profile organization.",
                "https://github.com/Maxim00191/Gamepad-Mapping"),
            new(
                "Karabiner GUI",
                "Calum Kessler",
                "MIT License, Copyright (c) 2026 Calum Kessler",
                "Reference for interactive keyboard editor interaction and visual layout handling.",
                "https://github.com/calkes314/KarabinerGUI"),
            new(
                "Xbox 360 SVG Controller",
                "Chetas Lua",
                "MIT License, Copyright (c) 2026 Chetas Lua",
                "Reference for controller visuals and button/travel presentation.",
                "https://github.com/ChetasLua/xbox360-svg-controller"),
            new(
                "PadForge",
                "PadForge Contributors",
                "Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International, Copyright (c) 2025-2026",
                "Architecture and virtual-controller design reference; no PadForge source or assets are bundled.",
                "https://github.com/hifihedgehog/PadForge"),
            new(
                "Controller2Key",
                "applepiget",
                "No license file in the reference snapshot",
                "Reference for controller-to-keyboard mapping workflows; no source or assets were copied.",
                "https://github.com/applepiget/Controller2Key"),
            new(
                "keyboard-main",
                "Unknown upstream author",
                "No upstream metadata recorded",
                "Three.js/Vite mechanical keyboard reference used for visual/interaction study; no code or assets were copied.",
                "")
        };

        RuntimeCredits = new AboutCredit[]
        {
            new(
                "HIDMaestro",
                "hifihedgehog and contributors",
                "MIT License, Copyright (c) 2026 HIDMaestro Contributors",
                "Vendored HIDMaestro.Core.dll creates the virtual Xbox 360 controllers. Includes usbip-win2 0.9.8.1 (BSD-2-Clause, Copyright (c) 2021-2026 Vadym Hrynchyshyn) and DsHidMini report descriptor work (BSD-3-Clause, Copyright (c) 2020-2025 Benjamin Höglinger-Stelzer).",
                "https://github.com/hifihedgehog/HIDMaestro"),
            new(
                "Avalonia and ShadUI",
                "Avalonia and ShadUI contributors",
                "MIT License",
                "Avalonia 12.1 powers the windows, controls, input and 3D rendering; ShadUI 0.2.4 provides the shadcn/ui-style Tailwind controls and theme.",
                "https://github.com/AvaloniaUI/Avalonia"),
            new(
                "Microsoft.Extensions.Logging / DependencyInjection",
                "Microsoft",
                "MIT License",
                "Logging and dependency injection abstractions used by the host and UI.",
                "https://github.com/dotnet/runtime"),
            new(
                "xUnit and Microsoft.NET.Test.Sdk",
                "xUnit.net contributors; Microsoft",
                "Apache-2.0 / MIT",
                "Test-only dependencies used by the automated test projects.",
                "https://xunit.net/"),
            new(
                "hidshim",
                "Matt Ruggio",
                "MIT License, Copyright (c) 2026 Matt Ruggio",
                "Optional external per-game masking proxy, not bundled and not CLI-compatible with Bread's Masking adapter.",
                "https://github.com/mattruggio/hidshim")
        };

        HidMaestroLicense = LoadNotice("HIDMaestro\\LICENSE", AboutNotices.HidMaestroLicense);
        ThirdPartyNotices = LoadNotice("HIDMaestro\\THIRD-PARTY-NOTICES.txt", AboutNotices.ThirdPartyNotices);
    }

    public string AppName => AppNameValue;

    public string ReleaseLabel => ReleaseLabelValue;

    public string BuildVersion { get; }

    public string VersionLine => $"{AppName} {BuildVersion} · {ReleaseLabel}";

    public string AuthorUrl => AuthorUrlValue;

    public string RepositoryUrl => RepositoryUrlValue;

    public string AuthorText => "atawaji";

    public IReadOnlyList<AboutCredit> ModelCredits { get; }

    public IReadOnlyList<AboutCredit> ReferenceCredits { get; }

    public IReadOnlyList<AboutCredit> RuntimeCredits { get; }

    public string HidMaestroLicense { get; }

    public string ThirdPartyNotices { get; }

    public RelayCommand OpenAuthorCommand { get; }

    public RelayCommand OpenRepositoryCommand { get; }

    public RelayCommand<AboutCredit> OpenCreditCommand { get; }

    internal static string ResolveBuildVersion()
    {
        var assembly = typeof(AboutViewModel).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = informational?.Split('+')[0].Trim();
        if (!string.IsNullOrWhiteSpace(version))
        {
            return version;
        }

        var assemblyVersion = assembly.GetName().Version;
        return assemblyVersion is null
            ? "2.0.0-pre"
            : $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}";
    }

    internal static string LoadNotice(string relativePath, string fallback)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, relativePath);
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }
        catch (IOException)
        {
            // Fall through to the embedded verbatim copy.
        }
        catch (UnauthorizedAccessException)
        {
            // Fall through to the embedded verbatim copy.
        }

        return fallback;
    }

    private static void OpenInDefaultBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // No default browser registered; the URL stays visible as selectable text.
        }
    }
}
