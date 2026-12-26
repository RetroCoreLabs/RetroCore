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
    /// View for <see cref="RetroCore.Desktop.ViewModels.TerminalTabViewModel"/>; hosts
    /// one serial-port terminal. Resolved by the <see cref="RetroCore.Desktop.ViewLocator"/>.
    /// </summary>
    public partial class TerminalTabView : UserControl
    {
        /// <summary>
        /// Initializes the view.
        /// </summary>
        public TerminalTabView()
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
