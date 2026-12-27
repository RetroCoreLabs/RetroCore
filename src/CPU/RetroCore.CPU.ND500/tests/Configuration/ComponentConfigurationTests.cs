//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.NDBus.Configuration;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Configuration
{
    /// <summary>
    /// The component-configuration surface that replaces the engine's environment variables.
    /// </summary>
    /// <remarks>
    /// <para>
    /// WHAT THESE TESTS ARE ACTUALLY GUARDING. Measured 2026-08-26: 111 distinct environment
    /// variables across 157 read sites, 19 of them inside the engine, while the two projects that
    /// own the command system and the .ini host read none. Several of those engine reads were
    /// <c>static readonly</c> - resolved once at type initialisation and frozen for the process, so
    /// the knob silently did nothing depending on which test touched the type first. The run still
    /// completed and still printed a report, which is what made it dangerous: a setting that never
    /// applied is indistinguishable from a setting that applied and had no effect.
    /// </para>
    /// <para>
    /// So the load-bearing assertions here are the SET-THEN-READ-BACK ones. A test that only
    /// checked <c>SetConfigValue</c> returned true would have passed against the old frozen fields
    /// too. Reading the value back through the same contract is what proves the write landed.
    /// </para>
    /// <para>
    /// Full catalog, root cause and migration plan:
    /// <c>E:\Dev\Ronny\ND5000UC\docs\RETROCORE-ENV-VAR-CATALOG-AND-CONFIG-DESIGN-2026-08-26.md</c>
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class ComponentConfigurationTests
    {
        private static CpuND500 NewCpu()
        {
            var mem = new GenericMachineMemory(16 * 1024 * 1024);
            var systemBus = new SystemBusAdapter(mem);
            return new CpuND500(new RetroCore.CPU.ND500.Registers(), systemBus);
        }

        // ─────────────────────────────────────────────────────────────────────────
        // The lifted contract
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// ISCSIConfigurable must still satisfy IDeviceConfigurable after the lift, or the existing
        /// SCSI consumers - the "scsi config" command and the Avalonia device manager - would have
        /// been broken by the refactor rather than extended by it.
        /// </summary>
        [Test]
        public void ScsiConfigurable_IsADeviceConfigurable_SoExistingConsumersStillWork()
        {
            Assert.That(typeof(IDeviceConfigurable).IsAssignableFrom(typeof(Emulated.HW.Common.SCSI.ISCSIConfigurable)),
                Is.True,
                "ISCSIConfigurable must extend IDeviceConfigurable - the lift is supposed to unify "
                + "the two contracts, not fork them");
        }

        /// <summary>
        /// The ND-500 CPU and the octobus station both speak the shared contract.
        /// </summary>
        [Test]
        public void CpuAndStation_BothImplementTheSharedContract()
        {
            Assert.That(NewCpu(), Is.InstanceOf<IDeviceConfigurable>());
            Assert.That(new OctobusND5000Station(), Is.InstanceOf<IDeviceConfigurable>());
        }

        // ─────────────────────────────────────────────────────────────────────────
        // CpuND500
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Both CPU settings default ON, matching the nd500x C emulator, and the keys are
        /// discoverable so "Config" with no arguments can list them.
        /// </summary>
        [Test]
        public void Cpu_KeysAreDiscoverable_AndDefaultOn()
        {
            CpuND500 cpu = NewCpu();
            IDeviceConfigurable cfg = cpu;

            string[] keys = cfg.GetConfigKeys();
            Assert.That(keys, Contains.Item("demand_segments"));
            Assert.That(keys, Contains.Item("trap_dispatch"));

            Assert.That(cfg.GetConfigValue("demand_segments"), Is.EqualTo("on"));
            Assert.That(cfg.GetConfigValue("trap_dispatch"), Is.EqualTo("on"));
        }

        /// <summary>
        /// THE ONE THAT MATTERS. Set, then read back through the same contract. Against the old
        /// static readonly field the write would have been accepted and discarded.
        /// </summary>
        [Test]
        public void Cpu_SetThenReadBack_TheWriteActuallyLands()
        {
            CpuND500 cpu = NewCpu();
            IDeviceConfigurable cfg = cpu;

            Assert.That(cfg.SetConfigValue("demand_segments", "off"), Is.True);
            Assert.That(cfg.GetConfigValue("demand_segments"), Is.EqualTo("off"),
                "the value was accepted but not stored - this is exactly the static-readonly defect");
            Assert.That(cpu.DemandSegments, Is.False, "the property the engine reads must agree");

            Assert.That(cfg.SetConfigValue("trap_dispatch", "off"), Is.True);
            Assert.That(cpu.TrapDispatch, Is.False);

            // And back again - a one-way setting would pass the assertions above.
            Assert.That(cfg.SetConfigValue("demand_segments", "on"), Is.True);
            Assert.That(cpu.DemandSegments, Is.True);
        }

        /// <summary>
        /// Two CPUs in one process must be able to disagree. The old static fields made this
        /// impossible, which was a correctness bug and not only an inconvenience.
        /// </summary>
        [Test]
        public void Cpu_TwoInstancesAreIndependent_NotSharedStatics()
        {
            CpuND500 a = NewCpu();
            CpuND500 b = NewCpu();

            Assert.That(a.SetConfigValue("trap_dispatch", "off"), Is.True);

            Assert.That(a.TrapDispatch, Is.False);
            Assert.That(b.TrapDispatch, Is.True,
                "configuring one CPU must not reach across into another - that was the "
                + "static-readonly behaviour this migration removes");
        }

        /// <summary>
        /// An unknown key and an unparseable value are both refused, not swallowed.
        /// </summary>
        [Test]
        public void Cpu_RejectsUnknownKeyAndBadValue()
        {
            IDeviceConfigurable cfg = NewCpu();

            Assert.That(cfg.SetConfigValue("no_such_setting", "on"), Is.False);
            Assert.That(cfg.GetConfigValue("no_such_setting"), Is.Empty);

            Assert.That(cfg.SetConfigValue("trap_dispatch", "banana"), Is.False,
                "an unparseable value must be reported, never silently treated as 'off'");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // OctobusND5000Station
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Both sniff settings default OFF. They make the X5ACT self-discovery sniff stricter, and
        /// a stricter sniff that never latches looks like an idle machine rather than an error - so
        /// the default must stay off.
        /// </summary>
        [Test]
        public void Station_SniffSettings_DefaultOff_AndRoundTrip()
        {
            IDeviceConfigurable cfg = new OctobusND5000Station();

            string[] keys = cfg.GetConfigKeys();
            Assert.That(keys, Contains.Item("octobus_sniff_require_init"));
            Assert.That(keys, Contains.Item("octobus_sniff_repeat"));

            Assert.That(cfg.GetConfigValue("octobus_sniff_require_init"), Is.EqualTo("off"));
            Assert.That(cfg.GetConfigValue("octobus_sniff_repeat"), Is.EqualTo("0"));

            Assert.That(cfg.SetConfigValue("octobus_sniff_require_init", "on"), Is.True);
            Assert.That(cfg.GetConfigValue("octobus_sniff_require_init"), Is.EqualTo("on"));

            Assert.That(cfg.SetConfigValue("octobus_sniff_repeat", "4"), Is.True);
            Assert.That(cfg.GetConfigValue("octobus_sniff_repeat"), Is.EqualTo("4"));
        }

        /// <summary>
        /// A negative repeat threshold is refused rather than clamped to zero. Clamping would turn
        /// a typo into "latch on the first toggle", the exact opposite of what someone asking for a
        /// threshold wants, and it would do so silently.
        /// </summary>
        [Test]
        public void Station_NegativeRepeatThreshold_IsRefusedNotClamped()
        {
            IDeviceConfigurable cfg = new OctobusND5000Station();

            Assert.That(cfg.SetConfigValue("octobus_sniff_repeat", "-1"), Is.False);
            Assert.That(cfg.GetConfigValue("octobus_sniff_repeat"), Is.EqualTo("0"),
                "a refused value must leave the setting untouched");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // Flag spellings
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The spellings a person actually types in an .ini or at a command line. An .ini that says
        /// "on" and a shell habit of "1" must both work, or the config surface is a trap.
        /// </summary>
        [TestCase("on", true)]
        [TestCase("ON", true)]
        [TestCase("true", true)]
        [TestCase("yes", true)]
        [TestCase("1", true)]
        [TestCase("off", false)]
        [TestCase("false", false)]
        [TestCase("no", false)]
        [TestCase("0", false)]
        public void FlagSpellings_AreAccepted(string text, bool expected)
        {
            Assert.That(LegacyEnvFallback.TryParseFlag(text, out bool parsed), Is.True,
                $"\"{text}\" is a spelling a person will type and must parse");
            Assert.That(parsed, Is.EqualTo(expected));
        }

        /// <summary>
        /// Anything else is a parse failure, so the caller can report it.
        /// </summary>
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("maybe")]
        [TestCase("2")]
        public void NonFlagSpellings_AreRefused(string text)
        {
            Assert.That(LegacyEnvFallback.TryParseFlag(text, out _), Is.False);
        }

        // ─────────────────────────────────────────────────────────────────────────
        // The deprecated environment fallback
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// An unset variable reads as null, which is NOT the same answer as "off".
        /// </summary>
        /// <remarks>
        /// The tri-state is load-bearing. A caller has to tell "nothing configured, use my default"
        /// from "explicitly turned off"; collapsing the two would silently force every default to
        /// false the moment the fallback was consulted.
        /// </remarks>
        [Test]
        [NonParallelizable]
        public void EnvFallback_UnsetReadsAsNull_NotFalse()
        {
            const string Name = "RETROCORE_CONFIG_TEST_UNSET_FLAG";
            Environment.SetEnvironmentVariable(Name, null);

            Assert.That(LegacyEnvFallback.GetFlag(Name, "test_key"), Is.Null,
                "unset must be distinguishable from a configured off");
            Assert.That(LegacyEnvFallback.Get(Name, "test_key"), Is.Null);
        }

        /// <summary>
        /// A set variable reads back, and only the value "1" means on.
        /// </summary>
        [Test]
        [NonParallelizable]
        public void EnvFallback_SetValueIsReadBack_AndOnlyOneMeansOn()
        {
            const string Name = "RETROCORE_CONFIG_TEST_SET_FLAG";
            try
            {
                Environment.SetEnvironmentVariable(Name, "1");
                Assert.That(LegacyEnvFallback.GetFlag(Name, "test_key"), Is.True);
                Assert.That(LegacyEnvFallback.Get(Name, "test_key"), Is.EqualTo("1"));

                // The engine's historical convention: anything that is not "1" is off, NOT null.
                // It is still "configured", just configured off.
                Environment.SetEnvironmentVariable(Name, "0");
                Assert.That(LegacyEnvFallback.GetFlag(Name, "test_key"), Is.False);

                // Whitespace-only is treated as unset, so a blank export does not force a value.
                Environment.SetEnvironmentVariable(Name, "   ");
                Assert.That(LegacyEnvFallback.GetFlag(Name, "test_key"), Is.Null);
            }
            finally
            {
                Environment.SetEnvironmentVariable(Name, null);
            }
        }

        /// <summary>
        /// A configured value beats the environment variable it replaces.
        /// </summary>
        /// <remarks>
        /// THE PRECEDENCE REGRESSION. If this ever inverts, a forgotten variable left in someone's
        /// shell silently overrides the .ini line they just edited - which is the whole failure the
        /// migration exists to remove, reintroduced. The CPU seeds its flag from the environment at
        /// construction, so this exercises the real seeding path rather than a stub.
        /// </remarks>
        [Test]
        [NonParallelizable]
        public void ConfiguredValue_BeatsTheDeprecatedEnvironmentVariable()
        {
            const string Name = "ND500X_NO_DEMAND_SEGMENTS";
            string before = Environment.GetEnvironmentVariable(Name);
            try
            {
                // The variable keeps its original NEGATIVE polarity: "1" means no demand segments.
                Environment.SetEnvironmentVariable(Name, "1");

                CpuND500 cpu = NewCpu();
                Assert.That(cpu.DemandSegments, Is.False,
                    "the deprecated variable must still be honoured when nothing is configured");

                Assert.That(cpu.SetConfigValue("demand_segments", "on"), Is.True);
                Assert.That(cpu.DemandSegments, Is.True,
                    "a configured value must win over the environment, never the other way round");
            }
            finally
            {
                Environment.SetEnvironmentVariable(Name, before);
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // Refused values must not damage state
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// A refused value leaves the previous setting exactly as it was.
        /// </summary>
        /// <remarks>
        /// A setter that refuses a value AND clears the field would be worse than one that accepted
        /// the nonsense: the caller sees an error, assumes nothing happened, and carries on with a
        /// silently changed machine.
        /// </remarks>
        [Test]
        public void RefusedValue_LeavesThePreviousSettingIntact()
        {
            CpuND500 cpu = NewCpu();

            Assert.That(cpu.SetConfigValue("trap_dispatch", "off"), Is.True);
            Assert.That(cpu.TrapDispatch, Is.False);

            Assert.That(cpu.SetConfigValue("trap_dispatch", "banana"), Is.False);
            Assert.That(cpu.TrapDispatch, Is.False,
                "a refused value must not flip the setting back to its default either");
        }

        /// <summary>
        /// Every advertised key round-trips its own reported value.
        /// </summary>
        /// <remarks>
        /// The self-consistency check: read each key, write back exactly what was read, and the
        /// value must not move. This catches a getter and setter that disagree about spelling - for
        /// example a getter returning "True" that its own setter cannot parse - which no
        /// hand-written per-key test would notice, because each half looks right alone.
        /// </remarks>
        [Test]
        public void EveryAdvertisedKey_RoundTripsItsOwnReportedValue()
        {
            IDeviceConfigurable[] components =
            {
                NewCpu(),
                new OctobusND5000Station()
            };

            for (int i = 0; i < components.Length; i++)
            {
                IDeviceConfigurable cfg = components[i];
                string[] keys = cfg.GetConfigKeys();

                Assert.That(keys.Length, Is.GreaterThan(0),
                    $"component {i} advertises no keys - it should not implement the contract");

                for (int k = 0; k < keys.Length; k++)
                {
                    string key = keys[k];
                    string original = cfg.GetConfigValue(key);

                    Assert.That(original, Is.Not.Empty,
                        $"advertised key \"{key}\" reports an empty value - a listed key must be readable");

                    Assert.That(cfg.SetConfigValue(key, original), Is.True,
                        $"key \"{key}\" reports \"{original}\" but its own setter refuses it");

                    Assert.That(cfg.GetConfigValue(key), Is.EqualTo(original),
                        $"writing back its own value moved key \"{key}\"");
                }
            }
        }

        /// <summary>
        /// Keys are matched case-insensitively, because an .ini is written by a person.
        /// </summary>
        [Test]
        public void KeyLookup_IsCaseInsensitive()
        {
            CpuND500 cpu = NewCpu();

            Assert.That(cpu.SetConfigValue("TRAP_DISPATCH", "off"), Is.True);
            Assert.That(cpu.TrapDispatch, Is.False);
            Assert.That(cpu.GetConfigValue("Trap_Dispatch"), Is.EqualTo("off"));
        }

        /// <summary>
        /// The advertised key list is a copy, so a caller cannot mutate the component's contract.
        /// </summary>
        [Test]
        public void GetConfigKeys_ReturnsACopy_NotTheBackingArray()
        {
            CpuND500 cpu = NewCpu();

            string[] first = cpu.GetConfigKeys();
            first[0] = "vandalised";

            string[] second = cpu.GetConfigKeys();
            Assert.That(second, Does.Not.Contain("vandalised"),
                "handing out the backing array lets one caller corrupt every later reader");
        }
    }
}
