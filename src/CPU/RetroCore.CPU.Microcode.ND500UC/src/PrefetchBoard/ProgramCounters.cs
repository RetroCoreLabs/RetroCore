//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC.PrefetchBoard
{
    /// <summary>
    /// The three program counter registers: next P, P and saved P.
    /// </summary>
    /// <remarks>
    /// <para>Drawing 5108 sheet 4 (registers), 5109 sheet 1 (clocks) and 5111 sheet 1 (PC-ENABLE), all
    /// ND-500/2. The guide (ND-05.012.01) has the same registers for the ND-500: A,P, A,SP
    /// "saved P", AD,NPC, AD,PC and "SP (old program counter) clock inhibit".</para>
    /// <list type="bullet">
    /// <item><description>Next P loads itself plus the bytes used, or the sum of the address unit.</description></item>
    /// <item><description>P loads from next P.</description></item>
    /// <item><description>Saved P loads on the same clock as P, from the bus that carries P: it gets the
    /// old P. With microword bit 142 it drives that bus itself and so keeps its value.</description></item>
    /// </list>
    /// <para>All registers change on one clock edge, so in the first step of an instruction P gets
    /// the instruction's own address while next P moves past the bytes used.</para>
    /// </remarks>
    public sealed class ProgramCounters
    {
        /// <summary>Next P: the address of the first byte not yet used.</summary>
        public uint Next;

        /// <summary>P: the address of the instruction being executed.</summary>
        public uint P;

        /// <summary>Saved P: what P was before it was last loaded.</summary>
        public uint SavedP;

        /// <summary>
        /// PCINH: a trap stops the clocks that come from the prefetch, so that P still points
        /// at the instruction. The clocks from the microword (AD,PC and AD,NPC) still work.
        /// </summary>
        public bool PrefetchClocksStopped;

        /// <summary>One clock from the prefetch.</summary>
        /// <param name="bytes">Bytes used in this step; they are added to next P.</param>
        /// <param name="loadP">True in the first step of an instruction (PFIRST), or when the
        /// prefetch asks for it (PCC): P loads from next P as it was before this clock.</param>
        /// <param name="keepSaved">Microword bit 142.</param>
        public void PrefetchClock(uint bytes, bool loadP, bool keepSaved)
        {
            if (PrefetchClocksStopped)
            {
                return;
            }

            if (loadP)
            {
                LoadP(keepSaved);
            }

            Next += bytes;
        }

        /// <summary>AD,PC: P loads from next P.</summary>
        /// <param name="keepSaved">Microword bit 142.</param>
        public void LoadP(bool keepSaved)
        {
            if (!keepSaved)
            {
                SavedP = P;
            }

            P = Next;
        }

        /// <summary>
        /// Next P loads from the address unit: AD,NPC, PRF,START and a branch that is taken.
        /// </summary>
        /// <param name="address">The sum of the address unit.</param>
        public void LoadNext(uint address)
        {
            Next = address;
        }
    }
}
