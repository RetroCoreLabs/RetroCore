using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// The Source document — the centerpiece editor (AVALONIA_PORT_SPEC.md §2.1, image 01).
    /// </summary>
    /// <remarks>
    /// Renders line numbers + text with a clickable gutter (breakpoint toggle) and a yellow current-line
    /// highlight. The title tracks the active file (<see cref="DapSession.SourceTitle"/>).
    /// </remarks>
    public sealed class SourceDocumentViewModel : DebuggerDocumentViewModel
    {
        /// <summary>
        /// Creates the Source document.
        /// </summary>
        /// <param name="dap">
        /// The shared debugger session.
        /// </param>
        public SourceDocumentViewModel(DapSession dap)
            : base(dap)
        {
            Id = "Source";
            Title = dap.SourceTitle;
        }
    }
}
