using System;

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

using RetroCore.Hosting;

using RetroCore.Desktop.Debugger.ViewModels;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>
    /// The MVVM + Dock DAP debugger window (replaces the legacy <c>DebuggerWindow</c>). Its
    /// <c>DataContext</c> is a <see cref="DebuggerWindowViewModel"/> which owns the dock layout and the
    /// debugger session. When given an <see cref="EmulationEngine"/> it shows live machine state.
    /// </summary>
    public partial class DebuggerWindow : Window
    {
        /// <summary>The window view model (kept so it can be shut down on close).</summary>
        private readonly DebuggerWindowViewModel _vm;

        /// <summary>
        /// Creates a mock debugger window (design-time / preview).
        /// </summary>
        public DebuggerWindow()
            : this(null)
        {
        }

        /// <summary>
        /// Creates the debugger window over a live emulation engine.
        /// </summary>
        /// <param name="engine">
        /// The engine to debug, or <c>null</c> for mock data.
        /// </param>
        public DebuggerWindow(EmulationEngine? engine)
        {
            AvaloniaXamlLoader.Load(this);
            _vm = new DebuggerWindowViewModel(engine);
            DataContext = _vm;
            Closed += OnWindowClosed;
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            _vm.Shutdown();
        }
    }
}
