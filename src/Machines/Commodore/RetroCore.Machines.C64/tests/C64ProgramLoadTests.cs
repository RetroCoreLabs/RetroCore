//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Machines.Base;
using RetroCore.Machines.C64;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Phase 1 of the C64 loading plan: a <c>.prg</c> image loaded straight into
    /// memory via <see cref="IProgramLoadable"/>.
    /// </summary>
    /// <remarks>
    /// Two layers are covered:
    ///  - the loader mechanics (DMA + BASIC end-of-program pointer fix-up) are
    ///    deterministic and run without ROMs.
    ///  - the auto-RUN path needs the genuine KERNAL/BASIC to drain the keyboard
    ///    buffer and execute the program; that test fails when the ROMs are
    ///    not installed in the C64 ROM folder of the data folder.
    /// </remarks>
    [TestFixture]
    public class C64ProgramLoadTests
    {
        /// <summary>
        /// Loading a BASIC PRG copies its body to $0801 and fixes the BASIC
        /// end-of-program pointers (VARTAB / ARYTAB / STREND). Deterministic — no
        /// ROMs and no CPU execution required.
        /// </summary>
        [Test]
        public void LoadProgram_BasicPrg_PlacesBytesAndFixesPointers()
        {
            // No ROMs needed: the loader writes straight to RAM.
            C64Machine c64 = new C64Machine();
            IProgramLoadable loadable = c64;

            bool ok = loadable.LoadProgram(C64TestSupport.BasicPokeProgram, autoRun: false);
            Assert.That(ok, Is.True, "a 3+ byte PRG should load");

            // The body (everything after the 2-byte load address) must be in RAM at $0801.
            for (int i = 2; i < C64TestSupport.BasicPokeProgram.Length; i++)
            {
                uint addr = (uint)(0x0801 + (i - 2));
                Assert.That(c64.Peek(addr), Is.EqualTo(C64TestSupport.BasicPokeProgram[i]),
                    $"program byte at ${addr:X4} should match the image");
            }

            // End of program = $0801 + body length. Body length = total - 2 header bytes.
            int end = 0x0801 + (C64TestSupport.BasicPokeProgram.Length - 2);
            byte lo = (byte)(end & 0xFF);
            byte hi = (byte)((end >> 8) & 0xFF);

            Assert.Multiple(() =>
            {
                Assert.That(c64.Peek(0x2D), Is.EqualTo(lo), "VARTAB lo");
                Assert.That(c64.Peek(0x2E), Is.EqualTo(hi), "VARTAB hi");
                Assert.That(c64.Peek(0x2F), Is.EqualTo(lo), "ARYTAB lo");
                Assert.That(c64.Peek(0x30), Is.EqualTo(hi), "ARYTAB hi");
                Assert.That(c64.Peek(0x31), Is.EqualTo(lo), "STREND lo");
                Assert.That(c64.Peek(0x32), Is.EqualTo(hi), "STREND hi");
                Assert.That(c64.Peek(0xAE), Is.EqualTo(lo), "end of load lo");
                Assert.That(c64.Peek(0xAF), Is.EqualTo(hi), "end of load hi");
                Assert.That(c64.Peek(0xBA), Is.EqualTo(8), "the last device, where a program looks for the drive it came from");
            });
        }

        /// <summary>
        /// A PC64 <c>.p00</c> container is loaded by stripping its 26-byte header so
        /// the wrapped BASIC PRG lands at $0801 exactly like a plain <c>.prg</c>.
        /// </summary>
        [Test]
        public void LoadProgram_Pc64Container_StripsHeaderAndLoads()
        {
            // Wrap the BASIC PRG in a PC64 container: "C64File\0" + 16-byte name + 2
            // reserved bytes, then the PRG bytes.
            byte[] sig = { 0x43, 0x36, 0x34, 0x46, 0x69, 0x6C, 0x65, 0x00 };
            byte[] container = new byte[26 + C64TestSupport.BasicPokeProgram.Length];
            System.Array.Copy(sig, container, sig.Length);
            byte[] name = System.Text.Encoding.ASCII.GetBytes("DEMO");
            System.Array.Copy(name, 0, container, 8, name.Length);
            System.Array.Copy(C64TestSupport.BasicPokeProgram, 0, container, 26, C64TestSupport.BasicPokeProgram.Length);

            C64Machine c64 = new C64Machine();
            bool ok = ((IProgramLoadable)c64).LoadProgram(container, autoRun: false);

            Assert.That(ok, Is.True, "PC64 container should load");
            for (int i = 2; i < C64TestSupport.BasicPokeProgram.Length; i++)
            {
                uint addr = (uint)(0x0801 + (i - 2));
                Assert.That(c64.Peek(addr), Is.EqualTo(C64TestSupport.BasicPokeProgram[i]),
                    $"stripped PRG byte at ${addr:X4} should match");
            }
        }

        /// <summary>An image shorter than a load address + one data byte is rejected.</summary>
        [Test]
        public void LoadProgram_TooShort_ReturnsFalse()
        {
            C64Machine c64 = new C64Machine();
            IProgramLoadable loadable = c64;
            Assert.That(loadable.LoadProgram(new byte[] { 0x01, 0x08 }, false), Is.False);
        }

        /// <summary>
        /// With the genuine ROMs, auto-RUN of a loaded BASIC program executes it:
        /// the program POKEs a sentinel into $C000, which the host then reads back.
        /// </summary>
        [Test]
        public void LoadProgram_AutoRun_ExecutesBasicProgram()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            // Boot well past the READY prompt so BASIC is in its keyboard idle loop.
            for (int i = 0; i < 40; i++)
            {
                c64.Run(100_000);
            }

            bool ok = ((IProgramLoadable)c64).LoadProgram(C64TestSupport.BasicPokeProgram, autoRun: true);
            Assert.That(ok, Is.True, "PRG should load");

            // Let BASIC drain the stuffed "RUN" + RETURN and execute the POKE.
            for (int i = 0; i < 40; i++)
            {
                c64.Run(100_000);
                if (c64.Peek(C64TestSupport.BasicPokeTarget) == C64TestSupport.BasicPokeValue)
                {
                    Assert.Pass("Auto-RUN executed the BASIC program (sentinel written).");
                    return;
                }
            }

            Assert.That(c64.Peek(C64TestSupport.BasicPokeTarget), Is.EqualTo(C64TestSupport.BasicPokeValue),
                "auto-RUN should have executed POKE 49152,42");
        }

        /// <summary>
        /// A program starts also while another one runs, which reads no RUN, and while the machine is still
        /// starting up, where a RUN typed too early is lost.
        /// </summary>
        /// <param name="otherProgram">Whether another program runs; else the machine was just switched on.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void LoadProgram_AutoRun_WhenBasicDoesNotWait(bool otherProgram)
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            if (otherProgram)
            {
                RunFrames(c64);
                // 10 GOTO 10
                byte[] forEver = { 0x01, 0x08, 0x09, 0x08, 0x0A, 0x00, 0x89, 0x31, 0x30, 0x00, 0x00, 0x00 };
                Assert.That(c64.LoadProgram(forEver, autoRun: true), Is.True);
                RunFrames(c64);
                Assert.That(c64.Peek(0x9D), Is.Zero, "the program runs");
            }
            else
            {
                c64.Run(100_000);
            }

            Assert.That(c64.LoadProgram(C64TestSupport.BasicPokeProgram, autoRun: true), Is.True);
            RunFrames(c64);
            Assert.That(c64.Peek(C64TestSupport.BasicPokeTarget), Is.EqualTo(C64TestSupport.BasicPokeValue));
            Assert.That(c64.Peek(0x9D), Is.EqualTo(0x80), "BASIC waits again");
        }

        /// <summary>
        /// A BASIC that waits is not restarted: what is in the memory stays.
        /// </summary>
        [Test]
        public void LoadProgram_AutoRun_KeepsTheMemory_WhenBasicWaits()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            RunFrames(c64);
            c64.Poke(0xC123, 0x5A);
            Assert.That(c64.LoadProgram(C64TestSupport.BasicPokeProgram, autoRun: true), Is.True);
            RunFrames(c64);
            Assert.That(c64.Peek(C64TestSupport.BasicPokeTarget), Is.EqualTo(C64TestSupport.BasicPokeValue));
            Assert.That(c64.Peek(0xC123), Is.EqualTo(0x5A));
        }

        /// <summary>
        /// A reset while the program waits for the end of the start-up forgets the program.
        /// </summary>
        [Test]
        public void Reset_ForgetsAProgramThatWaits()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            c64.Run(100_000);
            Assert.That(c64.LoadProgram(C64TestSupport.BasicPokeProgram, autoRun: true), Is.True);
            c64.ColdReset();
            RunFrames(c64);
            Assert.That(c64.Peek(C64TestSupport.BasicPokeTarget), Is.Not.EqualTo(C64TestSupport.BasicPokeValue));
            Assert.That(c64.Peek(0x9D), Is.EqualTo(0x80), "BASIC waits");
        }

        // About four seconds: the start-up takes two and a half.
        private static void RunFrames(C64Machine c64)
        {
            for (int i = 0; i < 14; i++) c64.Run(100_000);
        }
    }
}
