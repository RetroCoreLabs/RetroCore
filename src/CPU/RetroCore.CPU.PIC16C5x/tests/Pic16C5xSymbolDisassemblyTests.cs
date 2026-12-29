//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols;
using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Verifies that the disassembler renders jump/call targets as symbol names when a
    /// symbol provider is attached to the CPU. The disassembler's symbol-awareness is a
    /// built-in, CPU-agnostic capability (it just consults <see cref="ISymbolProvider"/>);
    /// parsing labels out of a specific <c>.s</c> listing format is NOT a CPU concern, so it
    /// lives here as a test helper (<see cref="LoadListingLabels"/>), not in the package.
    /// </summary>
    [TestFixture]
    public class Pic16C5xSymbolDisassemblyTests
    {
        private static Pic16C5xCpu NewCpu()
        {
            return new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus(), Pic16C5xVariant.Pic1654S);
        }

        private static string Dis(Pic16C5xCpu cpu, ushort opcode)
        {
            cpu.LoadProgram(new ushort[] { opcode });
            return cpu.Disassembler.DisassembleSingleInstruction(0);
        }

        // ── Disassembler symbol-awareness (the built-in capability) ──────────

        [Test]
        public void Goto_WithoutSymbols_RendersNumericAddress()
        {
            Pic16C5xCpu cpu = NewCpu();
            // GOTO 0x007 → word 0xA07. No symbol provider → numeric target.
            Assert.That(Dis(cpu, 0xA07), Is.EqualTo("GOTO   0x007"));
        }

        [Test]
        public void Goto_WithSymbol_RendersLabel()
        {
            Pic16C5xCpu cpu = NewCpu();
            MutableSymbolProvider symbols = new MutableSymbolProvider("test");
            symbols.Add(0x007, "function_001");
            cpu.SymbolProvider = symbols;

            Assert.That(Dis(cpu, 0xA07), Is.EqualTo("GOTO   function_001"));
        }

        [Test]
        public void Call_WithSymbol_RendersLabel()
        {
            Pic16C5xCpu cpu = NewCpu();
            MutableSymbolProvider symbols = new MutableSymbolProvider("test");
            symbols.Add(0x050, "do_thing");
            cpu.SymbolProvider = symbols;

            // CALL 0x050 → word 0x950.
            Assert.That(Dis(cpu, 0x950), Is.EqualTo("CALL   do_thing"));
        }

        [Test]
        public void NonMatchingAddress_FallsBackToNumeric()
        {
            Pic16C5xCpu cpu = NewCpu();
            MutableSymbolProvider symbols = new MutableSymbolProvider("test");
            symbols.Add(0x100, "elsewhere"); // not the GOTO target
            cpu.SymbolProvider = symbols;

            Assert.That(Dis(cpu, 0xA07), Is.EqualTo("GOTO   0x007")); // 0x007 has no symbol
        }

        // ── End-to-end with the real firmware (gated) ────────────────────────

        [Test]
        public void Firmware_Disassembly_UsesLoadedLabels()
        {
            string rom = AdbFirmware.Wanted();
            string src = Path.ChangeExtension(rom, ".s");
            if (!File.Exists(rom) || !File.Exists(src))
            {
                Assert.Ignore("File not installed. Wanted: " + (File.Exists(rom) ? src : rom)
                    + ". Put the listing beside the program to run this test, or name the program with PIC1654S_ROM.");
                return;
            }

            Pic16C5xCpu cpu = NewCpu();
            cpu.LoadProgram(File.ReadAllBytes(rom));

            MutableSymbolProvider symbols = new MutableSymbolProvider("342s0440-b");
            int loaded = LoadListingLabels(symbols, File.ReadAllLines(src)); // test-side parsing of this .s format
            cpu.SymbolProvider = symbols;

            Assert.That(loaded, Is.GreaterThan(50), "expected many labels from the .s");

            Assert.That(cpu.Disassembler.DisassembleSingleInstruction(0x1FF), Is.EqualTo("GOTO   vector_reset"));
            Assert.That(cpu.Disassembler.DisassembleSingleInstruction(0x009), Is.EqualTo("GOTO   function_001"));
            Assert.That(cpu.Disassembler.DisassembleSingleInstruction(0x012), Is.EqualTo("GOTO   function_005"));
        }

        // ── Test helper: parse labels from this particular .s listing format ─

        [Test]
        public void LoadListingLabels_ParsesAddressCommentAndFallback()
        {
            string[] listing =
            {
                "vector_reset:                          ; address: 0x000",
                "000:  cfb  movlw   0xfb",
                "loop_top:",                              // no address comment → next instruction
                "012:  a3e  goto    function_005"
            };
            MutableSymbolProvider symbols = new MutableSymbolProvider("test");
            int count = LoadListingLabels(symbols, listing);

            Assert.That(count, Is.EqualTo(2));
            Assert.That(symbols.TryResolveExactAddress(0x000, out SymbolEntry a) && a.Name == "vector_reset", Is.True);
            Assert.That(symbols.TryResolveExactAddress(0x012, out SymbolEntry b) && b.Name == "loop_top", Is.True);
        }

        private static readonly Regex s_label = new Regex(@"^\s*([A-Za-z_][A-Za-z0-9_]*)\s*:", RegexOptions.Compiled);
        private static readonly Regex s_address = new Regex(@"address:\s*0x([0-9A-Fa-f]+)", RegexOptions.Compiled);
        private static readonly Regex s_instr = new Regex(@"^\s*([0-9A-Fa-f]{3,4})\s*:", RegexOptions.Compiled);

        /// <summary>
        /// Parse code labels from a PIC16C5x <c>.s</c> disassembly listing and add them to
        /// <paramref name="provider"/> (name → address). A label takes its address from a
        /// same-line <c>; address: 0xNNN</c> comment, else from the next instruction line.
        /// This is bound to the listing tool's text format, so it is test scaffolding — the
        /// CPU package only consumes the resulting symbols, it does not parse listings.
        /// </summary>
        private static int LoadListingLabels(IMutableSymbolProvider provider, IEnumerable<string> lines)
        {
            int added = 0;
            List<string> pending = new List<string>();
            foreach (string raw in lines)
            {
                string line = raw ?? string.Empty;
                Match label = s_label.Match(line);
                if (label.Success && !s_instr.IsMatch(line))
                {
                    Match addr = s_address.Match(line);
                    if (addr.Success)
                    {
                        provider.Add(Convert.ToUInt32(addr.Groups[1].Value, 16), label.Groups[1].Value);
                        added++;
                    }
                    else
                    {
                        pending.Add(label.Groups[1].Value);
                    }
                    continue;
                }
                Match instr = s_instr.Match(line);
                if (instr.Success && pending.Count > 0)
                {
                    uint address = (uint)int.Parse(instr.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    for (int i = 0; i < pending.Count; i++)
                    {
                        provider.Add(address, pending[i]);
                        added++;
                    }
                    pending.Clear();
                }
            }
            return added;
        }
    }
}
