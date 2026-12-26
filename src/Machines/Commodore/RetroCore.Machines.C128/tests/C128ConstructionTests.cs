//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Phase D1 scaffold verification: the C128 machine constructs (parameterless,
    /// as the catalogue does), exposes both display heads, registers its chips with
    /// the device scheduler and reports its ROM slots — without requiring the
    /// (Commodore-copyright) ROM images to be installed.
    /// </summary>
    [TestFixture]
    public class C128ConstructionTests
    {
        /// <summary>
        /// The parameterless constructor succeeds even when no ROMs are present (it
        /// falls back to inert placeholders), so the catalogue can instantiate the
        /// machine via reflection.
        /// </summary>
        [Test]
        public void Parameterless_Ctor_Constructs()
        {
            C128Machine c128 = new C128Machine();
            Assert.That(c128, Is.Not.Null);
        }

        /// <summary>
        /// The machine implements <see cref="IGraphicsMachine"/> (VIC-IIe primary) and
        /// <see cref="IMultiDisplayMachine"/> (VIC-IIe + VDC), exposing both heads with
        /// the primary first and the secondary second.
        /// </summary>
        [Test]
        public void Exposes_Both_Displays()
        {
            C128Machine c128 = new C128Machine();

            Assert.That(c128, Is.InstanceOf<IGraphicsMachine>());
            Assert.That(c128, Is.InstanceOf<IMultiDisplayMachine>());

            IDisplayChip primary = ((IGraphicsMachine)c128).Display;
            Assert.That(primary, Is.Not.Null, "VIC-IIe primary display should be exposed");

            IReadOnlyList<IDisplayChip> displays = ((IMultiDisplayMachine)c128).Displays;
            Assert.That(displays, Is.Not.Null);
            Assert.That(displays.Count, Is.EqualTo(2), "C128 drives two display heads (VIC-IIe + VDC)");

            // The first entry is the same chip IGraphicsMachine.Display returns.
            Assert.That(displays[0], Is.SameAs(primary), "first display is the primary VIC-IIe");

            // Each head declares its type so the host can place windows.
            Assert.That(displays[0].Capabilities.Type, Is.EqualTo(DisplayType.Primary));
            Assert.That(displays[1].Capabilities.Type, Is.EqualTo(DisplayType.Secondary));
        }

        /// <summary>
        /// The machine implements <see cref="IInputMachine"/> /
        /// <see cref="IMatrixKeyboardMachine"/> (keyboard) and <see cref="IAudioMachine"/>
        /// (SID) so the host can wire keyboard + sound.
        /// </summary>
        [Test]
        public void Exposes_Keyboard_And_Audio_Interfaces()
        {
            C128Machine c128 = new C128Machine();

            Assert.That(c128, Is.InstanceOf<IInputMachine>());
            Assert.That(c128, Is.InstanceOf<IMatrixKeyboardMachine>());
            Assert.That(c128, Is.InstanceOf<IAudioMachine>());

            ISoundMixer mixer = ((IAudioMachine)c128).Mixer;
            Assert.That(mixer, Is.Not.Null, "SID sound mixer should be exposed");
        }

        /// <summary>
        /// The chips are driven by the device scheduler (no hand-ticking from the CPU
        /// loop): the scheduler is enabled with the C128's CPU clock so the host can
        /// scale its per-frame instruction budget.
        /// </summary>
        [Test]
        public void DeviceScheduler_Enabled_With_CpuClock()
        {
            C128Machine c128 = new C128Machine();

            Assert.That(c128.DeviceScheduler, Is.Not.Null, "device scheduler should be enabled");
            Assert.That(c128.DeviceScheduler!.CpuClockSpeed, Is.GreaterThan(0.0),
                "scheduler CPU clock drives the host instructions-per-frame budget");
        }

        /// <summary>
        /// The MMU is wired and its always-visible load-config window ($FF00-$FF04)
        /// is reachable through the bus regardless of the KERNAL overlay (the split
        /// overlay leaves those five bytes to the MMU device).
        /// </summary>
        [Test]
        public void Mmu_LoadConfig_Window_Is_Reachable()
        {
            C128Machine c128 = new C128Machine();

            Assert.That(c128.Mmu, Is.Not.Null, "MMU should be exposed");

            // Write the configuration register through $FF00 and read it straight back —
            // this only works if the device (not the KERNAL overlay / RAM) owns $FF00.
            c128.Poke(0xFF00, 0x3F);
            Assert.That(c128.Mmu.ConfigurationRegister() & 0x7F, Is.EqualTo(0x3F),
                "a store to $FF00 should reach the MMU configuration register");
        }

        /// <summary>
        /// A mid-execution banking change written through the MMU $FF00 configuration
        /// register must be reflected on the VERY NEXT memory read. This locks in the
        /// page-dispatch-table invalidation: the cached per-page table is rebuilt as
        /// soon as the banking-affecting write routes through the mapper, so a program
        /// that toggles ROM/RAM at $C000-$FFFF and immediately reads it sees the change.
        /// </summary>
        /// <remarks>
        /// The KERNAL region ($C000-$FFFF) is ROM when configuration-register bits 4-5
        /// are 00 and transparent RAM otherwise. Even on inert placeholder ROMs (all
        /// zero) the two banks are distinguishable: a write while ROM is banked in falls
        /// through to the RAM underneath, so flipping to RAM exposes that byte.
        /// </remarks>
        [Test]
        public void MidStream_BankSwitch_Via_FF00_Seen_On_Next_Read()
        {
            C128Machine c128 = new C128Machine();
            // Cold reset leaves configuration = 0 → KERNAL ROM banked in at $C000-$FFFF.
            c128.Reset();

            // Capture whatever the ROM body reads here — 0 on inert placeholders, a real byte when the
            // genuine KERNAL is present in the media home. The test is ROM-CONTENT-agnostic: it only
            // checks that ROM HIDES the RAM underneath and that a bank switch exposes it.
            byte romByte = c128.Peek(0xC100);
            byte ramProbe = (byte)(romByte ^ 0xFF);   // a value guaranteed distinct from the ROM body

            // With ROM banked in, this write falls through the read-only ROM to the
            // base DRAM underneath (silicon behaviour).
            c128.Poke(0xC100, ramProbe);

            // Reading still returns the ROM body — the RAM write is hidden.
            Assert.That(c128.Peek(0xC100), Is.EqualTo(romByte),
                "KERNAL ROM is banked in at reset → reads see the ROM body, not the RAM underneath");

            // Mid-stream banking change: set configuration bits 4-5 (KERNAL → RAM) by
            // storing to the always-visible $FF00 load-config register. This routes
            // through the paged mapper, fires the MMU change event AND self-invalidates
            // the dispatch table, so the very next read must see RAM.
            c128.Poke(0xFF00, 0x30);

            Assert.That(c128.Peek(0xC100), Is.EqualTo(ramProbe),
                "the $FF00 bank switch must be reflected on the next read (RAM now visible at $C100)");

            // Flip back to ROM and confirm the table re-invalidates the other way too.
            c128.Poke(0xFF00, 0x00);
            Assert.That(c128.Peek(0xC100), Is.EqualTo(romByte),
                "switching KERNAL back to ROM is also seen immediately");
        }

        /// <summary>
        /// The ROM report lists the four required slots so the host can warn when the
        /// machine is running on inert placeholders.
        /// </summary>
        [Test]
        public void Reports_Rom_Slots()
        {
            C128Machine c128 = new C128Machine();

            IReadOnlyList<RomSlotResult> report = c128.RomReport;
            Assert.That(report, Is.Not.Null);
            Assert.That(report.Count, Is.EqualTo(4), "basic-lo / basic-hi / kernal / chargen");
        }
    }
}
