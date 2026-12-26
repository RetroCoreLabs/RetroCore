//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.MacClassic;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The host side of the host call .Sony driver, driven the way the ROM stub drives it: a
    /// function code written to the trap byte with the parameter pointers in A0/A1/A2/D3, and
    /// the answer taken back for D0. Guest memory is a flat byte array.
    /// </summary>
    [TestFixture]
    public class HostFloppyDriverTests
    {
        // Guest layout used by these tests.
        const uint Dce = 0x1000;        // device control entry
        const uint Pb = 0x2000;         // parameter block
        const uint Record0 = 0x3000;    // drive status record, connector 0
        const uint Record1 = 0x3100;    // drive status record, connector 1
        const uint Buffer = 0x8000;     // data buffer

        // Structure offsets (Inside Macintosh).
        const uint IoTrap = 6, IoVRefNum = 22, IoBuffer = 32, IoReqCount = 36, IoActCount = 40;
        const uint CsCode = 26, CsParam = 28;
        const uint DsWriteProt = 2, DsDiskInPlace = 3, DsInstalled = 4, DsSides = 5, DsTwoSideFmt = 18;
        const uint DCtlPosition = 16;
        const uint DskErr = 0x142;

        byte[] _ram = Array.Empty<byte>();

        HostFloppyDriver Create()
        {
            _ram = new byte[0x10000];
            HostFloppyDriver emu = new HostFloppyDriver(driveCount: 2, name: "HostFloppyDriver-Test");
            emu.SetAddressRange(0xC0_0069, 0xC0_0069);
            emu.SetMemoryAccessors(a => _ram[a & 0xFFFF], (a, v) => _ram[a & 0xFFFF] = v);
            return emu;
        }

        uint Call(HostFloppyDriver emu, byte func, uint a0, uint a1, uint a2 = 0, uint d3 = 0)
        {
            emu.SetCpuRegisters(a0, a1, a2, d3);
            emu.WriteByte(0xC0_0069, func);
            Assert.That(emu.TryTakeResult(out uint d0), Is.True, "every host-call write produces a D0 result");
            return d0;
        }

        /// <summary>Open both connectors as the stub does: D3 = 0 then 1, a fresh record each time.</summary>
        void OpenBoth(HostFloppyDriver emu)
        {
            Assert.That(Call(emu, 0, Pb, Dce, Record0, 0), Is.EqualTo(1u), "connector 0 becomes drive 1");
            Assert.That(Call(emu, 0, Pb, Dce, Record1, 1), Is.EqualTo(2u), "connector 1 becomes drive 2");
        }

        void Put16(uint addr, ushort v) { _ram[addr] = (byte)(v >> 8); _ram[addr + 1] = (byte)v; }
        void Put32(uint addr, uint v) { Put16(addr, (ushort)(v >> 16)); Put16(addr + 2, (ushort)v); }
        ushort Get16(uint addr) => (ushort)((_ram[addr] << 8) | _ram[addr + 1]);
        uint Get32(uint addr) => ((uint)Get16(addr) << 16) | Get16(addr + 2);

        [Test]
        public void Open_GivesBothConnectorsADriveAndDescribesThem()
        {
            HostFloppyDriver emu = Create();
            emu.LoadFloppyImage(1, new byte[800 * 1024], readOnly: true);
            OpenBoth(emu);

            Assert.Multiple(() =>
            {
                Assert.That(emu.GuestDriveNumber(0), Is.EqualTo(1));
                Assert.That(emu.GuestDriveNumber(1), Is.EqualTo(2));
                Assert.That(_ram[Record0 + DsInstalled], Is.EqualTo(1), "drive 0 installed");
                Assert.That(_ram[Record1 + DsInstalled], Is.EqualTo(1), "drive 1 installed");
                Assert.That(_ram[Record0 + DsSides], Is.EqualTo(0xFF), "double-sided drive");
                Assert.That(_ram[Record0 + DsDiskInPlace], Is.EqualTo(0), "no disk in drive 0");
                Assert.That(_ram[Record1 + DsDiskInPlace], Is.EqualTo(1), "disk in drive 1");
                Assert.That(_ram[Record1 + DsWriteProt], Is.EqualTo(0x80), "drive 1's disk is locked");
                Assert.That(_ram[Record1 + DsTwoSideFmt], Is.EqualTo(0xFF), "an 800K disk is two-sided");
                Assert.That(Get32(Dce + DCtlPosition), Is.EqualTo(0u));
            });
        }

        [Test]
        public void Open_TakesTheNextFreeDriveNumber_WhenTheQueueHoldsIt()
        {
            HostFloppyDriver emu = Create();
            // A drive queue with one element whose dQDrive is 1 (a hard disk, say).
            const uint Element = 0x5000;
            Put32(0x308 + 2, Element);          // DrvQHdr.qHead
            Put32(Element + 0, 0);              // qLink
            Put16(Element + 6, 1);              // dQDrive = 1
            Assert.That(Call(emu, 0, Pb, Dce, Record0, 0), Is.EqualTo(2u), "1 is taken → 2");
            Assert.That(Call(emu, 0, Pb, Dce, Record1, 1), Is.EqualTo(3u), "2 is now ours → 3");
        }

        [Test]
        public void Open_OnAConnectorThatDoesNotExist_AnswersZero()
        {
            HostFloppyDriver emu = Create();
            Assert.That(Call(emu, 0, Pb, Dce, Record0, 7), Is.EqualTo(0u));
        }

        [Test]
        public void Poll_AnnouncesAnInsertedDiskOnce_ByGuestDriveNumber()
        {
            HostFloppyDriver emu = Create();
            OpenBoth(emu);
            Assert.That(Call(emu, 4, Pb, Dce), Is.EqualTo(0u), "nothing inserted yet");

            emu.LoadFloppyImage(1, new byte[800 * 1024]);
            Assert.That(_ram[Record1 + DsDiskInPlace], Is.EqualTo(1), "record shows the disk at once");
            Assert.That(Call(emu, 4, Pb, Dce), Is.EqualTo(2u), "the external drive (guest drive 2) got a disk");
            Assert.That(Call(emu, 4, Pb, Dce), Is.EqualTo(0u), "announced once only");

            emu.LoadFloppyImage(0, new byte[400 * 1024]);
            Assert.That(Call(emu, 4, Pb, Dce), Is.EqualTo(1u), "then the internal drive");
            Assert.That(_ram[Record0 + DsTwoSideFmt], Is.EqualTo(0), "a 400K disk is single-sided");
        }

        [Test]
        public void Poll_AnnouncesADiskThatWasInTheDriveBeforeOpen()
        {
            HostFloppyDriver emu = Create();
            emu.LoadFloppyImage(0, new byte[800 * 1024]);
            Assert.That(Call(emu, 4, Pb, Dce), Is.EqualTo(0u), "before Open there is no drive to name");
            OpenBoth(emu);
            Assert.That(Call(emu, 4, Pb, Dce), Is.EqualTo(1u), "the start-up disk is announced after Open");
        }

        [Test]
        public void HostUnmount_ShowsNoDisk_AndANewDiskIsAnnouncedAgain()
        {
            HostFloppyDriver emu = Create();
            OpenBoth(emu);
            emu.LoadFloppyImage(0, new byte[800 * 1024]);
            Call(emu, 4, Pb, Dce);

            emu.EjectFloppy(0);
            Assert.That(_ram[Record0 + DsDiskInPlace], Is.EqualTo(0), "disk pulled out → no disk");
            Assert.That(emu.IsMounted(0), Is.False);
            Assert.That(Call(emu, 4, Pb, Dce), Is.EqualTo(0u), "a removal is not an insertion");

            emu.LoadFloppyImage(0, new byte[800 * 1024]);
            Assert.That(Call(emu, 4, Pb, Dce), Is.EqualTo(1u), "the swapped-in disk is announced");
        }

        [Test]
        public void GuestEject_RaisesDiskEjected_KeepsTheDriveInstalled()
        {
            HostFloppyDriver emu = Create();
            OpenBoth(emu);
            emu.LoadFloppyImage(1, new byte[800 * 1024]);
            Call(emu, 4, Pb, Dce);
            int ejected = -1;
            emu.DiskEjected += unit => ejected = unit;

            Put16(Pb + IoVRefNum, 2);           // drive 2 = connector 1
            Put16(Pb + CsCode, 7);              // Eject
            Assert.That(Call(emu, 2, Pb, Dce), Is.EqualTo(0u), "noErr");
            Assert.Multiple(() =>
            {
                Assert.That(ejected, Is.EqualTo(1), "connector 1 ejected");
                Assert.That(emu.IsMounted(1), Is.False);
                Assert.That(_ram[Record1 + DsDiskInPlace], Is.EqualTo(0));
                Assert.That(emu.GuestDriveNumber(1), Is.EqualTo(2), "the drive stays installed");
            });

            // The drive takes the next disk and announces it — no cold reset needed.
            emu.LoadFloppyImage(1, new byte[800 * 1024]);
            Assert.That(Call(emu, 4, Pb, Dce), Is.EqualTo(2u));
        }

        [Test]
        public void Prime_ReadsAndWritesBlocks_AndAdvancesThePosition()
        {
            HostFloppyDriver emu = Create();
            OpenBoth(emu);
            byte[] disk = new byte[800 * 1024];
            for (int i = 0; i < 1024; i++) disk[i] = (byte)(i * 3);
            emu.LoadFloppyImage(0, disk);

            // Read 1024 bytes from position 0 into Buffer (aRdCmd = 2 in ioTrap's low byte).
            Put16(Pb + IoTrap, 0x0002);
            Put16(Pb + IoVRefNum, 1);
            Put32(Pb + IoBuffer, Buffer);
            Put32(Pb + IoReqCount, 1024);
            Put32(Dce + DCtlPosition, 0);
            Assert.That(Call(emu, 1, Pb, Dce), Is.EqualTo(0u), "noErr");
            Assert.Multiple(() =>
            {
                Assert.That(Get32(Pb + IoActCount), Is.EqualTo(1024u));
                Assert.That(Get32(Dce + DCtlPosition), Is.EqualTo(1024u));
                Assert.That(_ram[Buffer + 5], Is.EqualTo((byte)15));
                Assert.That(_ram[Record0 + DsDiskInPlace], Is.EqualTo(2), "disk has been accessed");
            });

            // Write 512 bytes of 0xAB at position 512 (aWrCmd = 3).
            for (int i = 0; i < 512; i++) _ram[Buffer + i] = 0xAB;
            Put16(Pb + IoTrap, 0x0003);
            Put32(Pb + IoReqCount, 512);
            Put32(Dce + DCtlPosition, 512);
            Assert.That(Call(emu, 1, Pb, Dce), Is.EqualTo(0u));
            Assert.That(disk[700], Is.EqualTo(0xAB), "the image took the write");

            // A write to a locked disk is refused with wPrErr (-44), sign-extended in D0.
            emu.LoadFloppyImage(0, disk, readOnly: true);
            Assert.That(Call(emu, 1, Pb, Dce), Is.EqualTo(unchecked((uint)-44)));
            Assert.That((short)Get16(DskErr), Is.EqualTo((short)-44), "DskErr holds the last error");
        }

        [Test]
        public void Prime_RefusesAnUnalignedOrOutOfRangeTransfer_AndAnEmptyDrive()
        {
            HostFloppyDriver emu = Create();
            OpenBoth(emu);
            Put16(Pb + IoTrap, 0x0002);
            Put16(Pb + IoVRefNum, 1);
            Put32(Pb + IoBuffer, Buffer);
            Put32(Pb + IoReqCount, 512);
            Put32(Dce + DCtlPosition, 0);
            Assert.That(Call(emu, 1, Pb, Dce), Is.EqualTo(unchecked((uint)-65)), "offLinErr: no disk");

            emu.LoadFloppyImage(0, new byte[400 * 1024]);
            Put32(Pb + IoReqCount, 100);
            Assert.That(Call(emu, 1, Pb, Dce), Is.EqualTo(unchecked((uint)-50)), "paramErr: not a block multiple");
            Put32(Pb + IoReqCount, 512);
            Put32(Dce + DCtlPosition, 400 * 1024);
            Assert.That(Call(emu, 1, Pb, Dce), Is.EqualTo(unchecked((uint)-50)), "paramErr: past the end");
            Put16(Pb + IoVRefNum, 9);
            Assert.That(Call(emu, 1, Pb, Dce), Is.EqualTo(unchecked((uint)-56)), "nsDrvErr: no such drive");
        }

        [Test]
        public void Control_DriveInfo_TellsInternalFromExternal()
        {
            HostFloppyDriver emu = Create();
            OpenBoth(emu);
            Put16(Pb + CsCode, 23);
            Put16(Pb + IoVRefNum, 1);
            Call(emu, 2, Pb, Dce);
            Assert.That(Get32(Pb + CsParam), Is.EqualTo(0x0003u), "internal 800K drive");
            Put16(Pb + IoVRefNum, 2);
            Call(emu, 2, Pb, Dce);
            Assert.That(Get32(Pb + CsParam), Is.EqualTo(0x0103u), "external 800K drive");
        }

        [Test]
        public void Status_DriveStatus_CopiesTheRecord_AndFormatList_DescribesTheDisk()
        {
            HostFloppyDriver emu = Create();
            OpenBoth(emu);
            emu.LoadFloppyImage(0, new byte[800 * 1024]);

            Put16(Pb + IoVRefNum, 1);
            Put16(Pb + CsCode, 8);
            Assert.That(Call(emu, 3, Pb, Dce), Is.EqualTo(0u));
            Assert.That(_ram[Pb + CsParam + DsDiskInPlace], Is.EqualTo(1), "dsDiskInPlace copied");
            Assert.That(_ram[Pb + CsParam + DsSides], Is.EqualTo(0xFF), "dsSides copied");

            const uint List = 0x6000;
            Put16(Pb + CsCode, 6);
            Put16(Pb + CsParam, 4);             // room for 4 entries
            Put32(Pb + CsParam + 2, List);
            Assert.That(Call(emu, 3, Pb, Dce), Is.EqualTo(0u));
            Assert.Multiple(() =>
            {
                Assert.That(Get16(Pb + CsParam), Is.EqualTo(1), "one format");
                Assert.That(Get32(List), Is.EqualTo(1600u), "800K = 1600 blocks");
                Assert.That(Get32(List + 4), Is.EqualTo(0x4000_0000u), "the disk in the drive has this format");
            });

            Put16(Pb + CsCode, 99);
            Assert.That(Call(emu, 3, Pb, Dce), Is.EqualTo(unchecked((uint)-18)), "statusErr for an unknown code");
        }

        [Test]
        public void Reset_ForgetsTheGuestRecords_KeepsTheDisks()
        {
            HostFloppyDriver emu = Create();
            OpenBoth(emu);
            emu.LoadFloppyImage(0, new byte[800 * 1024]);
            Call(emu, 4, Pb, Dce);
            emu.Reset();
            Assert.That(emu.GuestDriveNumber(0), Is.EqualTo(0), "the guest will open the drive again");
            Assert.That(emu.IsMounted(0), Is.True, "the disk stays in the drive");
            OpenBoth(emu);
            Assert.That(Call(emu, 4, Pb, Dce), Is.EqualTo(1u), "and is announced after the new Open");
        }

        // ── The ROM patch that installs the stub ─────────────────────────────

        /// <summary>A 128 KB image with the stock .Sony header at its place and a correct checksum.</summary>
        static byte[] SyntheticStockPlusRom()
        {
            byte[] rom = new byte[CompactMacFloppyDriverRomPatch.PlusRomSize];
            Random r = new Random(1234);
            r.NextBytes(rom);
            byte[] header =
            {
                0x4F, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x00, 0x6E, 0x03, 0x3A, 0x01, 0xE2, 0x02, 0xEC,
                0x00, 0x18, 0x05, 0x2E, 0x53, 0x6F, 0x6E, 0x79,
            };
            Array.Copy(header, 0, rom, CompactMacFloppyDriverRomPatch.PlusSonyDriverOffset, header.Length);
            rom[0xD92] = 0xB7; rom[0xD93] = 0x81;
            uint sum = CompactMacFloppyDriverRomPatch.ComputeRomSum(rom);
            rom[0] = (byte)(sum >> 24); rom[1] = (byte)(sum >> 16); rom[2] = (byte)(sum >> 8); rom[3] = (byte)sum;
            return rom;
        }

        [Test]
        public void RomPatch_InstallsTheDriver_AndTheChecksumStillAddsUp()
        {
            byte[] rom = SyntheticStockPlusRom();
            Assert.That(CompactMacFloppyDriverRomPatch.CanApply(rom), Is.True);
            Assert.That(CompactMacFloppyDriverRomPatch.Apply(rom, out byte[]? patched), Is.True);
            Assert.That(patched, Is.Not.Null);
            Assert.That(ReferenceEquals(patched, rom), Is.False, "the source image is left alone");

            int s = CompactMacFloppyDriverRomPatch.PlusSonyDriverOffset;
            Assert.Multiple(() =>
            {
                Assert.That(patched![s], Is.EqualTo(0x6F), "dNeedTime added to drvrFlags");
                Assert.That(patched[s + 1], Is.EqualTo(0x00));
                Assert.That(patched[s + 18], Is.EqualTo(0x05), "name length");
                Assert.That(System.Text.Encoding.ASCII.GetString(patched, s + 19, 5), Is.EqualTo(".Sony"));
                // Entry offsets point inside the stub and are even.
                for (int e = 8; e <= 16; e += 2)
                {
                    int off = (patched[s + e] << 8) | patched[s + e + 1];
                    Assert.That(off, Is.GreaterThanOrEqualTo(0x18).And.LessThan(0xD2), $"entry at header +{e}");
                    Assert.That(off & 1, Is.EqualTo(0));
                }
                // The trap address is the long word the stub reads PC-relative.
                Assert.That(patched[s + 0xCE], Is.EqualTo(0x00));
                Assert.That(patched[s + 0xCF], Is.EqualTo(0xC0));
                Assert.That(patched[s + 0xD0], Is.EqualTo(0x00));
                Assert.That(patched[s + 0xD1], Is.EqualTo(0x69));
                Assert.That(CompactMacFloppyDriverRomPatch.IsPatchedDriver(patched), Is.True);
                // Checksum compare instruction is the stock one and the stored sum matches the words.
                Assert.That(patched[0xD92], Is.EqualTo(0xB7));
                Assert.That(patched[0xD93], Is.EqualTo(0x81));
                uint stored = ((uint)patched[0] << 24) | ((uint)patched[1] << 16) | ((uint)patched[2] << 8) | patched[3];
                Assert.That(stored, Is.EqualTo(CompactMacFloppyDriverRomPatch.ComputeRomSum(patched)));
            });
        }

        [Test]
        public void RomPatch_AcceptsAnAlreadyPatchedImage_AndRejectsOthers()
        {
            byte[] rom = SyntheticStockPlusRom();
            CompactMacFloppyDriverRomPatch.Apply(rom, out byte[]? once);
            Assert.That(CompactMacFloppyDriverRomPatch.CanApply(once!), Is.True, "a patched image can be patched again");
            Assert.That(CompactMacFloppyDriverRomPatch.Apply(once!, out byte[]? twice), Is.True);
            Assert.That(twice, Is.EqualTo(once), "applying twice gives the same bytes");

            Assert.That(CompactMacFloppyDriverRomPatch.CanApply(new byte[256 * 1024]), Is.False, "a blank SE-sized image has no .Sony header");
            byte[] junk = new byte[CompactMacFloppyDriverRomPatch.PlusRomSize];
            Assert.That(CompactMacFloppyDriverRomPatch.CanApply(junk), Is.False, "no .Sony header → not known");
            Assert.That(CompactMacFloppyDriverRomPatch.Apply(junk, out byte[]? none), Is.False);
            Assert.That(none, Is.Null);
        }

        [Test]
        public void RomPatch_FindsTheSonyDriverByItsHeader_InAnSeSizedImage()
        {
            // A blank 256 KB image with the SE ROM's own .Sony header bytes at the SE's offset.
            byte[] rom = new byte[CompactMacFloppyDriverRomPatch.SeRomSize];
            byte[] seHeader =
            {
                0x4F, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x00, 0x6E, 0x03, 0x8C, 0x01, 0xF6, 0x03, 0x3E,
                0x00, 0x18, 0x05, 0x2E, 0x53, 0x6F, 0x6E, 0x79,
            };
            Array.Copy(seHeader, 0, rom, CompactMacFloppyDriverRomPatch.SeSonyDriverOffset, seHeader.Length);
            // A bare ".Sony" in a name list, as the SE ROM has at $7BC, must not be taken for the driver.
            byte[] bareName = { 0x05, 0x2E, 0x53, 0x6F, 0x6E, 0x79 };
            Array.Copy(bareName, 0, rom, 0x7BC, bareName.Length);

            Assert.That(CompactMacFloppyDriverRomPatch.FindSonyDriver(rom), Is.EqualTo(CompactMacFloppyDriverRomPatch.SeSonyDriverOffset));
            Assert.That(CompactMacFloppyDriverRomPatch.Apply(rom, out byte[]? patched), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(patched![CompactMacFloppyDriverRomPatch.SeSonyDriverOffset], Is.EqualTo(0x6F), "our driver's flags word sits where the SE's driver was");
                Assert.That(patched[0x7BC], Is.EqualTo(0x05), "the name-list entry is untouched");
                uint stored = (uint)((patched[0] << 24) | (patched[1] << 16) | (patched[2] << 8) | patched[3]);
                Assert.That(stored, Is.EqualTo(CompactMacFloppyDriverRomPatch.ComputeRomSum(patched)), "the checksum is recomputed for the SE image too");
                Assert.That(CompactMacFloppyDriverRomPatch.IsPatchedDriver(patched), Is.True);
            });
        }

        [Test]
        public void RomPatch_StubReferencesResolveToTheTrapAddress()
        {
            // Every "movea.l PVADDR(pc),An" in the stub (opcode 267A / 247A) must point at the
            // trap long word: displacement is relative to the extension word's address.
            byte[] rom = SyntheticStockPlusRom();
            CompactMacFloppyDriverRomPatch.Apply(rom, out byte[]? patched);
            int s = CompactMacFloppyDriverRomPatch.PlusSonyDriverOffset;
            int found = 0;
            for (int i = s + 0x18; i < s + 0xCE; i += 2)
            {
                ushort op = (ushort)((patched![i] << 8) | patched[i + 1]);
                if (op == 0x267A || op == 0x247A)
                {
                    short disp = (short)((patched[i + 2] << 8) | patched[i + 3]);
                    Assert.That(i + 2 + disp, Is.EqualTo(s + 0xCE), $"PC-relative load at +0x{i - s:X}");
                    found++;
                }
            }
            Assert.That(found, Is.EqualTo(4), "Open, Prime, Control and Status each load the trap address");
        }
    }
}
