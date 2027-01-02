//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

using RetroCore.Abstractions.Chips;

using NUnit.Framework;

using DescriptionAttribute = System.ComponentModel.DescriptionAttribute;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Every emulated chip shows its registers in the Chip Inspector and in the chip commands, or says why it has none.
    /// </summary>
    /// <remarks>
    /// The chips are found by reflection: every class in the RetroCore DLLs next to this test that implements
    /// <see cref="IChip"/> and is not part of the bus itself. A class without a register map must be in
    /// <see cref="s_withoutMap"/> with the reason. There is no other way past this test.
    /// </remarks>
    [TestFixture]
    public sealed partial class EveryChipRegisterMapTests
    {
        private const string DllPattern = "RetroCore.*.dll";
        private const string TestDllMark = ".Tests";

        /// <summary>
        /// A chip class has a register map or a stated reason to have none, and no reason is left over.
        /// </summary>
        [Test]
        public void EveryChip_HasARegisterMap_OrAStatedReason()
        {
            List<Type> chips = FindChipTypes();
            Assert.That(chips.Count, Is.GreaterThan(200), "the DLLs were not found next to the test");

            StringBuilder problems = new StringBuilder();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            int withMap = 0;
            for (int i = 0; i < chips.Count; i++)
            {
                string name = NameOf(chips[i]);
                seen.Add(name);
                bool hasReason = s_withoutMap.TryGetValue(name, out string? reason);
                if (HasMap(chips[i]))
                {
                    withMap++;
                    if (hasReason) problems.AppendLine($"{name}: has a register map, so the reason for having none must go");
                }
                else if (!hasReason || string.IsNullOrWhiteSpace(reason))
                {
                    problems.AppendLine($"{name}: no register map and no stated reason");
                }
            }

            string[] listed = new string[s_withoutMap.Count];
            s_withoutMap.Keys.CopyTo(listed, 0);
            for (int i = 0; i < listed.Length; i++)
            {
                if (!seen.Contains(listed[i])) problems.AppendLine($"{listed[i]}: listed as a chip without a map, but there is no such chip");
            }

            TestContext.Out.WriteLine($"{chips.Count} chip classes, {withMap} with a register map, {s_withoutMap.Count} with a stated reason for none");
            Assert.That(problems.ToString(), Is.Empty);
        }

        /// <summary>
        /// Every register map can be shown and read: widths and byte order are stated, no register lies over another
        /// one, every bit fits its register, and everything is described.
        /// </summary>
        [Test]
        public void EveryRegisterMap_IsSound()
        {
            List<Type> chips = FindChipTypes();
            StringBuilder problems = new StringBuilder();
            HashSet<Type> enumsDone = new HashSet<Type>();
            for (int i = 0; i < chips.Count; i++)
            {
                if (HasMap(chips[i])) CheckMaps(chips[i], enumsDone, problems);
            }
            Assert.That(problems.ToString(), Is.Empty);
        }

        /// <summary>
        /// A chip with a register whose read changes it has a safe read of its own, so that looking at it changes nothing.
        /// </summary>
        [Test]
        public void EveryChipWhoseReadsChangeIt_HasASafeRead()
        {
            List<Type> chips = FindChipTypes();
            StringBuilder problems = new StringBuilder();
            for (int i = 0; i < chips.Count; i++)
            {
                if (!HasMap(chips[i])) continue;
                ChipRegisterDescriptor[] registers;
                try
                {
                    registers = ChipRegisterInspection.DescribeRegistersOfType(chips[i]);
                }
                catch (InvalidOperationException)
                {
                    // Reported by EveryRegisterMap_IsSound.
                    continue;
                }
                bool memoryChanges = false;
                bool portsChange = false;
                for (int r = 0; r < registers.Length; r++)
                {
                    if (registers[r].IsIndirect || registers[r].Access != RegisterAccess.ReadHasSideEffects) continue;
                    // A chip that has memory and ports says with OnPorts that the register is a port.
                    if (registers[r].OnPorts || !typeof(IMemoryDevice).IsAssignableFrom(chips[i])) portsChange = true;
                    else memoryChanges = true;
                }
                if (memoryChanges) CheckSafeRead(chips[i], typeof(IMemoryDevice), nameof(IMemoryDevice.PeekByte), problems);
                if (portsChange) CheckSafeRead(chips[i], typeof(IIODevice), nameof(IIODevice.PeekPort), problems);
            }
            Assert.That(problems.ToString(), Is.Empty);
        }

        private static void CheckSafeRead(Type chip, Type device, string method, StringBuilder problems)
        {
            if (!device.IsAssignableFrom(chip)) return;
            InterfaceMapping mapping = chip.GetInterfaceMap(device);
            for (int i = 0; i < mapping.InterfaceMethods.Length; i++)
            {
                if (mapping.InterfaceMethods[i].Name != method) continue;
                Type? owner = mapping.TargetMethods[i]?.DeclaringType;
                if (owner == null || owner.IsInterface)
                {
                    problems.AppendLine($"{NameOf(chip)}: a read of a register changes the chip, and {method} is the plain read");
                }
            }
        }

        private static void CheckMaps(Type chip, HashSet<Type> enumsDone, StringBuilder problems)
        {
            string name = NameOf(chip);
            ChipRegisterDescriptor[] registers;
            try
            {
                registers = ChipRegisterInspection.DescribeRegistersOfType(chip);
            }
            catch (InvalidOperationException ex)
            {
                problems.AppendLine($"{name}: {ex.Message}");
                return;
            }

            // A port of an IIODevice16 is one 16-bit word on the bus. No byte of it has an address, so there is no order.
            bool wordPorts = typeof(IIODevice16).IsAssignableFrom(chip);
            for (int i = 0; i < registers.Length; i++)
            {
                ChipRegisterDescriptor r = registers[i];
                if (r.OnPorts && !typeof(IIODevice).IsAssignableFrom(chip)) problems.AppendLine($"{name}.{r.Name}: a port, and the chip has none");
                if (r.WidthBytes != 1 && r.WidthBytes != 2 && r.WidthBytes != 4) problems.AppendLine($"{name}.{r.Name}: {r.WidthBytes} bytes wide");
                if (!r.IsIndirect && !wordPorts && r.WidthBytes > 1 && r.ByteOrder == RegisterByteOrder.NotStated) problems.AppendLine($"{name}.{r.Name}: no byte order");
                if (r.BitsEnum != null) CheckBits(name, r, problems);
                if (!r.IsReadable) continue;
                for (int k = i + 1; k < registers.Length; k++)
                {
                    if (Overlap(r, registers[k])) problems.AppendLine($"{name}: {r.Name} and {registers[k].Name} lie over each other ({r.Bank})");
                }
            }

            ChipRegisterMapAttribute[] maps = ChipRegisterInspection.GetRegisterMapsOfType(chip);
            for (int i = 0; i < maps.Length; i++)
            {
                CheckDescriptions(maps[i].RegisterEnum, enumsDone, problems);
                CheckAccessWidths(name, maps[i], problems);
            }
            ChipIndirectRegisterMapAttribute? indirect = IndirectMapOf(chip);
            if (indirect != null)
            {
                CheckDescriptions(indirect.RegisterEnum, enumsDone, problems);
                if (!typeof(IIndirectRegisterFile).IsAssignableFrom(chip)) problems.AppendLine($"{name}: an indirect map, but no {nameof(IIndirectRegisterFile)}");
                CheckChannelNames(name, indirect, problems);
            }
        }

        // A chip that names its channels names every one of them, each with its own name.
        private static void CheckChannelNames(string chip, ChipIndirectRegisterMapAttribute map, StringBuilder problems)
        {
            string[]? names = map.ChannelNames;
            if (names == null) return;
            if (names.Length != map.ChannelCount)
            {
                problems.AppendLine($"{chip}: {names.Length} channel names for {map.ChannelCount} channels");
            }
            for (int i = 0; i < names.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(names[i])) problems.AppendLine($"{chip}: channel {i} has an empty name");
                for (int k = i + 1; k < names.Length; k++)
                {
                    if (string.Equals(names[i], names[k], StringComparison.OrdinalIgnoreCase)) problems.AppendLine($"{chip}: channels {i} and {k} have the same name");
                }
            }
        }

        private static bool Overlap(ChipRegisterDescriptor a, ChipRegisterDescriptor b)
        {
            if (!b.IsReadable || a.IsIndirect != b.IsIndirect || !string.Equals(a.Bank, b.Bank, StringComparison.Ordinal)) return false;
            if (a.IsIndirect) return a.Index == b.Index;
            if (a.OnPorts != b.OnPorts) return false;
            return a.Offset < b.Offset + (ulong)b.WidthBytes && b.Offset < a.Offset + (ulong)a.WidthBytes;
        }

        private static void CheckBits(string chip, ChipRegisterDescriptor register, StringBuilder problems)
        {
            FieldInfo[] bits = register.BitsEnum!.GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < bits.Length; i++)
            {
                ulong mask = RawValue(bits[i]);
                // Not shown by the tools: a value for "none", and a member that is there for the code only.
                if (mask == 0 || !IsShown(bits[i])) continue;
                if (register.WidthBytes < 8 && mask >> (register.WidthBytes * 8) != 0)
                {
                    problems.AppendLine($"{chip}.{register.Name}: bit {bits[i].Name} (0x{mask:X}) is outside its {register.WidthBytes} bytes");
                }
                if (string.IsNullOrWhiteSpace(bits[i].GetCustomAttribute<DescriptionAttribute>()?.Description))
                {
                    problems.AppendLine($"{chip}.{register.Name}: bit {bits[i].Name} has no description");
                }
            }
        }

        private static void CheckDescriptions(Type registerEnum, HashSet<Type> done, StringBuilder problems)
        {
            if (!done.Add(registerEnum)) return;
            FieldInfo[] fields = registerEnum.GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (IsShown(fields[i]) && string.IsNullOrWhiteSpace(fields[i].GetCustomAttribute<DescriptionAttribute>()?.Description))
                {
                    problems.AppendLine($"{registerEnum.FullName}.{fields[i].Name}: no description");
                }
            }
        }

        // The width the bus lets through and the width the tools show must be the same register.
        private static void CheckAccessWidths(string chip, ChipRegisterMapAttribute map, StringBuilder problems)
        {
            FieldInfo[] fields = map.RegisterEnum.GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                ChipRegisterAccessWidthAttribute? bus = fields[i].GetCustomAttribute<ChipRegisterAccessWidthAttribute>();
                if (bus == null) continue;
                int shown = fields[i].GetCustomAttribute<ChipRegisterWidthAttribute>()?.WidthBytes ?? map.RegisterWidthBytes;
                if (bus.SizeBytes != shown)
                {
                    problems.AppendLine($"{chip}.{fields[i].Name}: the bus takes {bus.SizeBytes} bytes, the map shows {shown}");
                }
            }
        }

        private static bool IsShown(FieldInfo field)
            => field.GetCustomAttribute<System.ComponentModel.BrowsableAttribute>()?.Browsable ?? true;

        private static ulong RawValue(FieldInfo field)
        {
            object raw = field.GetRawConstantValue()!;
            ulong value = raw is ulong u ? u : unchecked((ulong)Convert.ToInt64(raw));
            return value;
        }

        private static bool HasMap(Type chip)
            => ChipRegisterInspection.GetRegisterMapsOfType(chip).Length > 0 || IndirectMapOf(chip) != null;

        private static ChipIndirectRegisterMapAttribute? IndirectMapOf(Type chip)
            => chip.GetCustomAttribute<ChipIndirectRegisterMapAttribute>(inherit: false);

        private static string NameOf(Type type) => type.FullName!;

        private static List<Type> FindChipTypes()
        {
            List<Type> found = new List<Type>();
            string[] files = Directory.GetFiles(AppContext.BaseDirectory, DllPattern);
            Array.Sort(files, StringComparer.Ordinal);
            for (int f = 0; f < files.Length; f++)
            {
                string name = Path.GetFileNameWithoutExtension(files[f]);
                if (name.EndsWith(TestDllMark, StringComparison.Ordinal)) continue;
                Type[] types = Assembly.Load(new AssemblyName(name)).GetTypes();
                for (int i = 0; i < types.Length; i++)
                {
                    Type type = types[i];
                    if (!type.IsClass || type.IsAbstract || !typeof(IChip).IsAssignableFrom(type)) continue;
                    if (ChipRegisterInspection.IsInfrastructure(type)) continue;
                    found.Add(type);
                }
            }
            return found;
        }
    }
}
