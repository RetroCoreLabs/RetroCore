//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// A test project takes it in with a Compile line in its project file.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RetroCore.Testing
{
    /// <summary>
    /// A picture of everything an object holds: each field of each object that can be reached from it, down to the bytes
    /// of the memory. For a machine that is every chip, card, drive, processor and queue, also those no test knows of.
    /// </summary>
    internal sealed class MachineState
    {
        private const BindingFlags OwnFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        // The parts of the host, which have a life of their own. The two of RetroCore measure and hold the speed.
        private static readonly string[] s_leftOut =
        {
            "System.Threading.", "System.IO.", "System.Net.", "System.Reflection.", "System.Diagnostics.", "System.Runtime.", "Microsoft.",
            "RetroCore.Debugger.", "RetroCore.Hosting.", "RetroCore.Common.Logger", "RetroCore.Machines.Base.SpeedLimiter", "RetroCore.Machines.Base.HostSpeedMeter",
            "RetroCore.Machines.Base.Scheduler.HostWakeBell",
            // Pictures and sounds counted by the clock of the host, for the host's own display.
            "RetroCore.Abstractions.Chips.DisplayStatistics", "RetroCore.Abstractions.Chips.FrameRateTracker",
            // Code made for the host, with addresses in its memory.
            "RetroCore.CPU.SPARC.SparcJit", "RetroCore.CPU.RiscV.DecodedBlockCache", "RetroCore.CPU.RiscV.Jit", "RetroCore.Abstractions.Chips.AudioSnapshot",
        };

        // Fields that are no state of the machine.
        private static readonly HashSet<string> s_leftOutFields = new HashSet<string>
        {
            // The sound measured for the host's own display, by the clock of the host.
            "<LastUpdateTime>k__BackingField", "_rmsSampleCount", "_rmsAccumulator", "_peakLevel", "<RmsLevel>k__BackingField",
            "_tempVisualizationBuffer", "_visualizationBuffers",
            // What the debugger keeps in the processor: its watches, its last stop, the addresses seen while it is there.
            "_breakpointStopPc", "_pcHistory", "_pcHistorySlot", "_nextRegisterWatchId", "_registerWatches", "_lastRegisterWatchHits", "_contextKinds",
            // The x86 marks here for the debugger which entries were used last, beside the bits of the processor itself.
            "_tlb486Lru",
            // Counted for the user, and not the same when code runs in other blocks.
            "_tlbHits", "_tlbMisses", "Loads", "Stores", "_deadlineSteps", "<BlockStepsForCode>k__BackingField",
            "_jitReturns", "_jitMemoryExits", "JitChains", "_jitBlocks", "_jitAssembler", "_jitMade", "<JitBlockCalls>k__BackingField", "<JitSteps>k__BackingField", "<JitLookups>k__BackingField",
            "<JitMakeTicks>k__BackingField", "<JitLayoutTicks>k__BackingField",
            // An address in the memory of the host.
            "RecentWords",
            // Instructions until the host is served again: its console, the file of the battery memory.
            "_sinceYield", "_nvramTicksSinceAutoSave", "_watchInstructions",
            // Where the processor waits for the clock of the host.
            "_nextTargetTicks",
        };

        private static readonly Dictionary<Type, FieldInfo[]> s_fields = new Dictionary<Type, FieldInfo[]>();
        private static readonly MethodInfo s_hashArray = typeof(MachineState).GetMethod(nameof(HashArray), BindingFlags.Static | BindingFlags.NonPublic)!;

        private readonly Dictionary<object, ulong> _seen = new Dictionary<object, ulong>(ReferenceEqualityComparer.Instance);
        private readonly Queue<(object Item, string Path)> _waiting = new Queue<(object, string)>();
        private readonly Dictionary<string, ulong> _values = new Dictionary<string, ulong>();

        private MachineState()
        {
        }

        /// <summary>
        /// Gets how many values the picture has; an array counts as one.
        /// </summary>
        public int Count => _values.Count;

        /// <summary>
        /// Takes the picture. Nothing may run meanwhile.
        /// </summary>
        /// <param name="root">
        /// The machine.
        /// </param>
        /// <returns>
        /// The picture.
        /// </returns>
        public static MachineState Of(object root)
        {
            MachineState state = new MachineState();
            state.MarkOf(root, "");
            while (state._waiting.Count > 0)
            {
                (object item, string path) = state._waiting.Dequeue();
                state.Look(item, path);
            }
            return state;
        }

        /// <summary>
        /// Names what is not the same in another picture.
        /// </summary>
        /// <param name="other">
        /// The other picture.
        /// </param>
        /// <returns>
        /// The way to each field, from the root.
        /// </returns>
        public List<string> DifferencesFrom(MachineState other)
        {
            List<string> all = new List<string>();
            foreach (KeyValuePair<string, ulong> value in _values)
            {
                if (!other._values.TryGetValue(value.Key, out ulong there)) all.Add(value.Key + " (only in one)");
                else if (there != value.Value) all.Add($"{value.Key} ({there:X} and {value.Value:X})");
            }
            foreach (string path in other._values.Keys)
            {
                if (!_values.ContainsKey(path)) all.Add(path + " (only in one)");
            }
            return all;
        }

        private static bool IsLeftOut(Type type)
        {
            if (typeof(MemberInfo).IsAssignableFrom(type) || typeof(System.IO.Stream).IsAssignableFrom(type)) return true;
            string name = type.FullName ?? type.Name;
            foreach (string start in s_leftOut)
            {
                if (name.StartsWith(start, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static FieldInfo[] FieldsOf(Type type)
        {
            if (s_fields.TryGetValue(type, out FieldInfo[]? known)) return known;
            List<FieldInfo> all = new List<FieldInfo>();
            for (Type? at = type; at != null && at != typeof(object); at = at.BaseType) all.AddRange(at.GetFields(OwnFields));
            return s_fields[type] = all.ToArray();
        }

        private static ulong HashArray<T>(T[] array)
            where T : struct
        {
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(new ReadOnlySpan<T>(array));
            ReadOnlySpan<ulong> words = MemoryMarshal.Cast<byte, ulong>(bytes);
            ulong hash = (ulong)bytes.Length;
            for (int i = 0; i < words.Length; i++) hash = (hash ^ words[i]) * 0x9E3779B97F4A7C15 + (hash >> 29);
            for (int i = words.Length * 8; i < bytes.Length; i++) hash = (hash ^ bytes[i]) * 0x100000001B3;
            return hash;
        }

        // An object is marked with the way it was first reached: a field that points to another one now has another mark.
        private ulong MarkOf(object item, string path)
        {
            if (_seen.TryGetValue(item, out ulong mark)) return mark;
            mark = HashArray(path.ToCharArray());
            _seen[item] = mark;
            _waiting.Enqueue((item, path));
            return mark;
        }

        private void Look(object item, string path)
        {
            Type type = item.GetType();
            if (item is Array array)
            {
                LookAtArray(array, type.GetElementType()!, path);
                return;
            }
            // Their inner order depends on where the objects lie in the host's memory.
            if (item is IDictionary table && type.IsGenericType)
            {
                int at = 0;
                foreach (DictionaryEntry entry in table)
                {
                    Keep(entry.Key, entry.Key.GetType(), path + "[key " + at + "]");
                    Keep(entry.Value, entry.Value?.GetType() ?? typeof(object), path + "[" + at++ + "]");
                }
                _values[path + ".Count"] = (ulong)table.Count;
                return;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>))
            {
                int at = 0;
                foreach (object? entry in (IEnumerable)item) Keep(entry, entry?.GetType() ?? typeof(object), path + "{" + at++ + "}");
                return;
            }
            LookAtFields(item, type, path);
        }

        private void LookAtFields(object item, Type type, string path)
        {
            foreach (FieldInfo field in FieldsOf(type))
            {
                if (field.FieldType.IsPointer || field.FieldType.IsFunctionPointer || s_leftOutFields.Contains(field.Name)) continue;
                Keep(field.GetValue(item), field.FieldType, path + "." + field.Name);
            }
        }

        private void LookAtArray(Array array, Type element, string path)
        {
            _values[path + ".Length"] = (ulong)array.LongLength;
            if (array.LongLength == 0 || element.IsPointer) return;
            if (array.Rank == 1 && element.IsValueType && !(bool)typeof(RuntimeHelpers)
                .GetMethod(nameof(RuntimeHelpers.IsReferenceOrContainsReferences))!.MakeGenericMethod(element).Invoke(null, null)!)
            {
                _values[path] = (ulong)s_hashArray.MakeGenericMethod(element).Invoke(null, new object[] { array })!;
                return;
            }
            int at = 0;
            foreach (object? one in array)
            {
                // Empty places are not kept: some tables have a million of them.
                if (one != null) Keep(one, element, path + "[" + at + "]");
                at++;
            }
        }

        private void Keep(object? value, Type declared, string path)
        {
            if (value == null)
            {
                _values[path] = 0;
                return;
            }
            Type type = value.GetType();
            if (value is Delegate call)
            {
                // Who listens may change with the debugger; what a listener holds is part of the machine.
                Delegate[] targets = call.GetInvocationList();
                for (int i = 0; i < targets.Length; i++)
                {
                    if (targets[i].Target is object target && !IsLeftOut(target.GetType())) MarkOf(target, path + "()");
                }
                return;
            }
            if (IsLeftOut(type)) return;
            if (value is string text) _values[path] = HashArray(text.ToCharArray());
            else if (value is DateTime time) _values[path] = (ulong)time.ToBinary();
            else if (value is IntPtr or UIntPtr) return;
            else if (type.IsPrimitive || type.IsEnum || value is decimal) _values[path] = Number(value);
            else if (type.IsValueType) LookAtFields(value, type, path);
            else _values[path] = MarkOf(value, path);
        }

        private static ulong Number(object value) => value switch
        {
            double d => (ulong)BitConverter.DoubleToInt64Bits(d),
            float f => (ulong)BitConverter.SingleToInt32Bits(f),
            decimal m => (ulong)m.GetHashCode(),
            ulong u => u,
            Enum e => unchecked((ulong)Convert.ToInt64(Convert.ChangeType(e, Enum.GetUnderlyingType(e.GetType()) == typeof(ulong) ? typeof(long) : Enum.GetUnderlyingType(e.GetType())))),
            char c => c,
            _ => unchecked((ulong)Convert.ToInt64(value)),
        };
    }
}
