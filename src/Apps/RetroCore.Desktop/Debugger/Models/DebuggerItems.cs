using CommunityToolkit.Mvvm.ComponentModel;

namespace RetroCore.Desktop.Debugger.Models
{
    /// <summary>
    /// One CPU register row in the Variables / Registers scope.
    /// </summary>
    /// <remarks>
    /// <see cref="Changed"/> drives the orange <c>*</c> change-highlight (spec §2.2); the value text is
    /// pre-formatted so the panel stays CPU-generic (the real backend fills this from the register layout).
    /// </remarks>
    public partial class RegisterItem : ObservableObject
    {
        /// <summary>Register name (e.g. <c>P</c>, <c>A</c>).</summary>
        [ObservableProperty]
        private string _name = string.Empty;

        /// <summary>Formatted value (e.g. <c>0x0A41</c>).</summary>
        [ObservableProperty]
        private string _value = string.Empty;

        /// <summary>Bit-width label (e.g. <c>16-bit</c>).</summary>
        [ObservableProperty]
        private string _width = string.Empty;

        /// <summary>Whether the value changed since the previous stop (drives the orange <c>*</c>).</summary>
        [ObservableProperty]
        private bool _changed;
    }

    /// <summary>
    /// One call-stack frame row (spec §2.5).
    /// </summary>
    public partial class StackFrameItem : ObservableObject
    {
        /// <summary>Frame index (0 = innermost).</summary>
        [ObservableProperty]
        private int _index;

        /// <summary>Function / symbol name.</summary>
        [ObservableProperty]
        private string _function = string.Empty;

        /// <summary>Instruction pointer, formatted (e.g. <c>0x0A41</c>).</summary>
        [ObservableProperty]
        private string _address = string.Empty;

        /// <summary>Source location (e.g. <c>fdboot.s:142</c>).</summary>
        [ObservableProperty]
        private string _location = string.Empty;
    }

    /// <summary>
    /// One source line in the Source panel, with gutter breakpoint + current-line markers (spec §2.1).
    /// </summary>
    public partial class SourceLineItem : ObservableObject
    {
        /// <summary>1-based line number.</summary>
        [ObservableProperty]
        private int _lineNumber;

        /// <summary>The source text for this line.</summary>
        [ObservableProperty]
        private string _text = string.Empty;

        /// <summary>Whether a source breakpoint sits on this line (red gutter dot).</summary>
        [ObservableProperty]
        private bool _hasBreakpoint;

        /// <summary>Whether this is the current execution line (yellow highlight + <c>&gt;</c>).</summary>
        [ObservableProperty]
        private bool _isCurrent;
    }

    /// <summary>
    /// One disassembled instruction row (Disassembly panel, spec §2.1). For RetroCore machines
    /// (which usually have no source map) this is the primary live code view.
    /// </summary>
    public partial class DisasmLineItem : ObservableObject
    {
        /// <summary>Raw instruction address (for breakpoint toggling).</summary>
        [ObservableProperty]
        private uint _addr;

        /// <summary>Instruction address, formatted (e.g. <c>0x0A41</c>).</summary>
        [ObservableProperty]
        private string _address = string.Empty;

        /// <summary>Disassembled instruction text.</summary>
        [ObservableProperty]
        private string _text = string.Empty;

        /// <summary>Whether this is the current program-counter line (yellow + <c>&gt;</c>).</summary>
        [ObservableProperty]
        private bool _isCurrent;

        /// <summary>Whether an instruction breakpoint sits on this address (red <c>●</c>).</summary>
        [ObservableProperty]
        private bool _hasBreakpoint;

        /// <summary>How sure the line is: <c>x</c> = the instruction ran, <c>?</c> = decoded from a guessed start (may be misaligned), empty = the current line or decoded from a known start.</summary>
        [ObservableProperty]
        private string _origin = string.Empty;

