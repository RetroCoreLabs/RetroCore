//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using RetroCore.Desktop.Tests.Avalonia;

// Without this attribute the [AvaloniaTest] runner spins up a BARE Application with no styles, so
// no control gets a template and every template-level or theme-level bug stays invisible to the
// suite — a style that silently fails to apply looks exactly like one that works.
[assembly: AvaloniaTestApplication(typeof(AvaloniaTestAppBuilder))]

// One Avalonia app and one UI thread for the whole run, as Avalonia.Headless 11 did and as a running
// RetroCore has. Avalonia 12 otherwise makes a new app and dispatcher for every test.
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerAssembly)]

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Builds the headless Avalonia app the UI tests render against.
    /// </summary>
    public static class AvaloniaTestAppBuilder
    {
        /// <summary>
        /// Configures the headless app with Skia so pixels are really rasterised.
        /// </summary>
        /// <returns>
        /// The configured builder.
        /// </returns>
        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<TestApp>()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions
                {
                    // Real drawing, not the no-op headless surface — required to capture a frame.
                    UseHeadlessDrawing = false,
                })
                .LogToTrace();
        }
    }

    /// <summary>
    /// Test application that mirrors <c>App.axaml</c>'s style stack exactly.
    /// </summary>
    /// <remarks>
    /// Order matters and is the same as the real app: Fluent first for control templates, then the
    /// suite's shared vocabulary, then RetroCore's own styles. A theme is applied through
    /// <see cref="ThemeManager"/> so every <c>DynamicResource</c> brush resolves — without that the
    /// tests would render an app with none of the theme brushes and prove nothing about theming.
    /// </remarks>
    public class TestApp : Application
    {
        /// <summary>
        /// Builds the same style stack the shipping application uses.
        /// </summary>
        public override void Initialize()
        {
            // No test may bind a real TCP port: it would depend on the developer's saved
            // preferences, race a second test process, and leave a listener behind.
            RetroCore.Desktop.Hosting.RetroCoreHost.SuppressBackgroundServices = true;

            Styles.Add(new FluentTheme());

            // The DataGrid templates, as App.axaml loads them. Without this include every
            // DataGrid in a test draws nothing at all (found 2026-10-31: the media picker's grids
            // held rows and rendered as empty space). App.axaml also loads DockFluentTheme between
            // the two; it is not added here, since no test window hosts a dock.
            Styles.Add(new StyleInclude(new System.Uri("avares://RetroCore/Styles/"))
            {
                Source = new System.Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml"),
            });

            // The shared window frame's styles, in the same place as in App.axaml.
            Styles.Add(new StyleInclude(new System.Uri("avares://RetroCore/Styles/"))
            {
                Source = new System.Uri("avares://RetroFrame.Avalonia/Styles/RetroFrame.axaml"),
            });

            Styles.Add(new StyleInclude(new System.Uri("avares://RetroCore/Styles/"))
            {
                Source = new System.Uri("avares://RetroCore/Debugger/Themes/FluentTheme.axaml"),
            });

            Styles.Add(new StyleInclude(new System.Uri("avares://RetroCore/Styles/"))
            {
                Source = new System.Uri("avares://RetroCore/Styles/DarkTheme.axaml"),
            });
        }

        /// <summary>
        /// Applies the default theme, which is what fills Application.Resources with brushes.
        /// </summary>
        public override void OnFrameworkInitializationCompleted()
        {
            // persist:false — a test run must NEVER overwrite the user's real preferences file.
            RetroCore.Desktop.Themes.ThemeManager.Instance.ApplyTheme(
                RetroCore.Desktop.Themes.BuiltInThemes.Dark, persist: false);

            base.OnFrameworkInitializationCompleted();
        }
    }
}
