using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// DAP Protocol Log panel — raw <c>&gt;&gt;&gt;</c>/<c>&lt;&lt;&lt;</c> JSON transcript (spec §2.14).
    /// </summary>
    public sealed class DapLogToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the DAP Protocol Log tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public DapLogToolViewModel(DapSession dap)
            : base(dap)
        {
            Id = "DapLog";
            Title = "DAP Protocol Log";
        }
    }
}
