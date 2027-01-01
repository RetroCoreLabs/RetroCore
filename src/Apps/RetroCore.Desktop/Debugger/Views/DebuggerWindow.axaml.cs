using System;

using Avalonia.Controls;
using Avalonia.Interactivity;

using RetroCore.Desktop.Debugger.Services;
using RetroCore.Hosting.Machines.Shell;
using Avalonia.Markup.Xaml;

using RetroCore.Hosting;

using RetroCore.Desktop.Debugger.ViewModels;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>What the debugger window's Help menu opens. The main window does it.</summary>
    public interface IDebuggerHelp
    {
        /// <summary>Opens the help page of the machine that runs.</summary>
        void ShowMachineHelp();

        /// <summary>Opens the help of the commands.</summary>
        void ShowCommandHelp();

        /// <summary>Opens the page about RetroCore.</summary>
        void ShowAbout();
    }

    /// <summary>
    /// The MVVM + Dock DAP debugger window (replaces the legacy <c>DebuggerWindow</c>). Its
    /// <c>DataContext</c> is a <see cref="DebuggerWindowViewModel"/> which owns the dock layout and the
    /// debugger session. When given an <see cref="EmulationEngine"/> it shows live machine state.
    /// </summary>
    public partial class DebuggerWindow : Window
    {
        /// <summary>The window view model (kept so it can be shut down on close).</summary>
        private readonly DebuggerWindowViewModel _vm;

        private IDebuggerHelp? _help;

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
            FillViewMenu();
            Help = null;
            Closed += OnWindowClosed;
        }

        /// <summary>Gets or sets the program around the window, which shows its help. Without it the Help menu is grey.</summary>
        public IDebuggerHelp? Help
        {
            get => _help;
            set
            {
                _help = value;
                this.FindControl<MenuItem>("MachineHelpItem")!.IsEnabled = value != null;
                this.FindControl<MenuItem>("CommandHelpItem")!.IsEnabled = value != null;
                this.FindControl<MenuItem>("AboutItem")!.IsEnabled = value != null;
            }
        }

        /// <summary>Gets what the window shows, for <c>ui.state</c>.</summary>
        public string StateText => _vm.StateText;

        /// <summary>Does what a <c>ui.debugger.*</c> command asks: the same as the button or menu entry.</summary>
        /// <param name="action">What to do.</param>
        /// <param name="value">What to do it with.</param>
        /// <param name="problem">Is told when it cannot be done, also some time later.</param>
        public void Carry(DebuggerWindowAction action, string value, DebuggerAnswered problem)
        {
            _vm.Carry(action, value, problem);
        }

        // The entries of the View menu: one for each panel, in the order of the docks.
        private void FillViewMenu()
        {
            MenuItem menu = this.FindControl<MenuItem>("ViewMenu")!;
            for (int i = 0; i < DebuggerDockFactory.PanelIds.Length; i++)
            {
                string id = DebuggerDockFactory.PanelIds[i];
                MenuItem item = new MenuItem { Header = _vm.PanelTitle(id), Tag = id };
                item.Click += (_, _) => _vm.ShowPanel(id);
                menu.Items.Add(item);
            }
        }

        private async void OnConnect(object? sender, RoutedEventArgs e)
        {
            await new ConnectDialog(_vm.Session).ShowDialog(this);
        }

        private void OnAttachHere(object? sender, RoutedEventArgs e)
        {
            _vm.Session.AttachHere();
        }

        private async void OnLaunch(object? sender, RoutedEventArgs e)
        {
            await new LaunchDialog(_vm.Session).ShowDialog(this);
        }

        private void OnDisconnect(object? sender, RoutedEventArgs e)
        {
            _vm.Session.Disconnect();
        }

        private void OnCloseWindow(object? sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnMachineHelp(object? sender, RoutedEventArgs e)
        {
            _help?.ShowMachineHelp();
        }

        private void OnCommandHelp(object? sender, RoutedEventArgs e)
        {
            _help?.ShowCommandHelp();
        }

        private void OnAbout(object? sender, RoutedEventArgs e)
        {
            _help?.ShowAbout();
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            _vm.Shutdown();
        }
    }
}
