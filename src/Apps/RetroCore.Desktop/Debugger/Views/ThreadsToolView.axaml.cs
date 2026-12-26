using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.ThreadsToolViewModel"/>.</summary>
    public partial class ThreadsToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public ThreadsToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
