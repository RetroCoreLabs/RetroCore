//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// C2h.1 regression: verifies that the SCSI (<see cref="Sun3Machine.Scsi"/>)
    /// and LANCE (<see cref="Sun3Machine.Lance"/>) chips have their DMA
    /// callbacks wired by <see cref="Sun3Machine"/> construction, and that
    /// the direct-path (SDVMA disabled) byte/word round-trips reach OBMEM
    /// RAM through the machine's bus.
    /// </summary>
    /// <remarks>
    /// Mirrors legacy <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c>
    /// lines 712-722 (callback assignment) and 734-857
    /// (Scsi/LanceDmaRead/Write semantics) verbatim.
    /// </remarks>
    [TestFixture]
    public class Sun3DmaWiringTests
    {
        [Test]
        public void Scsi_DmaCallbacks_AreWired()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            Assert.That(machine.Scsi.DmaRead, Is.Not.Null, "C2h.1: Sun3SIBoard.DmaRead must be wired by Sun3Machine.");
            Assert.That(machine.Scsi.DmaWrite, Is.Not.Null, "C2h.1: Sun3SIBoard.DmaWrite must be wired by Sun3Machine.");
        }

        [Test]
        public void Lance_DmaCallbacks_AreWired()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            Assert.That(machine.Lance.Chip.DmaIn, Is.Not.Null, "C2h.1: Am7990Lance.DmaIn must be wired by Sun3Machine.");
            Assert.That(machine.Lance.Chip.DmaOut, Is.Not.Null, "C2h.1: Am7990Lance.DmaOut must be wired by Sun3Machine.");
        }

        [Test]
        public void Scsi_DmaWriteRead_DirectPath_RoundTrips()
        {
            // SDVMA disabled (Enable register cold-boot value 0): the legacy
            // ScsiDmaRead/Write paths use the chip-supplied DVMA address as
            // a direct OBMEM physical address. Verify that DMA write at PA
            // 0x4000 followed by DMA read returns the same byte.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            // Reset machine to ensure the Enable register's SDVMA bit is
            // clear (matches the direct-path branch the test exercises).
            machine.Reset();

            // Use PA > 0x10000 so we land in main RAM (PA 0..0xFFFF is
            // shadowed by the vector-ROM overlay, see Sun3Machine.BuildBundle
            // -- legacy ROM at low 64 KB).
            const uint dmaAddr = 0x0002_0000u;
            machine.Scsi.DmaWrite!.Invoke(dmaAddr, 0xA5);
            byte readBack = machine.Scsi.DmaRead!.Invoke(dmaAddr);
            Assert.That(readBack, Is.EqualTo((byte)0xA5));
        }

        [Test]
        public void Lance_DmaWriteRead_DirectPath_RoundTripsBigEndian()
        {
            // Without SDVMA, LANCE DMA falls back to direct 24-bit PA.
            // 16-bit word is laid down big-endian per legacy
            // MachineSun3Memory.LanceDmaWrite.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            // Use PA > 0x10000 so we land in main RAM (PA 0..0xFFFF is the
            // vector-ROM overlay -- see Sun3Machine.BuildBundle).
            const uint lanceAddr = 0x0003_0000u;
            machine.Lance.Chip.DmaOut!.Invoke(lanceAddr, 0xBEEF);
            ushort readBack = machine.Lance.Chip.DmaIn!.Invoke(lanceAddr);
            Assert.That(readBack, Is.EqualTo((ushort)0xBEEF));
        }
    }
}
