namespace RetroCore.Desktop.Debugger
{
    /// <summary>
    /// Debugger session state machine (AVALONIA_PORT_SPEC.md §1.2).
    /// </summary>
    /// <remarks>
    /// The gating rules in the spec derive directly from this:
    ///  - canRun (Continue) = Stopped || Initialized.
    ///  - running (Break) = Running.
    ///  - stopped (stepping / disassemble / memory / var edits / trace) = Stopped.
    /// </remarks>
    public enum DebuggerState
    {
        /// <summary>No connection to a DAP server.</summary>
        Disconnected,

        /// <summary>Socket connected, before <c>initialize</c>.</summary>
        Connected,

        /// <summary>Initialized (capabilities known); before launch/attach.</summary>
        Initialized,

        /// <summary>Target running; only Break is enabled.</summary>
        Running,

        /// <summary>Target stopped at a breakpoint / step; the full UI is live.</summary>
        Stopped,

        /// <summary>Target terminated / exited.</summary>
        Terminated
    }
}
