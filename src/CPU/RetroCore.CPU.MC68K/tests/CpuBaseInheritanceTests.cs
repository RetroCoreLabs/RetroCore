//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Validates that <see cref="MC68KCpu"/> sits on top of the canonical
    /// <see cref="CpuBase"/> / <see cref="RegistersBase"/> hierarchy: base fields are
    /// populated, the strongly-typed <see cref="MC68KRegisters"/> surface is wired
    /// through <see cref="CpuBase.CpuRegisters"/>, address masking matches the CPU
    /// level, and <c>Reset()</c> returns the base counters / stop state to a clean
    /// baseline. These mirror the equivalent assertions for the 8080 port (PACKAGE-
    /// STANDARD §9 point 5) so every CPU package proves the same contract.
    /// </summary>
    [TestFixture]
    public class CpuBaseInheritanceTests
    {
        [Test]
        public void MC68KCpu_Is_CpuBase()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());
            Assert.That(cpu, Is.InstanceOf<CpuBase>());
        }

        [Test]
        public void MC68KCpu_Bus_MatchesConstructorArgument()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = new MC68KCpu(bus);
            Assert.That(cpu.Bus, Is.SameAs(bus));
        }

        [Test]
        public void MC68KCpu_Endian_IsBigEndian()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());
            Assert.That(cpu.Endian, Is.EqualTo(Endian.BigEndian));
        }

        [Test]
        public void MC68KCpu_CpuRegisters_IsMC68KRegisters_AndSameAsTypedAccessor()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());
            Assert.That(cpu.CpuRegisters, Is.InstanceOf<MC68KRegisters>());
            Assert.That(cpu.CpuRegisters, Is.SameAs(cpu.Registers));
        }

        [Test]
        public void MC68KCpu_Registers_ForwardsToStateStruct()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());
            cpu.State.D3 = 0xDEADBEEF;
            Assert.That(cpu.Registers.D3, Is.EqualTo(0xDEADBEEFu));

            cpu.Registers.A5 = 0x12345678;
            Assert.That(cpu.State.A5, Is.EqualTo(0x12345678u));
        }

        [Test]
        public void AddressMask_M68000_Is24Bit()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus(), CpuLevel.M68000);
            Assert.That(cpu.AddressMask, Is.EqualTo(0x00FFFFFFu));
            Assert.That(cpu.State.AddressMask, Is.EqualTo(0x00FFFFFFu));
        }

        [Test]
        public void AddressMask_M68010_Is24Bit()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus(), CpuLevel.M68010);
            Assert.That(cpu.AddressMask, Is.EqualTo(0x00FFFFFFu));
        }

        [Test]
        public void AddressMask_M68020Plus_Is32Bit()
        {
            MC68KCpu cpu20 = new MC68KCpu(new MockSystemBus(), CpuLevel.M68020);
            MC68KCpu cpu30 = new MC68KCpu(new MockSystemBus(), CpuLevel.M68030);
            MC68KCpu cpu40 = new MC68KCpu(new MockSystemBus(), CpuLevel.M68040);
            MC68KCpu cpu60 = new MC68KCpu(new MockSystemBus(), CpuLevel.M68060);
            Assert.That(cpu20.AddressMask, Is.EqualTo(0xFFFFFFFFu));
            Assert.That(cpu30.AddressMask, Is.EqualTo(0xFFFFFFFFu));
            Assert.That(cpu40.AddressMask, Is.EqualTo(0xFFFFFFFFu));
            Assert.That(cpu60.AddressMask, Is.EqualTo(0xFFFFFFFFu));
        }

        [Test]
        public void Reset_ClearsBaseCounters_AndBlockingState()
        {
            MockSystemBus bus = new MockSystemBus();
            // Reset vector: SSP at 0, PC at 4
            bus.WriteLong(0x000000, 0x00010000);
            bus.WriteLong(0x000004, 0x00001000);

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.EnterStopMode(StopMode.STOP, "test");
            cpu.EnterBlockingState(BlockingState.None, "blocked");

            cpu.Reset();

            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.LastStopReason, Is.EqualTo(""));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0L));
            Assert.That(cpu.TotalCycles, Is.EqualTo(0L));
            Assert.That(cpu.State.SupervisorFlag, Is.EqualTo(1), "Reset must enter supervisor mode");
            Assert.That(cpu.State.InterruptMask, Is.EqualTo(7), "Reset must mask all interrupts");
            Assert.That(cpu.State.PC, Is.EqualTo(0x00001000u));
            Assert.That(cpu.State.SSP, Is.EqualTo(0x00010000u));
        }

        [Test]
        public void GetRegisterInfo_FindsArchitecturalRegisters()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());
            cpu.State.D0 = 0x11;
            cpu.State.A0 = 0x22;
            cpu.State.PC = 0x1000;

            RegisterInfo info = cpu.Registers.GetRegisterInfo();
            Assert.That(info, Is.Not.Null);
            // Flag string comes from the 68K-specific override (XNZVC layout).
            Assert.That(info.Flags, Is.Not.Null.And.Not.Empty);
            Assert.That(info.Flags.Length, Is.EqualTo(5), "XNZVC flag string is exactly 5 characters");
        }

        [Test]
        public void GetRegisterLayout_GroupsOrderedAsDeclared()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());
            RegisterLayout layout = cpu.Registers.GetRegisterLayout();

            // Build the observed group-name sequence and assert the leading groups
            // are in the canonical Data → Address → Stack → Control → Status …
            // order documented at the top of MC68KRegisters.
            List<string> groupNames = new List<string>(layout.Groups.Count);
            for (int i = 0; i < layout.Groups.Count; i++)
            {
                groupNames.Add(layout.Groups[i].GroupName);
            }

            Assert.That(groupNames, Has.Count.GreaterThanOrEqualTo(5));
            Assert.That(groupNames[0], Is.EqualTo("Data"));
            Assert.That(groupNames[1], Is.EqualTo("Address"));
            Assert.That(groupNames[2], Is.EqualTo("Stack"));
            Assert.That(groupNames[3], Is.EqualTo("Control"));
            Assert.That(groupNames[4], Is.EqualTo("Status"));
        }

        [Test]
        public void GetRegisterLayout_DisplayOrderMonotonicWithinGroups()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());
            RegisterLayout layout = cpu.Registers.GetRegisterLayout();

            // Each group's DisplayOrder values must be monotonically non-decreasing —
            // that is the whole reason GetRegisterLayout exists, so a regression
            // here would silently scramble the debugger UI.
            for (int g = 0; g < layout.Groups.Count; g++)
            {
                RegisterGroup grp = layout.Groups[g];
                int last = -1;
                for (int r = 0; r < grp.Registers.Count; r++)
                {
                    int displayOrder = grp.Registers[r].Metadata!.DisplayOrder;
                    Assert.That(displayOrder, Is.GreaterThanOrEqualTo(last),
                        $"Group {grp.GroupName}: DisplayOrder for {grp.Registers[r].Name} is {displayOrder}, " +
                        $"but the previous entry had {last}");
                    last = displayOrder;
                }
            }
        }

        [Test]
        public void GetRegisterLayout_DataGroupContainsD0ThroughD7()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());
            RegisterLayout layout = cpu.Registers.GetRegisterLayout();

            RegisterGroup? dataGroup = null;
            for (int i = 0; i < layout.Groups.Count; i++)
            {
                if (layout.Groups[i].GroupName == "Data")
                {
                    dataGroup = layout.Groups[i];
                    break;
                }
            }

            Assert.That(dataGroup, Is.Not.Null, "Data group must exist");
            RegisterGroup data = dataGroup!;
            Assert.That(data.Registers, Has.Count.EqualTo(8), "Data group must contain D0..D7");
            for (int i = 0; i < 8; i++)
            {
                Assert.That(data.Registers[i].Name, Is.EqualTo("D" + i));
            }
        }

        [Test]
        public void GetRegisterLayout_AddressGroupContainsA0ThroughA6()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());
            RegisterLayout layout = cpu.Registers.GetRegisterLayout();

            RegisterGroup? addrGroup = null;
            for (int i = 0; i < layout.Groups.Count; i++)
            {
                if (layout.Groups[i].GroupName == "Address")
                {
                    addrGroup = layout.Groups[i];
                    break;
                }
            }

            Assert.That(addrGroup, Is.Not.Null);
            Assert.That(addrGroup!.Registers, Has.Count.EqualTo(7), "Address group is A0..A6 (A7 is mapped via USP/SSP/MSP)");
        }

        [Test]
        public void SR_SynthesisedFromMusashiFlagFields_RoundTrip()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());

            // Set individual flag fields the Musashi way.
            cpu.State.XFlag = 0x100;   // X set
            cpu.State.NFlag = 0x80;    // N set
            cpu.State.NotZFlag = 0;    // Z set (inverted)
            cpu.State.VFlag = 0x80;    // V set
            cpu.State.CFlag = 0x100;   // C set
            cpu.State.SupervisorFlag = 1;
            cpu.State.InterruptMask = 7;

            ushort sr = SRHelpers.GetSR(ref cpu.State);
            // S=1, I2:I0=7 → 0x2700; CCR low byte X N Z V C = 0x1F.
            Assert.That(sr & 0x001F, Is.EqualTo(0x1F), "All CCR bits must be set");
            Assert.That((sr >> 13) & 1, Is.EqualTo(1), "Supervisor bit must be set");
            Assert.That((sr >> 8) & 7, Is.EqualTo(7), "Interrupt mask must round-trip");

            // FLAGS property must agree with SRHelpers.
            Assert.That(cpu.Registers.FLAGS, Is.EqualTo((uint)sr));
        }

        [Test]
        public void Flags_RoundTripViaString()
        {
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus());
            cpu.Registers.X = true;
            cpu.Registers.N = false;
            cpu.Registers.Z = true;
            cpu.Registers.V = false;
            cpu.Registers.C = true;

            string rendered = cpu.Registers.GetFlagsAsString();
            Assert.That(rendered, Is.EqualTo("XnZvC"));

            // Apply a different pattern.
            cpu.Registers.SetFlagsFromString("xNzVc");
            Assert.That(cpu.Registers.X, Is.False);
            Assert.That(cpu.Registers.N, Is.True);
            Assert.That(cpu.Registers.Z, Is.False);
            Assert.That(cpu.Registers.V, Is.True);
            Assert.That(cpu.Registers.C, Is.False);
        }
    }
}
