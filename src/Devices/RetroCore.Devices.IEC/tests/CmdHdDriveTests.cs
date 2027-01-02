//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Devices.SCSI;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The CMD HD board running its real boot ROM (V2.80) against a SCSI hard disk. Addresses
    /// written "ROM $xxxx" are from a disassembly of that ROM. The tests with the ROM fail,
    /// and say where the file goes, when it is not in the data folder.
    /// </summary>
    [TestFixture]
    public class CmdHdDriveTests
    {
        // Drive cycles a test may spend getting from reset to the ROM's main loop. Measured
        // from power-on with the 1024-sector blank disk: 22,121,277.
        private const long BootCycleLimit = 40_000_000;

        // Where the ROM keeps its device number and the LISTEN and TALK bytes it answers to
        // (ROM $D25E-$D28C).
        private const uint DeviceNumberAddress = 0x90E4;
        private const uint ListenByteAddress = 0x0077;
        private const uint TalkByteAddress = 0x0078;

        private const byte ScsiTestUnitReady = 0x00;
        private const byte ScsiRequestSense = 0x03;
        private const byte ScsiRead10 = 0x28;

        // ── Without the ROM: the board's own wiring ──

        private static CmdHdDrive NewBoardWithoutRom()
        {
            SCSIConfigurableHDDRegistration.Register();
            return new CmdHdDrive(null, CmdHdDiskImage.InMemory(16));
        }

        /// <summary>
        /// The lamp latch at $8F00 reads back what was written (the ROM changes one bit of it
        /// with LDA $8F00, AND/ORA, STA $8F00 at $DDB6 and $DDC1), and the lamps are lit by
        /// a 0 bit.
        /// </summary>
        [Test]
        public void LampLatch_ReadsBackWhatWasWritten_AndAZeroBitLightsALamp()
        {
            using CmdHdDrive drive = NewBoardWithoutRom();

            drive.Poke(0x8F00, 0xFD);

            Assert.That(drive.Peek(0x8F00), Is.EqualTo(0xFD));
            Assert.That(drive.ErrorLamp, Is.True, "bit 1 = 0 lights ERROR");
            Assert.That(drive.ActivityLamp, Is.False);
            Assert.That(drive.Swap8Lamp, Is.False);
            Assert.That(drive.Swap9Lamp, Is.False);
            Assert.That(drive.GeosLamp, Is.False);
            Assert.That(drive.WriteProtectLamp, Is.False);

            drive.Poke(0x8F00, 0x32);
            Assert.That(drive.ErrorLamp, Is.False);
            Assert.That(drive.ActivityLamp, Is.True);
            Assert.That(drive.ReadDriveState().LightOn, Is.True);
            Assert.That(drive.ReadDriveState().ErrorLightOn, Is.EqualTo(drive.ErrorLamp));
            Assert.That(drive.ReadDriveState().Track, Is.Null, "a hard disk tells no track");
            Assert.That(drive.Swap8Lamp, Is.True);
            Assert.That(drive.Swap9Lamp, Is.True);
            Assert.That(drive.GeosLamp, Is.True);
            Assert.That(drive.WriteProtectLamp, Is.True);
        }

        /// <summary>
        /// Latch bit 5 = 0 locks the RAM from $8000 up against writes; the RAM below $8000
        /// and the latch itself can always be written (ROM $DDB6 and $DDC1 wrap each write
        /// to $9000 and up in setting and clearing that bit).
        /// </summary>
        [Test]
        public void LatchBit5_LocksTheUpperRamAgainstWrites()
        {
            using CmdHdDrive drive = NewBoardWithoutRom();

            drive.Poke(0x8F00, 0xFF);
            drive.Poke(0x9000, 0x11);
            drive.Poke(0x8200, 0x22);
            drive.Poke(0x8F00, 0xDF);
            drive.Poke(0x9000, 0x33);
            drive.Poke(0x8200, 0x44);
            drive.Poke(0x1234, 0x55);

            Assert.That(drive.Peek(0x9000), Is.EqualTo(0x11), "locked: the write is lost");
            Assert.That(drive.Peek(0x8200), Is.EqualTo(0x22), "the RAM between the chips is locked too");
            Assert.That(drive.Peek(0x1234), Is.EqualTo(0x55), "the RAM below $8000 has no lock");

            drive.Poke(0x8F00, 0xFF);
            drive.Poke(0x9000, 0x66);
            Assert.That(drive.Peek(0x9000), Is.EqualTo(0x66), "unlocked again");
        }

        /// <summary>
        /// 8255 port C bit 0 puts the ROM at $C000-$FFFF (1) or the RAM (0); bit 1 = 0 shows
        /// that RAM at $4000-$7FFF in place of the RAM that is there otherwise (ROM $E022,
        /// $DCAE, $E105). After a reset the 8255's pins are inputs and the board sees ones:
        /// ROM in, own RAM at $4000.
        /// </summary>
        [Test]
        public void PortC_SwitchesTheRomOut_AndShowsTheHighRamAt4000()
        {
            using CmdHdDrive drive = NewBoardWithoutRom();
            Assert.That(drive.RomSwitchedIn, Is.True, "after reset");

            drive.Poke(0x8F00, 0xFF);     // RAM writable
            drive.Poke(0x5000, 0xA1);     // own RAM at $4000-$7FFF

            // Mode word $92 (ports A and B in, port C out) as the ROM's stub writes it at
            // $0002; the mode word clears port C, which takes the ROM away and puts the high
            // RAM in the window.
            drive.Poke(0x8803, 0x92);
            Assert.That(drive.RomSwitchedIn, Is.False, "the mode word clears port C");

            drive.Poke(0x5000, 0xB2);     // lands in the RAM of $D000
            Assert.That(drive.Peek(0xD000), Is.EqualTo(0xB2), "window write reaches the high RAM");

            drive.Poke(0x8802, 0x02);     // window off, ROM still out
            Assert.That(drive.Peek(0x5000), Is.EqualTo(0xA1), "own RAM is back and was not written");
            Assert.That(drive.Peek(0xD000), Is.EqualTo(0xB2));

            drive.Poke(0x8802, 0x03);     // ROM in (an empty ROM here: all zero)
            Assert.That(drive.RomSwitchedIn, Is.True);
            Assert.That(drive.Peek(0xD000), Is.EqualTo(0x00), "the ROM hides the RAM");
        }

        /// <summary>
        /// The buttons are on 8255 port B bits 1, 2 and 3 and read 0 while held (ROM $DEE6:
        /// LDA $8801, AND #$0E, EOR #$0E).
        /// </summary>
        [Test]
        public void Buttons_ReadZeroWhileHeld_OnPortBBits1To3()
        {
            using CmdHdDrive drive = NewBoardWithoutRom();

            Assert.That(drive.Peek(0x8801) & 0x0E, Is.EqualTo(0x0E), "none held");

            drive.SetSwap8Button(true);
            Assert.That(drive.Peek(0x8801) & 0x0E, Is.EqualTo(0x0C));
            drive.SetSwap9Button(true);
            Assert.That(drive.Peek(0x8801) & 0x0E, Is.EqualTo(0x08));
            drive.SetWriteProtectButton(true);
            Assert.That(drive.Peek(0x8801) & 0x0E, Is.EqualTo(0x00));

            drive.SetSwap8Button(false);
            drive.SetSwap9Button(false);
            Assert.That(drive.Peek(0x8801) & 0x0E, Is.EqualTo(0x06), "WRITE PROTECT alone");
        }

        /// <summary>
        /// The clock chip runs on drive time: two million drive cycles are one second,
        /// whatever the host's clock does meanwhile.
        /// </summary>
        [Test]
        public void Clock_RunsOnDriveTime()
        {
            using CmdHdDrive drive = NewBoardWithoutRom();
            drive.SetClockStart(new DateTime(1993, 3, 1, 8, 15, 30));

            long cycles = 0;
            while (cycles < CmdHdDrive.CpuHz)
            {
                cycles += drive.Step();
            }

            DateTime now = drive.Clock.Now;
            Assert.That(now, Is.GreaterThanOrEqualTo(new DateTime(1993, 3, 1, 8, 15, 31)));
            Assert.That(now, Is.LessThan(new DateTime(1993, 3, 1, 8, 15, 32)));
        }

        // ── With the ROM ──

        /// <summary>
        /// Power-on with a disk that was never formatted. The ROM runs its self test, asks
        /// the disk at SCSI ID 0 whether it is ready (ROM $D1BA), then looks for the system
        /// area: one sector read at sector 2 and then every 128 sectors on, until the disk
        /// refuses a read past its end (ROM $D107-$D1B9). Each refused read is followed by a
        /// REQUEST SENSE for 27 bytes and tried once more. After unit 0 it tries units 1 to 7
        /// of the same ID. Finding no system area it ends in its main loop as device 30 with
        /// the ERROR lamp flashing (ROM $D0AC, $D845).
        /// </summary>
        [Test]
        public void PowerOn_BlankDisk_SearchesForTheSystemArea_ThenWaitsAsDevice30WithErrorFlashing()
        {
            CmdHdTestRig rig = new CmdHdTestRig(CmdHdTestRig.SmallDiskSectors);
            using CmdHdDrive drive = rig.Drive;

            long cycles = rig.RunToMainLoop(BootCycleLimit);

            Assert.That(cycles, Is.GreaterThan(0),
                "the ROM did not reach its main loop; it is at $" + drive.ProgramCounter.ToString("X4")
                + " after these SCSI commands:\n" + rig.CommandsAsText());

            Assert.That(rig.CommandsAsText(), Is.EqualTo(ExpectedBlankDiskCommands(CmdHdTestRig.SmallDiskSectors)));

            Assert.That(drive.Peek(DeviceNumberAddress), Is.EqualTo(CmdHdDrive.BootRomDeviceNumber), "device number");
            Assert.That(drive.Peek(ListenByteAddress), Is.EqualTo(0x20 | CmdHdDrive.BootRomDeviceNumber), "LISTEN byte");
            Assert.That(drive.Peek(TalkByteAddress), Is.EqualTo(0x40 | CmdHdDrive.BootRomDeviceNumber), "TALK byte");
            Assert.That(drive.RomSwitchedIn, Is.True, "no DOS was started");

            // The ERROR lamp flashes: over one second of drive time it is seen both lit and dark.
            bool seenLit = false;
            bool seenDark = false;
            long run = 0;
            while (run < CmdHdDrive.CpuHz && !(seenLit && seenDark))
            {
                run += drive.Step();
                if (drive.ErrorLamp)
                {
                    seenLit = true;
                }
                else
                {
                    seenDark = true;
                }
            }
            Assert.That(seenLit && seenDark, Is.True, "ERROR lamp flashing (lit seen: " + seenLit + ", dark seen: " + seenDark + ")");
        }

        /// <summary>
        /// Install mode: SWAP 8 and SWAP 9 held at reset (manual page 3-6). The ROM does not
        /// look at the disk at all (ROM $D0DB) and answers on the IEC bus as device 30. A
        /// read of its status channel gives the ROM's own power-on text.
        /// </summary>
        [Test]
        public void InstallMode_AnswersAsDevice30_AndTheStatusChannelGivesTheRomVersion()
        {
            CmdHdTestRig rig = new CmdHdTestRig(CmdHdTestRig.SmallDiskSectors);
            using CmdHdDrive drive = rig.Drive;
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            bus.AddDevice(controller);
            bus.AddDevice(drive);
            SlowIecHost host = new SlowIecHost(bus, controller);

            drive.ResetIntoInstallMode();
            long cycles = rig.RunToMainLoop(BootCycleLimit);

            Assert.That(cycles, Is.GreaterThan(0), "the ROM did not reach its main loop; it is at $" + drive.ProgramCounter.ToString("X4"));
            Assert.That(rig.Commands.Count, Is.EqualTo(0), "install mode sends the disk nothing:\n" + rig.CommandsAsText());
            Assert.That(drive.Swap8Down || drive.Swap9Down, Is.False, "the buttons were let go");
            Assert.That(drive.Peek(DeviceNumberAddress), Is.EqualTo(CmdHdDrive.BootRomDeviceNumber));

            byte[] status = host.Receive(CmdHdDrive.BootRomDeviceNumber, 15, 80);

            Assert.That(Encoding.ASCII.GetString(status), Is.EqualTo("73,CMD HD BOOTROM V2.80,00,00\r"));
        }

        // The SCSI commands of a power-on with a blank disk of the given size, as text in the
        // form of CmdHdTestRig.CommandsAsText.
        private static string ExpectedBlankDiskCommands(long sectors)
        {
            List<byte[]> expected = new List<byte[]>();
            expected.Add(new byte[] { ScsiTestUnitReady, 0, 0, 0, 0, 0 });

            // The disk was just switched on: it refuses the first command with unit attention
            // (ANSI X3.131-1994 7.9, page 83). The ROM asks why, starts the unit and asks again.
            expected.Add(new byte[] { ScsiRequestSense, 0, 0, 0, 27, 0 });
            expected.Add(new byte[] { 0x1B, 0, 0, 0, 1, 0 });
            expected.Add(new byte[] { ScsiTestUnitReady, 0, 0, 0, 0, 0 });

            // Unit 0: sector 2, then every 128 sectors while the sector is on the disk.
            long sector = 2;
            while (sector < sectors)
            {
                expected.Add(Read10(0, sector));
                sector += 128;
            }
            // The first read past the end is refused; the ROM asks why and tries once more.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                expected.Add(Read10(0, sector));
                expected.Add(new byte[] { ScsiRequestSense, 0, 0, 0, 27, 0 });
            }
            // Units 1 to 7: the disk model refuses a unit it does not have.
            for (int unit = 1; unit < 8; unit++)
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    expected.Add(Read10(unit, 2));
                    expected.Add(new byte[] { ScsiRequestSense, (byte)(unit << 5), 0, 0, 27, 0 });
                }
            }

            StringBuilder text = new StringBuilder();
            for (int i = 0; i < expected.Count; i++)
            {
                byte[] cdb = expected[i];
                for (int b = 0; b < cdb.Length; b++)
                {
                    text.Append(cdb[b].ToString("X2"));
                    text.Append(b + 1 < cdb.Length ? " " : "\n");
                }
            }
            return text.ToString();
        }

        private static byte[] Read10(int unit, long sector)
        {
            return new byte[]
            {
                ScsiRead10, (byte)(unit << 5),
                (byte)(sector >> 24), (byte)(sector >> 16), (byte)(sector >> 8), (byte)sector,
                0, 0, 1, 0,
            };
        }
    }
}
