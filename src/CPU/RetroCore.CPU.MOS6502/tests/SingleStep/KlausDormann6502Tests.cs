//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Klaus Dormann 6502 / 65C02 functional-test harness — the second, independent
// correctness check alongside the SingleStepTests per-opcode gate.
//
// Source: https://github.com/Klaus2m5/6502_65C02_functional_tests
//   bin/6502_functional_test.bin         -> NMOS sanity (full 64K image)
//   bin/65C02_extended_opcodes_test.bin  -> CMOS extended-opcode coverage
//
// Each .bin is a full 64K memory image loaded verbatim at offset 0. Execution
// starts at $0400 (the listing's documented entry). The test ends in a
// "branch-to-self" infinite loop: at the SUCCESS address on a clean pass, or at
// the address of the FAILING sub-test otherwise (the listing maps address ->
// test number). We detect the loop (PC unchanged across one instruction) and
// compare the trapped PC against the documented success address.
//
// The success addresses are build-specific; they are the widely-documented
// values for the repo's current master bin/ binaries and can be overridden via
// the KLAUS_6502_SUCCESS_PC / KLAUS_65C02_SUCCESS_PC environment variables (hex)
// if a different build is dropped in. On a trap at any other PC the harness
// reports that PC so the operator can look it up in the listing.
//
// The two .bin files are not kept in the source code. They are read from
// TestData/Klaus6502 in the RetroCore data folder; download-testdata.ps1 -Cpu klaus
// fetches them there. A file that is not there FAILS the test with a text that
// names the folder and the file.
//

using System;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.MOS6502.Tests.SingleStep
{
    /// <summary>
    /// Runs the Klaus Dormann functional-test binaries to completion (or to a
    /// failing self-loop) as an end-to-end CPU correctness check. Marked
    /// <c>[Explicit]</c>, so a plain test run never asks for the binaries. When it
    /// is asked for and a binary is missing, the test fails with a text that names
    /// the folder and the file; it is never skipped.
    /// </summary>
    [TestFixture]
    [Category("Functional")]
    [Category("SingleStepTests")]
    [Explicit("Needs the two Klaus Dormann functional test programs (64 KB each) in TestData/Klaus6502 in the RetroCore data folder; "
        + "tests/SingleStep/download-testdata.ps1 -Cpu klaus fetches them. Runs tens of millions of instructions. Ask for this test by name.")]
    public sealed class KlausDormann6502Tests
    {
        /// <summary>
        /// The folder name of the two test programs under <c>TestData</c> in the RetroCore data
        /// folder (<c>&lt;data folder&gt;/TestData/Klaus6502</c>).
        /// </summary>
        private const string TestDataArea = "Klaus6502";

        /// <summary>Entry PC for both functional-test images (per the listings).</summary>
        private const ushort StartAddress = 0x0400;

        /// <summary>Safety cap on retired instructions so a runaway never hangs the run.</summary>
        private const long MaxInstructions = 200_000_000;

        /// <summary>Documented success-trap PC for the master <c>6502_functional_test.bin</c>.</summary>
        private const ushort Default6502SuccessPc = 0x3469;

        /// <summary>Documented success-trap PC for the master <c>65C02_extended_opcodes_test.bin</c>.</summary>
        private const ushort Default65C02SuccessPc = 0x24F1;

        /// <summary>NMOS sanity run — the 6502 functional test must reach its success trap.</summary>
        [Test]
        public void Functional_NMOS_6502_ReachesSuccessTrap()
        {
            ushort successPc = ReadPcEnv("KLAUS_6502_SUCCESS_PC", Default6502SuccessPc);
            RunBinary("6502_functional_test.bin", CpuLevel6502.NMOS, successPc);
        }

        /// <summary>CMOS run — the 65C02 extended-opcodes test must reach its success trap.</summary>
        [Test]
        public void Functional_CMOS_65C02_ReachesSuccessTrap()
        {
            ushort successPc = ReadPcEnv("KLAUS_65C02_SUCCESS_PC", Default65C02SuccessPc);
            RunBinary("65C02_extended_opcodes_test.bin", CpuLevel6502.CMOS_65C02, successPc);
        }

        /// <summary>
        /// Load <paramref name="binName"/> as a 64K image, run from
        /// <see cref="StartAddress"/> until a self-loop trap or the instruction
        /// cap, then assert the trap is at <paramref name="successPc"/>.
        /// </summary>
        private static void RunBinary(string binName, CpuLevel6502 level, ushort successPc)
        {
            // Fails here, with the folder's and the file's name, when the program is not
            // installed (tests/SingleStep/download-testdata.ps1 -Cpu klaus fetches it).
            byte[] image = TestDataFiles.Bytes(TestDataArea, binName);
            if (image.Length != 0x10000)
            {
                Assert.Fail($"'{binName}' is {image.Length} bytes; expected a full 64K (65536-byte) image.");
                return;
            }

            TestBus6502 bus = new TestBus6502();
            // Load the 64K image verbatim into the flat bus.
            Array.Copy(image, 0, bus.Memory, 0, 0x10000);

            CpuMOS6502 cpu = new CpuMOS6502(bus, level);
            cpu.Reset();
            cpu.Registers.State.PC = StartAddress;
            // The functional tests run with interrupts disabled at entry; the
            // image's own code manages I as needed. Mask IRQ to be safe.
            cpu.Registers.State.I = true;

            long instructions = 0;
            ushort trappedPc = 0;
            bool trapped = false;

            while (instructions < MaxInstructions)
            {
                ushort pcBefore = cpu.Registers.State.PC;
                cpu.ExecuteOne();
                instructions++;
                ushort pcAfter = cpu.Registers.State.PC;

                // A branch/JMP to its own address leaves PC unchanged across the
                // instruction — that is the test's terminal self-loop trap.
                if (pcAfter == pcBefore)
                {
                    trapped = true;
                    trappedPc = pcAfter;
                    break;
                }
            }

            string diag = $"{binName}: instructions={instructions} trapped={trapped} trappedPC=${trappedPc:X4} expectedSuccessPC=${successPc:X4}";
            TestContext.Out.WriteLine(diag);

            if (!trapped)
            {
                Assert.Fail($"{diag} — no self-loop trap within {MaxInstructions} instructions (test did not converge).");
                return;
            }

            if (trappedPc != successPc)
            {
                Assert.Fail(
                    $"{diag} — trapped at a NON-success address. This is the failing sub-test's self-loop; " +
                    $"map ${trappedPc:X4} via the Klaus listing to identify the failing test " +
                    "(or set KLAUS_*_SUCCESS_PC if this is a different build).");
                return;
            }

            Assert.Pass(diag + " — reached SUCCESS trap.");
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        private static ushort ReadPcEnv(string name, ushort fallback)
        {
            string? sv = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(sv)) return fallback;
            sv = sv.Trim();
            if (sv.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) sv = sv.Substring(2);
            if (sv.StartsWith("$", StringComparison.Ordinal)) sv = sv.Substring(1);
            if (ushort.TryParse(sv, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort v)) return v;
            return fallback;
        }
    }
}
