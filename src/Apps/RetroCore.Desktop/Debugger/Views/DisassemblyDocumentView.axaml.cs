using System;
using System.Collections.Specialized;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.ViewModels;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="DisassemblyDocumentViewModel"/>; double-click a line toggles a breakpoint.</summary>
    /// <remarks>
    /// The listing holds lines above the current instruction too (built by the shared
    /// <c>DisassemblyWindow</c>), so after each rebuild the view scrolls the current line into
    /// view and the lines above it stay reachable by scrolling up.
    /// </remarks>
    public partial class DisassemblyDocumentView : UserControl
    {
        private INotifyCollectionChanged? _watched;

        /// <summary>Initializes the view.</summary>
        public DisassemblyDocumentView()
        {
            AvaloniaXamlLoader.Load(this);
            DataContextChanged += OnDataContextChanged;
            this.FindControl<ScrollViewer>("DisasmScroll")!.SizeChanged += OnListSizeChanged;
        }

        // A list that becomes lower would hide the current instruction under its edge. One that was scrolled
        // out of sight before the change stays where the user has it.
        private void OnListSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (e.PreviousSize.Height == 0)
            {
                // A new view, after another layout was chosen: nobody has scrolled it, and the list is filled already.
                Dispatcher.UIThread.Post(ScrollCurrentIntoView, DispatcherPriority.Background);
                return;
            }
            if (sender is not ScrollViewer list || e.NewSize.Height >= e.PreviousSize.Height || DataContext is not DisassemblyDocumentViewModel vm) return;
            ItemsControl items = this.FindControl<ItemsControl>("DisasmItems")!;
            for (int i = 0; i < vm.Dap.Disassembly.Count; i++)
            {
                if (!vm.Dap.Disassembly[i].IsCurrent) continue;
                double? top = items.ContainerFromIndex(i)?.Bounds.Top;
                if (top >= list.Offset.Y && top < list.Offset.Y + e.PreviousSize.Height) Dispatcher.UIThread.Post(ScrollCurrentIntoView, DispatcherPriority.Background);
                return;
            }
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_watched != null)
            {
                _watched.CollectionChanged -= OnDisassemblyChanged;
                _watched = null;
            }
            if (DataContext is DisassemblyDocumentViewModel vm)
            {
                _watched = vm.Dap.Disassembly;
                _watched.CollectionChanged += OnDisassemblyChanged;
            }
        }

        /// <summary>After a rebuild, bring the current-instruction line into view.</summary>
        private void OnDisassemblyChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            Dispatcher.UIThread.Post(ScrollCurrentIntoView, DispatcherPriority.Background);
        }

        private void ScrollCurrentIntoView()
        {
            if (DataContext is not DisassemblyDocumentViewModel vm) return;
            ItemsControl? items = this.FindControl<ItemsControl>("DisasmItems");
            if (items == null) return;
            var lines = vm.Dap.Disassembly;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].IsCurrent)
                {
                    items.ScrollIntoView(i);
                    return;
                }
            }
        }

        /// <summary>Show more of the code above the current instruction.</summary>
        private void OnShowEarlierClicked(object? sender, RoutedEventArgs e)
        {
            if (DataContext is DisassemblyDocumentViewModel vm)
            {
                vm.Dap.ShowEarlierDisassembly();
            }
        }

        /// <summary>
        /// Toggles an instruction breakpoint at the double-clicked disassembly line (spec §2.1).
        /// </summary>
        /// <param name="sender">
        /// The clicked row (its <c>DataContext</c> is a <see cref="DisasmLineItem"/>).
        /// </param>
        /// <param name="e">
        /// Tap event data.
        /// </param>
        private void OnLineDoubleTapped(object? sender, TappedEventArgs e)
        {
            if (sender is Control row
                && row.DataContext is DisasmLineItem line
                && DataContext is DisassemblyDocumentViewModel vm)
            {
                vm.Dap.ToggleBreakpoint(line.Addr);
            }
        }
    }
}