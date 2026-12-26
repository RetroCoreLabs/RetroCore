// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Exhaustive register window tests. Validates:
/// - Overlap semantics (caller outs = callee ins) at every window boundary
/// - Full window traversal via SAVE/RESTORE for both 7 and 8 window variants
/// - g0 hardwired zero across all windows
/// - Globals persist across window changes
/// - WIM overflow/underflow traps at every window position
/// - SAVE/RESTORE compute result in correct window
/// </summary>
[TestFixture]
public class RegisterWindowExhaustiveTests
{
    // ── v7/v8 32-bit tests ──────────────────────────────────────────

    [Test]
    [TestCase(CpuLevel.MB86900, 7)]
    [TestCase(CpuLevel.CY7C601, 8)]
    public void Overlap_OutsIns_AllAdjacentPairs(CpuLevel level, int nWindows)
    {
        var bus = new TestBus();
        var cpu = new SPARCCpu(bus, level);
        cpu.State.WIM = 0; // No window traps
        cpu.State.PSR |= CpuState.PSR_ET;

        // For each window, write unique values to outs, then SAVE and read ins
        for (int startCWP = 0; startCWP < nWindows; startCWP++)
        {
            cpu.State.CWP = startCWP;
            cpu.State.PSR = (cpu.State.PSR & ~CpuState.PSR_CWP) | (uint)startCWP;
            RegisterAccess.UpdateWindowBase(ref cpu.State);

            // Write unique values to o0-o7 (r8-r15)
            for (int r = 0; r < 8; r++)
            {
                uint val = (uint)((startCWP << 16) | (r << 8) | 0xAA);
                RegisterAccess.WriteReg(ref cpu.State, 8 + r, val);
            }

            // SAVE: CWP = (startCWP - 1 + NWindows) % NWindows
            int newCWP = (startCWP - 1 + nWindows) % nWindows;
            cpu.State.CWP = newCWP;
            cpu.State.PSR = (cpu.State.PSR & ~CpuState.PSR_CWP) | (uint)newCWP;
            RegisterAccess.UpdateWindowBase(ref cpu.State);

            // Read ins (r24-r31) - should match the outs we just wrote
            for (int r = 0; r < 8; r++)
            {
                uint expected = (uint)((startCWP << 16) | (r << 8) | 0xAA);
                uint actual = RegisterAccess.ReadReg(ref cpu.State, 24 + r);
                Assert.That(actual, Is.EqualTo(expected),
                    $"Window overlap failed: CWP {startCWP}->SAVE->{newCWP}, " +
                    $"o{r} written={expected:X8}, i{r} read={actual:X8}");
            }
        }
    }

    [Test]
    [TestCase(CpuLevel.MB86900, 7)]
    [TestCase(CpuLevel.CY7C601, 8)]
    public void Globals_PersistAcrossAllWindows(CpuLevel level, int nWindows)
    {
        var bus = new TestBus();
        var cpu = new SPARCCpu(bus, level);
        cpu.State.WIM = 0;

        // Write globals in window 0
        for (int g = 1; g <= 7; g++)
            RegisterAccess.WriteReg(ref cpu.State, g, (uint)(g * 0x11111111));

        // Verify globals accessible from every window
        for (int cwp = 0; cwp < nWindows; cwp++)
        {
            cpu.State.CWP = cwp;
            RegisterAccess.UpdateWindowBase(ref cpu.State);

            for (int g = 1; g <= 7; g++)
            {
                Assert.That(RegisterAccess.ReadReg(ref cpu.State, g),
                    Is.EqualTo((uint)(g * 0x11111111)),
                    $"Global g{g} not preserved in CWP={cwp}");
            }
        }
    }

    [Test]
    [TestCase(CpuLevel.MB86900, 7)]
    [TestCase(CpuLevel.CY7C601, 8)]
    public void G0_AlwaysZero_AllWindows(CpuLevel level, int nWindows)
    {
        var bus = new TestBus();
        var cpu = new SPARCCpu(bus, level);

        for (int cwp = 0; cwp < nWindows; cwp++)
        {
            cpu.State.CWP = cwp;
            RegisterAccess.UpdateWindowBase(ref cpu.State);

            RegisterAccess.WriteReg(ref cpu.State, 0, 0xDEADBEEF);
            Assert.That(RegisterAccess.ReadReg(ref cpu.State, 0), Is.EqualTo(0u),
                $"g0 not zero in CWP={cwp}");
        }
    }

