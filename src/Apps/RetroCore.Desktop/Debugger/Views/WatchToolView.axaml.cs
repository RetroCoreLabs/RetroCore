using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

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
        /// Opens the visual register-watch builder, which stops the machine when a register changes or gets a value.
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

            // The stop is a breakpoint of the debugger and is listed with the watchpoints.
            if (TopLevel.GetTopLevel(this) is Window owner) await new RegisterWatchDialog(vm.Dap, null).ShowDialog(owner);
        }
    }
}
