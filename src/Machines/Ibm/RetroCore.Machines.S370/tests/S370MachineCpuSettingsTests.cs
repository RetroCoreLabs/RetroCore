//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.S370;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The OFF-by-default CPU settings (extension groups, host TCP/IP instruction, DIAGNOSE 8)
    /// reach the CPU.
    /// </summary>
    [TestFixture]
    public class S370MachineCpuSettingsTests
    {
        [Test]
        public void Every_setting_is_off_by_default()
        {
            using System370Machine m = new System370Machine();
            Assert.That(m.OptionalFacilities, Is.EqualTo(S370Facility.None));
            Assert.That(m.S370.Model.Has(S370Facility.InstructionExtension), Is.False);
            Assert.That(m.S370.Instructionset.Lookup(0x84, 0).OpCodeName, Is.EqualTo("WRD"));
            Assert.That(m.S370.HostTcpIp, Is.Null);
            Assert.That(m.S370.AllowedHostCommands, Is.Empty);
        }

        [Test]
        public void Extension_general_makes_84_BRXH_and_off_again_WRD()
        {
            using System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--extension-general=true" });
            Assert.That(m.S370.Instructionset.Lookup(0x84, 0).OpCodeName, Is.EqualTo("BRXH"));
            Assert.That(m.S370.Model.Has(S370Facility.HexFloatExtension), Is.False);
            m.ConfigureFromArgs(new[] { "--extension-general=false" });
            Assert.That(m.S370.Instructionset.Lookup(0x84, 0).OpCodeName, Is.EqualTo("WRD"));
        }

        [Test]
        public void Extension_groups_and_all_reach_the_CPU()
        {
            using System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--extension-hexfloat=true", "--extension-binaryfloat=true" });
            Assert.That(m.S370.Model.Has(S370Facility.HexFloatExtension), Is.True);
            Assert.That(m.S370.Model.Has(S370Facility.BinaryFloatingPoint), Is.True);
            Assert.That(m.S370.Model.Has(S370Facility.InstructionExtension), Is.False);
            m.ConfigureFromArgs(new[] { "--extension-all=true" });
            Assert.That(m.OptionalFacilities & S370Facility.TurnkeyInstructionExtensions, Is.EqualTo(S370Facility.TurnkeyInstructionExtensions));
        }

        [Test]
        public void Host_tcpip_off_supervisor_problem()
        {
            using System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--host-tcpip=problem" });
            Assert.That(m.S370.Model.Has(S370Facility.HostTcpIpProblemState), Is.True);
            Assert.That(m.S370.Instructionset.Lookup(0x75, 0).OpCodeName, Is.EqualTo("TCPIP"));
            m.ConfigureFromArgs(new[] { "--host-tcpip=supervisor" });
            Assert.That(m.S370.Model.Has(S370Facility.HostTcpIp), Is.True);
            Assert.That(m.S370.Model.Has(S370Facility.HostTcpIpProblemState), Is.False);
            m.ConfigureFromArgs(new[] { "--host-tcpip=off" });
            Assert.That(m.S370.Model.Has(S370Facility.HostTcpIp), Is.False);
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--host-tcpip=yes" }));
        }

        [Test]
        public void Diagnose8_and_its_command_list_reach_the_CPU()
        {
            using System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--diagnose8=true", "--diagnose8-command=echo", "--diagnose8-command=status" });
            Assert.That(m.S370.Model.Has(S370Facility.HostCommandDiagnose), Is.True);
            Assert.That(m.S370.AllowedHostCommands, Is.EqualTo(new[] { "echo", "status" }));
            m.ConfigureFromArgs(new[] { "--diagnose8-command=none" });
            Assert.That(m.S370.AllowedHostCommands, Is.Empty);
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--diagnose8=maybe" }));
        }
    }
}
