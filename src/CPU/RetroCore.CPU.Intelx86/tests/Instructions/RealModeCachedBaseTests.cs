//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase 1b (2026-09-06, pcat386-boot-plan §2b) — on the 80386+ a
    /// real-mode address is <c>cached segment base + offset</c>, not
    /// <c>selector &lt;&lt; 4 + offset</c>. The two differ exactly when a
    /// segment register still holds what a protected-mode load put in its
    /// hidden descriptor: after <c>mov cr0,eax</c> clears PE and before the
    /// far jump reloads CS. MEASURED on pcat486 (Bochs rombios,
    /// <c>pcat-486-stall.txt</c>): the BIOS returns to real mode from
    /// selector 0x20 (cached base 0xF0000) and the very next instruction, the
    /// far jump at 0020:9EAD, must be fetched from linear 0xF9EAD. Before
    /// this work it was fetched from 0x00200 + 0x9EAD in low RAM, walked
    /// zeros and died in a #UD loop at 0020:F519.
    /// References used as data: dosbox-x <c>CPU_SetSegGeneral</c> real-mode
    /// branch (only <c>Segs.phys[]</c> changes; the limit is kept — "Flat
    /// real mode would not be possible otherwise") and <c>CPU_SET_CRX</c>
    /// (never touches <c>Segs</c>), cpu.cpp; MAME
    /// <c>i386_load_segment_descriptor</c> real-mode branch (<c>base =
    /// selector &lt;&lt; 4</c>, <c>d = 0</c>, limit untouched), i386segs.hxx;
    /// Intel SDM Vol 3A §9.9.2.
    /// </summary>
    [TestFixture]
    public class RealModeCachedBaseTests
    {
        /// <summary>GDT lives here; the bus is a flat byte array.</summary>
        private const uint GdtBase = 0x00020000u;

        /// <summary>Selector of the flat 32-bit data segment (base 0, limit 4 GB, B=1) — the "unreal mode" descriptor.</summary>
        private const ushort SelData32 = 0x0010;

        /// <summary>Selector of the 16-bit BIOS code segment: base 0xF0000, limit 0xFFFF, D=0 — the rombios' selector 0x20.</summary>
        private const ushort SelBiosCode16 = 0x0020;

        /// <summary>Linear base of the 16-bit BIOS code segment.</summary>
        private const uint BiosBase = 0x000F0000u;

        /// <summary>Stack top (SS:ESP) — linear 0x40000 + 0x1000.</summary>
        private const uint StackBase = 0x00040000u;

        /// <summary>
        /// Build an 80386 in protected mode the way the rombios leaves it just
        /// before its return to real mode: CS = selector 0x20 (16-bit code,
        /// base 0xF0000), DS/SS = the flat 4 GB data segment, all loaded
        /// through the real descriptor walk so the shadows are what silicon
        /// would have. The bus is <paramref name="busSize"/> bytes so the
        /// unreal-mode test can put data above 1 MB.
        /// </summary>
        /// <param name="eip">Starting EIP (offset within the 0xF0000 segment).</param>
        /// <param name="busSize">Flat bus size in bytes.</param>
        private static (Cpu8086 cpu, TestBus bus) MakeCpu386PmInBios(uint eip, int busSize)
        {
            var bus = new TestBus(busSize);
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            // GDT[2] 0x10: flat 32-bit data — FF FF 00 00 00 93 CF 00 (limit 0xFFFFF, G=1, B=1).
            WriteDescriptor(bus, GdtBase + SelData32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            // GDT[4] 0x20: 16-bit code, base 0x000F0000, limit 0xFFFF, D=0 —
            // FF FF 00 00 0F 9B 00 00 (base bytes 00 00 0F, flags nibble 0).
            WriteDescriptor(bus, GdtBase + SelBiosCode16, 0xFF, 0xFF, 0x00, 0x00, 0x0F, 0x9B, 0x00, 0x00);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            SegmentLoader.Load(ref cpu.Registers.State, 2, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 3, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 1, SelBiosCode16);
            cpu.Registers.State.InterruptInhibit = false;
            cpu.Registers.State.ESP = StackBase + 0x1000u;
            cpu.Registers.State.EIP = eip;

            Assert.That(cpu.Registers.State.CsBase, Is.EqualTo(BiosBase), "fixture: CS shadow base must be the descriptor's 0xF0000");
            Assert.That(cpu.Registers.State.DsLimit, Is.EqualTo(0xFFFFFFFFu), "fixture: DS shadow limit must be 4 GB");
            return (cpu, bus);
        }

        /// <summary>Write one 8-byte descriptor at <paramref name="addr"/>.</summary>
        private static void WriteDescriptor(TestBus bus, uint addr,
            byte b0, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6, byte b7)
        {
            bus.Memory[addr + 0] = b0; bus.Memory[addr + 1] = b1;
            bus.Memory[addr + 2] = b2; bus.Memory[addr + 3] = b3;
            bus.Memory[addr + 4] = b4; bus.Memory[addr + 5] = b5;
            bus.Memory[addr + 6] = b6; bus.Memory[addr + 7] = b7;
        }

        /// <summary>Copy <paramref name="bytes"/> into the bus at <paramref name="linear"/>.</summary>
        private static void Splat(TestBus bus, uint linear, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[linear + (uint)i] = bytes[i];
            }
        }

        /// <summary>
        /// Execute the rombios' PE-clear sequence: <c>mov eax,cr0; and al,0FEh;
        /// mov cr0,eax</c> placed at 0020:<paramref name="eip"/> (linear
        /// 0xF0000 + eip). Leaves the CPU in real mode with CS still 0x20.
        /// </summary>
        private static void RunPeClear(Cpu8086 cpu, TestBus bus, uint eip)
        {
            Splat(bus, BiosBase + eip,
                0x0F, 0x20, 0xC0,       // mov eax,cr0
                0x24, 0xFE,             // and al,0FEh
                0x0F, 0x22, 0xC0);      // mov cr0,eax  ; PE=0
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.Pmode, Is.False, "mov cr0 with PE=0 must drop to real mode");
            Assert.That(cpu.Registers.CS, Is.EqualTo(SelBiosCode16), "CS selector is untouched by the CR0 write");
        }

        // ── (a) the measured rombios case ────────────────────────────────

        [Test]
        public void PeClear_KeepsCachedCsBase_FarJumpFetchedFromCachedBase()
        {
            // 0020:9EA5 mov eax,cr0 / and al,FE / mov cr0,eax / 0020:9EAD jmp far F000:9EB2
            var (cpu, bus) = MakeCpu386PmInBios(0x9EA5u, 0x100000);
            RunPeClear(cpu, bus, 0x9EA5u);

            // OnCr0Changed must NOT have reset the shadow: base still 0xF0000.
            Assert.That(cpu.Registers.State.CsBase, Is.EqualTo(BiosBase), "the CR0 write must leave the cached CS base alone");
            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x9EADu));

            // The far jump lives at the CACHED address 0xF9EAD ...
            Splat(bus, BiosBase + 0x9EADu, 0xEA, 0xB2, 0x9E, 0x00, 0xF0);
            // ... and the selector<<4 alias 0x00200 + 0x9EAD holds a different far
            // jump so a wrong fetch is visible (it would land at 1111:2222).
            Splat(bus, 0x00200u + 0x9EADu, 0xEA, 0x22, 0x22, 0x11, 0x11);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0xF000), "jmp far must be fetched from the cached base 0xF9EAD");
            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x9EB2u));
            Assert.That(cpu.Registers.State.CsBase, Is.EqualTo(0x000F0000u), "the real-mode CS load sets base = F000 << 4");
            Assert.That(cpu.Registers.State.CsLimit, Is.EqualTo(0xFFFFu), "the 16-bit code segment's limit is still 64 KB");
            Assert.That(cpu.Registers.State.CsShadowSelector, Is.EqualTo((ushort)0xF000), "the shadow is tagged with the selector it was loaded from");

            // And execution continues at F000:9EB2 = linear 0xF9EB2.
            Splat(bus, 0x000F9EB2u, 0xB8, 0x34, 0x12);      // mov ax,1234h
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo((ushort)0x1234));
        }

        [Test]
        public void PeClear_RealModeSegmenter_TranslatesFetchThroughCachedBase()
        {
            // The machine path: the RealModeSegmenter is what a machine with a
            // PhysicalBus goes through. After the PE clear it must resolve
            // selector 0x20 to the cached 0xF0000, not 0x00200.
            var (cpu, bus) = MakeCpu386PmInBios(0x9EA5u, 0x100000);
            RunPeClear(cpu, bus, 0x9EA5u);

            bool ok = cpu.Segmenter.Translate(0x9EADu, AccessKind.InstructionFetch, SelBiosCode16,
                out uint pa, out int space, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(space, Is.EqualTo(0));
            Assert.That(pa, Is.EqualTo(0x000F9EADu), "real-mode segmenter must use the cached CS base on a 386");
        }

        // ── (b) unreal mode ──────────────────────────────────────────────

        [Test]
        public void UnrealMode_DsLoadedFlatInPm_SurvivesPeClear_ReadsAboveOneMegabyte()
        {
            var (cpu, bus) = MakeCpu386PmInBios(0x9EA5u, 0x200000);
            RunPeClear(cpu, bus, 0x9EA5u);

            Assert.That(cpu.Registers.State.DsBase, Is.EqualTo(0u), "DS base 0 survives the PE clear");
            Assert.That(cpu.Registers.State.DsLimit, Is.EqualTo(0xFFFFFFFFu), "DS 4 GB limit survives the PE clear");

            // 0020:9EAD  66 67 8B 06   mov eax,[esi]   (opsize32 + addrsize32)
            cpu.Registers.ESI = 0x00120000u;
            bus.Memory[0x00120000u] = 0xBE; bus.Memory[0x00120001u] = 0xBA;
            bus.Memory[0x00120002u] = 0xFE; bus.Memory[0x00120003u] = 0xCA;
            // Poison the 16-bit-truncated alias DS:0000 so a wrong read shows.
            bus.Memory[0] = 0x11; bus.Memory[1] = 0x22; bus.Memory[2] = 0x33; bus.Memory[3] = 0x44;
            Splat(bus, BiosBase + 0x9EADu, 0x66, 0x67, 0x8B, 0x06);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EAX, Is.EqualTo(0xCAFEBABEu), "real-mode mov eax,[esi] with ESI=0x120000 must read above 1 MB under the kept 4 GB limit");
            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x9EB1u));
        }

        [Test]
        public void UnrealMode_Xlat_32BitAddress_UsesEbxNotBx()
        {
            // Intel 80386 PRM, XLAT: the table base is EBX when the address size
            // is 32 bits. QNX 4's Photon looks up every picture pixel this way
            // through a table at 2F388h; reading [BX+AL] (F388h) gave wrong colours.
            var (cpu, bus) = MakeCpu386PmInBios(0x9EA5u, 0x200000);
            RunPeClear(cpu, bus, 0x9EA5u);

            // 0020:9EAD  67 D7   xlat   (addrsize32)
            cpu.Registers.EBX = 0x0002F388u;
            cpu.Registers.AX = 0x0005;
            bus.Memory[0x0002F38Du] = 0xA7;
            // Poison the 16-bit-truncated alias DS:F38D so a BX-based read shows.
            bus.Memory[0x0000F38Du] = 0x11;
            Splat(bus, BiosBase + 0x9EADu, 0x67, 0xD7);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AX & 0xFF, Is.EqualTo(0xA7), "XLAT with a 32-bit address size reads [EBX+AL]");
            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x9EAFu));
        }

        // ── (c) a 32-bit address whose operand runs past offset FFFF ─────
        //
        // With a 32-bit address size the offset of every byte of an operand is a 32-bit sum,
        // so a dword at offset FFFD has its last byte at offset 10000. The 80386 PRM (1986,
        // 386INTEL.PT2 lines 191-196): in real mode "32-bit effective addresses can be generated
        // (via the address-size prefix)", and only the limit check stops one above 65535; with
        // the 4 GB limit kept from protected mode (section (b)) that check passes. Only the
        // 16-bit address size wraps at 64 KB. Found 2026-11-18 under DOS 6.22: the copy at
        // FF6D:A6C4 (in the high memory area)
        // (ES base 0, 4 GB limit, a 32-bit-address dword copy with ECX counting down as REP
        // MOVSD does; the instruction bytes were not read) took EDI = 0000FFFD down the 16-bit path,
        // the fourth byte went to ES:0000 instead of 10000, and Quake read a corrupt demo
        // file and quit with "Demo message > MAX_MSGLEN".

        [Test]
        public void UnrealMode_Movsd_32BitAddress_DwordAcrossOffsetFFFF_EndsAt10000()
        {
            var (cpu, bus) = MakeCpu386PmInBios(0x9EA5u, 0x200000);
            SegmentLoader.Load(ref cpu.Registers.State, 0, SelData32);   // ES flat, 4 GB
            RunPeClear(cpu, bus, 0x9EA5u);

            // 0020:9EAD  66 67 A5   movsd   (opsize32 + addrsize32)
            cpu.Registers.ESI = 0x00030000u;
            cpu.Registers.EDI = 0x0000FFFDu;
            Splat(bus, 0x00030000u, 0x44, 0x33, 0x22, 0x11);
            bus.Memory[0x00000000u] = 0x99;   // ES:0000, where a 16-bit wrap would put byte 4
            bus.Memory[0x00010000u] = 0x61;
            Splat(bus, BiosBase + 0x9EADu, 0x66, 0x67, 0xA5);

            cpu.ExecuteOne();

            Assert.That(bus.Memory[0x0000FFFDu], Is.EqualTo((byte)0x44));
            Assert.That(bus.Memory[0x0000FFFFu], Is.EqualTo((byte)0x22));
            Assert.That(bus.Memory[0x00010000u], Is.EqualTo((byte)0x11), "the fourth byte goes to offset 10000");
            Assert.That(bus.Memory[0x00000000u], Is.EqualTo((byte)0x99), "nothing wraps to ES:0000");
            Assert.That(cpu.Registers.EDI, Is.EqualTo(0x00010001u));
        }

        [Test]
        public void UnrealMode_MovDword_32BitAddress_AcrossOffsetFFFF_WritesAndReadsAbove64K()
        {
            var (cpu, bus) = MakeCpu386PmInBios(0x9EA5u, 0x200000);
            RunPeClear(cpu, bus, 0x9EA5u);

            // 0020:9EAD  66 67 89 06   mov [esi],eax   then   66 67 8B 1E   mov ebx,[esi]
            cpu.Registers.ESI = 0x0000FFFEu;
            cpu.Registers.EAX = 0x11223344u;
            bus.Memory[0x00000000u] = 0x99;
            bus.Memory[0x00000001u] = 0x98;
            Splat(bus, BiosBase + 0x9EADu, 0x66, 0x67, 0x89, 0x06, 0x66, 0x67, 0x8B, 0x1E);

            cpu.ExecuteOne();
            cpu.ExecuteOne();

            Assert.That(bus.Memory[0x00010000u], Is.EqualTo((byte)0x22), "third byte at offset 10000");
            Assert.That(bus.Memory[0x00010001u], Is.EqualTo((byte)0x11), "fourth byte at offset 10001");
            Assert.That(bus.Memory[0x00000000u], Is.EqualTo((byte)0x99), "nothing wraps to DS:0000");
            Assert.That(bus.Memory[0x00000001u], Is.EqualTo((byte)0x98), "nothing wraps to DS:0001");
            Assert.That(cpu.Registers.EBX, Is.EqualTo(0x11223344u), "the read comes back from FFFE..10001");
        }

        [Test]
        public void UnrealMode_RealModeDsReload_SetsBaseKeepsLimit()
        {
            // dosbox-x: "real mode: loads do not change the limit"; MAME's
            // real-mode branch sets base and d only. So a real-mode `mov ds,ax`
            // after the PE clear moves the base to ax<<4 and KEEPS the 4 GB limit.
            var (cpu, bus) = MakeCpu386PmInBios(0x9EA5u, 0x100000);
            RunPeClear(cpu, bus, 0x9EA5u);

            cpu.Registers.AX = 0x1234;
            Splat(bus, BiosBase + 0x9EADu, 0x8E, 0xD8);     // mov ds,ax
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.DS, Is.EqualTo((ushort)0x1234));
            Assert.That(cpu.Registers.State.DsBase, Is.EqualTo(0x00012340u), "real-mode load: base = selector << 4");
            Assert.That(cpu.Registers.State.DsLimit, Is.EqualTo(0xFFFFFFFFu), "real-mode load on a 386 keeps the cached limit (unreal mode)");
            Assert.That(cpu.Registers.State.DsAccess, Is.EqualTo((ushort)0x93), "real-mode load installs the synthetic access byte (D/B cleared)");
            Assert.That(cpu.Registers.State.DsShadowSelector, Is.EqualTo((ushort)0x1234));
        }

        // ── (c) plain real mode is unchanged ─────────────────────────────

        [Test]
        public void RealMode386_MovDsAx_YieldsBaseShift4AndLimit64K()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            // Reset leaves CS=FFFF:0000; put the code at the reset vector.
            cpu.Registers.AX = 0x1234;
            Splat(bus, 0x000FFFF0u, 0x8E, 0xD8);            // mov ds,ax
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.DS, Is.EqualTo((ushort)0x1234));
            Assert.That(cpu.Registers.State.DsBase, Is.EqualTo(0x00012340u));
            Assert.That(cpu.Registers.State.DsLimit, Is.EqualTo(0xFFFFu), "a fresh 386's real-mode limit is 64 KB");

            // And a data read goes through that base: mov al,[0002] → linear 0x12342.
            bus.Memory[0x00012342u] = 0x5A;
            Splat(bus, 0x000FFFF2u, 0xA0, 0x02, 0x00);      // mov al,[0002]
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void RealMode386_PokedSelector_FallsBackToShift4()
        {
            // The corpus harness and many unit tests write State.CS / State.DS
            // straight into the selector field (no loader, stale shadow). The
            // selector tag must make the 386 real-mode path treat that as a
            // plain selector << 4 address, not pair it with the stale base.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;          // shadow still says FFFF / 0xFFFF0
            cpu.Registers.DS = 0x2000;          // shadow still says 0000 / 0
            cpu.Registers.IP = 0x0100;
            Splat(bus, 0x00010100u, 0xA0, 0x08, 0x00);      // mov al,[0008]
            bus.Memory[0x00020008u] = 0x77;
            bus.Memory[0x00000008u] = 0x00;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AL, Is.EqualTo((byte)0x77), "poked DS=2000 must address 0x20008");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0103), "poked CS=1000 must fetch from 0x10100");
        }

        // ── (d) the 80286 does not change ────────────────────────────────

        [Test]
        public void RealMode286_FetchUsesSelectorShift4_IgnoresCachedBase()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0100;
            // Force a cached base that even carries a matching tag: the 286
            // path must not look at it (its real-mode address is CS << 4).
            cpu.Registers.State.CsBase = 0x000F0000u;
            cpu.Registers.State.CsShadowSelector = 0x1000;
            Splat(bus, 0x00010100u, 0xB8, 0x34, 0x12);      // mov ax,1234h at CS<<4
            Splat(bus, 0x000F0100u, 0xB8, 0xCD, 0xAB);      // decoy at the cached base

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AX, Is.EqualTo((ushort)0x1234), "286 real-mode fetch is CS << 4 + IP");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0103));

            // The 286 segmenter is not wired to the cache either.
            cpu.Segmenter.Translate(0x0100u, AccessKind.InstructionFetch, 0x1000,
                out uint pa, out _, out _);
            Assert.That(pa, Is.EqualTo(0x00010100u));
        }

        [Test]
        public void RealMode286_MovDsAx_ResetsLimitTo64K()
        {
            // Pre-386 parts keep the old rule: every real-mode load writes limit 0xFFFF.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            cpu.Registers.State.DsLimit = 0x12345678u;      // whatever was there
            cpu.Registers.AX = 0x1234;
            Splat(bus, 0x000FFFF0u, 0x8E, 0xD8);            // mov ds,ax
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.DsBase, Is.EqualTo(0x00012340u));
            Assert.That(cpu.Registers.State.DsLimit, Is.EqualTo(0xFFFFu));
        }
    }
}
