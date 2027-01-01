using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    // Small panels that show what the session holds and have little of their own. Their Ids are the stable §6
    // ids of the spec and must not change — the layout serializer keys on them.

    // ── Document tabs in the center area ──────────────────────────────────────────────

    /// <summary>Disassembly document (spec §2.1 Disassembly tab).</summary>
    public sealed class DisassemblyDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>Creates the Disassembly document.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public DisassemblyDocumentViewModel(DapSession dap) : base(dap) { Id = "Disassembly"; Title = "Disassembly"; }
    }

    /// <summary>Inline Memory document (spec §2.1 Memory tab).</summary>
    public sealed class MemoryDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>Creates the Memory document.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public MemoryDocumentViewModel(DapSession dap) : base(dap)
        {
            Id = "Memory";
            Title = "Memory";
            Panel = new MemoryFullToolViewModel(dap);
        }

        /// <summary>Gets what the tab shows: the same dump, with the same address, as the Memory panel below.</summary>
        public MemoryFullToolViewModel Panel { get; }
    }

    /// <summary>Symbols document (spec §2.8).</summary>
    public sealed partial class SymbolsDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>Creates the Symbols document.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public SymbolsDocumentViewModel(DapSession dap) : base(dap) { Id = "Symbols"; Title = "Symbols"; }

        /// <summary>Reads the names.</summary>
        [RelayCommand]
        private void Read()
        {
            Dap.ReadSymbols();
        }
    }

    /// <summary>Location document (spec §2.1 Location tab).</summary>
    public sealed class LocationDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>Creates the Location document.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public LocationDocumentViewModel(DapSession dap) : base(dap) { Id = "Location"; Title = "Location"; }
    }

    /// <summary>Modules document (spec §2.1 Modules tab).</summary>
    public sealed partial class ModulesDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>Creates the Modules document.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public ModulesDocumentViewModel(DapSession dap) : base(dap) { Id = "Modules"; Title = "Modules"; }

        /// <summary>Reads the list.</summary>
        [RelayCommand]
        private void Read()
        {
            Dap.ReadModules();
        }
    }

    // ── Tools ─────────────────────────────────────────────────────────────────────────

    /// <summary>Debug Status panel (spec §2.13).</summary>
    public sealed class DebugStatusToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the Debug Status tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public DebugStatusToolViewModel(DapSession dap) : base(dap) { Id = "DebugStatus"; Title = "Debug Status"; }
    }

    /// <summary>Threads panel (spec §2.6).</summary>
    public sealed class ThreadsToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the Threads tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public ThreadsToolViewModel(DapSession dap) : base(dap) { Id = "Threads"; Title = "Threads"; }
    }

    /// <summary>Terminal I/O panel (spec §2.12).</summary>
    public sealed partial class TerminalToolViewModel : DebuggerToolViewModel
    {
        /// <summary>The text that is typed.</summary>
        [ObservableProperty]
        private string _input = string.Empty;

        /// <summary>Whether Return follows the text.</summary>
        [ObservableProperty]
        private bool _withReturn = true;

        /// <summary>Creates the Terminal I/O tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public TerminalToolViewModel(DapSession dap) : base(dap) { Id = "Terminal"; Title = "Terminal I/O"; }

        /// <summary>Starts reading the machine's console.</summary>
        [RelayCommand]
        private void Start()
        {
            Dap.SetTerminalCapture(true);
        }

        /// <summary>Stops reading it.</summary>
        [RelayCommand]
        private void Stop()
        {
            Dap.SetTerminalCapture(false);
        }

        /// <summary>Sends the text that is typed.</summary>
        [RelayCommand]
        private void Send()
        {
            Dap.SendToTerminal(Input, WithReturn);
            Input = string.Empty;
        }

        /// <summary>Empties the screen of the panel.</summary>
        [RelayCommand]
        private void Clear()
        {
            Dap.TerminalText = string.Empty;
        }
    }
}