    [Test]
    [TestCase(CpuLevel.MB86900, 7)]
    [TestCase(CpuLevel.CY7C601, 8)]
    public void Locals_Independent_PerWindow(CpuLevel level, int nWindows)
    {
        var bus = new TestBus();
        var cpu = new SPARCCpu(bus, level);
        cpu.State.WIM = 0;

        // Write unique locals in each window
        for (int cwp = 0; cwp < nWindows; cwp++)
        {
            cpu.State.CWP = cwp;
            RegisterAccess.UpdateWindowBase(ref cpu.State);

            for (int l = 0; l < 8; l++)
            {
                RegisterAccess.WriteReg(ref cpu.State, 16 + l, (uint)((cwp << 8) | l));
            }
        }

        // Verify each window's locals are independent
        for (int cwp = 0; cwp < nWindows; cwp++)
        {
            cpu.State.CWP = cwp;
            RegisterAccess.UpdateWindowBase(ref cpu.State);

            for (int l = 0; l < 8; l++)
            {
                Assert.That(RegisterAccess.ReadReg(ref cpu.State, 16 + l),
                    Is.EqualTo((uint)((cwp << 8) | l)),
                    $"Local l{l} in CWP={cwp} corrupted");
            }
        }
    }

    [Test]
    [TestCase(CpuLevel.MB86900, 7)]
    [TestCase(CpuLevel.CY7C601, 8)]
    public void FullTraversal_SAVE_AllWindows_Then_RESTORE_Back(CpuLevel level, int nWindows)
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, level);
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        cpu.State.WIM = 0;

        int startCWP = cpu.State.CWP;

        // Write marker to l0 in starting window
        RegisterAccess.WriteReg(ref cpu.State, 16, 0xAAAAAAAA);

        // SAVE through all windows (NWindows-1 SAVEs to avoid overlapping start)
        for (int i = 0; i < nWindows - 1; i++)
        {
            bus.WriteInstruction(cpu.State.PC, 0x81E00000); // SAVE %g0, %g0, %g0
            cpu.ExecuteOne();

            // Write marker in each new window
            RegisterAccess.WriteReg(ref cpu.State, 16, (uint)(0xBB000000 | i));
        }

        // RESTORE back through all windows
        for (int i = nWindows - 2; i >= 0; i--)
        {
            bus.WriteInstruction(cpu.State.PC, 0x81E80000); // RESTORE %g0, %g0, %g0
            cpu.ExecuteOne();

            // Verify marker
            if (i > 0)
            {
                Assert.That(RegisterAccess.ReadReg(ref cpu.State, 16),
                    Is.EqualTo((uint)(0xBB000000 | (i - 1))),
                    $"Local marker lost after RESTORE step {i}");
            }
        }

        // Back at start - verify original marker
        Assert.That(RegisterAccess.ReadReg(ref cpu.State, 16), Is.EqualTo(0xAAAAAAAAu),
            "Original l0 marker lost after full SAVE/RESTORE traversal");
        Assert.That(cpu.State.CWP, Is.EqualTo(startCWP), "CWP should return to start");
    }

    [Test]
    [TestCase(CpuLevel.MB86900, 7)]
    [TestCase(CpuLevel.CY7C601, 8)]
    public void WIM_OverflowTrap_EachWindow(CpuLevel level, int nWindows)
    {
        var bus = new TestBus(0x100000);

        for (int wimBit = 0; wimBit < nWindows; wimBit++)
        {
            var cpu = new SPARCCpu(bus, level);
            cpu.State.PC = 0x1000;
            cpu.State.NPC = 0x1004;
            cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
            cpu.State.TBR = 0xFF000000;

            // Set CWP so that SAVE will land on wimBit
            int startCWP = (wimBit + 1) % nWindows;
            cpu.State.CWP = startCWP;
            cpu.State.PSR = (cpu.State.PSR & ~CpuState.PSR_CWP) | (uint)startCWP;
            RegisterAccess.UpdateWindowBase(ref cpu.State);
            cpu.State.WIM = 1u << wimBit;

            bus.WriteInstruction(0x1000, 0x81E00000); // SAVE
            cpu.ExecuteOne();

            Assert.That((cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x05),
                $"WIM bit {wimBit}: SAVE from CWP={startCWP} should trap window_overflow");
        }
    }

    [Test]
    [TestCase(CpuLevel.MB86900, 7)]
    [TestCase(CpuLevel.CY7C601, 8)]
    public void WIM_UnderflowTrap_EachWindow(CpuLevel level, int nWindows)
    {
        var bus = new TestBus(0x100000);

        for (int wimBit = 0; wimBit < nWindows; wimBit++)
        {
            var cpu = new SPARCCpu(bus, level);
            cpu.State.PC = 0x1000;
            cpu.State.NPC = 0x1004;
            cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
            cpu.State.TBR = 0xFF000000;

            // Set CWP so that RESTORE will land on wimBit
            int startCWP = (wimBit - 1 + nWindows) % nWindows;
            cpu.State.CWP = startCWP;
            cpu.State.PSR = (cpu.State.PSR & ~CpuState.PSR_CWP) | (uint)startCWP;
            RegisterAccess.UpdateWindowBase(ref cpu.State);
            cpu.State.WIM = 1u << wimBit;

            bus.WriteInstruction(0x1000, 0x81E80000); // RESTORE
            cpu.ExecuteOne();

            Assert.That((cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x06),
                $"WIM bit {wimBit}: RESTORE from CWP={startCWP} should trap window_underflow");
        }
    }

    [Test]
    public void SAVE_OperandsReadFromOldWindow_ResultInNewWindow()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        cpu.State.WIM = 0;

        // Set up: write values to %o0 and %g1 in current window
        RegisterAccess.WriteReg(ref cpu.State, 8, 100);  // o0 = 100
        RegisterAccess.WriteReg(ref cpu.State, 1, 200);  // g1 = 200

        // SAVE %o0, %g1, %o0: rs1=8(o0), rs2=1(g1), rd=8(o0)
        // result = old_o0 + old_g1 = 300, written to new window's o0
        uint saveInstr = (2u << 30) | (8u << 25) | (0x3Cu << 19) | (8u << 14) | 1u;
        bus.WriteInstruction(0x1000, saveInstr);
        cpu.ExecuteOne();

        // In new window, o0 should be 300
        Assert.That(RegisterAccess.ReadReg(ref cpu.State, 8), Is.EqualTo(300u),
            "SAVE result should be computed from old window, written to new window");
    }

    [Test]
    public void RESTORE_OperandsReadFromOldWindow_ResultInNewWindow()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        cpu.State.WIM = 0;

        // First SAVE to have a window to RESTORE to
        bus.WriteInstruction(0x1000, 0x81E00000);
        cpu.ExecuteOne();

        // Set up values in inner window
        RegisterAccess.WriteReg(ref cpu.State, 8, 50);   // o0 = 50
        RegisterAccess.WriteReg(ref cpu.State, 1, 75);   // g1 = 75

        // RESTORE %o0, %g1, %o0
        uint restoreInstr = (2u << 30) | (8u << 25) | (0x3Du << 19) | (8u << 14) | 1u;
        bus.WriteInstruction(cpu.State.PC, restoreInstr);
        cpu.ExecuteOne();

        // In restored (outer) window, o0 should be 125
        Assert.That(RegisterAccess.ReadReg(ref cpu.State, 8), Is.EqualTo(125u),
            "RESTORE result should be computed from old window, written to new window");
    }

    // ── v9 64-bit window tests ──────────────────────────────────────

    [Test]
    public void V9_Overlap_OutsIns_AllPairs()
    {
        var bus = new TestBus();
        var cpu = new SPARCCpu(bus, CpuLevel.STP1030);
        int nWindows = cpu.State.NWindows;

        for (int startCWP = 0; startCWP < nWindows; startCWP++)
        {
            cpu.State.CWP = startCWP;
            RegisterAccess.UpdateWindowBase64(ref cpu.State);

            // Write unique 64-bit values to outs
            for (int r = 0; r < 8; r++)
            {
                ulong val = ((ulong)startCWP << 32) | ((ulong)r << 16) | 0xCAFEUL;
                RegisterAccess.WriteReg64(ref cpu.State, 8 + r, val);
            }

            // Move to next window (SAVE direction: CWP-1)
            int newCWP = (startCWP - 1 + nWindows) % nWindows;
            cpu.State.CWP = newCWP;
            RegisterAccess.UpdateWindowBase64(ref cpu.State);

            // Read ins - should match
            for (int r = 0; r < 8; r++)
            {
                ulong expected = ((ulong)startCWP << 32) | ((ulong)r << 16) | 0xCAFEUL;
                ulong actual = RegisterAccess.ReadReg64(ref cpu.State, 24 + r);
                Assert.That(actual, Is.EqualTo(expected),
                    $"v9 overlap fail: CWP {startCWP}->{newCWP}, o{r}={expected:X16}, i{r}={actual:X16}");
            }
        }
    }

    [Test]
    public void V9_WindowBase_IsReversed()
    {
        var bus = new TestBus();
        var cpu = new SPARCCpu(bus, CpuLevel.STP1030);

        // v9: WindowBase = (NWindows-1-CWP) * 16 + 8
        for (int cwp = 0; cwp < cpu.State.NWindows; cwp++)
        {
            cpu.State.CWP = cwp;
            RegisterAccess.UpdateWindowBase64(ref cpu.State);

            int expected = ((cpu.State.NWindows - 1) - cwp) * 16 + 8;
            Assert.That(cpu.State.WindowBase, Is.EqualTo(expected),
                $"v9 WindowBase wrong for CWP={cwp}");
        }
    }
}
