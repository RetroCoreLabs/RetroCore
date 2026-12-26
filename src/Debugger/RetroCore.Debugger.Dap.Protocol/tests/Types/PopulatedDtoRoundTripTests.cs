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
using System.Text.Json;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Protocol.Tests.Types
{
    /// <summary>
    /// Fills every writable property on every <see cref="DapWireTypeAttribute"/>-decorated
    /// DTO with a non-default value, round-trips through JSON, and asserts
    /// every field survives. This is the real catch — a default-instance
    /// round-trip passes even with a broken <c>[JsonPropertyName]</c>
    /// because <c>null == null</c> and <c>0 == 0</c>; populating with
    /// distinctive values forces the serializer to actually carry the data.
    /// </summary>
    [TestFixture]
    public class PopulatedDtoRoundTripTests
    {
        /// <summary>Every DTO annotated with <see cref="DapWireTypeAttribute"/>.</summary>
        public static IEnumerable<Type> WireTypes()
        {
            Assembly asm = typeof(DapProtocolAssemblyMarker).Assembly;
            Type[] all = asm.GetTypes();
            for (int i = 0; i < all.Length; i++)
            {
                Type t = all[i];
                if (t.IsAbstract || t.IsInterface) continue;
                if (t.GetCustomAttribute<DapWireTypeAttribute>(inherit: false) == null) continue;
                if (t.GetConstructor(Type.EmptyTypes) == null) continue;
                yield return t;
            }
        }

        [TestCaseSource(nameof(WireTypes))]
        public void PopulatedInstance_RoundTripsEveryProperty(Type type)
        {
            object instance = Activator.CreateInstance(type)!;
            List<string> populated = new List<string>();
            PopulateAllProperties(instance, populated, depth: 0);

            JsonSerializerOptions opts = DapJsonOptions.Default;
            string firstJson = JsonSerializer.Serialize(instance, type, opts);
            object? roundTrip = JsonSerializer.Deserialize(firstJson, type, opts);
            Assert.That(roundTrip, Is.Not.Null);
            string secondJson = JsonSerializer.Serialize(roundTrip, type, opts);

            Assert.That(secondJson, Is.EqualTo(firstJson),
                "Populated round-trip mismatch for " + type.FullName +
                "\n  first:  " + firstJson +
                "\n  second: " + secondJson);

            // Extra guardrail: every property we set MUST appear in the JSON.
            // Catches missing/typo'd [JsonPropertyName] attributes that would
            // silently drop fields during serialization. Skip properties explicitly
            // marked [JsonIgnore] — those are in-memory-only by design.
            for (int i = 0; i < populated.Count; i++)
            {
                string propName = populated[i];
                PropertyInfo? p = type.GetProperty(propName);
                if (p == null) continue;
                if (p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() != null) continue;

                string expectedSerializedName = opts.PropertyNamingPolicy?.ConvertName(propName) ?? propName;
                string? explicitName = p.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>()?.Name;
                string needle = "\"" + (explicitName ?? expectedSerializedName) + "\":";
                Assert.That(firstJson, Does.Contain(needle),
                    "Property '" + propName + "' on " + type.FullName + " didn't serialize. JSON: " + firstJson);
            }
        }

        private static void PopulateAllProperties(object instance, List<string> populated, int depth)
        {
            if (depth > 3) return; // safety against cycles
            Type t = instance.GetType();
            PropertyInfo[] props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < props.Length; i++)
            {
                PropertyInfo p = props[i];
                if (!p.CanWrite) continue;
                if (p.GetIndexParameters().Length > 0) continue;
                object? value = MakeNonDefaultValue(p.PropertyType, p.Name, depth);
                if (value == null) continue;
                try
                {
                    p.SetValue(instance, value);
                    populated.Add(p.Name);
                }
                catch { /* some properties refuse arbitrary values — skip */ }
            }
        }

        private static object? MakeNonDefaultValue(Type t, string fieldName, int depth)
        {
            Type ut = Nullable.GetUnderlyingType(t) ?? t;

            if (ut == typeof(string)) return "x_" + fieldName;
            if (ut == typeof(bool)) return true;
            if (ut == typeof(int)) return 100 + Math.Abs(fieldName.GetHashCode() % 1000);
            if (ut == typeof(long)) return 1000L + Math.Abs(fieldName.GetHashCode() % 10000);
            if (ut == typeof(double)) return 3.14;
            if (ut == typeof(float)) return 2.5f;
            if (ut == typeof(byte)) return (byte)0x42;
            if (ut == typeof(short)) return (short)7;
            if (ut == typeof(ushort)) return (ushort)13;
            if (ut == typeof(uint)) return 42u;
            if (ut == typeof(ulong)) return 99ul;

            if (ut.IsEnum)
            {
                Array values = Enum.GetValues(ut);
                // Pick the first non-zero value so wire-string is emitted.
                for (int i = 0; i < values.Length; i++)
                {
                    object? v = values.GetValue(i);
                    if (v != null && Convert.ToInt64(v) != 0) return v;
                }
                return values.Length > 0 ? values.GetValue(0) : null;
            }

            // Generic list of T — build one-element list with a populated element.
            if (ut.IsGenericType && ut.GetGenericTypeDefinition() == typeof(List<>))
            {
                Type elementT = ut.GetGenericArguments()[0];
                IList list = (IList)Activator.CreateInstance(ut)!;
                object? el = MakeNonDefaultValue(elementT, fieldName + "Element", depth + 1);
                if (el != null) list.Add(el);
                return list;
            }

            // Dictionary<string, string> — simple shape used by LaunchRequest.Env etc.
            if (ut.IsGenericType && ut.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                IDictionary dict = (IDictionary)Activator.CreateInstance(ut)!;
                Type[] args = ut.GetGenericArguments();
                object? k = MakeNonDefaultValue(args[0], fieldName + "Key", depth + 1);
                object? v = MakeNonDefaultValue(args[1], fieldName + "Value", depth + 1);
                if (k != null && v != null) dict[k] = v;
                return dict;
            }

            // object — use a simple string sentinel.
            if (ut == typeof(object)) return "sentinel_" + fieldName;

            // Complex class — recurse only if it has a public parameterless ctor.
            if (ut.IsClass && ut.GetConstructor(Type.EmptyTypes) != null && depth < 3)
            {
                object nested = Activator.CreateInstance(ut)!;
                List<string> sub = new List<string>();
                PopulateAllProperties(nested, sub, depth + 1);
                return nested;
            }

            return null;
        }
    }
}
