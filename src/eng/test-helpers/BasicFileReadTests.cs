//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Files read by a BASIC program with GET# and INPUT#. The C64 and the C128 run the same tests: each
// test project takes this file and BlankCbmDisk.cs in with a Compile line and adds its own machine.

#nullable enable

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Devices.IEC.Tests;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// GET# and INPUT# in BASIC give every byte of a file once and in order, from each built-in drive
    /// and from a PC folder, with the fast LOAD on and off.
    /// </summary>
    /// <remarks>
    /// BASIC addresses the drive anew for each GET#, so a drive that counts a byte as read before the
    /// computer took it loses bytes here and nowhere in LOAD. The program puts what it read in memory,
    /// and the test compares all of it with the file.
    /// </remarks>
    /// <typeparam name="TMachine">The computer.</typeparam>
    public abstract class BasicFileReadTests<TMachine>
        where TMachine : MachineBase, IMatrixKeyboardMachine, IScreenTextMachine, IIecBusMachine, IIecTransportMachine, IDisposable
    {
        private const int Slice = 20_000;

        // Ten minutes of computer time; the longest program here is far shorter.
        private const long TickLimit = 600L * 985_248;

        // More than three disk blocks (254 bytes each), with every byte value in it, also zero.
        private const int LengthOne = 1000;
        private const int LengthTwo = 700;

        // The mixed file: lines for INPUT#, each followed by bytes of any value for GET#.
        private const int Records = 40;
        private const int BytesAfterLine = 5;

        // After the two files: the program's end mark, then the counts of bytes, low and high.
        private const int EndMark = LengthOne + LengthTwo;
        private const int Counts = EndMark + 1;

        private string _folder = string.Empty;

        /// <summary>Which files the program reads, and how.</summary>
        public enum Reading
        {
            /// <summary>One file with GET#.</summary>
            OneFile,

            /// <summary>Two open files with GET#, a byte from each in turn.</summary>
            TwoFiles,

            /// <summary>INPUT# and GET# on one file, with a second open file read in between.</summary>
            InputAndGet,
        }

        /// <summary>First address of the free memory the program puts the bytes in.</summary>
        protected abstract int Buffer { get; }

        /// <summary>Makes the folder for the disk.</summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "basicread_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_folder);
        }

        /// <summary>Removes the folder.</summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, true);
        }

        /// <summary>The bytes the program read are the bytes of the files.</summary>
        /// <param name="kind">The drive.</param>
        /// <param name="mode">Fast LOAD on or off.</param>
        /// <param name="reading">Which files the program reads, and how.</param>
        [Test]
        public void EveryByteOfTheFile_IsReadOnce(
            [Values(IecDeviceFactory.Kind1541, IecDeviceFactory.Kind1571, IecDeviceFactory.Kind1581, IecDeviceFactory.KindDir)] string kind,
            [Values] IecTransportMode mode,
            [Values] Reading reading)
        {
            byte[] one = reading == Reading.InputAndGet ? LinesAndBytes() : Bytes(LengthOne, 7);
            byte[] two = reading == Reading.InputAndGet ? Bytes(Records, 11) : Bytes(LengthTwo, 11);
            string disk = MakeDisk(kind, one, two);

            using TMachine machine = BuildMachine();
            IIecTransportMachine transport = machine;
            transport.IecTransportMode = mode;
            WaitForReady(machine);
            Assert.That(((IIecBusMachine)machine).AttachIecDevice(8, kind), Is.True, "the drive is attached");
            Assert.That(Mount(machine, disk), Is.True, "the disk is in the drive");
            Assert.That(transport.IecTransportMode, Is.EqualTo(mode), "the mode under test");

            Type(machine, Program(reading) + "POKE" + (Buffer + EndMark) + ",0\rRUN\r");
            WaitForEndMark(machine);

            CheckFile(machine, "file ONE", one, 0, Counts);
            if (reading != Reading.OneFile)
            {
                CheckFile(machine, "file TWO", two, LengthOne, Counts + 2);
            }
        }

        /// <summary>Builds the computer with its real ROMs.</summary>
        /// <returns>The computer, switched on.</returns>
        protected abstract TMachine BuildMachine();

        /// <summary>Reads a byte of memory as the program sees it.</summary>
        /// <param name="machine">The computer.</param>
        /// <param name="address">The address.</param>
        /// <returns>The byte.</returns>
        protected abstract byte Peek(TMachine machine, int address);

        /// <summary>Puts a disk image or a folder in the drive on device 8.</summary>
        /// <param name="machine">The computer.</param>
        /// <param name="path">The image or the folder.</param>
        /// <returns><c>true</c> when it is in.</returns>
        protected abstract bool Mount(TMachine machine, string path);

        // B: the buffer; N and M: bytes read of file ONE and file TWO; S and T: their status, which is
        // not zero after the last byte. GET# gives an empty string for a zero byte, hence CHR$(0).
        private string Program(Reading reading)
        {
            string start = "NEW\r10 B=" + Buffer + ":C=B+" + LengthOne + ":Z$=CHR$(0):OPEN2,8,2,\"ONE,S,R\"\r";
            string end = "90 CLOSE2:CLOSE3:X=B+" + Counts + ":H=INT(N/256):POKEX,N-H*256:POKEX+1,H\r"
                + "95 H=INT(M/256):POKEX+2,M-H*256:POKEX+3,H:POKEX-1,1\r";
            const string openTwo = "15 OPEN3,8,3,\"TWO,S,R\"\r";
            switch (reading)
            {
                case Reading.OneFile:
                    return start + "20 GET#2,A$:S=ST:POKEB+N,ASC(A$+Z$):N=N+1:IFS=0THEN20\r" + end;
                case Reading.TwoFiles:
                    return start + openTwo
                        + "20 IFS=0THENGET#2,A$:S=ST:POKEB+N,ASC(A$+Z$):N=N+1\r"
                        + "30 IFT=0THENGET#3,A$:T=ST:POKEC+M,ASC(A$+Z$):M=M+1\r"
                        + "40 IFS=0ORT=0THEN20\r" + end;
                default:
                    return start + openTwo
                        + "20 INPUT#2,L$:FORI=1TOLEN(L$):POKEB+N,ASC(MID$(L$,I)):N=N+1:NEXT\r"
                        + "30 POKEB+N,13:N=N+1:GET#3,A$:POKEC+M,ASC(A$+Z$):M=M+1\r"
                        + "40 FORI=1TO" + BytesAfterLine + ":GET#2,A$:S=ST:POKEB+N,ASC(A$+Z$):N=N+1:NEXT\r"
                        + "50 IFS=0THEN20\r" + end;
            }
        }

        // Neighbours differ, so a lost, doubled or swapped byte shows.
        private static byte[] Bytes(int length, int step)
        {
            byte[] bytes = new byte[length];
            for (int i = 0; i < length; i++)
            {
                bytes[i] = (byte)(i * step + i / 256);
            }
            return bytes;
        }

        private static byte[] LinesAndBytes()
        {
            byte[] bytes = Bytes(BytesAfterLine * Records, 13);
            using MemoryStream file = new MemoryStream();
            for (int i = 0; i < Records; i++)
            {
                // Lines of different lengths, so the block ends fall at different places in a line.
                file.Write(Encoding.ASCII.GetBytes("LINE " + (100 + i) + new string('X', i % 7) + "\r"));
                file.Write(bytes, i * BytesAfterLine, BytesAfterLine);
            }
            return file.ToArray();
        }

        private string MakeDisk(string kind, byte[] one, byte[] two)
        {
            if (kind == IecDeviceFactory.KindDir)
            {
                WriteFiles(new FolderDiskImage(_folder), one, two);
                return _folder;
            }
            if (kind == IecDeviceFactory.Kind1581)
            {
                byte[] disk = D81PhysicalDisk.NewFormattedImage("RETROCORE", "RC");
                WriteFiles(new D81DiskImage(disk), one, two);
                return Save("test.d81", disk);
            }
            bool twoSides = kind == IecDeviceFactory.Kind1571;
            byte[] image = twoSides ? BlankCbmDisk.Build70() : BlankCbmDisk.Build35();
            WriteFiles(new CbmDiskImage(image), one, two);
            return Save(twoSides ? "test.d71" : "test.d64", image);
        }

        private static void WriteFiles(IWritableDiskImage disk, byte[] one, byte[] two)
        {
            Assert.That(disk.WriteFile("ONE", one, CbmFileType.SEQ), Is.True, "ONE is on the disk");
            Assert.That(disk.WriteFile("TWO", two, CbmFileType.SEQ), Is.True, "TWO is on the disk");
        }

        private string Save(string name, byte[] image)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, image);
            return path;
        }

        private static void Type(TMachine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                ((IMatrixKeyboardMachine)machine).QueueChar(text[i]);
            }
        }

        private static string Screen(TMachine machine) => string.Join("\n", machine.ReadScreenText());

        private static void WaitForReady(TMachine machine)
        {
            long limit = machine.DeviceScheduler!.CurrentTick + TickLimit;
            while (!Screen(machine).Contains("READY.", StringComparison.OrdinalIgnoreCase))
            {
                Assert.That(machine.DeviceScheduler!.CurrentTick, Is.LessThan(limit), "no READY. on the screen:\n" + Screen(machine));
                machine.Run(Slice);
            }
        }

        // The mark is cleared by the typed line before RUN; until then memory may hold anything.
        private void WaitForEndMark(TMachine machine)
        {
            long limit = machine.DeviceScheduler!.CurrentTick + TickLimit;
            bool cleared = false;
            while (true)
            {
                byte mark = Peek(machine, Buffer + EndMark);
                if (cleared && mark == 1)
                {
                    return;
                }
                cleared |= mark == 0 && Screen(machine).Contains("RUN", StringComparison.OrdinalIgnoreCase);
                string screen = Screen(machine);
                Assert.That(screen, Does.Not.Contain("ERROR").IgnoreCase, "BASIC reports an error");
                Assert.That(machine.DeviceScheduler!.CurrentTick, Is.LessThan(limit), "the program does not end:\n" + screen);
                machine.Run(Slice);
            }
        }

        private void CheckFile(TMachine machine, string name, byte[] wanted, int offset, int countAt)
        {
            int count = Peek(machine, Buffer + countAt) + 256 * Peek(machine, Buffer + countAt + 1);
            byte[] read = new byte[wanted.Length];
            for (int i = 0; i < read.Length; i++)
            {
                read[i] = Peek(machine, Buffer + offset + i);
            }
            Assert.That(count, Is.EqualTo(wanted.Length), name + ": bytes read until the status said the end");
            Assert.That(read, Is.EqualTo(wanted), name + ": the bytes read");
        }
    }
}
