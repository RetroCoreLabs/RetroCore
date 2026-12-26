using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.MemoryFullToolViewModel"/>.</summary>
    public partial class MemoryFullToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public MemoryFullToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
