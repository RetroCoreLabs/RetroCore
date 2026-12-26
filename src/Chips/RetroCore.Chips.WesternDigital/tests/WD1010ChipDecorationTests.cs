//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.WesternDigital.HardDrive.WD1010;

using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Covers the WD1010 Cli-decoration surface: the task-file <see cref="IIODevice"/> ports and the
    /// debug-safe peek contract on the side-effecting Data register.
    /// </summary>
    [TestFixture]
    public sealed class WD1010ChipDecorationTests
    {
        /// <summary>
        /// The chip exposes its eight task-file registers at the given base port.
        /// </summary>
        [Test]
        public void TaskFileRegisters_AreMappedFromStartPort()
        {
            WD1010HDC hdc = new WD1010HDC(startPort: 0x20);

            Assert.That(hdc.StartPort, Is.EqualTo(0x20u));
            Assert.That(hdc.EndPort, Is.EqualTo(0x27u));
            Assert.That(hdc.IsMappedPort(0x20), Is.True);
            Assert.That(hdc.IsMappedPort(0x27), Is.True);
            Assert.That(hdc.IsMappedPort(0x28), Is.False);
        }

        /// <summary>
        /// Reading the Sector register through the port returns the field value.
        /// </summary>
        [Test]
        public void ReadPort_SectorRegister_ReturnsField()
        {
            WD1010HDC hdc = new WD1010HDC(startPort: 0x20);
            hdc.Sector = 0x12;

            // Offset 3 = Sector Number.
            Assert.That(hdc.ReadPort(0x23), Is.EqualTo(0x12));
            Assert.That(hdc.PeekPort(0x23), Is.EqualTo(0x12));
        }

        /// <summary>
        /// Peeking the Data register must NOT advance the sector-buffer pointer; a live read does.
        /// </summary>
        [Test]
        public void PeekData_DoesNotAdvanceBuffer_LiveReadDoes()
        {
            WD1010HDC hdc = new WD1010HDC(startPort: 0x20);
            // The constructor fills Data[i] = (byte)i, so Data[0]=0, Data[1]=1, …
            hdc.dataPointer = 0;

            // Two peeks see the same first byte — no advance.
            byte peek1 = hdc.PeekPort(0x20);
            byte peek2 = hdc.PeekPort(0x20);
            Assert.That(peek1, Is.EqualTo(0x00));
            Assert.That(peek2, Is.EqualTo(0x00), "peek must not advance the data pointer");

            // A live read returns the head and advances; the next live read sees the next byte.
            byte read0 = hdc.ReadPort(0x20);
            byte read1 = hdc.ReadPort(0x20);
            Assert.That(read0, Is.EqualTo(0x00));
            Assert.That(read1, Is.EqualTo(0x01), "live read should advance the data pointer");
        }
    }
}
