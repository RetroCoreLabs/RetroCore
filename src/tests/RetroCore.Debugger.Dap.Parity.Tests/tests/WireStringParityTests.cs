//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
using RetroCore.Debugger.Dap.Protocol.Enums;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Parity.Tests
{
    /// <summary>
    /// Parity tests for libdap wire strings (stop reasons, output categories).
    /// Asserts every libdap-declared wire string appears as an
    /// <c>[EnumMember(Value=...)]</c> on the matching C# enum.
    /// </summary>
    [TestFixture]
    public class WireStringParityTests
    {
        private static string FixtureDir => Path.Combine(
            Path.GetDirectoryName(typeof(WireStringParityTests).Assembly.Location)!,
            "fixtures");

        private static HashSet<string> CollectEnumWireStrings<TEnum>() where TEnum : System.Enum
        {
            HashSet<string> set = new HashSet<string>(System.StringComparer.Ordinal);
            System.Type t = typeof(TEnum);
            FieldInfo[] fields = t.GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                EnumMemberAttribute? attr = (EnumMemberAttribute?)fields[i].GetCustomAttribute(typeof(EnumMemberAttribute), inherit: false);
                if (attr?.Value != null) set.Add(attr.Value);
            }
            return set;
        }

        [Test]
        public void EveryLibdapStopReason_ResolvesToDapStopReason()
        {
            string json = File.ReadAllText(Path.Combine(FixtureDir, "libdap_stop_reasons.json"));
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement list = doc.RootElement.GetProperty("stop_reasons");

            HashSet<string> known = CollectEnumWireStrings<DapStopReason>();

            List<string> missing = new List<string>();
            foreach (JsonElement el in list.EnumerateArray())
            {
                string? s = el.GetString();
                if (s == null) continue;
                if (!known.Contains(s)) missing.Add(s);
            }
            Assert.That(missing, Is.Empty, "DapStopReason missing these libdap stop reasons:\n" + string.Join("\n", missing));
        }

        [Test]
        public void EveryLibdapOutputCategory_ResolvesToDapOutputCategory()
        {
            string json = File.ReadAllText(Path.Combine(FixtureDir, "libdap_output_categories.json"));
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement list = doc.RootElement.GetProperty("output_categories");

            HashSet<string> known = CollectEnumWireStrings<DapOutputCategory>();

            List<string> missing = new List<string>();
            foreach (JsonElement el in list.EnumerateArray())
            {
                string? s = el.GetString();
                if (s == null) continue;
                if (!known.Contains(s)) missing.Add(s);
            }
            Assert.That(missing, Is.Empty, "DapOutputCategory missing these libdap categories:\n" + string.Join("\n", missing));
        }
    }
}
