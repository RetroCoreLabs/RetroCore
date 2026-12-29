//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun3.Mmu;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Verifies the OBIO peripheral wiring in <see cref="Sun3Machine"/>:
    /// SCC x 2, Intersil 7170 RTC, EEPROM, Memory Error register, Interrupt
    /// register, SunLance Ethernet, Sun3SIBoard SCSI, and the SunBwTwo
    /// framebuffer (OBMEM). All chips are reachable via the space-aware
    /// physical bus surface.
    /// </summary>
    [TestFixture]
    public class Sun3MachineObioWiringTests
    {
        [Test]
        public void Construct_ExposesAllObioChips()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(m.SccKeyboard, Is.Not.Null);
            Assert.That(m.SccConsole, Is.Not.Null);
            Assert.That(m.Rtc, Is.Not.Null);
            Assert.That(m.MemoryError, Is.Not.Null);
            Assert.That(m.InterruptRegister, Is.Not.Null);
            Assert.That(m.Lance, Is.Not.Null);
            Assert.That(m.Scsi, Is.Not.Null);
            Assert.That(m.Screens.BuiltIn, Is.Not.Null);
            Assert.That(m.DiagLed, Is.Not.Null);
        }

        [Test]
        public void Obio_InterruptRegister_RoundtripsByte()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            // OBIO physical address 0x0A0000.
            m.M68K.State.PhysicalBus!.WritePhysical(0x0000_0000_000A_0000u & 0xFFFF_FFFF, Sun3Machine.SpaceObio, 0x81);
            byte v = m.M68K.State.PhysicalBus!.ReadPhysical(0x000A_0000, Sun3Machine.SpaceObio);
            Assert.That(v, Is.EqualTo((byte)0x81));
            Assert.That(m.InterruptRegister.Register, Is.EqualTo((byte)0x81));
        }

        [Test]
        public void Obio_MemoryErrorRegister_CsrRoundtrips_FaultVAddrReadsZero()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            // Writing bit 7 = ack -- the device clears bit 7 on write per
            // legacy MachineSun3Memory.cs:2375. So write 0x60 (enable + parity)
            // and confirm it sticks.
            m.M68K.State.PhysicalBus!.WritePhysical(0x0008_0000, Sun3Machine.SpaceObio, 0x60);
            byte v = m.M68K.State.PhysicalBus!.ReadPhysical(0x0008_0000, Sun3Machine.SpaceObio);
            Assert.That(v, Is.EqualTo((byte)0x60));

            // Fault VA at +4..+7 stays zero on a fresh machine.
            byte va0 = m.M68K.State.PhysicalBus!.ReadPhysical(0x0008_0004, Sun3Machine.SpaceObio);
            byte va3 = m.M68K.State.PhysicalBus!.ReadPhysical(0x0008_0007, Sun3Machine.SpaceObio);
            Assert.That(va0, Is.EqualTo((byte)0));
            Assert.That(va3, Is.EqualTo((byte)0));
        }

        [Test]
        public void Obio_Eeprom_RoundtripsByte()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            m.M68K.State.PhysicalBus!.WritePhysical(0x0004_0014, Sun3Machine.SpaceObio, 0xAA);
            m.M68K.State.PhysicalBus!.WritePhysical(0x0004_0015, Sun3Machine.SpaceObio, 0x55);
            byte a = m.M68K.State.PhysicalBus!.ReadPhysical(0x0004_0014, Sun3Machine.SpaceObio);
            byte b = m.M68K.State.PhysicalBus!.ReadPhysical(0x0004_0015, Sun3Machine.SpaceObio);
            Assert.That(a, Is.EqualTo((byte)0xAA));
            Assert.That(b, Is.EqualTo((byte)0x55));
        }

        [Test]
        public void Obmem_BwTwo_VramRoundtripsByte()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            // VRAM at PA 0xFF000000 in OBMEM space.
            m.M68K.State.PhysicalBus!.WritePhysical(0xFF00_0100, Sun3Machine.SpaceObmem, 0x5A);
            byte v = m.M68K.State.PhysicalBus!.ReadPhysical(0xFF00_0100, Sun3Machine.SpaceObmem);
            Assert.That(v, Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void Obmem_BwTwo_MonitorSenseReadsStandardMonitorBit()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            // Monitor sense at PA 0xFF1C0000 -- bit 7 set = standard 1152x900.
            byte sense = m.M68K.State.PhysicalBus!.ReadPhysical(0xFF1C_0000, Sun3Machine.SpaceObmem);
            Assert.That((sense & 0x80), Is.EqualTo(0x80),
                "MonitorSense bit 7 must be set for standard 1152x900 monitor.");
        }

        [Test]
        public void ControlSpace_DiagLed_RoundtripsByteAtType7()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            // FC=3 type 0x7 -- upper nibble = 7.
            m.M68K.State.PhysicalBus!.WritePhysical(0x7000_0000, Sun3Machine.SpaceControl, 0xF5);
            byte v = m.M68K.State.PhysicalBus!.ReadPhysical(0x7000_0000, Sun3Machine.SpaceControl);
            Assert.That(v, Is.EqualTo((byte)0xF5));
            Assert.That(m.DiagLed.Register, Is.EqualTo((byte)0xF5));
        }

        [Test]
        public void Reset_ClearsObioRegisters()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            m.M68K.State.PhysicalBus!.WritePhysical(0x000A_0000, Sun3Machine.SpaceObio, 0x81);
            m.M68K.State.PhysicalBus!.WritePhysical(0x0008_0000, Sun3Machine.SpaceObio, 0x60);
            m.M68K.State.PhysicalBus!.WritePhysical(0x7000_0000, Sun3Machine.SpaceControl, 0xF5);

            m.Reset();

            Assert.That(m.InterruptRegister.Register, Is.EqualTo((byte)0));
            Assert.That(m.MemoryError.Csr, Is.EqualTo((byte)0));
            Assert.That(m.DiagLed.Register, Is.EqualTo((byte)0));
        }
    }
}
