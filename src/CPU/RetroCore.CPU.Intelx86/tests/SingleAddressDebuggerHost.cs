//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// A debugger with one breakpoint.
    /// </summary>
    internal sealed class SingleAddressDebuggerHost : IDebuggerHost
    {
        private readonly uint _address;

        /// <summary>
        /// Makes the debugger.
        /// </summary>
        /// <param name="address">The linear address to stop at.</param>
        public SingleAddressDebuggerHost(uint address)
        {
            _address = address;
        }

        /// <inheritdoc/>
        public bool HasBreakpoints => true;

        /// <inheritdoc/>
        public bool ShouldBreak(uint pc) => pc == _address;

        /// <inheritdoc/>
        public void OnInstructionExecuted(uint pc, InstructionFlags flags)
        {
        }
    }
}
