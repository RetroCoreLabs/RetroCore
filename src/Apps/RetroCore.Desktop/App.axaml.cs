//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The Avalonia application object; loads styles and creates the main window.
    /// </summary>
    public partial class App : Application
    {
        /// <summary>
        /// Loads the XAML-declared application resources and styles.
        /// </summary>
        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        /// <summary>
        /// Creates and shows the main window once the framework has initialized.
        /// </summary>
        public override void OnFrameworkInitializationCompleted()
        {
            // A missing data folder (the pointer file names a drive that was unplugged) is asked about
            // first: Try again, Pick the folder or Use the default. The preferences, the theme and the
            // main window all live in the data folder, so none of them is read or made until it is
            // there again.
            RetroCore.Hosting.Machines.Config.RetroCoreHome? home = RetroCore.Hosting.Machines.Config.RetroCoreHome.Current;
            if (home != null && home.IsMissing && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime asking)
            {
                asking.MainWindow = new MissingHomePrompt(home, () =>
                {
                    MainWindow main = OpenMainWindow();
                    asking.MainWindow = main;
                    main.Show();
                });
                base.OnFrameworkInitializationCompleted();
                return;
            }

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow = OpenMainWindow();
            }
            else
            {
                Themes.ThemeManager.Instance.Initialize();
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>
        /// Loads the preferences, applies the chosen theme and makes the main window.
        /// </summary>
        /// <returns>The main window, not shown yet.</returns>
        private static MainWindow OpenMainWindow()
        {
            // Load saved preferences and apply the chosen theme BEFORE the main window is built,
            // so the first frame is already in the user's colours rather than flashing the default.
            Themes.ThemeManager.Instance.Initialize();
            return new MainWindow();
        }
    }
}
