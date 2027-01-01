//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;

using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="SymbolsDocumentViewModel"/>.</summary>
    public partial class SymbolsDocumentView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public SymbolsDocumentView()
        {
            AvaloniaXamlLoader.Load(this);
        }

        private void OnSymbolDoubleTapped(object? sender, TappedEventArgs e)
        {
            if ((sender as Control)?.DataContext is SymbolItem symbol && DataContext is SymbolsDocumentViewModel vm)
            {
                vm.Dap.MemoryAddressText = DapReader.HexDigits(symbol.Address);
                vm.Dap.ReadMemory();
            }
        }
    }
}
