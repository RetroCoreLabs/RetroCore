//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using RetroCore.Debugger.Dap.Protocol.Types;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Parity.Tests
{
    /// <summary>
    /// Asserts that every libdap capability flag maps to a property on the C#
    /// <see cref="Capabilities"/> DTO. This is the authoritative gate that
    /// prevents drift between libdap and the C# port.
    /// </summary>
    [TestFixture]
    public class CapabilitiesParityTests
    {
        private static string FixtureDir => Path.Combine(
            Path.GetDirectoryName(typeof(CapabilitiesParityTests).Assembly.Location)!,
            "fixtures");

        [Test]
        public void EveryLibdapCapability_MapsToCSharpProperty()
        {
            string json = File.ReadAllText(Path.Combine(FixtureDir, "libdap_capabilities.json"));
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement caps = doc.RootElement.GetProperty("capabilities");

            Type t = typeof(Capabilities);
            PropertyInfo[] props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            HashSet<string> known = new HashSet<string>(props.Length);
            for (int i = 0; i < props.Length; i++) known.Add(props[i].Name);

            List<string> missing = new List<string>();
            foreach (JsonProperty cap in caps.EnumerateObject())
            {
                string? expected = cap.Value.GetString();
                if (expected == null) continue;
                if (!known.Contains(expected))
                {
                    missing.Add(cap.Name + " → " + expected);
                }
            }

            Assert.That(missing, Is.Empty,
                "The following libdap capability flags have no matching property on Capabilities:\n" +
                string.Join("\n", missing));
        }
    }
}
