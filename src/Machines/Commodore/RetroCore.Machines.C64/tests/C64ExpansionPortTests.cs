//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Testing;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The C64 expansion port as a device sees it: the I/O area <c>$DE00-$DFFF</c>, RAM access
    /// while holding the bus, the IRQ line and the notice of a write to <c>$FF00</c>. Uses
    /// <see cref="FakeCommodoreExpansionDevice"/>, a made-up device, on a machine with empty ROMs
    /// (no ROM file needed: only RAM, I/O registers and a few bytes of test code are used).
    /// </summary>
    [TestFixture]
    public class C64ExpansionPortTests
    {
        private static C64Machine NewMachine()
        {
            C64Machine c64 = new C64Machine(basicRom: null);
            c64.Run(1);          // takes the RESET that building the machine left waiting
            return c64;
        }

        /// <summary>With nothing plugged in the I/O area reads what is on the open data bus (the byte the VIC-II read last), and takes writes without effect.</summary>
        [Test]
        public void EmptyPort_ReadsTheOpenBus()
        {
            C64Machine c64 = NewMachine();
            c64.Poke(0xDE00, 0x12);
            Assert.That(c64.Peek(0xDE00), Is.EqualTo(C64OpenBus.Byte(c64)));
            Assert.That(c64.Peek(0xDFFF), Is.EqualTo(C64OpenBus.Byte(c64)));
            Assert.That(c64.ExpansionDevice, Is.Null);
        }

        /// <summary>A plugged-in device answers reads and writes in I/O 1 and I/O 2; pulled out, the area is empty again.</summary>
        [Test]
        public void Device_AnswersTheIoArea_UntilPulledOut()
        {
            C64Machine c64 = NewMachine();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();

            Assert.That(c64.AttachExpansionDevice(device), Is.True);
            Assert.That(c64.ExpansionDevice, Is.SameAs(device));
            Assert.That(device.PluggedInCount, Is.EqualTo(1));

            c64.Poke(0xDE00, 0x3C);
            Assert.That(c64.Peek(0xDE00), Is.EqualTo(0x3C), "I/O 1 register reads back");
            Assert.That(c64.Peek(0xDF00), Is.EqualTo(0xA5), "I/O 2 reaches the device");
            Assert.That(c64.Peek(0xDE80), Is.EqualTo(0xFF), "an address the device does not answer");

            Assert.That(c64.AttachExpansionDevice(null), Is.True);
            Assert.That(device.UnpluggedCount, Is.EqualTo(1));
            Assert.That(device.Port, Is.Null);
            Assert.That(c64.Peek(0xDE00), Is.EqualTo(C64OpenBus.Byte(c64)), "empty port again: the open bus");
        }

        /// <summary>
        /// DMA reaches RAM, also where the processor sees a ROM or the I/O chips: under BASIC
        /// (<c>$A000</c>), under the KERNAL (<c>$E000</c>) and under the I/O area (<c>$D000</c>).
        /// </summary>
        [Test]
        public void Dma_ReadsAndWritesRam_UnderRomAndIo()
        {
            C64Machine c64 = NewMachine();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c64.AttachExpansionDevice(device);
            ICommodoreExpansionPort port = device.Port!;

            port.WriteDmaRam(0xC000, 0x11);
            port.WriteDmaRam(0xA000, 0x22);
            port.WriteDmaRam(0xE000, 0x33);
            port.WriteDmaRam(0xD000, 0x44);

            Assert.That(port.ReadDmaRam(0xC000), Is.EqualTo(0x11));
            Assert.That(port.ReadDmaRam(0xA000), Is.EqualTo(0x22));
            Assert.That(port.ReadDmaRam(0xE000), Is.EqualTo(0x33));
            Assert.That(port.ReadDmaRam(0xD000), Is.EqualTo(0x44));

            // The processor, with everything banked out ($01 = $34), sees the same RAM.
            c64.Poke(0x0000, 0x2F);
            c64.Poke(0x0001, 0x34);
            Assert.That(c64.Peek(0xC000), Is.EqualTo(0x11));
            Assert.That(c64.Peek(0xA000), Is.EqualTo(0x22));
            Assert.That(c64.Peek(0xE000), Is.EqualTo(0x33));
            Assert.That(c64.Peek(0xD000), Is.EqualTo(0x44));

            // And the other way: what the processor stores in RAM, the device reads.
            c64.Poke(0xD001, 0x55);
            c64.Poke(0x8000, 0x66);
            Assert.That(port.ReadDmaRam(0xD001), Is.EqualTo(0x55));
            Assert.That(port.ReadDmaRam(0x8000), Is.EqualTo(0x66));

            // With the I/O chips banked in, a DMA write to $D020 must not touch the VIC register.
            c64.Poke(0x0001, 0x37);
            c64.Poke(0xD020, 0x05);
            port.WriteDmaRam(0xD020, 0x0A);
            Assert.That(c64.Peek(0xD020) & 0x0F, Is.EqualTo(0x05), "the border colour register is untouched");
        }

        /// <summary>
        /// The banked calls see what the processor sees: the VIC register with the I/O chips
        /// banked in, the KERNAL ROM where it is banked in, the RAM with everything banked out.
        /// </summary>
        [Test]
        public void BankedDma_SeesTheIoChipsAndRoms_TheProcessorHasBankedIn()
        {
            C64Machine c64 = NewMachine();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c64.AttachExpansionDevice(device);
            ICommodoreExpansionPort port = device.Port!;

            // Everything banked out ($01 = $34): mark the RAM.
            c64.Poke(0x0000, 0x2F);
            c64.Poke(0x0001, 0x34);
            c64.Poke(0xD020, 0x33);
            c64.Poke(0xE000, 0x44);
            Assert.That(port.ReadDmaBanked(0xD020), Is.EqualTo(0x33), "I/O out: the RAM");
            Assert.That(port.ReadDmaBanked(0xE000), Is.EqualTo(0x44), "KERNAL out: the RAM");
            port.WriteDmaBanked(0xD021, 0x55);
            Assert.That(c64.Peek(0xD021), Is.EqualTo(0x55), "I/O out: the write is in the RAM");

            // ROMs and I/O banked in ($01 = $37).
            c64.Poke(0x0001, 0x37);
            byte kernalByte = c64.Peek(0xE000);
            Assert.That(kernalByte, Is.Not.EqualTo(0x44), "the test needs a ROM byte that differs from the mark");
            Assert.That(port.ReadDmaBanked(0xE000), Is.EqualTo(kernalByte), "KERNAL in: the ROM");
            Assert.That(port.ReadDmaRam(0xE000), Is.EqualTo(0x44), "the RAM call still reads the RAM");
            port.WriteDmaBanked(0xD020, 0x0A);
            Assert.That(c64.Peek(0xD020) & 0x0F, Is.EqualTo(0x0A), "I/O in: the border colour register took the write");
            Assert.That(port.ReadDmaBanked(0xD020) & 0x0F, Is.EqualTo(0x0A), "and reads back through the banked call");
        }

        /// <summary>The device's own registers start a DMA read and write (the path a real device uses).</summary>
        [Test]
        public void Device_UsesDmaFromItsOwnRegisters()
        {
            C64Machine c64 = NewMachine();
            c64.AttachExpansionDevice(new FakeCommodoreExpansionDevice());

            c64.Poke(0x4000, 0x99);
            c64.Poke(0xDE01, 0x00);
            c64.Poke(0xDE02, 0x40);
            Assert.That(c64.Peek(0xDE03), Is.EqualTo(0x99), "DMA read of $4000");
            c64.Poke(0xDE03, 0x77);
            Assert.That(c64.Peek(0x4000), Is.EqualTo(0x77), "DMA write to $4000");
        }

        /// <summary>
        /// The device is told of every write to <c>$FF00</c>, and the write still lands in RAM.
        /// With the port empty nobody is told (and nothing fails).
        /// </summary>
        [Test]
        public void WriteToFF00_IsReportedToTheDevice_AndStillReachesRam()
        {
            C64Machine c64 = NewMachine();
            c64.Poke(0xFF00, 0x01);      // empty port

            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c64.AttachExpansionDevice(device);
            Assert.That(device.FF00WriteCount, Is.EqualTo(0));

            c64.Poke(0xFF00, 0x5A);
            c64.Poke(0xFF01, 0x11);      // another address: not reported
            Assert.That(device.FF00WriteCount, Is.EqualTo(1));
            Assert.That(device.LastFF00Value, Is.EqualTo(0x5A));

            c64.Poke(0x0000, 0x2F);
            c64.Poke(0x0001, 0x34);      // RAM at $E000-$FFFF
            Assert.That(c64.Peek(0xFF00), Is.EqualTo(0x5A), "the write reached the RAM");

            c64.AttachExpansionDevice(null);
            c64.Poke(0xFF00, 0x66);
            Assert.That(device.FF00WriteCount, Is.EqualTo(1), "a pulled-out device hears nothing more");
        }

        /// <summary>
        /// The port's IRQ line interrupts the processor: a small program in RAM counts the
        /// interrupts it takes; its handler tells the device to let go of the line.
        /// </summary>
        [Test]
        public void DeviceIrq_InterruptsTheProcessor()
        {
            C64Machine c64 = NewMachine();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c64.AttachExpansionDevice(device);

            // KERNAL out, I/O in ($01 = $35): the IRQ vector at $FFFE is RAM.
            c64.Poke(0x0000, 0x2F);
            c64.Poke(0x0001, 0x35);
            LoadIrqCounter(c64);
            c64.Cpu.Registers.State.PC = 0xC000;

            c64.Run(50);
            Assert.That(c64.Peek(0xC200), Is.EqualTo(0), "no interrupt before the device pulls the line");

            device.Port!.SetIrq(true);
            c64.Run(50);
            Assert.That(c64.Peek(0xC200), Is.EqualTo(1), "one interrupt taken, then the handler released the line");
        }

        /// <summary>A machine reset reaches the device, and a device that held IRQ lets go.</summary>
        [Test]
        public void MachineReset_ResetsTheDevice()
        {
            C64Machine c64 = NewMachine();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c64.AttachExpansionDevice(device);
            int before = device.ResetCount;

            c64.Reset();
            Assert.That(device.ResetCount, Is.EqualTo(before + 1));
            Assert.That(c64.ExpansionDevice, Is.SameAs(device), "a reset does not pull the device out");
        }

        // At $C000: CLI, then loop. IRQ handler at $C100: count in $C200, tell the device to let
        // go of IRQ ($DE05 = 0), return. Vector $FFFE/$FFFF -> $C100.
        private static void LoadIrqCounter(C64Machine c64)
        {
            byte[] main = { 0x58, 0x4C, 0x01, 0xC0 };                       // CLI / JMP $C001
            byte[] handler = { 0xEE, 0x00, 0xC2, 0xA9, 0x00, 0x8D, 0x05, 0xDE, 0x40 };   // INC $C200 / LDA #0 / STA $DE05 / RTI
            for (int i = 0; i < main.Length; i++) c64.Poke((uint)(0xC000 + i), main[i]);
            for (int i = 0; i < handler.Length; i++) c64.Poke((uint)(0xC100 + i), handler[i]);
            c64.Poke(0xC200, 0x00);
            c64.Poke(0xFFFE, 0x00);
            c64.Poke(0xFFFF, 0xC1);
        }
    }
}
