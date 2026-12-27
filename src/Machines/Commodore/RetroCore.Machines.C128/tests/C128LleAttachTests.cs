//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Iec;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Locks the C128's genuine-ROM 1571 (<c>lle1571</c>) attach/detach — the machine-specific
    /// specialization that composes onto the shared <c>IecDriveBay</c> through its SpecialHooks.
    /// Attaching an <c>lle1571</c> must switch the machine into the authentic CP/M-over-burst posture
    /// (burst inputs on, Z80-first boot, HLE trap OFF); detaching must restore the plain-HLE defaults.
    /// </summary>
    /// <remarks>
    /// Requires the genuine 1571 ROM (auto-resolved from the drive media folder). When it is not
    /// installed the attach throws an error that names the folder and the file names, and the
    /// test fails with that text: a skipped test would look green and prove nothing about the
    /// burst posture.
    /// </remarks>
    [TestFixture]
    public class C128LleAttachTests
    {
        // Builds a machine with empty ROMs (nothing is run) and attaches a real-ROM 1571 at
        // device 8. The drive builds without its ROM file too (on an empty placeholder), so these
        // tests need no ROM at all.
        private static C128Machine NewMachine()
        {
            return new C128Machine(c64Rom: null);
        }

        /// <summary>
        /// Every switch of <see cref="C128RealRomDriveSettings"/> off: the attach puts the drive
        /// on the bus and changes nothing else, and the detach changes nothing either.
        /// </summary>
        [Test]
        public void AllSwitchesOff_AttachAndDetachLeaveTheMachineSettingsAlone()
        {
            C128Machine c128 = NewMachine();
            IIecBusMachine iec = c128;
            c128.RealRomDriveAttach.StartWithZ80 = false;
            c128.RealRomDriveAttach.TurnKernalTrapOff = false;
            c128.RealRomDriveAttach.WireBurst = false;
            c128.RealRomDriveAttach.ResetMachine = false;
            c128.Poke(0x2000, 0x5A);          // a reset would not clear RAM, so mark the MMU instead
            c128.Poke(0xFF00, 0x3F);

            Assert.That(iec.AttachIecDevice(8, IecDeviceFactory.KindLle1571), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(c128.KernalTrapEnabled, Is.True, "trap left on");
                Assert.That(c128.Z80FirstBoot, Is.False, "8502 first left as it was");
                Assert.That(c128.BurstFastSerialInputsEnabled, Is.False, "burst not wired");
                Assert.That(c128.BurstReceiveWholeByte, Is.False);
                Assert.That(c128.BurstLleDrive, Is.Null, "no drive on the burst path");
                Assert.That(c128.Mmu.ReadByte(0xFF00), Is.EqualTo(0x3F), "no reset: the MMU keeps its value");
            });

            Assert.That(iec.DetachIecDevice(8), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(c128.KernalTrapEnabled, Is.True);
                Assert.That(c128.Z80FirstBoot, Is.False);
                Assert.That(c128.Mmu.ReadByte(0xFF00), Is.EqualTo(0x3F), "no reset at the detach either");
            });
        }

        /// <summary>
        /// A real-ROM 1541 attaches like the 1571, is handed out by
        /// <see cref="C128Machine.RealRomDrive"/>, and never gets the burst wiring: the 1541 has
        /// no fast serial lines, whatever the switch says.
        /// </summary>
        [Test]
        public void RealRom1541_Attaches_WithoutBurstWiring()
        {
            C128Machine c128 = NewMachine();
            IIecBusMachine iec = c128;
            c128.RealRomDriveAttach.StartWithZ80 = false;
            c128.RealRomDriveAttach.ResetMachine = false;
            c128.RealRomDriveAttach.WireBurst = true;

            Assert.That(c128.RealRomDrive(1), Is.Null, "nothing attached yet");
            Assert.That(iec.AttachIecDevice(9, IecDeviceFactory.KindLle1541), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(c128.RealRomDrive(1), Is.InstanceOf<Lle1541Drive>());
                Assert.That(c128.RealRomDrive(1)!.DeviceNumber, Is.EqualTo(9));
                Assert.That(c128.RealRomDrive(0), Is.Null);
                Assert.That(c128.RealRomDrive(4), Is.Null, "out of range");
                Assert.That(c128.BurstLleDrive, Is.Null, "a 1541 is never on the burst path");
                Assert.That(c128.BurstFastSerialInputsEnabled, Is.False);
                Assert.That(c128.KernalTrapEnabled, Is.False, "the KERNAL talks to the drive's ROM");
            });

            Assert.That(iec.DetachIecDevice(9), Is.True);
            Assert.That(c128.RealRomDrive(1), Is.Null);
            Assert.That(c128.KernalTrapEnabled, Is.True);
        }

        /// <summary>
        /// A CMD HD attaches by its kind at a device number above the floppy drives, on the
        /// disk file of the options: the machine hands it out for its front panel, lists it,
        /// turns the KERNAL trap off and never makes the Z80 start first; a detach takes it off
        /// the list, puts the trap back and lets go of the disk file.
        /// </summary>
        [Test]
        public void CmdHd_AttachesByKind_AboveTheFloppyNumbers_AndDetachLetsGoOfItsDiskFile()
        {
            string folder = Path.Combine(Path.GetTempPath(), "rc-c128-cmdhd-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                using C128Machine c128 = NewMachine();
                IIecBusMachine iec = c128;
                c128.RealRomDriveAttach.ResetMachine = false;

                IecDeviceOptions options = new IecDeviceOptions();
                options.RomBytes = new byte[1];     // wrong size: a board with no ROM, no look in the data folder
                options.HardDiskPath = Path.Combine(folder, "disk.dhd");
                options.HardDiskModel = "HD-20";
                Assert.That(c128.AttachIecDevice(12, IecDeviceFactory.KindCmdHd, options), Is.True, "attach as device 12");

                CmdHdDrive? drive = c128.CmdHardDrive;
                Assert.That(drive, Is.Not.Null, "the machine hands out the CMD HD");
                Assert.Multiple(() =>
                {
                    Assert.That(c128.RealRomDrive(4), Is.SameAs(drive), "device 12 is place 4");
                    Assert.That(drive!.Image, Is.Not.Null, "the drive has the disk file of the options");
                    Assert.That(KindAt(iec, 12), Is.EqualTo(IecDeviceFactory.KindCmdHd), "the device list");
                    Assert.That(c128.KernalTrapEnabled, Is.False, "the KERNAL talks to the drive's ROM");
                    Assert.That(c128.Z80FirstBoot, Is.False, "a CMD HD never makes the Z80 start first");
                    Assert.That(c128.BurstLleDrive, Is.Null, "the CMD HD has no burst lines here");
                });

                Assert.That(iec.DetachIecDevice(12), Is.True, "detach");
                Assert.Multiple(() =>
                {
                    Assert.That(c128.CmdHardDrive, Is.Null);
                    Assert.That(KindAt(iec, 12), Is.Null, "the device list after the detach");
                    Assert.That(c128.KernalTrapEnabled, Is.True);
                });

                // The file is let go of: it can be opened for writing with no sharing.
                using (FileStream alone = new FileStream(options.HardDiskPath!, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.That(alone.Length, Is.EqualTo(CmdHdDiskImage.BytesOf(CmdHdModel.Hd20)));
                }
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        // The kind id the machine lists at a device number, or null.
        private static string? KindAt(IIecBusMachine iec, int deviceNumber)
        {
            IReadOnlyList<IecDeviceSlotInfo> devices = iec.IecDevices;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].DeviceNumber == deviceNumber)
                {
                    return devices[i].KindId;
                }
            }
            return null;
        }

        /// <summary>
        /// A real-ROM 1581 attaches by kind, gets the burst wiring (it has the fast serial
        /// lines), never makes the Z80 the first processor, and takes a <c>.d81</c> file
        /// through the machine's drive slot; ejecting takes the disk out.
        /// </summary>
        [Test]
        public void RealRom1581_Attaches_WithBurstWiring_AndMountsAD81File()
        {
            C128Machine c128 = NewMachine();
            IIecBusMachine iec = c128;
            IStorageMountable storage = c128;
            c128.RealRomDriveAttach.StartWithZ80 = true;
            c128.RealRomDriveAttach.ResetMachine = false;
            c128.RealRomDriveAttach.WireBurst = true;

            C128TestSupport.RequireDriveRom("1581");
            Assert.That(iec.AttachIecDevice(9, IecDeviceFactory.KindLle1581), Is.True);
            Lle1581Drive? drive = c128.RealRomDrive(1) as Lle1581Drive;
            Assert.That(drive, Is.Not.Null, "the unit holds a 1581");
            Assert.Multiple(() =>
            {
                Assert.That(drive!.DeviceNumber, Is.EqualTo(9));
                Assert.That(c128.BurstLleDrive, Is.SameAs(drive), "the 1581 is on the burst path");
                Assert.That(drive.BurstWiringEnabled, Is.True);
                Assert.That(c128.Z80FirstBoot, Is.False, "a 1581 never makes the Z80 start first");
                Assert.That(c128.KernalTrapEnabled, Is.False, "the KERNAL talks to the drive's ROM");
            });

            string folder = Path.Combine(Path.GetTempPath(), "rc-c128-1581-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "blank.d81");
            try
            {
                File.WriteAllBytes(path, D81PhysicalDisk.NewFormattedImage("TEST", "RC"));

                Assert.That(storage.MountFile("drive", 1, path, readOnly: false), Is.True);
                Assert.That(drive!.Disk, Is.Not.Null, "the file is in the drive");
                Assert.That(drive.Disk!.IsReadOnly, Is.False, "mounted writable");

                Assert.That(storage.MountFile("drive", 1, path, readOnly: true), Is.True);
                Assert.That(drive.Disk!.IsReadOnly, Is.True, "mounted read-only");

                Assert.That(storage.Unmount("drive", 1), Is.True);
                Assert.That(drive.Disk, Is.Null, "ejected");
            }
            finally
            {
                c128.Dispose();
                Directory.Delete(folder, true);
            }

            Assert.That(iec.DetachIecDevice(9), Is.True);
            Assert.That(c128.RealRomDrive(1), Is.Null);
            Assert.That(c128.BurstLleDrive, Is.Null);
            Assert.That(c128.KernalTrapEnabled, Is.True);
        }

        /// <summary>
        /// What the drive may write: a file mounted writable is a writable disk; mounted
        /// read-only it is write protected; bytes with no file behind them are write protected,
        /// so the drive's ROM refuses a write instead of losing it when the disk is taken out.
        /// </summary>
        [Test]
        public void RealRomDrive_WriteProtection_FollowsTheMount()
        {
            C128Machine c128 = NewMachine();
            IIecBusMachine iec = c128;
            IStorageMountable storage = c128;
            c128.RealRomDriveAttach.ResetMachine = false;
            Assert.That(iec.AttachIecDevice(8, IecDeviceFactory.KindLle1571), Is.True);
            LleGcrDriveBoard drive = (LleGcrDriveBoard)c128.RealRomDrive(0)!;

            string folder = Path.Combine(Path.GetTempPath(), "rc-c128-wp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "blank.d64");
            try
            {
                File.WriteAllBytes(path, new byte[174848]);

                Assert.That(storage.MountFile("drive", 0, path, readOnly: false), Is.True);
                Assert.That(drive.Mechanism.WriteProtected, Is.False, "file mounted writable");
                Assert.That(storage.GetMountInfo("drive", 0)!.Value.IsReadOnly, Is.False);

                Assert.That(storage.MountFile("drive", 0, path, readOnly: true), Is.True);
                Assert.That(drive.Mechanism.WriteProtected, Is.True, "file mounted read-only");
                Assert.That(storage.GetMountInfo("drive", 0)!.Value.IsReadOnly, Is.True);

                using MemoryStream bytes = new MemoryStream(new byte[174848]);
                Assert.That(storage.Mount("drive", 0, bytes, "blank.d64", readOnly: false), Is.True);
                Assert.That(drive.Mechanism.WriteProtected, Is.True, "no file behind the bytes");
                Assert.That(storage.GetMountInfo("drive", 0)!.Value.IsReadOnly, Is.True);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The set-up for GEOS and plain 8502 work with a real-ROM drive: trap off, 8502 first,
        /// burst on. The detach puts back only the trap and the burst wiring.
        /// </summary>
        [Test]
        public void TrapOff_8502First_BurstOn_IsASetUpOfItsOwn()
        {
            C128Machine c128 = NewMachine();
            IIecBusMachine iec = c128;
            c128.RealRomDriveAttach.StartWithZ80 = false;

            Assert.That(iec.AttachIecDevice(8, IecDeviceFactory.KindLle1571), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(c128.KernalTrapEnabled, Is.False, "the KERNAL talks to the drive ROM");
                Assert.That(c128.Z80FirstBoot, Is.False, "8502 first");
                Assert.That(c128.BurstFastSerialInputsEnabled, Is.True, "burst wired");
                Assert.That(c128.BurstReceiveWholeByte, Is.True);
                Assert.That(c128.BurstLleDrive, Is.Not.Null);
                Assert.That(c128.BurstLleDrive!.BurstWiringEnabled, Is.True, "the drive's side is wired too");
            });

            Assert.That(iec.DetachIecDevice(8), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(c128.KernalTrapEnabled, Is.True);
                Assert.That(c128.BurstFastSerialInputsEnabled, Is.False);
                Assert.That(c128.BurstLleDrive, Is.Null);
            });
        }

        /// <summary>
        /// Burst off with the trap off: the drive is on the bus for the slow serial lines only,
        /// and a Z80FirstBoot the user set by hand before the attach survives the detach.
        /// </summary>
        [Test]
        public void BurstOff_LeavesTheBurstFlagsOff_AndADetachKeepsWhatTheAttachDidNotSet()
        {
            C128Machine c128 = NewMachine();
            IIecBusMachine iec = c128;
            c128.RealRomDriveAttach.WireBurst = false;
            c128.RealRomDriveAttach.StartWithZ80 = false;
            c128.Z80FirstBoot = true;          // the user's own choice, not the attach's

            Assert.That(iec.AttachIecDevice(8, IecDeviceFactory.KindLle1571), Is.True);
            Assert.That(c128.KernalTrapEnabled, Is.False);
            Assert.That(c128.BurstFastSerialInputsEnabled, Is.False);
            Assert.That(c128.BurstLleDrive, Is.Null);

            Assert.That(iec.DetachIecDevice(8), Is.True);
            Assert.That(c128.KernalTrapEnabled, Is.True, "the attach turned the trap off, so the detach turns it on");
            Assert.That(c128.Z80FirstBoot, Is.True, "the attach did not set this, so the detach leaves it");
        }

        /// <summary>
        /// A detached real-ROM drive is let go: CIA #1 must not keep a handler that holds on to
        /// it. (Each attach used to add a handler to CIA #1 that was never removed.)
        /// </summary>
        [Test]
        public void DetachedDrive_IsNotKeptAliveByCia1()
        {
            C128Machine c128 = NewMachine();
            WeakReference drive = AttachAndDetach(c128);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.That(drive.IsAlive, Is.False, "the detached drive is still referenced by the machine");
            GC.KeepAlive(c128);
        }

        // In a method of its own, never inlined, so no local of the test keeps the drive alive.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference AttachAndDetach(C128Machine c128)
        {
            IIecBusMachine iec = c128;
            Assert.That(iec.AttachIecDevice(8, IecDeviceFactory.KindLle1571), Is.True);
            WeakReference drive = new WeakReference(c128.BurstLleDrive);
            Assert.That(drive.Target, Is.Not.Null, "the attach wired a drive");
            Assert.That(iec.DetachIecDevice(8), Is.True);
            return drive;
        }

        [Test]
        public void AttachLle1571_SetsBurstPosture_ThenDetachRestoresDefaults()
        {
            C128Machine c128 = new C128Machine();
            IIecBusMachine iec = c128;

            // Preconditions: default HLE posture.
            Assume.That(c128.KernalTrapEnabled, Is.True);
            Assume.That(c128.Z80FirstBoot, Is.False);

            // The genuine-ROM 1571 needs its ROM in <data folder>/Drives/1571/ROMs. When it is not
            // installed the attach throws, and the test fails with the folder and the file names.
            bool attached = iec.AttachIecDevice(8, IecDeviceFactory.KindLle1571);
            Assert.That(attached, Is.True, "the C128 refused the lle1571 drive at device 8");

            // Attached: the machine must be in the authentic CP/M burst posture.
            Assert.Multiple(() =>
            {
                Assert.That(c128.KernalTrapEnabled, Is.False, "HLE trap disabled for the genuine drive");
                Assert.That(c128.Z80FirstBoot, Is.True, "Z80-first boot for CP/M");
                Assert.That(c128.BurstFastSerialInputsEnabled, Is.True, "burst inputs wired");
                Assert.That(c128.BurstReceiveWholeByte, Is.True, "whole-byte burst receive");
            });

            // Detaching restores the plain-HLE, 8502-first defaults.
            Assert.That(iec.DetachIecDevice(8), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(c128.KernalTrapEnabled, Is.True, "HLE trap re-enabled");
                Assert.That(c128.Z80FirstBoot, Is.False, "back to 8502-first");
                Assert.That(c128.BurstFastSerialInputsEnabled, Is.False, "burst inputs released");
                Assert.That(c128.BurstReceiveWholeByte, Is.False);
            });
        }
    }
}
