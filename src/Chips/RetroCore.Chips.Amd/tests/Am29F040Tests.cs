//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Amd.Tests
{
    /// <summary>
    /// <see cref="Am29F040"/> against the AMD data sheet "Am29F040B": the commands of table 4 and the status
    /// bits of table 5.
    /// </summary>
    [TestFixture]
    public class Am29F040Tests
    {
        private const long Microsecond = 1_000;
        private const long Second = 1_000_000_000;

        private long _now;
        private Am29F040 _chip = null!;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _chip = new Am29F040(() => _now);
        }

        [Test]
        public void NewChip_IsErased()
        {
            Assert.That(_chip.Read(0), Is.EqualTo(0xFF));
            Assert.That(_chip.Read(Am29F040.Size - 1), Is.EqualTo(0xFF));
            Assert.That(_chip.IsReadingData, Is.True);
        }

        [Test]
        public void Autoselect_GivesTheIds_UntilTheResetCommand()
        {
            _chip.Data[0] = 0x12;
            Command(0x90);

            Assert.That(_chip.Read(0), Is.EqualTo(0x01), "manufacturer: AMD");
            Assert.That(_chip.Read(1), Is.EqualTo(0xA4), "device");
            Assert.That(_chip.Read(0x30002), Is.EqualTo(0x00), "sector 3 is not protected");

            _chip.Write(0x1234, 0xF0);
            Assert.That(_chip.Read(0), Is.EqualTo(0x12));
        }

        [Test]
        public void Program_ShowsTheStatusForSevenMicroseconds_ThenTheByte()
        {
            Program(0x12345, 0x9A);

            byte first = _chip.Read(0x12345);
            byte second = _chip.Read(0x12345);
            Assert.That(first & 0x80, Is.Zero, "DQ7 is the opposite of bit 7 of the byte");
            Assert.That((first ^ second) & 0x40, Is.EqualTo(0x40), "DQ6 toggles");
            Assert.That(first & 0x20, Is.Zero, "DQ5");
            Assert.That(_chip.IsReadingData, Is.False);

            _now += 7 * Microsecond;
            Assert.That(_chip.IsReadingData, Is.True);
            Assert.That(_chip.Read(0x12345), Is.EqualTo(0x9A));
        }

        [Test]
        public void Program_AZeroBackToAOne_RunsIntoTheTimeLimit()
        {
            _chip.Data[0x100] = 0x0F;
            Program(0x100, 0xF5);
            _now += Second;

            Assert.That(_chip.Read(0x100) & 0x20, Is.EqualTo(0x20), "DQ5");
            _chip.Write(0, 0xF0);
            Assert.That(_chip.Read(0x100), Is.EqualTo(0x05), "only 1 to 0 has happened");
        }

        [Test]
        public void SectorErase_ErasesThatSectorOnly_AndTakesASecond()
        {
            _chip.Data[0x1FFFF] = 0;
            _chip.Data[0x20000] = 0;
            _chip.Data[0x2FFFF] = 0;
            _chip.Data[0x30000] = 0;
            StartErase(0x24000, 0x30);

            Assert.That(_chip.Read(0x20000) & 0x88, Is.Zero, "DQ7 is 0; DQ3 is 0: more sectors can be added");
            _now += 80 * Microsecond;
            byte first = _chip.Read(0x20000);
            byte second = _chip.Read(0x20000);
            Assert.That(first & 0x08, Is.EqualTo(0x08), "DQ3: the erase has begun");
            Assert.That((first ^ second) & 0x44, Is.EqualTo(0x44), "DQ6 and DQ2 toggle");
            first = _chip.Read(0);
            second = _chip.Read(0);
            Assert.That((first ^ second) & 0x44, Is.EqualTo(0x40), "DQ2 stands still outside the sector");

            _now += Second;
            Assert.That(_chip.Read(0x1FFFF), Is.EqualTo(0));
            Assert.That(_chip.Read(0x20000), Is.EqualTo(0xFF));
            Assert.That(_chip.Read(0x2FFFF), Is.EqualTo(0xFF));
            Assert.That(_chip.Read(0x30000), Is.EqualTo(0));
        }

        [Test]
        public void SectorErase_TakesMoreSectorsWithin80Microseconds()
        {
            _chip.Data[0] = 0;
            _chip.Data[0x70000] = 0;
            StartErase(0, 0x30);
            _now += 79 * Microsecond;
            _chip.Write(0x70000, 0x30);

            _now += (80 * Microsecond) + (2 * Second);
            Assert.That(_chip.Read(0), Is.EqualTo(0xFF));
            Assert.That(_chip.Read(0x70000), Is.EqualTo(0xFF));
        }

        [Test]
        public void SectorErase_Suspended_LetsOtherSectorsBeReadAndProgrammed()
        {
            _chip.Data[0x10000] = 0x77;
            _chip.Data[0] = 0;
            StartErase(0, 0x30);
            _now += Second / 2;
            _chip.Write(0, 0xB0);

            byte first = _chip.Read(0);
            byte second = _chip.Read(0);
            Assert.That(first & 0x80, Is.EqualTo(0x80), "DQ7 is 1 while suspended");
            Assert.That((first ^ second) & 0x44, Is.EqualTo(0x04), "only DQ2 toggles");
            Assert.That(_chip.Read(0x10000), Is.EqualTo(0x77));
            Program(0x10001, 0x42);
            _now += 7 * Microsecond;
            Assert.That(_chip.Read(0x10001), Is.EqualTo(0x42));

            _now += 10 * Second;
            _chip.Write(0, 0x30);
            _now += Second / 4;
            Assert.That(_chip.IsReadingData, Is.False, "the time suspended does not count");
            _now += Second / 2;
            Assert.That(_chip.Read(0), Is.EqualTo(0xFF));
        }

        [Test]
        public void ChipErase_ErasesEverything()
        {
            _chip.Data[0] = 0;
            _chip.Data[Am29F040.Size - 1] = 0;
            StartErase(0x555, 0x10);
            _now += 8 * Second;

            Assert.That(_chip.Read(0), Is.EqualTo(0xFF));
            Assert.That(_chip.Read(Am29F040.Size - 1), Is.EqualTo(0xFF));
        }

        [TestCase(0x554, 0xAA)]
        [TestCase(0x555, 0xAB)]
        public void WrongUnlock_DoesNothing(int address, byte value)
        {
            _chip.Write(address, value);
            _chip.Write(0x2AA, 0x55);
            _chip.Write(0x555, 0xA0);
            _chip.Write(0x100, 0x00);

            Assert.That(_chip.IsReadingData, Is.True);
            Assert.That(_chip.Read(0x100), Is.EqualTo(0xFF));
        }

        // The upper address lines are set to show that they do not matter (table 4, note 8).
        private void Command(byte command)
        {
            _chip.Write(0x7F000 | 0x555, 0xAA);
            _chip.Write(0x7F000 | 0x2AA, 0x55);
            _chip.Write(0x7F000 | 0x555, command);
        }

        private void Program(int address, byte value)
        {
            Command(0xA0);
            _chip.Write(address, value);
        }

        private void StartErase(int address, byte command)
        {
            Command(0x80);
            _chip.Write(0x555, 0xAA);
            _chip.Write(0x2AA, 0x55);
            _chip.Write(address, command);
        }
    }
}
