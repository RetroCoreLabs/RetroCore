//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus.Memory;
using RetroCore.SystemBus.Paging;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Banking / paging tests — Dragon64-style region with two banks that
    /// remap a single ROM to different CPU address ranges based on a
    /// controller chip's state.
    /// </summary>
    [TestFixture]
    public class BankingTests
    {
        [Test]
        public void PagedMapper_SwitchesBanks_ViaController()
        {
            FakeController controller = new FakeController();
            byte[] romData = new byte[0x4000];
            for (int i = 0; i < romData.Length; i++) romData[i] = (byte)(i & 0xFF);
            BankableROM rom = new BankableROM(0, 0x4000, romData, "Dragon64_ROM");

            PageRegion region = new PageRegion("Dragon64_ROM", "ROM", controller);
            MemoryBank bank0 = new MemoryBank(0, "32K_Mode", rom);
            bank0.AddMapping(0x8000, 0xBFFF, 0x0000);
            bank0.AddMapping(0xFFF0, 0xFFFF, 0x3FF0);
            region.AddBank(bank0);

            MemoryBank bank1 = new MemoryBank(1, "64K_Mode", rom);
            bank1.AddMapping(0xC000, 0xFFFF, 0x0000);
            region.AddBank(bank1);

            PagedMemoryMapper paged = new PagedMemoryMapper();
            RAM baseRam = new RAM(0, 0x10000, "RAM");
            paged.SetBaseRAM(baseRam);
            paged.AddPage(region);

            // Bank 0 active — ROM at $8000, vectors at $FFF0.
            // The mapper caches a per-page dispatch table rebuilt on Invalidate(); the
            // controller is mutated out-of-band here, so invalidate after each change
            // exactly as the owning machine does via the controller's change event.
            controller.Bank = 0;
            paged.Invalidate();
            Assert.That(paged.ReadByte(0x8001), Is.EqualTo((byte)0x01));
            Assert.That(paged.ReadByte(0xFFF0), Is.EqualTo((byte)0xF0), "0xFFF0 maps to ROM offset 0x3FF0 → data[0x3FF0] = 0xF0.");
            Assert.That(paged.ReadByte(0xC000), Is.EqualTo((byte)0x00), "Bank 0 doesn't cover 0xC000 — falls through to RAM (zeroed).");

            // Bank 1 active — ROM at $C000.
            controller.Bank = 1;
            paged.Invalidate();
            Assert.That(paged.ReadByte(0xC000), Is.EqualTo((byte)0x00), "Bank 1 ROM offset 0 = data[0] = 0.");
            Assert.That(paged.ReadByte(0xC005), Is.EqualTo((byte)0x05));
        }

        /// <summary>
        /// A look through the mapper asks each device for its look, at an I/O device of every kind, and leaves
        /// what the processor's last access said about missing memory.
        /// </summary>
        [Test]
        public void PagedMapper_ALook_ReadsNoDevice()
        {
            CountingDevice always = new CountingDevice(0xFF10, 0xFF1F);
            CountingDevice windowed = new CountingDevice(0x0000, 0xFFFF);
            CountingDevice gated = new CountingDevice(0xD000, 0xDFFF);
            PagedMemoryMapper paged = new PagedMemoryMapper();
            RAM ram = new RAM(0, 0x8000, "RAM");
            ram.WriteByte(0x1234, 0x56);
            paged.SetBaseRAM(ram);
            paged.AddIODevice(always);
            paged.AddWindowedIODevice(windowed, 0x0000, 0x0001);
            paged.AddGatedIODevice(gated, new AlwaysVisible(), "IO");
            paged.ReadByte(0x9000);
            Assert.That(paged.MemoryUnavailable, Is.True, "precondition: nothing is at $9000");
            IMemoryDevice mapper = paged;

            Assert.That(mapper.PeekByte(0xFF10), Is.EqualTo(CountingDevice.Looked));
            Assert.That(mapper.PeekByte(0x0001), Is.EqualTo(CountingDevice.Looked));
            Assert.That(mapper.PeekByte(0xD000), Is.EqualTo(CountingDevice.Looked));
            Assert.That(mapper.PeekByte(0x1234), Is.EqualTo((byte)0x56), "RAM");
            Assert.That(always.Reads + windowed.Reads + gated.Reads, Is.Zero, "a look reads no device");
            Assert.That(paged.MemoryUnavailable, Is.True, "as the last read left it");
            Assert.That(mapper.ReadByte(0xD000), Is.EqualTo(CountingDevice.Read));
        }

        private sealed class AlwaysVisible : IIoVisibilityController
        {
            public bool IsIoVisible(string regionName) => true;
        }

        /// <summary>A device that counts its reads and tells a look from a read by the value.</summary>
        private sealed class CountingDevice(uint start, uint end) : IMemoryDevice
        {
            public const byte Looked = 0x40, Read = 0x80;

            public int Reads;

            public string Name => "counting device";
            public string ChipType => "counting device";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => start;
            public uint EndAddress => end;
            public uint Size => end - start + 1;
            public ushort MemoryType { get; set; }
            public bool IsMappedAddress(uint address) => address >= start && address <= end;
            public byte ReadByte(uint address) { Reads++; return Read; }
            public byte PeekByte(uint address) => Looked;
            public void WriteByte(uint address, byte value) { }
            public void Reset() { }
        }

        [Test]
        public void MachineBuilder_WithBankController_WiresRomBanking()
        {
            FakeController controller = new FakeController();
            byte[] romData = new byte[0x4000];
            for (int i = 0; i < romData.Length; i++) romData[i] = (byte)(i & 0xFF);

            MachineBuilder builder = new MachineBuilder();
            builder
                .Memory()
                    .Ram(0x0000, 0xFFFF, "RAM")
                    .ROM("Dragon64_ROM")
                        .WithBankController(controller, regionName: "ROM")
                            .DefineBank(0, "32K_Mode")
                                .At(0x8000, 0xBFFF)
                                .At(0xFFF0, 0xFFFF).Offset(0x3FF0)
                            .DefineBank(1, "64K_Mode")
                                .At(0xC000, 0xFFFF)
                        .LoadArray(romData);
            SystemBus bus = builder.Build();

            // The controller is mutated out-of-band here; invalidate the paged
            // mapper's dispatch table after each change (the owning machine does this
            // via the controller's change event).
            controller.Bank = 0;
            builder.PagedMemory?.Invalidate();
            Assert.That(bus.ReadMemory(0x8001), Is.EqualTo((byte)0x01));

            controller.Bank = 1;
            builder.PagedMemory?.Invalidate();
            Assert.That(bus.ReadMemory(0xC005), Is.EqualTo((byte)0x05));
        }

        // ── ROM-or-RAM toggling region (C128-style) ──

        /// <summary>
        /// A <c>BankedRegion</c> toggles live between its ROM body and the base RAM
        /// underneath as the controller's bank changes: bank 0 reads the ROM, bank 1
        /// (transparent) yields to RAM, and writes always reach the RAM beneath.
        /// </summary>
        [Test]
        public void BankedRegion_TogglesRomVsRam_LiveWithController()
        {
            FakeController controller = new FakeController();
            byte[] romData = new byte[0x4000];
            for (int i = 0; i < romData.Length; i++) romData[i] = 0xAA;

            MachineBuilder builder = new MachineBuilder();
            builder
                .Memory()
                    .Ram(0x0000, 0xFFFF, "RAM")
                    .BankedRegion("BASIC", 0x4000, 0x7FFF).Rom(romData).OrRam().ControlledBy(controller);
            SystemBus bus = builder.Build();

            // Seed the RAM underneath (the write falls through the ROM bank to DRAM).
            // The controller is mutated out-of-band, so invalidate the dispatch table
            // after each change exactly as the owning machine does via its event.
            controller.Bank = 0;   // ROM banked in
            builder.PagedMemory?.Invalidate();
            bus.WriteMemory(0x4000, 0x55);
            Assert.That(bus.ReadMemory(0x4000), Is.EqualTo((byte)0xAA), "ROM body answers when bank 0 active");

            controller.Bank = 1;   // transparent → RAM
            builder.PagedMemory?.Invalidate();
            Assert.That(bus.ReadMemory(0x4000), Is.EqualTo((byte)0x55), "RAM answers when transparent bank active");

            // A region address outside the ROM windows is plain RAM regardless.
            Assert.That(bus.ReadMemory(0x0010), Is.EqualTo((byte)0x00));
        }

        // ── Page relocation (C128 zero-page / stack) ──

        /// <summary>
        /// A <c>RelocatableRegion</c> redirects a page access to a different physical
        /// RAM page when its translator requests relocation, and leaves the access at
        /// its original page when the translator declines (identity / normal config).
        /// </summary>
        [Test]
        public void RelocatableRegion_TranslatesPageToPhysicalRam()
        {
            FakeTranslator translator = new FakeTranslator();

            MachineBuilder builder = new MachineBuilder();
            builder
                .Memory()
                    .Ram(0x0000, 0xFFFF, "RAM")
                    .RelocatableRegion("PAGE0", 0x0000, 0x00FF).ControlledBy(translator);
            SystemBus bus = builder.Build();
            PagedMemoryMapper? mapper = builder.PagedMemory;

            // Distinguish the physical pages: $00xx holds 0x11, $10xx holds 0x99.
            // Write while relocation is OFF so $0042 lands on physical page 0.
            // The translator is mutated out-of-band, so invalidate the dispatch table
            // after each change exactly as the owning machine does via its event.
            translator.Relocate = false;
            mapper?.Invalidate();
            bus.WriteMemory(0x0042, 0x11);

            // Write to physical page $10 directly (no relocation region covers it).
            bus.WriteMemory(0x1042, 0x99);

            // Normal config (no relocation): $0042 reads physical page 0.
            Assert.That(bus.ReadMemory(0x0042), Is.EqualTo((byte)0x11), "no relocation → reads physical page 0");

            // Turn relocation on: the translator redirects $00xx → $10xx, so $0042
            // now reads the byte at physical $1042.
            translator.Relocate = true;
            translator.TargetPage = 0x10;
            mapper?.Invalidate();
            Assert.That(bus.ReadMemory(0x0042), Is.EqualTo((byte)0x99), "relocation → reads physical page $10");

            // A write through the relocated window lands on the physical target.
            bus.WriteMemory(0x0050, 0x77);
            translator.Relocate = false;
            mapper?.Invalidate();
            Assert.That(bus.ReadMemory(0x1050), Is.EqualTo((byte)0x77), "relocated write reached physical $1050");
        }

        private sealed class FakeController : IBankController
        {
            public int Bank { get; set; } = 0;
            public int GetActiveBankForRegion(string regionName) => Bank;
            public void SetActiveBankForRegion(string regionName, int bankId) { Bank = bankId; }
        }

        private sealed class FakeTranslator : IPageTranslator
        {
            public bool Relocate { get; set; }
            public uint TargetPage { get; set; }

            public bool TryTranslatePage(string regionName, uint cpuAddress, out uint physicalAddress)
            {
                if (Relocate)
                {
                    physicalAddress = (TargetPage << 8) | (cpuAddress & 0xFF);
                    return true;
                }
                physicalAddress = cpuAddress;
                return false;
            }
        }
    }

    /// <summary>
    /// Memory-space tests — MMU-style multi-space dispatch via
    /// <see cref="SystemBus.ReadPhysical"/> / <see cref="SystemBus.WritePhysical"/>.
    /// </summary>
    [TestFixture]
    public class MemorySpaceTests
    {
        [Test]
        public void Spaces_DispatchIndependently_PerSpace()
        {
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .Space(0, "OBMEM").Ram(0x000000, 0x00FFFF, "ObMemRAM")
                    .Space(1, "OBIO").Ram(0x000000, 0x00FFFF, "ObIoRAM")
                .Build();

            Assert.That(bus.HasMemorySpaces, Is.True);
            bus.WritePhysical(0x100, space: 0, value: 0xAA);
            bus.WritePhysical(0x100, space: 1, value: 0xBB);
            Assert.That(bus.ReadPhysical(0x100, 0), Is.EqualTo((byte)0xAA));
            Assert.That(bus.ReadPhysical(0x100, 1), Is.EqualTo((byte)0xBB));
        }

        [Test]
        public void IsAddressMapped_ReturnsFalse_ForUnmappedSpaceAndAddress()
        {
            SystemBus bus = new MachineBuilder()
                .Memory()
                    .Space(0, "OBMEM").Ram(0x000000, 0x00FFFF, "ObMemRAM")
                .Build();

            Assert.That(bus.IsAddressMapped(0x0100, 0), Is.True);
            Assert.That(bus.IsAddressMapped(0x020000, 0), Is.False, "Above 64KB — no range covers it.");
        }
    }
}
