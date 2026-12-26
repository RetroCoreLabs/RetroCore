//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.Machines.Sun3.Devices;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Wiring coverage for the OBMEM low-memory RAM region (PA 0..0xFFFF)
    /// and the OBIO PROM mirror at PA 0x100000 (C1.5).
    ///
    /// History: an earlier revision of these tests (C1.2 from
    /// <c>src/docs/worklogs/2026-05-17_Sun3_Legacy_vs_New_Diff.md</c>)
    /// asserted that PA 0..0xFFFF in the OBMEM space returned PROM bytes
    /// (the legacy <c>_romVector</c> overlay shadowing RAM). That
    /// hypothesis cited <c>MachineSun3Memory.FindMemoryBank</c> at line
    /// 2737, but <c>FindMemoryBank</c> is only consulted by the
    /// <c>GetMemoryName</c> / <c>IsROM</c> metadata helpers. The actual
    /// CPU read path is <c>ReadMemory</c> -> <c>FindPhysicalBank</c>
    /// (line 2691) which hits the RAM fast path at line 2254
    /// (if (memSpace == 0 AND pa below _ramSize) return _ram.ReadFast(pa);).
    /// Legacy therefore returns RAM bytes for OBMEM reads at PA 0..0xFFFF,
    /// and writes land in RAM. Installing a ROM overlay on top of OBMEM
    /// RAM silently dropped POST 0xF8 ("RAM basic write/read") writes
    /// because <c>SystemBus.WritePhysical</c> hits the read-only range
    /// first and returns -- causing the boot test to fail at POST 0xF8.
    /// See <c>src/docs/worklogs/2026-05-18_Sun3_POST_F8_Memory_Routing_Diff.md</c>.
    /// </summary>
    [TestFixture]
    public class Sun3MachineVectorOverlayTests
    {
        /// <summary>
        /// PA 0..0xFFFF in OBMEM is plain RAM, matching legacy
        /// <c>MachineSun3Memory.ReadMemory</c> at line 2254
        /// (if (memSpace == 0 AND pa below _ramSize) return _ram.ReadFast(pa);).
        /// The Sun3Machine ctor mirrors PROM[0..7] into RAM[0..7] so the
        /// cold-reset SSP/PC pair survives a flat-bus read; everything
        /// else above PA 8 reads back as 0x00 unless explicitly written
        /// (or seeded by the EEPROM block at PA 0x40_0000, far above the
        /// vector window).
        /// </summary>
        [Test]
        public void LowMemory_ReturnsRamBytes_NotPromOverlay()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            byte[] prom = Sun3TestFixtureFactory.PromBytes;

            // PA 0..7: PROM-mirrored reset vector pair (SSP/PC).
            for (uint pa = 0; pa < 8; pa++)
            {
                byte expected = pa < prom.Length ? prom[pa] : (byte)0x00;
                byte actual = machine.M68K.State.PhysicalBus!.ReadPhysical(pa, Sun3Machine.SpaceObmem);
                Assert.That(actual, Is.EqualTo(expected),
                    $"OBMEM PA 0x{pa:X4} (reset-vector mirror) must return PROM byte 0x{expected:X2}, got 0x{actual:X2}");
            }

            // PA 8..0x40: cold RAM is zero-initialised, NOT PROM-shadowed.
            for (uint pa = 8; pa < 0x40; pa++)
            {
                byte actual = machine.M68K.State.PhysicalBus!.ReadPhysical(pa, Sun3Machine.SpaceObmem);
                Assert.That(actual, Is.EqualTo((byte)0x00),
                    $"OBMEM PA 0x{pa:X4} must return RAM (0x00), got 0x{actual:X2}");
            }
        }

        /// <summary>
        /// Writes to PA 0..0xFFFF must land in RAM and be visible on
        /// subsequent reads. This is the legacy
        /// <c>WritePhysicalByte</c> behaviour at
        /// <c>MachineSun3Memory.cs:297-300</c> and the
        /// <c>WriteMemory</c> RAM fast path at line 2376
        /// (if (memSpace == 0 AND pa below _ramSize) _ram.WriteFast(pa, value);).
        /// PROM POST 0xF8 ("RAM basic write/read") relies on this --
        /// without it, the test pattern write is silently dropped and
        /// the readback returns mismatched data, failing POST 0xF8.
        /// </summary>
        [Test]
        public void WritesToLowMemory_PersistInRam()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            // Pick an address inside the legacy "vector window" that is
            // above the reset-vector mirror (PA 0..7) so the test does
            // not collide with the PROM SSP/PC bytes.
            const uint TestPa = 0x800;
            byte original = machine.M68K.State.PhysicalBus!.ReadPhysical(TestPa, Sun3Machine.SpaceObmem);
            byte newValue = (byte)~original;

            machine.M68K.State.PhysicalBus.WritePhysical(TestPa, Sun3Machine.SpaceObmem, newValue);

            byte afterWrite = machine.M68K.State.PhysicalBus!.ReadPhysical(TestPa, Sun3Machine.SpaceObmem);
            Assert.That(afterWrite, Is.EqualTo(newValue),
                $"Write to OBMEM PA 0x{TestPa:X4} must land in RAM and be visible on readback (POST 0xF8 RAM write/read).");
        }

        /// <summary>
        /// OBIO PROM mirror (C1.5): when the CPU translates a VA whose page-frame
        /// portion selects PROM byte <c>i</c>, the mirror at PA 0x100000+anything
        /// must return PROM[i]. This is the VA-indexed contract from TME / legacy
        /// (<c>MachineSun3Memory.ReadObioRegister</c> lines 2630-2641 using
        /// <c>_lastTranslatedVA</c>). The mirror is NOT PA-indexed; reading the
        /// mirror without a prior MMU translation is undefined.
        /// </summary>
        [Test]
        public void ObioPromMirror_ReturnsPromBytes_AtMatchingOffset()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            byte[] prom = Sun3TestFixtureFactory.PromBytes;

            uint mirrorBase = Sun3ObioPromMirror.MirrorBase;

            // Probe a sparse sample of offsets across the mirror window. Each probe
            // drives an MMU translation with a VA whose low 16 bits match the PROM
            // offset (PROM base 0x0FEF0000 makes VA[15:0] == PROM offset).
            uint[] offsets = new uint[] { 0, 1, 2, 3, 4, 0x100, 0x1000, 0x4000, 0xFFFC };
            for (int i = 0; i < offsets.Length; i++)
            {
                uint off = offsets[i];
                if (off >= prom.Length) continue;
                byte expected = prom[off];

                // Set LastTranslatedVA via the MMU (fault outcome is fine — the
                // mirror only consults LastTranslatedVA, not the translation result).
                uint va = 0x0FEF0000u | off;
                machine.MmuChip.Translate(va, AccessKind.Read, 6, out _, out _, out _);

                byte actual = machine.M68K.State.PhysicalBus!.ReadPhysical(mirrorBase + (off & 0x1FFFu), Sun3Machine.SpaceObio);
                Assert.That(actual, Is.EqualTo(expected),
                    $"OBIO PROM mirror with LastTranslatedVA=0x{va:X8} must return PROM[0x{off:X4}] = 0x{expected:X2}, got 0x{actual:X2}");
            }
        }
    }
}
