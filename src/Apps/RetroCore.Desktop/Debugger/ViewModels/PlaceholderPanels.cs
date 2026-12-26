using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    // Panels whose full behaviour is specified in AVALONIA_PORT_SPEC.md §2 but is implemented in a
    // later phase (P4+). They exist now so the dock layout / presets / tab strips are complete; each
    // resolves to a shared "coming soon" placeholder view. Their Ids are the stable §6 ids and must not
    // change — the layout serializer keys on them.

    // ── Document tabs in the center area ──────────────────────────────────────────────

    /// <summary>Disassembly document (spec §2.1 Disassembly tab). Placeholder until P4.</summary>
    public sealed class DisassemblyDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>Creates the Disassembly document.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public DisassemblyDocumentViewModel(DapSession dap) : base(dap) { Id = "Disassembly"; Title = "Disassembly"; }
    }

    /// <summary>Inline Memory document (spec §2.1 Memory tab). Placeholder until P4.</summary>
    public sealed class MemoryDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>Creates the Memory document.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public MemoryDocumentViewModel(DapSession dap) : base(dap) { Id = "Memory"; Title = "Memory"; }
    }

    /// <summary>Symbols document (spec §2.8). Placeholder until P4.</summary>
    public sealed class SymbolsDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>Creates the Symbols document.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public SymbolsDocumentViewModel(DapSession dap) : base(dap) { Id = "Symbols"; Title = "Symbols"; }
    }

    /// <summary>Location document (spec §2.1 Location tab). Placeholder until P4.</summary>
    public sealed class LocationDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>Creates the Location document.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public LocationDocumentViewModel(DapSession dap) : base(dap) { Id = "Location"; Title = "Location"; }
    }

    /// <summary>Modules document (spec §2.1 Modules tab). Placeholder until P4.</summary>
    public sealed class ModulesDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>Creates the Modules document.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public ModulesDocumentViewModel(DapSession dap) : base(dap) { Id = "Modules"; Title = "Modules"; }
    }

    // ── Tools ─────────────────────────────────────────────────────────────────────────

    /// <summary>Debug Status panel (spec §2.13). Placeholder until P4.</summary>
    public sealed class DebugStatusToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the Debug Status tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public DebugStatusToolViewModel(DapSession dap) : base(dap) { Id = "DebugStatus"; Title = "Debug Status"; }
    }

    /// <summary>Threads panel (spec §2.6). Placeholder until P4.</summary>
    public sealed class ThreadsToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the Threads tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public ThreadsToolViewModel(DapSession dap) : base(dap) { Id = "Threads"; Title = "Threads"; }
    }

    /// <summary>Terminal I/O panel (spec §2.12). Placeholder until P4.</summary>
    public sealed class TerminalToolViewModel : DebuggerToolViewModel
    {
        /// <summary>Creates the Terminal I/O tool.</summary>
        /// <param name="dap">The shared debugger session.</param>
        public TerminalToolViewModel(DapSession dap) : base(dap) { Id = "Terminal"; Title = "Terminal I/O"; }
    }
}
