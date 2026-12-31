//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Microsoft x64 calling convention: the first two integer arguments in rcx and rdx, the result
//   in rax; rax, rcx, rdx and r8 to r11 may be changed by the callee.
//   System V AMD64 ABI (Linux), 3.2.3 "Parameter Passing": the first two integer arguments in rdi
//   and rsi, the result in rax; rax, rcx, rdx, rsi, rdi and r8 to r11 may be changed by the
//   callee (Figure 3.4, "Register Usage").
//

using System;
using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.NativeCode
{
    /// <summary>
    /// x86-64 pieces every CPU's translator uses.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A block is called as <c>long block(byte* state, long budget)</c> through
    /// <c>delegate* unmanaged[SuppressGCTransition]&lt;byte*, long, long&gt;</c>: the CPU's state
    /// struct as bytes in <see cref="FirstArgument"/>, the most guest instructions it may run in
    /// <see cref="SecondArgument"/> (rcx and rdx on Windows, rdi and rsi on Linux). It returns in
    /// rax how many it ran, and leaves the guest PC in the state. Generated code never calls back
    /// into .NET, which the missing GC transition requires.
    /// </para>
    /// <para>
    /// Generated code may change rax, rcx, rdx and r8 to r11 and no other register: both calling
    /// conventions let a callee change those, so a block saves nothing on either host. It makes no
    /// call and uses no stack.
    /// </para>
    /// <para>
    /// Assembling: <see cref="X64Assembler"/> writes each instruction's bytes as it is called and
    /// lays the jumps out at the end. Before it, Iced's assembler and encoder did that job; Iced's
    /// block encoder, the first step, cost 679 ms of the 870 ms spent translating on the first 2
    /// billion instructions of the RISC-V desktop boot (measured 2026-11-01, 3.4 million x86
    /// instructions, about 200 ns each), and Iced's encoder alone, the second, 64 ns per x86
    /// instruction (measured 2026-11-02).
    /// </para>
    /// </remarks>
    public static class X64Code
    {
        /// <summary>
        /// The register a block's first argument (the state struct) arrives in: rcx on Windows,
        /// rdi on Linux.
        /// </summary>
        public static readonly X64Reg64 FirstArgument = OperatingSystem.IsWindows() ? rcx : rdi;

        /// <summary>
        /// The register a block's second argument (the budget) arrives in: rdx on Windows, rsi on
        /// Linux.
        /// </summary>
        public static readonly X64Reg64 SecondArgument = OperatingSystem.IsWindows() ? rdx : rsi;

        /// <summary>
        /// The machine code an assembler holds, assembled for address 0: generated code uses only
        /// relative jumps within itself, so it runs wherever it is copied.
        /// </summary>
        /// <param name="assembler">
        /// The assembler with the block's instructions.
        /// </param>
        /// <returns>
        /// The bytes.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// A jump goes to a label that is not placed.
        /// </exception>
        public static byte[] Assemble(X64Assembler assembler) => assembler.Assemble();

        /// <summary>
        /// The machine code an assembler holds, assembled for address 0, and where one of its
        /// labels landed.
        /// </summary>
        /// <param name="assembler">
        /// The assembler with the block's instructions.
        /// </param>
        /// <param name="label">
        /// A label placed in the assembler.
        /// </param>
        /// <param name="labelOffset">
        /// The label's offset in the bytes.
        /// </param>
        /// <returns>
        /// The bytes.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// A jump goes to a label that is not placed, or <paramref name="label"/> is not placed.
        /// </exception>
        public static byte[] Assemble(X64Assembler assembler, X64Label label, out int labelOffset) => assembler.Assemble(label, out labelOffset);

        /// <summary>
        /// The block that runs nothing: it returns 0 at once and leaves the state as it was, so the
        /// CPU runs the instruction itself.
        /// </summary>
        /// <returns>
        /// The bytes of <c>xor eax, eax / ret</c>.
        /// </returns>
        public static byte[] LeaveAtOnce()
        {
            X64Assembler a = new X64Assembler();
            a.xor(eax, eax);
            a.ret();
            return Assemble(a);
        }
    }
}
