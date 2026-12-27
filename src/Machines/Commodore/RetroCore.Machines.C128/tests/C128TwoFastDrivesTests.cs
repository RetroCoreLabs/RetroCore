//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Devices.IEC.Tests;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Two real-ROM 1571 drives on one C128: both load with fast serial, and taking one
    /// away leaves the other as it was.
    /// </summary>
    /// <remarks>
    /// The fast serial lines (SRQ and DATA) are shared by every device on the bus, so every
    /// fast drive sees the computer's fast bytes and any fast drive's bytes reach the
    /// computer. Measured 2026-12-27 before the fix, with a 1571 on 8 and on 9: only the
    /// drive attached last was wired for fast serial, and after detaching 9 the machine's two
    /// fast serial switches were off, no drive was wired and the KERNAL trap was on, with the
    /// 1571 still on 8.
    /// A fast LOAD is told from a slow one at the drive's CIA: the 1571 sends a fast byte by
    /// writing its serial data register, once for each byte of the file; in a slow LOAD it
    /// does not write that register for the file's bytes.
    /// </remarks>
    [TestFixture]
    public sealed class C128TwoFastDrivesTests
    {
        // Program length without the two load address bytes: three disk blocks.
        private const int ProgramLength = 600;

        private string _folder = string.Empty;

        // Fast bytes sent by the drive on device 8 and on device 9 since the last reset of the counts.
        private int _sentBy8;
        private int _sentBy9;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "c128twofast_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        /// <summary>
        /// LOAD from the 1571 on 8 and from the one on 9, both fast; then 9 is detached and
        /// LOAD from 8 is still fast, the fast serial switches are still on and the KERNAL
        /// trap is still off.
        /// </summary>
        [Test]
        public void TwoRealRom1571_BothLoadFast_AndAfterOneIsDetachedTheOtherStillLoadsFast()
        {
            C128TestSupport.RequireDriveRom("1571");
            byte[] programOn8 = Program(0x2000, 3);
            byte[] programOn9 = Program(0x3000, 11);
            string diskFor8 = DiskWith("EIGHT", programOn8, "eight.d64");
            string diskFor9 = DiskWith("NINE", programOn9, "nine.d64");

            using C128Machine c128 = C128TestSupport.BuildBootMachine();
            c128.Cpu.TurboMode = true;
            IIecBusMachine iec = c128;

            // 8502 first and no reset at the attach: the drives go in before the machine has run.
            c128.RealRomDriveAttach.StartWithZ80 = false;
            c128.RealRomDriveAttach.ResetMachine = false;
            Assert.That(iec.AttachIecDevice(8, IecDeviceFactory.KindLle1571), Is.True, "1571 on device 8");
            Assert.That(iec.AttachIecDevice(9, IecDeviceFactory.KindLle1571), Is.True, "1571 on device 9");
            Assert.That(c128.MountDrive(0, diskFor8), Is.True, "disk into device 8");
            Assert.That(c128.MountDrive(1, diskFor9), Is.True, "disk into device 9");
            ((ILleFastSerialDrive)c128.RealRomDrive(0)!).Cia.OnSdrWrite += CountByteFrom8;
            ((ILleFastSerialDrive)c128.RealRomDrive(1)!).Cia.OnSdrWrite += CountByteFrom9;

            // To the BASIC prompt, and the drives' ROMs past their start-up.
            for (int i = 0; i < 80; i++)
            {
                c128.Run(100_000);
            }

            LoadAndCheck(c128, "LOAD\"EIGHT\",8,1", programOn8, "both drives attached, LOAD from 8");
            Assert.That(_sentBy8, Is.GreaterThanOrEqualTo(ProgramLength), "fast bytes from the drive on 8, both attached");

            LoadAndCheck(c128, "LOAD\"NINE\",9,1", programOn9, "both drives attached, LOAD from 9");
            Assert.That(_sentBy9, Is.GreaterThanOrEqualTo(ProgramLength), "fast bytes from the drive on 9, both attached");

            Assert.That(iec.DetachIecDevice(9), Is.True, "detach device 9");
            Assert.Multiple(() =>
            {
                Assert.That(c128.KernalTrapEnabled, Is.False, "the KERNAL trap stays off: the 1571 on 8 is still there");
                Assert.That(c128.BurstFastSerialInputsEnabled, Is.True, "fast serial stays wired on the machine");
                Assert.That(c128.BurstReceiveWholeByte, Is.True);
                Assert.That(c128.BurstLleDrive, Is.SameAs(c128.RealRomDrive(0)), "the drive on 8 is still a wired fast drive");
            });

            // The program is wiped from memory, so the bytes checked next come from the new LOAD.
            for (int i = 0; i < ProgramLength; i++)
            {
                c128.Poke((uint)(0x2000 + i), 0);
            }
            // The last LOAD is recorded by the serial bus trace: the fast bytes do not go over
            // the lines the trace watches, the machine tells the trace of each one.
            IBusTraceSource trace = c128.IecBus.GetBusTrace("IEC", null);
            trace.SetTracing(true);
            LoadAndCheck(c128, "LOAD\"EIGHT\",8,1", programOn8, "after detaching 9, LOAD from 8");
            Assert.That(_sentBy8, Is.GreaterThanOrEqualTo(ProgramLength), "fast bytes from the drive on 8 after 9 was detached");

            IReadOnlyList<BusTransfer> transfers = ((IBusTransferSource)trace).Transfers;
            BusTransfer? load = null;
            for (int i = 0; i < transfers.Count; i++)
            {
                if (transfers[i].How == "fast serial")
                {
                    load = transfers[i];
                }
            }
            Assert.That(load, Is.Not.Null, "the bus trace holds a transfer made with fast serial; it holds " + transfers.Count + " transfers");
            Assert.That(load!.Member, Is.EqualTo(8), "the fast transfer is with the drive on 8");
            Assert.That(load.BytesFromDevice, Is.EqualTo((long)programOn8.Length), "the transfer holds the file's bytes: load address and program");
        }

        // ── Private methods ──

        private void CountByteFrom8(byte data)
        {
            _sentBy8++;
        }

        private void CountByteFrom9(byte data)
        {
            _sentBy9++;
        }

        // Types the LOAD line, runs until the program's last byte is in memory (or the time
        // is up), and requires every byte of the program in memory. The counts of fast bytes
        // start at zero before the line is typed.
        private void LoadAndCheck(C128Machine c128, string line, byte[] program, string when)
        {
            _sentBy8 = 0;
            _sentBy9 = 0;
            int loadAddress = program[0] | (program[1] << 8);
            uint lastAddress = (uint)(loadAddress + program.Length - 3);

            IMatrixKeyboardMachine keyboard = c128;
            for (int i = 0; i < line.Length; i++)
            {
                keyboard.QueueChar(line[i]);
            }
            keyboard.QueueChar('\r');

            // 100 million instructions at most: far more than a slow LOAD of three blocks needs.
            for (int i = 0; i < 1000; i++)
            {
                c128.Run(100_000);
                if (c128.Peek(lastAddress) == program[program.Length - 1] && c128.Peek((uint)loadAddress) == program[2])
                {
                    break;
                }
            }

            // Back to the prompt before the next line is typed.
            for (int i = 0; i < 40; i++)
            {
                c128.Run(100_000);
            }
            for (int i = 2; i < program.Length; i++)
            {
                if (c128.Peek((uint)(loadAddress + i - 2)) != program[i])
                {
                    Assert.Fail(when + ": memory at $" + (loadAddress + i - 2).ToString("X4") + " is not the program's byte " + i
                        + ". Fast bytes sent: by 8 " + _sentBy8 + ", by 9 " + _sentBy9 + ".");
                }
            }
        }

        // A program file: load address, then bytes that are never zero and differ by seed.
        private static byte[] Program(int loadAddress, int seed)
        {
            byte[] program = new byte[ProgramLength + 2];
            program[0] = (byte)(loadAddress & 0xFF);
            program[1] = (byte)(loadAddress >> 8);
            for (int i = 2; i < program.Length; i++)
            {
                program[i] = (byte)(1 + ((i * 7 + seed) % 255));
            }
            return program;
        }

        // Makes a 35-track disk image file in the test's folder with one program on it.
        private string DiskWith(string name, byte[] program, string fileName)
        {
            string path = Path.Combine(_folder, fileName);
            CbmDiskImage disk = new CbmDiskImage(BlankCbmDisk.Build35());
            Assert.That(disk.WriteFile(name, program), Is.True, "the program fits on the empty disk");
            File.WriteAllBytes(path, disk.CopyBytes());
            return path;
        }
    }
}
