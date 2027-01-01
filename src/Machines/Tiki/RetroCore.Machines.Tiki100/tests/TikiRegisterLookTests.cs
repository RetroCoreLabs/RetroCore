//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Tiki100.Peripherals;
using RetroCore.Machines.Tiki100.Video;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// The registers as the chip tools show them.
    /// </summary>
    [TestFixture]
    public class TikiRegisterLookTests
    {
        private static ulong Look(object chip, string name)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, name, out ChipRegisterDescriptor? register), Is.True, name);
            return ChipRegisterInspection.ReadRegister(chip, register!, 0, live: false);
        }

        /// <summary>
        /// The mode, the scroll and the 16 colours of the display show as they were written.
        /// </summary>
        [Test]
        public void Display_ShowsItsRegisters()
        {
            TikiDisplay display = new TikiDisplay(0, 0x8000, "display");
            display.WritePaletteRegister(0x1C);
            display.SetVideoMode(0xA5);
            display.WriteScrollRegister(0x40);
            Assert.That(Look(display, nameof(TikiDisplayRegister.Mode)), Is.EqualTo(0xA5));
            Assert.That(Look(display, nameof(TikiDisplayRegister.Palette)), Is.EqualTo(0x1C));
            Assert.That(Look(display, nameof(TikiDisplayRegister.Scroll)), Is.EqualTo(0x40));

            // The colour goes into the palette at the end of the line (technical manual page 1.33): 64 microseconds at 4 MHz.
            for (int i = 0; i < 256; i++) display.Tick();
            Assert.That(Look(display, nameof(TikiDisplayRegister.Color5)), Is.EqualTo(0x1C));
            Assert.That(Look(display, nameof(TikiDisplayRegister.Color6)), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// The system register hands each write on and shows the last one, though a program reads an empty bus.
        /// </summary>
        [Test]
        public void SystemRegister_ShowsWhatWasWritten()
        {
            int writes = 0;
            TikiSystemPort port = new TikiSystemPort((_, _) => writes++);
            port.WritePort(0x1D, 0x4C);
            Assert.That(writes, Is.EqualTo(1));
            Assert.That(Look(port, nameof(TikiSystemPortRegister.System)), Is.EqualTo(0x4C));
            Assert.That(port.ReadPort(0x1C), Is.EqualTo(0xFF));
        }
    }
}
