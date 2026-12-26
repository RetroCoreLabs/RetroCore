using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// Breakpoints panel — Source / Instruction / Watchpoints tabs (spec §2.7). The Watchpoints tab is
    /// shown only when the server reports <c>supportsDataBreakpoints</c>.
    /// </summary>
    public sealed class BreakpointsToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the Breakpoints tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public BreakpointsToolViewModel(DapSession dap)
            : base(dap)
        {
            Id = "Breakpoints";
            Title = "Breakpoints";
        }
    }
}
