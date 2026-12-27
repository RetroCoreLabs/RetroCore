//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// A Domain Information Table at physical address 0 must be usable.
    /// </summary>
    /// <remarks>
    /// <para><b>The defect</b></para>
    /// Every DIT accessor in <c>CpuND500.Domain.cs</c> opens with
    /// <code>
    ///     if (regs.DITBASE == 0)
    ///         return 0;
    /// </code>
    /// - 21 functional guards - using <c>DITBASE == 0</c> as a "not configured" sentinel. **Zero is
    /// the CORRECT base on the octobus lane.** SINTRAN writes the table at ND-500 physical
    /// <c>0x96..0xC7</c>, which is PCB base <c>0x00</c>, domain 0; the microword harness agrees
    /// (<c>SwapperStartDiagnosticTests.PcbTableBase = 0x00</c>, "harness: physical 0").
    ///
    /// So a correctly configured DIT is indistinguishable from an absent one and every read is
    /// refused. It is not a filter that hides data - it is a value collision, which is worse: no
    /// setting of <c>DITBASE</c> can express "the table is at 0".
    ///
    /// <para><b>What this costs, measured</b></para>
    /// On a live place-domain run the CPU reports <c>THA=0x00000000</c> after a completed
    /// <c>3START</c>, although SINTRAN wrote <c>pcb_tha</c> during the same command. The trap
    /// dispatch gate requires <c>regs.THA != 0</c>, so a zero THA silently disables every trap for
    /// the started process - including the page faults the swapper exists to service. Two earlier
    /// fixes (loading the trap config on domain entry, then on process start) both measured NO
    /// CHANGE, because both sat downstream of this. Standoff sections 121, 122, 123.
    ///
    /// <para><b>Why the test drives the real path</b></para>
    /// The accessors are private, so this goes through <c>StartProcessFromContextBlock</c> - the
    /// public entry the octobus lane actually uses, and the one whose measured <c>THA=0</c> started
    /// this. Testing the accessors directly would prove less and would not have caught the second
    /// half below.
    ///
    /// <para><b>The second half, which nearly became the fix itself</b></para>
    /// The obvious way to declare the base is <c>SetupDIT(0)</c>. Its second half zeroes every
    /// 256-byte PCB. On this lane SINTRAN OWNS the table, so that call would erase the very
    /// configuration being delivered - and the symptom would be an unchanged <c>THA=0</c>, reading
    /// as "the fix did nothing" for a third time. <c>DeclaresTheBaseWithoutErasingTheTable</c>
    /// pins that separately.
    /// </remarks>
    [TestFixture]
    public class TestND500_DitBaseZeroIsAValidBase : ND500InstructionTestBase
    {
        /// <summary>
        /// PCB offset of <c>pcb_tha</c>, the trap handler address. Microcode LOADCT_THA reads
        /// DPA+0x36, and DPA is PCB+0x80.
        /// </summary>
        private const uint PcbThaOffset = 0xB6;

        /// <summary>
        /// A recognisable trap-handler address. Not a round number, so a zero or a copied
        /// neighbouring field cannot be mistaken for it.
        /// </summary>
        private const uint SintranTha = 0x08001628;

        /// <summary>
        /// Where the context block is placed. Clear of the DIT at physical 0.
        /// </summary>
        private const uint CtxBase = 0x8000;

        /// <summary>
        /// Writes one big-endian 32-bit word into guest physical memory.
        /// </summary>
        /// <param name="address">
        /// Physical byte address.
        /// </param>
        /// <param name="value">
        /// The word to store.
        /// </param>
        private void WritePhysical32(uint address, uint value)
        {
            mem.WriteMemory(address + 0, (byte)(value >> 24));
            mem.WriteMemory(address + 1, (byte)(value >> 16));
            mem.WriteMemory(address + 2, (byte)(value >> 8));
            mem.WriteMemory(address + 3, (byte)value);
        }

        /// <summary>
        /// Lays out a context block whose THA slot is ZERO, as SINTRAN's is.
        /// </summary>
        /// <remarks>
        /// Slot <c>0x58</c> is the block's trap-handler address and slot <c>0x5C</c> is CED. The
        /// block carrying no THA is the measured case: the DIT carries it instead, which is also
        /// what the microcode does - LOADCT_THA reads it from DPA+0x36, not from a block slot.
        /// </remarks>
        private void BuildContextBlockWithNoTha()
        {
            WritePhysical32(CtxBase + 0x00, 0x08000100);   // P - must be non-zero or the load bails
            WritePhysical32(CtxBase + 0x58, 0);            // THA slot: EMPTY, as SINTRAN leaves it
            WritePhysical32(CtxBase + 0x5C, 0);            // CED = domain 0
            WritePhysical32(CtxBase + 0x60, 0);            // CAD = domain 0
        }

        /// <summary>
        /// A DIT at physical 0 must be readable, so a started process gets its trap handler.
        /// </summary>
        /// <remarks>
        /// RED before the sentinel is removed: <c>DITBASE</c> is 0 because that IS the base, the
        /// guards read 0 as "not configured", and THA stays 0.
        /// </remarks>
        [Test]
        public void DitAtPhysicalZero_IsReadable_SoTheProcessGetsItsTrapHandler()
        {
            Setup();

            // SINTRAN's DIT for domain 0 lives at physical 0. Write the one field that matters.
            WritePhysical32(PcbThaOffset, SintranTha);
            BuildContextBlockWithNoTha();

            // Declare where the table is, WITHOUT clearing it - the guest wrote it.
            // Base 0 is the point of the test: no value of DITBASE could express this before,
            // because 0 was the "not configured" sentinel.
            cpu.DeclareDitBase(0);

            bool started = cpu.StartProcessFromContextBlock(CtxBase);

            Assert.That(started, Is.True, "the context block has a non-zero P, so the start must take");
            Assert.That(regs.THA, Is.EqualTo(SintranTha),
                "a DIT at physical 0 is a VALID DIT - the process must get its trap handler from it. "
                + "THA=0 means the DITBASE==0 sentinel refused a correctly configured table, and no "
                + "trap this process raises can ever be delivered (the dispatch gate needs THA != 0)");
        }

        /// <summary>
        /// Declaring the DIT base must not erase a table the guest already wrote.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>SetupDIT</c> zeroes every 256-byte PCB after setting the base. That is correct when
        /// the EMULATOR owns the table and destructive when the GUEST does - which is the case on
        /// the octobus lane, where SINTRAN writes twelve trap-config words during place-domain.
        /// </para>
        /// <para>
        /// This test exists because erasing the table produces EXACTLY the symptom the fix is meant
        /// to remove - THA back to 0 - so it would have read as "the fix did nothing" rather than
        /// as a new bug.
        /// </para>
        /// </remarks>
        [Test]
        public void DeclaringTheBase_DoesNotEraseATableTheGuestWrote()
        {
            Setup();

            WritePhysical32(PcbThaOffset, SintranTha);

            // DeclareDitBase is the entry point for a guest-owned table. SetupDIT still clears,
            // deliberately, because it serves the lane where the EMULATOR builds the table - that
            // is why there are two, rather than one with a flag argument nobody would read at the
            // call site.
            //
            // WHICH ENTRY POINT IS CORRECT WAS SETTLED WHILE FIXING, NOT BEFORE. The first version
            // of this test called SetupDIT and failed, which is what proved the hazard was real
            // rather than theoretical: SetupDIT(0) really does erase the value.
            cpu.DeclareDitBase(0);

            uint after = (uint)((mem.ReadMemory(PcbThaOffset) << 24)
                              | (mem.ReadMemory(PcbThaOffset + 1) << 16)
                              | (mem.ReadMemory(PcbThaOffset + 2) << 8)
                              | mem.ReadMemory(PcbThaOffset + 3));

            Assert.That(after, Is.EqualTo(SintranTha),
                "declaring the DIT base must not clear the table - on this lane SINTRAN owns it, and "
                + "erasing it reproduces the exact THA=0 symptom the fix is meant to remove");
        }
    }
}
