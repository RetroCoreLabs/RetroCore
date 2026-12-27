//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The CONVERT grid (0xFD44..0xFD65, six data types, five targets each) must dispatch
    /// <c>dt XCONV</c> to the B30 routine named <c>&lt;dt&gt;CONV&lt;X&gt;</c>: the instruction's
    /// data type is the SOURCE, the mnemonic's letter is the TARGET.
    /// <para>
    /// Found 2026-09-08 on the octobus START-SWAPPER ladder (ND5000UC run652). The swapper's fn-30B
    /// worker validates a segment number with
    /// <c>1000006154 h wconv $1000224124,r2</c> (bytes <c>375 120 304 010 001 050 124 321</c>): load
    /// the HALFWORD bound at 0x08012854 (480) into W2 as a word, then <c>w1 comp r2</c>. The map sent
    /// 0xFD50 (H WCONV) to WCONVH @001556 - the WORD-to-halfword routine - which read the 32-bit word
    /// 0x01E00000 and wrote its low half, 0, so every segment number failed the range test and the
    /// swapper answered 2067B "Illegal physical segment". A REGISTER source hides the swap (the low
    /// bits of W2=0x1E0 are the same either way), which is why the register-heavy corpus stayed green;
    /// a big-endian memory halfword exposes it. The float rows of the grid already used the
    /// source-CONV-target rule (F WCONV -&gt; FCONVW, verified by ConvertHostMathCrossCheckTests);
    /// the eighteen integer/BI rows had it reversed.
    /// </para>
    /// Microcode ground truth (MICRO-5800-B30 listing): HCONVW @001545 reads <c>TYP,HW</c> and
    /// sign-tests bit 15 (SARG=100000) before writing the word; WCONVH @001556 reads a word and writes
    /// <c>TYP,HW</c>. The LABE names are therefore source-CONV-target, and that is what the table test
    /// below pins for all thirty opcodes.
    /// </summary>
    [TestFixture]
    public class IntConvertDispatchDirectionTests
    {
        private const int NoopEntry = 130;      // octal 000202 - the lone G,OOPS prologue microword
        private const uint Program = 0x5000;
        private const uint Data = 0x6000;

        // Operand descriptors used by the swapper's own encoding (swapper-k01-pseg.asm):
        //   0xC4 + 4 bytes = absolute 32-bit address; 0xD0..0xD3 = W1..W4 (octal 320..323).
        private const byte AbsAddr = 0xC4;
        private const byte RegW1 = 0xD0;
        private const byte RegW2 = 0xD1;
        private const byte RegW3 = 0xD2;

        private static (CpuND5000UC cpu, ArrayMicroMemory mem) RunOne(byte[] code, Action<CpuND5000UC, ArrayMicroMemory> seed)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            MicroSrfConstants.Seed(cpu);
            seed(cpu, mem);
            cpu.Regs.P = Program;
            for (uint i = 0; i < code.Length; i++)
            {
                mem.Write(Program + i, 1, code[i]);
            }
            for (uint i = 0; i < 8; i++)
            {
                mem.Write(Program + (uint)code.Length + i, 1, 0x03);   // NOOP terminators
            }
            cpu.StepOneMacroInstruction();   // prime: fetch instruction 1
            cpu.StepOneMacroInstruction();   // retire exactly instruction 1
            return (cpu, mem);
        }

        private static byte[] Abs(uint address)
            => new[] { AbsAddr, (byte)(address >> 24), (byte)(address >> 16), (byte)(address >> 8), (byte)address };

        private static byte[] Concat(params byte[][] parts)
        {
            int n = 0;
            for (int i = 0; i < parts.Length; i++) n += parts[i].Length;
            byte[] r = new byte[n];
            int o = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                Buffer.BlockCopy(parts[i], 0, r, o, parts[i].Length);
                o += parts[i].Length;
            }
            return r;
        }

        /// <summary>The swapper's exact shape: a memory HALFWORD into a word register.</summary>
        [TestCase((ushort)0x01E0, 0x000001E0u, TestName = "H WCONV mem,W2: 0x01E0 (the swapper's segment bound, 480)")]
        [TestCase((ushort)0x0006, 0x00000006u, TestName = "H WCONV mem,W2: 0x0006 (the bound before fn 5)")]
        [TestCase((ushort)0x8001, 0xFFFF8001u, TestName = "H WCONV mem,W2: 0x8001 sign-extends")]
        [TestCase((ushort)0x7FFF, 0x00007FFFu, TestName = "H WCONV mem,W2: 0x7FFF stays positive")]
        public void H_WCONV_MemoryHalfword_LoadsSignExtendedWord(ushort halfword, uint expected)
        {
            byte[] code = Concat(new byte[] { 0xFD, 0x50 }, Abs(Data), new[] { RegW2 });
            var (cpu, _) = RunOne(code, (c, m) =>
            {
                m.Write(Data, 1, (uint)(halfword >> 8));      // big-endian: MSB at the low address
                m.Write(Data + 1, 1, (uint)(halfword & 0xFF));
                m.Write(Data + 2, 1, 0xEE);                    // the rest of the WORD a W read would take
                m.Write(Data + 3, 1, 0xEE);
                c.Regs.Wrf[1] = 0xDEADBEEF;                    // W2 must be overwritten, not merged
            });
            Assert.That(cpu.Regs.Wrf[1], Is.EqualTo(expected),
                $"W2 after H WCONV of halfword 0x{halfword:X4}: got 0x{cpu.Regs.Wrf[1]:X8} (a WORD read of the cell would give 0x{(uint)((halfword << 16) | 0xEEEE):X8})");
        }

        /// <summary>The reverse direction, register to register: the low halfword of W1 into W2.</summary>
        [Test]
        public void W_HCONV_RegisterToRegister_KeepsLowHalfword()
        {
            byte[] code = new byte[] { 0xFD, 0x55, RegW1, RegW2 };
            var (cpu, _) = RunOne(code, (c, m) =>
            {
                c.Regs.Wrf[0] = 0x00012345;
                c.Regs.Wrf[1] = 0xDEADBEEF;
            });
            Assert.That(cpu.Regs.Wrf[1] & 0xFFFFu, Is.EqualTo(0x2345u), $"W2 low half after W HCONV W1,W2 (W2=0x{cpu.Regs.Wrf[1]:X8})");
        }

        /// <summary>Word from MEMORY into a register halfword: the big-endian word 0x00012345 at Data.</summary>
        [Test]
        public void W_HCONV_MemoryWordToRegister_KeepsLowHalfword()
        {
            byte[] code = Concat(new byte[] { 0xFD, 0x55 }, Abs(Data), new[] { RegW2 });
            var (cpu, _) = RunOne(code, (c, m) =>
            {
                m.Write(Data, 4, 0x00012345);
                c.Regs.Wrf[1] = 0xDEADBEEF;
            });
            Assert.That(cpu.Regs.Wrf[1] & 0xFFFFu, Is.EqualTo(0x2345u), $"W2 low half after W HCONV mem,W2 (W2=0x{cpu.Regs.Wrf[1]:X8})");
        }

        /// <summary>Register into a memory HALFWORD: only the two bytes at Data may change.</summary>
        [Test]
        public void W_HCONV_RegisterToMemory_StoresLowHalfword()
        {
            byte[] code = Concat(new byte[] { 0xFD, 0x55, RegW1 }, Abs(Data));
            var (_, mem) = RunOne(code, (c, m) =>
            {
                c.Regs.Wrf[0] = 0x00002345;
                m.Write(Data, 4, 0xEEEEEEEE);
                m.Write(Data + 4, 4, 0xEEEEEEEE);
            });
            var dump = new System.Text.StringBuilder();
            for (uint i = 0; i < 8; i++) dump.Append($"{mem.Read(Data + i, 1):X2} ");
            Assert.That(mem.Read(Data, 2), Is.EqualTo(0x2345u), $"the halfword at the destination; bytes at Data: {dump}");
            Assert.That(mem.Read(Data + 2, 2), Is.EqualTo(0xEEEEu), $"the next halfword must be untouched (a WORD write would clobber it); bytes at Data: {dump}");
        }

        /// <summary>Byte source, word target - the other integer widening the swapper uses.</summary>
        [TestCase((byte)0x80, 0xFFFFFF80u)]
        [TestCase((byte)0x7F, 0x0000007Fu)]
        public void BY_WCONV_MemoryByte_LoadsSignExtendedWord(byte value, uint expected)
        {
            byte[] code = Concat(new byte[] { 0xFD, 0x4B }, Abs(Data), new[] { RegW3 });
            var (cpu, _) = RunOne(code, (c, m) =>
            {
                m.Write(Data, 1, value);
                m.Write(Data + 1, 1, 0xEE);
                c.Regs.Wrf[2] = 0xDEADBEEF;
            });
            Assert.That(cpu.Regs.Wrf[2], Is.EqualTo(expected));
        }

        /// <summary>
        /// Every opcode of the convert grid dispatches to the LABE routine named source-CONV-target.
        /// The LABE file ships beside the control-store image in the test directory.
        /// </summary>
        [Test]
        public void ConvertGrid_DispatchesTo_SourceConvTarget_PerLabe()
        {
            Dictionary<string, int> labe = LoadLabe(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.LABE"));
            string[] types = { "BI", "BY", "H", "W", "F", "D" };
            // Row order of the grid (from the map): BI 0xFD44.., BY 0xFD49.., H 0xFD4E.., W 0xFD53..,
            // F 0xFD58.., D 0xFD5D..; each row lists the five OTHER types in the same type order.
            int[] rowStart = { 0xFD44, 0xFD49, 0xFD4E, 0xFD53, 0xFD58, 0xFD5D };
            var failures = new List<string>();
            for (int s = 0; s < types.Length; s++)
            {
                int k = 0;
                for (int t = 0; t < types.Length; t++)
                {
                    if (t == s) continue;
                    int opcode = rowStart[s] + k;
                    k++;
                    string label = types[s] + "CONV" + types[t];
                    Assert.That(labe.ContainsKey(label), Is.True, $"LABE lacks {label}");
                    Assert.That(DispatchMapB30.TryLookup(opcode, out DispatchEntry entry), Is.True, $"no dispatch entry for 0x{opcode:X4} ({types[s]} {types[t]}CONV)");
                    if (entry.Entry != labe[label])
                    {
                        failures.Add($"0x{opcode:X4} {types[s]} {types[t]}CONV -> entry {entry.Entry} (0o{Convert.ToString(entry.Entry, 8)}), LABE {label} = {labe[label]} (0o{Convert.ToString(labe[label], 8)})");
                    }
                }
            }
            Assert.That(failures, Is.Empty, "convert opcodes whose dispatch entry is not the source-CONV-target routine:\n  " + string.Join("\n  ", failures));
        }

        // LABE line shape: "NAME            001545* 003217 ..." - the first octal number is the
        // label's own address (the '*' marks the definition), the rest are references.
        private static Dictionary<string, int> LoadLabe(string path)
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int sp = line.IndexOf(' ');
                if (sp <= 0) continue;
                string name = line.Substring(0, sp);
                int star = line.IndexOf('*', sp);
                if (star < 0) continue;
                int start = star - 1;
                while (start > sp && line[start] >= '0' && line[start] <= '7') start--;
                string oct = line.Substring(start + 1, star - start - 1);
                if (oct.Length == 0) continue;
                d[name] = Convert.ToInt32(oct, 8);
            }
            return d;
        }
    }
}
