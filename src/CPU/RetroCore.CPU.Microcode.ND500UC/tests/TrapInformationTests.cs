//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The trap information register, which tells the trap routine where the trap came (22G, 5109 sheet 6).
    /// </summary>
    [TestFixture]
    public sealed class TrapInformationTests
    {
        private const uint Local = 0x2000;
        private const uint Overflow = 1u << 9;
        private const uint Activate = 1u << 5;
        private const int TrapEntry = 0x197;                // 000627B

        private const TrapInformation AtRest = TrapInformation.TraceCounts | TrapInformation.NoOutsideRequest;
        private const TrapInformation AfterTheEnd = AtRest | TrapInformation.EndOfOperation;

        /// <summary>
        /// The first instruction, W1 + 1, overflows and traps in the word after its last. That word belongs to the second instruction, and it does
        /// not move P although it has PRF,EOP: a trap that can be switched off stops the clock of P (PCINH, 5109 sheet 5).
        /// </summary>
        /// <param name="second">The second instruction.</param>
        /// <param name="more">What it adds to the information.</param>
        [TestCase(new byte[] { 0x0D, 0x05 }, TrapInformation.StoppedAtEndOfOperation, Description = "W2 := 5")]
        [TestCase(new byte[] { 0x0D, 0x42 }, TrapInformation.StoppedAtEndOfOperation | TrapInformation.AddressTrapIsNext, Description = "W2 := B.8")]
        [TestCase(new byte[] { 0x0D, 0xC8, 0x42 }, TrapInformation.StoppedAtEndOfOperation | TrapInformation.AddressTrapIsNext | TrapInformation.Alternative,
            Description = "W2 := ALT(B.8)")]
        [TestCase(new byte[] { 0x53, 0x42, 0x01 }, TrapInformation.AddressTrapIsNext, Description = "ADD2 B.8,1: more than one word")]
        public void AfterAnInstruction(byte[] second, TrapInformation more)
        {
            (TrapInformation information, uint p) = Run([0x54, 0x01, .. second], 1, 0);
            Assert.That((information, p), Is.EqualTo((AfterTheEnd | more, OracleRunner.Program + 2)));
        }

        /// <summary>A write stays the last request until there is another one.</summary>
        [Test]
        public void Write()
        {
            // W2 =: B.8 ; W1 + 1 ; W2 := 5
            (TrapInformation information, uint p) = Run([0x21, 0x42, 0x54, 0x01, 0x0D, 0x05], 2, 0);
            Assert.That((information, p),
                Is.EqualTo((AfterTheEnd | TrapInformation.StoppedAtEndOfOperation | TrapInformation.Write, OracleRunner.Program + 4)));
        }

        /// <summary>A request from outside takes its bit away.</summary>
        [Test]
        public void OutsideRequest()
        {
            (TrapInformation information, uint p) = Run([0x54, 0x01, 0x0D, 0x05], 1, Activate);
            Assert.That((information, p),
                Is.EqualTo(((AfterTheEnd | TrapInformation.StoppedAtEndOfOperation) & ~TrapInformation.NoOutsideRequest, OracleRunner.Program + 2)));
        }

        private static (TrapInformation Information, uint P) Run(byte[] code, int before, uint outside)
        {
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = 0x7FFFFFFF;
            bool trapped = false;
            bool raised = false;
            TrapInformation information = TrapInformation.None;
            uint p = 0;
            try
            {
                OracleRunner.RunMicroOnly(code, seed, [new OracleRunner.MemCell(Local + 8, 4, 0x11223344)], null, out _,
                    microCompletions: before + 1, budgetOverride: 2000,
                    microSetup: cpu => cpu.Regs.Te = Overflow,
                    microPerTick: cpu =>
                    {
                        // The request comes in the only word of W1 + 1.
                        if (!raised && cpu.ExecCount[DispatchMap500.Lookup(code[0]).Entry] != 0)
                        {
                            raised = true;
                            cpu.Regs.S2 |= outside;
                        }

                        if (!trapped && cpu.ExecCount[TrapEntry] != 0)
                        {
                            trapped = true;
                            information = cpu.Regs.TrapInf;
                            p = cpu.Regs.P;
                        }
                    });
            }
            catch (Exception) when (trapped)
            {
                // The trap has no handler here: the trap routine reports to the ND-100, which is not there.
            }

            Assert.That(trapped, Is.True, "it traps");
            return (information, p);
        }
    }
}
