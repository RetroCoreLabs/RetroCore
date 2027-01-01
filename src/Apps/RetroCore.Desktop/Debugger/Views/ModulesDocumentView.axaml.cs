//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="ViewModels.ModulesDocumentViewModel"/>.</summary>
    public partial class ModulesDocumentView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public ModulesDocumentView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
