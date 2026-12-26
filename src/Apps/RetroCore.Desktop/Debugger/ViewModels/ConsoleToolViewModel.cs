using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// Console panel — REPL (<c>evaluate</c> context <c>repl</c>) + scrolling log (spec §2.9).
    /// </summary>
    public sealed class ConsoleToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the Console tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public ConsoleToolViewModel(DapSession dap)
            : base(dap)
        {
            Id = "Console";
            Title = "Console";
        }
    }
}
