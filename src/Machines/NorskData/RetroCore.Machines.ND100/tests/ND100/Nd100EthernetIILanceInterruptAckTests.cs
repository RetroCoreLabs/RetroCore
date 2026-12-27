//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.MC68K;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// The LANCE interrupt is a LEVEL, and something has to keep holding it.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug these pin</b></para>
    /// <para>
    /// <c>Cpu68K.CheckAndHandleInterrupts</c> clears the pending bit BEFORE calling the device's
    /// acknowledge handler, and says why in its own comment: interrupts are level triggered, so
    /// the device's handler may re-assert, and clearing first stops that re-assertion being lost.
    /// The CPU drops the level and the DEVICE is expected to put it back if it still holds it.
    /// </para>
    /// <para>
    /// The LANCE handler used to put nothing back. The Am7990 core would not raise it again
    /// either, because it only notifies when its internal asserted flag CHANGES and the flag was
    /// already true. So one interrupt taken without the firmware clearing the cause lost the line
    /// for good: every later receive set RINT, saw no change, and told nobody.
    /// </para>
    /// <para>
    /// Measured on a live D100 on 2026-08-24 before the fix: the emulator logged "LANCE Interrupt
    /// Generated" thirteen times and "LANCE Interrupt Asserted" not once, while the receive ring
    /// advanced. The machine took every frame off the wire and answered none of them, and SINTRAN
    /// reported "no answer from remote system" while its peer was answering every time.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Nd100EthernetIILanceInterruptAckTests
    {
        // The LANCE sits at 0xEF00A0 on this card - see NDBusEthernetII where it is constructed.
        private const uint LanceBase = 0xEF00A0;
        private const uint Rdp = LanceBase + 0;   // register data port
        private const uint Rap = LanceBase + 2;   // register address port

        private const ushort Csr0Inea = 0x0040;

        /// <summary>
        /// The level the LANCE interrupts on, on this card.
        /// </summary>
        private const int LanceLevel = 2;

        private NDBusEthernetII _card = null!;

        /// <summary>
        /// Builds a card and quiets the log - Device level here is a torrent.
        /// </summary>
        [SetUp]
        public void Setup()
        {
            Logger.SetLogLevel(Logger.LogLevel.Warning);
            _card = new NDBusEthernetII(0);
        }

        /// <summary>
        /// Disposes the card.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _card?.Dispose();
            _card = null!;
        }

        /// <summary>
        /// Whatever the LANCE is holding, the acknowledge must leave the CPU matching it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Stated as a mirror rather than a fixed expectation on purpose. The card runs a real
        /// 68000 executing real firmware, which programs the LANCE for itself; a test that writes
        /// control registers underneath it is racing it and will read whatever the firmware last
        /// left. The contract does not depend on which state that is:
        /// </para>
        /// <para>
        ///  - line still held at acknowledge time -> level 2 must be back on.
        ///  - nothing left to hold it -> level 2 must stay low.
        /// </para>
        /// <para>
        /// The first case is the bug. Before the fix the handler re-asserted nothing, so a held
        /// line was silently dropped and never came back.
        /// </para>
        /// </remarks>
        [Test]
        [Category("Interrupts")]
        [Ignore("NOT SOLVED: cannot get this card's LANCE to hold an interrupt from a test. The " +
                "firmware leaves a cause set (CSR0=0x0400, RINT) but INEA clear, and it runs " +
                "concurrently, so writing INEA through the RAP/RDP port pair races it and never " +
                "sticks - CSR0 reads 0x0400 before and after. Driving the chip underneath live " +
                "firmware is the wrong shape for a test. The right vehicle is the two-node HLE " +
                "harness, where a real ND-100 host enables interrupts as it does on the machines. " +
                "The negative case below is covered and passes. See " +
                "Am7990LanceTests.Test_AssertedLine_DoesNotNotifyAgain for the chip property that " +
                "makes the re-assertion necessary.")]
        public void InterruptAck_LeavesTheCpuMatchingWhatTheLanceHolds()
        {
            ClockUntilTheLanceHoldsAnInterrupt();

            bool held = _card.Lance.IsInterruptActive;
            Assert.That(held, Is.True,
                $"the card never raised a LANCE interrupt to test against - CSR0=0x{ReadCsr(0):X4}. " +
                $"Without one this test would pass without proving anything.");

            // The CPU clears the pending bit BEFORE calling the handler. Reproduce that exactly.
            _card.cpu.pending_irq &= ~(1 << LanceLevel);

            _card.HandleLANCEInterruptAck(new InterruptAck(LanceLevel));

            bool raised = (_card.cpu.pending_irq & (1 << LanceLevel)) != 0;
            Assert.That(raised, Is.EqualTo(held),
                "the LANCE is holding an unmasked cause with INEA set, so level 2 must be back on " +
                "after the acknowledge. Nothing else will ever raise it: the Am7990 core only " +
                "notifies on a CHANGE of its asserted flag, and that flag is already true. This is " +
                "the fault that made a card take every frame off the wire and answer none.");
        }

        /// <summary>
        /// With nothing left to hold the line, acknowledging must leave it low.
        /// </summary>
        /// <remarks>
        /// The other half matters as much: re-asserting unconditionally would trade a lost
        /// interrupt for an endless one, with the firmware called for ever and nothing to do.
        /// </remarks>
        [Test]
        [Category("Interrupts")]
        public void InterruptAck_LeavesLevel2Low_WhenNothingHoldsTheLine()
        {
            // A freshly built card has not been clocked, so its LANCE is stopped and quiet.
            Assert.That(_card.Lance.IsInterruptActive, Is.False,
                $"expected a fresh card to hold no interrupt - CSR0=0x{ReadCsr(0):X4}");

            _card.cpu.pending_irq &= ~(1 << LanceLevel);

            _card.HandleLANCEInterruptAck(new InterruptAck(LanceLevel));

            Assert.That((_card.cpu.pending_irq & (1 << LanceLevel)), Is.Zero,
                "with no cause left the line must stay low - re-asserting here would trade a lost " +
                "interrupt for an endless one");
        }

        /// <summary>
        /// Gets the card's LANCE to a state where it is holding an interrupt.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Two steps, both of them things a real host does.
        /// </para>
        /// <para>
        /// First run the card, because the firmware programs the chip during start-up and leaves a
        /// cause set - on this card that is RINT, so CSR0 reads 0x0400.
        /// </para>
        /// <para>
        /// Then set INEA. The firmware leaves interrupts DISABLED until the ND-100 host enables
        /// them, and a bare card in a test has no host, so nothing would ever assert the line. INEA
        /// is read/write at all times by the datasheet, and writing it disturbs nothing else: the
        /// write-one-to-clear mask covers the cause bits, and INEA is not one of them.
        /// </para>
        /// <para>
        /// Retried a few times because the firmware is running concurrently and may clear INEA
        /// again between our write and our read.
        /// </para>
        /// </remarks>
        private void ClockUntilTheLanceHoldsAnInterrupt()
        {
            const int ticksPerAttempt = 200000;
            const int attempts = 40;

            for (int attempt = 0; attempt < attempts; attempt++)
            {
                for (int i = 0; i < ticksPerAttempt; i++)
                {
                    _card.Clock();
                }

                // Enable interrupts, the way the ND-100 host would.
                WriteCsr(0, Csr0Inea);

                if (_card.Lance.IsInterruptActive)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Reads one LANCE control register back through the ports.
        /// </summary>
        /// <param name="csr">
        /// Register number.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        private ushort ReadCsr(ushort csr)
        {
            _card.Lance.Write(Rap, (byte)(csr & 0xFF));
            _card.Lance.Write(Rap + 1, (byte)(csr >> 8));
            return (ushort)(_card.Lance.Read(Rdp) | (_card.Lance.Read(Rdp + 1) << 8));
        }

        /// <summary>
        /// Writes one LANCE control register through the address and data ports.
        /// </summary>
        /// <param name="csr">
        /// Register number.
        /// </param>
        /// <param name="value">
        /// Value to write.
        /// </param>
        private void WriteCsr(ushort csr, ushort value)
        {
            _card.Lance.Write(Rap, (byte)(csr & 0xFF));
            _card.Lance.Write(Rap + 1, (byte)(csr >> 8));
            _card.Lance.Write(Rdp, (byte)(value & 0xFF));
            _card.Lance.Write(Rdp + 1, (byte)(value >> 8));
        }
    }
}
