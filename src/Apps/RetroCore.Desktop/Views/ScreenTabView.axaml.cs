//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Views
{
    /// <summary>
    /// View for <see cref="RetroCore.Desktop.ViewModels.ScreenTabViewModel"/>; hosts one
    /// extra screen of a multi-screen machine. Resolved by the
    /// <see cref="RetroCore.Desktop.ViewLocator"/>.
    /// </summary>
    public partial class ScreenTabView : UserControl
    {
        /// <summary>
        /// Initializes the view.
        /// </summary>
        public ScreenTabView()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Loads the XAML for this view.
        /// </summary>
        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
