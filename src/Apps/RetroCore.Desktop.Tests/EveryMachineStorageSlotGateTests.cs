//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Catalogue;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// One storage rule for every machine the app offers: a machine that declares a disk, tape or
    /// hard-disk folder must show a storage slot of that kind through a <see cref="MachineBase"/>
    /// reference.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The main window holds the running machine as <see cref="MachineBase"/> and shows the Disks
    /// button only when <see cref="MachineBase.GetStorageSlots"/> returns something; the Storage
    /// window mounts through the same base members. A machine that keeps its drives behind private
    /// interface members, or never registers them at all, has media folders on disk and no way to
    /// put anything in a drive. That is how the C64, the C128 and the Commodore LCD lost their Disks
    /// button (fixed 2026-10-31 by registering the shared IEC drive bay into the base registry).
    /// </para>
    /// <para>
    /// The machines are found the way the app finds them: every non-hidden <c>[Machine]</c> class in
    /// the machine DLLs next to this test. Each is built with its parameterless constructor, which
    /// is where every machine registers its slots, and is not run.
    /// </para>
    /// <para>
    /// Some drives belong to a unit the user fits with an option, such as the hard disk unit of an Amiga
    /// 500, which was sold without one. When a kind of slot is missing, the values of the options on the
    /// machine's Cards tab are tried one by one, and one of them must bring it.
    /// </para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class EveryMachineStorageSlotGateTests
    {
        private const string MachineDllPattern = "RetroCore.Machines.*.dll";

        // The SCSI card of the Apple II goes in only with its ROM. An empty file of the right size does for its slot, so the
        // test does not need the ROM of the user.
        private const string HardDiskCardRom = "341-0437-A.bin";
        private const int HardDiskCardRomSize = 0x4000;

        [Test]
        public void EveryDeclaredDiskTapeOrHardDiskFolder_HasAMatchingSlot_ThroughMachineBase()
        {
            List<Type> machines = FindMachineTypes();
            Assert.That(machines.Count, Is.GreaterThan(20), "the machine DLLs were not found next to the test");

            StringBuilder problems = new StringBuilder();
            StringBuilder report = new StringBuilder();
            for (int i = 0; i < machines.Count; i++)
            {
                CheckMachine(machines[i], problems, report);
            }
            TestContext.Out.WriteLine(report.ToString());
            Assert.That(problems.ToString(), Is.Empty, "machines whose declared media cannot be mounted");
        }

        /// <summary>
        /// The machine declares a media folder for its CD drive, for its hard disk, and for a SCSI target for each kind of
        /// device, so the folder is there for the user to fill and the media picker has one to open.
        /// </summary>
        [Test]
        public void EveryCdDriveHardDiskAndTypedTarget_HasADeclaredFolder()
        {
            List<Type> machines = FindMachineTypes();
            StringBuilder problems = new StringBuilder();
            int typed = 0;
            for (int i = 0; i < machines.Count; i++)
            {
                typed += CheckTypedTargets(machines[i], problems);
                GC.Collect();
            }
            Assert.That(typed, Is.GreaterThan(0), "no machine with typed targets was found");
            Assert.That(problems.ToString(), Is.Empty, "kinds of device without a media folder");
        }

        // Adds a line for each device kind without a declared folder; returns how many typed slots there are.
        private static int CheckTypedTargets(Type type, StringBuilder problems)
        {
            MachineBase machine;
            try
            {
                machine = (MachineBase)Activator.CreateInstance(type)!;
            }
            catch (TargetInvocationException)
            {
                // EveryDeclaredDiskTapeOrHardDiskFolder_HasAMatchingSlot_ThroughMachineBase reports it.
                return 0;
            }

            int typed = 0;
            MediaDirectoryAttribute[] folders = MediaDirectoryAttribute.ForMachine(type);
            IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                StorageDeviceType[]? kinds = slots[i].DeviceTypes;
                if (kinds == null)
                {
                    if (slots[i].MediaCategory != MachineMediaType.OpticalDisks && slots[i].MediaCategory != MachineMediaType.HardDisks) continue;
                    bool own = false;
                    for (int f = 0; f < folders.Length; f++) own |= folders[f].MediaType == slots[i].MediaCategory;
                    if (!own) problems.AppendLine($"{type.FullName}: {slots[i].SlotId} takes {slots[i].MediaCategory} and declares no folder for it");
                    continue;
                }
                typed++;
                for (int k = 0; k < kinds.Length; k++)
                {
                    bool declared = false;
                    for (int f = 0; f < folders.Length; f++)
                    {
                        declared |= folders[f].MediaType == kinds[k].MediaCategory;
                    }
                    if (!declared) problems.AppendLine($"{type.FullName}: {slots[i].SlotId} takes a {kinds[k].DisplayName} and declares no folder for it");
                }
            }
            if (machine is IDisposable disposable) disposable.Dispose();
            return typed;
        }

        /// <summary>
        /// Every machine in the catalogue is released once it was built, looked at and disposed, and
        /// the memory is given back: the test above builds them all in one go.
        /// </summary>
        [Test]
        public void EveryMachine_IsReleasedOnceDisposed()
        {
            List<Type> machines = FindMachineTypes();
            long before = GC.GetTotalMemory(true);
            global::RetroCore.TestHelpers.ReleaseCheck check = new global::RetroCore.TestHelpers.ReleaseCheck();
            long peak = 0;
            for (int i = 0; i < machines.Count; i++)
            {
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                BuildAndDispose(machines[i], check);
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                if (allocated > 100L << 20) TestContext.Out.WriteLine(machines[i].Name + " allocates " + (allocated >> 20) + " MB");
                peak = Math.Max(peak, GC.GetTotalMemory(false));

                // Collect before the next: some machines have 1 GiB of RAM, and 67 of them in one go
                // reach 3.6 GB before the collector runs by itself.
                GC.Collect();
            }

            long after = GC.GetTotalMemory(true);
            TestContext.Out.WriteLine(machines.Count + " machine types: managed heap before " + (before >> 20) + " MB, highest " + (peak >> 20) + " MB, after a collection " + (after >> 20) + " MB");
            check.AssertReleased();
        }

        /// <summary>Build one machine, remember it weakly and dispose it; not inlined, so no local keeps it.</summary>
        /// <param name="type">The machine type.</param>
        /// <param name="check">Where it is remembered.</param>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void BuildAndDispose(Type type, global::RetroCore.TestHelpers.ReleaseCheck check)
        {
            MachineBase machine;
            try
            {
                machine = (MachineBase)Activator.CreateInstance(type)!;
            }
            catch (TargetInvocationException ex)
            {
                TestContext.Out.WriteLine(type.Name + " could not be built: " + ex.InnerException?.Message);
                return;
            }

            check.Add(type.Name, machine);
            machine.GetStorageSlots();
            if (machine is IDisposable disposable) disposable.Dispose();
        }

        private static void CheckMachine(Type type, StringBuilder problems, StringBuilder report)
        {
            MediaDirectoryAttribute[] attrs = MediaDirectoryAttribute.ForMachine(type);
            bool wantsDisks = false;
            bool wantsTapes = false;
            bool wantsHardDisks = false;
            for (int i = 0; i < attrs.Length; i++)
            {
                MachineMediaType kind = attrs[i].MediaType;
                wantsDisks |= kind == MachineMediaType.Disks;
                wantsTapes |= kind == MachineMediaType.Tapes;
                wantsHardDisks |= kind == MachineMediaType.HardDisks;
            }
            if (!wantsDisks && !wantsTapes && !wantsHardDisks)
            {
                return;
            }

            Stopwatch sw = Stopwatch.StartNew();
            MachineBase machine;
            try
            {
                machine = (MachineBase)Activator.CreateInstance(type)!;
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                problems.AppendLine($"{type.FullName}: could not be built ({inner.GetType().Name}: {inner.Message})");
                return;
            }

            try
            {
                IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();
                bool hasDisks = false;
                bool hasTapes = false;
                bool hasHardDisks = false;
                StringBuilder names = new StringBuilder();
                for (int i = 0; i < slots.Count; i++)
                {
                    MachineMediaType kind = slots[i].MediaCategory;
                    hasDisks |= kind == MachineMediaType.Disks;
                    hasTapes |= kind == MachineMediaType.Tapes;
                    hasHardDisks |= kind == MachineMediaType.HardDisks;
                    names.Append(' ').Append(slots[i].SlotId).Append('=').Append(kind);

                    // A slot that offers device kinds (a Sun SCSI target that can be a disk, a QIC
                    // tape or a CD-ROM) takes each kind's media too.
                    StorageDeviceType[]? deviceTypes = slots[i].DeviceTypes;
                    if (deviceTypes != null)
                    {
                        for (int j = 0; j < deviceTypes.Length; j++)
                        {
                            MachineMediaType sub = deviceTypes[j].MediaCategory;
                            hasDisks |= sub == MachineMediaType.Disks;
                            hasTapes |= sub == MachineMediaType.Tapes;
                            hasHardDisks |= sub == MachineMediaType.HardDisks;
                            names.Append(j == 0 ? "(" : ",").Append(deviceTypes[j].Id).Append(j == deviceTypes.Length - 1 ? ")" : "");
                        }
                    }
                }
                report.AppendLine($"{type.Name}: slots{names} ({sw.ElapsedMilliseconds} ms)");

                hasDisks = hasDisks || !wantsDisks || AnOptionBrings(type, MachineMediaType.Disks, report);
                hasTapes = hasTapes || !wantsTapes || AnOptionBrings(type, MachineMediaType.Tapes, report);
                hasHardDisks = hasHardDisks || !wantsHardDisks || AnOptionBrings(type, MachineMediaType.HardDisks, report);
                if (wantsDisks && !hasDisks)
                {
                    problems.AppendLine($"{type.FullName}: declares a Disks folder but has no disk slot");
                }
                if (wantsTapes && !hasTapes)
                {
                    problems.AppendLine($"{type.FullName}: declares a Tapes folder but has no tape slot");
                }
                if (wantsHardDisks && !hasHardDisks)
                {
                    problems.AppendLine($"{type.FullName}: declares a HardDisks folder but has no hard-disk slot");
                }
            }
            finally
            {
                if (machine is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
        }

        // True when one value of one option on the Cards tab gives the machine a slot of this kind. The other
        // options can open files and lines of the PC, so they are left alone.
        private static bool AnOptionBrings(Type type, MachineMediaType kind, StringBuilder report)
        {
            if (!typeof(IConfigurableMachine).IsAssignableFrom(type)) return false;
            string folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "card-roms-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (RetroCorePaths.UseFoldersUntilDisposed(folder, Path.Combine(folder, "data")))
                {
                    string roms = RetroCorePaths.GetMachineRomsRoot(type);
                    Directory.CreateDirectory(roms);
                    File.WriteAllBytes(Path.Combine(roms, HardDiskCardRom), new byte[HardDiskCardRomSize]);
                    return AnOptionBringsHere(type, kind, report);
                }
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        private static bool AnOptionBringsHere(Type type, MachineMediaType kind, StringBuilder report)
        {
            object[] options = type.GetCustomAttributes(typeof(MachineOptionAttribute), true);
            for (int i = 0; i < options.Length; i++)
            {
                MachineOptionAttribute option = (MachineOptionAttribute)options[i];
                if (option.Tab != MachineOptionTab.Cards) continue;
                string[] values = option.Values.Split('|', StringSplitOptions.RemoveEmptyEntries);
                for (int j = 0; j < values.Length; j++)
                {
                    if (values[j] == option.Default) continue;
                    string argument = "--" + option.Name + "=" + values[j];
                    if (!HasSlotWith(type, argument, kind)) continue;
                    report.AppendLine($"{type.Name}: {kind} slot with {argument}");
                    return true;
                }
            }
            return false;
        }

        private static bool HasSlotWith(Type type, string argument, MachineMediaType kind)
        {
            MachineBase machine = (MachineBase)Activator.CreateInstance(type)!;
            try
            {
                try
                {
                    ((IConfigurableMachine)machine).ConfigureFromArgs(new[] { argument });
                }
                catch (ArgumentException)
                {
                    return false;    // another card whose ROM is not there; it is not the one that brings the slot
                }
                IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();
                for (int i = 0; i < slots.Count; i++)
                {
                    if (slots[i].MediaCategory == kind) return true;
                }
                return false;
            }
            finally
            {
                if (machine is IDisposable disposable) disposable.Dispose();
            }
        }

        /// <summary>
        /// Finds the machines of the catalogue in the machine DLLs next to the test.
        /// </summary>
        /// <returns>
        /// Every machine class that is not hidden.
        /// </returns>
        internal static List<Type> FindMachineTypes()
        {
            List<Type> found = new List<Type>();
            // Machine packages under both name roots (RetroCore.Machines.* since the PC/XT, 2026-11-19).
            string[] oldRoot = Directory.GetFiles(AppContext.BaseDirectory, MachineDllPattern);
            string[] newRoot = Directory.GetFiles(AppContext.BaseDirectory, "RetroCore.Machines.*.dll");
            string[] dlls = new string[oldRoot.Length + newRoot.Length];
            Array.Copy(oldRoot, dlls, oldRoot.Length);
            Array.Copy(newRoot, 0, dlls, oldRoot.Length, newRoot.Length);
            Array.Sort(dlls, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < dlls.Length; i++)
            {
                Assembly asm = Assembly.LoadFrom(dlls[i]);
                List<MachineCatalogueEntry> entries = MachineCatalogueScanner.ScanAssembly(asm, dlls[i]);
                for (int j = 0; j < entries.Count; j++)
                {
                    Type? t = asm.GetType(entries[j].MachineTypeFullName);
                    if (t != null && typeof(MachineBase).IsAssignableFrom(t) && found.IndexOf(t) < 0)
                    {
                        found.Add(t);
                    }
                }
            }
            return found;
        }
    }
}
