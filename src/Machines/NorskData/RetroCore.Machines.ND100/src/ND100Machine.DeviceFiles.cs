//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using DapMemoryReference = RetroCore.Debugger.Abstractions.DebugMemoryReference;
using DapAddressSpace = RetroCore.Debugger.Abstractions.DebugAddressSpace;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Chips.Terminal.Terminals;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND100;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileLoader;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.Machines.ND100
{
    // Disk, floppy and program files: putting them in a drive, and loading the first program from them.
    public partial class ND100Machine
    {
        /// <summary>
        /// Attach a file to a specific device via StorageManager.
        /// If byte[] data is provided, mounts from memory. Otherwise mounts from file path.
        /// </summary>
        public bool AttachDeviceFile(string deviceType, string fname, byte[]? data, bool loadBootStrap = false)
        {
            LastAttachError = null;

            var (controllerId, unit) = ResolveBootDevice(deviceType);
            if (controllerId == null)
            {
                // Error, not Dbg: this is a hard attach failure the operator must see. The storage
                // layer already reports its own Mount failures at Error level, so both causes of a
                // failed ATTACH now land in the same log.
                LastAttachError = $"no controller matches device '{deviceType}' — check 'controller list' for the devices this machine actually has";
                Logger.Log($"Cannot resolve controller for '{deviceType}' — attach failed", Logger.LogLevel.Error);
                return false;
            }

            // A SCSI unit takes an optional "TYPE:" prefix on the file name, as nd100x
            // --scsiN=[TYPE:]FILE: "attach SCSI1 tape:backup.tap" makes SCSI id 1 the
            // Tandberg TDC 3600 streamer on that SIMH .tap image; no prefix (or "hdd:")
            // is the Micropolis disk. A unit keeps the type it was first given; a
            // different type on the same id is refused, as nd100x refuses it.
            if (GetController(controllerId) is NDBusDiscControllerSCSI scsiController)
            {
                if (!NDBusDiscControllerSCSI.TrySplitUnitTypePrefix(fname, out var unitType, out string unitFile, out string prefixError))
                {
                    LastAttachError = $"{controllerId}:{unit} — {prefixError}";
                    Logger.Log($"SCSI attach '{fname}' refused: {prefixError}", Logger.LogLevel.Error);
                    return false;
                }
                if (!scsiController.SetUnitType(unit, unitType))
                {
                    var current = scsiController.GetUnitType(unit);
                    LastAttachError = current != NDBusDiscControllerSCSI.ScsiUnitType.None && current != unitType
                        ? $"{controllerId}:{unit} — unit {unit} is already attached as '{NDBusDiscControllerSCSI.UnitTypeName(current)}'"
                        : $"{controllerId}:{unit} — type '{NDBusDiscControllerSCSI.UnitTypeName(unitType)}' is not implemented (only 'hdd' and 'tape')";
                    return false;
                }
                fname = unitFile;
            }

            bool res;
            if (data != null)
            {
                res = StorageManager.MountFromData(controllerId, unit, fname, data, readOnly: false);
            }
            else
            {
                res = StorageManager.Mount(controllerId, unit, fname, readOnly: false);
            }

            if (!res)
            {
                // Carry the specific storage reason (not found / access denied / locked by another
                // process) out to the caller, naming the slot it was destined for.
                // This repository's storage manager keeps the reason only when another writer has the
                // image (OpenProblem); "not found" and "access denied" are in its log line only.
                LastAttachError = $"{controllerId}:{unit} — {StorageManager.OpenProblem(fname) ?? "the image could not be opened (the reason is in the log)"}";
                return false;
            }

            if (loadBootStrap)
            {
                int startAddress = LoadBootStrapperFromDevice(deviceType);
                if (startAddress < 0)
                {
                    LastAttachError = $"'{fname}' mounted on {controllerId}:{unit}, but no valid bootstrap could be loaded from it";
                    return false;
                }
            }

            return true;
        }
        /// <summary>
        /// Parse a device string like "SMD0" into device name "SMD" and unit number 0.
        /// Splits at the boundary between letters and trailing digits.
        /// </summary>
        private static void ParseDeviceString(string input, out string deviceName, out byte unitNumber)
        {
            unitNumber = 0;
            input = input.Trim();

            // Find where trailing digits start
            int splitPos = input.Length;
            while (splitPos > 0 && input[splitPos - 1] >= '0' && input[splitPos - 1] <= '9')
            {
                splitPos--;
            }

            if (splitPos == 0 || splitPos == input.Length)
            {
                // All digits or no digits — use whole string as name
                deviceName = input.ToUpper();
                return;
            }

            deviceName = input.Substring(0, splitPos).ToUpper();
            byte.TryParse(input.Substring(splitPos), out unitNumber);
        }

        /// <summary>
        /// Resolve a user-facing controller name to the DeviceType code used during registration.
        /// Maps all supported names and synonyms to their internal codes.
        /// Returns the input unchanged if no mapping exists.
        /// </summary>
        private static string ResolveDeviceTypeCode(string name)
        {
            switch (name)
            {
                case "SMD":
                case "SMD-10":
                case "SMD-15":
                case "ECC":
                case "HAWK":
                case "BD":
                    return "BD";

                case "FD":
                case "FX":
                case "FLOPPY":
                    return "FD";

                case "HD":
                case "WD":
                case "506":
                case "WINCHESTER":
                    return "HD";

                case "SCSI":
                case "SI":
                    return "SI";

                case "PT":
                    return "PT";

                case "PTW":
                case "PW":
                    return "PW";

                case "MT":
                case "MAGTAPE":
                case "TAPE":
                    return "MT";

                default:
                    return name;
            }
        }

        /// <summary>
        /// Resolve a device string (e.g. "SMD0") to a registered controller ID and unit number.
        /// Iterates registered controllers and matches by DeviceType.
        /// </summary>
        /// <summary>
        /// Map a device string like "BD0" or "FD1" to the controller and unit it is mounted on.
        /// </summary>
        /// <remarks>
        /// PUBLIC because ATTACHING a volume is only half of what a caller needs: to read the
        /// volume back as the guest left it - to see what a program actually WROTE - you have to
        /// be able to name the same controller/unit that AttachDeviceFile resolved internally.
        /// Without this the mapping had to be guessed or duplicated.
        /// </remarks>
        public (string controllerId, byte unit) ResolveBootDevice(string deviceString)
        {
            ParseDeviceString(deviceString, out string devName, out byte unitNumber);
            string busType = ResolveDeviceTypeCode(devName);

            IReadOnlyList<string> controllerIds = GetControllerIds();
            if (controllerIds == null) return (null, 0);

            for (int i = 0; i < controllerIds.Count; i++)
            {
                object ctrl = GetController(controllerIds[i]);
                if (ctrl is NDBusDeviceBase dev && dev.DeviceType == busType)
                    return (controllerIds[i], unitNumber);
            }

            return (null, 0);
        }

        /// <summary>
        /// Load bootstrapper from device into memory.
        /// Reads 2048 words (4096 bytes) from position 0 of the mounted storage
        /// and writes them to memory starting at word address 0.
        /// </summary>
        /// <param name="deviceType"></param>
        /// <returns>Start address for bootstrapper. -1 if something failed</returns>
        public int LoadBootStrapperFromDevice(string deviceType)
        {
            try
            {
                var (controllerId, unit) = ResolveBootDevice(deviceType);
                if (controllerId == null)
                {
                    Logger.Dbg($"Boot device not found: {deviceType}");
                    NDcpu.regs.runState = Registers.STATE.HALT;
                    return -1;
                }

                if (!StorageManager.IsMounted(controllerId, unit))
                {
                    Logger.Dbg($"No media mounted on {controllerId} unit {unit}");
                    NDcpu.regs.runState = Registers.STATE.HALT;
                    return -1;
                }

                // Check if booting from floppy — floppy boot data is BPUN format
                object ctrl = GetController(controllerId);
                if (ctrl is NDBusFloppyDMA floppyDma)
                {
                    return LoadBootStrapperFromFloppy(controllerId, unit, floppyDma);
                }
                if (ctrl is NDBusFloppyPIO floppyPio)
                {
                    return LoadBootStrapperFromFloppy(controllerId, unit, floppyPio);
                }

                // A SCSI boot reads the disk's first blocks; a streamer unit holds a
                // SIMH .tap image, not a boot block (nd100x: "SCSI boot needs a 'hdd'
                // target").
                if (ctrl is NDBusDiscControllerSCSI scsiBoot &&
                    scsiBoot.GetUnitType(unit) == NDBusDiscControllerSCSI.ScsiUnitType.Tape)
                {
                    Logger.Log($"SCSI boot needs a 'hdd' target on unit {unit} (unit {unit} is 'tape')", Logger.LogLevel.Error);
                    NDcpu.regs.runState = Registers.STATE.HALT;
                    return -1;
                }

                // Non-floppy devices: raw boot block loading (first 2048 words)
                const int BOOT_WORDS = 2048;
                const int BOOT_BYTES = BOOT_WORDS * 2;

                byte[] bootBlock = StorageManager.ReadBlock(controllerId, unit, 0, BOOT_BYTES);
                if (bootBlock == null || bootBlock.Length < BOOT_BYTES)
                {
                    Logger.Dbg($"Failed to read boot block from {controllerId} unit {unit}");
                    NDcpu.regs.runState = Registers.STATE.HALT;
                    return -1;
                }

                Logger.Dbg($"Booting from {controllerId} unit {unit} ({deviceType})");

                for (int i = 0; i < BOOT_WORDS; i++)
                {
                    int offset = i * 2;
                    ushort word = (ushort)((bootBlock[offset] << 8) | bootBlock[offset + 1]);
                    mem.WriteMemoryW((uint)(i << 1), word);
                }

                // Set CPU to RUN state so execution actually starts
                NDcpu.regs.runState = Registers.STATE.RUN;

                return 0;
            }
            catch (Exception ex)
            {
                Logger.Dbg($"BootDevice failed! {ex.Message}");
            }

            NDcpu.regs.runState = Registers.STATE.HALT;
            return -1;
        }

        /// <summary>
        /// Load bootstrapper from floppy device.
        /// Floppy boot sectors contain BPUN-formatted data that must be parsed
        /// to extract the actual bootstrap code, load address, and start address.
        /// Also initializes the floppy controller for use by the bootstrapper.
        /// </summary>
        private int LoadBootStrapperFromFloppy(string controllerId, byte unit, NDBusDeviceBase floppyCtrl)
        {
            // Read the floppy, parse the BPUN bootstrap, and DMA the code into ND-100 memory.
            int bootAddress = LoadFloppyBpunIntoMemory(controllerId, unit);
            if (bootAddress < 0)
            {
                // Boot failed (no media / not a valid BPUN bootstrap). Just as the real 3112
                // firmware does, let the controller DMA its on-card LOAD-ERROR image into the
                // first page and run it, so the operator sees "** LOAD-ERROR: 50 **" on the
                // console instead of a silent halt.
                if (floppyCtrl is NDBusFloppyDMA dmaErr)
                {
                    int entry = dmaErr.LoadNoBootstrapErrorImage();
                    Logger.Dbg($"Floppy boot failed: running on-card LOAD-ERROR image from {Numeric.Num2Str((ushort)entry, 2)}");
                    NDcpu.regs.runState = Registers.STATE.RUN;
                    return entry;
                }

                NDcpu.regs.runState = Registers.STATE.HALT;
                return -1;
            }

            Logger.Dbg($"Booting from {controllerId} unit {unit} (floppy)");

            // Initialize the floppy controller for the boot unit
            if (floppyCtrl is NDBusFloppyDMA dma)
                dma.InitializeForBoot(unit);
            else if (floppyCtrl is NDBusFloppyPIO pio)
                pio.InitializeForBoot(unit);
            Logger.Dbg($"Floppy boot: Controller initialized for unit {unit}");

            // Set CPU to RUN state so execution actually starts
            NDcpu.regs.runState = Registers.STATE.RUN;

            return bootAddress;
        }

        /// <summary>
        /// Read the first track from a floppy unit, parse the BPUN bootstrap, and DMA the code
        /// into ND-100 memory at the BPUN-specified load address. Does NOT touch CPU state.
        ///
        /// Shared by two paths:
        ///  - the ND-100 LOAD path (LoadBootStrapperFromFloppy, driven by the debugger/host), and
        ///  - the floppy controller's own autoload (NDBusFloppyDMA.OnAutoloadRequest, triggered
        ///    when the ND-100 asserts control-word bit 2 = "Load floppy monitor").
        ///
        /// This is the functional equivalent of the 3112 firmware Autoload_BootstrapLoad routine
        /// (ROM @1ae8): locate the BPUN '!' signature, read the load address + word count, and
        /// place the image in ND-100 memory. See
        /// NDInsight\SINTRAN\Devices\FloppyDMA\04-boot-and-autoload.md.
        /// </summary>
        /// <returns>The bootstrap boot/start address, or -1 on failure (no media / bad BPUN).</returns>
        private int LoadFloppyBpunIntoMemory(string controllerId, byte unit)
        {
            if (!StorageManager.IsMounted(controllerId, unit))
            {
                Logger.Dbg($"Autoload: no media mounted on {controllerId} unit {unit}");
                return -1;
            }

            // Read first track — enough for BPUN header + code
            // Format 17b: 8 sectors × 1024 bytes = 8192 bytes per track
            // Format 0b:  8 sectors × 512 bytes  = 4096 bytes per track
            const int FLOPPY_BOOT_READ = 8192;

            byte[] bootData = StorageManager.ReadBlock(controllerId, unit, 0, FLOPPY_BOOT_READ);
            if (bootData == null || bootData.Length == 0)
            {
                Logger.Dbg($"Autoload: failed to read boot data from {controllerId} unit {unit}");
                return -1;
            }

            // Parse as BPUN format
            BPUN bpun = new BPUN();
            if (!bpun.LoadBPUN(bootData))
            {
                Logger.Dbg("Autoload: BPUN parsing failed");
                return -1;
            }

            Logger.Dbg("Autoload: BPUN loaded OK");
            Logger.Dbg($"  Boot: {Numeric.Num2Str(bpun.Boot, 2)}");
            Logger.Dbg($"  Start: {Numeric.Num2Str(bpun.Start, 2)}");
            Logger.Dbg($"  Address: {Numeric.Num2Str(bpun.Address, 2)}");
            Logger.Dbg($"  Count: {Numeric.Num2Str(bpun.Count, 2)} words");
            Logger.Dbg($"  IsFloMon: {bpun.IsFloMon}");

            // Load code into memory at the BPUN-specified address
            uint startByteAddress = (uint)(bpun.Address * 2);
            bpun.Code.Seek(0, System.IO.SeekOrigin.Begin);
            uint counter = 0;
            int b = bpun.Code.ReadByte();
            while (b >= 0)
            {
                mem.WriteMemory(counter + startByteAddress, (byte)b);
                b = bpun.Code.ReadByte();
                counter++;
            }

            if (counter != bpun.Count * 2)
            {
                Logger.Dbg($"Autoload: BPUN code transfer size mismatch (expected {bpun.Count * 2}, got {counter})");
            }

            return (int)bpun.Boot;
        }

        public bool LoadBPUN(string bpunfile)
        {
            // OLD: Hardcoded file operations
            //if (!File.Exists(bpunfile)) return false;
            //byte[] buffer = File.ReadAllBytes(bpunfile);

            // NEW: Use service API for BPUN file loading
            // The old media service looked the name up in the machine's program folder and gave
            // null when the file was not there. The folder is asked from this repository's paths.
            string bpunPath = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetDeclaredMediaPath(GetType(), MachineMediaType.Programs), bpunfile);
            byte[] buffer = File.Exists(bpunPath) ? File.ReadAllBytes(bpunPath) : null;
            if (buffer == null)
            {
                Logger.Dbg($"BPUN file not found: [{bpunfile}]");
                return false;
            }

            Logger.Dbg($"Loading BPUN from file [{bpunfile}]");
            return LoadBPUN(buffer);
        }

        public bool LoadBPUN(byte[] bytes)
        {
            BPUN bpun = new();
            byte hi = 0;
            byte lo = 0;
            ushort word = 0;
            byte err = 0;

            if (!bpun.LoadBPUN(bytes))
            {
                Logger.Dbg("BPUN load failed", Logger.LogLevel.Error);
                return false;
            }


            Logger.Dbg("BPUN load OK");

            Logger.Dbg("--- Bootstrapper ---");
            Logger.Dbg($"Start: {Numeric.Num2Str(bpun.Start, 2)}");
            Logger.Dbg($"Boot: {Numeric.Num2Str(bpun.Boot, 2)}");

            Logger.Dbg("--- Data ---");
            Logger.Dbg($"Address: {Numeric.Num2Str(bpun.Address, 2)}");
            Logger.Dbg($"Count: {Numeric.Num2Str(bpun.Count, 2)}");

            string CRC = "[OK]";
            if (bpun.Checksum != bpun.CalculatedChecksum)
            {
                CRC = $"[CRC ERROR != {Numeric.Num2Str(bpun.CalculatedChecksum, 2)}]";
                err++;
            }

            Logger.Dbg($"Checksum: {Numeric.Num2Str(bpun.Checksum, 2)} {CRC}");
            Logger.Dbg($"Action: {Numeric.Num2Str(bpun.Action)}");


            hi = 0;
            lo = 0;
            word = 0;

            uint counter = 0;
            uint startByteAddress = (uint)(bpun.Address * 2);

            bpun.Code.Seek(0, System.IO.SeekOrigin.Begin);
            int b = bpun.Code.ReadByte();

            while (b >= 0)
            {
                mem.WriteMemory(counter + startByteAddress, (byte)b);
                b = bpun.Code.ReadByte();
                counter++;
            }

            if (counter != bpun.Count * 2)
            {
                Logger.Dbg("Transfer of BPUN code to memory failed with unexpected length", Logger.LogLevel.Error);
                err++;
            }

            if (err != 0) return false;

            return true;
        }
    }
}
