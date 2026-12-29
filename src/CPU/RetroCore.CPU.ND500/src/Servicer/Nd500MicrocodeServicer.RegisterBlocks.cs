//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>The register block of each process in the shared memory: where it is, and writing one register in it.</summary>
        private sealed class RegisterBlocks
        {
            private readonly IServicerHost host;

            /// <summary>Creates the blocks on the shared memory of a host.</summary>
            /// <param name="host">The card or station that owns the shared memory.</param>
            public RegisterBlocks(IServicerHost host)
            {
                this.host = host;
            }

            /// <summary>
            /// Physical byte address of the START of the process context (register) block area, as
            /// SINTRAN patched it into control-store cell OFFSET (0o20), or 0 when unknown.
            /// </summary>
            /// <remarks>
            /// <para>
            /// ND-05.017.01 Appendix A.1 "Context block (Register block)": "A pointer to the start of
            /// the context block is patched in location OFFSET (address 20) in the microprogram when
            /// loading the control store. The physical address of the context (register) block can
            /// also be found by the command LIST-MEMORY-CONFIG in the ND5000 Monitor."  The same
            /// appendix gives the addressing: "The context block (register block) is 400B bytes. The
            /// first block is always dummy." and
            ///     Start_Of_Register_Block + 400B + Process_No*400B
            /// </para>
            /// <para>
            /// When this is 0 the card is asked for the patched word, see <see cref="TryGetProcessContextAddress"/>.
            /// </para>
            /// </remarks>
            public uint ContextBlockAreaBase { get; set; }

            /// <summary>
            /// ND-500 PHYSICAL byte address of a process's context block. The microcode addresses
            /// these as process-index &lt;&lt; 8 (011474B/011477B), one block per process 400B = 256
            /// bytes apart; this is the same geometry the start path already uses, hoisted so the
            /// context SWITCH can address a process other than the one being started.
            /// </summary>
            /// <param name="x5cpu">
            /// Process number.
            /// </param>
            /// <param name="address">
            /// The byte address, or 0 when the start of the blocks is not known.
            /// </param>
            /// <returns>
            /// True when the start of the blocks is known.
            /// </returns>
            /// <remarks>
            /// The real base is patched by SINTRAN into control-store cell <c>007773B</c> at CS-load
            /// and read from there; on a live SINTRAN III L, MEMORY-CONFIGURATION reports the register
            /// block at ND-500 page 124B = <c>0x2A000</c>. Until 2026-12-29 a made-up base of <c>0x800</c>
            /// was used when it was not known: that reads unrelated memory and hands the CPU a nonsense
            /// P - measured at <c>0x00210698</c>. Every start seen under SINTRAN found the real base.
            /// </remarks>
            public bool TryGetProcessContextAddress(ushort x5cpu, out uint address)
            {
                uint ctxAreaBase = ContextBlockAreaBase;
                if (ctxAreaBase == 0 && host.TryGetContextBlockAreaBase(out uint patchedBase))
                {
                    ctxAreaBase = patchedBase;
                }
                if (ctxAreaBase == 0)
                {
                    address = 0;
                    return false;
                }
                address = ctxAreaBase + 0x100u + 0x100u * (uint)x5cpu;
                return true;
            }

            /// <summary>
            /// The address of a process's block, for a caller that cannot go on without it.
            /// </summary>
            /// <param name="x5cpu">
            /// Process number.
            /// </param>
            /// <returns>
            /// The byte address.
            /// </returns>
            /// <exception cref="System.InvalidOperationException">
            /// The start of the blocks is not known.
            /// </exception>
            public uint GetProcessContextAddress(ushort x5cpu)
            {
                if (TryGetProcessContextAddress(x5cpu, out uint address))
                {
                    return address;
                }
                throw new System.InvalidOperationException(
                    $"ND-500 process {x5cpu}: the start of the register blocks is not known. SINTRAN writes it into the "
                    + "control store when it loads it (word 007773B on the ND-500, word 20B on the ND-5000).");
            }

            /// <summary>
            /// Writes one 32-bit register into a process's own register block, big-endian halfword
            /// pair, and reports whether the block area base was known.
            /// </summary>
            /// <remarks>
            /// ONE definition, shared by 21B (3WREG, a whole window) and 17B (3DEPR, one register).
            /// The microcode shares it too - both reach the 011542 write helper with
            /// `DP = AM#23 + AM#25`, AM#23 carrying the base from control-store cell 007773B plus the
            /// process number. Keeping them separate is exactly how 3DEPR came to write LIVE
            /// registers while 3WREG wrote memory, so every deposit was silently discarded by the
            /// context load that 3START performs immediately afterwards.
            /// The Nd500AddressBase is folded in here: blockBase is an ND-500 PHYSICAL address while
            /// WriteNd100Word takes an ND-100 emulator byte address (see the 13B/14B copies, and
            /// memory nd500-address-spaces-cost-a-base).
            /// </remarks>
            /// <param name="x5cpu">Process number from the message (X5CPU).</param>
            /// <param name="regNum">0-based register-block index (0 = P).</param>
            /// <param name="value">The 32-bit value to store.</param>
            /// <returns>True when the register was stored; false when no block base is available.</returns>
            public bool TryWriteProcessRegister(ushort x5cpu, int regNum, uint value)
            {
                uint areaBase = ContextBlockAreaBase;
                if (areaBase == 0 && !host.TryGetContextBlockAreaBase(out areaBase))
                {
                    return false;
                }
                uint slot = host.Nd500AddressBase + areaBase + 0x100u + 0x100u * (uint)x5cpu
                            + (uint)(regNum * 4);
                host.WriteNd100Word(slot, (ushort)(value >> 16));
                host.WriteNd100Word(slot + 2, (ushort)value);
                return true;
            }
        }
    }
}
