//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// The register and context block layout shared by SREGBL, LREGBL, SCNTXT and LCNTXT.
        /// </summary>
        /// <remarks>
        /// The manual's mask table (16.27) is numbered in OCTAL, and the B30 store loop STORERG_1
        /// @011630 confirms it: BM21 is PS and BM26 is CED. In decimal, bits 0 to 15 select P L B R
        /// I1-I4 A1-A4 E1-E4 and each sits at its own word 0 to 15; bit 16 is STS, which is ST1 at
        /// word 16 and ST2 at word 17; bits 17 to 23 are PS TOS LL HL THA CED CAD at words 18 to
        /// 24; bit 24 is MIC at words 27 and 28; bits 25 to 28 are OTE CTE MTE TEMM, two words
        /// each, at 29 to 36. Each selected word sits at its FIXED slot, word times four from the
        /// block's address - the words are not packed in mask order.
        /// </remarks>
        private const int RegBlockMaskBits = 29;

        // TEMM, second word: the last register in the block.
        private const int RegBlockLastWord = 36;

        /// <summary>The words a mask bit selects, 0, 1 or 2 of them.</summary>
        private static int RegBlockWords(int bit, int[] words)
        {
            if (bit <= 15) { words[0] = bit; return 1; }
            if (bit == 16) { words[0] = 16; words[1] = 17; return 2; }   // STS: ST1 then ST2
            if (bit <= 23) { words[0] = bit + 1; return 1; }             // PS TOS LL HL THA CED CAD
            if (bit <= 28)                                               // MIC OTE CTE MTE TEMM
            {
                words[0] = bit == 24 ? 27 : 29 + 2 * (bit - 25);
                words[1] = words[0] + 1;
                return 2;
            }
            return 0;
        }

        /// <summary>The register a block word holds, or null for the MIC words, which are not modelled.</summary>
        private uint? ReadRegBlockWord(int word)
        {
            switch (word)
            {
                case 0: return regs.P;
                case 1: return regs.L;
                case 2: return regs.B;
                case 3: return regs.R;
                case 4: return regs.I1;
                case 5: return regs.I2;
                case 6: return regs.I3;
                case 7: return regs.I4;
                case 8: return regs.A1;
                case 9: return regs.A2;
                case 10: return regs.A3;
                case 11: return regs.A4;
                case 12: return regs.E1;
                case 13: return regs.E2;
                case 14: return regs.E3;
                case 15: return regs.E4;
                case 16: return regs.ST.ST1;
                case 17: return regs.ST.ST2;
                case 18: return regs.PS;
                case 19: return regs.TOS;
                case 20: return regs.LL;
                case 21: return regs.HL;
                case 22: return regs.THA;
                case 23: return regs.CED;
                case 24: return regs.CAD;
                case 29: return regs.OTE1;
                case 30: return regs.OTE2;
                case 31: return regs.CTE1;
                case 32: return regs.CTE2;
                case 33: return regs.MTE1;
                case 34: return regs.MTE2;
                case 35: return regs.TEMM1;
                case 36: return regs.TEMM2;
                default: return null;
            }
        }

        private void WriteRegBlockWord(int word, uint value)
        {
            switch (word)
            {
                case 0: regs.P = value; break;
                case 1: regs.L = value; break;
                case 2: regs.B = value; break;
                case 3: regs.R = value; break;
                case 4: regs.I1 = value; break;
                case 5: regs.I2 = value; break;
                case 6: regs.I3 = value; break;
                case 7: regs.I4 = value; break;
                case 8: regs.A1 = value; break;
                case 9: regs.A2 = value; break;
                case 10: regs.A3 = value; break;
                case 11: regs.A4 = value; break;
                case 12: regs.E1 = value; break;
                case 13: regs.E2 = value; break;
                case 14: regs.E3 = value; break;
                case 15: regs.E4 = value; break;
                case 16: regs.ST.ST1 = value; break;
                case 17: regs.ST.ST2 = value; break;
                case 18: regs.PS = value; break;
                case 19: regs.TOS = value; break;
                case 20: regs.LL = value; break;
                case 21: regs.HL = value; break;
                case 22: regs.THA = value; break;
                case 23: regs.CED = value; break;
                case 24: regs.CAD = value; break;
                case 29: regs.OTE1 = value; break;
                case 30: regs.OTE2 = value; break;
                case 31: regs.CTE1 = value; break;
                case 32: regs.CTE2 = value; break;
                case 33: regs.MTE1 = value; break;
                case 34: regs.MTE2 = value; break;
                case 35: regs.TEMM1 = value; break;
                case 36: regs.TEMM2 = value; break;
                default: break;   // the MIC words are left alone
            }
        }

        /// <summary>
        /// The bits of the mask that count in ordinary mode: P to E4, STS, TOS, LL, HL, MIC and OTE.
        /// </summary>
        /// <remarks>
        /// ND-5000 microprogram, MICRO-5800-B30 011371B: mask AND 00307377777B. The manual (16.27) names ST2, PS, CED, CAD, CTE, MTE and TEMM as not to be changed;
        /// the microprogram leaves out THA (bit 21) too and lets ST2 come with STS (bit 16).
        /// </remarks>
        private const uint OrdinaryModeMask = 0x031DFFFFu;

        /// <summary>
        /// Stores the selected registers in the block at their fixed word slots.
        /// </summary>
        /// <param name="mask">
        /// The mask operand.
        /// </param>
        /// <param name="blockAddress">
        /// The address of the block.
        /// </param>
        /// <param name="physical">
        /// True for a physical address (SCNTXT), false for a logical one (SREGBL).
        /// </param>
        private void StoreRegisterBlock(uint mask, uint blockAddress, bool physical)
        {
            int[] words = new int[2];
            for (int bit = 0; bit < RegBlockMaskBits; bit++)
            {
                if ((mask >> bit & 1) == 0) continue;
                int n = RegBlockWords(bit, words);
                for (int k = 0; k < n; k++)
                {
                    uint? value = ReadRegBlockWord(words[k]);
                    if (value.HasValue)
                    {
                        uint place = blockAddress + (uint)words[k] * 4u;
                        if (physical)
                        {
                            cpu.WritePhysical32(place, value.Value);
                        }
                        else
                        {
                            cpu.WriteVirtualMemory32(place, value.Value);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Loads the selected registers from the block at their fixed word slots.
        /// </summary>
        /// <param name="mask">
        /// The mask operand.
        /// </param>
        /// <param name="blockAddress">
        /// The address of the block.
        /// </param>
        /// <param name="physical">
        /// True for a physical address (LCNTXT), false for a logical one (LREGBL).
        /// </param>
        /// <remarks>
        /// All words are read before a register changes: the block is read in the domain that the instruction started in, also when CED is one of the registers
        /// (the microprogram loads the new PS and CED into memory management last, 011514B to 011516B), and a read that fails leaves the registers as they were.
        /// </remarks>
        private void LoadRegisterBlock(uint mask, uint blockAddress, bool physical)
        {
            int[] words = new int[2];
            System.Span<uint> values = stackalloc uint[RegBlockLastWord + 1];
            ulong loaded = 0;
            for (int bit = 0; bit < RegBlockMaskBits; bit++)
            {
                if ((mask >> bit & 1) == 0) continue;
                int n = RegBlockWords(bit, words);
                for (int k = 0; k < n; k++)
                {
                    if (ReadRegBlockWord(words[k]).HasValue)
                    {
                        uint place = blockAddress + (uint)words[k] * 4u;
                        values[words[k]] = physical ? cpu.ReadPhysical32(place) : cpu.ReadVirtualMemory32(place);
                        loaded |= 1ul << words[k];
                    }
                }
            }

            uint domainBefore = regs.CED;
            for (int word = 0; word <= RegBlockLastWord; word++)
            {
                if ((loaded >> word & 1) != 0)
                {
                    WriteRegBlockWord(word, values[word]);
                }
            }

            // THA and PIA belong to the domain: after a change of domain they are those in her table. A THA that the block brought (word 22) stays.
            if (regs.CED != domainBefore)
            {
                cpu.TakeStateOfDomain();
                if ((loaded >> 22 & 1) != 0)
                {
                    regs.THA = values[22];
                }
            }
        }
    }
}
