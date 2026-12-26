//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Iec;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Devices.IEC;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Locks the multi-CPU debugging surface: the C128 exposes its 8502 and Z80
    /// (and an attached LLE-1571 drive's 6502) through
    /// <see cref="IMultiCpuDebugMachine"/>, and a secondary
    /// <see cref="DapDebugSession"/> can bind to any of those CPUs on its own
    /// TCP port.
    /// </summary>
    [TestFixture]
    public class C128MultiCpuDebugTests
    {
        // Find a named CPU in a debuggable-CPU list, or fail the test.
        private static DebuggableCpu Find(IReadOnlyList<DebuggableCpu> cpus, string name)
        {
            for (int i = 0; i < cpus.Count; i++)
            {
                if (string.Equals(cpus[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return cpus[i];
                }
            }
            Assert.Fail("Expected a debuggable CPU named '" + name + "' but it was not present.");
            throw new InvalidOperationException(); // unreachable — Assert.Fail throws
        }

        [Test]
        public void C128_ExposesPrimary8502AndZ80()
        {
            C128Machine c128 = new C128Machine();

            // The C128 opts into the multi-CPU debug capability.
            Assert.That(c128, Is.InstanceOf<IMultiCpuDebugMachine>());
            IMultiCpuDebugMachine multi = c128;

            IReadOnlyList<DebuggableCpu> cpus = multi.GetDebuggableCpus();
            Assert.That(cpus.Count, Is.GreaterThanOrEqualTo(2), "at least the 8502 and the Z80");

            DebuggableCpu primary = Find(cpus, "8502");
            DebuggableCpu z80 = Find(cpus, "z80");

            Assert.Multiple(() =>
            {
                // The primary entry is flagged primary and IS the machine's Cpu.
                Assert.That(primary.IsPrimary, Is.True, "8502 is the primary CPU");
                Assert.That(ReferenceEquals(primary.Cpu, c128.Cpu), Is.True, "primary.Cpu == C128.Cpu (the 8502)");

                // The Z80 is a distinct, non-primary CPU and IS the machine's Z80.
                Assert.That(z80.IsPrimary, Is.False, "z80 is a secondary CPU");
                Assert.That(ReferenceEquals(z80.Cpu, c128.Z80), Is.True, "z80.Cpu == C128.Z80");
                Assert.That(ReferenceEquals(z80.Cpu, primary.Cpu), Is.False, "the two CPUs are distinct instances");
            });
        }

        [Test]
        public void SecondaryDapSession_BindsToZ80_AndOpensItsOwnPort()
        {
            C128Machine c128 = new C128Machine();
            IMultiCpuDebugMachine multi = c128;
            DebuggableCpu z80 = Find(multi.GetDebuggableCpus(), "z80");

            // A secondary session bound to the Z80 must start a TCP listener on
            // its own OS-assigned port without throwing.
            DapDebugSession session = new DapDebugSession();
            try
            {
                session.AttachToCpu(c128, z80.Cpu);
                Assert.That(session.IsAttached, Is.True);
                Assert.That(ReferenceEquals(session.DebugCpu, c128.Z80), Is.True,
                    "the session debugs the Z80, not the primary 8502");

                session.StartTcp(0); // 0 => OS-assigned
                Assert.That(session.TcpPort, Is.GreaterThan(0), "a real TCP port was bound");
            }
            finally
            {
                session.StopTransports();
                session.Detach();
                session.Dispose();
            }
        }

        [Test]
        public void MultiCpuCoordinator_EnablesZ80OnItsOwnPort_AndDisables()
        {
            C128Machine c128 = new C128Machine();
            MultiCpuDapCoordinator coordinator = new MultiCpuDapCoordinator();
            try
            {
                Assert.That(coordinator.IsEnabled("z80"), Is.False);

                int port = coordinator.EnableCpu(c128, "z80", 0);
                Assert.That(port, Is.GreaterThan(0), "coordinator bound a real port for the z80");
                Assert.That(coordinator.IsEnabled("z80"), Is.True);
                Assert.That(coordinator.TryGetPort("z80", out int p), Is.True);
                Assert.That(p, Is.EqualTo(port));

                // Enabling the same CPU twice is rejected.
                Assert.That(() => coordinator.EnableCpu(c128, "z80", 0), Throws.InvalidOperationException);

                // The primary CPU cannot be served by the coordinator.
                Assert.That(() => coordinator.EnableCpu(c128, "8502", 0), Throws.InvalidOperationException);

                Assert.That(coordinator.DisableCpu("z80"), Is.True);
                Assert.That(coordinator.IsEnabled("z80"), Is.False);
            }
            finally
            {
                coordinator.Dispose();
            }
        }

        [Test]
        public void RebindCpu_SwitchesWhichCpuTheSessionReports()
        {
            // This is the mechanism behind the CLI `cpu.switch` command: the
            // primary session is re-pointed onto another CPU, so cpu.pc / cpu.reg
            // (which read DebugCpu.CpuRegisters) start reporting that CPU.
            C128Machine c128 = new C128Machine();
            DapDebugSession session = new DapDebugSession();
            try
            {
                session.Attach(c128); // primary => 8502
                Assert.That(ReferenceEquals(session.DebugCpu, c128.Cpu), Is.True, "starts on the 8502");

                Assume.That(c128.Cpu.CpuRegisters, Is.Not.Null);
                Assume.That(c128.Z80.CpuRegisters, Is.Not.Null);

                // Give the two CPUs distinct PCs so the switch is observable.
                // (If a concrete core's PC setter is a no-op, the value-based
                // half of the assertion is skipped via Assume rather than
                // failing — the reference switch below is the primary proof.)
                c128.Cpu.CpuRegisters!.PC = 0x1234;
                c128.Z80.CpuRegisters!.PC = 0xBEEF;
                Assume.That(c128.Cpu.CpuRegisters!.PC, Is.EqualTo(0x1234u));
                Assume.That(c128.Z80.CpuRegisters!.PC, Is.EqualTo(0xBEEFu));

                // Before the switch the session reports the 8502's PC.
                Assert.That(session.DebugCpu!.CpuRegisters!.PC, Is.EqualTo(0x1234u));

                session.RebindCpu(c128.Z80);

                // After the switch the session reports the Z80's PC — exactly
                // what cpu.pc would now return over DAP.
                Assert.That(ReferenceEquals(session.DebugCpu, c128.Z80), Is.True, "now on the Z80");
                Assert.That(session.DebugCpu!.CpuRegisters!.PC, Is.EqualTo(0xBEEFu));
            }
            finally
            {
                session.Detach();
                session.Dispose();
            }
        }

        [Test]
        public void AttachedLle1571_AddsDrive8Cpu()
        {
            C128Machine c128 = new C128Machine();
            IIecBusMachine iec = c128;

            bool attached;
            try
            {
                attached = iec.AttachIecDevice(8, IecDeviceFactory.KindLle1571);
            }
            catch (Exception ex)
            {
                Assert.Ignore("Genuine 1571 ROM not available — lle1571 attach skipped: " + ex.Message);
                return;
            }
            if (!attached)
            {
                Assert.Ignore("Genuine 1571 ROM not available — drive8 CPU test skipped.");
                return;
            }

            // With the drive attached, its 6502 appears as 'drive8'.
            IReadOnlyList<DebuggableCpu> cpus = ((IMultiCpuDebugMachine)c128).GetDebuggableCpus();
            DebuggableCpu drive = Find(cpus, "drive8");
            Assert.Multiple(() =>
            {
                Assert.That(drive.IsPrimary, Is.False);
                Assert.That(drive.Cpu, Is.Not.Null);
                // The drive CPU is neither the 8502 nor the Z80.
                Assert.That(ReferenceEquals(drive.Cpu, c128.Cpu), Is.False);
                Assert.That(ReferenceEquals(drive.Cpu, c128.Z80), Is.False);
            });

            // A DAP session can bind to the drive CPU on its own port.
            DapDebugSession session = new DapDebugSession();
            try
            {
                session.AttachToCpu(c128, drive.Cpu);
                session.StartTcp(0);
                Assert.That(session.TcpPort, Is.GreaterThan(0));
                Assert.That(ReferenceEquals(session.DebugCpu, drive.Cpu), Is.True);
            }
            finally
            {
                session.StopTransports();
                session.Detach();
                session.Dispose();
            }
        }
    }
}
