using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// Watch panel — user expressions re-evaluated on each stop (spec §2.3). Expressions are a register
    /// name (e.g. <c>A</c>) or <c>*0xADDR</c> for a memory byte.
    /// </summary>
    public partial class WatchToolViewModel : DebuggerToolViewModel
    {
        /// <summary>The new-watch input text.</summary>
        [ObservableProperty]
        private string _input = string.Empty;

        /// <summary>Creates the Watch tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public WatchToolViewModel(DapSession dap)
            : base(dap)
        {
            Id = "Watch";
            Title = "Watch";
        }

        /// <summary>Adds the typed expression as a watch.</summary>
        [RelayCommand]
        private void Add()
        {
            Dap.AddWatch(Input);
            Input = string.Empty;
        }

        /// <summary>Removes a watch row.</summary>
        /// <param name="item">The watch to remove.</param>
        [RelayCommand]
        private void Remove(WatchItem? item)
        {
            if (item != null)
            {
                Dap.RemoveWatch(item);
            }
        }
    }
}
