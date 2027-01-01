//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Dragon.Cartridge;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The nx32 cartridge against what its designer Tormod Volden wrote (README of the FUZIX port "dragon-nx32"; "32K
    /// memory expansion cartridge", World of Dragon forum, 10 January 2015) and the MC6883 data sheet.
    /// </summary>
    [TestFixture]
    [Category("Dragon")]
    [Category("NX32")]
    public sealed class Nx32BankTests
    {
        private const uint MapOff = 0xFFBE;
        private const uint MapOn = 0xFFBF;
        private const uint TyClear = 0xFFDE;
        private const uint TySet = 0xFFDF;
        private const uint WindowStart = 0x8000;
        private const uint WindowEnd = 0xFEFF;

        private static byte Pattern(int bank, uint address) => (byte)((address * 7) + (address >> 8) + (uint)(bank * 29) + 1);

        /// <summary>
        /// Each bank at each address of the window: "It will map the active bank at 0x8000-0xFEFF. Writing the bank
        /// number to FFBF selects the bank and activates the cartridge" (README).
        /// </summary>
        [Test]
        public void EveryBank_AtEveryAddress()
        {
            Nx32Expansion nx = new Nx32Expansion();
            int wrong = 0;
            for (int bank = 0; bank < Nx32Expansion.BankCount; bank++)
            {
                Assert.That(nx.TryWriteMemory(MapOn, (byte)bank), Is.True);
                Assert.That(nx.SelectedBank, Is.EqualTo(bank));
                for (uint address = WindowStart; address <= WindowEnd; address++)
                {
                    if (!nx.TryWriteMemory(address, Pattern(bank, address))) wrong++;
                }
            }

            for (int bank = Nx32Expansion.BankCount - 1; bank >= 0; bank--)
            {
                nx.TryWriteMemory(MapOn, (byte)bank);
                for (uint address = WindowStart; address <= WindowEnd; address++)
                {
                    byte expected = Pattern(bank, address);
                    if (!nx.TryReadMemory(address, out byte value) || value != expected) wrong++;
                    if (nx.Memory[(bank * Nx32Expansion.BankSize) + (int)(address - WindowStart)] != expected) wrong++;
                }
            }

            Assert.That(wrong, Is.Zero);
        }

        /// <summary>
        /// Outside the window and its two addresses the cartridge takes and gives nothing, for each address there is.
        /// </summary>
        /// <param name="mapped">
        /// True with the window there.
        /// </param>
        [Test]
        public void EveryOtherAddress_IsLeftAlone([Values] bool mapped)
        {
            Nx32Expansion nx = new Nx32Expansion();
            for (uint address = 0; address <= 0xFFFF; address++)
            {
                if (address == WindowStart && mapped) address = WindowEnd + 1;
                if (address is MapOff or MapOn) continue;

                nx.Reset();
                if (mapped) nx.TryWriteMemory(MapOn, 3);
                bool read = nx.TryReadMemory(address, out _);
                bool written = nx.TryWriteMemory(address, 0xFF);
                if (read || written) Assert.Fail($"${address:X4}: read {read}, written {written}");
            }
        }

        /// <summary>
        /// "Writing to FFBE deactivates the cartridge. It is only active if the SAM is in map type 0" (README). The TY
        /// bit is cleared by a write to the even address and set by the odd one, and "data on the data bus is
        /// irrelevant" (MC6883 data sheet, Writing To The SAM Control Register). All orders of four writes.
        /// </summary>
        [Test]
        public void TheWindow_NeedsTheMap_AndMapTypeZero()
        {
            uint[] places = { MapOff, MapOn, TyClear, TySet };
            for (int order = 0; order < 256; order++)
            {
                Nx32Expansion nx = new Nx32Expansion();
                bool mapped = false, allRam = false;
                for (int step = 0; step < 8; step += 2)
                {
                    uint place = places[(order >> step) & 3];
                    bool taken = nx.TryWriteMemory(place, (byte)order);
                    if (place is MapOff or MapOn) mapped = place == MapOn;
                    else allRam = place == TySet;

                    Assert.That(taken, Is.EqualTo(place is MapOff or MapOn), "the SAM needs the write of its own bit");
                    Assert.That(nx.WindowActive, Is.EqualTo(mapped && !allRam), $"order {order:X2}, step {step / 2}");
                    Assert.That(nx.TryReadMemory(WindowStart, out _), Is.EqualTo(mapped && !allRam));
                    Assert.That(nx.TryWriteMemory(WindowEnd, 1), Is.EqualTo(mapped && !allRam));
                }
            }
        }
    }
}
