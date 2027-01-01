using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// Console panel — REPL (<c>evaluate</c> context <c>repl</c>) + scrolling log (spec §2.9).
    /// </summary>
    public sealed partial class ConsoleToolViewModel : DebuggerToolViewModel
    {
        /// <summary>The line that is typed.</summary>
        [ObservableProperty]
        private string _input = string.Empty;

        /// <summary>Creates the Console tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public ConsoleToolViewModel(DapSession dap)
            : base(dap)
        {
            Id = "Console";
            Title = "Console";
        }

        /// <summary>Works out the line that is typed.</summary>
        [RelayCommand]
        private void Eval()
        {
            Dap.EvaluateInConsole(Input);
            Input = string.Empty;
        }

        /// <summary>Empties the list.</summary>
        [RelayCommand]
        private void Clear()
        {
            Dap.ConsoleLog.Clear();
        }
    }
}
