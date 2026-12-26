//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using RetroCore.Hosting.Machines.Config;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Asks what to do when the RetroCore data folder is missing (the folder the pointer file
    /// <c>%USERPROFILE%\RetroCore\data-root.json</c> names is on a drive that was unplugged or
    /// renamed), before the main window is made: Try again, Pick the folder, or use
    /// <c>%USERPROFILE%\RetroCore</c> itself (house UI guide section 17). Nothing is made in the
    /// missing folder's place.
    /// </summary>
    /// <remarks>
    /// The question is RetroFrame's shared blocking window (<see cref="Dialogs"/>), which needs a
    /// window it belongs to; this small window is that owner and says the same in its own text,
    /// so the question is never without context. Quit closes RetroCore without changing anything.
    /// </remarks>
    public sealed class MissingHomePrompt : Window
    {
        /// <summary>The button that looks for the data folder again.</summary>
        public const string TryAgainWords = "Try again";

        /// <summary>The button that picks the folder where the data folder is now.</summary>
        public const string PickWords = "Pick the folder";

        /// <summary>The button that uses <c>%USERPROFILE%\RetroCore</c> itself as the data folder and removes the pointer file.</summary>
        public const string DefaultWords = "Use the default";

        /// <summary>The home whose data folder is missing.</summary>
        private readonly RetroCoreHome _home;

        /// <summary>Shows the sentence and the last problem.</summary>
        private readonly TextBlock _text;

        /// <summary>Called when the data folder is there again and in use.</summary>
        public delegate void HomeReadyHandler();

        /// <summary>
        /// Initializes a new instance of the <see cref="MissingHomePrompt"/> class.
        /// </summary>
        /// <param name="home">The home whose data folder is missing.</param>
        /// <param name="ready">Called once the data folder is in use (it makes the main window).</param>
        public MissingHomePrompt(RetroCoreHome home, HomeReadyHandler ready)
        {
            _home = home;
            Ready = ready;
            Title = "RetroCore";
            Width = 520;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            _text = new TextBlock { Text = home.MissingMessage(), TextWrapping = TextWrapping.Wrap, FontSize = 13 };
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "The RetroCore data folder is missing", FontSize = 15, FontWeight = FontWeight.SemiBold },
                    _text,
                },
            };
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Opened += async (_, _) => await AskAsync();
        }

        /// <summary>Gets what is called once the data folder is in use.</summary>
        public HomeReadyHandler Ready { get; }

        /// <summary>Asks until the data folder is in use or the user quits.</summary>
        private async Task AskAsync()
        {
            while (true)
            {
                string? answer = await Dialogs.AskAsync(this, new DialogRequest
                {
                    AppName = "RetroCore",
                    Kind = DialogKind.Question,
                    Heading = "The RetroCore data folder is not there.",
                    Text = _home.MissingMessage(),
                    Buttons = new[] { TryAgainWords, PickWords, DefaultWords },
                    Cancel = "Quit",
                });

                string? problem;
                if (answer == null)
                {
                    Close();
                    return;
                }
                if (answer == TryAgainWords)
                {
                    problem = _home.TryAgain();
                }
                else if (answer == PickWords)
                {
                    string? folder = await PickFolderAsync();
                    if (folder == null) continue;
                    problem = _home.PickHome(folder);
                }
                else
                {
                    _home.UseDefaultHome();
                    problem = null;
                }

                if (problem == null)
                {
                    RetroCoreHome.UseForThisProcess(_home);
                    Ready();
                    Close();
                    return;
                }
                _text.Text = problem;
                await Dialogs.ShowErrorAsync(this, "RetroCore", "That did not work.", problem);
            }
        }

        /// <summary>Picks the folder where the data folder is now; null when nothing was picked.</summary>
        private async Task<string?> PickFolderAsync()
        {
            IReadOnlyList<IStorageFolder> picked = await StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { AllowMultiple = false, Title = "Where is the RetroCore data folder now?" });
            if (picked == null || picked.Count == 0) return null;
            return picked[0].TryGetLocalPath();
        }
    }
}
