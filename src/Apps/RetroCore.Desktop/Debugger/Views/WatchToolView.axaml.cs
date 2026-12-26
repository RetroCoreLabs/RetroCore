using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.ViewModels;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="WatchToolViewModel"/>; hosts the register-watch builder dialog.</summary>
    public partial class WatchToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public WatchToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }

        /// <summary>
        /// Opens the visual register-watch builder and adds the resulting <c>reg:NAME</c> watch.
        /// </summary>
        /// <param name="sender">
        /// The button.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private async void OnRegisterWatchClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not WatchToolViewModel vm)
            {
                return;
            }

            // Live register names from the session.
            List<string> names = new List<string>();
            for (int i = 0; i < vm.Dap.Registers.Count; i++)
            {
                names.Add(vm.Dap.Registers[i].Name);
            }

            RegisterWatchDialog dialog = new RegisterWatchDialog(names);
            Window? owner = TopLevel.GetTopLevel(this) as Window;
            string? result = owner != null
                ? await dialog.ShowDialog<string?>(owner)
                : null;

            if (!string.IsNullOrWhiteSpace(result))
            {
                vm.Dap.AddWatch(result!);
            }
        }
    }
}
