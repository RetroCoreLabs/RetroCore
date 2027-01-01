//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Specialized;
using System.Text;

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

using RetroCore.Desktop.Debugger.ViewModels;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="ConsoleToolViewModel"/>. It follows the newest line.</summary>
    public partial class ConsoleToolView : UserControl
    {
        private INotifyCollectionChanged? _watched;

        /// <summary>Initializes the view.</summary>
        public ConsoleToolView()
        {
            AvaloniaXamlLoader.Load(this);
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_watched != null) _watched.CollectionChanged -= OnLinesChanged;
            _watched = (DataContext as ConsoleToolViewModel)?.Dap.ConsoleLog;
            if (_watched != null) _watched.CollectionChanged += OnLinesChanged;
        }

        private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            Dispatcher.UIThread.Post(() => this.FindControl<ScrollViewer>("LogScroll")?.ScrollToEnd(), DispatcherPriority.Background);
        }

        private async void OnCopy(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not ConsoleToolViewModel vm || TopLevel.GetTopLevel(this)?.Clipboard is not IClipboard clipboard) return;
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < vm.Dap.ConsoleLog.Count; i++) text.AppendLine(vm.Dap.ConsoleLog[i].Text);
            await clipboard.SetTextAsync(text.ToString());
        }
    }
}
