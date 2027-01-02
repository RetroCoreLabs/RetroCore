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

using RetroCore.Abstractions.Chips;
using RetroCore.Desktop.Tests.Avalonia;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The tools show a write-only register exactly when its debug read gives the value last written.
    /// </summary>
    /// <remarks>
    /// The mark is <see cref="ChipRegisterBitsAttribute.DebugReadGivesWrittenValue"/>. The test writes to every write-only
    /// register of every part in the chip lists of the machines and looks at what the debug read gives. A mark on a
    /// register that gives something else would show a wrong value; a register that gives its value back and has no mark
    /// is hidden for no reason.
    /// </remarks>
    [TestFixture]
    public sealed class WriteOnlyRegisterValuesTests
    {
        private const string TheValue = "the value";

        // A register with fewer bits than its address gives back only the bits it has.
        private const string PartOfTheValue = "a part of the value";

        private static readonly byte[] s_patterns = new byte[] { 0x00, 0xFF, 0x55, 0xAA, 0x01, 0x80, 0x3C };

        /// <summary>
        /// A mark is there when, and only when, the value written comes back.
        /// </summary>
        [Test]
        public void TheMark_IsOnEveryWriteOnlyRegisterThatGivesItsValueBack()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("retrocore-writeonly");
            StringBuilder problems = new StringBuilder();
            HashSet<Type> seen = new HashSet<Type>();
            int looked = 0;
            List<Type> machines = EveryMachineStorageSlotGateTests.FindMachineTypes();
            for (int i = 0; i < machines.Count; i++)
            {
                MachineBase machine;
                try
                {
                    machine = (MachineBase)Activator.CreateInstance(machines[i])!;
                }
                catch (TargetInvocationException)
                {
                    // EveryMachineStorageSlotGateTests reports a machine that cannot be built.
                    continue;
                }
                try
                {
                    List<DiscoveredChip> chips = ChipDiscovery.CollectVisible(machine.Bus);
                    for (int j = 0; j < chips.Count; j++)
                    {
                        if (seen.Add(chips[j].Chip.GetType())) looked += LookAtChip(chips[j].Chip, problems);
                    }
                }
                finally
                {
                    if (machine is IDisposable disposable) disposable.Dispose();
                }
                GC.Collect();
            }
            TestContext.Out.WriteLine($"{looked} write-only registers read by address, in {seen.Count} classes of parts");
            Assert.That(looked, Is.GreaterThan(25), "the SID alone has 25");
            Assert.That(problems.ToString(), Is.Empty);
        }

        // Looks at every write-only register of a chip; returns how many there were.
        private static int LookAtChip(object chip, StringBuilder problems)
        {
            if (!ChipRegisterInspection.HasRegisterMap(chip)) return 0;
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            int looked = 0;
            for (int i = 0; i < registers.Length; i++)
            {
                ChipRegisterDescriptor r = registers[i];
                if (r.IsIndirect || r.Access != RegisterAccess.WriteOnly) continue;
                looked++;
                string found = Measure(chip, r);
                bool comesBack = found == TheValue || found == PartOfTheValue;
                if (comesBack == r.DebugReadGivesWrittenValue) continue;
                problems.AppendLine($"{chip.GetType().FullName}.{r.Name}: {(r.DebugReadGivesWrittenValue ? "marked" : "not marked")}, the debug read gives {found}{Twin(registers, i)}");
            }
            return looked;
        }

        // Writes the patterns one after the other and says in words what the debug read gives.
        private static string Measure(object chip, ChipRegisterDescriptor register)
        {
            ulong kept = 0;
            ulong always = ulong.MaxValue;
            StringBuilder pairs = new StringBuilder();
            bool same = true;
            ulong differs = 0;
            for (int i = 0; i < s_patterns.Length; i++)
            {
                ulong written = 0;
                for (int b = 0; b < register.WidthBytes; b++) written = (written << 8) | s_patterns[i];
                ulong value;
                try
                {
                    ChipRegisterInspection.WriteRegister(chip, register, written);
                    value = ReadForDebug(chip, register);
                }
                catch (Exception e) when (e is NotSupportedException || e is InvalidOperationException)
                {
                    return "no answer (" + e.GetType().Name + ")";
                }
                if (value != written) same = false;
                differs |= value ^ written;
                kept |= value;
                always &= value;
                pairs.Append($" {written:X}:{value:X}");
            }
            if (same) return TheValue;
            if (kept == always) return $"{kept:X} always";
            // The bits that move must all follow the value written; the others must stand still.
            return ((kept ^ always) & differs) == 0 ? PartOfTheValue : "something else" + pairs;
        }

        // The debug read by address, whether the register is marked or not.
        private static ulong ReadForDebug(object chip, ChipRegisterDescriptor r)
        {
            ChipRegisterDescriptor open = new ChipRegisterDescriptor(r.Bank, r.Name, r.Description, r.Offset, r.Index, false, 1,
                r.WidthBytes, RegisterAccess.ReadWrite, null, r.ByteOrder, r.OnPorts);
            return ChipRegisterInspection.ReadRegister(chip, open, 0, live: false);
        }

        // Names another register at the same address, which the debug read may belong to.
        private static string Twin(ChipRegisterDescriptor[] registers, int index)
        {
            for (int i = 0; i < registers.Length; i++)
            {
                if (i == index || registers[i].IsIndirect || registers[i].OnPorts != registers[index].OnPorts) continue;
                if (registers[i].Offset == registers[index].Offset) return " (shares its address with " + registers[i].Name + ")";
            }
            return string.Empty;
        }
    }
}
