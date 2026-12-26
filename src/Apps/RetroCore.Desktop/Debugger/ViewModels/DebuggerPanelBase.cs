using Dock.Model.Mvvm.Controls;

using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// Base for the debugger's dockable TOOL panels (right column + bottom strip).
    /// </summary>
    /// <remarks>
    /// Holds the shared <see cref="DapSession"/> every panel reads. Tools are floatable / pinnable but
    /// not closable (the layout presets manage which are shown). The <c>Id</c> is set by the concrete
    /// panel and MUST stay stable — the layout serializer keys on it (UI-spec §6).
    /// </remarks>
    public abstract class DebuggerToolViewModel : Tool
    {
        /// <summary>
        /// Creates the tool over the shared session.
        /// </summary>
        /// <param name="dap">
        /// The shared debugger session.
        /// </param>
        protected DebuggerToolViewModel(DapSession dap)
        {
            Dap = dap;
            CanFloat = true;
            CanClose = false;
            CanPin = true;
        }

        /// <summary>Gets the shared debugger session the panel binds to.</summary>
        public DapSession Dap { get; }
    }

    /// <summary>
    /// Base for the debugger's DOCUMENT panels (the center document area: Source / Disassembly /
    /// Memory / Symbols / Location / Modules tabs).
    /// </summary>
    public abstract class DebuggerDocumentViewModel : Document
    {
        /// <summary>
        /// Creates the document over the shared session.
        /// </summary>
        /// <param name="dap">
        /// The shared debugger session.
        /// </param>
        protected DebuggerDocumentViewModel(DapSession dap)
        {
            Dap = dap;
            CanFloat = true;
            CanClose = false;
        }

        /// <summary>Gets the shared debugger session the panel binds to.</summary>
        public DapSession Dap { get; }
    }
}
