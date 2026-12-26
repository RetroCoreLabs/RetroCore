using CommunityToolkit.Mvvm.Input;

using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// CPU Trace panel — the RetroCore ring buffer of retired instructions, the "reverse execution"
    /// substitute (spec §2.11). Enable the ring, run, then read back the last N after a stop.
    /// </summary>
    public partial class CpuTraceToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the CPU Trace tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public CpuTraceToolViewModel(DapSession dap)
            : base(dap)
        {
            Id = "CpuTrace";
            Title = "CPU Trace";
        }

        /// <summary>Enables the trace ring buffer.</summary>
        [RelayCommand]
        private void Enable()
        {
            Dap.EnableTrace();
        }

        /// <summary>Disables the trace ring buffer.</summary>
        [RelayCommand]
        private void Disable()
        {
            Dap.DisableTrace();
        }

        /// <summary>Re-reads the ring (also auto-read on each stop while enabled).</summary>
        [RelayCommand]
        private void Refresh()
        {
            Dap.Refresh();
        }
    }
}
