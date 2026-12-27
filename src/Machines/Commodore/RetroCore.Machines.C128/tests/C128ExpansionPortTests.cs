//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The C128 expansion port as a device sees it: the I/O area <c>$DE00-$DFFF</c>, RAM access
    /// while holding the bus (in the 64 KB block of <c>$D506</c> bits 6-7), the IRQ line and the
    /// notice of a write to <c>$FF00</c>. Uses <see cref="FakeCommodoreExpansionDevice"/>, a
    /// made-up device, on a machine with empty ROMs (no ROM file needed).
    /// </summary>
    [TestFixture]
    public class C128ExpansionPortTests
    {
        // MMU configuration values for $FF00: bit 0 = 0 keeps the I/O chips in.
        private const byte RomsAndIo = 0x00;        // system ROMs and I/O, RAM block 0
        private const byte AllRamIoInBlock0 = 0x3E; // RAM everywhere but the I/O area, block 0
        private const byte AllRamBlock0 = 0x3F;     // RAM everywhere, block 0
        private const byte AllRamBlock1 = 0x7F;     // RAM everywhere, block 1

        private static C128Machine NewMachine()
        {
            C128Machine c128 = new C128Machine(c64Rom: null);
            c128.Run(1);         // takes the RESET that building the machine left waiting
            return c128;
        }

        /// <summary>With nothing plugged in the I/O area reads $FF and takes writes without effect.</summary>
        [Test]
        public void EmptyPort_ReadsFF()
        {
            C128Machine c128 = NewMachine();
            c128.Poke(0xFF00, RomsAndIo);
            c128.Poke(0xDE00, 0x12);
            Assert.That(c128.Peek(0xDE00), Is.EqualTo(0xFF));
            Assert.That(c128.Peek(0xDFFF), Is.EqualTo(0xFF));
            Assert.That(c128.ExpansionDevice, Is.Null);
        }

        /// <summary>
        /// A plugged-in device answers reads and writes in I/O 1 and I/O 2 while the I/O area is
        /// banked in, and not while it is banked out; pulled out, the area is empty again.
        /// </summary>
        [Test]
        public void Device_AnswersTheIoArea_WhileIoIsBankedIn()
        {
            C128Machine c128 = NewMachine();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c128.AttachExpansionDevice(device);
            Assert.That(c128.ExpansionDevice, Is.SameAs(device));
            Assert.That(device.PluggedInCount, Is.EqualTo(1));

            c128.Poke(0xFF00, RomsAndIo);
            c128.Poke(0xDE00, 0x3C);
            Assert.That(c128.Peek(0xDE00), Is.EqualTo(0x3C), "I/O 1 register reads back");
            Assert.That(c128.Peek(0xDF00), Is.EqualTo(0xA5), "I/O 2 reaches the device");

            // I/O banked out: $DE00 is RAM, the device is not reached.
            c128.Poke(0xFF00, AllRamBlock0);
            c128.Poke(0xDE00, 0x99);
            c128.Poke(0xFF00, RomsAndIo);
            Assert.That(c128.Peek(0xDE00), Is.EqualTo(0x3C), "the RAM write did not reach the device");

            c128.AttachExpansionDevice(null);
            Assert.That(device.UnpluggedCount, Is.EqualTo(1));
            Assert.That(c128.Peek(0xDE00), Is.EqualTo(0xFF), "empty port again");
        }

        /// <summary>
        /// DMA reaches the RAM block chosen by <c>$D506</c> bits 6-7, whatever block the
        /// processor is in and whatever ROM it has banked in.
        /// </summary>
        [Test]
        public void Dma_UsesTheRamBlockOfD506Bits6And7_PastTheRomBanking()
        {
            C128Machine c128 = NewMachine();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c128.AttachExpansionDevice(device);
            ICommodoreExpansionPort port = device.Port!;

            // Mark $4000 (under BASIC ROM in the default map) in both blocks.
            c128.Poke(0xFF00, AllRamBlock0);
            c128.Poke(0x4000, 0x10);
            c128.Poke(0xFF00, AllRamBlock1);
            c128.Poke(0x4000, 0x21);

            // System ROMs banked in, processor in block 0.
            c128.Poke(0xFF00, RomsAndIo);
            c128.Poke(0xD506, 0x00);
            Assert.That(port.ReadDmaRam(0x4000), Is.EqualTo(0x10), "$D506 bits 6-7 = 00: block 0 RAM, not the ROM");
            c128.Poke(0xD506, 0x40);
            Assert.That(port.ReadDmaRam(0x4000), Is.EqualTo(0x21), "$D506 bits 6-7 = 01: block 1 RAM");

            // DMA writes go to the same block.
            port.WriteDmaRam(0x4001, 0x77);
            port.WriteDmaRam(0xD000, 0x78);          // RAM under the I/O area, block 1
            c128.Poke(0xFF00, AllRamBlock1);
            Assert.That(c128.Peek(0x4001), Is.EqualTo(0x77), "the processor in block 1 sees the DMA write");
            Assert.That(c128.Peek(0xD000), Is.EqualTo(0x78), "also under the I/O area");
            c128.Poke(0xFF00, AllRamBlock0);
            Assert.That(c128.Peek(0x4001), Is.Not.EqualTo(0x77), "block 0 was not written");
        }

        /// <summary>
        /// The banked calls see what the processor has banked in: the VIC register with the I/O
        /// chips in, the system ROM where it is in, and everywhere else the RAM block of
        /// <c>$D506</c> bits 6-7.
        /// </summary>
        [Test]
        public void BankedDma_SeesTheIoChipsAndRoms_TheProcessorHasBankedIn()
        {
            C128Machine c128 = NewMachine();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c128.AttachExpansionDevice(device);
            ICommodoreExpansionPort port = device.Port!;

            // Mark the RAM of block 0 under the ROM at $4000 and under the I/O chips at $D020.
            c128.Poke(0xD506, 0x00);
            c128.Poke(0xFF00, AllRamBlock0);
            c128.Poke(0x4000, 0x10);
            c128.Poke(0xD020, 0x33);
            Assert.That(port.ReadDmaBanked(0x4000), Is.EqualTo(0x10), "ROM out: the RAM");
            Assert.That(port.ReadDmaBanked(0xD020), Is.EqualTo(0x33), "I/O out: the RAM");
            port.WriteDmaBanked(0xD021, 0x55);
            Assert.That(c128.Peek(0xD021), Is.EqualTo(0x55), "I/O out: the write is in the RAM");

            // System ROMs and I/O chips banked in.
            c128.Poke(0xFF00, RomsAndIo);
            byte romByte = c128.Peek(0x4000);
            Assert.That(romByte, Is.Not.EqualTo(0x10), "the test needs a ROM byte that differs from the mark");
            Assert.That(port.ReadDmaBanked(0x4000), Is.EqualTo(romByte), "ROM in: the ROM");
            Assert.That(port.ReadDmaRam(0x4000), Is.EqualTo(0x10), "the RAM call still reads the RAM");
            port.WriteDmaBanked(0x4000, 0x11);
            Assert.That(port.ReadDmaRam(0x4000), Is.EqualTo(0x11), "a write where a ROM is in lands in the RAM under it");
            port.WriteDmaBanked(0xD020, 0x0A);
            Assert.That(c128.Peek(0xD020) & 0x0F, Is.EqualTo(0x0A), "I/O in: the border colour register took the write");
            Assert.That(port.ReadDmaBanked(0xD020) & 0x0F, Is.EqualTo(0x0A), "and reads back through the banked call");
            c128.Poke(0xFF00, AllRamBlock0);
            Assert.That(c128.Peek(0xD020), Is.EqualTo(0x33), "the RAM under the register is untouched");
        }

        /// <summary>The device's own registers start a DMA read and write (the path a real device uses).</summary>
        [Test]
        public void Device_UsesDmaFromItsOwnRegisters()
        {
            C128Machine c128 = NewMachine();
            c128.AttachExpansionDevice(new FakeCommodoreExpansionDevice());

            c128.Poke(0xFF00, AllRamIoInBlock0);
            c128.Poke(0x3000, 0x99);
            c128.Poke(0xDE01, 0x00);
            c128.Poke(0xDE02, 0x30);
            Assert.That(c128.Peek(0xDE03), Is.EqualTo(0x99), "DMA read of $3000");
            c128.Poke(0xDE03, 0x77);
            Assert.That(c128.Peek(0x3000), Is.EqualTo(0x77), "DMA write to $3000");
        }

        /// <summary>
        /// The device is told of every write to <c>$FF00</c>, and the MMU still takes the value.
        /// A write to <c>$D500</c>, the same register at its other address, is not reported.
        /// </summary>
        [Test]
        public void WriteToFF00_IsReportedToTheDevice_AndStillReachesTheMmu()
        {
            C128Machine c128 = NewMachine();
            c128.Poke(0xFF00, RomsAndIo);     // empty port

            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c128.AttachExpansionDevice(device);
            Assert.That(device.FF00WriteCount, Is.EqualTo(0));

            c128.Poke(0xFF00, AllRamIoInBlock0);
            Assert.That(device.FF00WriteCount, Is.EqualTo(1));
            Assert.That(device.LastFF00Value, Is.EqualTo(AllRamIoInBlock0));
            Assert.That(c128.Peek(0xFF00), Is.EqualTo(AllRamIoInBlock0), "the MMU took the value");

            c128.Poke(0xD500, RomsAndIo);
            Assert.That(device.FF00WriteCount, Is.EqualTo(1), "$D500 is another address");

            c128.AttachExpansionDevice(null);
            c128.Poke(0xFF00, AllRamIoInBlock0);
            Assert.That(device.FF00WriteCount, Is.EqualTo(1), "a pulled-out device hears nothing more");
        }

        /// <summary>
        /// The port's IRQ line interrupts the 8502: a small program in RAM counts the interrupts
        /// it takes; its handler tells the device to let go of the line.
        /// </summary>
        [Test]
        public void DeviceIrq_InterruptsTheProcessor()
        {
            C128Machine c128 = NewMachine();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c128.AttachExpansionDevice(device);

            // RAM everywhere but the I/O area: the IRQ vector at $FFFE is RAM.
            c128.Poke(0xFF00, AllRamIoInBlock0);
            LoadIrqCounter(c128);
            c128.Cpu.Registers.State.PC = 0x3000;

            c128.Run(50);
            Assert.That(c128.Peek(0x3200), Is.EqualTo(0), "no interrupt before the device pulls the line");

            device.Port!.SetIrq(true);
            c128.Run(50);
            Assert.That(c128.Peek(0x3200), Is.EqualTo(1), "one interrupt taken, then the handler released the line");
        }

        /// <summary>A machine reset reaches the device and does not pull it out.</summary>
        [Test]
        public void MachineReset_ResetsTheDevice()
        {
            C128Machine c128 = NewMachine();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            c128.AttachExpansionDevice(device);
            int before = device.ResetCount;

            c128.Reset();
            Assert.That(device.ResetCount, Is.EqualTo(before + 1));
            Assert.That(c128.ExpansionDevice, Is.SameAs(device));
        }

        // At $3000: CLI, then loop. IRQ handler at $3100: count in $3200, tell the device to let
        // go of IRQ ($DE05 = 0), return. Vector $FFFE/$FFFF -> $3100.
        private static void LoadIrqCounter(C128Machine c128)
        {
            byte[] main = { 0x58, 0x4C, 0x01, 0x30 };                       // CLI / JMP $3001
            byte[] handler = { 0xEE, 0x00, 0x32, 0xA9, 0x00, 0x8D, 0x05, 0xDE, 0x40 };   // INC $3200 / LDA #0 / STA $DE05 / RTI
            for (int i = 0; i < main.Length; i++) c128.Poke((uint)(0x3000 + i), main[i]);
            for (int i = 0; i < handler.Length; i++) c128.Poke((uint)(0x3100 + i), handler[i]);
            c128.Poke(0x3200, 0x00);
            c128.Poke(0xFFFE, 0x00);
            c128.Poke(0xFFFF, 0x31);
        }
    }
}
