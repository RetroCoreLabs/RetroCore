//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.MOS.VIA.MOS6522;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Lifecycle + wiring tests for the Macintosh classic-family machine. A
    /// real boot test requires a Mac ROM image; these run without one and
    /// verify the chip graph wires up cleanly and the public surface
    /// behaves as documented.
    /// </summary>
    [TestFixture]
    public class MacClassicMachineTests
    {
        // ── Construction ───────────────────────────────────────────────────

        [Test]
        public void Construct_Mac128_Has128KbRamNoScsi()
        {
            MacClassicMachine machine = new MacClassicMachine("128");
            Assert.That(machine.RamBytes, Is.EqualTo(128u * 1024u));
            Assert.That(machine.SCSI, Is.Null);
            Assert.That(machine.Model, Is.EqualTo(MacClassicModel.Mac128));
        }

        [Test]
        public void Construct_Mac512_Has512KbRamNoScsi()
        {
            MacClassicMachine machine = new MacClassicMachine("512");
            Assert.That(machine.RamBytes, Is.EqualTo(512u * 1024u));
            Assert.That(machine.SCSI, Is.Null);
            Assert.That(machine.Model, Is.EqualTo(MacClassicModel.Mac512));
        }

        [Test]
        public void Construct_MacPlus_Has4MbRamAndScsi()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            Assert.That(machine.RamBytes, Is.EqualTo(4u * 1024u * 1024u));
            Assert.That(machine.SCSI, Is.Not.Null);
            Assert.That(machine.Model, Is.EqualTo(MacClassicModel.MacPlus));
        }

        [Test]
        public void Construct_MacSE_Has4MbRamAndScsi()
        {
            MacClassicMachine machine = new MacClassicMachine("SE");
            Assert.That(machine.RamBytes, Is.EqualTo(4u * 1024u * 1024u));
            Assert.That(machine.SCSI, Is.Not.Null);
            Assert.That(machine.Model, Is.EqualTo(MacClassicModel.MacSE));
        }

        [Test]
        public void Construct_DefaultCtor_UsesPlus()
        {
            MacClassicMachine machine = new MacClassicMachine();
            Assert.That(machine.ConfigId, Is.EqualTo("Plus"));
            Assert.That(machine.Model, Is.EqualTo(MacClassicModel.MacPlus));
        }

        [Test]
        public void Variants_AreDistinctCatalogueMachines_OverSharedFolder()
        {
            // The compact-Mac family is split into unique [Machine] subclasses, each
            // pinning its own id but sharing the "Macintosh" folder. The base class
            // is the Plus; the subclasses select 128 / 512 / SE.
            Assert.That(new Mac128Machine().Model, Is.EqualTo(MacClassicModel.Mac128));
            Assert.That(new Mac512Machine().Model, Is.EqualTo(MacClassicModel.Mac512));
            Assert.That(new MacSEMachine().Model, Is.EqualTo(MacClassicModel.MacSE));
            // Each subclass IS-A MacClassicMachine (so the host treats them uniformly).
            Assert.That(new Mac128Machine(), Is.InstanceOf<MacClassicMachine>());
        }

        [Test]
        public void Construct_UnknownConfig_FallsBackToPlus()
        {
            MacClassicMachine machine = new MacClassicMachine("nonsense");
            Assert.That(machine.Model, Is.EqualTo(MacClassicModel.MacPlus));
        }

        [Test]
        public void Construct_AllChipsExposed()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            Assert.That(machine.Cpu68000, Is.Not.Null);
            Assert.That(machine.VIA, Is.Not.Null);
            Assert.That(machine.SCC, Is.Not.Null);
            Assert.That(machine.Swim, Is.Not.Null);
            Assert.That(machine.RTC, Is.Not.Null);
            Assert.That(machine.Video, Is.Not.Null);
            Assert.That(machine.Keyboard, Is.Not.Null);
            Assert.That(machine.HostFloppyDriver, Is.Not.Null);
            Assert.That(machine.Bus, Is.Not.Null);
        }

        // ── ROM load ───────────────────────────────────────────────────────

        [Test]
        public void LoadRom_With128Kb_ReturnsTrue()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            byte[] rom = new byte[128 * 1024];
            // Plant a reset vector at offset 0 so subsequent fetches go
            // somewhere sensible (SSP=$00040000, PC=$00400030).
            rom[0] = 0x00; rom[1] = 0x04; rom[2] = 0x00; rom[3] = 0x00;
            rom[4] = 0x00; rom[5] = 0x40; rom[6] = 0x00; rom[7] = 0x30;
            Assert.That(machine.LoadRom(rom), Is.True);
        }

        [Test]
        public void LoadRom_With256Kb_AcceptsForMacSE()
        {
            MacClassicMachine machine = new MacClassicMachine("SE");
            byte[] rom = new byte[256 * 1024];
            Assert.That(machine.LoadRom(rom), Is.True);
        }

        [Test]
        public void LoadRom_WithUnsupportedSize_ReturnsFalse()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            byte[] junk = new byte[1024];
            Assert.That(machine.LoadRom(junk), Is.False);
        }

        [Test]
        public void LoadRom_NullBytes_Throws()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            Assert.Throws<System.ArgumentNullException>(() => machine.LoadRom(null!));
        }

        // ── Overlay ────────────────────────────────────────────────────────

        [Test]
        public void Construct_OverlayInitiallyEnabled()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            Assert.That(machine.OverlayEnabled, Is.True);
        }

        [Test]
        public void Reset_ReenablesOverlay()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            byte[] rom = new byte[128 * 1024];
            machine.LoadRom(rom);
            // Boot-ROM-style sequence: set DDRA=all outputs, drive ORA to a
            // non-zero baseline so the next write actually crosses an XOR
            // boundary on PA4 (the 6522 elides PortA output events when ORA
            // doesn't change).
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x03, 0xFF); // DDRA = all outputs
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x01, 0x10); // ORA = 0x10 (PA4 high) — baseline
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x01, 0x00); // ORA = 0x00 (PA4 low) → overlay off
            Assert.That(machine.OverlayEnabled, Is.False);

            machine.Reset();
            Assert.That(machine.OverlayEnabled, Is.True);
        }

        [Test]
        public void Via_Pa4Toggle_FlipsOverlay()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            byte[] rom = new byte[128 * 1024];
            machine.LoadRom(rom);
            Assert.That(machine.OverlayEnabled, Is.True);

            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x03, 0xFF); // DDRA = all outputs
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x01, 0x10); // ORA = 0x10 — baseline (PA4 high)
            // Drive PA4 low → overlay off.
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x01, 0x00);
            Assert.That(machine.OverlayEnabled, Is.False);
            // Drive PA4 high → overlay on.
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x01, 0x10);
            Assert.That(machine.OverlayEnabled, Is.True);
        }

        // ── Lifecycle ──────────────────────────────────────────────────────

        [Test]
        public void Reset_DoesNotThrow_WithoutRomLoaded()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            Assert.DoesNotThrow(() => machine.Reset());
        }

        // ── ROM loader ─────────────────────────────────────────────────────

        [Test]
        public void RomLoader_ComputeChecksum_MatchesBigEndianHeader()
        {
            byte[] rom = new byte[16];
            rom[0] = 0x4D; rom[1] = 0x1F; rom[2] = 0x81; rom[3] = 0x72;
            uint checksum = MacRomLoader.ComputeChecksum(rom);
            Assert.That(checksum, Is.EqualTo(MacRomLoader.CHECKSUM_MAC_PLUS_V3));
        }

        // A patched ROM still states the checksum of the original. Its name comes first here, as it
        // did in the folder where the Macintosh Plus was started with it and stopped in its self test.
        [Test]
        public void RomLoader_TakesTheRomThatAddsUp_BeforeAPatchedOneWithTheSameNumber()
        {
            string folder = Path.Combine(Path.GetTempPath(), "MacRomLoader-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                byte[] stock = { 0x00, 0x00, 0x33, 0x33, 0x11, 0x11, 0x22, 0x22 };
                byte[] patched = { 0x00, 0x00, 0x33, 0x33, 0x11, 0x11, 0x22, 0x99 };
                File.WriteAllBytes(Path.Combine(folder, "a patched.ROM"), patched);
                Assert.That(MacRomLoader.TryLoadRomByChecksum(folder, 0x3333, out byte[] only), Is.True);
                Assert.That(only, Is.EqualTo(patched), "the patched one when there is no other");

                File.WriteAllBytes(Path.Combine(folder, "b stock.ROM"), stock);
                Assert.That(MacRomLoader.TryLoadRomByChecksum(folder, 0x3333, out byte[] found), Is.True);
                Assert.That(found, Is.EqualTo(stock));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void RomLoader_GetExpectedChecksum_KnownConfigs()
        {
            // The 128K and 512K take their own 64 KB ROMs (the Plus image stood in for them while
            // no 64 KB ROM was on this box; since 2026-11-02 the real ones are).
            Assert.That(MacRomLoader.GetExpectedChecksum("128"),
                        Is.EqualTo(MacRomLoader.CHECKSUM_MAC_128K));
            Assert.That(MacRomLoader.GetExpectedChecksum("512"),
                        Is.EqualTo(MacRomLoader.CHECKSUM_MAC_512K));
            Assert.That(MacRomLoader.GetExpectedChecksum("Plus"),
                        Is.EqualTo(MacRomLoader.CHECKSUM_MAC_PLUS_V3));
            Assert.That(MacRomLoader.GetExpectedChecksum("SE"),
                        Is.EqualTo(MacRomLoader.CHECKSUM_MAC_SE));
            Assert.That(MacRomLoader.GetExpectedChecksum("unknown"), Is.EqualTo(0u));
        }

        [Test]
        public void RomLoader_GetRomName_KnownChecksum()
        {
            Assert.That(MacRomLoader.GetRomName(MacRomLoader.CHECKSUM_MAC_PLUS_V3),
                        Is.EqualTo("Mac Plus v3 (patched)"));
            Assert.That(MacRomLoader.GetRomName(MacRomLoader.CHECKSUM_MAC_SE),
                        Is.EqualTo("Mac SE"));
        }

        // ── HostFloppyDriver ────────────────────────────────────────────────────────

        [Test]
        public void HostFloppyDriver_LoadFloppyImage_AcceptsBytes()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            byte[] image = new byte[800 * 1024];
            Assert.DoesNotThrow(() => machine.HostFloppyDriver.LoadFloppyImage(0, image));
        }

        [Test]
        public void HostFloppyDriver_EjectFloppy_DoesNotThrow()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            byte[] image = new byte[800 * 1024];
            machine.HostFloppyDriver.LoadFloppyImage(0, image);
            Assert.DoesNotThrow(() => machine.HostFloppyDriver.EjectFloppy(0));
        }

        [Test]
        public void HostFloppyDriver_DriveCount_DefaultIsTwo()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            Assert.That(machine.HostFloppyDriver.DriveCount, Is.EqualTo(2));
        }

        // ── Reset blanks RAM ───────────────────────────────────────────────

        [Test]
        public void Reset_DoesNotThrow_OnMacSE()
        {
            MacClassicMachine machine = new MacClassicMachine("SE");
            Assert.DoesNotThrow(() => machine.Reset());
        }

        // ── VIA gap-decoded address layout ─────────────────────────────────
        //
        // The Mac SE/Plus/IIci wires the 6522 VIA with each register at a
        // +0x200 byte stride from $E80000 (register-select on address bits
        // 9-12). The legacy chip used a `(addr >> 9) & 0xF` decode for this.
        // The NuGet chip uses canonical `(addr - start) & 0xF`, so the
        // MacClassicMachine wraps it in GappedAddressDecoder. These tests
        // verify the wrapper actually translates correctly — without the
        // wrapper, every register access at $E80000 + N*0x200 would land
        // on register 0 (since the low 4 bits of any 0x200-aligned address
        // are always zero).

        [Test]
        public void VIA_GappedDecode_WriteAndReadBack_DDRA_At_E80600()
        {
            // DDRA = register 3 → Mac bus address $E80000 + 3 * 0x200 = $E80600.
            const uint DDRA_ADDR = 0xE80600u;
            MacClassicMachine machine = new MacClassicMachine("Plus");

            machine.Bus.WriteMemory(DDRA_ADDR, 0xAB);
            byte readBack = machine.Bus.ReadMemory(DDRA_ADDR);

            Assert.That(readBack, Is.EqualTo(0xAB),
                "VIA DDRA round-trip failed — GappedAddressDecoder is not translating $E80600 to chip register 3.");
        }

        // ── Floppy mode (patched-ROM path + real IWM) ────────────────────────

        [Test]
        public void FloppyMode_DefaultIsTheRealChip()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            Assert.Multiple(() =>
            {
                Assert.That(machine.FloppyMode, Is.EqualTo(MacFloppyMode.EmulatedChip), "the ROM as shipped drives the emulated floppy chip by default");
                Assert.That(machine.Swim, Is.Not.Null);
                Assert.That(machine.Swim.HasMedia(0), Is.False, "no disk until one is mounted");
            });
        }

        [Test]
        public void FloppyOption_SwitchesThePathAtRunTime_EjectsTheDisks_AndRewritesTheRom()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            // A 128 KB image with no .Sony driver header: the patch does not apply, so the two
            // paths install the same bytes; what the test checks is the switch itself.
            byte[] rom = new byte[128 * 1024];
            for (int i = 0; i < rom.Length; i++) rom[i] = (byte)(i * 7);
            Assert.That(machine.LoadRom(rom), Is.True);

            // Mount a disk on the chip path, then switch to the patched-ROM path: the disk is ejected
            // (the two paths keep their disks in different places) and the path changes.
            byte[] image = new byte[800 * 1024];
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(image))
            {
                Assert.That(machine.Storage.Mount("floppy", 0, ms, "a.img", readOnly: true), Is.True);
            }
            Assert.That(machine.Swim.HasMedia(0), Is.True, "on the chip path the chip sees the disk");

            machine.ConfigureFromArgs(new[] { "--floppy=patched-rom" });
            Assert.Multiple(() =>
            {
                Assert.That(machine.FloppyMode, Is.EqualTo(MacFloppyMode.PatchedRom));
                Assert.That(machine.Storage.IsMounted("floppy", 0), Is.False, "the switch ejects the floppies");
                Assert.That(machine.Swim.HasMedia(0), Is.False);
            });

            // On the patched-ROM path a mount goes to the host-served driver, not to the chip.
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(image))
            {
                Assert.That(machine.Storage.Mount("floppy", 0, ms, "b.img", readOnly: true), Is.True);
            }
            Assert.Multiple(() =>
            {
                Assert.That(machine.HostFloppyDriver.IsMounted(0), Is.True);
                Assert.That(machine.Swim.HasMedia(0), Is.False);
            });

            // Back to the chip, and the ROM window still holds the image (the patch did not apply).
            machine.ConfigureFromArgs(new[] { "--floppy=chip" });
            Assert.Multiple(() =>
            {
                Assert.That(machine.FloppyMode, Is.EqualTo(MacFloppyMode.EmulatedChip));
                Assert.That(machine.HostFloppyDriver.IsMounted(0), Is.False, "the switch ejects the floppies");
                Assert.That(machine.Bus.ReadMemory(0x400000), Is.EqualTo(rom[0]));
                Assert.That(machine.Bus.ReadMemory(0x400000 + 0x1234), Is.EqualTo(rom[0x1234]));
            });

            // Same value again is a no-op; a wrong value is refused.
            machine.ConfigureFromArgs(new[] { "--floppy=chip" });
            Assert.Throws<System.ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--floppy=tape" }));
        }

        [Test]
        public void IwmMode_ExposesSwimController()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            Assert.Multiple(() =>
            {
                Assert.That(machine.FloppyMode, Is.EqualTo(MacFloppyMode.EmulatedChip));
                Assert.That(machine.Swim, Is.Not.Null, "chip path wires the real SWIM1 controller");
            });
        }

        [Test]
        public void IwmMode_FloppyMount_RoutesToStorageManager()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            byte[] image = new byte[800 * 1024];
            using System.IO.MemoryStream ms = new System.IO.MemoryStream(image);

            bool mounted = machine.Storage.Mount("floppy", 0, ms, "test.img", readOnly: true);
            Assert.Multiple(() =>
            {
                Assert.That(mounted, Is.True, "floppy must mount on the chip path");
                // In chip path the image is held by the StorageManager under "floppy0"
                // (SWIM1 reads it through its BlockReadCallback).
                Assert.That(machine.StorageManager.IsMounted("floppy0", 0), Is.True);
            });
        }

        /// <summary>
        /// The 128K and 512K have no SCSI port, so they list no hard-disk folder; the Plus and the SE
        /// have one and keep it. All four share the floppy folder.
        /// </summary>
        [Test]
        public void OnlyTheModelsWithScsi_ListAHardDiskFolder()
        {
            MacClassicMachine[] models = { new Mac128Machine(), new Mac512Machine(), new MacClassicMachine(), new MacSEMachine() };
            bool[] hasScsi = { false, false, true, true };
            for (int m = 0; m < models.Length; m++)
            {
                IReadOnlyList<MachineMediaInfo> dirs = models[m].GetMediaDirectories();
                bool hardDisks = false;
                bool disks = false;
                for (int i = 0; i < dirs.Count; i++)
                {
                    hardDisks |= dirs[i].MediaType == MachineMediaType.HardDisks;
                    disks |= dirs[i].MediaType == MachineMediaType.Disks;
                }
                string name = models[m].GetType().Name;
                Assert.That(hardDisks, Is.EqualTo(hasScsi[m]), name + ": a hard-disk folder only where there is a SCSI port");
                Assert.That(disks, Is.True, name + ": every compact Mac has the floppy folder");
            }
        }

        [Test]
        public void A400KDriveMachine_SaysBeforeTheMount_WhyAn800KFileCannotGoIn()
        {
            // A mount dialog asks the machine about every file it lists. The 512K answers from the
            // file's size: an 800K image gets the reason in plain words, a 400K one gets null, and the
            // Plus (800K drive) has no problem with either.
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RetroCore-mac-media-problem-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                string big = System.IO.Path.Combine(folder, "System 6.0.7.img");
                string small = System.IO.Path.Combine(folder, "System 1.1.img");
                System.IO.File.WriteAllBytes(big, new byte[800 * 1024]);
                System.IO.File.WriteAllBytes(small, new byte[400 * 1024]);

                MacClassicMachine mac512 = new MacClassicMachine("512", MacFloppyMode.EmulatedChip);
                string? problem = mac512.MediaProblem("floppy", 1, big);
                Assert.That(problem, Is.Not.Null, "the 512K refuses an 800K image up front");
                Assert.That(problem, Does.Contain("System 6.0.7.img").And.Contain("800 KB").And.Contain("400K"), "the reason names the file and what the drive reads");
                Assert.That(mac512.MediaProblem("floppy", 0, small), Is.Null, "a 400K image is fine");
                Assert.That(mac512.MediaProblem("floppy", 0, System.IO.Path.Combine(folder, "missing.img")), Is.Null, "a file that cannot be measured is left to the mount");
                Assert.That(mac512.MediaProblem("scsi", 0, big), Is.Null, "the 512K has no SCSI slot, so there is nothing to say");

                MacClassicMachine plus = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
                Assert.That(plus.MediaProblem("floppy", 0, big), Is.Null, "the Plus has an 800K drive and reads it");
            }
            finally
            {
                System.IO.Directory.Delete(folder, recursive: true);
            }
        }

        [Test]
        public void A400KDriveMachine_RefusesAn800KImage_AndTakesA400KOne()
        {
            // The 512K's drive is single-sided 400K and its ROM knows MFS only; an 800K image is a
            // double-sided HFS disk the real machine cannot read. The mount is refused with the
            // reason logged, not handed to the ROM to reject with its initialize dialog.
            MacClassicMachine machine = new MacClassicMachine("512", MacFloppyMode.EmulatedChip);
            using (System.IO.MemoryStream big = new System.IO.MemoryStream(new byte[800 * 1024]))
            {
                Assert.That(machine.Storage.Mount("floppy", 0, big, "eight-hundred.img", readOnly: true), Is.False, "an 800K image is refused");
                Assert.That(machine.StorageManager.IsMounted("floppy0", 0), Is.False);
            }
            using (System.IO.MemoryStream small = new System.IO.MemoryStream(new byte[400 * 1024]))
            {
                Assert.That(machine.Storage.Mount("floppy", 0, small, "four-hundred.img", readOnly: true), Is.True, "a 400K image mounts");
                Assert.That(machine.StorageManager.IsMounted("floppy0", 0), Is.True);
            }
            MacClassicMachine plus = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            using (System.IO.MemoryStream big = new System.IO.MemoryStream(new byte[800 * 1024]))
            {
                Assert.That(plus.Storage.Mount("floppy", 0, big, "eight-hundred.img", readOnly: true), Is.True, "the Plus's 800K drive takes it");
            }
        }

        [Test]
        public void PatchedRom_FloppyMount_RoutesToTheHostDriver()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            byte[] image = new byte[800 * 1024];
            using System.IO.MemoryStream ms = new System.IO.MemoryStream(image);

            // In patched-ROM path the image goes to HostFloppyDriver, NOT the StorageManager.
            bool mounted = machine.Storage.Mount("floppy", 0, ms, "test.img", readOnly: false);
            Assert.Multiple(() =>
            {
                Assert.That(mounted, Is.True);
                Assert.That(machine.StorageManager.IsMounted("floppy0", 0), Is.False,
                    "patched-ROM path does not back the floppy with the StorageManager");
            });
        }

        [Test]
        public void PatchedRom_SecondFloppyUnit_ReachesHostDriverDrive1_AndTheSlotFollowsTheDrive()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            byte[] image = new byte[800 * 1024];
            using System.IO.MemoryStream ms = new System.IO.MemoryStream(image);

            Assert.That(machine.Storage.Mount("floppy", 1, ms, "second.img", readOnly: false), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(machine.HostFloppyDriver.IsMounted(1), Is.True, "the external drive holds the disk");
                Assert.That(machine.HostFloppyDriver.IsMounted(0), Is.False, "the internal drive is still empty");
                Assert.That(machine.Storage.IsMounted("floppy", 1), Is.True, "the slot asks the drive");
                Assert.That(machine.Storage.IsMounted("floppy", 0), Is.False);
            });

            // A guest eject (reported by HostFloppyDriver) releases the unit in the registry too.
            machine.HostFloppyDriver.EjectFloppy(1);
            Assert.That(machine.Storage.IsMounted("floppy", 1), Is.False, "the slot follows the drive after an eject");
        }

        [Test]
        public void IwmMode_SecondFloppyUnit_IsReadByTheSwimExternalDrive()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            byte[] image = new byte[800 * 1024];
            using System.IO.MemoryStream ms = new System.IO.MemoryStream(image);

            Assert.That(machine.Storage.Mount("floppy", 1, ms, "second.img", readOnly: false), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(machine.StorageManager.IsMounted("floppy0", 1), Is.True);
                Assert.That(machine.Swim!.HasMedia(1), Is.True, "SWIM drive 1 (external) sees unit 1");
                Assert.That(machine.Swim!.HasMedia(0), Is.False, "SWIM drive 0 (internal) is empty");
            });

            Assert.That(machine.Storage.Unmount("floppy", 1), Is.True);
            Assert.That(machine.Swim!.HasMedia(1), Is.False);
        }

        // ── Overlay: SE leaves it on the first RAM write, the others through PA4 ──

        [Test]
        public void Overlay_MacSE_EndsOnTheFirstWriteToRam_NotOnPortA()
        {
            MacClassicMachine se = new MacClassicMachine("SE", MacFloppyMode.EmulatedChip);
            byte[] rom = SyntheticRom(256 * 1024);
            Assert.That(se.LoadRom(rom), Is.True);
            se.Reset();
            Assert.That(se.OverlayEnabled, Is.True, "power-on: ROM over RAM");
            Assert.That(se.Bus.ReadMemory(0x1000), Is.EqualTo(rom[0x1000]), "a read in overlay mode sees the ROM");

            // VIA Port A bit 4 is the floppy drive select on the SE; it must not touch the overlay.
            se.Bus.WriteMemory(0xEFE1FE + 0x600, 0xFF); // DDRA all output
            se.Bus.WriteMemory(0xEFE1FE + 0x200, 0x10); // ORA with PA4 high (a Port A change)
            se.Bus.WriteMemory(0xEFE1FE + 0x200, 0x00); // ORA with PA4 low
            Assert.That(se.OverlayEnabled, Is.True, "PA4 does not end the SE overlay");

            // The first write to RAM address space ends it, and the write lands in RAM.
            se.Bus.WriteMemory(0x2000, 0x5A);
            Assert.Multiple(() =>
            {
                Assert.That(se.OverlayEnabled, Is.False, "a write to RAM ends the SE overlay");
                Assert.That(se.Bus.ReadMemory(0x2000), Is.EqualTo(0x5A), "the write reached RAM");
                Assert.That(se.Bus.ReadMemory(0x1000), Is.Not.EqualTo(rom[0x1000]).Or.EqualTo(0), "RAM, not ROM, is visible now");
            });

            // PA4 going high afterwards must not bring the ROM back.
            se.Bus.WriteMemory(0xEFE1FE + 0x200, 0x10);
            Assert.That(se.OverlayEnabled, Is.False, "PA4 high does not re-enable the SE overlay");
        }

        [Test]
        public void Overlay_MacPlus_IsControlledByPortA_Bit4()
        {
            MacClassicMachine plus = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            Assert.That(plus.LoadRom(SyntheticRom(128 * 1024)), Is.True);
            plus.Reset();
            Assert.That(plus.OverlayEnabled, Is.True);
            plus.Bus.WriteMemory(0x2000, 0x5A);
            Assert.That(plus.OverlayEnabled, Is.True, "a RAM write does not end the Plus overlay");
            plus.Bus.WriteMemory(0xEFE1FE + 0x600, 0xFF); // DDRA all output
            plus.Bus.WriteMemory(0xEFE1FE + 0x200, 0x10); // PA4 high (the ROM's power-on state)
            plus.Bus.WriteMemory(0xEFE1FE + 0x200, 0x00); // PA4 low
            Assert.That(plus.OverlayEnabled, Is.False, "PA4 low ends the Plus overlay");
        }

        // ── ADB: Mac SE only ───────────────────────────────────────────────

        [Test]
        public void Adb_OnlyTheMacSE_HasATransceiverAndBus()
        {
            Assert.Multiple(() =>
            {
                MacClassicMachine se = new MacClassicMachine("SE", MacFloppyMode.EmulatedChip);
                Assert.That(se.AdbBus, Is.Not.Null, "the SE's keyboard and mouse hang on ADB");
                Assert.That(se.AdbModem, Is.Not.Null);
                Assert.That(new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip).AdbBus, Is.Null, "the Plus has the M0110 keyboard and a quadrature mouse");
                Assert.That(new MacClassicMachine("128", MacFloppyMode.EmulatedChip).AdbBus, Is.Null);
            });
        }

        [Test]
        public void Adb_MacSE_PortB_Bit3_ReadsHigh_WhileNoAdbInterruptIsPending()
        {
            MacClassicMachine se = new MacClassicMachine("SE", MacFloppyMode.EmulatedChip);
            // DDRB all input, then read ORB: PB3 is /ADB.INT and idles high.
            se.Bus.WriteMemory(0xEFE1FE + 0x400, 0x00);
            byte portB = se.Bus.ReadMemory(0xEFE1FE);
            Assert.That(portB & 0x08, Is.EqualTo(0x08), "PB3 reads 1 while the transceiver has no interrupt pending");
        }

        // ── ROM window: the board's address decode ─────────────────────────

        private static byte[] SyntheticRom(int size)
        {
            byte[] rom = new byte[size];
            for (int i = 0; i < size; i++) rom[i] = (byte)(i * 7 + (i >> 8));
            return rom;
        }

        private static uint FirstLong(byte[] rom)
        {
            return (uint)((rom[0] << 24) | (rom[1] << 16) | (rom[2] << 8) | rom[3]);
        }

        [Test]
        public void LoadRom_Plus_DecodesA17_RomIsUnselectedAt420000_AndMirroredAt440000()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            byte[] rom = SyntheticRom(128 * 1024);
            Assert.That(machine.LoadRom(rom), Is.True);
            uint first = machine.Bus.ReadMemory32(0x400000);
            Assert.Multiple(() =>
            {
                Assert.That(first, Is.EqualTo(FirstLong(rom)));
                Assert.That(machine.Bus.ReadMemory32(0x440000), Is.EqualTo(first), "A18 is not decoded: $440000 mirrors the ROM start");
                Assert.That(machine.Bus.ReadMemory32(0x480000), Is.EqualTo(first), "A19 is not decoded: $480000 mirrors the ROM start");
                Assert.That(machine.Bus.ReadMemory32(0x4C0000), Is.EqualTo(first), "the mirror repeats every 256 KB to the end of the window");
                Assert.That(machine.Bus.ReadMemory32(0x420000), Is.Not.EqualTo(first), "A17 is decoded: the ROM is not selected at $420000");
                Assert.That(machine.Bus.ReadMemory32(0x420000), Is.Not.EqualTo(machine.Bus.ReadMemory32(0x440000)),
                    "the Plus ROM's SCSI-present test compares these two longs and needs them to differ");
            });
        }

        [Test]
        public void LoadRom_MacSE_256KRom_FillsEach256KPeriod()
        {
            MacClassicMachine machine = new MacClassicMachine("SE", MacFloppyMode.EmulatedChip);
            byte[] rom = SyntheticRom(256 * 1024);
            Assert.That(machine.LoadRom(rom), Is.True);
            uint first = machine.Bus.ReadMemory32(0x400000);
            uint upperHalf = (uint)((rom[0x20000] << 24) | (rom[0x20001] << 16) | (rom[0x20002] << 8) | rom[0x20003]);
            Assert.Multiple(() =>
            {
                Assert.That(first, Is.EqualTo(FirstLong(rom)));
                Assert.That(machine.Bus.ReadMemory32(0x420000), Is.EqualTo(upperHalf), "A17 reaches the 256 KB ROM as an address line");
                Assert.That(machine.Bus.ReadMemory32(0x440000), Is.EqualTo(first), "A18 is not decoded");
            });
        }

        [Test]
        public void LoadRom_Mac512_MirrorsThePlusRomEvery128K_SoTheRomSeesNoScsi()
        {
            MacClassicMachine machine = new MacClassicMachine("512", MacFloppyMode.EmulatedChip);
            byte[] rom = SyntheticRom(128 * 1024);
            Assert.That(machine.LoadRom(rom), Is.True);
            uint first = machine.Bus.ReadMemory32(0x400000);
            Assert.Multiple(() =>
            {
                Assert.That(machine.Bus.ReadMemory32(0x420000), Is.EqualTo(first), "the 512K board does not decode A17");
                Assert.That(machine.Bus.ReadMemory32(0x440000), Is.EqualTo(first));
                Assert.That(machine.Bus.ReadMemory32(0x4E0000), Is.EqualTo(first));
            });
        }

        // ── SCSI hard-disk slot (Plus / SE only) ───────────────────────────

        [Test]
        public void Scsi_Slot_RegisteredOnPlus()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            bool found = false;
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Storage.StorageSlotDescriptor> slots = machine.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == "scsi")
                {
                    found = true;
                    Assert.That(slots[i].MediaCategory, Is.EqualTo(RetroCore.Abstractions.Machines.MachineMediaType.HardDisks));
                }
            }
            Assert.That(found, Is.True, "Mac Plus must expose a 'scsi' HardDisks slot.");
        }

        [Test]
        public void Scsi_Slot_RegisteredOnMacSE()
        {
            MacClassicMachine machine = new MacClassicMachine("SE");
            bool found = false;
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Storage.StorageSlotDescriptor> slots = machine.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].SlotId == "scsi") found = true;
            Assert.That(found, Is.True, "Mac SE must expose a 'scsi' HardDisks slot.");
        }

        [Test]
        public void Scsi_Slot_NotRegisteredOn128()
        {
            MacClassicMachine machine = new MacClassicMachine("128");
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Storage.StorageSlotDescriptor> slots = machine.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
                Assert.That(slots[i].SlotId, Is.Not.EqualTo("scsi"), "Mac 128K has no SCSI — must not expose a 'scsi' slot.");
        }

        [Test]
        public void Scsi_Mount_AttachesTargetToNcr5380()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            byte[] hd = new byte[64 * 1024]; // small fake HD image
            using System.IO.MemoryStream ms = new System.IO.MemoryStream(hd);

            bool mounted = machine.Storage.Mount("scsi", 0, ms, "fake-hd.img", readOnly: false);
            Assert.Multiple(() =>
            {
                Assert.That(mounted, Is.True, "SCSI image must mount on slot scsi unit 0.");
                Assert.That(machine.Storage.IsMounted("scsi", 0), Is.True);
                Assert.That(machine.GetScsiTarget(0), Is.Not.Null, "A SCSI hard-disk device must sit on the bus at SCSI ID 0.");
            });
        }

        [Test]
        public void Scsi_Unmount_DetachesTarget()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            byte[] hd = new byte[64 * 1024];
            using System.IO.MemoryStream ms = new System.IO.MemoryStream(hd);
            machine.Storage.Mount("scsi", 0, ms, "fake-hd.img", readOnly: false);

            bool unmounted = machine.Storage.Unmount("scsi", 0);
            Assert.Multiple(() =>
            {
                Assert.That(unmounted, Is.True);
                Assert.That(machine.Storage.IsMounted("scsi", 0), Is.False);
                Assert.That(machine.GetScsiTarget(0), Is.Null, "The SCSI hard-disk device must be forgotten after unmount.");
            });
        }

        [Test]
        public void VIA_GappedDecode_DistinctRegisters_DoNotAlias()
        {
            // DDRA (reg 3) and DDRB (reg 2) sit one 0x200-stride apart on the bus.
            // Without the gap decoder, both would land on register 0 and alias.
            const uint DDRA_ADDR = 0xE80600u; // reg 3
            const uint DDRB_ADDR = 0xE80400u; // reg 2

            MacClassicMachine machine = new MacClassicMachine("Plus");

            machine.Bus.WriteMemory(DDRA_ADDR, 0x55);
            machine.Bus.WriteMemory(DDRB_ADDR, 0xAA);

            Assert.Multiple(() =>
            {
                Assert.That(machine.Bus.ReadMemory(DDRA_ADDR), Is.EqualTo(0x55), "DDRA was aliased to DDRB.");
                Assert.That(machine.Bus.ReadMemory(DDRB_ADDR), Is.EqualTo(0xAA), "DDRB was aliased to DDRA.");
            });
        }

        /// <summary>
        /// What the Macintosh writes on a floppy from a file is in the file at once, in both drives, and
        /// the file is let go when the disk comes out.
        /// </summary>
        /// <param name="unit">The drive.</param>
        [TestCase(0)]
        [TestCase(1)]
        public void HostFloppy_WritesReachTheFile(int unit)
        {
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "host-floppy-" + unit + ".img");
            File.WriteAllBytes(path, new byte[800 * 1024]);
            try
            {
                MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
                Assert.That(machine.Storage.MountFile("floppy", unit, path, readOnly: false), Is.True);
                Assert.That(machine.Storage.IsMounted("floppy", unit), Is.True);
                Assert.That(machine.Storage.MountFile("floppy", unit, path, readOnly: false), Is.True, "the same file again");
                WriteBlockThroughTheDriver(machine, unit, 0x5A);
                Assert.That(ReadShared(path)[3 * 512], Is.EqualTo(0x5A), "in the file while the disk is in the drive");

                Assert.That(machine.Storage.Unmount("floppy", unit), Is.True);
                Assert.That(machine.Storage.IsMounted("floppy", unit), Is.False);
                using FileStream alone = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                Assert.That(alone.Length, Is.EqualTo(800 * 1024));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// A file marked read-only is a write-protected disk on the patched-ROM path, and the user is told.
        /// </summary>
        [Test]
        public void HostFloppy_FileMarkedReadOnly_IsWriteProtected()
        {
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "host-floppy-locked.img");
            File.WriteAllBytes(path, new byte[800 * 1024]);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
                Assert.That(machine.Storage.MountFile("floppy", 0, path, readOnly: false), Is.True);
                Assert.That(machine.Storage.MountNote("floppy", 0), Does.Contain("write-protected"));
                byte[] ram = new byte[0x10000];
                machine.HostFloppyDriver.SetMemoryAccessors(a => ram[a & 0xFFFF], (a, v) => ram[a & 0xFFFF] = v);
                machine.HostFloppyDriver.SetCpuRegisters(0x2000, 0x1000, 0x3000, 0);
                machine.HostFloppyDriver.WriteByte(0, 0);
                Assert.That(ram[0x3002], Is.EqualTo(0x80), "the drive status record says so too");
                Assert.That(machine.Storage.Unmount("floppy", 0), Is.True);
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }

        /// <summary>
        /// A disk the Macintosh ejects itself lets go of its file.
        /// </summary>
        [Test]
        public void HostFloppy_GuestEjectLetsGoOfTheFile()
        {
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "host-floppy-eject.img");
            File.WriteAllBytes(path, new byte[800 * 1024]);
            try
            {
                MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
                Assert.That(machine.Storage.MountFile("floppy", 0, path, readOnly: false), Is.True);
                WriteBlockThroughTheDriver(machine, 0, 0x5A);
                CallHostFloppy(machine, 2);   // csCode 7, Eject Disk
                Assert.That(machine.Storage.IsMounted("floppy", 0), Is.False);
                using FileStream alone = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                Assert.That(alone.Length, Is.EqualTo(800 * 1024));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// A file mount keeps the 400K rule of the 128K and 512K, and gives the disk to the emulated chip.
        /// </summary>
        [Test]
        public void ChipFloppy_FileMount_KeepsTheSingleSidedRule()
        {
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "chip-floppy.img");
            try
            {
                MacClassicMachine machine = new MacClassicMachine("512");
                File.WriteAllBytes(path, new byte[800 * 1024]);
                Assert.That(machine.Storage.MountFile("floppy", 0, path, readOnly: false), Is.False);
                File.WriteAllBytes(path, new byte[400 * 1024]);
                Assert.That(machine.Storage.MountFile("floppy", 0, path, readOnly: false), Is.True);
                Assert.That(machine.StorageManager.IsMounted("floppy0", 0), Is.True);
                Assert.That(machine.Storage.Unmount("floppy", 0), Is.True);
                Assert.That(machine.StorageManager.IsMounted("floppy0", 0), Is.False);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // Opens the drive and writes block 3, as the small driver in the ROM asks for it.
        private static void WriteBlockThroughTheDriver(MacClassicMachine machine, int unit, byte value)
        {
            // The ROM lies over RAM from power-on until its start-up code switches it off, so the
            // driver gets plain memory of its own.
            byte[] ram = new byte[0x10000];
            machine.HostFloppyDriver.SetMemoryAccessors(a => ram[a & 0xFFFF], (a, v) => ram[a & 0xFFFF] = v);
            machine.HostFloppyDriver.SetCpuRegisters(0x2000, 0x1000, 0x3000, (uint)unit);
            machine.HostFloppyDriver.WriteByte(0, 0);
            Assert.That(machine.HostFloppyDriver.TryTakeResult(out uint drive), Is.True);
            ram[0x2000 + 7] = 3;               // ioTrap: Write
            ram[0x2000 + 23] = (byte)drive;    // ioVRefNum
            ram[0x2000 + 34] = 0x80;           // ioBuffer = $8000
            ram[0x2000 + 38] = 2;              // ioReqCount = 512
            ram[0x1000 + 18] = 6;              // dCtlPosition = 3 * 512
            Array.Fill(ram, value, 0x8000, 512);
            CallHostFloppy(machine, 1);
            ram[0x2000 + 27] = 7;              // csCode 7, for a test that ejects the disk next
        }

        private static void CallHostFloppy(MacClassicMachine machine, byte function)
        {
            machine.HostFloppyDriver.SetCpuRegisters(0x2000, 0x1000, 0, 0);
            machine.HostFloppyDriver.WriteByte(0, function);
            Assert.That(machine.HostFloppyDriver.TryTakeResult(out uint result), Is.True);
            Assert.That(result, Is.Zero);
        }

        // Reads a file the machine still has open.
        private static byte[] ReadShared(string path)
        {
            using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return bytes;
        }
    }
}
