//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="TerminalToolViewModel"/>. It follows the newest text.</summary>
    public partial class TerminalToolView : UserControl
    {
        private DapSession? _watched;

        /// <summary>Initializes the view.</summary>
        public TerminalToolView()
        {
            AvaloniaXamlLoader.Load(this);
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_watched != null) _watched.PropertyChanged -= OnSessionChanged;
            _watched = (DataContext as TerminalToolViewModel)?.Dap;
            if (_watched != null) _watched.PropertyChanged += OnSessionChanged;
        }

        private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(DapSession.TerminalText)) return;
            Dispatcher.UIThread.Post(() => this.FindControl<ScrollViewer>("TextScroll")?.ScrollToEnd(), DispatcherPriority.Background);
        }

        private async void OnCopy(object? sender, RoutedEventArgs e)
        {
            if (_watched != null && TopLevel.GetTopLevel(this)?.Clipboard is IClipboard clipboard) await clipboard.SetTextAsync(_watched.TerminalText);
        }
    }
}
