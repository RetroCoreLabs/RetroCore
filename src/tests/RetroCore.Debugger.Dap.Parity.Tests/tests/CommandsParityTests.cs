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
using RetroCore.Debugger.Dap.Protocol.Constants;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Parity.Tests
{
    /// <summary>
    /// Every libdap command name must appear as a constant value on
    /// <see cref="DapCommands"/>. Prevents regressions where a new libdap
    /// command lands and the C# port forgets to declare it.
    /// </summary>
    [TestFixture]
    public class CommandsParityTests
    {
        private static string FixtureDir => Path.Combine(
            Path.GetDirectoryName(typeof(CommandsParityTests).Assembly.Location)!,
            "fixtures");

        private static HashSet<string> CollectConstantValues(System.Type t)
        {
            HashSet<string> names = new HashSet<string>(System.StringComparer.Ordinal);
            FieldInfo[] fields = t.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            for (int i = 0; i < fields.Length; i++)
            {
                if (!fields[i].IsLiteral || fields[i].FieldType != typeof(string)) continue;
                object? v = fields[i].GetRawConstantValue();
                if (v is string s) names.Add(s);
            }
            return names;
        }

        [Test]
        public void EveryLibdapCommand_ExistsOnDapCommands()
        {
            string json = File.ReadAllText(Path.Combine(FixtureDir, "libdap_commands.json"));
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement commands = doc.RootElement.GetProperty("commands");

            HashSet<string> known = CollectConstantValues(typeof(DapCommands));

            List<string> missing = new List<string>();
            foreach (JsonElement cmd in commands.EnumerateArray())
            {
                string? s = cmd.GetString();
                if (s == null) continue;
                if (!known.Contains(s)) missing.Add(s);
            }
            Assert.That(missing, Is.Empty, "DapCommands missing these libdap commands:\n" + string.Join("\n", missing));
        }

        [Test]
        public void EveryLibdapEvent_ExistsOnDapEventNames()
        {
            string json = File.ReadAllText(Path.Combine(FixtureDir, "libdap_events.json"));
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement events = doc.RootElement.GetProperty("events");

            HashSet<string> known = CollectConstantValues(typeof(DapEventNames));

            List<string> missing = new List<string>();
            foreach (JsonElement evt in events.EnumerateArray())
            {
                string? s = evt.GetString();
                if (s == null) continue;
                if (!known.Contains(s)) missing.Add(s);
            }
            Assert.That(missing, Is.Empty, "DapEventNames missing these libdap events:\n" + string.Join("\n", missing));
        }
    }
}
