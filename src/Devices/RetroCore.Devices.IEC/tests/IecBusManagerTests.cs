//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Direct unit tests for <see cref="IecBusManager"/> — the address→kind map + attach/detach
    /// driver that every Commodore machine (through <see cref="IecDriveBay"/>) uses. The machine's
    /// hardware apply/detach is faked with recording delegates so the map/persistence logic is tested
    /// in isolation from any real bus wiring.
    /// </summary>
    [TestFixture]
    public class IecBusManagerTests
    {
        // A recording harness: the apply/detach delegates count calls and can be told to reject.
        private sealed class Harness
        {
            public readonly List<string> Applied = new List<string>();
            public readonly List<int> Detached = new List<int>();
            public int ChangedCount;
            public bool RejectAttach;
            public bool RejectDetach;

            public IecBusManager Create()
            {
                return new IecBusManager(
                    (dev, kind, device, info) => { Applied.Add(dev + ":" + kind); return !RejectAttach; },
                    (dev, kind) => { Detached.Add(dev); return !RejectDetach; },
                    () => ChangedCount++);
            }
        }

        [Test]
        public void SeedDefault_RecordsMap_WithoutApplying()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();

            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);
            mgr.SeedDefault(9, IecDeviceFactory.Kind1541);

            Assert.Multiple(() =>
            {
                Assert.That(h.Applied, Is.Empty, "seeding does not call apply");
                Assert.That(h.ChangedCount, Is.Zero, "seeding does not fire onChanged");
                Assert.That(mgr.KindAt(8), Is.EqualTo(IecDeviceFactory.Kind1541));
                Assert.That(mgr.Devices, Has.Count.EqualTo(2));
            });
        }

        [Test]
        public void Attach_ValidKind_UpdatesMap_AndFiresChanged()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();
            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);

            Assert.That(mgr.Attach(9, IecDeviceFactory.Kind1581, IecDeviceOptions.None), Is.True);

            Assert.Multiple(() =>
            {
                Assert.That(mgr.KindAt(9), Is.EqualTo(IecDeviceFactory.Kind1581));
                Assert.That(h.Applied, Does.Contain("9:1581"));
                Assert.That(h.ChangedCount, Is.EqualTo(1));
            });
        }

        [Test]
        public void Attach_UnknownKind_Rejected_WithoutApplying()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();

            Assert.That(mgr.Attach(9, "nonesuch", IecDeviceOptions.None), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(h.Applied, Is.Empty);
                Assert.That(mgr.KindAt(9), Is.Null);
            });
        }

        [Test]
        public void Attach_DriveAtPrinterAddress_Rejected()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();

            // A drive kind is only valid at 8..11; address 4 is a printer address.
            Assert.That(mgr.Attach(4, IecDeviceFactory.Kind1541, IecDeviceOptions.None), Is.False);
            Assert.That(h.Applied, Is.Empty, "the address check happens before apply");
        }

        [Test]
        public void Attach_MachineRejects_LeavesMapUnchanged()
        {
            Harness h = new Harness { RejectAttach = true };
            IecBusManager mgr = h.Create();
            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);

            Assert.That(mgr.Attach(8, IecDeviceFactory.Kind1581, IecDeviceOptions.None), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(h.Applied, Does.Contain("8:1581"), "apply was invoked");
                Assert.That(mgr.KindAt(8), Is.EqualTo(IecDeviceFactory.Kind1541), "map unchanged on rejection");
                Assert.That(h.ChangedCount, Is.Zero, "no onChanged on rejection");
            });
        }

        [Test]
        public void Detach_MappedAddress_RemovesEntry_AndFiresChanged()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();
            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);

            Assert.That(mgr.Detach(8), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(h.Detached, Does.Contain(8));
                Assert.That(mgr.KindAt(8), Is.Null, "removed from the map");
                Assert.That(h.ChangedCount, Is.EqualTo(1));
            });
        }

        [Test]
        public void Detach_UnmappedAddress_ReturnsFalse()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();

            Assert.That(mgr.Detach(10), Is.False);
            Assert.That(h.Detached, Is.Empty);
        }

        [Test]
        public void Detach_MachineRefuses_KeepsEntry()
        {
            Harness h = new Harness { RejectDetach = true };
            IecBusManager mgr = h.Create();
            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);

            Assert.That(mgr.Detach(8), Is.False);
            Assert.That(mgr.KindAt(8), Is.EqualTo(IecDeviceFactory.Kind1541), "entry kept when the machine refuses");
        }

        [Test]
        public void Devices_AreOrderedAscendingByAddress()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();
            mgr.SeedDefault(11, IecDeviceFactory.Kind1541);
            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);
            mgr.SeedDefault(9, IecDeviceFactory.Kind1541);

            IReadOnlyList<KeyValuePair<int, string>> devices = mgr.Devices;
            Assert.Multiple(() =>
            {
                Assert.That(devices[0].Key, Is.EqualTo(8));
                Assert.That(devices[1].Key, Is.EqualTo(9));
                Assert.That(devices[2].Key, Is.EqualTo(11));
            });
        }

        [Test]
        public void WriteState_ThenReadState_RestoresNonDefault_AndIgnoresNonDeviceKeys()
        {
            Harness src = new Harness();
            IecBusManager source = src.Create();
            source.SeedDefault(8, IecDeviceFactory.Kind1541);
            source.Attach(9, IecDeviceFactory.Kind1581, IecDeviceOptions.None);

            DictionaryMachineState state = new DictionaryMachineState();
            source.WriteState(state);
            // A foreign key that shares the "iec." prefix but is NOT a device number must be ignored.
            state.Write("iec.transport", "bitlevel");

            // A fresh manager seeded with the same default (8 → 1541) restores the saved map.
            Harness dst = new Harness();
            IecBusManager restored = dst.Create();
            restored.SeedDefault(8, IecDeviceFactory.Kind1541);
            restored.ReadState(new DictionaryMachineState(state.Values), null);

            Assert.Multiple(() =>
            {
                Assert.That(restored.KindAt(9), Is.EqualTo(IecDeviceFactory.Kind1581), "1581 re-attached at 9");
                Assert.That(dst.Applied, Does.Contain("9:1581"));
                // 8 matched the seeded default → no re-attach; the transport key parsed to no device → skipped.
                Assert.That(dst.Applied, Does.Not.Contain("8:1541"), "seeded default not re-applied");
                Assert.That(restored.KindAt(8), Is.EqualTo(IecDeviceFactory.Kind1541));
            });
        }

        // ── The genuine-ROM 1571 is never built without its ROM ──
        //
        // These tests put an EMPTY temporary data folder in use, so the drive's ROM folder
        // (<data folder>/Drives/1571/ROMs) does not exist whatever is installed on this PC.

        /// <summary>
        /// With no ROM installed and none handed in, the factory builds no 1571: it throws, and the
        /// text names the drive, both file names, the size and the folder searched. (Before, it
        /// built a drive running on all-zero ROM bytes that never answered on the bus.)
        /// </summary>
        [Test]
        public void Create_Lle1571_NoRomInstalled_ThrowsNamingTheFolderAndTheFileNames()
        {
            string temp = Path.Combine(Path.GetTempPath(), "RetroCore-Iec-NoRom-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                using (RetroCorePaths.UseFoldersUntilDisposed(temp, temp))
                {
                    FileNotFoundException? error = Assert.Throws<FileNotFoundException>(
                        () => IecDeviceFactory.Create(IecDeviceFactory.KindLle1571, 8, IecDeviceOptions.None));

                    Assert.That(error, Is.Not.Null);
                    string text = error!.Message;
                    Assert.That(text, Does.Contain("Commodore 1571 disk drive"));
                    Assert.That(text, Does.Contain("1571-rom.310654-05.bin"));
                    Assert.That(text, Does.Contain("1571cr-rom.318047-02.bin"));
                    Assert.That(text, Does.Contain("32768 bytes"));
                    Assert.That(text, Does.Contain(Path.Combine(temp, "Drives", "1571", "ROMs")));
                }
            }
            finally
            {
                Directory.Delete(temp, recursive: true);
            }
        }

        /// <summary>
        /// ROM bytes handed in are used as they are (no file is needed), and bytes of the wrong
        /// size are refused instead of being swapped for all-zero bytes.
        /// </summary>
        [Test]
        public void Create_Lle1571_RomHandedIn_BuildsTheDrive_AndAWrongSizeIsRefused()
        {
            string temp = Path.Combine(Path.GetTempPath(), "RetroCore-Iec-NoRom-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                using (RetroCorePaths.UseFoldersUntilDisposed(temp, temp))
                {
                    IecDeviceOptions good = new IecDeviceOptions { RomBytes = new byte[Lle.Lle1571Drive.RomImageSize] };
                    IECDevice device = IecDeviceFactory.Create(IecDeviceFactory.KindLle1571, 9, good);
                    Assert.That(device, Is.InstanceOf<Lle.Lle1571Drive>());
                    Assert.That(((Lle.Lle1571Drive)device).HasRom, Is.True);

                    IecDeviceOptions wrong = new IecDeviceOptions { RomBytes = new byte[16] };
                    ArgumentException? error = Assert.Throws<ArgumentException>(
                        () => IecDeviceFactory.Create(IecDeviceFactory.KindLle1571, 9, wrong));
                    Assert.That(error!.Message, Does.Contain("16 bytes"));
                }
            }
            finally
            {
                Directory.Delete(temp, recursive: true);
            }
        }

        /// <summary>
        /// An attach that fails for a missing ROM changes nothing: the machine's apply is not
        /// called, the map keeps the earlier device and no change is signalled.
        /// </summary>
        [Test]
        public void Attach_Lle1571_NoRomInstalled_Throws_AndLeavesTheMapAsItWas()
        {
            string temp = Path.Combine(Path.GetTempPath(), "RetroCore-Iec-NoRom-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                using (RetroCorePaths.UseFoldersUntilDisposed(temp, temp))
                {
                    Harness h = new Harness();
                    IecBusManager mgr = h.Create();
                    mgr.SeedDefault(8, IecDeviceFactory.Kind1541);

                    Assert.Throws<FileNotFoundException>(
                        () => mgr.Attach(8, IecDeviceFactory.KindLle1571, IecDeviceOptions.None));

                    Assert.Multiple(() =>
                    {
                        Assert.That(h.Applied, Is.Empty, "no device was handed to the machine");
                        Assert.That(mgr.KindAt(8), Is.EqualTo(IecDeviceFactory.Kind1541), "the earlier device stays");
                        Assert.That(h.ChangedCount, Is.Zero);
                    });
                }
            }
            finally
            {
                Directory.Delete(temp, recursive: true);
            }
        }

        /// <summary>
        /// Putting saved devices back: a saved 1571 whose ROM is not installed is left out, every
        /// other saved device is still attached, and then the error is thrown on with the device
        /// number, the folder and the file names in its text.
        /// </summary>
        [Test]
        public void ReadState_SavedLle1571_NoRomInstalled_AttachesTheOthers_ThenThrows()
        {
            string temp = Path.Combine(Path.GetTempPath(), "RetroCore-Iec-NoRom-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                using (RetroCorePaths.UseFoldersUntilDisposed(temp, temp))
                {
                    DictionaryMachineState state = new DictionaryMachineState();
                    state.Write("iec.8", IecDeviceFactory.KindLle1571);
                    state.Write("iec.9", IecDeviceFactory.Kind1581);

                    Harness h = new Harness();
                    IecBusManager mgr = h.Create();
                    mgr.SeedDefault(8, IecDeviceFactory.Kind1541);
                    mgr.SeedDefault(9, IecDeviceFactory.Kind1541);

                    FileNotFoundException? error = Assert.Throws<FileNotFoundException>(
                        () => mgr.ReadState(new DictionaryMachineState(state.Values), null));

                    Assert.Multiple(() =>
                    {
                        Assert.That(mgr.KindAt(9), Is.EqualTo(IecDeviceFactory.Kind1581), "the other saved device was attached");
                        Assert.That(h.Applied, Does.Contain("9:1581"));
                        Assert.That(mgr.KindAt(8), Is.EqualTo(IecDeviceFactory.Kind1541), "device 8 keeps the drive it had");
                        Assert.That(error!.Message, Does.Contain("IEC device 8 (lle1571) was not attached"));
                        Assert.That(error.Message, Does.Contain("1571-rom.310654-05.bin"));
                        Assert.That(error.Message, Does.Contain(Path.Combine(temp, "Drives", "1571", "ROMs")));
                    });
                }
            }
            finally
            {
                Directory.Delete(temp, recursive: true);
            }
        }
    }
}
