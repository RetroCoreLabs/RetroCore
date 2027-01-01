//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The register map of the CIA: what each register holds, which bits are not there, where the sixteen
    /// registers repeat, and what a reset leaves. Sources: MOS 6526 data sheet, sections Register map,
    /// Control registers and Reset; Commodore 8520 specification, drawing 318029; the mirrors program of
    /// the C64 test programs.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaRegisterMapTests
    {
        /// <summary>
        /// Every register after a reset (data sheet, Reset; the time: the powerup test program).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="register">
        /// Register number.
        /// </param>
        /// <param name="expected">
        /// Its value.
        /// </param>
        [TestCase(DeviceType.CIA6526R1, PortA, 0xFF)]
        [TestCase(DeviceType.CIA6526R1, PortB, 0xFF)]
        [TestCase(DeviceType.CIA6526R1, DirectionA, 0)]
        [TestCase(DeviceType.CIA6526R1, DirectionB, 0)]
        [TestCase(DeviceType.CIA6526R1, TimerA, 0xFF)]
        [TestCase(DeviceType.CIA6526R1, TimerA + 1, 0xFF)]
        [TestCase(DeviceType.CIA6526R1, TimerB, 0xFF)]
        [TestCase(DeviceType.CIA6526R1, TimerB + 1, 0xFF)]
        [TestCase(DeviceType.CIA6526R1, Tenths, 0)]
        [TestCase(DeviceType.CIA6526R1, Seconds, 0)]
        [TestCase(DeviceType.CIA6526R1, Minutes, 0)]
        [TestCase(DeviceType.CIA6526R1, Hours, 1)]
        [TestCase(DeviceType.CIA6526R1, SerialData, 0)]
        [TestCase(DeviceType.CIA6526R1, Interrupt, 0)]
        [TestCase(DeviceType.CIA6526R1, ControlA, 0)]
        [TestCase(DeviceType.CIA6526R1, ControlB, 0)]
        [TestCase(DeviceType.CIA8520, PortA, 0xFF)]
        [TestCase(DeviceType.CIA8520, PortB, 0xFF)]
        [TestCase(DeviceType.CIA8520, DirectionA, 0)]
        [TestCase(DeviceType.CIA8520, DirectionB, 0)]
        [TestCase(DeviceType.CIA8520, TimerA, 0xFF)]
        [TestCase(DeviceType.CIA8520, TimerA + 1, 0xFF)]
        [TestCase(DeviceType.CIA8520, TimerB, 0xFF)]
        [TestCase(DeviceType.CIA8520, TimerB + 1, 0xFF)]
        [TestCase(DeviceType.CIA8520, Tenths, 0)]
        [TestCase(DeviceType.CIA8520, Seconds, 0)]
        [TestCase(DeviceType.CIA8520, Minutes, 0)]
        [TestCase(DeviceType.CIA8520, SerialData, 0)]
        [TestCase(DeviceType.CIA8520, Interrupt, 0)]
        [TestCase(DeviceType.CIA8520, ControlA, 0)]
        [TestCase(DeviceType.CIA8520, ControlB, 0)]
        public void Reset_GivesEveryRegisterItsFirstValue(DeviceType part, uint register, int expected)
        {
            CiaTestChip fresh = new CiaTestChip(part);
            Assert.That(fresh.Read(register), Is.EqualTo(expected), "a new chip");

            CiaTestChip used = new CiaTestChip(part);
            UseEverything(used);
            used.Chip.SetFlagInput(true);
            used.Chip.Reset();
            Assert.That(used.Read(register), Is.EqualTo(expected), "a chip that was in use");
            used.Run(40);
            Assert.That(used.Read(register), Is.EqualTo(expected), "nothing goes on after the reset");
        }

        /// <summary>
        /// A reset clears the mask and the flags, lets the interrupt pin go and stops both timers (data sheet,
        /// Reset). The latches are $FFFF: a force load brings that value up.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        [Test]
        public void Reset_ClearsMaskFlagsAndLatches(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part)
        {
            CiaTestChip cia = new CiaTestChip(part);
            UseEverything(cia);
            Assert.That(cia.LineLow, Is.True, "the test needs an interrupt to begin with");

            cia.Chip.Reset();
            Assert.That(cia.LineLow, Is.False, "pin after the reset");
            Assert.That(cia.Chip.FlagIrq, Is.False);

            // With the mask gone, no source pulls the pin.
            byte[] sources = { FromAlarm, FromTimerA, FromTimerB, FromSerial, FromFlagPin };
            for (int i = 0; i < sources.Length; i++)
            {
                cia.Prepare(sources[i]);
                cia.Fire(sources[i]);
                cia.Run(20);
            }
            Assert.That(cia.LineLow, Is.False, "the mask is empty");
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(0x1F));

            cia.Chip.Reset();
            cia.Write(ControlA, 0x10);
            cia.Write(ControlB, 0x10);
            cia.Run(4);
            Assert.That(cia.Counter(TimerA), Is.EqualTo(0xFFFF));
            Assert.That(cia.Counter(TimerB), Is.EqualTo(0xFFFF));
        }

        /// <summary>
        /// Registers that keep what is written, with every value. Bits that are not there read 0, and so does the
        /// load bit of both control registers (data sheet, Control registers).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="register">
        /// Register number.
        /// </param>
        /// <param name="bits">
        /// The bits that can be read back.
        /// </param>
        [TestCase(DeviceType.CIA6526R1, DirectionA, 0xFF)]
        [TestCase(DeviceType.CIA6526R1, DirectionB, 0xFF)]
        [TestCase(DeviceType.CIA6526R1, SerialData, 0xFF)]
        [TestCase(DeviceType.CIA6526R1, ControlA, 0xEF)]
        [TestCase(DeviceType.CIA6526R1, ControlB, 0xEF)]
        [TestCase(DeviceType.CIA6526R1, Tenths, 0x0F)]
        [TestCase(DeviceType.CIA6526R1, Seconds, 0x7F)]
        [TestCase(DeviceType.CIA6526R1, Minutes, 0x7F)]
        [TestCase(DeviceType.CIA8520, DirectionA, 0xFF)]
        [TestCase(DeviceType.CIA8520, DirectionB, 0xFF)]
        [TestCase(DeviceType.CIA8520, SerialData, 0xFF)]
        [TestCase(DeviceType.CIA8520, ControlA, 0x6F)]
        [TestCase(DeviceType.CIA8520, ControlB, 0xEF)]
        [TestCase(DeviceType.CIA8520, Tenths, 0xFF)]
        [TestCase(DeviceType.CIA8520, Seconds, 0xFF)]
        [TestCase(DeviceType.CIA8520, Minutes, 0xFF)]
        public void WrittenBits_ReadBack_AndMissingOnesAreZero(DeviceType part, uint register, int bits)
        {
            CiaTestChip cia = new CiaTestChip(part);
            for (int value = 0; value < 256; value++)
            {
                cia.Write(register, value);
                Assert.That(cia.Read(register), Is.EqualTo(value & bits), $"written ${value:X2}");
                _ = cia.Read(Tenths);        // lets go of a count that the read of the high byte froze
            }
        }

        /// <summary>
        /// Hours have bits 0-4 and 7 (data sheet, Register map). Hour 12 turns bit 7 over when written to the time
        /// (the hour-test and ampmtest test programs, the second one on a real C64: also when it was 12 before).
        /// </summary>
        [Test]
        public void Hours_ReadBack_AndTwelveTurnsAmPmOver()
        {
            for (int before = 0; before < 256; before++)
            {
                CiaTestChip cia = new CiaTestChip();
                for (int value = 0; value < 256; value++)
                {
                    cia.Write(Hours, before);
                    cia.Write(Hours, value);
                    int expected = value & 0x9F;
                    if ((expected & 0x1F) == 0x12)
                    {
                        expected ^= 0x80;
                    }
                    int hours = cia.Read(Hours);
                    _ = cia.Read(Tenths);
                    if (hours != expected)
                    {
                        Assert.That(hours, Is.EqualTo(expected), $"${value:X2} after ${before:X2}");
                    }
                }
            }
        }

        /// <summary>
        /// The registers repeat through the whole block in which the chip is selected (the mirrors test program).
        /// </summary>
        [Test]
        public void Registers_RepeatThroughTheBlock()
        {
            MOS6526 cia = new MOS6526("CIA-Test");
            cia.SetAddressRange(0xDC00, 0xDCFF);
            cia.Reset();
            Assert.That(cia.StartAddress, Is.EqualTo(0xDC00u));
            Assert.That(cia.EndAddress, Is.EqualTo(0xDCFFu));
            Assert.That(cia.Size, Is.EqualTo(0x100u));
            Assert.That(cia.IsMappedAddress(0xDBFF), Is.False);
            Assert.That(cia.IsMappedAddress(0xDD00), Is.False);

            for (uint offset = 0; offset < 0x100; offset++)
            {
                Assert.That(cia.IsMappedAddress(0xDC00 + offset), Is.True);
                uint register = offset & 0x0F;
                if (register != DirectionA && register != DirectionB && register != SerialData)
                {
                    continue;
                }
                byte value = (byte)(offset ^ 0xA5);
                cia.WriteByte(0xDC00 + offset, value);
                for (uint mirror = register; mirror < 0x100; mirror += 0x10)
                {
                    Assert.That(cia.ReadByte(0xDC00 + mirror), Is.EqualTo(value), $"written at ${offset:X2}, read at ${mirror:X2}");
                    Assert.That(cia.PeekByte(0xDC00 + mirror), Is.EqualTo(value));
                }
            }
        }

        /// <summary>
        /// A mirror is the register itself: a read of any of them clears the interrupt flags.
        /// </summary>
        /// <param name="address">
        /// Address of register D or one of its mirrors.
        /// </param>
        [Test]
        public void InterruptRegister_IsClearedThroughEveryMirror([Range(0x0D, 0xFD, 0x10)] int address)
        {
            MOS6526 cia = new MOS6526("CIA-Test");
            cia.SetAddressRange(0, 0xFF);
            cia.Reset();
            cia.SetFlagInput(true);
            cia.SetFlagInput(false);
            for (int i = 0; i < 5; i++)
            {
                cia.Tick();
            }
            Assert.That(cia.ReadByte((uint)address), Is.EqualTo(FromFlagPin));
            cia.Tick();
            cia.Tick();
            Assert.That(cia.ReadByte(Interrupt), Is.Zero);
        }

        /// <summary>
        /// A look at any register gives what a read would give and leaves no trace: two chips, one that is looked
        /// at on every clock, go on the same.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        [Test]
        public void Peek_GivesTheReadValue_AndChangesNothing(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part)
        {
            CiaTestChip looked = new CiaTestChip(part);
            CiaTestChip left = new CiaTestChip(part);
            UseEverything(looked);
            UseEverything(left);
            for (int clock = 0; clock < 200; clock++)
            {
                looked.Run(1);
                left.Run(1);
                Assert.That(looked.LineLow, Is.EqualTo(left.LineLow));
                for (uint register = 0; register < 16; register++)
                {
                    byte look = looked.Peek(register);
                    Assert.That(looked.Peek(register), Is.EqualTo(look), $"second look at {register:X}");
                    if (clock == 199)
                    {
                        Assert.That(left.Read(register), Is.EqualTo(look), $"register {register:X}");
                    }
                }
            }
        }

        // Leaves something in every register, timers running, every flag up and the interrupt pin low.
        private static void UseEverything(CiaTestChip cia)
        {
            byte[] sources = { FromAlarm, FromSerial, FromTimerA, FromTimerB, FromFlagPin };
            for (int i = 0; i < sources.Length; i++)
            {
                cia.Prepare(sources[i]);
                cia.Fire(sources[i]);
                cia.Run(20);
            }
            cia.Write(PortA, 0x12);
            cia.Write(PortB, 0x34);
            cia.Write(DirectionA, 0x56);
            cia.Write(DirectionB, 0x78);
            cia.SetLatch(TimerA, 0x1234);
            cia.SetLatch(TimerB, 0x4321);
            if (cia.Part == DeviceType.CIA8520)
            {
                cia.SetCount(0x123456);
            }
            else
            {
                cia.SetTime(0x85, 0x43, 0x21, 0x06);
            }
            cia.Write(SerialData, 0x9A);
            cia.Write(ControlA, 0x47);
            cia.Write(ControlB, 0x07);
            cia.Write(Interrupt, 0x9F);
            cia.Run(20);
        }
    }
}
