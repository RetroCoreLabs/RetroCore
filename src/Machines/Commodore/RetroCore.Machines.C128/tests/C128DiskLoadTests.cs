//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Storage;
using RetroCore.Devices.IEC;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// C128 disk support: the KERNAL <c>LOAD</c> ($FFD5) trap that serves
    /// <c>LOAD"name",8</c> / <c>LOAD"$",8</c> straight from the HLE drive, plus the
    /// <see cref="IStorageMountable"/> drive slot — the exact same shared IEC stack the
    /// C64 uses (<c>Buses.IEC</c> + <c>Devices.IEC</c>), wired onto the C128's CIA2.
    /// </summary>
    /// <remarks>
    /// The C128 native KERNAL keeps the C64-compatible $FFD5 ABI (same jump-table entry
    /// and same zero page: $90/$B7/$B9/$BA/$BB/$AE), so the trap fires before any opcode
    /// is fetched and most of these tests run WITHOUT ROMs — they drive the $FFD5 entry
    /// directly (registers + zero page + stack as the real KERNAL call would have them)
    /// and assert the loaded image, the returned end pointers, and the emulated RTS.
    ///
    /// One end-to-end test boots the genuine C128 KERNAL and issues a real <c>LOAD</c>
    /// from BASIC; it fails when the ROMs are not installed.
    /// </remarks>
    [TestFixture]
    public class C128DiskLoadTests
    {
        // KERNAL zero page the trap consumes (C64-compatible on the C128).
        private const uint ZpStatus = 0x90;
        private const uint ZpLoadEnd = 0xAE;       // end-of-load pointer (lo/hi)
        private const uint ZpFileNameLen = 0xB7;
        private const uint ZpSecondaryAddr = 0xB9;
        private const uint ZpDeviceNumber = 0xBA;
        private const uint ZpFileNamePtr = 0xBB;   // lo/hi
        private const uint FileNameBuffer = 0x0B00; // a free RAM scratch page on the C128

        // The KERNAL's bank numbers for the data and for the file name of a LOAD or SAVE, as
        // SETBNK ($FF68) leaves them (C128Machine.ZpDataBank has the ROM addresses that read
        // them), and the MMU configuration register.
        private const uint ZpDataBank = 0xC6;
        private const uint ZpFileNameBank = 0xC7;
        private const uint MmuConfiguration = 0xFF00;

        // A tiny PRG image: load address $2000 followed by three sentinel bytes.
        // $2000 sits in the C128's low RAM ($0000-$3FFF), which is plain RAM in every
        // banking configuration — so a Peek reads back exactly what LOAD wrote (unlike
        // $C000, which is the KERNAL ROM region and reads the ROM body, not the RAM
        // underneath, while the MMU has the KERNAL banked in).
        private const uint SentinelAddress = 0x2000;
        private static readonly byte[] SentinelPrg = { 0x00, 0x20, 0xAA, 0xBB, 0xCC };

        // Creates a fresh temp folder containing a single file, and returns its path.
        private static string MakeFolderWithFile(string fileName, byte[] data)
        {
            string dir = Path.Combine(Path.GetTempPath(), "c128test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, fileName), data);
            return dir;
        }

        // Drive the machine to the $FFD5 LOAD entry with the given filename, secondary
        // address and (for relocating loads) requested X/Y address, then execute the
        // single trapped step. Mounts the folder for the requested device (8→0, 9→1, …).
        // With traceOn the serial bus trace records from before the trap on.
        private static C128Machine InvokeLoadTrap(string folder, string petsciiName, int secondary, ushort requestedAddr, int device = 8, bool traceOn = false)
        {
            C128Machine c128 = new C128Machine();     // no ROMs needed — the trap pre-empts the fetch
            if (traceOn)
            {
                Trace(c128).SetTracing(true);
            }
            if (device != 8)
            {
                // A new C128 has a drive on device 8 only; a test of another number adds it.
                Assert.That(((RetroCore.Abstractions.Iec.IIecBusMachine)c128).AttachIecDevice(device, IecDeviceFactory.Kind1541), Is.True, "a drive attaches on device " + device);
            }
            c128.MountDrive(device - 8, folder);

            // Consume the power-on RESET that the constructor queued, so the next
            // ExecuteOne lands on our hand-placed $FFD5.
            c128.Run(1);

            // Registers as the KERNAL LOAD entry expects: A = 0 (load, not verify),
            // X/Y = requested load address (used when secondary == 0).
            EnterKernal(c128, 0xFFD5, petsciiName, secondary, device, 0, requestedAddr);
            return c128;
        }

        // Drives the machine to the $FFD8 SAVE entry for the memory from start up to, not
        // with, end, and executes the single trapped step. The folder is mounted in device
        // 8, write protected when readOnly is set. The serial bus trace records from before
        // the trap on.
        private static C128Machine InvokeSaveTrap(string folder, string petsciiName, ushort start, ushort end, bool readOnly)
        {
            const byte startPointer = 0xFB;            // a free zero page pair
            C128Machine c128 = new C128Machine();
            Trace(c128).SetTracing(true);
            Assert.That(((RetroCore.Abstractions.Storage.IStorageMountable)c128).MountFile("drive", 0, folder, readOnly), Is.True, "the folder mounts in device 8");
            c128.Run(1);
            for (int address = start; address < end; address++)
            {
                c128.Poke((uint)address, (byte)(address * 3 + 1));
            }
            c128.Poke(startPointer, (byte)(start & 0xFF));
            c128.Poke(startPointer + 1, (byte)(start >> 8));

            // Registers as the KERNAL SAVE entry expects: A = the zero page address of the
            // start pointer, X/Y = the end address.
            EnterKernal(c128, 0xFFD8, petsciiName, 1, 8, startPointer, end);
            return c128;
        }

        // Puts a file name, device and secondary address where the KERNAL keeps them, the
        // registers as given, a return address on the stack, and executes the one step at
        // the KERNAL entry, which fires the trap there.
        private static void EnterKernal(C128Machine c128, ushort entry, string petsciiName, int secondary, int device, byte a, ushort xy)
        {
            // Filename into the input buffer + FNADR/FNLEN.
            for (int i = 0; i < petsciiName.Length; i++)
            {
                c128.Poke(FileNameBuffer + (uint)i, (byte)petsciiName[i]);
            }
            c128.Poke(ZpFileNameLen, (byte)petsciiName.Length);
            c128.Poke(ZpFileNamePtr, (byte)(FileNameBuffer & 0xFF));
            c128.Poke(ZpFileNamePtr + 1, (byte)(FileNameBuffer >> 8));
            c128.Poke(ZpDeviceNumber, (byte)device);
            c128.Poke(ZpSecondaryAddr, (byte)secondary);

            // Data and file name both in bank 0, as after SETBNK with A = 0 and X = 0.
            c128.Poke(ZpDataBank, 0);
            c128.Poke(ZpFileNameBank, 0);

            c128.Cpu.Registers.State.A = a;
            c128.Cpu.Registers.State.X = (byte)(xy & 0xFF);
            c128.Cpu.Registers.State.Y = (byte)(xy >> 8);

            // A return address on the page-1 stack, as a JSR to the entry would have left it.
            // SP = $FB → the return bytes sit at $01FC (lo) / $01FD (hi); after the
            // trap's RTS, PC = stored + 1 = $1234.
            c128.Cpu.Registers.State.SP = 0xFB;
            c128.Poke(0x01FC, 0x33);
            c128.Poke(0x01FD, 0x12);

            c128.Cpu.Registers.State.PC = entry;
            c128.Run(1);                               // fires the trap
        }

        // The machine's serial bus trace, and what it holds as transfers.
        private static IBusTraceSource Trace(C128Machine c128) => c128.IecBus.GetBusTrace("IEC", null);

        private static IReadOnlyList<BusTransfer> Transfers(C128Machine c128) => ((IBusTransferSource)Trace(c128)).Transfers;

        /// <summary>
        /// <c>LOAD"name",8,1</c> loads the file to its own address ($C000), sets the
        /// end pointers, and RTSes back to the caller — all without ROMs. This is the
        /// C128 disk LOAD gate: the shared IEC stack serves a file through the trap.
        /// </summary>
        [Test]
        public void LoadTrap_NamedFile_SecondaryOne_LoadsToOwnAddress()
        {
            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                C128Machine c128 = InvokeLoadTrap(folder, "TEST", secondary: 1, requestedAddr: 0x0000);

                Assert.Multiple(() =>
                {
                    // Body landed at the file's own address.
                    Assert.That(c128.Peek(SentinelAddress), Is.EqualTo(0xAA), "byte 0");
                    Assert.That(c128.Peek(SentinelAddress + 1), Is.EqualTo(0xBB), "byte 1");
                    Assert.That(c128.Peek(SentinelAddress + 2), Is.EqualTo(0xCC), "byte 2");

                    // End pointer = $2000 + 3 = $2003, in $AE/$AF and X/Y.
                    Assert.That(c128.Peek(ZpLoadEnd), Is.EqualTo(0x03), "end lo");
                    Assert.That(c128.Peek(ZpLoadEnd + 1), Is.EqualTo(0x20), "end hi");
                    Assert.That(c128.Cpu.Registers.State.X, Is.EqualTo(0x03), "X = end lo");
                    Assert.That(c128.Cpu.Registers.State.Y, Is.EqualTo(0x20), "Y = end hi");

                    // Success + correct RTS.
                    Assert.That(c128.Cpu.Registers.State.C, Is.False, "carry clear = success");
                    Assert.That(c128.Cpu.Registers.State.PC, Is.EqualTo(0x1234), "RTS returned to caller");
                    Assert.That(c128.Cpu.Registers.State.SP, Is.EqualTo(0xFD), "stack unwound");
                    Assert.That(c128.Peek(ZpStatus), Is.EqualTo(0x40), "STATUS says end of file, as after the KERNAL's own LOAD");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// <c>LOAD"$",8</c> relocates the directory program to the requested address,
        /// matching what <see cref="C128Machine.Drive"/> would build.
        /// </summary>
        [Test]
        public void LoadTrap_Directory_LoadsDirectoryProgram()
        {
            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                C128Machine c128 = InvokeLoadTrap(folder, "$", secondary: 0, requestedAddr: 0x1C01);

                byte[] dir = c128.Drive.GetDirectoryProgram();
                Assert.That(dir.Length, Is.GreaterThan(2), "directory program built");

                // Body (past the 2-byte header) must match RAM from $1C01.
                for (int i = 2; i < dir.Length; i++)
                {
                    uint addr = (uint)(0x1C01 + (i - 2));
                    Assert.That(c128.Peek(addr), Is.EqualTo(dir[i]), $"dir byte at ${addr:X4}");
                }
                Assert.That(c128.Cpu.Registers.State.C, Is.False, "success");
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
            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                C128Machine c128 = InvokeLoadTrap(folder, "NOPE", secondary: 1, requestedAddr: 0x0000);

                Assert.Multiple(() =>
                {
                    Assert.That(c128.Cpu.Registers.State.C, Is.True, "carry set = error");
                    Assert.That(c128.Cpu.Registers.State.A, Is.EqualTo(4), "A = FILE NOT FOUND");
                    Assert.That(c128.Cpu.Registers.State.PC, Is.EqualTo(0x1234), "still RTSes to the caller");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// A LOAD the machine answers itself is in the serial bus trace, also when the file
        /// is not there: without the record the trace shows nothing at all for a LOAD that
        /// failed, as no bit moved on the bus.
        /// </summary>
        [Test]
        public void LoadTrap_IsInTheBusTrace_AlsoWhenTheFileIsMissing()
        {
            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                C128Machine found = InvokeLoadTrap(folder, "TEST", secondary: 1, requestedAddr: 0x0000, traceOn: true);
                Assert.That(Transfers(found), Has.Count.EqualTo(1), "one transfer for the LOAD that worked");
                BusTransfer good = Transfers(found)[0];
                Assert.That((good.What, good.BytesFromDevice, good.Result, good.IsFailed),
                    Is.EqualTo(("LOAD \"TEST\" from drive 8", (long)(SentinelPrg.Length - 2), "OK", false)));

                C128Machine missing = InvokeLoadTrap(folder, "NOPE", secondary: 1, requestedAddr: 0x0000, traceOn: true);
                Assert.That(Transfers(missing), Has.Count.EqualTo(1), "one transfer for the LOAD of a file that is not there");
                BusTransfer bad = Transfers(missing)[0];
                Assert.That((bad.What, bad.Result, bad.IsFailed), Is.EqualTo(("LOAD \"NOPE\" from drive 8", "FILE NOT FOUND", true)));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// A SAVE the machine answers itself is in the serial bus trace with the number of
        /// bytes saved, and a SAVE that is refused (write protected disk) is there as failed.
        /// </summary>
        [Test]
        public void SaveTrap_IsInTheBusTrace_AlsoWhenTheDiskRefusesIt()
        {
            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                C128Machine saved = InvokeSaveTrap(folder, "MINE", 0x2000, 0x2010, readOnly: false);
                Assert.That(saved.Cpu.Registers.State.C, Is.False, "the SAVE worked");
                Assert.That(File.Exists(Path.Combine(folder, "MINE.prg")) || File.Exists(Path.Combine(folder, "MINE.PRG")), Is.True, "the file is in the folder");
                Assert.That(Transfers(saved), Has.Count.EqualTo(1), "one transfer for the SAVE that worked");
                BusTransfer good = Transfers(saved)[0];
                Assert.That((good.What, good.BytesToDevice, good.Result, good.IsFailed), Is.EqualTo(("SAVE \"MINE\" to drive 8", 16L, "OK", false)));

                C128Machine refused = InvokeSaveTrap(folder, "OTHER", 0x2000, 0x2010, readOnly: true);
                Assert.That(refused.Cpu.Registers.State.C, Is.True, "the SAVE to a write protected disk is refused");
                Assert.That(Transfers(refused), Has.Count.EqualTo(1), "one transfer for the SAVE that was refused");
                BusTransfer bad = Transfers(refused)[0];
                Assert.That((bad.What, bad.Result, bad.IsFailed), Is.EqualTo(("SAVE \"OTHER\" to drive 8", "WRITE ERROR", true)));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The short cut takes the same names as the drive does over the bus: a name in use is
        /// refused and the old file stays, and <c>@0:</c> replaces it. Before 2026-12-28 the
        /// first wrote over the file and the second made a file called @0:MINE.
        /// </summary>
        [Test]
        public void SaveTrap_NameInUseIsRefused_AndAtSignReplaces()
        {
            string folder = Path.Combine(Path.GetTempPath(), "c128_save_" + Path.GetRandomFileName());
            Directory.CreateDirectory(folder);
            try
            {
                string file = Path.Combine(folder, "MINE.prg");
                InvokeSaveTrap(folder, "MINE", 0x2000, 0x2010, readOnly: false);
                byte[] first = File.ReadAllBytes(file);

                C128Machine again = InvokeSaveTrap(folder, "MINE", 0x2000, 0x2004, readOnly: false);
                Assert.That(again.Cpu.Registers.State.C, Is.True, "the name is in use");
                Assert.That(File.ReadAllBytes(file), Is.EqualTo(first));

                C128Machine replaced = InvokeSaveTrap(folder, "@0:MINE", 0x2000, 0x2004, readOnly: false);
                Assert.That(replaced.Cpu.Registers.State.C, Is.False, "replaced");
                Assert.That(Directory.GetFiles(folder), Is.EqualTo(new string[] { file }));
                Assert.That(File.ReadAllBytes(file), Has.Length.EqualTo(6), "load address and four bytes");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The file name is read in the KERNAL's name bank ($C7), not through the configuration
        /// the processor has at the call. This is how BASIC 7.0 calls LOAD: measured at the
        /// trap for <c>LOAD"TEST",8,1</c> (US KERNAL, 2026-12-26) the configuration was $00,
        /// the name pointer $FEFA, the name bank 1 and the data bank 0. Here the name is put
        /// at $FE00 of RAM bank 1 only, and the trap is entered with RAM bank 0 in.
        /// </summary>
        [Test]
        public void LoadTrap_FileNameInRamBank1_DataInBank0_LoadsTheFile()
        {
            const uint nameAddress = 0xFE00;
            const string name = "TEST";
            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                C128Machine c128 = new C128Machine();
                c128.MountDrive(folder);
                c128.Run(1);                           // consume RESET

                // The name into RAM bank 1 (configuration $7F: RAM bank 1, no ROM, no I/O),
                // and zero bytes at the same address of RAM bank 0 (configuration $3F).
                c128.Poke(MmuConfiguration, 0x7F);
                for (int i = 0; i < name.Length; i++)
                {
                    c128.Poke(nameAddress + (uint)i, (byte)name[i]);
                }
                c128.Poke(MmuConfiguration, 0x3F);
                for (int i = 0; i < name.Length; i++)
                {
                    c128.Poke(nameAddress + (uint)i, 0);
                }
                Assert.That(c128.Peek(nameAddress), Is.EqualTo(0), "RAM bank 0 does not hold the name: the two banks are apart at $FE00");

                c128.Poke(ZpFileNameLen, (byte)name.Length);
                c128.Poke(ZpFileNamePtr, (byte)(nameAddress & 0xFF));
                c128.Poke(ZpFileNamePtr + 1, (byte)(nameAddress >> 8));
                c128.Poke(ZpFileNameBank, 1);
                c128.Poke(ZpDataBank, 0);
                c128.Poke(ZpDeviceNumber, 8);
                c128.Poke(ZpSecondaryAddr, 1);
                c128.Cpu.Registers.State.A = 0;
                c128.Cpu.Registers.State.SP = 0xFB;
                c128.Poke(0x01FC, 0x33);
                c128.Poke(0x01FD, 0x12);
                c128.Cpu.Registers.State.PC = 0xFFD5;
                c128.Run(1);                           // fires the trap

                Assert.Multiple(() =>
                {
                    Assert.That(c128.Cpu.Registers.State.C, Is.False, "carry clear: the file was found");
                    Assert.That(c128.Peek(SentinelAddress), Is.EqualTo(0xAA), "byte 0");
                    Assert.That(c128.Peek(SentinelAddress + 2), Is.EqualTo(0xCC), "byte 2");
                    Assert.That(c128.Peek(MmuConfiguration), Is.EqualTo(0x3F), "the configuration is as before the call");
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
            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                C128Machine c128 = new C128Machine();
                c128.MountDrive(folder);
                c128.Run(1);                           // consume RESET

                c128.Poke(ZpDeviceNumber, 1);          // tape, not disk
                c128.Cpu.Registers.State.A = 0;
                c128.Cpu.Registers.State.PC = 0xFFD5;

                c128.Cpu.Registers.State.SP = 0xFB;
                c128.Poke(0x01FC, 0x33);
                c128.Poke(0x01FD, 0x12);
                c128.Run(1);

                Assert.That(c128.Peek(SentinelAddress), Is.Not.EqualTo(0xAA),
                    "tape device must not be served by the disk trap");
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
            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                C128Machine c128 = InvokeLoadTrap(folder, "TEST", secondary: 1, requestedAddr: 0x0000, device: 9);

                Assert.Multiple(() =>
                {
                    Assert.That(c128.DeviceNumberForUnit(1), Is.EqualTo(9), "unit 1 is device 9");
                    Assert.That(c128.Peek(SentinelAddress), Is.EqualTo(0xAA), "loaded from device 9");
                    Assert.That(c128.Peek(SentinelAddress + 2), Is.EqualTo(0xCC));
                    Assert.That(c128.Cpu.Registers.State.C, Is.False, "success");

                    Assert.That(((IStorageMountable)c128).IsMounted("drive", 0), Is.False, "device 8 empty");
                    Assert.That(((IStorageMountable)c128).IsMounted("drive", 1), Is.True, "device 9 mounted");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// With the KERNAL LOAD trap DISABLED, <c>LOAD"TEST",8,1</c> loads the file
        /// purely over the bit-level IEC serial bus (CIA2 &#8596; IECBus &#8596; the drive's
        /// serial FSM) — the real C128 KERNAL bit-bangs CLK/DATA/ATN on CIA2 and the
        /// drive's Butterfield handshake answers it. Proves HLE-over-the-real-bus on the
        /// C128, the same authentic path the C64 exercises. Fails when a ROM is not installed
        /// or when the file is not in memory within the run budget.
        /// </summary>
        /// <param name="kernalSha1">SHA-1 of the KERNAL to run.</param>
        [TestCase(C128TestSupport.UsKernalSha1, TestName = "LoadOverBus_TrapDisabled_RealKernal_LoadsFile(US 318020-05)")]
        [TestCase(C128TestSupport.NorwegianKernalSha1, TestName = "LoadOverBus_TrapDisabled_RealKernal_LoadsFile(Norwegian 325177-02)")]
        public void LoadOverBus_TrapDisabled_RealKernal_LoadsFile(string kernalSha1)
        {
            C128Machine c128 = C128TestSupport.BuildBootMachine(kernalSha1)!;

            c128.KernalTrapEnabled = false;        // force the authentic serial path

            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                c128.MountDrive(folder);

                for (int i = 0; i < 60; i++)
                {
                    c128.Run(100_000);
                }

                IMatrixKeyboardMachine kb = c128;
                const string command = "LOAD\"TEST\",8,1\r";
                for (int i = 0; i < command.Length; i++)
                {
                    kb.QueueChar(command[i]);
                }

                // Bit-banged serial is far slower than the trap — give it plenty of room.
                for (int i = 0; i < 400; i++)
                {
                    c128.Run(100_000);
                    if (c128.Peek(SentinelAddress) == 0xAA && c128.Peek(SentinelAddress + 2) == 0xCC)
                    {
                        Assert.Pass("LOAD completed over the bit-level IEC serial bus on the C128.");
                        return;
                    }
                }

                Assert.Fail("LOAD over the serial bus did not put the file at $2000 within the run budget. " + Where(c128));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// KERNAL trap off, built-in drive: a <c>LOAD</c> of a file that is not there answers
        /// FILE NOT FOUND, and the next <c>LOAD</c> of a file that is there still works.
        /// </summary>
        /// <remarks>
        /// Measured 2026-12-27 before the fix, on the C64 and the C128: after one FILE NOT
        /// FOUND every later LOAD failed, because the drive still took itself for the sender
        /// and never took the next file name.
        /// </remarks>
        [Test]
        public void LoadOverBus_TrapDisabled_AfterAMissingFile_TheNextLoadWorks()
        {
            C128Machine c128 = C128TestSupport.BuildBootMachine();
            c128.Cpu.TurboMode = true;
            c128.KernalTrapEnabled = false;

            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                c128.MountDrive(folder);
                for (int i = 0; i < 60; i++)
                {
                    c128.Run(100_000);
                }

                TypeLineOverBus(c128, "LOAD\"NOTHERE\",8,1");
                Assert.That(Where(c128), Does.Contain("FILE NOT FOUND"), "the first LOAD names a file that is not there");
                Assert.That(c128.Peek(SentinelAddress), Is.Not.EqualTo(0xAA), "nothing is loaded yet");

                TypeLineOverBus(c128, "LOAD\"TEST\",8,1");
                Assert.That(c128.Peek(SentinelAddress), Is.EqualTo(0xAA), "first byte of the file after the second LOAD. " + Where(c128));
                Assert.That(c128.Peek(SentinelAddress + 2), Is.EqualTo(0xCC), "third byte of the file after the second LOAD. " + Where(c128));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// KERNAL trap off, built-in drive: <c>SAVE</c> from BASIC puts the program into the
        /// folder in device 8, and <c>LOAD</c> brings the same bytes back.
        /// </summary>
        /// <remarks>
        /// Measured 2026-12-27 before the fix, on the C64: SAVE ended with READY and no file
        /// was made, because the drive kept the bytes it was sent only while a file name was
        /// coming in.
        /// </remarks>
        [Test]
        public void SaveOverBus_TrapDisabled_TheProgramIsOnTheDisk_AndLoadsBackEqual()
        {
            const string line = "10 REM RETROCORE";
            C128Machine c128 = C128TestSupport.BuildBootMachine();
            c128.Cpu.TurboMode = true;
            c128.KernalTrapEnabled = false;
            string folder = Path.Combine(Path.GetTempPath(), "c128test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                c128.MountDrive(folder);
                for (int i = 0; i < 60; i++)
                {
                    c128.Run(100_000);
                }

                TypeLine(c128, line);
                TypeLineOverBus(c128, "SAVE\"PROG\",8");
                string[] files = Directory.GetFiles(folder);
                Assert.That(files.Length, Is.EqualTo(1), "SAVE made one file in the folder. " + Where(c128));
                Assert.That(Path.GetFileNameWithoutExtension(files[0]).ToUpperInvariant(), Is.EqualTo("PROG"), "the file has the name given to SAVE");
                byte[] saved = File.ReadAllBytes(files[0]);
                Assert.That(Encoding.ASCII.GetString(saved), Does.Contain("RETROCORE"), "the file holds the text of the REM line");
                int loadAddress = saved[0] | (saved[1] << 8);

                TypeLine(c128, "NEW");
                Assert.That(c128.Peek((uint)loadAddress + 1), Is.EqualTo(0), "after NEW the program is gone from memory");
                TypeLineOverBus(c128, "LOAD\"PROG\",8");
                for (int i = 2; i < saved.Length; i++)
                {
                    Assert.That(c128.Peek((uint)(loadAddress + i - 2)), Is.EqualTo(saved[i]), "memory after LOAD equals the saved file at byte " + i + ". " + Where(c128));
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>The drive is reachable as the "drive" storage slot and mounts a folder.</summary>
        [Test]
        public void StorageMountable_ExposesDriveSlot()
        {
            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                C128Machine c128 = new C128Machine();
                IStorageMountable mountable = c128;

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
        /// End-to-end with the genuine C128 KERNAL: boot, mount a host folder, and type
        /// <c>LOAD"TEST",8,1</c> + RETURN into the matrix. The KERNAL's <c>JSR $FFD5</c>
        /// hits the trap, which loads the file to its own address ($C000); the sentinel
        /// is then read back. Fails when a ROM is not installed or when the file is not in
        /// memory within the run budget.
        /// </summary>
        /// <remarks>
        /// Until 2026-12-26 this test ended in Assert.Ignore and so hid a fault: the trap read
        /// the file name through the processor's present configuration, where BASIC 7.0 keeps
        /// it in RAM bank 1, and answered FILE NOT FOUND (C128Machine.ReadFileNameInBank).
        /// </remarks>
        /// <param name="kernalSha1">SHA-1 of the KERNAL to run.</param>
        [TestCase(C128TestSupport.UsKernalSha1, TestName = "LoadFromBasic_RealKernal_LoadsFileToOwnAddress(US 318020-05)")]
        [TestCase(C128TestSupport.NorwegianKernalSha1, TestName = "LoadFromBasic_RealKernal_LoadsFileToOwnAddress(Norwegian 325177-02)")]
        public void LoadFromBasic_RealKernal_LoadsFileToOwnAddress(string kernalSha1)
        {
            C128Machine c128 = C128TestSupport.BuildBootMachine(kernalSha1)!;

            string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
            try
            {
                c128.MountDrive(folder);

                // Boot well past the prompt so the editor is in its input loop.
                for (int i = 0; i < 60; i++)
                {
                    c128.Run(100_000);
                }

                IMatrixKeyboardMachine kb = c128;
                const string command = "LOAD\"TEST\",8,1\r";
                for (int i = 0; i < command.Length; i++)
                {
                    kb.QueueChar(command[i]);
                }

                for (int i = 0; i < 120; i++)
                {
                    c128.Run(100_000);
                    if (c128.Peek(SentinelAddress) == 0xAA && c128.Peek(SentinelAddress + 2) == 0xCC)
                    {
                        Assert.Pass("BASIC LOAD reached the $FFD5 trap and loaded the file from disk.");
                        return;
                    }
                }

                Assert.Fail("LOAD\"TEST\",8,1 with the KERNAL trap on did not put the file at $2000 within the run budget. " + Where(c128));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// <c>SAVE</c> from BASIC with the KERNAL trap on, real KERNAL: a one-line program is
        /// typed and saved to a host folder in device 8; the folder then holds one new file
        /// with the program in it; after <c>NEW</c> and <c>LOAD</c> the memory from the file's
        /// load address on equals the file's bytes and <c>LIST</c> shows the line.
        /// </summary>
        /// <param name="kernalSha1">SHA-1 of the KERNAL to run.</param>
        [TestCase(C128TestSupport.UsKernalSha1, TestName = "SaveFromBasic_RealKernal_TheProgramIsOnTheDisk_AndLoadsBackEqual(US 318020-05)")]
        [TestCase(C128TestSupport.NorwegianKernalSha1, TestName = "SaveFromBasic_RealKernal_TheProgramIsOnTheDisk_AndLoadsBackEqual(Norwegian 325177-02)")]
        public void SaveFromBasic_RealKernal_TheProgramIsOnTheDisk_AndLoadsBackEqual(string kernalSha1)
        {
            const string line = "10 REM RETROCORE";
            C128Machine c128 = C128TestSupport.BuildBootMachine(kernalSha1)!;
            string folder = Path.Combine(Path.GetTempPath(), "c128test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                c128.MountDrive(folder);
                for (int i = 0; i < 60; i++)
                {
                    c128.Run(100_000);
                }

                TypeLine(c128, line);
                TypeLine(c128, "SAVE\"PROG\",8");
                string[] files = Directory.GetFiles(folder);
                Assert.That(files.Length, Is.EqualTo(1), "SAVE made one file in the folder. " + Where(c128));
                Assert.That(Path.GetFileNameWithoutExtension(files[0]).ToUpperInvariant(), Is.EqualTo("PROG"), "the file has the name given to SAVE");
                byte[] saved = File.ReadAllBytes(files[0]);
                Assert.That(saved.Length, Is.GreaterThan(2 + line.Length - 3), "the file holds a load address and the program");
                Assert.That(Encoding.ASCII.GetString(saved), Does.Contain("RETROCORE"), "the file holds the text of the REM line");
                int loadAddress = saved[0] | (saved[1] << 8);

                TypeLine(c128, "NEW");
                Assert.That(c128.Peek((uint)loadAddress + 1), Is.EqualTo(0), "after NEW the program's first link is zero: the program is gone from memory");
                TypeLine(c128, "LOAD\"PROG\",8");
                for (int i = 2; i < saved.Length; i++)
                {
                    Assert.That(c128.Peek((uint)(loadAddress + i - 2)), Is.EqualTo(saved[i]), "memory after LOAD equals the saved file at byte " + i + ". " + Where(c128));
                }
                TypeLine(c128, "LIST");
                Assert.That(Where(c128), Does.Contain(line), "LIST shows the line after LOAD");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// A LOAD the machine answers itself leaves behind what the KERNAL's own LOAD over the
        /// serial bus leaves: one file is loaded both ways with the same line typed at BASIC
        /// (US KERNAL, built-in drive), and the KERNAL's places a program can look at
        /// afterwards are compared.
        /// </summary>
        /// <remarks>
        /// Measured 2026-12-27 for <c>LOAD"TEST",8,1</c> of a three-byte file at $2000 over
        /// the bus: ST ($90) = $40 (end of file), last byte received ($A4) = the file's last
        /// byte, start of the load ($AC/$AD) = $2000, end ($AE/$AF) = $2003, logical file
        /// ($B8) = 0, secondary address ($B9) = $60, and $DD00 = $C7. Before the change the
        /// intercepted LOAD left ST = 0, $A4 = 0, $AD = $0B, $B8 = 1 and $B9 = 1.
        /// Timer B of CIA 1 runs on in both cases (control register $01), so its count says
        /// nothing and is not compared. Three places differ and are NOT made equal, as what
        /// they hold was not found out: $92 ($C0 after the real LOAD, $80 after the
        /// intercepted one), $9E ($01, $00) and $9F ($04, $00). $C3/$C4 differed in one of
        /// two runs ($1C01 against $E073) and are not compared either.
        /// </remarks>
        [Test]
        public void LoadFromBasic_Intercepted_LeavesWhatTheKernalsOwnLoadLeaves()
        {
            uint[] places = { ZpStatus, 0xA4, 0xAC, 0xAD, ZpLoadEnd, ZpLoadEnd + 1, 0xB8, ZpSecondaryAddr, ZpDeviceNumber, 0xDD00 };
            byte[][] left = new byte[2][];
            for (int way = 0; way < 2; way++)
            {
                bool intercepted = way == 1;
                C128Machine c128 = C128TestSupport.BuildBootMachine(C128TestSupport.UsKernalSha1)!;
                c128.Cpu.TurboMode = true;
                c128.KernalTrapEnabled = intercepted;
                string folder = MakeFolderWithFile("TEST.PRG", SentinelPrg);
                try
                {
                    c128.MountDrive(folder);
                    for (int i = 0; i < 60; i++)
                    {
                        c128.Run(100_000);
                    }
                    if (intercepted)
                    {
                        TypeLine(c128, "LOAD\"TEST\",8,1");
                    }
                    else
                    {
                        TypeLineOverBus(c128, "LOAD\"TEST\",8,1");
                    }
                    Assert.That(c128.Peek(SentinelAddress + 2), Is.EqualTo(0xCC), (intercepted ? "intercepted" : "over the bus") + ": the file is in memory. " + Where(c128));
                    left[way] = new byte[places.Length];
                    for (int i = 0; i < places.Length; i++)
                    {
                        left[way][i] = c128.Peek(places[i]);
                    }
                }
                finally
                {
                    Directory.Delete(folder, true);
                }
            }

            Assert.That(left[0][0], Is.EqualTo(0x40), "the KERNAL's own LOAD leaves ST = $40, or the comparison says nothing");
            Assert.Multiple(() =>
            {
                for (int i = 0; i < places.Length; i++)
                {
                    Assert.That(left[1][i], Is.EqualTo(left[0][i]), "$" + places[i].ToString("X4") + " after the intercepted LOAD equals what the KERNAL's own LOAD leaves");
                }
            });
        }

        // Types one line with RETURN and runs the machine for 4 million instructions, which
        // is past the end of a trapped SAVE or LOAD (the trapped LOAD test above is done
        // within its first 100 000).
        private static void TypeLine(C128Machine c128, string text)
        {
            IMatrixKeyboardMachine keyboard = c128;
            for (int i = 0; i < text.Length; i++)
            {
                keyboard.QueueChar(text[i]);
            }
            keyboard.QueueChar('\r');
            for (int i = 0; i < 40; i++)
            {
                c128.Run(100_000);
            }
        }

        // Types one line with RETURN and runs the machine for 40 million instructions: a LOAD
        // or SAVE sent bit by bit over the serial bus, and the waits of the KERNAL for a
        // drive that has nothing to send, take far longer than the trapped ones.
        private static void TypeLineOverBus(C128Machine c128, string text)
        {
            IMatrixKeyboardMachine keyboard = c128;
            for (int i = 0; i < text.Length; i++)
            {
                keyboard.QueueChar(text[i]);
            }
            keyboard.QueueChar('\r');
            for (int i = 0; i < 400; i++)
            {
                c128.Run(100_000);
            }
        }

        // Where the machine stands, for the message of a failed LOAD: program counter, the
        // first file byte, the KERNAL status byte and the 40-column text screen at $0400.
        private static string Where(C128Machine c128)
        {
            StringBuilder text = new StringBuilder();
            text.Append("PC $").Append(c128.ProgramCounter.ToString("X4"));
            text.Append(", $2000 = $").Append(c128.Peek(SentinelAddress).ToString("X2"));
            text.Append(", status ($90) = $").Append(c128.Peek(ZpStatus).ToString("X2")).Append(". Screen:\n");
            for (int row = 0; row < 25; row++)
            {
                for (int column = 0; column < 40; column++)
                {
                    int code = c128.Peek((uint)(0x0400 + row * 40 + column)) & 0x7F;
                    text.Append(code < 0x20 ? (char)(code + 0x40) : code < 0x40 ? (char)code : '.');
                }
                text.Append('\n');
            }
            return text.ToString();
        }
    }
}
