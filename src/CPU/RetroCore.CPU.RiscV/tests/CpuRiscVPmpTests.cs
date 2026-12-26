//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// Physical memory protection: 64 entries, four-byte grain (Vol II section 2.1.7).
/// </summary>
/// <remarks>
/// Every expected value comes from the spec text: the address-matching rules (OFF, TOR, NA4,
/// NAPOT), "the lowest-numbered PMP entry that matches any byte ... determines whether that
/// operation succeeds", "must match all bytes", the L bit, and "if no PMP entry matches an
/// S-mode or U-mode memory operation, but at least one PMP entry is implemented, the operation
/// fails". The official rv32mi-p-pmpaddr test covers the grain probe.
/// </remarks>
[TestFixture]
public class CpuRiscVPmpTests : CpuRiscVTestFixture
{
    private const uint Code = 0x40;
    private const uint MtvecBase = 0x1000;
    private const uint LOAD = 0x03, STORE = 0x23, OP_IMM = 0x13;

    private CSRFile Csrs => _cpu.Registers.State.Csrs;

    [SetUp]
    public override void SetUp()
    {
        base.SetUp();
        Csrs.Write(CSRFile.MTVEC, MtvecBase);
    }

    // ── No entry matches ─────────────────────────────────────────────

    [Test]
    public void UMode_NoEntryMatches_FetchFaults()
    {
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;
        Run(Code, EncI(OP_IMM, 5, 0, 0, 1));
        AssertTrap(ExceptionCause.InstructionAccessFault, Code, Code);
        Assert.That(GetX(5), Is.EqualTo(0u), "the ADDI did not run");
    }

