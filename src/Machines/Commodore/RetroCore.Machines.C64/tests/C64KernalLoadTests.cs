//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Storage;
using RetroCore.Devices.IEC;
using RetroCore.Machines.Base;
using RetroCore.Machines.C64;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Phase 2 of the C64 loading plan: the KERNAL <c>LOAD</c> ($FFD5) trap that
    /// serves <c>LOAD"name",8</c> / <c>LOAD"$",8</c> straight from the HLE drive.
    /// </summary>
    /// <remarks>
    /// The trap fires before any opcode is fetched, so most of these tests run
    /// without ROMs: they drive the $FFD5 entry directly (registers + zero page +
    /// stack as the real KERNAL call would have them) and assert the loaded image,
    /// the returned end pointers, and the emulated RTS. One end-to-end test boots
    /// the genuine KERNAL and issues a real <c>LOAD</c> from BASIC; it fails
    /// when the ROMs are not installed.
    /// </remarks>
    [TestFixture]
    public class C64KernalLoadTests
    {
        // KERNAL zero-page the trap consumes.
        private const uint ZpStatus = 0x90;
        private const uint ZpLoadEnd = 0xAE;       // end-of-load pointer (lo/hi)
        private const uint ZpFileNameLen = 0xB7;
        private const uint ZpSecondaryAddr = 0xB9;
        private const uint ZpDeviceNumber = 0xBA;
        private const uint ZpFileNamePtr = 0xBB;   // lo/hi
        private const uint FileNameBuffer = 0x0200;

        // Drive the machine to the $FFD5 LOAD entry with the given filename, secondary
        // address and (for relocating loads) requested X/Y address, then execute the
        // single trapped step. Mounts the folder into the unit for the requested device
        // (8→0, 9→1, ...). Returns the booted machine for assertions. With traceOn the
        // serial bus trace records from before the trap on.
        private static C64Machine InvokeLoadTrap(string folder, string petsciiName, int secondary, ushort requestedAddr, int device = 8, bool traceOn = false)
        {
            C64Machine c64 = new C64Machine();        // no ROMs needed — the trap pre-empts the fetch
            if (traceOn)
            {
                Trace(c64).SetTracing(true);
            }
            if (device != 8)
            {
                // A new C64 has a drive on 8 only (C64Machine.DrivesAtStart).
                Assert.That(((IIecBusMachine)c64).AttachIecDevice(device, IecDeviceFactory.Kind1541), Is.True, "a drive on " + device);
            }
            c64.MountDrive(device - 8, folder);

            // Consume the power-on RESET that the constructor queued, so the next
            // ExecuteOne lands on our hand-placed $FFD5.
            c64.Run(1);

            // Filename into the input buffer + FNADR/FNLEN.
            for (int i = 0; i < petsciiName.Length; i++)
            {
                c64.Poke(FileNameBuffer + (uint)i, (byte)petsciiName[i]);
            }
            c64.Poke(ZpFileNameLen, (byte)petsciiName.Length);
            c64.Poke(ZpFileNamePtr, (byte)(FileNameBuffer & 0xFF));
            c64.Poke(ZpFileNamePtr + 1, (byte)(FileNameBuffer >> 8));
            c64.Poke(ZpDeviceNumber, (byte)device);
            c64.Poke(ZpSecondaryAddr, (byte)secondary);

            // Registers as the KERNAL LOAD entry expects: A = 0 (load, not verify),
            // X/Y = requested load address (used when secondary == 0).
            c64.Cpu.Registers.State.A = 0;
            c64.Cpu.Registers.State.X = (byte)(requestedAddr & 0xFF);
            c64.Cpu.Registers.State.Y = (byte)(requestedAddr >> 8);

            // A return address on the page-1 stack, as a JSR $FFD5 would have left it.
            // SP = $FB → the return bytes sit at $01FC (lo) / $01FD (hi); after the
            // trap's RTS, PC = stored + 1 = $1234.
            c64.Cpu.Registers.State.SP = 0xFB;
            c64.Poke(0x01FC, 0x33);
            c64.Poke(0x01FD, 0x12);

            c64.Cpu.Registers.State.PC = 0xFFD5;
            c64.Run(1);                                // fires the trap
            return c64;
        }

        // Drive the machine to the $FFD8 SAVE entry: mount the folder on the device,
        // place the bytes [start,end) in RAM, set the start pointer (ZP $FB/$FC) + the
        // filename + device, and fire the single trapped step. With traceOn the serial bus
        // trace records from before the trap on; with readOnly the folder is write protected.
        private static C64Machine InvokeSaveTrap(string folder, string petsciiName, ushort start, byte[] body, int device = 8, bool traceOn = false, bool readOnly = false)
        {
            C64Machine c64 = new C64Machine();
            if (traceOn)
            {
                Trace(c64).SetTracing(true);
            }
            if (readOnly)
            {
                Assert.That(((IStorageMountable)c64).MountFile("drive", device - 8, folder, readOnly: true), Is.True, "the folder mounts write protected");
            }
            else
            {
                c64.MountDrive(device - 8, folder);
            }
            c64.Run(1);                                // consume the power-on RESET

            for (int i = 0; i < body.Length; i++)
            {
                c64.Poke((uint)((start + i) & 0xFFFF), body[i]);
            }
            ushort end = (ushort)(start + body.Length);

            // Start-of-memory pointer in zero page $FB/$FC; A = its ZP address.
            c64.Poke(0x00FB, (byte)(start & 0xFF));
            c64.Poke(0x00FC, (byte)(start >> 8));

            for (int i = 0; i < petsciiName.Length; i++)
            {
                c64.Poke(FileNameBuffer + (uint)i, (byte)petsciiName[i]);
            }
            c64.Poke(ZpFileNameLen, (byte)petsciiName.Length);
            c64.Poke(ZpFileNamePtr, (byte)(FileNameBuffer & 0xFF));
            c64.Poke(ZpFileNamePtr + 1, (byte)(FileNameBuffer >> 8));
            c64.Poke(ZpDeviceNumber, (byte)device);

            c64.Cpu.Registers.State.A = 0xFB;          // ZP address of the start pointer
            c64.Cpu.Registers.State.X = (byte)(end & 0xFF);
            c64.Cpu.Registers.State.Y = (byte)(end >> 8);

            c64.Cpu.Registers.State.SP = 0xFB;
            c64.Poke(0x01FC, 0x33);
            c64.Poke(0x01FD, 0x12);

            c64.Cpu.Registers.State.PC = 0xFFD8;
            c64.Run(1);                                // fires the SAVE trap
            return c64;
        }

        // The machine's serial bus trace, and what it holds as transfers.
        private static IBusTraceSource Trace(C64Machine c64) => c64.IecBus.GetBusTrace("IEC", null);

        private static IReadOnlyList<BusTransfer> Transfers(C64Machine c64) => ((IBusTransferSource)Trace(c64)).Transfers;

        /// <summary>
        /// A LOAD the machine answers itself is in the serial bus trace, also when the file
        /// is not there: without the record the trace shows nothing at all for a LOAD that
        /// failed, as no bit moved on the bus.
        /// </summary>
        [Test]
        public void LoadTrap_IsInTheBusTrace_AlsoWhenTheFileIsMissing()
        {
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                C64Machine found = InvokeLoadTrap(folder, "TEST", secondary: 1, requestedAddr: 0x0000, traceOn: true);
                Assert.That(Transfers(found), Has.Count.EqualTo(1), "one transfer for the LOAD that worked");
                BusTransfer good = Transfers(found)[0];
                Assert.That((good.What, good.BytesFromDevice, good.Result, good.IsFailed),
                    Is.EqualTo(("LOAD \"TEST\" from drive 8", (long)(C64TestSupport.SentinelPrg.Length - 2), "OK", false)));

                C64Machine missing = InvokeLoadTrap(folder, "NOPE", secondary: 1, requestedAddr: 0x0000, traceOn: true);
                Assert.That(Transfers(missing), Has.Count.EqualTo(1), "one transfer for the LOAD of a file that is not there");
                BusTransfer bad = Transfers(missing)[0];
                Assert.That((bad.What, bad.Result, bad.IsFailed), Is.EqualTo(("LOAD \"NOPE\" from drive 8", "FILE NOT FOUND", true)));
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// A SAVE the machine answers itself is in the serial bus trace with the number of
        /// bytes saved, and a SAVE that is refused (write protected disk) is there as failed.
        /// </summary>
        [Test]
        public void SaveTrap_IsInTheBusTrace_AlsoWhenTheDiskRefusesIt()
        {
            string folder = Path.Combine(Path.GetTempPath(), "c64_save_" + Path.GetRandomFileName());
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                byte[] body = { 0x11, 0x22, 0x33, 0x44 };
                C64Machine saved = InvokeSaveTrap(folder, "MINE", start: 0xC000, body: body, traceOn: true);
                Assert.That(saved.Cpu.Registers.State.C, Is.False, "the SAVE worked");
                Assert.That(Transfers(saved), Has.Count.EqualTo(1), "one transfer for the SAVE that worked");
                BusTransfer good = Transfers(saved)[0];
                Assert.That((good.What, good.BytesToDevice, good.Result, good.IsFailed), Is.EqualTo(("SAVE \"MINE\" to drive 8", 4L, "OK", false)));

                C64Machine refused = InvokeSaveTrap(folder, "OTHER", start: 0xC000, body: body, traceOn: true, readOnly: true);
                Assert.That(refused.Cpu.Registers.State.C, Is.True, "the SAVE to a write protected disk is refused");
                Assert.That(Transfers(refused), Has.Count.EqualTo(1), "one transfer for the SAVE that was refused");
                BusTransfer bad = Transfers(refused)[0];
                Assert.That((bad.What, bad.Result, bad.IsFailed), Is.EqualTo(("SAVE \"OTHER\" to drive 8", "WRITE ERROR", true)));
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// <c>SAVE"name",8</c> writes RAM [start,end) (with the load-address header) to the
        /// folder-as-disk and RTSes back to the caller — all without ROMs.
        /// </summary>
        [Test]
        public void SaveTrap_NamedFile_WritesProgramToDisk()
        {
            string folder = Path.Combine(Path.GetTempPath(), "c64_save_" + Path.GetRandomFileName());
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                byte[] body = { 0x11, 0x22, 0x33, 0x44 };
                C64Machine c64 = InvokeSaveTrap(folder, "MYPROG", start: 0xC000, body: body);

                Assert.Multiple(() =>
                {
                    Assert.That(c64.Cpu.Registers.State.C, Is.False, "carry clear = success");
                    Assert.That(c64.Cpu.Registers.State.PC, Is.EqualTo(0x1234), "RTS returned to caller");
                    Assert.That(c64.Peek(ZpStatus), Is.EqualTo(0x00), "STATUS clear");

                    // The on-disk PRG = 2-byte load address ($C000) + the body.
                    string saved = Path.Combine(folder, "MYPROG.prg");
                    Assert.That(File.Exists(saved), Is.True, "file written to the folder");
                    byte[] onDisk = File.ReadAllBytes(saved);
                    Assert.That(onDisk, Is.EqualTo(new byte[] { 0x00, 0xC0, 0x11, 0x22, 0x33, 0x44 }));
                });
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The short cut takes the same names as the drive does over the bus: a name in use is
        /// refused and the old file stays, <c>@0:</c> replaces it, and <c>0:NAME</c> loads it.
        /// Before 2026-12-28 <c>SAVE"@0:MYPROG"</c> made a file called @0:MYPROG and a plain
        /// SAVE wrote over the old file.
        /// </summary>
        [Test]
        public void SaveTrap_NameInUseIsRefused_AndAtSignReplaces()
        {
            string folder = Path.Combine(Path.GetTempPath(), "c64_save_" + Path.GetRandomFileName());
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                InvokeSaveTrap(folder, "MYPROG", start: 0xC000, body: new byte[] { 1 });
                C64Machine again = InvokeSaveTrap(folder, "MYPROG", start: 0xC000, body: new byte[] { 2 });
                Assert.That(again.Cpu.Registers.State.C, Is.True, "the name is in use");
                Assert.That(again.Drive.Status, Is.EqualTo("63, FILE EXISTS,00,00"));
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "MYPROG.prg")), Is.EqualTo(new byte[] { 0x00, 0xC0, 1 }));

                C64Machine replaced = InvokeSaveTrap(folder, "@0:MYPROG", start: 0xC000, body: new byte[] { 3 });
                Assert.That(replaced.Cpu.Registers.State.C, Is.False, "replaced");
                Assert.That(System.IO.Directory.GetFiles(folder), Has.Length.EqualTo(1), "one file, not a second one");
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "MYPROG.prg")), Is.EqualTo(new byte[] { 0x00, 0xC0, 3 }));

                C64Machine loaded = InvokeLoadTrap(folder, "0:MYPROG", secondary: 1, requestedAddr: 0x0801);
                Assert.That(loaded.Cpu.Registers.State.C, Is.False, "LOAD\"0:MYPROG\"");
                Assert.That(loaded.Peek(0xC000), Is.EqualTo(3));
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The disk commands as people type them in BASIC, over the serial bus with the real
        /// KERNAL: rename, copy and scratch.
        /// </summary>
        [Test]
        public void DiskCommandsFromBasic_WorkOnTheDisk()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                c64.MountDrive(folder);
                C64TestSupport.TypeCommand(c64, "OPEN15,8,15,\"R:ONE=TEST\":PRINT#15,\"C:TWO=ONE\"\r");
                C64TestSupport.TypeCommand(c64, "PRINT#15,\"S:ONE\":CLOSE15\r");

                string[] files = System.IO.Directory.GetFiles(folder);
                Assert.That(files, Is.EqualTo(new string[] { Path.Combine(folder, "TWO.prg") }));
                Assert.That(File.ReadAllBytes(files[0]), Is.EqualTo(C64TestSupport.SentinelPrg));
                Assert.That(c64.Drive.Status, Is.EqualTo("01, FILES SCRATCHED,01,00"));
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        /// <summary>SAVE to a non-disk device (tape) falls through to the real KERNAL.</summary>
        [Test]
        public void SaveTrap_NonDiskDevice_FallsThrough()
        {
            string folder = Path.Combine(Path.GetTempPath(), "c64_save_" + Path.GetRandomFileName());
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                // Device 1 = tape. The trap must decline (PC stays at $FFD8, not the RTS target).
                C64Machine c64 = InvokeSaveTrap(folder, "X", start: 0xC000, body: new byte[] { 1 }, device: 1);
                Assert.That(c64.Cpu.Registers.State.PC, Is.Not.EqualTo(0x1234),
                    "non-disk SAVE is not fast-pathed");
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// <c>LOAD"name",8,1</c> loads the file to its own address ($C000), sets the
        /// end pointers, and RTSes back to the caller — all without ROMs.
        /// </summary>
        [Test]
        public void LoadTrap_NamedFile_SecondaryOne_LoadsToOwnAddress()
        {
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                C64Machine c64 = InvokeLoadTrap(folder, "TEST", secondary: 1, requestedAddr: 0x0000);

                Assert.Multiple(() =>
                {
                    // Body landed at the file's own address.
                    Assert.That(c64.Peek(0xC000), Is.EqualTo(0xAA), "byte 0");
                    Assert.That(c64.Peek(0xC001), Is.EqualTo(0xBB), "byte 1");
                    Assert.That(c64.Peek(0xC002), Is.EqualTo(0xCC), "byte 2");

                    // End pointer = $C000 + 3 = $C003, in $AE/$AF and X/Y.
                    Assert.That(c64.Peek(ZpLoadEnd), Is.EqualTo(0x03), "end lo");
                    Assert.That(c64.Peek(ZpLoadEnd + 1), Is.EqualTo(0xC0), "end hi");
                    Assert.That(c64.Cpu.Registers.State.X, Is.EqualTo(0x03), "X = end lo");
                    Assert.That(c64.Cpu.Registers.State.Y, Is.EqualTo(0xC0), "Y = end hi");

                    // Success + correct RTS.
                    Assert.That(c64.Cpu.Registers.State.C, Is.False, "carry clear = success");
                    Assert.That(c64.Cpu.Registers.State.PC, Is.EqualTo(0x1234), "RTS returned to caller");
                    Assert.That(c64.Cpu.Registers.State.SP, Is.EqualTo(0xFD), "stack unwound");
                    Assert.That(c64.Peek(ZpStatus), Is.EqualTo(0x40), "end of file, as the KERNAL leaves it (see FastLoad_LeavesBehindWhatTheRealLoadDoes)");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// <c>LOAD"name",8</c> (secondary 0) relocates the body to the caller's
        /// requested address rather than the file's own.
        /// </summary>
        [Test]
        public void LoadTrap_NamedFile_SecondaryZero_RelocatesToRequestedAddress()
        {
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                C64Machine c64 = InvokeLoadTrap(folder, "TEST", secondary: 0, requestedAddr: 0x0801);

                Assert.Multiple(() =>
                {
                    Assert.That(c64.Peek(0x0801), Is.EqualTo(0xAA), "relocated byte 0");
                    Assert.That(c64.Peek(0x0802), Is.EqualTo(0xBB), "relocated byte 1");
                    Assert.That(c64.Peek(0x0803), Is.EqualTo(0xCC), "relocated byte 2");
                    Assert.That(c64.Peek(ZpLoadEnd), Is.EqualTo(0x04), "end lo = $0804");
                    Assert.That(c64.Peek(ZpLoadEnd + 1), Is.EqualTo(0x08), "end hi");
                    Assert.That(c64.Cpu.Registers.State.C, Is.False, "success");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// <c>LOAD"$",8</c> relocates the directory program to the requested address
        /// (BASIC start), matching what <see cref="C64Machine.Drive"/> would build.
        /// </summary>
        [Test]
        public void LoadTrap_Directory_LoadsDirectoryProgram()
        {
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                C64Machine c64 = InvokeLoadTrap(folder, "$", secondary: 0, requestedAddr: 0x0801);

                byte[] dir = c64.Drive.GetDirectoryProgram();
                Assert.That(dir.Length, Is.GreaterThan(2), "directory program built");

                // Body (past the 2-byte $0401 header) must match RAM from $0801.
                for (int i = 2; i < dir.Length; i++)
                {
                    uint addr = (uint)(0x0801 + (i - 2));
                    Assert.That(c64.Peek(addr), Is.EqualTo(dir[i]), $"dir byte at ${addr:X4}");
                }
                Assert.That(c64.Cpu.Registers.State.C, Is.False, "success");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>A missing file returns the KERNAL FILE NOT FOUND error (carry set, A = 4).</summary>
        [Test]
        public void LoadTrap_MissingFile_ReturnsFileNotFound()
        {
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                C64Machine c64 = InvokeLoadTrap(folder, "NOPE", secondary: 1, requestedAddr: 0x0000);

                Assert.Multiple(() =>
                {
                    Assert.That(c64.Cpu.Registers.State.C, Is.True, "carry set = error");
                    Assert.That(c64.Cpu.Registers.State.A, Is.EqualTo(4), "A = FILE NOT FOUND");
                    Assert.That(c64.Cpu.Registers.State.PC, Is.EqualTo(0x1234), "still RTSes to the caller");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>The trap declines for a non-disk device (tape = 1), so the real KERNAL runs.</summary>
        [Test]
        public void LoadTrap_NonDiskDevice_DeclinesAndDoesNotLoad()
        {
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                C64Machine c64 = new C64Machine();
                c64.MountDrive(folder);
                c64.Run(1);                            // consume RESET

                c64.Poke(ZpDeviceNumber, 1);           // tape, not disk
                c64.Cpu.Registers.State.A = 0;
                c64.Cpu.Registers.State.PC = 0xFFD5;

                // With no ROM the $FFD5 byte is an inert placeholder (00 = BRK); the
                // point is only that the trap did NOT load our file or RTS to $1234.
                c64.Cpu.Registers.State.SP = 0xFB;
                c64.Poke(0x01FC, 0x33);
                c64.Poke(0x01FD, 0x12);
                c64.Run(1);

                Assert.That(c64.Peek(0xC000), Is.Not.EqualTo(0xAA),
                    "tape device must not be served by the disk trap");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// End-to-end with the genuine KERNAL: boot to READY, mount a host folder,
        /// and type <c>LOAD"TEST",8,1</c> + RETURN. The KERNAL's <c>JSR $FFD5</c> hits
        /// the trap, which loads the file to its own address ($C000); the sentinel is
        /// then read back. Fails when the ROMs are not in the C64 ROM folder.
        /// </summary>
        [Test]
        public void LoadFromBasic_RealKernal_LoadsFileToOwnAddress()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                c64.MountDrive(folder);

                // Boot well past the READY prompt so the editor is in its input loop.
                for (int i = 0; i < 40; i++)
                {
                    c64.Run(100_000);
                }

                // Type the LOAD command through the keyboard matrix.
                IMatrixKeyboardMachine kb = c64;
                const string command = "LOAD\"TEST\",8,1\r";
                for (int i = 0; i < command.Length; i++)
                {
                    kb.QueueChar(command[i]);
                }

                // Let the editor drain the queue, execute LOAD, and hit the trap.
                for (int i = 0; i < 80; i++)
                {
                    c64.Run(100_000);
                    if (c64.Peek(0xC000) == 0xAA && c64.Peek(0xC002) == 0xCC)
                    {
                        Assert.Pass("BASIC LOAD reached the trap and loaded the file.");
                        return;
                    }
                }

                Assert.Multiple(() =>
                {
                    Assert.That(c64.Peek(0xC000), Is.EqualTo(0xAA), "sentinel byte 0 loaded by BASIC LOAD");
                    Assert.That(c64.Peek(0xC002), Is.EqualTo(0xCC), "sentinel byte 2 loaded by BASIC LOAD");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // Scan a memory range for an ASCII/PETSCII substring (uppercase letters share
        // the same code in PETSCII), returning the start address or -1.
        private static int FindAscii(C64Machine c64, int from, int to, string text)
        {
            for (int baseAddr = from; baseAddr <= to - text.Length; baseAddr++)
            {
                bool match = true;
                for (int j = 0; j < text.Length; j++)
                {
                    if (c64.Peek((uint)(baseAddr + j)) != (byte)text[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                {
                    return baseAddr;
                }
            }
            return -1;
        }

        // Boot to READY and type a command (+ RETURN) through the keyboard matrix.
        private static void TypeCommand(C64Machine c64, string command)
        {
            for (int i = 0; i < 40; i++)
            {
                c64.Run(100_000);
            }
            IMatrixKeyboardMachine kb = c64;
            for (int i = 0; i < command.Length; i++)
            {
                kb.QueueChar(command[i]);
            }
            for (int i = 0; i < 60; i++)
            {
                c64.Run(100_000);
            }
        }

        /// <summary>
        /// <c>LOAD"$",8</c> (no secondary) relocates the directory into the BASIC area
        /// at $0801 so it is LISTable — the "BLOCKS FREE." footer appears there, and
        /// NOT in screen RAM. Fails without ROMs.
        /// </summary>
        [Test]
        public void LoadDirectoryFromBasic_SecondaryZero_IsListable()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                c64.MountDrive(folder);
                C64TestSupport.TypeCommand(c64, "LOAD\"$\",8\r");

                int inBasic = C64TestSupport.FindAscii(c64, 0x0801, 0x0C00, "BLOCKS FREE");
                Assert.That(inBasic, Is.GreaterThanOrEqualTo(0),
                    "the directory should be relocated into the LISTable BASIC area at $0801+");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// <c>LOAD"$",8,1</c> (secondary 1) loads the directory at its OWN address
        /// $0401 — which is screen RAM — exactly as on real hardware. The directory
        /// text lands in the screen page, not the BASIC area, so LIST shows nothing.
        /// This documents the well-known C64 footgun rather than a bug.
        /// </summary>
        [Test]
        public void LoadDirectoryFromBasic_SecondaryOne_LandsInScreenRam_AuthenticFootgun()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                c64.MountDrive(folder);
                C64TestSupport.TypeCommand(c64, "LOAD\"$\",8,1\r");

                // The directory's own load address is $0401 (screen RAM $0400-$07E7):
                // the listing text lands there, and the BASIC area stays empty.
                int inScreen = C64TestSupport.FindAscii(c64, 0x0400, 0x07E8, "BLOCKS FREE");
                int inBasic = C64TestSupport.FindAscii(c64, 0x0801, 0x0C00, "BLOCKS FREE");
                Assert.Multiple(() =>
                {
                    Assert.That(inScreen, Is.GreaterThanOrEqualTo(0),
                        "LOAD\"$\",8,1 dumps the directory into screen RAM (authentic)");
                    Assert.That(inBasic, Is.EqualTo(-1),
                        "nothing reaches the BASIC area, so LIST is empty (authentic)");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// Phase 3 done-gate: with the KERNAL LOAD trap DISABLED, <c>LOAD"TEST",8,1</c>
        /// loads the file purely over the bit-level IEC serial bus (CIA2 ↔ IECBus ↔ the
        /// drive's serial FSM) — the real KERNAL bit-bangs CLK/DATA/ATN and the drive's
        /// Butterfield handshake answers it. Proves HLE-over-the-real-bus.
        /// </summary>
        [Test]
        public void LoadOverBus_TrapDisabled_RealKernal_LoadsFile()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            c64.KernalTrapEnabled = false;       // force the authentic serial path

            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                c64.MountDrive(folder);

                for (int i = 0; i < 40; i++)
                {
                    c64.Run(100_000);
                }

                IMatrixKeyboardMachine kb = c64;
                const string command = "LOAD\"TEST\",8,1\r";
                for (int i = 0; i < command.Length; i++)
                {
                    kb.QueueChar(command[i]);
                }

                // Bit-banged serial is far slower than the trap — give it room.
                for (int i = 0; i < 300; i++)
                {
                    c64.Run(100_000);
                    if (c64.Peek(0xC000) == 0xAA && c64.Peek(0xC002) == 0xCC)
                    {
                        Assert.Pass("LOAD completed over the bit-level IEC serial bus.");
                        return;
                    }
                }

                Assert.That(c64.Peek(0xC000), Is.EqualTo(0xAA),
                    "the file should have loaded over the serial bus");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The fast LOAD leaves the chips and the KERNAL's own memory as the LOAD over the serial bus
        /// does: the status that BASIC shows as ST, the secondary address, the timer the KERNAL times
        /// the bus with, and the serial lines let go.
        /// </summary>
        [Test]
        public void FastLoad_LeavesBehindWhatTheRealLoadDoes()
        {
            uint[] places = { ZpStatus, ZpSecondaryAddr, ZpLoadEnd, ZpLoadEnd + 1, 0xDC06, 0xDC07, 0xDC0F, 0xDD00, 0xDD02 };
            string dir = C64TestSupport.MakeFolderWithFile("GAME.prg", new byte[] { 0x01, 0x08, 0x0B, 0x08, 0x0A, 0x00, 0x99, 0x00, 0x00, 0x00 });
            try
            {
                byte[][] left = new byte[2][];
                for (int way = 0; way < 2; way++)
                {
                    C64Machine c64 = C64TestSupport.BuildBootMachine();
                    c64.Cpu.TurboMode = true;
                    c64.KernalTrapEnabled = way == 0;
                    Assert.That(c64.MountDrive(dir), Is.True);
                    C64TestSupport.TypeCommand(c64, "LOAD\"GAME\",8\r");
                    Assert.That(c64.Peek(0x0805), Is.EqualTo(0x99), "the program is in memory");
                    left[way] = new byte[places.Length];
                    for (int i = 0; i < places.Length; i++) left[way][i] = c64.Peek(places[i]);
                }
                Assert.That(left[1][0], Is.EqualTo(0x40), "the real LOAD ends with ST = 64, end of file");
                Assert.That(left[0], Is.EqualTo(left[1]), "$90, $B9, $AE, $AF, $DC06, $DC07, $DC0F, $DD00, $DD02");
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>The drive is reachable as the "drive" storage slot and mounts a folder.</summary>
        [Test]
        public void StorageMountable_ExposesDriveSlot()
        {
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                C64Machine c64 = new C64Machine();
                IStorageMountable mountable = c64;

                Assert.That(mountable.GetStorageSlots(), Has.Count.EqualTo(1));
                Assert.That(mountable.GetStorageSlots()[0].MaxUnits, Is.EqualTo(4), "drives 8-11");
                Assert.That(mountable.MountFile("drive", 0, folder, false), Is.True, "folder mounts");
                Assert.That(mountable.IsMounted("drive", 0), Is.True);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// A second drive (device 9 = unit 1) loads independently of device 8: a file
        /// mounted only on device 9 loads when addressed as <c>,9</c>.
        /// </summary>
        [Test]
        public void LoadTrap_SecondDrive_Device9_LoadsFromUnitOne()
        {
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                C64Machine c64 = InvokeLoadTrap(folder, "TEST", secondary: 1, requestedAddr: 0x0000, device: 9);

                Assert.Multiple(() =>
                {
                    Assert.That(c64.DeviceNumberForUnit(1), Is.EqualTo(9), "unit 1 is device 9");
                    Assert.That(c64.Peek(0xC000), Is.EqualTo(0xAA), "loaded from device 9");
                    Assert.That(c64.Peek(0xC002), Is.EqualTo(0xCC));
                    Assert.That(c64.Cpu.Registers.State.C, Is.False, "success");

                    // Device 8 was never mounted → addressing it declines (no disk).
                    Assert.That(((IStorageMountable)c64).IsMounted("drive", 0), Is.False, "device 8 empty");
                    Assert.That(((IStorageMountable)c64).IsMounted("drive", 1), Is.True, "device 9 mounted");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