        /// <summary>Tooltip text that explains <see cref="Origin"/> in words.</summary>
        [ObservableProperty]
        private string _originTip = string.Empty;
    }

    /// <summary>
    /// One breakpoint row (source / instruction / data — spec §2.7).
    /// </summary>
    public partial class BreakpointItem : ObservableObject
    {
        /// <summary>Server-assigned breakpoint id.</summary>
        [ObservableProperty]
        private int _id;

        /// <summary>Location text (source <c>file:line</c> or instruction address).</summary>
        [ObservableProperty]
        private string _location = string.Empty;

        /// <summary>What it is bound to besides the address: the address space, the processor, the program.</summary>
        [ObservableProperty]
        private string _boundTo = string.Empty;

        /// <summary>Optional condition expression.</summary>
        [ObservableProperty]
        private string _condition = string.Empty;

        /// <summary>Verified status text (<c>OK</c> / <c>Pend</c>).</summary>
        [ObservableProperty]
        private string _status = string.Empty;

        /// <summary>Whether the breakpoint is verified (green) vs pending (yellow).</summary>
        [ObservableProperty]
        private bool _verified;
    }

    /// <summary>
    /// One row of a memory hex dump (Memory panel, spec §2.10): <c>address  hex×16  |ascii|</c>.
    /// </summary>
    public partial class MemoryRowItem : ObservableObject
    {
        /// <summary>Row base address, formatted (e.g. <c>0400</c>).</summary>
        [ObservableProperty]
        private string _address = string.Empty;

        /// <summary>The 16 bytes as space-separated hex.</summary>
        [ObservableProperty]
        private string _hex = string.Empty;

        /// <summary>The 16 bytes as printable ASCII (dots for non-printable).</summary>
        [ObservableProperty]
        private string _ascii = string.Empty;
    }

    /// <summary>
    /// One retired-instruction row from the CPU trace ring (CPU Trace panel, spec §2.11).
    /// </summary>
    public partial class TraceItem : ObservableObject
    {
        /// <summary>Program counter, formatted.</summary>
        [ObservableProperty]
        private string _pc = string.Empty;

        /// <summary>Opcode value, formatted.</summary>
        [ObservableProperty]
        private string _opCode = string.Empty;

        /// <summary>Instruction mnemonic.</summary>
        [ObservableProperty]
        private string _mnemonic = string.Empty;

        /// <summary>Full formatted disassembly + register line.</summary>
        [ObservableProperty]
        private string _text = string.Empty;
    }

    /// <summary>
    /// One watch expression + its evaluated value (Watch panel, spec §2.3).
    /// </summary>
    public partial class WatchItem : ObservableObject
    {
        /// <summary>The watch expression (a register name, or <c>*0xADDR</c> for a memory byte).</summary>
        [ObservableProperty]
        private string _expression = string.Empty;

        /// <summary>The last evaluated value (or <c>(not evaluated)</c>).</summary>
        [ObservableProperty]
        private string _value = "(not evaluated)";
    }

    /// <summary>
    /// One thread row (Threads panel, spec §2.6).
    /// </summary>
    public partial class ThreadItem : ObservableObject
    {
        /// <summary>Thread id.</summary>
        [ObservableProperty]
        private int _id;

        /// <summary>Thread name.</summary>
        [ObservableProperty]
        private string _name = string.Empty;

        /// <summary>Whether this is the current thread (<c>&gt;</c> marker).</summary>
        [ObservableProperty]
        private bool _isCurrent;
    }

    /// <summary>
    /// One line in the Console / DAP-protocol log (spec §2.9 / §2.14).
    /// </summary>
    public partial class LogLineItem : ObservableObject
    {
        /// <summary>The log text.</summary>
        [ObservableProperty]
        private string _text = string.Empty;

        /// <summary>Category tag (info / warn / error / dap / user) — drives the line color.</summary>
        [ObservableProperty]
        private string _category = "info";
    }
}
