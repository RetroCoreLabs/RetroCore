//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Iec;
using RetroCore.Devices.IEC;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// A device number that holds no device answers nothing on the serial bus: the C128's own
    /// KERNAL, with the LOAD/SAVE trap off, then sets bit 7 of its status byte ("device not
    /// present").
    /// </summary>
    /// <remarks>
    /// Each test boots the real ROMs to BASIC, then runs a few bytes of machine code that
    /// call the KERNAL's serial bus routines through its jump table, the calls BASIC's OPEN
    /// makes for a command channel: LISTEN ($FFB1) with the device number, SECOND ($FF93) with
    /// $6F, UNLSN ($FFAE). The status byte is ST at $90 (Commodore 128 Programmer's Reference
    /// Guide, KERNAL jump table and zero page map). The KERNAL finds out that nobody is there
    /// when the byte after the address gets no answer on the DATA line, so the status is read
    /// after UNLSN.
    /// </remarks>
    [TestFixture]
    public class C128IecMissingDeviceTests
    {
        // Where the test's machine code goes: the cassette buffer, RAM in every memory
        // configuration (Programmer's Reference Guide memory map: $0B00-$0BFF).
        private const ushort CodeAt = 0x0B00;

        // Zero page: ST, the KERNAL's I/O status byte. Bit 7 = device not present.
        private const uint StatusByte = 0x90;
        private const byte DeviceNotPresent = 0x80;

        // MMU configuration register. $00 = the BASIC and KERNAL ROMs and the I/O chips are
        // in, which is how BASIC waits for a key.
        private const uint MmuConfiguration = 0xFF00;

        // Instructions from power-on to BASIC waiting for a key, with room (measured: the
        // start screen is up well inside this).
        private const int BootInstructions = 3_000_000;

        // The longest the three KERNAL calls may take. A missing device costs the KERNAL
        // its own time-outs only (about a millisecond each).
        private const int CallInstructions = 400_000;

        /// <summary>
        /// The machine as it starts: one drive, on device 8. The numbers 9 to 12 and 30 hold
        /// nothing, so they are not present.
        /// </summary>
        [Test]
        public void ANewMachine_HasADriveOn8Only()
        {
            using C128Machine c128 = BootedMachine();
            IIecBusMachine iec = c128;

            Assert.Multiple(() =>
            {
                Assert.That(iec.IecDevices.Count, Is.EqualTo(1), "one device in the machine's list");
                Assert.That(iec.IecDevices[0].DeviceNumber, Is.EqualTo(8));
                Assert.That(StatusAfterOpeningTheCommandChannel(c128, 8), Is.EqualTo(0), "device 8: a drive is there");
                for (int device = 9; device <= 12; device++)
                {
                    Assert.That(StatusAfterOpeningTheCommandChannel(c128, device) & DeviceNotPresent, Is.EqualTo(DeviceNotPresent), "device " + device + ": nothing there");
                }
                Assert.That(StatusAfterOpeningTheCommandChannel(c128, 30) & DeviceNotPresent, Is.EqualTo(DeviceNotPresent), "device 30: nothing there");
            });
        }

        /// <summary>
        /// A drive the user adds on 9 answers; taken off again, the number is empty as before.
        /// </summary>
        [Test]
        public void ADriveAddedOn9_Answers_AndTakenOffAgainTheNumberIsEmpty()
        {
            using C128Machine c128 = BootedMachine();
            IIecBusMachine iec = c128;

            Assert.That(iec.AttachIecDevice(9, IecDeviceFactory.Kind1541), Is.True, "attach a drive on 9");
            Assert.That(StatusAfterOpeningTheCommandChannel(c128, 9), Is.EqualTo(0), "device 9: a drive is there");
            Assert.That(iec.DetachIecDevice(9), Is.True, "detach 9");

            Assert.Multiple(() =>
            {
                Assert.That(StatusAfterOpeningTheCommandChannel(c128, 8), Is.EqualTo(0), "device 8: a drive is there");
                for (int device = 9; device <= 12; device++)
                {
                    Assert.That(StatusAfterOpeningTheCommandChannel(c128, device) & DeviceNotPresent, Is.EqualTo(DeviceNotPresent), "device " + device + ": nothing there");
                }
            });
        }

        /// <summary>
        /// With the one drive detached the bus is empty, and number 8 is not present either.
        /// </summary>
        [Test]
        public void AfterDetachingTheDrive_Number8IsNotPresent()
        {
            using C128Machine c128 = BootedMachine();
            IIecBusMachine iec = c128;
            Assert.That(iec.DetachIecDevice(8), Is.True, "detach 8");

            Assert.That(StatusAfterOpeningTheCommandChannel(c128, 8) & DeviceNotPresent, Is.EqualTo(DeviceNotPresent), "device 8: nothing there");
        }

        /// <summary>
        /// A real-ROM 1571 as device 8 and nothing else: 8 answers, 9 to 12 are not present.
        /// </summary>
        [Test]
        public void RealRom1571On8_AndNothingElse_Numbers9To12AreNotPresent()
        {
            C128TestSupport.RequireDriveRom("1571");
            using C128Machine c128 = C128TestSupport.BuildBootMachine()!;
            IIecBusMachine iec = c128;
            Assert.That(iec.AttachIecDevice(8, IecDeviceFactory.KindLle1571), Is.True, "the real-ROM 1571 attaches as device 8");
            Boot(c128);

            Assert.Multiple(() =>
            {
                Assert.That(StatusAfterOpeningTheCommandChannel(c128, 8), Is.EqualTo(0), "device 8: the 1571 is there");
                for (int device = 9; device <= 12; device++)
                {
                    Assert.That(StatusAfterOpeningTheCommandChannel(c128, device) & DeviceNotPresent, Is.EqualTo(DeviceNotPresent), "device " + device + ": nothing there");
                }
            });
        }

        // A C128 with the real ROMs at BASIC's prompt, talking to the bus itself (trap off).
        private static C128Machine BootedMachine()
        {
            C128Machine c128 = C128TestSupport.BuildBootMachine()!;
            Boot(c128);
            return c128;
        }

        private static void Boot(C128Machine c128)
        {
            c128.KernalTrapEnabled = false;
            c128.Run(BootInstructions);
            Assert.That(c128.Peek(MmuConfiguration), Is.EqualTo(0x00), "the machine is not at BASIC's prompt (MMU configuration)");
        }

        // Runs LISTEN device, SECOND $6F, UNLSN through the KERNAL jump table and gives ST.
        // Fails the test when the KERNAL does not come back.
        private static byte StatusAfterOpeningTheCommandChannel(C128Machine c128, int device)
        {
            byte[] code =
            {
                0xA9, 0x00,             // LDA #0
                0x85, 0x90,             // STA $90      clear ST
                0xA9, (byte)device,     // LDA #device
                0x20, 0xB1, 0xFF,       // JSR $FFB1    LISTEN
                0xA9, 0x6F,             // LDA #$6F
                0x20, 0x93, 0xFF,       // JSR $FF93    SECOND
                0x20, 0xAE, 0xFF,       // JSR $FFAE    UNLSN
                0x4C, 0x11, 0x0B,       // JMP $0B11    stay here
            };
            const ushort stayAt = CodeAt + 0x11;
            for (int i = 0; i < code.Length; i++)
            {
                c128.Poke((uint)(CodeAt + i), code[i]);
            }
            c128.Cpu.Registers.State.PC = CodeAt;

            const int slice = 1000;
            for (int run = 0; run < CallInstructions; run += slice)
            {
                c128.Run(slice);
                if ((ushort)c128.Cpu.Registers.State.PC == stayAt)
                {
                    return c128.Peek(StatusByte);
                }
            }
            Assert.Fail("device " + device + ": the KERNAL did not come back from LISTEN, SECOND, UNLSN; the 8502 is at $"
                + ((ushort)c128.Cpu.Registers.State.PC).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            return 0;
        }
    }
}
