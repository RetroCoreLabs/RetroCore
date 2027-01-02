//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Storage;
using RetroCore.Media.DiskFiles;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// "New disk" over every machine: the kinds of new disk image each drive declares are valid, and
    /// the drives that do not offer one yet are a written list that only gets shorter.
    /// </summary>
    /// <remarks>
    /// Each machine is built as it starts with no options, so a drive that only an option or a card
    /// brings (a CMD HD on a Commodore, a hard disk card) is not looked at here; its own package
    /// tests it.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class EveryMachineNewImageTests
    {
        // Every disk, floppy and hard disk slot that offers no new disk yet, as "machine class: slot".
        // A machine that gets its kinds is taken off this list in the same change; the list may only
        // get shorter. When every machine is done, what is left here is the drives that take no new
        // disk by their nature, each with its reason.
        private static readonly string[] StillWithoutANewDisk =
        {
            "Amiga1200Machine: floppy0",
            "Amiga1200Machine: folder",
            "Amiga1200Machine: ide",
            "Amiga3000Machine: floppy0",
            "Amiga3000Machine: folder",
            "Amiga3000Machine: scsi",
            "Amiga4000Machine: floppy0",
            "Amiga4000Machine: folder",
            "Amiga4000Machine: ide",
            "Amiga500Machine: floppy0",
            "AppleIICloneMachine: disk",
            "AppleIIJPlusMachine: disk",
            "AppleIIOriginalMachine: disk",
            "AppleIIPlusMachine: disk",
            "AppleIIeEnhancedMachine: disk",
            "AppleIIeMachine: disk",
            "AtariMegaSTMachine: acsi0",
            "AtariMegaSTMachine: floppy0",
            "AtariSTMachine: acsi0",
            "AtariSTMachine: floppy0",
            "BBCMicroMachine: disk",
            "BbcMaster128Machine: disk",
            "BbcModelAMachine: disk",
            "BbcModelBPlus128Machine: disk",
            "BbcModelBPlus64Machine: disk",
            "C128Machine: drive",
            "C64Machine: drive",
            "Coco1Machine: disk",
            "Coco2Machine: disk",
            "Coco3Machine: disk",
            "Coco3Machine: ide",
            "CommodoreLcdMachine: drive",
            "Dragon32Machine: disk",
            "Dragon64Machine: disk",
            "Mac128Machine: floppy",
            "Mac512Machine: floppy",
            "MacClassicMachine: floppy",
            "MacClassicMachine: scsi",
            "MacIIciMachine: floppy",
            "MacIIciMachine: scsi",
            "MacSEMachine: floppy",
            "MacSEMachine: scsi",
            "PcAt286Machine: floppy",
            "PcAt386Machine: floppy",
            "PcAt486Cs4031Machine: floppy",
            "PcAt486Machine: floppy",
            "PcXtMachine: floppy",
            "PcXtMachine: hdd",
            "RiscV32BareMachine: vda",
            "RiscV32RtosMachine: vda",
            "RiscV64DebianDesktopMachine: vda",
            "RiscV64DebianMachine: vda",
            "RiscV64LinuxMachine: vda",
            "RiscV64LinuxScreenMachine: vda",
            "RiscV64NuttxMachine: vda",
            "RiscV64Xv6Machine: vda",
            "Sun2Machine: scsi",
            "Sun3Machine: scsi",
            "Sun4mMachine: scsi0",
            "Tiki100Machine: floppy",
            "Tiki100Machine: hdd",
        };

        /// <summary>
        /// Every kind a drive offers has an id that is unique on its drive, a name, a size, an ending
        /// the drive takes, and a maker that exists; a formatted kind declares the size its layout
        /// gives; and the list has the formatted kinds first.
        /// </summary>
        [Test]
        public void EveryDriveThatOffersNewDisks_DeclaresValidKinds()
        {
            List<Type> machines = EveryMachineStorageSlotGateTests.FindMachineTypes();
            Assert.That(machines.Count, Is.GreaterThan(20), "the machine DLLs were not found next to the test");

            StringBuilder problems = new StringBuilder();
            int offering = 0;
            for (int i = 0; i < machines.Count; i++)
            {
                MachineBase? machine = Build(machines[i]);
                if (machine == null) continue;
                try
                {
                    IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();
                    for (int s = 0; s < slots.Count; s++)
                    {
                        for (int unit = 0; unit < slots[s].MaxUnits; unit++)
                        {
                            IReadOnlyList<StorageImageSize> kinds = machine.GetImageSizes(slots[s].SlotId, unit);
                            if (kinds.Count == 0) continue;
                            offering++;
                            CheckKinds(machines[i].Name + ": " + slots[s].SlotId + " unit " + unit, slots[s], kinds, problems);
                        }
                    }
                }
                finally
                {
                    if (machine is IDisposable disposable) disposable.Dispose();
                }
                GC.Collect();
            }

            Assert.That(offering, Is.GreaterThan(0), "no drive that offers a new disk was found");
            Assert.That(problems.ToString(), Is.Empty, "kinds of new disk that are declared wrongly");
        }

        /// <summary>
        /// The disk, floppy and hard disk slots that offer no new disk are exactly the written list.
        /// </summary>
        /// <remarks>
        /// A slot counts as offering when one of its units does (a Sun SCSI slot offers a disk on
        /// every target but the CD-ROM's).
        /// </remarks>
        [Test]
        public void TheDrivesWithoutANewDisk_AreTheWrittenList()
        {
            List<Type> machines = EveryMachineStorageSlotGateTests.FindMachineTypes();
            List<string> without = new List<string>();
            for (int i = 0; i < machines.Count; i++)
            {
                MachineBase? machine = Build(machines[i]);
                if (machine == null) continue;
                try
                {
                    IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();
                    for (int s = 0; s < slots.Count; s++)
                    {
                        if (!TakesDisks(slots[s])) continue;
                        bool offers = false;
                        for (int unit = 0; unit < slots[s].MaxUnits && !offers; unit++)
                        {
                            offers = machine.GetImageSizes(slots[s].SlotId, unit).Count > 0;
                        }
                        if (!offers) without.Add(machines[i].Name + ": " + slots[s].SlotId);
                    }
                }
                finally
                {
                    if (machine is IDisposable disposable) disposable.Dispose();
                }
                GC.Collect();
            }
            without.Sort(StringComparer.Ordinal);

            TestContext.Out.WriteLine(without.Count + " disk, floppy and hard disk slots offer no new disk:");
            for (int i = 0; i < without.Count; i++) TestContext.Out.WriteLine("            \"" + without[i] + "\",");
            Assert.That(without, Is.EqualTo(StillWithoutANewDisk));
        }

        // Whether a slot holds floppies or hard disks, itself or through one of its device types.
        private static bool TakesDisks(StorageSlotDescriptor slot)
        {
            if (slot.MediaCategory == MachineMediaType.Disks || slot.MediaCategory == MachineMediaType.HardDisks) return true;
            StorageDeviceType[]? types = slot.DeviceTypes;
            if (types == null) return false;
            for (int i = 0; i < types.Length; i++)
            {
                if (types[i].MediaCategory == MachineMediaType.Disks || types[i].MediaCategory == MachineMediaType.HardDisks) return true;
            }
            return false;
        }

        private static void CheckKinds(string where, StorageSlotDescriptor slot, IReadOnlyList<StorageImageSize> kinds, StringBuilder problems)
        {
            bool unformattedSeen = false;
            for (int i = 0; i < kinds.Count; i++)
            {
                StorageImageSize kind = kinds[i];
                string what = where + ", kind '" + kind.Id + "'";
                if (string.IsNullOrWhiteSpace(kind.Id)) problems.AppendLine(where + ": kind " + i + " has no id");
                if (string.IsNullOrWhiteSpace(kind.DisplayName)) problems.AppendLine(what + " has no name");
                if (kind.Bytes <= 0) problems.AppendLine(what + " has no size");
                for (int j = 0; j < i; j++)
                {
                    if (string.Equals(kinds[j].Id, kind.Id, StringComparison.OrdinalIgnoreCase)) problems.AppendLine(what + " is declared twice");
                }

                // The ending: null means any ending the drive takes; a named one must be one of the drive's.
                if (kind.FileExtension != null && !TakesEnding(slot, kind.FileExtension))
                {
                    problems.AppendLine(what + " has the ending " + kind.FileExtension + ", which the drive does not take");
                }

                if (kind.Maker == StorageImageSize.LayoutMaker)
                {
                    if (!BlankDiskImageMaker.Instance.Knows(in kind))
                    {
                        problems.AppendLine(what + " names the layout '" + kind.MakerOption + "', which the layout maker does not have");
                    }
                    else if (BlankDiskImageMaker.TryGetLayout(kind.MakerOption, out long bytes, out _) && bytes != kind.Bytes)
                    {
                        problems.AppendLine(what + " declares " + kind.Bytes + " bytes, and its layout gives " + bytes);
                    }
                    if (!kind.IsFormatted) problems.AppendLine(what + " is made from a layout but is declared unformatted");
                }
                else if (kind.Maker == StorageImageSize.DskContainerMaker)
                {
                    // The storage slots make this file themselves, from the four numbers of the option.
                    if (!CpcDiskImage.TryNewUnformatted(in kind, out byte[] file))
                    {
                        problems.AppendLine(what + " gives the .dsk maker the numbers '" + kind.MakerOption + "', which make no file");
                    }
                    else if (file.Length != kind.Bytes)
                    {
                        problems.AppendLine(what + " declares " + kind.Bytes + " bytes, and its numbers give " + file.Length);
                    }
                    if (kind.IsFormatted) problems.AppendLine(what + " is a disk that was never formatted but is declared formatted");
                }
                else if (kind.Maker != StorageImageSize.ZerosMaker)
                {
                    problems.AppendLine(what + " names the maker '" + kind.Maker + "', which nobody has");
                }
                else if (kind.IsFormatted)
                {
                    problems.AppendLine(what + " is zeros but is declared formatted");
                }

                if (!kind.IsFormatted) unformattedSeen = true;
                else if (unformattedSeen) problems.AppendLine(what + " is formatted and comes after an unformatted kind");
            }
        }

        // Whether the slot, or one of its device types, takes files with this ending.
        private static bool TakesEnding(StorageSlotDescriptor slot, string ending)
        {
            string[] own = slot.FileExtensions;
            for (int i = 0; i < own.Length; i++)
            {
                if (string.Equals(own[i], ending, StringComparison.OrdinalIgnoreCase)) return true;
            }
            StorageDeviceType[]? types = slot.DeviceTypes;
            if (types == null) return false;
            for (int t = 0; t < types.Length; t++)
            {
                string[] endings = types[t].FileExtensions;
                for (int i = 0; i < endings.Length; i++)
                {
                    if (string.Equals(endings[i], ending, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }

        // The machine as it starts with no options; null when it cannot be built here (the slot gate test reports that).
        private static MachineBase? Build(Type type)
        {
            try
            {
                return (MachineBase)Activator.CreateInstance(type)!;
            }
            catch (TargetInvocationException)
            {
                return null;
            }
        }
    }
}
