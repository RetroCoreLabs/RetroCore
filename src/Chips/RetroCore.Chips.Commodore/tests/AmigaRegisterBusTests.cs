//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// The register window: whole words, bytes on both halves, repeats every $200 bytes, and a
    /// debugger read that changes nothing.
    /// </summary>
    [TestFixture]
    public class AmigaRegisterBusTests
    {
        private sealed class Recorder : IAmigaRegisterTarget
        {
            public readonly List<string> Log = new List<string>();

            public void WriteRegister(int offset, ushort value) => Log.Add($"W{offset:X3}={value:X4}");

            public bool ReadRegister(int offset, bool peek, out ushort value)
            {
                Log.Add(peek ? $"P{offset:X3}" : $"R{offset:X3}");
                value = 0x1234;
                return offset == 0x010;
            }
        }

        [Test]
        public void AccessesReachTheChipsAsWords()
        {
            Recorder chip = new Recorder();
            AmigaRegisterBus bus = new AmigaRegisterBus(new IAmigaRegisterTarget[] { chip }, (0xDFF000, 0xDFFFFF), (0xC00000, 0xC001FF));

            bus.Write16(0xDFF180, 0x0F0F, true);
            bus.WriteByte(0xC00181, 0x7A);
            Assert.That(bus.Read16(0xDFF210, true), Is.EqualTo(0x1234));
            Assert.That(bus.ReadByte(0xDFF010), Is.EqualTo(0x12));
            Assert.That(bus.ReadByte(0xDFF011), Is.EqualTo(0x34));
            Assert.That(bus.PeekByte(0xDFF011), Is.EqualTo(0x34));
            Assert.That(bus.Read16(0xDFF100, true), Is.EqualTo(0xFFFF), "nobody answers");

            Assert.That(chip.Log, Is.EqualTo(new[] { "W180=0F0F", "W180=7A7A", "R010", "R010", "R010", "P010", "R100", "W100=1234" }));
            Assert.That(bus.IsMappedAddress(0xC001FF), Is.True);
            Assert.That(bus.IsMappedAddress(0xC00200), Is.False);
        }

        [Test]
        public void PeekOfTheCopperStrobe_DoesNotStartTheCopper()
        {
            ChipSet set = new ChipSet();
            set.Poke(0x1000, 0x0180, 0x0ABC, 0xFFFF, 0xFFFE);
            set.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            set.Set(AmigaRegister.DMACON, 0x8280);
            set.RunTo(100, 20);
            // The list has run at the start of the picture; clear its colour and see who writes it again.
            set.Set(AmigaRegister.COLOR00, 0);
            _ = set.Bus.PeekByte(ChipSet.Window + AmigaRegister.COPJMP1);
            set.Clock(20);
            Assert.That(set.Denise.ColorRegister(0), Is.Zero, "a look by the debugger");
            _ = set.Get(AmigaRegister.COPJMP1);
            set.Clock(20);
            Assert.That(set.Denise.ColorRegister(0), Is.EqualTo(0xABC), "a read by the processor");
        }

        // Not in the Commodore manuals.
        [Test]
        public void ReadOfAWriteOnlyRegister_WritesTheLastWordOnTheDataLines()
        {
            Recorder chip = new Recorder();
            AmigaRegisterBus bus = new AmigaRegisterBus(new IAmigaRegisterTarget[] { chip }, (0xDFF000, 0xDFFFFF));

            bus.DataLines.Word = 0x5678;
            Assert.That(bus.Read16(0xDFF180, true), Is.EqualTo(0xFFFF), "no chip had the slot before");
            Assert.That(bus.ReadByte(0xDFF180), Is.EqualTo(0xFF));
            bus.DataLines.ChipHadSlotBefore = true;
            Assert.That(bus.Read16(0xDFF180, true), Is.EqualTo(0x5678), "a chip had it");
            Assert.That(chip.Log, Is.EqualTo(new[] { "R180", "W180=5678", "R180", "W180=7878", "R180", "W180=5678" }));

            chip.Log.Clear();
            bus.DataLines.ChipHadSlotBefore = false;
            bus.ProcessorWord = Fetched;
            bus.Read16(0xDFF180, true);
            Assert.That(chip.Log, Is.EqualTo(new[] { "R180", "W180=4E75" }), "the processor fetched last");

            chip.Log.Clear();
            bus.PeekByte(0xDFF180);
            Assert.That(chip.Log, Is.EqualTo(new[] { "P180" }), "a look by the debugger");
        }

        private static bool Fetched(out ushort word)
        {
            word = 0x4E75;
            return true;
        }
    }
}
