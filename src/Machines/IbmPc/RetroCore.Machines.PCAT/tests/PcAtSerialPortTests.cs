//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The serial ports of the IBM Personal Computer AT Serial/Parallel Adapter on the PC/AT:
    /// an NS16450 at COM1 (0x3F8, interrupt level 4) and COM2 (0x2F8, interrupt level 3), its
    /// interrupt reaching the system only while MCR bit 3 (-OUT 2) is set (IBM PC AT Technical
    /// Reference, "Serial/Parallel Adapter", pages 1-2 and 5).
    /// </summary>
    /// <remarks>
    /// The checks follow what QNX 4 does to find a port's interrupt: set OUT 2, enable the
    /// transmitter-empty interrupt (IER bit 1) while the transmitter is empty, and look for the
    /// request in the interrupt controller's request register. The earlier placeholder UART
    /// never raised an interrupt and always answered IIR "none pending", so QNX warned "Unable to
    /// Auto-detect COM Port Interrupt" on both ports. No BIOS is needed: the interrupt
    /// controller is set up by the test as an AT BIOS does.
    /// </remarks>
    [TestFixture]
    public class PcAtSerialPortTests
    {
        /// <summary>
        /// COM2 with OUT 2 set and the transmitter-empty interrupt enabled requests IRQ3, and
        /// IIR names that interrupt (0x02).
        /// </summary>
        [Test]
        public void Com2_TransmitterEmptyInterruptWithOut2_RequestsIrq3()
        {
            PcAt286Machine machine = new PcAt286Machine();
            InitMasterPic(machine);

            machine.Bus.WriteIO(0x2FC, 0x08);   // MCR: OUT 2
            machine.Bus.WriteIO(0x2F9, 0x02);   // IER: transmitter holding register empty

            Assert.That(ReadIrr(machine) & 0x08, Is.EqualTo(0x08), "IRQ3 must be requested");
            Assert.That(machine.Bus.ReadIO(0x2FA), Is.EqualTo((byte)0x02), "IIR: transmitter holding register empty");
        }

        /// <summary>COM1 does the same on IRQ4.</summary>
        [Test]
        public void Com1_TransmitterEmptyInterruptWithOut2_RequestsIrq4()
        {
            PcAt286Machine machine = new PcAt286Machine();
            InitMasterPic(machine);

            machine.Bus.WriteIO(0x3FC, 0x08);
            machine.Bus.WriteIO(0x3F9, 0x02);

            Assert.That(ReadIrr(machine) & 0x10, Is.EqualTo(0x10), "IRQ4 must be requested");
        }

        /// <summary>
        /// Without OUT 2 the chip's interrupt does not reach the bus: no request on IRQ3, though
        /// the chip itself has the interrupt pending (IIR 0x02).
        /// </summary>
        [Test]
        public void Com2_WithoutOut2_DoesNotRequestIrq3()
        {
            PcAt286Machine machine = new PcAt286Machine();
            InitMasterPic(machine);

            machine.Bus.WriteIO(0x2F9, 0x02);

            Assert.That(ReadIrr(machine) & 0x08, Is.EqualTo(0), "no IRQ3 without OUT 2");
            Assert.That(machine.Com2.PeekByte(0x2FA), Is.EqualTo((byte)0x02), "the chip itself has the interrupt pending");
        }

        /// <summary>
        /// Setting OUT 2 after the interrupt is already pending in the chip raises the request
        /// then; clearing OUT 2 withdraws it.
        /// </summary>
        [Test]
        public void Com2_Out2_GatesAnInterruptAlreadyPending()
        {
            PcAt286Machine machine = new PcAt286Machine();
            InitMasterPic(machine);

            machine.Bus.WriteIO(0x2F9, 0x02);
            machine.Bus.WriteIO(0x2FC, 0x08);
            Assert.That(ReadIrr(machine) & 0x08, Is.EqualTo(0x08), "OUT 2 set: IRQ3 requested");

            machine.Bus.WriteIO(0x2FC, 0x00);
            Assert.That(ReadIrr(machine) & 0x08, Is.EqualTo(0), "OUT 2 cleared: request withdrawn");
        }

        /// <summary>
        /// Reading IIR while it names the transmitter-empty interrupt clears it (PC16550D: the
        /// THRE interrupt is reset by reading IIR, when THRE is its source, or writing THR), so
        /// the request on IRQ3 is withdrawn.
        /// </summary>
        [Test]
        public void Com2_ReadingIir_ClearsTheTransmitterEmptyInterrupt()
        {
            PcAt286Machine machine = new PcAt286Machine();
            InitMasterPic(machine);

            machine.Bus.WriteIO(0x2FC, 0x08);
            machine.Bus.WriteIO(0x2F9, 0x02);
            Assert.That(machine.Bus.ReadIO(0x2FA), Is.EqualTo((byte)0x02));

            Assert.That(machine.Bus.ReadIO(0x2FA), Is.EqualTo((byte)0x01), "IIR: no interrupt pending");
            Assert.That(ReadIrr(machine) & 0x08, Is.EqualTo(0), "IRQ3 withdrawn");
        }

        // Program the master 8259 as an AT BIOS does: edge triggered, cascade, vectors 08h-0Fh,
        // 8086 mode, nothing masked.
        private static void InitMasterPic(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x11);
            machine.Bus.WriteIO(0x21, 0x08);
            machine.Bus.WriteIO(0x21, 0x04);
            machine.Bus.WriteIO(0x21, 0x01);
            machine.Bus.WriteIO(0x21, 0x00);
        }

        // The master 8259's interrupt request register, read as a guest does: OCW3 "read IRR"
        // (0x0A) to port 0x20, then a read of port 0x20.
        private static int ReadIrr(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x0A);
            return machine.Bus.ReadIO(0x20);
        }
    }
}
