//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="BreakpointsToolViewModel"/>: the lists, and the windows that add to them.</summary>
    public partial class BreakpointsToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public BreakpointsToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }

        private DapSession? Session => (DataContext as BreakpointsToolViewModel)?.Dap;

        private static BreakpointKind KindOf(object? sender)
        {
            return System.Enum.Parse<BreakpointKind>((string)((Control)sender!).Tag!);
        }

        private static BreakpointItem? RowOf(object? sender) => (sender as Control)?.DataContext as BreakpointItem;

        private async void OnAdd(object? sender, RoutedEventArgs e)
        {
            if (Session == null || TopLevel.GetTopLevel(this) is not Window owner) return;
            await new BreakpointDialog(Session, KindOf(sender), null).ShowDialog(owner);
        }

        private async void OnAddRegister(object? sender, RoutedEventArgs e)
        {
            if (Session == null || TopLevel.GetTopLevel(this) is not Window owner) return;
            await new RegisterWatchDialog(Session, null).ShowDialog(owner);
        }

        private async void OnEdit(object? sender, RoutedEventArgs e)
        {
            BreakpointItem? item = RowOf(sender);
            if (Session == null || item == null || TopLevel.GetTopLevel(this) is not Window owner) return;
            string? watched = item.Listed?.DataBreakpoint?.DataId;
            Window dialog;
            if (watched != null && watched.StartsWith(RetroCore.Debugger.Dap.Protocol.Types.DataBreakpoint.RegisterPrefix, System.StringComparison.Ordinal)) dialog = new RegisterWatchDialog(Session, item);
            else dialog = new BreakpointDialog(Session, watched != null ? BreakpointKind.Data : item.SourcePath != null ? BreakpointKind.Line : BreakpointKind.Instruction, item);
            await dialog.ShowDialog(owner);
        }

        private void OnSwitch(object? sender, RoutedEventArgs e)
        {
            BreakpointItem? item = RowOf(sender);
            if (item == null || sender is not CheckBox box) return;
            Session?.SwitchBreakpoint(item, box.IsChecked == true);
        }

        private void OnRemove(object? sender, RoutedEventArgs e)
        {
            BreakpointItem? item = RowOf(sender);
            if (item != null) Session?.RemoveBreakpoint(item);
        }

        private void OnRemoveAll(object? sender, RoutedEventArgs e)
        {
            Session?.RemoveAllBreakpoints(KindOf(sender));
        }
    }
}
