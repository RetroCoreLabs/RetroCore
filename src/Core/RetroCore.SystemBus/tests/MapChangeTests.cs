//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Memory;
using RetroCore.SystemBus.Memory;
using RetroCore.SystemBus.Paging;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// The bus remembers what answers an address. Each test uses an address, changes the memory map in one way, and
    /// uses it again: the change counts from the next access, for bytes, words and longs, read and written.
    /// </summary>
    [TestFixture]
    public class MapChangeTests
    {
        private const uint At = 0x8000;
        private const uint Size = 0x2000;

        private SystemBus _bus = null!;

        /// <summary>
        /// Makes a bus with 24 address lines and nothing on it.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _bus = new SystemBus();
            _bus.SetEndian(Endian.BigEndian);
            _bus.SetAddressBusMask(24);
        }

        /// <summary>
        /// A device added answers where nobody did, one added behind another does not, and the first removed gives way
        /// to the second.
        /// </summary>
        [Test]
        public void ADevice_AddedAndRemoved()
        {
            Expect(0xFF);
            Attach("A", 0xA1);
            Expect(0xA1);
            Attach("B", 0xB2);
            Expect(0xA1);
            _bus.DetachDevice("A");
            Expect(0xB2);
            _bus.DetachDevice("B");
            Expect(0xFF);
        }

        /// <summary>
        /// A device switched off gives way to the one behind it, by the bus and on the chip itself.
        /// </summary>
        [Test]
        public void ADevice_SwitchedOffAndOn()
        {
            Cell a = Attach("A", 0xA1);
            Attach("B", 0xB2);
            Expect(0xA1);
            _bus.DisableMemoryDevice("A");
            Expect(0xB2);
            _bus.EnableMemoryDevice("A");
            Expect(0xA1);
            a.IsEnabled = false;
            Expect(0xB2);
            a.IsEnabled = true;
            Expect(0xA1);
        }

        /// <summary>
        /// A device that gets another address leaves the old one and answers at the new one, and one taken from the
        /// bus no longer changes anything there.
        /// </summary>
        [Test]
        public void ADevice_Moved()
        {
            Cell a = Attach("A", 0xA1);
            Attach("B", 0xB2);
            Expect(0xA1);
            Assert.That(_bus.ReadMemory(At + 0x10000), Is.EqualTo(0xFF));
            a.MoveTo(At + 0x10000);
            Expect(0xB2);
            Assert.That(_bus.ReadMemory(At + 0x10000), Is.EqualTo(0xA1));
            _bus.DetachDevice("A");
            a.MoveTo(At);
            Expect(0xB2);
        }

        /// <summary>
        /// The memory chips of this package tell of their own moves: the mirror of a RAM, and a ROM that claims nothing
        /// while it is off.
        /// </summary>
        [Test]
        public void MemoryChips_ThatMove()
        {
            RAM ram = new RAM(0x1000, 0x1000, "ram");
            ram.WriteByte(0x1000, 0x77);
            _bus.AttachMemoryDevice(ram);
            Assert.That(_bus.ReadMemory(0x5000), Is.EqualTo(0xFF));
            ram.SetMirrorAddress(0x5000, 0x5FFF);
            ram.EnableMirrorAddress = true;
            Assert.That(_bus.ReadMemory(0x5000), Is.EqualTo(ram.ReadByte(0x5000)));
            Assert.That(_bus.IsAddressMapped(0x5000), Is.True);
            ram.EnableMirrorAddress = false;
            Assert.That(_bus.IsAddressMapped(0x5000), Is.False);

            BankableROM rom = new BankableROM(At, Size, new byte[Size], "rom") { IsEnabled = false };
            _bus.AttachMemoryDevice(rom);
            Expect(0xFF);
            rom.IsEnabled = true;
            Expect(0x00);
            rom.IsEnabled = false;
            Expect(0xFF);
        }

        /// <summary>
        /// A memory range covers the device from the moment it is there to the moment it is taken away, and writes to
        /// ROM are lost.
        /// </summary>
        [Test]
        public void ARange_AddedAndRemoved()
        {
            Cell a = Attach("A", 0xA1);
            Expect(0xA1);
            byte[] ram = Filled(0x11);
            _bus.InstallFastMemory(At, At + Size - 1, ram, false, "ram");
            Expect(0x11);
            _bus.WriteMemory16(At, 0x2222);
            Assert.That(ram[1], Is.EqualTo(0x22));
            _bus.RemoveFastMemory(At);
            Expect(0xA1);
            _bus.InstallFastMemory(At, At + Size - 1, Filled(0x33), true, "rom");
            a.Written = 0;
            _bus.WriteMemory32(At, 0x55555555);
            Assert.That(a.Written, Is.Zero, "a write to ROM does not reach the device behind it");
            Expect(0x33);
        }

        /// <summary>
        /// A memory whose size is not a power of two repeats in pieces, and its bytes are not always neighbours: a word
        /// and a long give the same bytes as one by one.
        /// </summary>
        [Test]
        public void ARange_OfAnOddSize()
        {
            byte[] ram = new byte[0x1800];
            for (int i = 0; i < ram.Length; i++) ram[i] = (byte)(i * 7 + (i >> 8));
            _bus.InstallFastMemory(At, At + 0x3FFF, ram, false, "odd");
            for (uint address = At + 0x7FD; address < At + 0x803; address++)
            {
                uint bytes = 0;
                for (uint i = 0; i < 4; i++) bytes = (bytes << 8) | _bus.ReadMemory(address + i);
                Assert.That(_bus.ReadMemory16(address), Is.EqualTo((ushort)(bytes >> 16)), $"word at {address:X}");
                Assert.That(_bus.ReadMemory32(address), Is.EqualTo(bytes), $"long at {address:X}");
            }
        }

        /// <summary>
        /// An overlay added, switched on and off, and one that ends with the first write into it.
        /// </summary>
        [Test]
        public void AnOverlay_SwitchedOnAndOff()
        {
            byte[] ram = Filled(0x11);
            _bus.InstallFastMemory(At, At + Size - 1, ram, false, "ram");
            Expect(0x11);
            _bus.InstallOverlay(At, At + Size - 1, Filled(0x44), true, "rom", enabled: true);
            Expect(0x44);
            _bus.WriteMemory(At, 0x12);
            Assert.That(ram[0], Is.EqualTo(0x12), "a write goes to the RAM underneath");
            ram[0] = 0x11;
            _bus.SetOverlayEnabled("rom", false);
            Expect(0x11);
            _bus.SetOverlayEnabled("rom", true);
            _bus.SetOverlayEnabled("rom", true);
            Expect(0x44);
            _bus.SetOverlayEnabled("rom", false);

            _bus.InstallOverlay(At, At + Size - 1, Filled(0x66), true, "power-on", enabled: true, disableOnWrite: true);
            Expect(0x66);
            _bus.WriteMemory16(At, 0x1111);
            Assert.That(_bus.IsOverlayEnabled("power-on"), Is.False);
            Expect(0x11);
        }

        /// <summary>
        /// An intercept comes before everything while it is set, and may change the map in the middle of an access.
        /// </summary>
        [Test]
        public void AnIntercept_SetAndTakenAway()
        {
            byte[] ram = Filled(0x11);
            _bus.InstallFastMemory(At, At + Size - 1, ram, false, "ram");
            _bus.InstallOverlay(At, At + Size - 1, Filled(0x44), true, "rom");
            Expect(0x11);
            Banked banked = new Banked(_bus);
            _bus.SetMemoryIntercept(banked);
            Expect(0x99);
            banked.SwitchesRom = true;
            Assert.That(_bus.ReadMemory(At), Is.EqualTo(0x44), "the overlay it switched on answers this same read");
            _bus.SetMemoryIntercept(null);
            _bus.SetOverlayEnabled("rom", false);
            Expect(0x11);
        }

        /// <summary>
        /// Fewer address lines fold the addresses onto each other.
        /// </summary>
        [Test]
        public void TheAddressLines_Changed()
        {
            _bus.InstallFastMemory(At, At + Size - 1, Filled(0x11), false, "ram");
            Assert.That(_bus.ReadMemory32(0x10000 + At), Is.EqualTo(0xFFFFFFFF));
            _bus.SetAddressBusMask(16);
            Assert.That(_bus.ReadMemory32(0x10000 + At), Is.EqualTo(0x11111111));
            _bus.SetAddressBusMask(32);
            Assert.That(_bus.ReadMemory32(0x10000 + At), Is.EqualTo(0xFFFFFFFF));
            Expect(0x11);
        }

        /// <summary>
        /// The first and last address of the whole space, with nothing, with a device and with memory there.
        /// </summary>
        [Test]
        public void TheEndsOfTheAddressSpace()
        {
            _bus.SetAddressBusMask(32);
            for (int i = 0; i < 2; i++)
            {
                Assert.That(_bus.ReadMemory(0xFFFFFFFF), Is.EqualTo(0xFF));
                Assert.That(_bus.ReadMemory(0), Is.EqualTo(0xFF));
            }
            Cell last = new Cell("last", 0xFFFFF000, 0x1000, 0xA1);
            _bus.AttachMemoryDevice(last);
            Assert.That(_bus.ReadMemory16(0xFFFFFFFE), Is.EqualTo(0xA1A1));
            _bus.InstallFastMemory(0xFFFFF000, 0xFFFFFFFF, new byte[0x1000], false, "ram");
            _bus.WriteMemory32(0xFFFFFFFC, 0x12345678);
            Assert.That(_bus.ReadMemory32(0xFFFFFFFC), Is.EqualTo(0x12345678));
            Assert.That(_bus.ReadMemory16(0xFFFFFFFF), Is.EqualTo(0x78FF), "goes on at address 0");
        }

        // Every way to read the address gives the value, and so does a look.
        private void Expect(byte value)
        {
            uint four = value * 0x01010101u;
            Assert.That(_bus.ReadMemory(At), Is.EqualTo(value), "byte");
            Assert.That(_bus.ReadMemory16(At + 0x1002), Is.EqualTo((ushort)four), "word");
            Assert.That(_bus.ReadMemory32(At + Size - 4), Is.EqualTo(four), "long");
            Assert.That(_bus.PeekMemory(At), Is.EqualTo(value), "look");
        }

        private Cell Attach(string name, byte value)
        {
            Cell cell = new Cell(name, At, Size, value);
            _bus.AttachMemoryDevice(cell);
            return cell;
        }

        private static byte[] Filled(byte value)
        {
            byte[] bytes = new byte[Size];
            System.Array.Fill(bytes, value);
            return bytes;
        }

        // Reads the same value everywhere.
        private sealed class Cell : IMemoryDevice, IMovableDevice
        {

            public byte PeekByte(uint address) => ReadByte(address);
            private readonly byte _value;

            public Cell(string name, uint start, uint size, byte value)
            {
                Name = name;
                StartAddress = start;
                Size = size;
                _value = value;
            }

            public event AddressesChangedHandler? AddressesChanged;

            public string Name { get; }

            public string ChipType => "test";

            public bool IsEnabled { get; set; } = true;

            public uint StartAddress { get; private set; }

            public uint EndAddress => StartAddress + Size - 1;

            public uint Size { get; }

            public ushort MemoryType { get; set; }

            public int Written { get; set; }

            public void Reset()
            {
            }

            public void MoveTo(uint start)
            {
                StartAddress = start;
                AddressesChanged?.Invoke();
            }

            public bool IsMappedAddress(uint address) => address - StartAddress < Size;

            public byte ReadByte(uint address) => _value;

            public void WriteByte(uint address, byte value) => Written++;
        }

        // Answers 99 until it switches an overlay on instead.
        private sealed class Banked : IMemoryIntercept
        {
            private readonly SystemBus _bus;

            public Banked(SystemBus bus)
            {
                _bus = bus;
            }

            public bool SwitchesRom { get; set; }

            public bool TryReadMemory(uint address, out byte value)
            {
                if (SwitchesRom) _bus.SetOverlayEnabled("rom", true);
                return TryPeekMemory(address, out value);
            }

            public bool TryPeekMemory(uint address, out byte value)
            {
                value = 0x99;
                return !SwitchesRom;
            }

            public bool TryWriteMemory(uint address, byte value) => false;
        }
    }
}
