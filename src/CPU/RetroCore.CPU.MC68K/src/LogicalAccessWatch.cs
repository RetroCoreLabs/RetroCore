//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Stands in <see cref="CpuState.Translator"/> while a debugger has a data breakpoint on a logical address, and
    /// tells it of every byte of data the program reads or writes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It refuses every translation. <see cref="MemoryAccess"/> has a branch for a refused translation anyway, and
    /// there it does the access the way the machine does it without the watch, and reports it. So the CPU has no
    /// extra test on any access while nothing is watched, and one place serves all three ways to memory: the
    /// machine's own translator (Atari ST, Sun-2, Sun-3), the MMU of the 68030 (Mac IIci) and the plain bus.
    /// </para>
    /// <para>
    /// The debugger sets and clears the watch from its own thread while the CPU runs. The CPU looks at
    /// <see cref="CpuState.Translator"/> more than once for an access, so only the CPU itself takes the watch away,
    /// after an instruction fetch: see <see cref="LeaveIfDone"/>.
    /// </para>
    /// </remarks>
    internal sealed class LogicalAccessWatch : IAddressTranslator
    {
        private readonly object _gate;
        private volatile MemoryAccessedHandler? _handler;

        /// <summary>
        /// Makes a watch.
        /// </summary>
        /// <param name="inner">
        /// The translator the machine has, or null.
        /// </param>
        /// <param name="handler">
        /// Told of each byte.
        /// </param>
        /// <param name="gate">
        /// Held while the watch is set, cleared or taken away.
        /// </param>
        public LogicalAccessWatch(IAddressTranslator? inner, MemoryAccessedHandler handler, object gate)
        {
            Inner = inner;
            _handler = handler;
            _gate = gate;
        }

        /// <summary>
        /// The translator the machine has, or null when the CPU uses its own MMU or none.
        /// </summary>
        public IAddressTranslator? Inner { get; }

        /// <summary>
        /// Gives the machine's translator, whether or not a watch stands in front of it. For the debugger's looks,
        /// which must not be reported.
        /// </summary>
        /// <param name="translator">
        /// The value of <see cref="CpuState.Translator"/>.
        /// </param>
        /// <returns>
        /// The machine's translator, or null when it has none.
        /// </returns>
        public static IAddressTranslator? Without(IAddressTranslator? translator)
            => translator is LogicalAccessWatch watch ? watch.Inner : translator;

        /// <summary>
        /// Sets who is told. The caller holds the gate.
        /// </summary>
        /// <param name="handler">
        /// Told of each byte, or null to end the watch.
        /// </param>
        public void SetHandler(MemoryAccessedHandler? handler) => _handler = handler;

        /// <summary>
        /// Puts the machine's own translator back when the debugger has cleared the watch. Only for the CPU, after
        /// the last word of a fetch, where no part of the access is left to do.
        /// </summary>
        /// <param name="cpu">
        /// The CPU's state.
        /// </param>
        public void LeaveIfDone(ref CpuState cpu)
        {
            if (_handler != null) return;
            lock (_gate)
            {
                if (_handler == null) cpu.Translator = Inner;
            }
        }

        /// <summary>
        /// Tells the debugger of one data access, byte by byte.
        /// </summary>
        /// <param name="cpu">
        /// The CPU's state, with the function code of the access.
        /// </param>
        /// <param name="address">
        /// Logical address of the first byte.
        /// </param>
        /// <param name="value">
        /// The data, in the low bytes.
        /// </param>
        /// <param name="bytes">
        /// How many bytes: 1, 2 or 4.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        public void Report(ref CpuState cpu, uint address, uint value, int bytes, bool isWrite)
        {
            // Only the program's and data's address spaces are memory (function codes 1, 2, 5 and 6, M68000 Family
            // Programmer's Reference Manual). MOVES with code 3 reaches the MMU's registers on a Sun.
            if ((cpu.FunctionCode & 3) is 0 or 3) return;
            MemoryAccessType type = isWrite ? MemoryAccessType.Write : MemoryAccessType.Read;
            for (int i = 0; i < bytes; i++)
            {
                _handler?.Invoke((address + (uint)i) & cpu.AddressMask, 0, (byte)(value >> (8 * (bytes - 1 - i))), isWrite, "cpu", type);
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Always false: see the remarks of the class.
        /// </remarks>
        public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel, out uint physicalAddr, out int space, out TranslationFault fault)
            => Refuse(out physicalAddr, out space, out fault);

        /// <inheritdoc/>
        public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride, out uint physicalAddr, out int space, out TranslationFault fault)
            => Inner?.TranslateAtContext(virtualAddr, kind, sideChannel, contextOverride, out physicalAddr, out space, out fault)
                ?? Refuse(out physicalAddr, out space, out fault);

        /// <inheritdoc/>
        public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel, out uint physicalAddr, out int space, out TranslationFault fault)
            => Inner?.TestAddress(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault)
                ?? Refuse(out physicalAddr, out space, out fault);

        /// <inheritdoc/>
        public void Flush(FlushScope scope, int context, uint virtualAddr) => Inner?.Flush(scope, context, virtualAddr);

        /// <inheritdoc/>
        public void Reset() => Inner?.Reset();

        /// <inheritdoc/>
        /// <remarks>
        /// Not raised: the watch tells its own handler.
        /// </remarks>
        public event MemoryAccessedHandler? VirtualMemoryAccessed
        {
            add { }
            remove { }
        }

        private static bool Refuse(out uint physicalAddr, out int space, out TranslationFault fault)
        {
            physicalAddr = 0;
            space = 0;
            fault = TranslationFault.BusError;
            return false;
        }
    }
}
