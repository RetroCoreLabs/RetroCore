//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.CPU.Intelx86.Disassembler;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// Static disassembly probe for the Award 286 BIOS refresh-timing loop. Loads the
    /// real ROM at F000:0000 (physical 0xF0000) into a flat 1 MB bus and dumps the
    /// instruction stream at the addresses the golden trace flagged as refresh-poll
    /// sites, so the exact loop body and its per-instruction cycle cost can be read off.
    /// [Explicit] — needs the staged ROM; run on demand, not in the unit gate.
    /// </summary>
    [TestFixture]
    public class AwardRefreshDisasmTests
    {
        private static readonly string[] RomCandidates =
        {
            Path.Combine(RetroCorePaths.GetRoot(), "Machines", "PCAT", "ROMs", "sweep_award286.rom"),
            Path.Combine(Environment.GetEnvironmentVariable("PCAT_ROM_LIBRARY") ?? "PCAT_ROM_LIBRARY-is-not-set", "award286", "award.bin"),
        };

        private static string ScratchDir => Path.Combine(TestContext.CurrentContext.WorkDirectory, "diagnostics");

        [Test]
        [Explicit("needs the staged Award 286 ROM")]
        public void Dump_refresh_loop_disassembly()
        {
            string? rom = null;
            for (int i = 0; i < RomCandidates.Length; i++)
                if (File.Exists(RomCandidates[i])) { rom = RomCandidates[i]; break; }
            if (rom == null) Assert.Ignore("ROM not installed. Wanted: " + RomCandidates[0] + ". Put the file there to run this test.");

            byte[] image = File.ReadAllBytes(rom);
            TestBus bus = new TestBus();
            // 64 KB ROM mapped at F000:0000 → physical 0xF0000.
            uint biosBase = 0xF0000u;
            for (int i = 0; i < image.Length && i < 0x10000; i++)
                bus.Memory[biosBase + (uint)i] = image[i];

            Cpu8086 cpu = new Cpu8086(bus);
            cpu.Reset();
            Intel8086Disassembler dis = cpu.Disassembler;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"ROM: {rom} ({image.Length} bytes) mapped at F000:0000\n");

            // Windows flagged by the golden trace (segment F000 → phys 0xF0000 + offset).
            (ushort off, ushort len, string label)[] windows =
            {
                (0x0380, 0x80, "refresh-test setup before 03E0"),
                (0x1470, 0x60, "early poll @1480/148A/14AD/14CF/14F8/150C"),
                (0x1A90, 0x50, "DX-stepping poll @1AA3"),
                (0x03E0, 0x50, "tight count loop @03F2/03F8"),
                (0xFEB0, 0x30, "poll @FEC2"),
                (0x0FF0, 0x60, "counter-2 program area @0FFD/1004/100C/1028"),
            };

            for (int w = 0; w < windows.Length; w++)
            {
                ushort off = windows[w].off;
                uint start = biosBase + off;
                uint end = start + windows[w].len;
                sb.AppendLine($"=== F000:{off:X4}  {windows[w].label} ===");
                uint pc = start;
                while (pc < end)
                {
                    string text = dis.DisassembleSingleInstruction(pc);
                    // Recompute length by decoding the next instruction address.
                    string mnem = dis.GetMnemonicOnly(pc);
                    // Length via a second decode call that returns the advance is not
                    // exposed; step by re-disassembling and using the byte at pc heuristically.
                    int len = InstructionLength(dis, pc, end);
                    StringBuilder bytes = new StringBuilder();
                    for (int b = 0; b < len; b++) bytes.Append(bus.Memory[pc + (uint)b].ToString("X2") + " ");
                    sb.AppendLine($"  F000:{(pc - biosBase):X4}  {bytes,-24} {text}");
                    if (len <= 0) break;
                    pc += (uint)len;
                }
                sb.AppendLine();
            }

            // Scan the whole ROM for CMP DX,imm16 (0x81 /7 ModRM=0xFA) and
            // CMP with word immediates near the pass window 1372(0x055C)/2287(0x08EF).
            sb.AppendLine("=== scan: word immediates 0x055C(1372) / 0x08EF(2287) in ROM ===");
            for (int i = 0; i + 1 < image.Length; i++)
            {
                ushort word = (ushort)(image[i] | (image[i + 1] << 8));
                if (word == 0x055C || word == 0x08EF || word == 1372 || word == 2287
                    || word == 1010 || word == 0x05DC /*1500*/ )
                {
                    sb.AppendLine($"  @F000:{i:X4}  word=0x{word:X4} ({word})  ctx: " + Ctx(image, i));
                }
            }

            Directory.CreateDirectory(ScratchDir);
            string path = Path.Combine(ScratchDir, "award-refresh-disasm.txt");
            File.WriteAllText(path, sb.ToString());
            TestContext.Out.WriteLine($"Wrote {path}");
            TestContext.Out.WriteLine(sb.ToString());
        }

        // Decode an instruction's length by disassembling and measuring how far the
        // disassembler's single-instruction decode consumed. The disassembler does not
        // expose the advance directly, so probe: find the smallest L in [1..8] where the
        // decode at pc and pc+L are both self-consistent. Simpler: use the disassembler's
        // own Disassemble(range) which keys by address.
        private static int InstructionLength(Intel8086Disassembler dis, uint pc, uint end)
        {
            var map = dis.Disassemble(pc, Math.Min(pc + 12, end));
            // The map keys are instruction start addresses; the next key after pc is pc+len.
            uint next = uint.MaxValue;
            foreach (var kv in map)
            {
                if (kv.Key > pc && kv.Key < next) next = kv.Key;
            }
            if (next == uint.MaxValue) return 1;
            return (int)(next - pc);
        }

        private static string Ctx(byte[] img, int i)
        {
            int from = Math.Max(0, i - 3);
            StringBuilder s = new StringBuilder();
            for (int k = from; k < Math.Min(img.Length, i + 4); k++) s.Append(img[k].ToString("X2") + " ");
            return s.ToString();
        }
    }
}
