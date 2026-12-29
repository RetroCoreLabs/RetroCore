//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The debugger's watch over the operands in storage.
    /// </summary>
    /// <remarks>
    /// While somebody watches, the direct way to main storage is closed, so every operand goes over the bus, and there
    /// each access is told. The direct way itself has nothing to test.
    /// </remarks>
    public sealed partial class S370Cpu
    {
        private MemoryAccessedHandler? _dataWatcher;

        /// <inheritdoc/>
        /// <remarks>
        /// The address is the logical one, as in the PSW and in a breakpoint, where
        /// <see cref="ReadByteForDebugger"/> takes an absolute one; they differ only with translation on or a nonzero
        /// prefix. Not told, as they have no logical address: the PSWs and codes of an interruption, the translation
        /// tables, the interval timer, and what channels move.
        /// </remarks>
        public override bool WatchLogicalAccesses(MemoryAccessedHandler? handler)
        {
            _dataWatcher = handler;
            UseStorageWindow();
            return true;
        }

        // Tells the bytes of an operand, the highest-order one first, as they stand in storage. The subject of an
        // EXECUTE is read in the same way, but while EXECUTE is still the current instruction: that is a fetch. The callers
        // look for a watcher themselves, so a CPU without one makes no call.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void TellData(uint address, uint value, int bytes, bool isWrite)
        {
            int op = (int)(_currentCode >> 40);
            if (_currentKnown && (op == 0x44 || (op == 0xC6 && ((_currentCode >> 32) & 0x0F) == 0))) return;
            for (int n = 0; n < bytes; n++)
            {
                _dataWatcher?.Invoke((address + (uint)n) & AddressMask24, 0, (byte)(value >> (8 * (bytes - 1 - n))), isWrite, "cpu", isWrite ? MemoryAccessType.Write : MemoryAccessType.Read);
            }
        }
    }
}
