//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Construction + chip-graph wiring smoke tests for <see cref="MacIIciMachine"/>.
    /// </summary>
    [TestFixture]
    public class MacIIciMachineTests
    {
        /// <summary>
        /// The default machine has 8 MB of RAM and a 13-inch 640x480 display.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this says 8 MB again</b></para>
        /// It was 8 MB, dropped to 2 MB on 2026-06-10 because the BANKED 8 MB layout corrupted
        /// the ROM's 68030 page table and crashed before video. The layout is a single contiguous
        /// block now, so that reason has gone — and measuring settles it: on 10 September 2026,
        /// 2, 4 and 8 MB each paint the dithered grey desktop with an identical 153 600 lit
        /// pixels, while 16 MB and above paint nothing at all.
        ///
        /// <para>8 MB is therefore the largest size that works, and the ceiling sits exactly on
        /// the 24-bit addressing limit of 2^23 bytes. The real IIci takes 128 MB, so there is
        /// more to win here, but it needs the 32-bit path and that is not done.</para>
        /// </remarks>
        [Test]
        public void DefaultConstructor_Initialises_With_8MB_RAM_And_13Inch_Display()
        {
            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.Config.RamBytes, Is.EqualTo(8u * 1024u * 1024u),
                "the default was raised from 2 MB to 8 MB, the largest size measured to paint.");
            Assert.That(machine.Rbv.HorizontalResolution, Is.EqualTo(640));
            Assert.That(machine.Rbv.VerticalResolution, Is.EqualTo(480));
        }

        [Test]
        public void Construction_AllChips_Wired_NonNull()
        {
            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.Via1, Is.Not.Null);
            Assert.That(machine.Scc, Is.Not.Null);
            Assert.That(machine.Rbv, Is.Not.Null);
            Assert.That(machine.Asc, Is.Not.Null);
            Assert.That(machine.Scsi, Is.Not.Null);
            Assert.That(machine.AdbBus, Is.Not.Null);
            Assert.That(machine.AdbModem, Is.Not.Null);
            Assert.That(machine.Fpu, Is.Not.Null);
            Assert.That(machine.Cpu68030, Is.Not.Null);
        }

        [Test]
        public void Rbv_IsRegistered_With_DeviceScheduler()
        {
            // The RBV migrated from a manual per-instruction _rbv.Tick() call onto the
            // canonical DeviceScheduler (RegisterDeviceByInterval at interval 1, so it
            // ticks every CPU cycle — preserving the old sub-frame VBL cadence). Assert
            // the scheduler exists and lists the RBV by its registered name.
            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.DeviceScheduler, Is.Not.Null);

            bool rbvScheduled = false;
            System.Collections.Generic.List<string> info = machine.DeviceScheduler!.GetScheduledDeviceInfo();
            for (int i = 0; i < info.Count; i++)
            {
                if (info[i].Contains("RBV"))
                {
                    rbvScheduled = true;
                    break;
                }
            }
            Assert.That(rbvScheduled, Is.True, "RBV must be registered with the DeviceScheduler.");
        }

        [Test]
        public void Rbv_HasNewFrame_Toggles_After_Enough_ScheduledTicks()
        {
            // The RBV's frame latch is now the inherited DisplayChipBase.HasNewFrame
            // (set by HasFrame(true) at the VBL assert edge in RBV.Tick()). Driving the
            // scheduler one full VBL interval's worth of ticks must raise the latch; the
            // latch is read-once-clears, so a second read returns false.
            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.DeviceScheduler, Is.Not.Null);

            // No frame yet immediately after construction/reset.
            Assert.That(machine.Rbv.HasNewFrame, Is.False);

            // The display (RBV) is attached to the DeviceScheduler by FREQUENCY, not at
            // interval 1: RegisterDeviceByFrequency(_rbv, RBV.SchedulerTickHz) where
            // SchedulerTickHz = VblTickInterval * 60.15 Hz. This was the deliberate VBL-storm
            // fix — interval-1 would tick the RBV once per CPU cycle and fire VBL at
            // 25 MHz / 20000 = 1250 Hz (~20x too fast), re-entering the Level-2 VBL ISR and
            // hanging the host. So one ProcessTick() NO LONGER maps to one RBV.Tick().
            //
            // A 60.15 Hz frame therefore takes (scheduler base / 60.15) ProcessTicks,
            // independent of the sub-frame VblTickInterval granularity. Drive up to two frames
            // and assert the latch raises once, near a frame boundary (not immediately — that
            // guards a stuck-on latch).
            //
            // The base is READ FROM THE MACHINE rather than written as 25 MHz here.
            int ticksPerFrame = (int)(machine.DeviceScheduler!.CpuClockSpeed / 60.15);
            bool raised = false;
            int ticksToRaise = 0;
            for (int i = 0; i < ticksPerFrame * 2; i++)
            {
                machine.DeviceScheduler!.ProcessTick();
                // Reading HasNewFrame consumes the read-once-clears latch, so poll it here:
                // it stays false every tick until the frame boundary, then reads true exactly once.
                if (machine.Rbv.HasNewFrame)
                {
                    raised = true;
                    ticksToRaise = i + 1;
                    break;
                }
            }

            Assert.That(raised, Is.True,
                "RBV must signal a new frame within ~one VBL interval of scheduled ticks.");
            Assert.That(ticksToRaise, Is.GreaterThan(ticksPerFrame / 2),
                "VBL should fire near a frame boundary, not immediately (latch must not be stuck on).");
            // HasNewFrame is a read-once-clears latch (DisplayChipBase contract): the poll that
            // observed it true above already cleared it, so the next read must be false.
            Assert.That(machine.Rbv.HasNewFrame, Is.False, "HasNewFrame must clear after being read.");
        }

        [Test]
        public void Reset_OverlayEnabled_Is_True()
        {
            MacIIciMachine machine = new MacIIciMachine();
            machine.Reset();
            Assert.That(machine.OverlayEnabled, Is.True);
            Assert.That(machine.BootPatches.BootPatchesActive, Is.True);
        }

        [Test]
        public void LoadRom_NullBytes_Throws()
        {
            MacIIciMachine machine = new MacIIciMachine();
            Assert.Throws<System.ArgumentNullException>(() => machine.LoadRom(null!));
        }

        [Test]
        public void LoadRom_512KB_Installs_Successfully()
        {
            MacIIciMachine machine = new MacIIciMachine();
            byte[] rom = new byte[512 * 1024];
            // Build a fake reset vector — SSP at 0..3, PC at 4..7 (big-endian).
            rom[4] = 0x40; rom[5] = 0x80; rom[6] = 0x00; rom[7] = 0x00; // PC = 0x40800000
            Assert.That(machine.LoadRom(rom), Is.True);
        }

        [Test]
        public void Custom_MonitorType_Is_Honoured()
        {
            MacIIciMachineConfig cfg = new MacIIciMachineConfig { MonitorType = MacMonitorType.Portrait15Mono };
            MacIIciMachine machine = new MacIIciMachine(cfg);
            // Portrait monitor: 640x870 mono.
            Assert.That(machine.Rbv.HorizontalResolution, Is.EqualTo(640));
            Assert.That(machine.Rbv.VerticalResolution, Is.EqualTo(870));
            Assert.That(machine.Rbv.IsMonochrome, Is.True);
        }

        [Test]
        public void Custom_RamBytes_Is_Honoured()
        {
            MacIIciMachineConfig cfg = new MacIIciMachineConfig { RamBytes = 4u * 1024u * 1024u };
            MacIIciMachine machine = new MacIIciMachine(cfg);
            Assert.That(machine.Config.RamBytes, Is.EqualTo(4u * 1024u * 1024u));
        }

        // ── Boot overlay semantics ───────────────────────────────────────────

        [Test]
        public void BootOverlay_FirstRomRead_DisablesOverlay_WithoutPcReachingRom()
        {
            // Pre-disable corner case: the CPU PC stays in RAM (0x00000000) but
            // the bus reads a ROM-region address directly (simulates an MC68030
            // exception vector lookup via VBR=0x40000000 before PC is reloaded).
            // The legacy MacIIciMemory.DisableOverlay fires on that read; the
            // PC-only approximation would not.
            MacIIciMachine machine = new MacIIciMachine();
            byte[] rom = new byte[512 * 1024];
            rom[0] = 0xDE; // marker so the ROM read returns something non-zero
            machine.LoadRom(rom);
            Assert.That(machine.OverlayEnabled, Is.True, "Overlay must start enabled after LoadRom.");

            // Simulate a vector-table read at 0x40000000 — no PC movement.
            byte b = machine.Bus.ReadMemory(0x40000000u);
            Assert.That(b, Is.EqualTo(0xDE), "ROM read must return the byte we put there.");
            Assert.That(machine.OverlayEnabled, Is.False,
                "First read of ROM region must disable the boot overlay even with PC still in RAM.");
        }

        /// <summary>
        /// After its first read the ROM is a read-only memory range of the bus, with the same bytes at every
        /// repeat of the image; a reset puts the ROM back at address 0 and the next first read takes it away again.
        /// </summary>
        [Test]
        public void Rom_IsPlainMemoryAfterItsFirstRead_UntilAReset()
        {
            MacIIciMachine machine = new MacIIciMachine();
            byte[] rom = new byte[512 * 1024];
            for (int i = 0; i < rom.Length; i++) rom[i] = (byte)(i * 3 + (i >> 9));
            machine.LoadRom(rom);

            for (int start = 0; start < 2; start++)
            {
                Assert.That(IsRange(machine), Is.False, "the first read must reach the trigger");
                Assert.That(machine.OverlayEnabled, Is.True);
                Assert.That(machine.Bus.ReadMemory16(0x4080_1234u), Is.EqualTo((ushort)((rom[0x1234] << 8) | rom[0x1235])));
                Assert.That(machine.OverlayEnabled, Is.False);

                Assert.That(IsRange(machine), Is.True);
                uint value = machine.Bus.ReadMemory32(0x4080_1234u);
                Assert.That(value, Is.EqualTo(machine.Bus.ReadMemory32(0x4000_1234u)), "the same at each repeat");
                Assert.That(value >> 24, Is.EqualTo((uint)rom[0x1234]));
                Assert.That(machine.Bus.ReadMemory(0x4FF8_1234u), Is.EqualTo(rom[0x1234]), "the last repeat");
                machine.Bus.WriteMemory(0x4080_1234u, 0x55);
                Assert.That(machine.Bus.ReadMemory(0x4080_1234u), Is.EqualTo(rom[0x1234]), "a write changes nothing");
                machine.Reset();
            }

            static bool IsRange(MacIIciMachine machine)
            {
                foreach (MemoryRegionInfo region in machine.Bus.GetMemoryRegions())
                {
                    if (region.Kind == MemoryRegionKind.Rom && region.StartAddress == 0x4000_0000u) return true;
                }
                return false;
            }
        }

        [Test]
        public void BootOverlay_BeforeAnyRomRead_RamReadsReturnRomBytes()
        {
            // While overlay is enabled the first N bytes of "RAM" should
            // actually read ROM bytes (the IIci reset vector lives in ROM
            // but the MC68030 fetches it from address 0x00000000).
            MacIIciMachine machine = new MacIIciMachine();
            byte[] rom = new byte[512 * 1024];
            rom[0] = 0xCA;
            rom[1] = 0xFE;
            rom[2] = 0xBA;
            rom[3] = 0xBE;
            machine.LoadRom(rom);
            Assert.That(machine.Bus.ReadMemory(0x00000000u), Is.EqualTo(0xCA));
            Assert.That(machine.Bus.ReadMemory(0x00000001u), Is.EqualTo(0xFE));
            Assert.That(machine.Bus.ReadMemory(0x00000002u), Is.EqualTo(0xBA));
            Assert.That(machine.Bus.ReadMemory(0x00000003u), Is.EqualTo(0xBE));
        }

        // ── Standardised firmware-loader integration ─────────────────────────

        [Test]
        public void TryLoadRomFromDirectory_NonExistentRoot_ReturnsFalse()
        {
            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(@"C:\does\not\exist"), Is.False);
        }

        // ── SCSI storage-slot integration ────────────────────────────────────

        [Test]
        public void Storage_RegistersScsiSlot_With_7_Units()
        {
            MacIIciMachine machine = new MacIIciMachine();
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Storage.StorageSlotDescriptor> slots =
                machine.GetStorageSlots();
            bool found = false;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == MacIIciMachine.ScsiSlotId)
                {
                    found = true;
                    Assert.That(slots[i].MaxUnits, Is.EqualTo(7),
                        "SCSI slot must expose 7 mountable units (IDs 0-6; ID 7 reserved for the host adapter).");
                    Assert.That(slots[i].MediaCategory, Is.EqualTo(
                        RetroCore.Abstractions.Machines.MachineMediaType.HardDisks));
                    break;
                }
            }
            Assert.That(found, Is.True, "Mac IIci must register a 'scsi' slot with MachineBase.Storage.");
        }

        // ── Floppy storage-slot integration (SWIM1) ──────────────────────────
        // Mirrors the SCSI-attach tests: the floppy mounts through the same
        // MachineStorageManager backing store, and the SWIM1 "no disk" status bit
        // (bit7, INVERTED) clears when an image is mounted and sets when not.

        [Test]
        public void Storage_RegistersFloppySlot_With_2_Units()
        {
            MacIIciMachine machine = new MacIIciMachine();
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Storage.StorageSlotDescriptor> slots =
                machine.GetStorageSlots();
            bool found = false;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == MacIIciMachine.FloppySlotId)
                {
                    found = true;
                    Assert.That(slots[i].MaxUnits, Is.EqualTo(MacIIciMachine.MaxFloppyDrives),
                        "Floppy slot must expose 2 mountable units (0 = internal SuperDrive, 1 = external).");
                    Assert.That(slots[i].MediaCategory, Is.EqualTo(
                        RetroCore.Abstractions.Machines.MachineMediaType.Disks));
                    break;
                }
            }
            Assert.That(found, Is.True, "Mac IIci must register a 'floppy' slot with MachineBase.Storage.");
        }

        /// <summary>
        /// Reads the SWIM1 IWM status byte (control &amp; 0xC0 == 0x40) with the Sony
        /// <c>DiskInPlace</c> (CSTIN) register selected, so bit7 reflects disk-in-place.
        /// </summary>
        /// <remarks>
        /// In the verified Sony protocol bit7 of the status read is the sense of whichever
        /// disk register the CA0/CA1/CA2 + SEL lines address — index
        /// <c>(CA2&lt;&lt;3)|(CA1&lt;&lt;2)|(CA0&lt;&lt;1)|SEL</c>. CSTIN is register <c>0x8</c>,
        /// which needs SEL=1 and CA0-2=0. After reset the phase lines (CA0-2) are 0, so the
        /// real <c>.Sony</c> driver just drives SEL (VIA1 PA5) high to sense disk-in-place —
        /// exactly what <see cref="SWIM1Controller.SetHeadSelect"/> does here. Without this the
        /// read would land on register 0 (Direction) and bit7 would never mean "no disk".
        /// </remarks>
        private static byte ReadIwmStatus(MacIIciMachine machine)
        {
            const uint BASE = 0x50016000;
            machine.Iwm.ReadByte(BASE + 0x1400);        // reg10 even → clears bit5 → select the INTERNAL drive
            machine.Iwm.ReadByte(BASE + 0x1200);        // reg9 odd → sets bit4 → drive ENABLE on; only an enabled drive answers
            DriveCaLinesLow(machine);                   // CA0-2 = 0 whatever an earlier strobe left behind
            machine.Iwm.SetHeadSelect(true);            // SEL=1 + CA0-2=0 → addresses CSTIN (reg 0x8)
            machine.Iwm.ReadByte(BASE + 0x1A00);        // reg13 odd → sets bit6 → control = 0x40 (status mode)
            return machine.Iwm.ReadByte(BASE + 0x1C00); // reg14 even → status byte; bit7 = DiskInPlace sense
        }

        [Test]
        public void Storage_MountFloppyImage_ClearsNoDiskBit_AndUnmountSetsItAgain()
        {
            MacIIciMachine machine = new MacIIciMachine();

            // Before any mount: SWIM1 reports "no disk" — bit7 of the status byte is set.
            Assert.That(ReadIwmStatus(machine) & 0x80, Is.EqualTo(0x80),
                "with no floppy mounted the SWIM1 no-disk bit (bit7) must be set");

            // Mount an 800K disk image (819200 bytes) on the internal drive (unit 0).
            byte[] image = new byte[819200];
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(image))
            {
                bool mounted = machine.Mount(MacIIciMachine.FloppySlotId, 0, ms, "test800k.dsk", readOnly: false);
                Assert.That(mounted, Is.True, "mounting an 800K floppy image must succeed");
            }

            // The slot now reports the unit mounted.
            Assert.That(machine.Storage.IsMounted(MacIIciMachine.FloppySlotId, 0), Is.True,
                "IsFloppyDriveMounted must report the internal drive as mounted");

            // SWIM1 status now reports a disk present — bit7 clears (inverted no-disk logic).
            Assert.That(ReadIwmStatus(machine) & 0x80, Is.EqualTo(0x00),
                "a mounted floppy image must clear the SWIM1 no-disk bit (bit7)");

            // Unmount: the drive goes empty again and bit7 re-asserts.
            bool unmounted = machine.Storage.Unmount(MacIIciMachine.FloppySlotId, 0);
            Assert.That(unmounted, Is.True, "unmounting the floppy must succeed");
            Assert.That(machine.Storage.IsMounted(MacIIciMachine.FloppySlotId, 0), Is.False,
                "after unmount the drive must report empty");
            Assert.That(ReadIwmStatus(machine) & 0x80, Is.EqualTo(0x80),
                "after unmount the SWIM1 no-disk bit (bit7) must be set again");
        }

        /// <summary>
        /// Drive the CA0, CA1 and CA2 phase lines low (even accesses to registers 0, 2 and 4).
        /// The sense register index is built from these lines, so a status read must not rely
        /// on whatever an earlier command strobe left on them.
        /// </summary>
        private static void DriveCaLinesLow(MacIIciMachine machine)
        {
            const uint BASE = 0x50016000;
            machine.Iwm.ReadByte(BASE + 0x0000); // reg0 even → CA0 off
            machine.Iwm.ReadByte(BASE + 0x0400); // reg2 even → CA1 off
            machine.Iwm.ReadByte(BASE + 0x0800); // reg4 even → CA2 off
        }

        /// <summary>Read the CSTIN sense of the EXTERNAL drive (control bit 5 set).</summary>
        private static byte ReadIwmStatusExternal(MacIIciMachine machine)
        {
            const uint BASE = 0x50016000;
            machine.Iwm.ReadByte(BASE + 0x1600);        // reg11 odd → sets bit5 → select the EXTERNAL drive
            machine.Iwm.ReadByte(BASE + 0x1200);        // reg9 odd → drive ENABLE on
            DriveCaLinesLow(machine);                   // CA0-2 = 0
            machine.Iwm.SetHeadSelect(true);            // CSTIN
            machine.Iwm.ReadByte(BASE + 0x1A00);        // status mode
            return machine.Iwm.ReadByte(BASE + 0x1C00);
        }

        [Test]
        public void Storage_SecondFloppyUnit_IsSeenByTheExternalDriveOnly()
        {
            MacIIciMachine machine = new MacIIciMachine();
            byte[] image = new byte[819200];
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(image))
            {
                Assert.That(machine.Mount(MacIIciMachine.FloppySlotId, 1, ms, "external.dsk", readOnly: false), Is.True,
                    "mounting on unit 1 (the external drive) must succeed");
            }
            Assert.Multiple(() =>
            {
                Assert.That(machine.Storage.IsMounted(MacIIciMachine.FloppySlotId, 1), Is.True);
                Assert.That(machine.Storage.IsMounted(MacIIciMachine.FloppySlotId, 0), Is.False);
                Assert.That(ReadIwmStatusExternal(machine) & 0x80, Is.EqualTo(0x00), "external drive: disk in place");
                Assert.That(ReadIwmStatus(machine) & 0x80, Is.EqualTo(0x80), "internal drive: no disk");
            });
        }

        [Test]
        public void Storage_UnmountingOneFloppy_LeavesTheOtherInPlace()
        {
            MacIIciMachine machine = new MacIIciMachine();
            using (System.IO.MemoryStream a = new System.IO.MemoryStream(new byte[819200]))
            using (System.IO.MemoryStream b = new System.IO.MemoryStream(new byte[819200]))
            {
                Assert.That(machine.Mount(MacIIciMachine.FloppySlotId, 0, a, "a.dsk", readOnly: false), Is.True);
                Assert.That(machine.Mount(MacIIciMachine.FloppySlotId, 1, b, "b.dsk", readOnly: false), Is.True);
            }
            Assert.That(machine.Storage.Unmount(MacIIciMachine.FloppySlotId, 1), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(ReadIwmStatus(machine) & 0x80, Is.EqualTo(0x00), "the internal drive still has its disk");
                Assert.That(ReadIwmStatusExternal(machine) & 0x80, Is.EqualTo(0x80), "the external drive is empty");
            });
        }

        [Test]
        public void Storage_MountOverAnOccupiedUnit_SwapsTheDisk()
        {
            MacIIciMachine machine = new MacIIciMachine();
            byte[] first = new byte[819200];
            byte[] second = new byte[819200];
            second[0] = 0x5A;
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(first))
            {
                Assert.That(machine.Mount(MacIIciMachine.FloppySlotId, 0, ms, "first.dsk", readOnly: false), Is.True);
            }
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(second))
            {
                Assert.That(machine.Mount(MacIIciMachine.FloppySlotId, 0, ms, "second.dsk", readOnly: false), Is.True,
                    "a mount on an occupied unit swaps the disk instead of being refused");
            }
            byte[] block = machine.StorageManager.ReadBlock("floppy0", 0, 0, 512);
            Assert.That(block[0], Is.EqualTo(0x5A), "the drive now reads the second disk");
            Assert.That(machine.Storage.GetMountInfo(MacIIciMachine.FloppySlotId, 0)!.Value.Name, Is.EqualTo("second.dsk"));
        }

        [Test]
        public void Storage_GuestEject_ReleasesTheFloppyInTheRegistry()
        {
            MacIIciMachine machine = new MacIIciMachine();
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(new byte[819200]))
            {
                Assert.That(machine.Mount(MacIIciMachine.FloppySlotId, 0, ms, "boot.dsk", readOnly: false), Is.True);
            }
            const uint BASE = 0x50016000;
            // Enable the internal drive, address EJECT (CA0=1 CA1=1 CA2=1, SEL=0) and strobe LSTRB.
            machine.Iwm.ReadByte(BASE + 0x1400);
            machine.Iwm.ReadByte(BASE + 0x1200);
            machine.Iwm.SetHeadSelect(false);
            machine.Iwm.ReadByte(BASE + 0x0200); // CA0 on
            machine.Iwm.ReadByte(BASE + 0x0600); // CA1 on
            machine.Iwm.ReadByte(BASE + 0x0A00); // CA2 on
            machine.Iwm.ReadByte(BASE + 0x0E00); // LSTRB on → the drive ejects
            machine.Iwm.ReadByte(BASE + 0x0C00); // LSTRB off
            Assert.Multiple(() =>
            {
                Assert.That(machine.Storage.IsMounted(MacIIciMachine.FloppySlotId, 0), Is.False, "the host side released the disk");
                Assert.That(machine.StorageManager.IsMounted("floppy0", 0), Is.False);
                Assert.That(ReadIwmStatus(machine) & 0x80, Is.EqualTo(0x80), "the drive reports no disk");
            });
        }

        [Test]
        public void Storage_NCR5380SCSI_IsInitiatorOnSharedBus()
        {
            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.ScsiBus, Is.Not.Null, "SCSIBus must be constructed by the machine.");
            Assert.That(machine.Scsi, Is.Not.Null, "NCR5380SCSI must be wired.");
            // Initiator default ID = 7 per MacIIciMachine.HostScsiId.
            Assert.That(MacIIciMachine.HostScsiId, Is.EqualTo(7));
        }

        [Test]
        public void TryLoadRomFromDirectory_LoadsByChecksum_FromRomsSubfolder()
        {
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                "MacIIciMachineTests_" + System.Guid.NewGuid().ToString("N"));
            string romsDir = System.IO.Path.Combine(tmp, "ROMs");
            System.IO.Directory.CreateDirectory(romsDir);
            try
            {
                // Build a 512KB blob whose first 4 bytes match MacIIciRomChecksum.
                byte[] rom = new byte[512 * 1024];
                rom[0] = 0x36; rom[1] = 0x8C; rom[2] = 0xAD; rom[3] = 0xFE;
                rom[4] = 0xDE; // sentinel for "ROM was actually loaded".
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(romsDir, "iici.ROM"), rom);

                MacIIciMachine machine = new MacIIciMachine();
                bool ok = machine.TryLoadRomFromDirectory(tmp);
                Assert.That(ok, Is.True, "Loader must locate the .ROM file by checksum match.");
                Assert.That(machine.Bus.ReadMemory(0x40000004u), Is.EqualTo(0xDE),
                    "The loaded ROM byte should be readable through the ROM device.");
            }
            finally
            {
                try { System.IO.Directory.Delete(tmp, recursive: true); } catch { /* best-effort */ }
            }
        }

        // ── Real-ROM regression gates ───────────────────────────────────
        //
        // MacIIciBootExplorationTests is marked [Explicit] because its
        // boot probes timeout at Phase 4 (the in-flight SlotVInstall
        // stall). The phases the suite DOES reach -- Phase 1 POST_Main,
        // Phase 2 POST_DispatchTests, Phase 2.5 VIA1_DecodeAliasProbe,
        // Phase 2.5 Classifier_VIARegisterRMW -- are real working code
        // that any regression in early-boot wiring (memory decoder,
        // VIA1 strap, MMU init order) would break silently because the
        // exploration fixture is skipped by default. This test extracts
        // just those landmark assertions and runs them on the default
        // suite so the working part of the boot path is guarded.
        //
        // ROM availability: same OneDrive path the exploration fixture
        // uses. Skipped via Assert.Ignore on CI / dev clones without
        // the ROM. Also tracked in README.md's pre-GitHub-push
        // TODO alongside the Sun-3 disk path.

        /// <summary>Real-ROM PROM directory. Same path the exploration fixture uses.</summary>
        private static readonly string RomRoot = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));

        /// <summary><see langword="true"/> when <c>&lt;RomRoot&gt;/ROMs/</c> exists; tests <see cref="Assert.Ignore(string)"/> when not.</summary>
        private static bool RomAvailable()
        {
            try { return System.IO.Directory.Exists(System.IO.Path.Combine(RomRoot, "ROMs")); }
            catch { return false; }
        }

        [Test]
        public void RealRom_Boot_ReachesPhase1Through2_5_Landmarks_FastRegressionGate()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs. Skipped on hosts without the IIci PROM.");

            // The four landmarks the exploration suite asserts hard. PCs
            // are taken straight from MacIIciBootExplorationTests's
            // BootProgressLandmarks table.
            (uint Pc, string Name)[] required = new (uint, string)[]
            {
                (0x40802E00u, "Phase 1 POST_Main"),
                (0x40802F18u, "Phase 2 POST_DispatchTests entry"),
                (0x40803064u, "Phase 2.5 POST_Test01_VIA1_DecodeAliasProbe"),
                (0x4080321Au, "Phase 2.5 POST_Test01_Classifier_VIARegisterRMW"),
            };

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True,
                "ROM loader must find a known checksum at the supplied RomRoot.");
            machine.Reset();

            // The exploration suite hits the last required landmark at
            // step ~178 in single-step mode. 5_000 is an absolute upper
            // bound -- if we have not converged by then something has
            // regressed and the test must fail LOUDLY (not by hanging or
            // by quietly running out of steps).
            const int MaxSingleSteps = 5_000;
            bool[] visited = new bool[required.Length];
            long stepAtVisit = 0;
            for (long step = 0; step < MaxSingleSteps; step++)
            {
                long executed = machine.Run(1);
                if (executed == 0) break;
                uint pc = machine.Cpu68030.State.PC;
                bool allHit = true;
                for (int i = 0; i < required.Length; i++)
                {
                    if (!visited[i])
                    {
                        if (pc == required[i].Pc)
                        {
                            visited[i] = true;
                            stepAtVisit = step;
                        }
                        else { allHit = false; }
                    }
                }
                if (allHit) break;
            }

            // Assert per-landmark so a failure points at WHICH phase
            // regressed, not a vague "boot didn't progress".
            for (int i = 0; i < required.Length; i++)
            {
                Assert.That(visited[i], Is.True,
                    $"Landmark not reached within {MaxSingleSteps} single-step iterations: "
                    + $"PC=0x{required[i].Pc:X8} ({required[i].Name}). "
                    + $"Last successful landmark visit was at step {stepAtVisit}. "
                    + "Something in the early-boot path (memory decoder, VIA1 strap, "
                    + "MMU init order, dispatcher) regressed.");
            }
        }

        // ============================================================
        // RBV fixed framebuffer scanout base (MAME-aligned).
        // The IIci built-in video scans straight from main-RAM offset 0 — the
        // PMMU maps the logical framebuffer (0xFBB08000) there. MAME rbv.cpp
        // screen_update reads m_ram_ptr offset 0 with NO ScrnBase offset. The
        // base is FIXED hardware state, set once via SetVramBaseAddress, never
        // chased from the ScrnBase low-memory global.
        // ============================================================

        [Test]
        public void Rbv_RendersFromFixedVramBaseZero()
        {
            MacIIciMachine machine = new MacIIciMachine();

            // The machine pins the scanout base to 0 at wire-up (matches MAME).
            Assert.That(machine.Rbv.FramebufferOffset, Is.EqualTo(0),
                "RBV framebuffer scanout base must be the fixed MAME-aligned offset 0.");

            // SetVramBaseAddress updates the fixed base (still pure hardware state).
            machine.Rbv.SetVramBaseAddress(0x00040000u);
            Assert.That(machine.Rbv.FramebufferOffset, Is.EqualTo(0x00040000),
                "SetVramBaseAddress must update the fixed scanout base.");

            // Restore the canonical IIci base.
            machine.Rbv.SetVramBaseAddress(0);
            Assert.That(machine.Rbv.FramebufferOffset, Is.EqualTo(0),
                "SetVramBaseAddress(0) must restore the canonical IIci scanout base.");
        }

        [Test]
        public void DisplayBuffer_RendersNonBlack_FromFixedVramBaseFramebuffer()
        {
            MacIIciMachine machine = new MacIIciMachine();

            // 1-bit mode (default) maps a set pixel to palette index 0xFF. Set that
            // entry to white via the BT478 RAMDAC (RBV base 0x50F24000: address
            // register at +0x00, R/G/B data register at +0x04).
            const uint rbvBase = 0x50F24000u;
            machine.Bus.WriteMemory(rbvBase + 0x00u, (byte)0xFF); // address = palette index 0xFF
            machine.Bus.WriteMemory(rbvBase + 0x04u, (byte)0xFF); // R
            machine.Bus.WriteMemory(rbvBase + 0x04u, (byte)0xFF); // G
            machine.Bus.WriteMemory(rbvBase + 0x04u, (byte)0xFF); // B

            // The fixed scanout base is offset 0 (MAME-aligned). Fill the start of
            // main RAM with 0xFF (all bits set -> index 0xFF -> white).
            for (uint i = 0; i < 0x1000u; i++)
                machine.Bus.WriteMemory(i, (byte)0xFF);

            uint[]? buf = machine.Display.GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null, "RBV must render a framebuffer.");
            Assert.That(buf!.Length, Is.EqualTo(machine.Rbv.HorizontalResolution * machine.Rbv.VerticalResolution),
                "Display buffer must match the configured resolution.");

            bool anyNonBlack = false;
            for (int i = 0; i < buf.Length; i++)
            {
                if ((buf[i] & 0x00FFFFFFu) != 0) { anyNonBlack = true; break; }
            }
            Assert.That(anyNonBlack, Is.True,
                "Framebuffer at the fixed base 0 with a white palette entry must render non-black pixels.");
        }

        /// <summary>
        /// Regression gate: mounting a SCSI hard-disk image must create a real
        /// SCSI target on the bus.
        /// </summary>
        /// <remarks>
        /// Before this was fixed, <c>machine.mount scsi &lt;img&gt;</c> returned
        /// "Mount refused" because <see cref="MacIIciMachine"/> never referenced
        /// <c>Devices.SCSI</c>, so <c>SCSIDeviceFactory.HardDiskFactory</c> stayed
        /// <c>null</c> and <c>CreateWiredScsiTarget</c> bailed out. The machine now
        /// calls <c>SCSIConfigurableHDDRegistration.Register()</c> during SCSI-slot
        /// registration (the same self-wiring pattern Sun4m uses), so the mount
        /// succeeds without the host having to wire the factory.
        /// </remarks>
        [Test]
        public void MountScsi_HardDiskImage_Succeeds_FactorySelfWired()
        {
            MacIIciMachine machine = new MacIIciMachine();

            // Build a small temp image (1 MB of zeroes is a valid block device;
            // the SCSI target just stores blocks — the partition map is the
            // guest's concern, not the device's).
            string tempPath = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "maciici_scsi_mount_test_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".img");
            try
            {
                byte[] blank = new byte[1024 * 1024];
                System.IO.File.WriteAllBytes(tempPath, blank);

                // Mount through the standardised slot registry — exactly the path
                // "machine.mount scsi <img>" takes in the CLI.
                bool mounted = machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, tempPath, readOnly: false);

                Assert.That(mounted, Is.True,
                    "SCSI mount must succeed now that Devices.SCSI wires HardDiskFactory.");
                Assert.That(machine.Storage.IsMounted(MacIIciMachine.ScsiSlotId, 0), Is.True,
                    "Slot registry must report the SCSI target as mounted.");
            }
            finally
            {
                // Unmount first — the mounted SCSI target keeps the backing file
                // open (that open handle is itself proof the mount took effect),
                // so the delete would fail with a sharing violation otherwise.
                machine.Storage.Unmount(MacIIciMachine.ScsiSlotId, 0);
                if (System.IO.File.Exists(tempPath))
                    System.IO.File.Delete(tempPath);
            }
        }
    }
}
