//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC;
using RetroCore.CPU.Microcode.ND5000UC.Accp;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Asks the REAL B30 microcode which trap <c>SCAN_ACCP</c> dispatches to for AFLAG bit
    /// 5 and for bit 6, one bit at a time.
    /// </summary>
    /// <remarks>
    /// <para><b>The disagreement this settles - and the half it does not</b></para>
    /// Two of our documents assign these bits different meanings, and they may not actually
    /// conflict, because they answer different questions:
    /// <para>
    ///  - <c>MAILBOX-MICROCODE-PSEUDOCODE.md</c> says BM05 goes to TRAP_OCBAK and BM06 to
    ///    TRAP_OCBA. That is a claim about the DESTINATION - where the microcode jumps.
    ///  - <c>ACCP-COMPLETE-REFERENCE.md</c> says bit 5 is an async trap and bit 6 is another
    ///    trap. That is a claim about the CAUSE - what hardware condition sets the bit.
    /// </para>
    /// <para>
    /// This test answers the DESTINATION question only, and it answers it from the real
    /// microcode rather than from either document. The CAUSE question needs the ACCP to
    /// assert FATAL without ATRAP and is not addressed here.
    /// </para>
    /// <para><b>Why this is trustworthy</b></para>
    /// Nothing here depends on our AFLAG composer being right about what sets a bit. We set
    /// one bit, enter the routine the microcode itself uses, and record where the real
    /// microcode goes. The B30 image is the authority, not our model.
    /// </remarks>
    [TestFixture]
    public class ScanAccpBitDispatchTests
    {
        /// <summary>TRAP_OCBA entry (octal 016550).</summary>
        private const int TrapOcba = 0x1D68;

        /// <summary>TRAP_OCBAK entry (octal 016552).</summary>
        private const int TrapOcbak = 0x1D6A;

        /// <summary>SCAN_ACCP entry (octal 016554).</summary>
        private const int ScanAccp = 0x1D6C;

        /// <summary>
        /// Runs SCAN_ACCP with only AFLAG bit 5 set, then only bit 6, and reports where the
        /// real microcode dispatches in each case.
        /// </summary>
        [Test]
        public void ScanAccp_Bit5AndBit6_RealMicrocodeNamesItsOwnDestinations()
        {
            string bit5 = RunWithSingleAflagBit(5);
            string bit6 = RunWithSingleAflagBit(6);

            TestContext.Out.WriteLine("=== SCAN_ACCP single-bit dispatch, real B30 microcode ===");
            TestContext.Out.WriteLine("AFLAG bit 5 (BM05) -> " + bit5);
            TestContext.Out.WriteLine("AFLAG bit 6 (BM06) -> " + bit6);
            TestContext.Out.WriteLine("TRAP_OCBA  = 0o16550, TRAP_OCBAK = 0o16552");

            // Anti-vacuous control: if both bits produced the same destination, the routine
            // never discriminated and the run proves nothing about either bit.
            Assert.That(bit5, Is.Not.EqualTo(bit6),
                "the two bits must reach different destinations or this measurement is vacuous");
        }

        /// <summary>
        /// Sets exactly one AFLAG bit, enters SCAN_ACCP, and reports the first destination
        /// outside the SCAN_ACCP body.
        /// </summary>
        /// <param name="bit">
        /// AFLAG bit number to assert, 5 or 6.
        /// </param>
        /// <returns>
        /// A human-readable destination label with the octal control-store address.
        /// </returns>
        private static string RunWithSingleAflagBit(int bit)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;

            // Assert exactly one dispatch bit. These are the fields SCAN_ACCP's BM05/BM06
            // tests read back through ReadAflag.
            if (bit == 5)
            {
                cpu.Regs.Access.AsyncTrapPending = 1;
            }
            else
            {
                cpu.Regs.Access.OtherTrapPending = 1;
            }

            cpu.State.Mpc = (ushort)ScanAccp;

            // Run a short window and record the first address outside the SCAN_ACCP body.
            // SCAN_ACCP is a handful of words; 64 ticks is far more than it needs.
            int landed = -1;
            string end = "none";
            try
            {
                for (int tick = 0; tick < 64; tick++)
                {
                    cpu.Tick();
                    int pc = cpu.State.Mpc;
                    if (pc < ScanAccp || pc > ScanAccp + 8)
                    {
                        landed = pc;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                end = ex.GetType().Name + ": " + ex.Message;
            }

            if (landed < 0)
            {
                return "did not leave SCAN_ACCP within 64 ticks (" + end + ")";
            }

            string name;
            if (landed == TrapOcba)
            {
                name = "TRAP_OCBA";
            }
            else if (landed == TrapOcbak)
            {
                name = "TRAP_OCBAK";
            }
            else
            {
                name = "unnamed";
            }

            return name + " @ 0o" + Convert.ToString(landed, 8) + " (" + end + ")";
        }
    }
}
