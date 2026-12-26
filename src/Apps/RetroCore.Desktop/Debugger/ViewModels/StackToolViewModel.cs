using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// Stack panel — call-stack frames; selecting a frame refreshes Variables (spec §2.5).
    /// </summary>
    public sealed class StackToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the Stack tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public StackToolViewModel(DapSession dap)
            : base(dap)
        {
            Id = "Stack";
            Title = "Stack";
        }
    }
}
