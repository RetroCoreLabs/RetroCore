//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    public sealed partial class EveryChipRegisterMapTests
    {
        /// <summary>
        /// On every machine of the catalogue, every register of every chip can be looked at the way the Chip Inspector does
        /// it: the register lies inside the addresses of the chip, the look throws nothing but a stated refusal, and it leaves
        /// every field of the chip as it was.
        /// </summary>
        [Test]
        public void EveryRegisterOfEveryMachine_CanBeLookedAt_AndTheChipStaysAsItWas()
        {
            List<Type> machines = EveryMachineStorageSlotGateTests.FindMachineTypes();
            Assert.That(machines.Count, Is.GreaterThan(20), "the machine DLLs were not found next to the test");

            StringBuilder problems = new StringBuilder();
            HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
            HashSet<Type> chips = new HashSet<Type>();
            int looks = 0;
            for (int i = 0; i < machines.Count; i++)
            {
                looks += LookAtMachine(machines[i], chips, reported, problems);

                // Some machines have 1 GiB of RAM.
                GC.Collect();
            }
            TestContext.Out.WriteLine($"{machines.Count} machines, {chips.Count} chip classes with a register map, {looks} registers looked at");
            Assert.That(problems.ToString(), Is.Empty);
        }

        private static int LookAtMachine(Type type, HashSet<Type> seen, HashSet<string> reported, StringBuilder problems)
        {
            MachineBase machine = (MachineBase)Activator.CreateInstance(type)!;
            try
            {
                int looks = 0;
                List<DiscoveredChip> chips = ChipDiscovery.CollectVisible(machine.Bus);
                for (int i = 0; i < chips.Count; i++)
                {
                    object chip = chips[i].Chip;
                    if (!ChipRegisterInspection.HasRegisterMap(chip)) continue;
                    seen.Add(chip.GetType());
                    looks += LookAtChip(type.Name, chip, reported, problems);
                }
                return looks;
            }
            finally
            {
                if (machine is IDisposable disposable) disposable.Dispose();
            }
        }

        private static int LookAtChip(string machine, object chip, HashSet<string> reported, StringBuilder problems)
        {
            string name = NameOf(chip.GetType());
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            bool hasWindow = ChipRegisterInspection.TryGetAddressWindow(chip, out uint start, out uint end);
            List<KeyValuePair<string, object?>> before = StateOf(chip);
            int looks = 0;
            for (int r = 0; r < registers.Length; r++)
            {
                ChipRegisterDescriptor register = registers[r];
                string label = name + "." + register.Name;
                if (!register.IsIndirect && hasWindow && start + register.Offset + (ulong)LastUnitOf(chip, register) > end)
                {
                    Report(reported, problems, $"{label}: at 0x{register.Offset:X}, outside the addresses 0x{start:X} to 0x{end:X} of the chip ({machine})");
                    continue;
                }
                for (int channel = 0; channel < register.ChannelCount; channel++)
                {
                    try
                    {
                        ChipRegisterInspection.TryReadRegister(chip, register, channel, live: false, out _, out _);
                        looks++;
                    }
                    catch (Exception ex)
                    {
                        Report(reported, problems, $"{label}: a look throws {ex.GetType().Name}: {ex.Message} ({machine})");
                    }
                }
            }

            List<KeyValuePair<string, object?>> after = StateOf(chip);
            if (after.Count != before.Count)
            {
                Report(reported, problems, $"{name}: a look at the registers changes what the chip holds ({machine})");
                return looks;
            }
            for (int i = 0; i < before.Count; i++)
            {
                if (before[i].Key == after[i].Key && Equals(before[i].Value, after[i].Value)) continue;
                Report(reported, problems, $"{name}: a look at the registers changes {before[i].Key} from {before[i].Value} to {after[i].Value} ({machine})");
            }
            return looks;
        }

        // The last address of the register, counted from its first: a chip on a bus of 16-bit words counts words.
        private static int LastUnitOf(object chip, ChipRegisterDescriptor register)
            => chip is IIODevice16 ? 0 : register.WidthBytes - 1;

        // One line for each register, not one for each machine that has the chip.
        private static void Report(HashSet<string> reported, StringBuilder problems, string line)
        {
            int machine = line.LastIndexOf('(');
            if (reported.Add(line.Substring(0, machine))) problems.AppendLine(line);
        }

        // Every number, text and array of numbers in the chip and in the objects of its own DLL that it holds. Other chips,
        // the bus and the machine are left out: they are not part of this chip.
        private static List<KeyValuePair<string, object?>> StateOf(object chip)
        {
            List<KeyValuePair<string, object?>> state = new List<KeyValuePair<string, object?>>();
            HashSet<object> done = new HashSet<object>(ReferenceEqualityComparer.Instance);
            AddState(chip, chip.GetType().Name, chip.GetType().Assembly, done, state);
            return state;
        }

        private static void AddState(object owner, string path, Assembly own, HashSet<object> done, List<KeyValuePair<string, object?>> state)
        {
            if (!owner.GetType().IsValueType && !done.Add(owner)) return;
            for (Type? type = owner.GetType(); type != null && type != typeof(object); type = type.BaseType)
            {
                FieldInfo[] fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                for (int i = 0; i < fields.Length; i++)
                {
                    // A pointer into memory outside the chip cannot be read by reflection.
                    if (fields[i].FieldType.IsPointer || fields[i].FieldType.IsByRefLike) continue;
                    AddValue(fields[i].GetValue(owner), path + "." + fields[i].Name, own, done, state);
                }
            }
        }

        private static void AddValue(object? value, string path, Assembly own, HashSet<object> done, List<KeyValuePair<string, object?>> state)
        {
            if (value == null) return;
            Type type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string)
            {
                state.Add(new KeyValuePair<string, object?>(path, value));
                return;
            }
            if (value is Array array)
            {
                Type element = type.GetElementType()!;
                if (element.IsPrimitive || element.IsEnum)
                {
                    HashCode hash = default;
                    hash.AddBytes(System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(
                        ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(array), Buffer.ByteLength(array)));
                    state.Add(new KeyValuePair<string, object?>(path, hash.ToHashCode()));
                }
                else if (element.Assembly == own && array.Length <= MostObjects)
                {
                    int index = 0;
                    for (IEnumerator items = array.GetEnumerator(); items.MoveNext(); index++)
                    {
                        AddValue(items.Current, path + "[" + index + "]", own, done, state);
                    }
                }
                return;
            }
            if (value is ICollection collection)
            {
                state.Add(new KeyValuePair<string, object?>(path + ".Count", collection.Count));
                return;
            }
            if (type.Assembly != own || value is Delegate || value is IChip || value is MachineBase || value is ISystemBus) return;
            AddState(value, path, own, done, state);
        }

        private const int MostObjects = 4096;
    }
}
