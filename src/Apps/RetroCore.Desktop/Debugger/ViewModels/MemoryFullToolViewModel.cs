using CommunityToolkit.Mvvm.Input;

using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// Memory panel — live dump at an editable address (spec §2.10), with the controls the legacy
    /// Memory window had: rows and bytes per row, byte or word units, number base, and a hex or
    /// text search that moves the dump to the hit. The data and the options live on
    /// <see cref="DapSession"/> so the dump the timer refreshes and the dump a search moves are
    /// the same one. Address spaces / PIL / write land in a later phase.
    /// </summary>
    public partial class MemoryFullToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the Memory tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public MemoryFullToolViewModel(DapSession dap)
            : base(dap)
        {
            Id = "Memory.Full";
            Title = "Memory";
        }

        /// <summary>Re-reads the dump at the current address (the timer also refreshes it live).</summary>
        [RelayCommand]
        private void ReadMemory()
        {
            Dap.ReadMemory();
        }

        /// <summary>Searches forward for the pattern in the search box.</summary>
        [RelayCommand]
        private void SearchNext()
        {
            Dap.MemorySearchNext();
        }

        /// <summary>Searches backward for the pattern in the search box.</summary>
        [RelayCommand]
        private void SearchPrevious()
        {
            Dap.MemorySearchPrevious();
        }
    }
}