    [Test]
    public void MMode_NoEntryMatches_Runs()
    {
        Run(Code, EncI(OP_IMM, 5, 0, 0, 1));
        Assert.That(GetX(5), Is.EqualTo(1u));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)));
    }

    // ── Grants for U-mode ────────────────────────────────────────────

    [Test]
    public void UMode_NapotGrant_LoadInsideWorks_LoadOutsideFaults()
    {
        SetEntry(0, Napot(0, 0x400), CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X);
        _bus.WriteMemory32(0x300, 0x11223344);
        _bus.WriteMemory32(0x500, 0x55667788);
        SetX(5, 0x300);
        SetX(7, 0x500);
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;

        Run(Code, EncI(LOAD, 6, 0b010, 5, 0), EncI(LOAD, 8, 0b010, 7, 0));

        Assert.That(GetX(6), Is.EqualTo(0x11223344u), "inside the region");
        AssertTrap(ExceptionCause.LoadAccessFault, Code + 4, 0x500);
        Assert.That(GetX(8), Is.EqualTo(0u), "rd unchanged");
    }

    [Test]
    public void UMode_ReadOnlyEntry_StoreFaults_NothingWritten()
    {
        SetEntry(0, Napot(0, 0x100), CSRFile.PMP_A_NAPOT | CSRFile.PMP_X);
        SetEntry(1, 0x300 >> 2, CSRFile.PMP_A_NA4 | CSRFile.PMP_R);
        _bus.WriteMemory32(0x300, 0xCAFEF00D);
        SetX(5, 0x300);
        SetX(6, 0x12345678);
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;

        Run(Code, EncS(STORE, 0b010, 5, 6, 0));

        AssertTrap(ExceptionCause.StoreAccessFault, Code, 0x300);
        Assert.That(_bus.ReadMemory32(0x300), Is.EqualTo(0xCAFEF00Du));
    }

    [Test]
    public void UMode_MisalignedStoreAcrossTheEdge_FaultsOnTheFirstOutsideByte_NothingWritten()
    {
        SetEntry(0, Napot(0, 0x400), CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X);
        _bus.WriteMemory32(0x3FC, 0xA1A2A3A4);
        _bus.WriteMemory32(0x400, 0xB1B2B3B4);
        SetX(5, 0x3FE);
        SetX(6, 0x12345678);
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;

        Run(Code, EncS(STORE, 0b010, 5, 6, 0));

        AssertTrap(ExceptionCause.StoreAccessFault, Code, 0x400);
        Assert.That(_bus.ReadMemory32(0x3FC), Is.EqualTo(0xA1A2A3A4u));
        Assert.That(_bus.ReadMemory32(0x400), Is.EqualTo(0xB1B2B3B4u));
    }

    [Test]
    public void LowestNumberedEntryDecides()
    {
        SetEntry(0, 0x300 >> 2, CSRFile.PMP_A_NA4);   // no permissions
        SetEntry(1, Napot(0, 0x10000), CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X);

        Assert.That(Csrs.PmpAllows(0x300, 4, CpuStateRiscV.PRIV_U, CSRFile.PMP_R), Is.False, "entry 0 refuses");
        Assert.That(Csrs.PmpAllows(0x304, 4, CpuStateRiscV.PRIV_U, CSRFile.PMP_R), Is.True, "entry 1 grants");
    }

    // ── Address matching ─────────────────────────────────────────────

    [Test]
    public void Tor_MatchesFromThePreviousAddressUpToThisOne()
    {
        SetEntry(0, 0x300 >> 2, 0);   // OFF: only the bottom of entry 1
        SetEntry(1, 0x400 >> 2, CSRFile.PMP_A_TOR | CSRFile.PMP_R);

        Assert.That(Allows(0x2FC), Is.False);
        Assert.That(Allows(0x300), Is.True);
        Assert.That(Allows(0x3FC), Is.True);
        Assert.That(Allows(0x400), Is.False);
    }

    [Test]
    public void Tor_Entry0_StartsAtZero()
    {
        SetEntry(0, 0x100 >> 2, CSRFile.PMP_A_TOR | CSRFile.PMP_R);
        Assert.That(Allows(0x0), Is.True);
        Assert.That(Allows(0xFC), Is.True);
        Assert.That(Allows(0x100), Is.False);
    }

    [Test]
    public void Tor_BottomNotBelowTop_MatchesNothing()
    {
        SetEntry(0, 0x400 >> 2, 0);
        SetEntry(1, 0x300 >> 2, CSRFile.PMP_A_TOR | CSRFile.PMP_R);
        Assert.That(Allows(0x0), Is.False);
        Assert.That(Allows(0x300), Is.False);
        Assert.That(Allows(0x3FC), Is.False);
    }

    [Test]
    public void Na4_MatchesFourBytes()
    {
        SetEntry(0, 0x300 >> 2, CSRFile.PMP_A_NA4 | CSRFile.PMP_R);
        Assert.That(Allows(0x2FC), Is.False);
        Assert.That(Allows(0x300), Is.True);
        Assert.That(Allows(0x304), Is.False);
    }

    [TestCase(0x1000u, 8u)]
    [TestCase(0x1000u, 16u)]
    [TestCase(0x2000u, 0x1000u)]
    public void Napot_MatchesItsRangeOnly(uint baseAddr, uint size)
    {
        SetEntry(0, Napot(baseAddr, size), CSRFile.PMP_A_NAPOT | CSRFile.PMP_R);
        Assert.That(Allows(baseAddr - 4), Is.False, "below");
        Assert.That(Allows(baseAddr), Is.True, "first word");
        Assert.That(Allows(baseAddr + size - 4), Is.True, "last word");
        Assert.That(Allows(baseAddr + size), Is.False, "above");
    }

    [Test]
    public void Napot_AllOnes_CoversTheWholeAddressSpace()
    {
        // pmpaddr 1111...1111 is a 2^(XLEN+3)-byte range (Table 14), more than 32 bits reach.
        SetEntry(0, 0xFFFFFFFF, CSRFile.PMP_A_NAPOT | CSRFile.PMP_R);
        Assert.That(Allows(0x0), Is.True);
        Assert.That(Allows(0xFFFFFFFC), Is.True);
    }

    [Test]
    public void AnEntryMatchingOnlySomeBytes_Fails()
    {
        // "The matching PMP entry must match all bytes of a memory operation, or the operation fails."
        SetEntry(0, 0x300 >> 2, CSRFile.PMP_A_NA4 | CSRFile.PMP_R);
        SetEntry(1, Napot(0, 0x10000), CSRFile.PMP_A_NAPOT | CSRFile.PMP_R);
        Assert.That(Csrs.PmpAllows(0x302, 4, CpuStateRiscV.PRIV_U, CSRFile.PMP_R), Is.False);
        Assert.That(Csrs.PmpAllows(0x302, 4, CpuStateRiscV.PRIV_M, CSRFile.PMP_R), Is.False, "irrespective of L");
    }

    // ── Locking and M-mode ───────────────────────────────────────────

    [Test]
    public void LockedEntry_AppliesToMMode()
    {
        SetEntry(0, 0x300 >> 2, CSRFile.PMP_L | CSRFile.PMP_A_NA4 | CSRFile.PMP_R);
        _bus.WriteMemory32(0x300, 0xCAFEF00D);
        SetX(5, 0x300);
        SetX(6, 0x12345678);

        Run(Code, EncI(LOAD, 7, 0b010, 5, 0), EncS(STORE, 0b010, 5, 6, 0));

        Assert.That(GetX(7), Is.EqualTo(0xCAFEF00Du), "R is set: the load works");
        AssertTrap(ExceptionCause.StoreAccessFault, Code + 4, 0x300);
        Assert.That(_bus.ReadMemory32(0x300), Is.EqualTo(0xCAFEF00Du));
    }

    [Test]
    public void UnlockedEntry_DoesNotApplyToMMode()
    {
        SetEntry(0, 0x300 >> 2, CSRFile.PMP_A_NA4);   // no permissions, not locked
        SetX(5, 0x300);
        SetX(6, 0x12345678);
        Run(Code, EncS(STORE, 0b010, 5, 6, 0));
        Assert.That(_bus.ReadMemory32(0x300), Is.EqualTo(0x12345678u));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)));
    }

    [Test]
    public void Mprv_WithMppU_ChecksMModeLoadsAsU()
    {
        // MPRV applies MPP to loads and stores only; the fetch stays M and needs no grant.
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MPRV);   // MPP = U
        SetX(5, 0x300);
        Run(Code, EncI(LOAD, 6, 0b010, 5, 0));
        AssertTrap(ExceptionCause.LoadAccessFault, Code, 0x300);
    }

    [Test]
    public void LockedCfg_IgnoresWrites_OtherBytesStillChange()
    {
        Csrs.Write(CSRFile.PMPCFG0, CSRFile.PMP_L | CSRFile.PMP_A_NAPOT | CSRFile.PMP_R);
        Csrs.Write(CSRFile.PMPCFG0, 0x0F0F_0F00);
        Assert.That(Csrs.Read(CSRFile.PMPCFG0), Is.EqualTo(0x0F0F_0F00u | CSRFile.PMP_L | CSRFile.PMP_A_NAPOT | CSRFile.PMP_R));
    }

    [Test]
    public void LockedEntry_IgnoresPmpaddrWrites()
    {
        Csrs.Write(CSRFile.PMPADDR0 + 3, 0x1234);
        SetEntry(3, 0x1234, CSRFile.PMP_L | CSRFile.PMP_A_NA4 | CSRFile.PMP_R);
        Csrs.Write(CSRFile.PMPADDR0 + 3, 0x5678);
        Assert.That(Csrs.Read(CSRFile.PMPADDR0 + 3), Is.EqualTo(0x1234u));
    }

    [Test]
    public void LockedTor_AlsoLocksThePreviousPmpaddr()
    {
        Csrs.Write(CSRFile.PMPADDR0 + 4, 0x100);
        SetEntry(5, 0x200, CSRFile.PMP_L | CSRFile.PMP_A_TOR | CSRFile.PMP_R);
        Csrs.Write(CSRFile.PMPADDR0 + 4, 0x999);
        Assert.That(Csrs.Read(CSRFile.PMPADDR0 + 4), Is.EqualTo(0x100u));
    }

    [Test]
    public void LockedNapot_DoesNotLockThePreviousPmpaddr()
    {
        SetEntry(5, 0x200, CSRFile.PMP_L | CSRFile.PMP_A_NAPOT | CSRFile.PMP_R);
        Csrs.Write(CSRFile.PMPADDR0 + 4, 0x999);
        Assert.That(Csrs.Read(CSRFile.PMPADDR0 + 4), Is.EqualTo(0x999u));
    }

    [Test]
    public void Reset_ClearsLockedEntries()
    {
        SetEntry(0, 0x300 >> 2, CSRFile.PMP_L | CSRFile.PMP_A_NA4);
        _cpu.Reset();
        Assert.That(Csrs.Read(CSRFile.PMPCFG0), Is.EqualTo(0u));
        Assert.That(Csrs.PmpLocksMachine, Is.False);
    }

    // ── WARL ─────────────────────────────────────────────────────────

    [TestCase(0x02u, 0x00u)]   // R=0 W=1 is reserved: W is cleared
    [TestCase(0x06u, 0x04u)]   // the same with X, which stays
    [TestCase(0x03u, 0x03u)]
    [TestCase(0x60u, 0x00u)]   // bits 6:5 read zero
    [TestCase(0x9Fu, 0x9Fu)]
    public void Cfg_KeepsOnlyLegalValues(uint written, uint readBack)
    {
        Csrs.Write(CSRFile.PMPCFG0 + 15, written << 24);   // entry 63
        Assert.That(Csrs.Read(CSRFile.PMPCFG0 + 15), Is.EqualTo(readBack << 24));
    }

    [Test]
    public void Pmpaddr_GrainIsFourBytes_EveryBitReadsBack()
    {
        // The spec's probe: pmp0cfg = 0, pmpaddr0 = all ones; the lowest set bit gives G = 0.
        Csrs.Write(CSRFile.PMPCFG0, 0);
        Csrs.Write(CSRFile.PMPADDR0, 0xFFFFFFFF);
        Assert.That(Csrs.Read(CSRFile.PMPADDR0), Is.EqualTo(0xFFFFFFFFu));
        Assert.That(Csrs.Read(CSRFile.PMPADDR0 + 63), Is.EqualTo(0u));
    }

    [Test]
    public void PmpCsrs_AreMachineOnly()
    {
        Assert.That(Csrs.TryAccess(CSRFile.PMPCFG0, CpuStateRiscV.PRIV_U, false, out _), Is.False);
        Assert.That(Csrs.TryAccess(CSRFile.PMPADDR0 + 63, CpuStateRiscV.PRIV_U, false, out _), Is.False);
        Assert.That(Csrs.TryAccess(CSRFile.PMPADDR0 + 63, CpuStateRiscV.PRIV_M, true, out _), Is.True);
        Assert.That(Csrs.TryAccess(CSRFile.PMPADDR0 + 64, CpuStateRiscV.PRIV_M, false, out _), Is.False, "0x3F0 is not a PMP CSR");
    }

    // ── Entry count: 0, 16 or 64, the rest read-only zero (Vol II section 3.7.1) ──

    [Test]
    public void SixteenEntries_HigherEntriesAreReadOnlyZero()
    {
        _cpu.PmpEntries = 16;
        Csrs.Write(CSRFile.PMPADDR0 + 15, 0x1234);
        Csrs.Write(CSRFile.PMPADDR0 + 16, 0x1234);
        Assert.That(Csrs.Read(CSRFile.PMPADDR0 + 15), Is.EqualTo(0x1234u), "entry 15 is there");
        Assert.That(Csrs.Read(CSRFile.PMPADDR0 + 16), Is.EqualTo(0u), "entry 16 is not");
        // RV32: pmpcfg3 holds entries 12-15, pmpcfg4 entries 16-19.
        Csrs.Write(CSRFile.PMPCFG0 + 3, 0x0F0F0F0F);
        Csrs.Write(CSRFile.PMPCFG0 + 4, 0x0F0F0F0F);
        Assert.That(Csrs.Read(CSRFile.PMPCFG0 + 3), Is.EqualTo(0x0F0F0F0Fu));
        Assert.That(Csrs.Read(CSRFile.PMPCFG0 + 4), Is.EqualTo(0u));
    }

    [Test]
    public void FewerEntries_ClearsTheOnesThatGo()
    {
        Csrs.Write(CSRFile.PMPADDR0 + 40, 0x55);
        _cpu.PmpEntries = 16;
        Assert.That(Csrs.Read(CSRFile.PMPADDR0 + 40), Is.EqualTo(0u));
    }

    [Test]
    public void EntryCount_IsKeptAcrossReset()
    {
        _cpu.PmpEntries = 16;
        _cpu.Reset();
        Csrs.Write(CSRFile.PMPADDR0 + 16, 0x1234);
        Assert.That(Csrs.Read(CSRFile.PMPADDR0 + 16), Is.EqualTo(0u));
        Assert.That(_cpu.PmpEntries, Is.EqualTo(16));
    }

    [Test]
    public void ZeroEntries_SModeAndUModeAreNotChecked()
    {
        // "If no PMP entry matches an S-mode or U-mode memory operation, but at least one PMP
        // entry is implemented, the operation fails": with none implemented, nothing fails.
        _cpu.PmpEntries = 0;
        Csrs.Write(CSRFile.PMPADDR0, 0x1234);
        Assert.That(Csrs.Read(CSRFile.PMPADDR0), Is.EqualTo(0u));
        Assert.That(Allows(0x2000), Is.True);
    }

    [Test]
    public void EntryCount_OnlyZeroSixteenOrSixtyFour()
    {
        Assert.Throws<System.ArgumentOutOfRangeException>(() => _cpu.PmpEntries = 8);
        Assert.That(_cpu.PmpEntries, Is.EqualTo(64), "unchanged");
    }

    // ── Changes take effect at once (PmpAllows remembers answers per page) ──

    [Test]
    public void AnEntryWrite_ChangesTheAnswer_ForAPageCheckedBefore()
    {
        SetEntry(0, Napot(0x2000, 0x1000), CSRFile.PMP_A_NAPOT | CSRFile.PMP_R);
        Assert.That(Allows(0x2100), Is.True, "the whole page is granted");

        SetEntry(0, Napot(0x2000, 0x1000), CSRFile.PMP_A_NAPOT);
        Assert.That(Allows(0x2100), Is.False, "the same page, now without R");

        SetEntry(0, Napot(0x3000, 0x1000), CSRFile.PMP_A_NAPOT | CSRFile.PMP_R);
        Assert.That(Allows(0x2100), Is.False, "the entry moved away: no entry matches");
        Assert.That(Allows(0x3100), Is.True);
    }

    [Test]
    public void ASmallEntryInsideAPage_StillDecides_ForItsOwnBytes()
    {
        // Entry 0 refuses four bytes in the middle of a page that entry 1 grants whole.
        SetEntry(0, 0x2300 >> 2, CSRFile.PMP_A_NA4);
        SetEntry(1, Napot(0x2000, 0x1000), CSRFile.PMP_A_NAPOT | CSRFile.PMP_R);

        Assert.That(Allows(0x2100), Is.True);
        Assert.That(Allows(0x2300), Is.False, "entry 0's bytes");
        Assert.That(Allows(0x2304), Is.True);
        Assert.That(Allows(0x2100), Is.True, "asked again after the refusal");
    }

    [Test]
    public void FewerEntries_ChangesTheAnswer_ForAPageCheckedBefore()
    {
        SetEntry(20, Napot(0x2000, 0x1000), CSRFile.PMP_A_NAPOT | CSRFile.PMP_R);
        Assert.That(Allows(0x2100), Is.True);

        _cpu.PmpEntries = 16;   // entry 20 goes, so no entry matches U-mode any more
        Assert.That(Allows(0x2100), Is.False);
    }

    // ── Helpers ──────────────────────────────────────────────────────

    // pmpaddr for a NAPOT range: base bits 33:2, with (size / 8) - 1 trailing ones (Table 14).
    private static uint Napot(uint baseAddr, uint size) => (baseAddr >> 2) | ((size >> 3) - 1);

    private bool Allows(uint address) => Csrs.PmpAllows(address, 4, CpuStateRiscV.PRIV_U, CSRFile.PMP_R);

    private void SetEntry(int entry, uint pmpaddr, int cfg)
    {
        Csrs.Write(CSRFile.PMPADDR0 + entry, pmpaddr);
        int csr = CSRFile.PMPCFG0 + entry / 4;
        int shift = 8 * (entry % 4);
        ulong value = (Csrs.Read(csr) & ~(0xFFu << shift)) | ((uint)cfg << shift);
        Csrs.Write(csr, value);
    }

    private void Run(uint addr, params uint[] words)
    {
        for (int i = 0; i < words.Length; i++) _bus.WriteMemory32(addr + (uint)(i * 4), words[i]);
        _cpu.Registers.State.PC = addr;
        for (int i = 0; i < words.Length; i++) _cpu.ExecuteOne();
    }

    private void AssertTrap(ExceptionCause cause, uint mepc, uint mtval)
    {
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((uint)cause), "mcause");
        Assert.That(Csrs.Read(CSRFile.MEPC), Is.EqualTo(mepc), "mepc");
        Assert.That(Csrs.Read(CSRFile.MTVAL), Is.EqualTo(mtval), "mtval");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)MtvecBase), "pc = mtvec");
        Assert.That(_cpu.Registers.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M));
    }
}
