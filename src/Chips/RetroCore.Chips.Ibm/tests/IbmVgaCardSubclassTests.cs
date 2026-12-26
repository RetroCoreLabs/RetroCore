//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Ibm.Video.Vga;
using NUnit.Framework;

namespace RetroCore.Chips.Ibm.Tests
{
    /// <summary>
    /// The hooks a chip built on the VGA class (a super-VGA) uses: its own ports first, bank
    /// translation of CPU addresses, and more display memory, while the IBM VGA itself is
    /// unchanged.
    /// </summary>
    [TestFixture]
    public class IbmVgaCardSubclassTests
    {
        private const uint SeqIndex = 0x3C4;
        private const uint SeqData = 0x3C5;
        private const uint GfxIndex = 0x3CE;
        private const uint GfxData = 0x3CF;

        [Test]
        public void Subclass_sees_a_sequencer_index_the_vga_does_not_have_while_the_vga_ignores_it()
        {
            HookedVga hooked = new HookedVga();
            hooked.WritePort(SeqIndex, 0x06);
            hooked.WritePort(SeqData, 0x12);
            Assert.That(hooked.LastExtensionIndex, Is.EqualTo(0x06), "the subclass saw the write to SR6");
            Assert.That(hooked.LastExtensionValue, Is.EqualTo(0x12));
            Assert.That(hooked.ReadPort(SeqData), Is.EqualTo(0x5A), "the subclass answers the read of SR6");

            IbmVgaCard plain = new IbmVgaCard();
            plain.WritePort(SeqIndex, 0x06);
            plain.WritePort(SeqData, 0x12);
            Assert.That(plain.ReadPort(SeqData), Is.EqualTo(0xFF), "the IBM VGA has no SR6: nothing drives the bus");
        }

        [Test]
        public void A_vga_register_written_through_the_subclass_still_reaches_the_vga()
        {
            HookedVga hooked = new HookedVga();
            hooked.WritePort(SeqIndex, 0x02);
            hooked.WritePort(SeqData, 0x05);
            Assert.That(hooked.ReadPort(SeqData), Is.EqualTo(0x05), "SR2 is the VGA's own register");
            Assert.That(hooked.LastExtensionIndex, Is.EqualTo(-1), "the subclass did not take it");
        }

        [Test]
        public void Bank_translation_moves_a_cpu_write_to_another_part_of_display_memory()
        {
            HookedVga hooked = new HookedVga();
            // 256-colour chain-4, A0000h window of 64 KB.
            hooked.WritePort(SeqIndex, 0x02);
            hooked.WritePort(SeqData, 0x0F);
            hooked.WritePort(SeqIndex, 0x04);
            hooked.WritePort(SeqData, 0x0E);
            hooked.WritePort(GfxIndex, 0x05);
            hooked.WritePort(GfxData, 0x40);
            hooked.WritePort(GfxIndex, 0x06);
            hooked.WritePort(GfxData, 0x05);
            hooked.WritePort(GfxIndex, 0x08);
            hooked.WritePort(GfxData, 0xFF);
            hooked.Bank = 0x40000;
            hooked.WriteByte(0xA0010, 0x77);
            Assert.That(hooked.ReadMemory(0x40010), Is.EqualTo(0x77), "the write landed 256 KB up, in memory the IBM VGA does not have");
            Assert.That(hooked.ReadMemory(0x00010), Is.EqualTo(0x00), "nothing was written at the window's own offset");
            Assert.That(hooked.ReadByte(0xA0010), Is.EqualTo(0x77), "a read goes through the same bank");
        }

        [Test]
        public void The_ibm_vga_has_256_kb_and_wraps_at_it()
        {
            IbmVgaCard plain = new IbmVgaCard();
            Assert.That(plain.DisplayMemoryBytes, Is.EqualTo(256 * 1024));
            Assert.That(new HookedVga().DisplayMemoryBytes, Is.EqualTo(1024 * 1024));
        }

        // A chip on the VGA class with 1 MB, which owns SR6 and moves the CPU window by Bank.
        private sealed class HookedVga : IbmVgaCard
        {
            private byte _index;

            public HookedVga()
                : base("hooked", false, 1024 * 1024)
            {
                SetDisplayAddressWrap(1024 * 1024 / 4);
            }

            public int LastExtensionIndex { get; private set; } = -1;

            public byte LastExtensionValue { get; private set; }

            public uint Bank { get; set; }

            public byte ReadMemory(uint address) => ReadDisplayMemory(address);

            protected override bool TryWriteExtensionPort(uint port, byte value)
            {
                if (port == SeqIndex)
                {
                    _index = value;
                    return false;
                }
                if (port == SeqData && _index == 0x06)
                {
                    LastExtensionIndex = _index;
                    LastExtensionValue = value;
                    return true;
                }
                return false;
            }

            protected override bool TryReadExtensionPort(uint port, bool peek, out byte value)
            {
                value = 0x5A;
                return port == SeqData && _index == 0x06;
            }

            protected override uint ToDisplayAddress(uint windowOffset) => windowOffset + Bank;
        }
    }
}
