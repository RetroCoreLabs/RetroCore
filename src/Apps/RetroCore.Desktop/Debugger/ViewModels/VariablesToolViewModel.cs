using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// Variables panel — scopes (Registers / Locals / Memory) with change highlighting (spec §2.2).
    /// </summary>
    public sealed class VariablesToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the Variables tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public VariablesToolViewModel(DapSession dap)
            : base(dap)
        {
            Id = "Variables";
            Title = "Variables";
        }
    }
}
