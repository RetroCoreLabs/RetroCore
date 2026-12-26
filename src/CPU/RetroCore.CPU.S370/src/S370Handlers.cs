//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The instruction handlers, one static method per instruction, grouped by kind in the
    /// partial files <c>S370Handlers.*.cs</c>.
    /// </summary>
    /// <remarks>
    /// <para>Every handler has the shape of <see cref="S370OpHandler"/>. It is called after the
    /// fetch has moved the PSW instruction address past the instruction, so a branch writes
    /// the target and everything else leaves the address alone.</para>
    /// <para>Which handler runs which operation code is metadata: the Handler column of
    /// <see cref="S370Opcodes"/>. A row with no handler yet names <see cref="NotModeled"/>,
    /// which stops the CPU loudly.</para>
    /// </remarks>
    public static partial class S370Handlers
    {
        /// <summary>
        /// Raise the operation exception: the code is unassigned or not installed on this model.
        /// </summary>
        /// <param name="cpu">
        /// The CPU.
        /// </param>
        /// <param name="instruction">
        /// The instruction bytes (unused).
        /// </param>
        /// <remarks>
        /// GA22-6821-8 page 156: the operation is suppressed and the instruction-length code is
        /// 1, 2 or 3, the length that bits 0-1 of the code give.
        /// </remarks>
        public static void OperationException(S370Cpu cpu, ulong instruction)
        {
            cpu.ProgramInterruption(S370ProgramInterruption.Operation);
        }

        /// <summary>
        /// Stop the CPU: the instruction exists on this model but its handler is not written yet.
        /// </summary>
        /// <param name="cpu">
        /// The CPU.
        /// </param>
        /// <param name="instruction">
        /// The instruction bytes (unused).
        /// </param>
        public static void NotModeled(S370Cpu cpu, ulong instruction)
        {
            cpu.StopNotModeled();
        }
    }
}
