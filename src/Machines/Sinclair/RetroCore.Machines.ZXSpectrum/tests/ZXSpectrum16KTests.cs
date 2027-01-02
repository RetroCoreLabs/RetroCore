//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Machines.ZXSpectrum.Rom;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The ZX Spectrum 16K: the 48K with memory at <c>$4000</c> to <c>$7FFF</c> only.
    /// </summary>
    [TestFixture]
    public sealed class ZXSpectrum16KTests
    {
        /// <summary>
        /// The machine of the list is a 16K with the clock of the 48K and no sound chip.
        /// </summary>
        [Test]
        public void TheMachineOfTheList_IsA16K()
        {
            ZXSpectrum16KMachine m = new ZXSpectrum16KMachine();

            Assert.That(m.Config.Variant, Is.EqualTo(ZXSpectrumVariant.Spectrum16K));
            Assert.That(m.Config.RamSizeKB, Is.EqualTo(16));
            Assert.That(m.Config.HasAy, Is.False);
            Assert.That(m.Config.HasBankPaging, Is.False);
            Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(3_500_000));
            Assert.That(m.Mixer.ChipCount, Is.EqualTo(1), "the beeper only");
            Assert.That(new ZXSpectrumMachine("16k").Config.Variant, Is.EqualTo(ZXSpectrumVariant.Spectrum16K));
        }

        /// <summary>
        /// Memory is at <c>$4000</c> to <c>$7FFF</c> ("For 16k Spectrums, only page 5 (0x4000 - 0x7fff) is saved", the
        /// zx-state File Format 1.5, ZXSTRAMPAGE). Above it a write is lost. The read there gives <c>$FF</c>: that is
        /// this program's choice, no document at hand gives the value of a real 16K.
        /// </summary>
        [Test]
        public void MemoryEndsAt7FFF()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("16k");

            m.Bus.WriteMemory(0x4000, 0x12);
            m.Bus.WriteMemory(0x7FFF, 0x34);
            Assert.That(m.Bus.ReadMemory(0x4000), Is.EqualTo(0x12));
            Assert.That(m.Bus.ReadMemory(0x7FFF), Is.EqualTo(0x34));

            uint[] above = { 0x8000, 0x9ABC, 0xBFFF, 0xC000, 0xFFFF };
            for (int i = 0; i < above.Length; i++)
            {
                m.Bus.WriteMemory(above[i], 0x56);
                Assert.That(m.Bus.ReadMemory(above[i]), Is.EqualTo(0xFF), "$" + above[i].ToString("X4"));
            }
            Assert.That(m.Bus.ReadMemory(0x4000), Is.EqualTo(0x12), "a write above the memory does not land below");
        }

        /// <summary>
        /// One scheduler tick is one T-state of the processor, and the ULA asks for an interrupt every 69888 T-states:
        /// 224 T-states a line, 312 lines (comp.sys.sinclair FAQ, "16K / 48K ZX Spectrum Reference": "(64+192+56)*224=69888
        /// T states").
        /// </summary>
        [Test]
        public void TheChipsRunFromTheScheduler_AndAFrameIs69888TStates()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("16k");
            m.Bus.WriteMemory(0x6000, 0x18);   // JR to itself
            m.Bus.WriteMemory(0x6001, 0xFE);
            m.Z80.Registers.PC = 0x6000;

            List<long> interrupts = new List<long>();
            m.Ula.OnInterruptRaised += () => interrupts.Add(m.DeviceScheduler!.CurrentTick);
            long cycles0 = m.Cpu.TotalCycles;
            long ticks0 = m.DeviceScheduler!.CurrentTick;
            while (m.Cpu.TotalCycles - cycles0 < 3_500_000) m.Run(1000);

            Assert.That(m.DeviceScheduler.CurrentTick - ticks0, Is.EqualTo(m.Cpu.TotalCycles - cycles0), "ticks and T-states");
            Assert.That(interrupts, Has.Count.EqualTo(50).Or.Count.EqualTo(51), "3500000 / 69888 is 50.08 frames a second");
            for (int i = 1; i < interrupts.Count; i++)
            {
                Assert.That(interrupts[i] - interrupts[i - 1], Is.EqualTo(224 * 312), "frame " + i);
            }
        }

        /// <summary>
        /// The ROM's memory test at the start finds 16 KB: the system variable P-RAMT (23732), the last byte of
        /// memory, is 32767, and RAMTOP (23730) is 32599, 168 below it for the user-defined graphics. On the 48K the
        /// same ROM gives 65535 and 65367.
        /// </summary>
        /// <remarks>
        /// The four values were measured with the 48K ROM in this machine on 2 January 2027; they are not taken
        /// from a book.
        /// </remarks>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="lastByte">
        /// P-RAMT after the start.
        /// </param>
        /// <param name="ramTop">
        /// RAMTOP after the start.
        /// </param>
        [TestCase("16k", 32767, 32599)]
        [TestCase("48k", 65535, 65367)]
        [Timeout(120_000)]
        public void WithTheRom_TheMemoryTestFindsTheSize(string model, int lastByte, int ramTop)
        {
            if (!ZXSpectrumRoms.Has48kRom) Assert.Ignore("48.rom not present in ROOT/Machines/ZXSpectrum/ROMs.");

            ZXSpectrumMachine m = new ZXSpectrumMachine(model);
            m.Reset();
            for (int i = 0; i < 40; i++) m.Run(250_000);   // to the copyright line

            Assert.That(string.Join("\n", m.ReadScreenText()), Does.Contain("1982 Sinclair Research Ltd"));
            Assert.That(Word(m, 23732), Is.EqualTo(lastByte), "P-RAMT");
            Assert.That(Word(m, 23730), Is.EqualTo(ramTop), "RAMTOP");
        }

        private static int Word(ZXSpectrumMachine m, uint address)
        {
            return m.Bus.ReadMemory(address) | (m.Bus.ReadMemory(address + 1) << 8);
        }
    }
}
