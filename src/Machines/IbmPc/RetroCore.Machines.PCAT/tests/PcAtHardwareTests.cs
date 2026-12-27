//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.Intelx86;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// AT-topology hardware tests for <see cref="PcAtMachineBase"/> — the Phase 1-2
    /// motherboard wiring per the MAME-derived spec (memory map §6, dual DMA §9,
    /// page registers, port 0x61 / 0x92). These do not require a BIOS.
    /// </summary>
    [TestFixture]
    public class PcAtHardwareTests
    {
        /// <summary>The AT has two distinct 8237A DMA controllers (DMA1 8-bit, DMA2 16-bit).</summary>
        [Test]
        public void DualDma_286_ExposesTwoDistinctControllers()
        {
            PcAt286Machine machine = new PcAt286Machine();

            Assert.That(machine.Dma1, Is.Not.Null);
            Assert.That(machine.Dma2, Is.Not.Null);
            Assert.That(machine.Dma1, Is.Not.SameAs(machine.Dma2));
        }

        /// <summary>
        /// Conventional RAM (0x00500) and extended RAM above 1 MB (0x100000) are both
        /// addressable. The 286 has 4096 KB of extended RAM by default (decided 2026-11-02;
        /// it was 1024 KB, the IBM 5170 1664K, before the ext-ram option came).
        /// </summary>
        [Test]
        public void MemoryMap_286_ConventionalAndExtendedRamAddressable()
        {
            PcAt286Machine machine = new PcAt286Machine();
            ISystemBus bus = machine.Bus;

            Assert.That(machine.ExtendedRamKb, Is.EqualTo(4096));

            // Conventional RAM at 0x00500.
            bus.WriteMemory(0x00500, 0xA5);
            Assert.That(bus.ReadMemory(0x00500), Is.EqualTo((byte)0xA5));

            // Extended RAM at 0x100000 (HMA base) — distinct cell.
            bus.WriteMemory(0x100000, 0x5A);
            Assert.That(bus.ReadMemory(0x100000), Is.EqualTo((byte)0x5A));
            Assert.That(bus.ReadMemory(0x00500), Is.EqualTo((byte)0xA5), "conventional + extended must be distinct cells");
        }

        /// <summary>
        /// On a board without a chip set the processor reads and writes the RAM straight, and
        /// everything else over the bus: the video memory, a write to the BIOS ROM and, with a
        /// watcher on the bus, every byte. A new RAM size takes effect.
        /// </summary>
        /// <param name="extendedKb">The extended RAM to fit before looking.</param>
        [TestCase(4096)]
        [TestCase(1024)]
        [TestCase(0)]
        public void GenericBoard_ProcessorReachesTheRamStraight(int extendedKb)
        {
            PcAt286Machine machine = PcAtTestBios.WithExtendedRam(new PcAt286Machine(), extendedKb);
            RetroCore.SystemBus.PagedMemoryWindow? window = ((Cpu8086)machine.Cpu).Registers.State.PagedMemory;
            Assert.That(window, Is.Not.Null);

            for (uint address = 0x234; address < 0x600000; address += 0x1000)
            {
                bool ram = address < 0xA0000 || (address >= 0x100000 && address < 0x100000 + (uint)extendedKb * 1024);
                string where = "address " + address.ToString("X6");
                Assert.That(window!.TryWrite(address, (byte)(address >> 12)), Is.EqualTo(ram), where + ": write");
                bool straight = window.TryRead(address, out byte value);
                if (ram)
                {
                    Assert.That(straight, Is.True, where + ": read");
                    Assert.That(value, Is.EqualTo((byte)(address >> 12)), where);
                    Assert.That(machine.Bus.ReadMemory(address), Is.EqualTo(value), where + ": the same cell as on the bus");
                }
                else if (address < 0xC0000)
                {
                    Assert.That(straight, Is.False, where + ": video memory");
                }
            }
        }

        /// <summary>
        /// A variant with a VGA option ROM reports EGA/VGA in the CMOS display-type field;
        /// one without it keeps the CGA 80x25 value.
        /// </summary>
        /// <remarks>
        /// Equipment byte (CMOS 0x14) bits 5-4: 00 = EGA/VGA, 10 = CGA 80x25. A BIOS that
        /// cross-checks this field against the adapter it detected refuses to boot otherwise:
        /// the DTK 386sx BIOS 4.26 printed "Display card mismatch, run SETUP" and waited for a
        /// keypress until this was fixed (2026-09-06). The 286 declares no vgabios slot, so it
        /// keeps the CGA value its OpenAT BIOS expects.
        /// </remarks>
        [Test]
        public void Cmos_display_type_follows_the_installed_video_bios()
        {
            PcAt386Machine withVga = new PcAt386Machine();
            bool vgaRomInstalled = false;
            for (int i = 0; i < withVga.RomReport.Count; i++)
                if (withVga.RomReport[i].Slot == "vgabios" && withVga.RomReport[i].IsSatisfied)
                    vgaRomInstalled = true;
            if (vgaRomInstalled)
            {
                Assert.That(withVga.Rtc.ReadRegisterDirect(0x14) & 0x30, Is.EqualTo(0x00),
                    "with a VGA option ROM the CMOS display type must read EGA/VGA (bits 5-4 = 00)");
            }

            // The 286 has no vgabios slot at all, so its display type stays CGA 80x25.
            PcAt286Machine noVga = new PcAt286Machine();
            Assert.That(noVga.Rtc.ReadRegisterDirect(0x14) & 0x30, Is.EqualTo(0x20),
                "with no VGA option ROM the CMOS display type must stay CGA 80x25 (bits 5-4 = 10)");
        }

        /// <summary>
        /// The ext-ram option gives the 286 a new amount of RAM above 1 MB: the bytes up to the
        /// new end answer, the byte after it does not, and the CMOS holds the new size with a
        /// good checksum, so the BIOS counts the same amount at its next POST.
        /// </summary>
        [Test]
        public void ExtRam_option_changes_the_ram_and_the_cmos_size()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--ext-ram=2048" });

            Assert.That(machine.ExtendedRamKb, Is.EqualTo(2048));
            uint last = 0x100000u + 2048u * 1024u - 1u;
            machine.Bus.WriteMemory(last, 0x5A);
            Assert.That(machine.Bus.ReadMemory(last), Is.EqualTo((byte)0x5A), "the last byte of the new RAM");
            machine.Bus.WriteMemory(last + 1, 0x5A);
            Assert.That(machine.Bus.ReadMemory(last + 1), Is.Not.EqualTo((byte)0x5A), "the byte after the new RAM is not RAM");

            // CMOS 0x17/0x18 and the POST copy 0x30/0x31: 2048 = 0x0800, low byte first.
            Assert.That(machine.Rtc.ReadRegisterDirect(0x17), Is.EqualTo((byte)0x00));
            Assert.That(machine.Rtc.ReadRegisterDirect(0x18), Is.EqualTo((byte)0x08));
            Assert.That(machine.Rtc.ReadRegisterDirect(0x30), Is.EqualTo((byte)0x00));
            Assert.That(machine.Rtc.ReadRegisterDirect(0x31), Is.EqualTo((byte)0x08));
            // The AT checksum: the sum of 0x10-0x2D, high byte in 0x2E, low byte in 0x2F.
            int sum = 0;
            for (int i = 0x10; i <= 0x2D; i++)
            {
                sum += machine.Rtc.ReadRegisterDirect(i);
            }
            Assert.That((machine.Rtc.ReadRegisterDirect(0x2E) << 8) | machine.Rtc.ReadRegisterDirect(0x2F), Is.EqualTo(sum & 0xFFFF), "CMOS checksum");

            // Growing it again past the old end works too: the old range does not shadow the new one.
            machine.ConfigureFromArgs(new[] { "--ext-ram=8192" });
            uint far = 0x100000u + 8192u * 1024u - 1u;
            machine.Bus.WriteMemory(far, 0xA5);
            Assert.That(machine.Bus.ReadMemory(far), Is.EqualTo((byte)0xA5), "the last byte of 8 MB above 1 MB");
        }

        /// <summary>
        /// ext-ram refuses what the machine cannot hold: more than the 286's 24 address lines
        /// leave below the BIOS copy at the top of 16 MB (15232 KB), and anything that is not a
        /// whole number. The RAM stays as it was.
        /// </summary>
        [Test]
        public void ExtRam_option_refuses_values_the_machine_cannot_hold()
        {
            PcAt286Machine machine = new PcAt286Machine();
            Assert.That(machine.MaxExtendedRamKb, Is.EqualTo(15232));
            Assert.Throws<System.ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ext-ram=15233" }));
            Assert.Throws<System.ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ext-ram=-1" }));
            Assert.Throws<System.ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ext-ram=4MB" }));
            Assert.That(machine.ExtendedRamKb, Is.EqualTo(4096), "unchanged after a refused value");

            machine.ConfigureFromArgs(new[] { "--ext-ram=15232" });
            Assert.That(machine.ExtendedRamKb, Is.EqualTo(15232), "the largest size is accepted");

            PcAt386Machine at386 = new PcAt386Machine();
            Assert.That(at386.MaxExtendedRamKb, Is.EqualTo(65535), "386: the CMOS field's limit");
        }

        /// <summary>
        /// Each variant declares ext-ram as a machine option, so it shows in machine.info (the
        /// help text), in the desktop app's configuration window and in the saved machine
        /// configuration, with the variant's own default and limit.
        /// </summary>
        [Test]
        public void ExtRam_is_a_declared_option_on_every_variant()
        {
            AssertExtRamOption(typeof(PcAt286Machine), "4096", 15232);
            AssertExtRamOption(typeof(PcAt386Machine), "4096", 65535);
            AssertExtRamOption(typeof(PcAt486Machine), "8192", 65535);
        }

        /// <summary>The 486 variant declares 8192 KB of extended RAM.</summary>
        [Test]
        public void MemoryMap_486_HasEightMegExtendedRam()
        {
            PcAt486Machine machine = new PcAt486Machine();

            Assert.That(machine.ExtendedRamKb, Is.EqualTo(8192));
            // A cell well inside the 8 MB extended region.
            machine.Bus.WriteMemory(0x700000, 0x44);
            Assert.That(machine.Bus.ReadMemory(0x700000), Is.EqualTo((byte)0x44));
        }

        /// <summary>The 386 variant declares 4096 KB of extended RAM.</summary>
        [Test]
        public void MemoryMap_386_HasFourMegExtendedRam()
        {
            PcAt386Machine machine = new PcAt386Machine();

            Assert.That(machine.ExtendedRamKb, Is.EqualTo(4096));
            // A cell well inside the 4 MB extended region.
            machine.Bus.WriteMemory(0x300000, 0x33);
            Assert.That(machine.Bus.ReadMemory(0x300000), Is.EqualTo((byte)0x33));
        }

        /// <summary>
        /// DMA1 (8-bit) physical address = (page &lt;&lt; 16) | offset. Channel 2 (floppy)
        /// reads its page from port 0x81 per the AT scrambled page-register mapping.
        /// </summary>
        [Test]
        public void Dma1_PhysicalAddress_CombinesPageAndOffset()
        {
            PcAt286Machine machine = new PcAt286Machine();

            // Channel 2's page register is port 0x81. Set page = 0x12.
            machine.Bus.WriteIO(0x81, 0x12);

            uint phys = machine.GetDmaPhysicalAddress(channel: 2, dmaOffset: 0x3456, word: false);
            Assert.That(phys, Is.EqualTo(0x123456u));
        }

        /// <summary>
        /// DMA2 (16-bit) physical address = (page &lt;&lt; 16 &amp; 0xFE0000) | (offset &lt;&lt; 1).
        /// Channel 6's page register is port 0x89.
        /// </summary>
        [Test]
        public void Dma2_PhysicalAddress_UsesWordAddressing()
        {
            PcAt286Machine machine = new PcAt286Machine();

            // Channel 6's page register is port 0x89. Set page = 0x34.
            machine.Bus.WriteIO(0x89, 0x34);

            // offset 0x1000 → doubled to 0x2000; page 0x34 << 16 & 0xFE0000 = 0x340000.
            uint phys = machine.GetDmaPhysicalAddress(channel: 6, dmaOffset: 0x1000, word: true);
            Assert.That(phys, Is.EqualTo(0x342000u));
        }

        /// <summary>
        /// Port 0x92 bit 1 (fast A20) toggles the board A20 latch state.
        /// </summary>
        /// <remarks>
        /// The board A20 is the 8042's A20 OR the port-0x92 bit. The 8042 switches its A20 ON
        /// at reset (IBM AT 8042 ROM 1503033, 0045: output port CF), so the test first turns
        /// the 8042's A20 off with command D1, as a BIOS does, to see the port-0x92 bit alone.
        /// </remarks>
        [Test]
        public void Port92_FastA20_TogglesA20State()
        {
            PcAt286Machine machine = new PcAt286Machine();
            Assert.That(machine.A20Enabled, Is.True, "A20 on after reset: the 8042 sets it (ROM 0045)");
            machine.Bus.WriteIO(0x64, 0xD1);   // 8042: write output port
            machine.Bus.WriteIO(0x60, 0x01);   // A20 off, CPU reset line high
            Assert.That(machine.A20Enabled, Is.False, "A20 off once the 8042's A20 is off and port 0x92 is clear");

            machine.Bus.WriteIO(0x92, 0x02);   // set fast-A20 bit
            Assert.That(machine.A20Enabled, Is.True);

            machine.Bus.WriteIO(0x92, 0x00);   // clear it
            Assert.That(machine.A20Enabled, Is.False);
        }

        private static void AssertExtRamOption(System.Type machine, string expectedDefault, long expectedMax)
        {
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Machines.MachineOptionAttribute> options =
                RetroCore.Abstractions.Machines.MachineOptionParser.GetOptionAttributes(machine);
            RetroCore.Abstractions.Machines.MachineOptionAttribute? found = null;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == "ext-ram")
                {
                    found = options[i];
                }
            }
            Assert.That(found, Is.Not.Null, machine.Name + " declares ext-ram");
            Assert.That(found!.Default, Is.EqualTo(expectedDefault), machine.Name + " default");
            Assert.That(found.Min, Is.EqualTo(0L), machine.Name + " min");
            Assert.That(found.Max, Is.EqualTo(expectedMax), machine.Name + " max");
            Assert.That(found.Description, Is.Not.Empty, machine.Name + " help text");
        }

        /// <summary>The POST diagnostic port (0x80) latches the last written code.</summary>
        [Test]
        public void Port80_PostCode_Latches()
        {
            PcAt286Machine machine = new PcAt286Machine();

            machine.Bus.WriteIO(0x80, 0xC3);
            Assert.That(machine.Bus.ReadIO(0x80), Is.EqualTo((byte)0xC3));
        }
    }
}
