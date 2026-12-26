//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using RetroCore.Machines.C64;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Verifies the C64 machine is discoverable + attachable through the host
    /// catalogue path: a parameterless construction (what
    /// <c>Activator.CreateInstance</c> uses) and the <see cref="IGraphicsMachine"/>
    /// surface the SDL host renders.
    /// </summary>
    [TestFixture]
    public class C64WiringTests
    {
        /// <summary>
        /// The parameterless constructor succeeds even when no ROMs are present on
        /// the host (it falls back to inert placeholders), so the catalogue can
        /// instantiate the machine via reflection.
        /// </summary>
        [Test]
        public void Parameterless_Ctor_Constructs()
        {
            C64Machine c64 = new C64Machine();
            Assert.That(c64, Is.Not.Null);
        }

        /// <summary>
        /// The machine implements <see cref="IGraphicsMachine"/> and exposes the
        /// VIC-II as its primary display so the host shows the framebuffer.
        /// </summary>
        [Test]
        public void Exposes_Display_As_GraphicsMachine()
        {
            C64Machine c64 = new C64Machine();

            Assert.That(c64, Is.InstanceOf<IGraphicsMachine>());

            IDisplayChip display = ((IGraphicsMachine)c64).Display;
            Assert.That(display, Is.Not.Null, "VIC-II display chip should be exposed");
        }

        /// <summary>
        /// The machine implements <see cref="IInputMachine"/> /
        /// <see cref="IMatrixKeyboardMachine"/> (keyboard) and
        /// <see cref="IAudioMachine"/> (SID) so the host wires keyboard + sound.
        /// </summary>
        [Test]
        public void Exposes_Keyboard_And_Audio_Interfaces()
        {
            C64Machine c64 = new C64Machine();

            Assert.That(c64, Is.InstanceOf<IInputMachine>());
            Assert.That(c64, Is.InstanceOf<IMatrixKeyboardMachine>());
            Assert.That(c64, Is.InstanceOf<IVirtualKeyboardMachine>());
            Assert.That(c64, Is.InstanceOf<IAudioMachine>());

            ISoundMixer mixer = ((IAudioMachine)c64).Mixer;
            Assert.That(mixer, Is.Not.Null, "SID sound mixer should be exposed");
        }

        /// <summary>
        /// The chips are driven by the device scheduler (no hand-ticking from the
        /// CPU loop): the scheduler is enabled with the C64's CPU clock so the host
        /// can scale its per-frame instruction budget.
        /// </summary>
        [Test]
        public void DeviceScheduler_Enabled_With_CpuClock()
        {
            C64Machine c64 = new C64Machine();

            Assert.That(c64.DeviceScheduler, Is.Not.Null, "device scheduler should be enabled");
            Assert.That(c64.DeviceScheduler!.CpuClockSpeed, Is.GreaterThan(0.0),
                "scheduler CPU clock drives the host instructions-per-frame budget");
        }

        /// <summary>
        /// End-to-end catalogue path: when the genuine ROMs are present in the
        /// machine-home folder, the parameterless constructor auto-loads them and
        /// the KERNAL boots to the BASIC banner — proving the host's
        /// <c>machine.start c64</c> path renders rather than showing a black screen.
        /// </summary>
        [Test]
        public void Parameterless_Ctor_AutoLoadsRoms_AndBoots()
        {
            // If the home-folder ROMs aren't installed on this host the test FAILS here, with
            // the ROM helper's text naming the slot, the files wanted and the folder searched.
            TestRoms.Require(typeof(C64Machine));
            C64Machine c64 = new C64Machine();

            // Placeholder (no-ROM) machines leave the KERNAL reset vector at $0000;
            // a real KERNAL points it at the cold-start entry ($FCE2).
            ushort resetVector = (ushort)(c64.Peek(0xFFFC) | (c64.Peek(0xFFFD) << 8));
            Assert.That(resetVector, Is.Not.EqualTo(0x0000),
                "the parameterless ctor should have loaded the installed KERNAL, not a placeholder");

            // Screen codes for "COMMODORE" — proves the KERNAL printed the banner.
            byte[] commodore = { 3, 15, 13, 13, 15, 4, 15, 18, 5 };
            bool banner = false;
            for (int batch = 0; batch < 50 && !banner; batch++)
            {
                c64.Run(100_000);
                for (int baseAddr = 0x0400; baseAddr <= 0x0400 + 1000 - commodore.Length && !banner; baseAddr++)
                {
                    bool match = true;
                    for (int j = 0; j < commodore.Length; j++)
                    {
                        if (c64.Peek((uint)(baseAddr + j)) != commodore[j]) { match = false; break; }
                    }
                    banner = match;
                }
            }

            Assert.That(banner, Is.True,
                "parameterless ctor should auto-load the ROMs and boot to the BASIC banner");
        }
    }
}
