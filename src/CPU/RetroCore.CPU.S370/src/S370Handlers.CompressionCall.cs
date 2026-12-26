//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// CMPSC R1,R2 (B263): COMPRESSION CALL, part of the instruction extension
    /// (<see cref="S370Facility.InstructionExtension"/>).
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> SA22-7832-13 pages 7-171 to 7-189 and Appendix D (dictionary
    /// formats, compression and expansion processes, pages D-1 to D-13), 24-bit addressing
    /// mode on bits 32-63 of the registers.</para>
    /// <para><b>Registers.</b> GR0 bits (64-bit numbering): 47 ST symbol translation, 48-51 CDSS
    /// (1-5: 9-13-bit symbols), 54 F1 format-1 sibling descriptors, 55 E expansion. GR1:
    /// dictionary origin (bits 40-51, 4K boundary), offset to the symbol-translation table
    /// (bits 52-60, times 128), compressed-data bit number CBN (bits 61-63).</para>
    /// <para><b>Model choices</b> the manual leaves open, made here:</para>
    ///  - The entropy-encoding, order-preserving and CMPSC-enhancement facilities are NOT installed: bits 44, 45 and 46 of GR0 are ignored (the manual says each is "only meaningful when the facility is installed").
    ///  - Examine-child bits are honoured (the figure's preferred path): a matched child with its bit zero ends the match there.
    ///  - After a mismatch on a child's additional extension characters the search goes on with the remaining children (page D-3 allows ending or continuing; continuing gives the best match).
    ///  - Nonzero ACT or D in an alphabet entry only positions the child characters (page D-11 note 1, second choice).
    ///  - Child and predecessor pointers are 13 bits; an index symbol wider than the CDSS is stored truncated to CDSS bits.
    ///  - Expansion uses method 1 throughout: a preceded entry's characters go to the current origin plus its offset, an unpreceded entry's at the origin; the origin then advances by PSL + OFST of the first entry. Predecessor pointers below 256 are looked up in the dictionary.
    ///  - Bits to the right of the last compressed bit in a partly filled byte are left unchanged.
    ///  - A data exception (DXC 0) is raised after more than 260 child and sibling characters under one parent, or more than 127 entries in one expansion.
    ///  - The CPU-determined amount is 256 symbols.
    /// </remarks>
    public static partial class S370Handlers
    {
        /// <summary>Largest number of children examined under one parent (page 7-179: "at least 260").</summary>
        private const int CmpscChildLimit = 260;

        /// <summary>Largest number of expansion-dictionary entries for one symbol (page 7-179: "at least 127").</summary>
        private const int CmpscEntryLimit = 127;

        /// <summary>CMPSC R1,R2 (B263): compress or expand. CC 0 end of second operand, 1 end of first, 3 CPU-determined amount.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CMPSC(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            uint g0 = r.GetGeneral(0);
            int cdss = (int)((g0 >> 12) & 0xF);
            if ((r1 & 1) != 0 || (r2 & 1) != 0 || cdss < 1 || cdss > 5)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if ((g0 & 0x100) != 0) Expand(cpu, r1, r2, cdss);
            else Compress(cpu, r1, r2, cdss, (g0 & 0x10000) != 0, (g0 & 0x200) != 0);
        }

        /// <summary>Compression (Figure 7-201).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">Compressed-data (destination) pair.</param>
        /// <param name="r2">Source pair.</param>
        /// <param name="cdss">Compressed-data symbol size code, 1-5.</param>
        /// <param name="translate">Symbol translation (GR0 bit 47).</param>
        /// <param name="format1">Format-1 sibling descriptors (GR0 bit 54).</param>
        private static void Compress(S370Cpu cpu, int r1, int r2, int cdss, bool translate, bool format1)
        {
            S370Registers r = cpu.Registers;
            int bits = 8 + cdss;
            uint g1 = r.GetGeneral(1);
            uint dict = g1 & 0x00FFF000u;
            uint expansion = dict + (512u << (cdss - 1)) * 8;
            uint stt = dict + (((g1 >> 3) & 0x1FF) << 7);
            int cbn = (int)(g1 & 7);
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint l1 = r.GetGeneral(r1 + 1);
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            uint l2 = r.GetGeneral(r2 + 1);
            int cc = 3;
            for (int n = 0; n < 256; n++)
            {
                if (l2 == 0)
                {
                    cc = 0;
                    break;
                }

                if ((ulong)l1 * 8 < (ulong)(cbn + bits))
                {
                    cc = 1;
                    break;
                }

                int found = MatchSymbol(cpu, dict, expansion, format1, a2, l2, out uint symbol);
                if (found <= 0)
                {
                    cc = -1;
                    break;
                }

                uint value = symbol & ((1u << bits) - 1);
                if (translate)
                {
                    uint e = (stt + (symbol << 1)) & S370Cpu.AddressMask24;
                    if (!cpu.CheckOperand(e, 2, 1, false))
                    {
                        cc = -1;
                        break;
                    }

                    value = cpu.Read16(e) & ((1u << bits) - 1);
                }

                if (!PutBits(cpu, a1, cbn, value, bits))
                {
                    cc = -1;
                    break;
                }

                int total = cbn + bits;
                a1 = (a1 + (uint)(total >> 3)) & S370Cpu.AddressMask24;
                l1 -= (uint)(total >> 3);
                cbn = total & 7;
                a2 = (a2 + (uint)found) & S370Cpu.AddressMask24;
                l2 -= (uint)found;
            }

            SetPair(r, r1, a1, l1);
            SetPair(r, r2, a2, l2);
            r.SetGeneral(1, (g1 & ~7u) | (uint)cbn);
            if (cc >= 0) r.ConditionCode = cc;
        }

        /// <summary>
        /// Find the longest dictionary match for the source at <paramref name="a2"/>.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="dict">Compression dictionary origin.</param>
        /// <param name="expansion">Expansion dictionary origin (second halves of format-1 sibling descriptors).</param>
        /// <param name="format1">Format-1 sibling descriptors.</param>
        /// <param name="a2">Source address.</param>
        /// <param name="l2">Source bytes left (at least one).</param>
        /// <param name="symbol">The index symbol.</param>
        /// <returns>Source bytes matched; 0 after an exception.</returns>
        private static int MatchSymbol(S370Cpu cpu, uint dict, uint expansion, bool format1, uint a2, uint l2, out uint symbol)
        {
            symbol = 0;
            if (!cpu.CheckOperand(a2, 1, 1, false)) return 0;
            uint parent = cpu.Read8(a2);
            uint pos = 1;
            bool alphabet = true;
            while (true)
            {
                if (!ReadEntry(cpu, dict, parent, out ulong entry)) return 0;
                int cct = (int)(entry >> 61);
                if (cct == 0 || pos >= l2)
                {
                    symbol = parent;
                    return (int)pos;
                }

                if (!cpu.CheckOperand((a2 + pos) & S370Cpu.AddressMask24, 1, 1, false)) return 0;
                uint c = cpu.Read8((a2 + pos) & S370Cpu.AddressMask24);

                // Layout (page D-11): CCT 0-2; CCT=1: X 3, ACT 8-10; CCT>1: X 3-7, YY 8-9, D 10; CPTR 11-23; ECs then CCs from byte 3.
                uint cptr = (uint)(entry >> 40) & 0x1FFF;
                int aec = cct == 1 ? (int)((entry >> 53) & 7) : (int)((entry >> 53) & 1);
                if (aec > 4) aec = 4;
                int ccs;
                bool siblings;
                if (cct == 1)
                {
                    ccs = 1;
                    siblings = false;
                }
                else
                {
                    int max = aec == 1 ? 5 : 6;
                    if (cct > max) cct = max;
                    siblings = cct == max;
                    ccs = siblings ? cct - 1 : cct;
                }

                int examined = 0;
                uint matched = 0;
                uint matchedLength = 0;
                int result = 0;
                for (int k = 0; k < ccs && result == 0; k++)
                {
                    int shift = 8 * (4 - aec - k);
                    if ((byte)(entry >> shift) != c) continue;
                    bool examine = cct == 1 ? ((entry >> 60) & 1) != 0 : ((entry >> (60 - k)) & 1) != 0;
                    result = TryChild(cpu, dict, cptr + (uint)k, examine, a2, pos, l2, out matched, out matchedLength);
                    if (result < 0) return 0;
                }

                if (result == 0 && siblings)
                {
                    uint sd = cptr + (uint)ccs;
                    bool first = true;
                    while (result == 0)
                    {
                        if (!ReadEntry(cpu, dict, sd, out ulong d)) return 0;
                        ulong d2 = 0;
                        int count;
                        bool more;
                        int scStart;
                        if (format1)
                        {
                            if (!ReadEntry(cpu, expansion, sd, out d2)) return 0;
                            count = (int)(d >> 60);
                            if (count == 0) count = 15;
                            more = count == 15;
                            if (more) count = 14;
                            scStart = 2;
                        }
                        else
                        {
                            count = (int)(d >> 61);
                            more = count == 0;
                            if (more) count = 7;
                            scStart = 1;
                        }

                        for (int s = 1; s <= count && result == 0; s++)
                        {
                            if (++examined > CmpscChildLimit)
                            {
                                cpu.DataException(S370Cpu.DxcGeneralOperand);
                                return 0;
                            }

                            int byteIndex = scStart + s - 1;
                            byte sc = byteIndex < 8 ? (byte)(d >> (8 * (7 - byteIndex))) : (byte)(d2 >> (8 * (15 - byteIndex)));
                            if (sc != c) continue;
                            int yBits = format1 ? 12 : 5;
                            bool examine;
                            if (s <= yBits)
                            {
                                examine = ((d >> (63 - (format1 ? 3 : 2) - s)) & 1) != 0;
                            }
                            else
                            {
                                // Siblings 6-7 (or 13-14) of the first descriptor: the parent's YY bits; else always examined.
                                examine = !first || alphabet || cct < 2 || ((entry >> (55 - (s - yBits - 1))) & 1) != 0;
                            }

                            result = TryChild(cpu, dict, sd + (uint)s, examine, a2, pos, l2, out matched, out matchedLength);
                            if (result < 0) return 0;
                        }

                        if (!more) break;
                        sd += (uint)count + 1;
                        first = false;
                    }
                }

                if (result == 0)
                {
                    symbol = parent;
                    return (int)pos;
                }

                if (result == 2)
                {
                    // Matched a child that is not examined further: it is the symbol.
                    symbol = matched;
                    return (int)(pos + matchedLength);
                }

                parent = matched;
                pos += matchedLength;
                alphabet = false;
            }
        }

        /// <summary>Try one child whose child or sibling character equals the next source byte.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="dict">Compression dictionary origin.</param>
        /// <param name="child">The child index.</param>
        /// <param name="examine">The examine-child bit.</param>
        /// <param name="a2">Source address.</param>
        /// <param name="pos">Source bytes already matched.</param>
        /// <param name="l2">Source length.</param>
        /// <param name="matched">The child index on a match.</param>
        /// <param name="length">Source bytes the child matched.</param>
        /// <returns>0 no match, 1 match (continue with the child as parent), 2 match and stop, -1 exception.</returns>
        private static int TryChild(S370Cpu cpu, uint dict, uint child, bool examine, uint a2, uint pos, uint l2, out uint matched, out uint length)
        {
            matched = child & 0x1FFF;
            length = 1;
            if (!examine) return 2;
            if (!ReadEntry(cpu, dict, matched, out ulong e)) return -1;
            int cct = (int)(e >> 61);
            int aec = cct <= 1 ? (int)((e >> 53) & 7) : (int)((e >> 53) & 1);
            if (aec > 4) aec = 4;
            if (pos + 1 + (uint)aec > l2) return 0;
            for (int k = 0; k < aec; k++)
            {
                uint at = (a2 + pos + 1 + (uint)k) & S370Cpu.AddressMask24;
                if (!cpu.CheckOperand(at, 1, 1, false)) return -1;
                if (cpu.Read8(at) != (byte)(e >> (8 * (4 - k)))) return 0;
            }

            length = 1 + (uint)aec;
            return 1;
        }

        /// <summary>Expansion (Figure 7-203, method 1).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">Expanded-data (destination) pair.</param>
        /// <param name="r2">Compressed-data pair.</param>
        /// <param name="cdss">Compressed-data symbol size code, 1-5.</param>
        private static void Expand(S370Cpu cpu, int r1, int r2, int cdss)
        {
            S370Registers r = cpu.Registers;
            int bits = 8 + cdss;
            uint g1 = r.GetGeneral(1);
            uint dict = g1 & 0x00FFF000u;
            int cbn = (int)(g1 & 7);
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint l1 = r.GetGeneral(r1 + 1);
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            uint l2 = r.GetGeneral(r2 + 1);
            int cc = 3;
            for (int n = 0; n < 256; n++)
            {
                bool sourceEnd = (ulong)l2 * 8 < (ulong)(cbn + bits);
                if (sourceEnd)
                {
                    cc = 0;
                    break;
                }

                if (l1 == 0)
                {
                    cc = 1;
                    break;
                }

                if (!GetBits(cpu, a2, cbn, bits, out uint symbol))
                {
                    cc = -1;
                    break;
                }

                int produced = ExpandSymbol(cpu, dict, symbol, a1, l1);
                if (produced == 0)
                {
                    cc = 1;
                    break;
                }

                if (produced < 0)
                {
                    cc = -1;
                    break;
                }

                a1 = (a1 + (uint)produced) & S370Cpu.AddressMask24;
                l1 -= (uint)produced;
                int total = cbn + bits;
                a2 = (a2 + (uint)(total >> 3)) & S370Cpu.AddressMask24;
                l2 -= (uint)(total >> 3);
                cbn = total & 7;
            }

            // Filling the first operand exactly sets CC 1 at once, CC 0 when the source also ended (page 7-180).
            if (cc == 3 && l1 == 0) cc = (ulong)l2 * 8 < (ulong)(cbn + bits) ? 0 : 1;
            SetPair(r, r1, a1, l1);
            SetPair(r, r2, a2, l2);
            r.SetGeneral(1, (g1 & ~7u) | (uint)cbn);
            if (cc >= 0) r.ConditionCode = cc;
        }

        /// <summary>Expand one index symbol at <paramref name="a1"/>.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="dict">Expansion dictionary origin.</param>
        /// <param name="symbol">The index symbol.</param>
        /// <param name="a1">Current origin.</param>
        /// <param name="l1">Bytes left (at least one).</param>
        /// <returns>Bytes the origin advances; 0 when they do not fit; -1 after an exception.</returns>
        private static int ExpandSymbol(S370Cpu cpu, uint dict, uint symbol, uint a1, uint l1)
        {
            if (symbol < 256)
            {
                if (!cpu.CheckOperand(a1, 1, 1, true)) return -1;
                cpu.Write8(a1, (byte)symbol);
                return 1;
            }

            if (!ReadEntry(cpu, dict, symbol, out ulong e)) return -1;
            int psl = (int)(e >> 61);
            if (psl > 5) psl = 5;
            int advance = psl == 0 ? (int)((e >> 56) & 7) : psl + (int)(e & 0xFF);
            if ((uint)advance > l1) return 0;
            for (int count = 0; ; count++)
            {
                if (count > CmpscEntryLimit)
                {
                    cpu.DataException(S370Cpu.DxcGeneralOperand);
                    return -1;
                }

                if (psl == 0)
                {
                    // Unpreceded: CSL (bits 5-7) characters from byte 1, at the origin.
                    int csl = (int)((e >> 56) & 7);
                    if (csl == 0)
                    {
                        cpu.DataException(S370Cpu.DxcGeneralOperand);
                        return -1;
                    }

                    return StoreCharacters(cpu, e, 1, csl, a1) ? advance : -1;
                }

                // Preceded: PSL characters from byte 2 at origin + OFST, then the predecessor.
                if (!StoreCharacters(cpu, e, 2, psl, (a1 + (uint)(e & 0xFF)) & S370Cpu.AddressMask24)) return -1;
                uint pptr = (uint)(e >> 48) & 0x1FFF;
                if (!ReadEntry(cpu, dict, pptr, out e)) return -1;
                psl = (int)(e >> 61);
                if (psl > 5) psl = 5;
            }
        }

        /// <summary>Store <paramref name="count"/> characters of an entry from byte <paramref name="from"/>.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="e">The entry.</param>
        /// <param name="from">First byte, 1 or 2.</param>
        /// <param name="count">Characters.</param>
        /// <param name="at">Where the first goes.</param>
        /// <returns>False after an exception.</returns>
        private static bool StoreCharacters(S370Cpu cpu, ulong e, int from, int count, uint at)
        {
            if (from + count > 8) count = 8 - from;
            if (!cpu.CheckOperand(at, (uint)count, 1, true)) return false;
            for (int k = 0; k < count; k++)
            {
                cpu.Write8((at + (uint)k) & S370Cpu.AddressMask24, (byte)(e >> (8 * (7 - from - k))));
            }

            return true;
        }

        /// <summary>Fetch the eight-byte dictionary entry <paramref name="index"/>.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="dict">Dictionary origin.</param>
        /// <param name="index">The entry index.</param>
        /// <param name="entry">The entry.</param>
        /// <returns>False after an access exception.</returns>
        private static bool ReadEntry(S370Cpu cpu, uint dict, uint index, out ulong entry)
        {
            entry = 0;
            uint a = (dict + (index << 3)) & S370Cpu.AddressMask24;
            if (!cpu.CheckOperand(a, 8, 1, false)) return false;
            entry = Read64(cpu, a);
            return true;
        }

        /// <summary>Store <paramref name="bits"/> bits of <paramref name="value"/> starting at bit <paramref name="cbn"/> of the byte at <paramref name="a"/>; other bits of the bytes touched are kept.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="a">The first byte.</param>
        /// <param name="cbn">Bit number 0-7.</param>
        /// <param name="value">The value.</param>
        /// <param name="bits">9-13.</param>
        /// <returns>False after an exception.</returns>
        private static bool PutBits(S370Cpu cpu, uint a, int cbn, uint value, int bits)
        {
            uint bytes = (uint)((cbn + bits + 7) >> 3);
            if (!cpu.CheckOperand(a, bytes, 1, true)) return false;
            uint word = 0;
            for (uint k = 0; k < bytes; k++) word = (word << 8) | cpu.Read8((a + k) & S370Cpu.AddressMask24);
            int shift = (int)(bytes * 8) - cbn - bits;
            uint mask = ((1u << bits) - 1) << shift;
            word = (word & ~mask) | (value << shift);
            for (uint k = 0; k < bytes; k++)
            {
                cpu.Write8((a + k) & S370Cpu.AddressMask24, (byte)(word >> (int)(8 * (bytes - 1 - k))));
            }

            return true;
        }

        /// <summary>Fetch <paramref name="bits"/> bits starting at bit <paramref name="cbn"/> of the byte at <paramref name="a"/>.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="a">The first byte.</param>
        /// <param name="cbn">Bit number 0-7.</param>
        /// <param name="bits">9-13.</param>
        /// <param name="value">The bits.</param>
        /// <returns>False after an exception.</returns>
        private static bool GetBits(S370Cpu cpu, uint a, int cbn, int bits, out uint value)
        {
            value = 0;
            uint bytes = (uint)((cbn + bits + 7) >> 3);
            if (!cpu.CheckOperand(a, bytes, 1, false)) return false;
            uint word = 0;
            for (uint k = 0; k < bytes; k++) word = (word << 8) | cpu.Read8((a + k) & S370Cpu.AddressMask24);
            value = (word >> ((int)(bytes * 8) - cbn - bits)) & ((1u << bits) - 1);
            return true;
        }
    }
}
