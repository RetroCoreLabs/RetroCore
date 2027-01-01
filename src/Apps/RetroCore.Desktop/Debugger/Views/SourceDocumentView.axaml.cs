using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.SourceDocumentViewModel"/>.</summary>
    public partial class SourceDocumentView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public SourceDocumentView()
        {
            AvaloniaXamlLoader.Load(this);
        }

        private void OnLineDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
        {
            if ((sender as Control)?.DataContext is Models.SourceLineItem line && DataContext is ViewModels.SourceDocumentViewModel vm)
            {
                vm.Dap.ToggleSourceBreakpoint(line.LineNumber);
            }
        }
    }
}
