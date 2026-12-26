//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.MC68K;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Per-space unmapped-access policy tests for the Sun-3 machine.
    /// Verifies the verbatim port of legacy
    /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c> lines
    /// 2292-2310 (read) and 2426-2440 (write):
    /// OBMEM unmapped -> latch <c>BUSERR_TIMEOUT (0x20)</c> + throw;
    /// VME_D16 / VME_D32 unmapped -> latch <c>BUSERR_VMEBUSERR (0x10)</c>
    /// + throw; ControlSpace unmapped -> silent <c>0xFF</c>.
    /// OBIO follows the Sun-3 Architecture Manual Rev 2.0, section 4.10: an
    /// access to a device slot (A&lt;20..17&gt;) with no device installed is a
    /// TIMEOUT bus error; the unused part of a slot that has a device still
    /// reads <c>0xFF</c>.
    /// </summary>
    [TestFixture]
    public class Sun3MachineUnmappedAccessTests
    {
        /// <summary>Legacy <c>BUSERR_TIMEOUT</c> bit (MachineSun3Memory.cs line 504).</summary>
        private const byte BUSERR_TIMEOUT = 0x20;

        /// <summary>Legacy <c>BUSERR_VMEBUSERR</c> bit (MachineSun3Memory.cs line 505).</summary>
        private const byte BUSERR_VMEBUSERR = 0x10;

        [Test]
        public void UnmappedObmemRead_LatchesTimeoutAndThrowsBusError()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            // Pick an OBMEM physical address well beyond the variant's
            // installed RAM and outside the PROM window so neither the
            // fast-path nor the framebuffer claim it.
            uint highObmem = 0x7000_0000u;

            BusErrorException? ex = Assert.Throws<BusErrorException>(() =>
                ((RetroCore.SystemBus.SystemBus)machine.Bus).ReadPhysical(highObmem, Sun3Machine.SpaceObmem));

            Assert.That(ex!.Address, Is.EqualTo(highObmem));
            Assert.That(ex.IsRead, Is.True);

            // Latched cause byte is visible via the BUSERR chip's
            // non-clearing Register property (the auto-clear-on-read path
            // would zero it before we could inspect it).
            Assert.That(machine.BusError.Register, Is.EqualTo(BUSERR_TIMEOUT),
                "Legacy MachineSun3Memory line 2297 latches BUSERR_TIMEOUT (0x20) on unmapped OBMEM read.");
        }

        [Test]
        public void UnmappedObmemWrite_LatchesTimeoutAndThrowsBusError()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            uint highObmem = 0x7000_0000u;

            BusErrorException? ex = Assert.Throws<BusErrorException>(() =>
                ((RetroCore.SystemBus.SystemBus)machine.Bus).WritePhysical(highObmem, Sun3Machine.SpaceObmem, value: 0x42));

            Assert.That(ex!.Address, Is.EqualTo(highObmem));
            Assert.That(ex.IsRead, Is.False);
            Assert.That(machine.BusError.Register, Is.EqualTo(BUSERR_TIMEOUT),
                "Legacy MachineSun3Memory line 2430 latches BUSERR_TIMEOUT (0x20) on unmapped OBMEM write.");
        }

        [Test]
        public void UnmappedVmeD16Read_LatchesVmeBusErrAndThrows()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            BusErrorException? ex = Assert.Throws<BusErrorException>(() =>
                ((RetroCore.SystemBus.SystemBus)machine.Bus).ReadPhysical(0x1000u, Sun3Machine.SpaceVmeD16));

            Assert.That(ex!.IsRead, Is.True);
            Assert.That(machine.BusError.Register, Is.EqualTo(BUSERR_VMEBUSERR),
                "Legacy MachineSun3Memory line 2306 latches BUSERR_VMEBUSERR (0x10) on unmapped VME_D16 read.");
        }

        [Test]
        public void UnmappedVmeD32Write_LatchesVmeBusErrAndThrows()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            BusErrorException? ex = Assert.Throws<BusErrorException>(() =>
                ((RetroCore.SystemBus.SystemBus)machine.Bus).WritePhysical(0x2000u, Sun3Machine.SpaceVmeD32, value: 0xAA));

            Assert.That(ex!.IsRead, Is.False);
            Assert.That(machine.BusError.Register, Is.EqualTo(BUSERR_VMEBUSERR),
                "Legacy MachineSun3Memory line 2438 latches BUSERR_VMEBUSERR (0x10) on unmapped VME_D32 write.");
        }

        /// <summary>
        /// OBIO 0x0E0000 is the 3/110 colour map slot. A Sun-3/60 has nothing
        /// there, so SunOS cgfourprobe's peek must bus-error; that is how it
        /// tells a P4 CG4 (Type B) from a 3/110 CG4 (Type A).
        /// </summary>
        [Test]
        public void ObioEmptySlot_ColourMapSlotRead_LatchesTimeoutAndThrows()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            BusErrorException? ex = Assert.Throws<BusErrorException>(() =>
                ((RetroCore.SystemBus.SystemBus)machine.Bus).ReadPhysical(0x000E_0000u, Sun3Machine.SpaceObio));

            Assert.That(ex!.Address, Is.EqualTo(0x000E_0000u));
            Assert.That(ex.IsRead, Is.True);
            Assert.That(machine.BusError.Register, Is.EqualTo(BUSERR_TIMEOUT),
                "Sun-3 Architecture Manual 4.10: optional device not installed -> TIMEOUT bus error.");
        }

        /// <summary>
        /// OBIO 0x0C0000 is the Intel Ethernet slot; the 3/60 has the AMD
        /// LANCE at 0x120000 instead, so a write there bus-errors.
        /// </summary>
        [Test]
        public void ObioEmptySlot_IntelEthernetSlotWrite_LatchesTimeoutAndThrows()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            BusErrorException? ex = Assert.Throws<BusErrorException>(() =>
                ((RetroCore.SystemBus.SystemBus)machine.Bus).WritePhysical(0x000C_0000u, Sun3Machine.SpaceObio, value: 0x55));

            Assert.That(ex!.IsRead, Is.False);
            Assert.That(machine.BusError.Register, Is.EqualTo(BUSERR_TIMEOUT));
        }

        /// <summary>
        /// Only A&lt;20..17&gt; pick the slot, so 0x2E0000 is the colour map
        /// slot again and bus-errors too.
        /// </summary>
        [Test]
        public void ObioEmptySlot_HigherAddressBitsAreNotDecoded()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            Assert.Throws<BusErrorException>(() =>
                ((RetroCore.SystemBus.SystemBus)machine.Bus).ReadPhysical(0x002E_0000u, Sun3Machine.SpaceObio));
        }

        /// <summary>
        /// The unused part of a slot that holds a device (here the EEPROM
        /// slot, 0x040000, past the 2 KB part) reads 0xFF without a bus error.
        /// </summary>
        [Test]
        public void ObioOccupiedSlot_UnusedOffset_ReturnsDefaultByteNoBusError()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            byte value = ((RetroCore.SystemBus.SystemBus)machine.Bus).ReadPhysical(0x0004_1000u, Sun3Machine.SpaceObio);
            Assert.DoesNotThrow(() =>
                ((RetroCore.SystemBus.SystemBus)machine.Bus).WritePhysical(0x0004_1000u, Sun3Machine.SpaceObio, value: 0x55));

            Assert.That(value, Is.EqualTo((byte)0xFF));
            Assert.That(machine.BusError.Register, Is.EqualTo((byte)0x00));
        }

        [Test]
        public void UnmappedControlSpaceRead_ReturnsDefaultByteNoBusError()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            // Control-space register types not covered by installed
            // chip wrappers (IDPROM=0, PGMAP=4, SEGMAP=2, CONTEXT=3,
            // ENABLE=5, BUSERR=6, DIAG_LED=7, UDVMA=5/X). Pick an
            // unused upper-nibble window.
            byte value = ((RetroCore.SystemBus.SystemBus)machine.Bus).ReadPhysical(0xC000_0000u, Sun3Machine.SpaceControl);

            Assert.That(value, Is.EqualTo((byte)0xFF),
                "Unmapped FC=3 control-space register type returns 0xFF (silent default), no BUSERR.");
            Assert.That(machine.BusError.Register, Is.EqualTo((byte)0x00));
        }
    }
}
