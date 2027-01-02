//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Common;

namespace RetroCore.CPU.Intelx86.Translation
{
    /// <summary>
    /// Central segment-register load path. Every
    /// segment-register write (MOV seg,r/m; POP seg; far CALL/JMP/RET;
    /// LDS/LES/LFS/LGS/LSS; INT/IRET; task switch) routes through
    /// <see cref="Load"/> so that the hidden shadow descriptor cached on
    /// <see cref="CpuState8086"/> (CsBase / CsLimit / CsAccess and the
    /// DS/ES/SS/FS/GS twins) stays consistent with the visible selector.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Real mode (CR0.PE = 0).</b> Each segment register has an implicit
    /// 64 KB read/write/execute data segment whose base is
    /// the selector shifted left 4. The shadow is populated with that base
    /// and a 0xFFFF byte limit (on the 80386+ the limit is KEPT — see
    /// <see cref="LoadRealMode"/>), and a synthetic access byte
    /// of 0x93 (Present, DPL=0, S=1, Data/RW/Accessed). The
    /// <c>ProtectedModeSegmenter</c> can then use the same hot-path code
    /// it uses for protected mode. The 80386+ real-mode address
    /// path reads the cached base too (<see cref="CpuState8086.RealModeBase"/>),
    /// which is what lets the base survive a CR0.PE clear as on silicon.
    /// </para>
    /// <para>
    /// <b>Protected mode (CR0.PE = 1).</b> The selector encodes
    /// <c>index(13) | TI(1) | RPL(2)</c>. <c>TI=0</c> selects the GDT at
    /// <see cref="CpuState8086.GdtrBase"/>; <c>TI=1</c> selects the
    /// current LDT at <see cref="CpuState8086.LdtrBase"/>. The 8-byte
    /// descriptor at the selected slot is parsed via
    /// <see cref="SegmentDescriptor.Parse(System.ReadOnlySpan{byte})"/>
    /// and the Base / Limit / Access fields populate the shadow.
    /// <see cref="Load"/> itself checks only that the selector lies inside its table
    /// (#GP with the selector as error code, otherwise). The privilege, type and present
    /// checks of an explicit data or stack segment load are in
    /// <see cref="LoadDataChecked"/>.
    /// </para>
    /// <para>
    /// <b>Null-selector handling.</b> Real silicon allows loading a null
    /// selector (index 0, TI=0) into DS / ES / FS / GS without faulting;
    /// the segment becomes unusable (any access raises #GP). The loader
    /// stores the null selector and zeroes the shadow, so the
    /// segmenter finds the present bit clear. Loading null into CS or SS
    /// in protected mode raises #GP(0).
    /// </para>
    /// </remarks>
    internal static class SegmentLoader
    {
        /// <summary>
        /// Real-mode synthetic descriptor: Present, DPL=0, S=1, Data,
        /// Writable, Accessed. The combination real silicon installs into
        /// the hidden register whenever a segment is loaded in real mode.
        /// </summary>
        internal const byte RealModeAccessByte = 0x93;

        /// <summary>
        /// Load a segment register by encoded index (0=ES, 1=CS, 2=SS,
        /// 3=DS, 4=FS, 5=GS). Updates the visible selector AND the hidden
        /// shadow descriptor cached on <see cref="CpuState8086"/>.
        /// Index 2 (SS) additionally sets the one-instruction interrupt
        /// inhibit per the 8086 errata (see
        /// <see cref="CpuState8086.InterruptInhibit"/>).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Load(ref CpuState8086 cpu, int segIndex, ushort selector)
        {
            // PE bit (bit 0 of CR0) selects real vs protected mode. Hot-path
            // branch is cheap because PE is overwhelmingly stable across
            // any run of instructions (typically set once at boot and
            // never cleared, or never set at all on DOS-style code).
            bool protectedMode = (cpu.CR0 & 0x1u) != 0;

            // In virtual-8086 mode the segment
            // bases are real-mode-style (base = selector << 4, limit 0xFFFF, no
            // descriptor lookup) even though PE = 1; the linear address is still
            // paged (80386 PRM section 15.1.2).
            if (!protectedMode || cpu.Vm)
            {
                LoadRealMode(ref cpu, segIndex, selector);
                return;
            }

            LoadProtectedMode(ref cpu, segIndex, selector);
        }

        /// <summary>
        /// Validating
        /// entry point for an EXPLICIT data / stack segment-register load
        /// (MOV Sreg, POP Sreg, LDS / LES / LFS / LGS / LSS). Enforces the
        /// protected-mode descriptor rules and raises #GP / #NP / #SS on a
        /// violation; on success it delegates to <see cref="Load"/>. Real mode
        /// passes straight through. CS far transfers, INT delivery, IRET and
        /// reset priming keep using the plain <see cref="Load"/> (they carry
        /// their own privilege handling), so this validation is scoped to the
        /// data/stack loads the 286 protection model actually checks.
        /// </summary>
        /// <remarks>
        /// Source: 80386 PRM, MOV, operation ("IF SS is loaded" and "IF DS, ES, FS,
        /// or GS is loaded"), and section 6.3.2. Rules:
        ///  - DS/ES/FS/GS: must be a data or readable-code descriptor; for a
        ///    non-conforming target <c>(RPL &gt; DPL) || (CPL &gt; DPL)</c> is #GP;
        ///    a not-present descriptor is #NP. A null selector loads an unusable
        ///    segment (no fault until use).
        ///  - SS: must be a writable data descriptor with <c>RPL == CPL == DPL</c>
        ///    else #GP; a not-present descriptor is #SS; a null selector is #GP(0).
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="segIndex">Segment register index (0=ES, 2=SS, 3=DS, 4=FS, 5=GS).</param>
        /// <param name="selector">The selector being loaded.</param>
        /// <exception cref="Cpu8086FaultException">
        /// #GP, #NP or #SS when the load breaks a rule. The fault is THROWN, not delivered
        /// here, so the rest of the instruction does not run (LDS and its kin must not write
        /// their register) and the step loop in Cpu8086.ExecuteOne puts EIP and ESP back to
        /// the start of the instruction before it delivers the fault. 80386 Programmer's
        /// Reference Manual (1986) section 9.1: a fault is reported "with the machine restored
        /// to a state that permits the instruction to be restarted"; section 9.8.11: the
        /// segment-not-present handler loads the segment and the instruction runs again.
        /// Until 2026-11-09 these faults were delivered from here with EIP already past the
        /// instruction, so Windows 3.11 loaded a segment for PROGMAN's mov es, dx and returned
        /// to the instruction AFTER it (tests SegmentLoadFaultRestartTests).
        /// </exception>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void LoadDataChecked(ref CpuState8086 cpu, int segIndex, ushort selector)
        {
            // Real mode and virtual-8086 mode — no descriptor rules (V86 loads
            // real-mode-style bases; Load() handles the Vm case).
            if (!cpu.Pmode || cpu.Vm)
            {
                Load(ref cpu, segIndex, selector);
                return;
            }

            ushort errSel = (ushort)(selector & 0xFFFC);

            // Null selector: SS null is #GP(0); a null data segment is legal
            // (loads as unusable — Load zeroes the shadow access byte).
            if ((selector & 0xFFFCu) == 0)
            {
                if (segIndex == 2)
                {
                    throw new Cpu8086FaultException(Instructions.Instructions.VectorGeneralProtection, 0, hasErrorCode: true);
                }
                Load(ref cpu, segIndex, selector);
                return;
            }

            // Descriptor-table range check.
            bool useLdt = (selector & 0x4u) != 0;
            uint tableBase = useLdt ? cpu.LdtrBase : cpu.GdtrBase;
            uint tableLimit = useLdt ? cpu.LdtrLimit : cpu.GdtrLimit;
            uint slotOffset = (uint)(selector & 0xFFF8);
            // Outside the table is #GP(selector) for SS too: "Selector index must be within
            // its descriptor table limits else #GP(selector)" (i486 PRM 1992, MOV, 486prm.txt
            // line 31023). Only a not-present SS segment is #SS (line 31027). Until 2026-11-10
            // an SS selector past the limit raised #SS (test386.asm test 0Bh, MOV SS,FFF8).
            if (slotOffset + 7u > tableLimit)
            {
                throw new Cpu8086FaultException(Instructions.Instructions.VectorGeneralProtection, errSel, hasErrorCode: true);
            }

            byte access = SystemMemory.ReadByte(ref cpu, tableBase + slotOffset + 5u);
            int rpl = selector & 0x3;
            int cpl = Instructions.Instructions.CurrentCpl(ref cpu);
            int dpl = (access >> 5) & 0x3;
            bool present = (access & 0x80) != 0;
            bool system = (access & 0x10) == 0;     // S=0 → system descriptor
            bool exec = (access & 0x08) != 0;       // executable (code) segment

            if (segIndex == 2)
            {
                // SS must be a writable data segment with RPL == CPL == DPL.
                bool writable = !exec && (access & 0x02) != 0;
                if (system || exec || !writable || rpl != cpl || dpl != cpl)
                {
                    throw new Cpu8086FaultException(Instructions.Instructions.VectorGeneralProtection, errSel, hasErrorCode: true);
                }
                if (!present)
                {
                    throw new Cpu8086FaultException(Instructions.Instructions.VectorStackFault, errSel, hasErrorCode: true);
                }
            }
            else
            {
                // DS/ES/FS/GS: data, or readable code. Privilege checked unless
                // the target is a conforming code segment.
                bool conforming = exec && (access & 0x04) != 0;
                bool readableCode = exec && (access & 0x02) != 0;
                if (system || (exec && !readableCode))
                {
                    throw new Cpu8086FaultException(Instructions.Instructions.VectorGeneralProtection, errSel, hasErrorCode: true);
                }
                if (!conforming && (rpl > dpl || cpl > dpl))
                {
                    throw new Cpu8086FaultException(Instructions.Instructions.VectorGeneralProtection, errSel, hasErrorCode: true);
                }
                if (!present)
                {
                    throw new Cpu8086FaultException(Instructions.Instructions.VectorSegmentNotPresent, errSel, hasErrorCode: true);
                }
            }

            // Validated — perform the actual load + shadow update.
            Load(ref cpu, segIndex, selector);
        }

        // ── SS and ESP across a stack switch ─────────────────────────────

        /// <summary>
        /// Take a copy of SS (the selector and the hidden part a load fills in: base, limit
        /// and access rights) and of ESP, before the processor switches to a more privileged
        /// stack.
        /// </summary>
        /// <remarks>
        /// <para>Used with <see cref="RestoreStack"/> by an interrupt and by a far CALL through
        /// a call gate that switch to the stack named in the TSS. If a push onto the new stack
        /// faults (a page that is not present, a limit), the fault must be reported with the
        /// stack the program had before the instruction. 80386 Programmer's Reference Manual
        /// (1986) §9.1 (page 153): a fault detected during an instruction "is reported with
        /// the machine restored to a state that permits the instruction to be restarted";
        /// Table 9-6 (pages 172-173) lists the page fault and the stack exception as
        /// restartable.</para>
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <returns>The copy.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static SavedStack SaveStack(ref CpuState8086 cpu)
        {
            return new SavedStack(cpu.SS, cpu.SsBase, cpu.SsLimit, cpu.SsAccess, cpu.SsShadowSelector, cpu.ESP);
        }

        /// <summary>
        /// Put SS (selector and hidden part) and ESP back to a copy taken by
        /// <see cref="SaveStack"/>. No descriptor is read and nothing is checked: the values
        /// are the ones the register held before.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="saved">The copy taken before the stack switch.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void RestoreStack(ref CpuState8086 cpu, in SavedStack saved)
        {
            cpu.SS = saved.Selector;
            cpu.SsBase = saved.Base;
            cpu.SsLimit = saved.Limit;
            cpu.SsAccess = saved.Access;
            cpu.SsShadowSelector = saved.ShadowSelector;
            cpu.ESP = saved.Esp;
        }

        // ── Real-mode shadow update ──────────────────────────────────────

        /// <summary>
        /// Real-mode (and virtual-8086) segment load: base = selector &lt;&lt; 4.
        /// </summary>
        /// <remarks>
        /// <para>
        /// What the load does to the LIMIT depends
        /// on the part. On the 80386 and later a real-mode load rewrites
        /// only the base (and the access byte); the cached limit is left
        /// alone. That is how "unreal mode" works on silicon: a data
        /// segment given a 4 GB limit in protected mode keeps that limit
        /// after PE is cleared, and keeps it through later real-mode
        /// reloads of the same register. Intel describes a real-mode load only
        /// as a new base (SDM Vol 3A §20.1.1). For system management mode, which
        /// forms addresses the same way, the SDM says it in full: the value is
        /// shifted left 4 bits and loaded into the base, and "the limits and
        /// attributes are not modified" (Vol 3C §34.5.1). In virtual-8086 mode
        /// the limit is forced to 64 KB: 0000FFFFH is the limit the SDM
        /// demands for a virtual-8086 guest (Vol 3C §26.3.1.2).
        /// </para>
        /// <para>
        /// The 8086 / 80186 / 80286 reset the limit to
        /// 0xFFFF on every load: the 286 cannot leave protected mode
        /// without a reset, so a real-mode load there can never see a
        /// non-64 KB limit, and the corpus numbers for those parts must
        /// stay byte-identical. The access byte is the real-mode synthetic
        /// 0x93 on every part — that also clears the D/B bit, matching
        /// the 16-bit default sizes of real mode (80386 PRM section 16.1)
        /// on a real-mode CS load.
        /// </para>
        /// <para>
        /// Each store also tags the shadow with the selector it came from
        /// (<see cref="CpuState8086.CsShadowSelector"/> and twins) so the
        /// 80386+ real-mode address path can tell a loader-written shadow
        /// from a selector poked into the register field by a test.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LoadRealMode(ref CpuState8086 cpu, int segIndex, ushort selector)
        {
            uint baseAddr = (uint)selector << 4;
            // 80386+ real mode keeps the cached limit (see the remarks);
            // every other case — pre-386 parts and virtual-8086 mode —
            // resets it to the 64 KB real-mode default.
            bool keepLimit = cpu.Level >= (byte)CpuLevel.Intel80386 && !cpu.Vm;
            switch (segIndex)
            {
                case 0:
                    cpu.ES = selector;
                    cpu.EsBase = baseAddr; cpu.EsAccess = RealModeAccessByte; cpu.EsShadowSelector = selector;
                    if (!keepLimit) cpu.EsLimit = 0xFFFFu;
                    break;
                case 1:
                    cpu.CS = selector;
                    cpu.CsBase = baseAddr; cpu.CsAccess = RealModeAccessByte; cpu.CsShadowSelector = selector;
                    if (!keepLimit) cpu.CsLimit = 0xFFFFu;
                    // Every CS shadow store refreshes the
                    // EIP wrap mask.
                    CpuState8086.RefreshEipMask(ref cpu);
                    break;
                case 2:
                    cpu.SS = selector;
                    cpu.SsBase = baseAddr; cpu.SsAccess = RealModeAccessByte; cpu.SsShadowSelector = selector;
                    if (!keepLimit) cpu.SsLimit = 0xFFFFu;
                    // No interrupt hold-off here: it belongs to MOV SS and POP SS, not to
                    // every SS load (LSS, far RET, IRET, task switch do not have it; i486
                    // PRM 1992, 486prm.txt lines 10087-10091).
                    break;
                case 3:
                    cpu.DS = selector;
                    cpu.DsBase = baseAddr; cpu.DsAccess = RealModeAccessByte; cpu.DsShadowSelector = selector;
                    if (!keepLimit) cpu.DsLimit = 0xFFFFu;
                    break;
                case 4:
                    cpu.FS = selector;
                    cpu.FsBase = baseAddr; cpu.FsAccess = RealModeAccessByte; cpu.FsShadowSelector = selector;
                    if (!keepLimit) cpu.FsLimit = 0xFFFFu;
                    break;
                case 5:
                    cpu.GS = selector;
                    cpu.GsBase = baseAddr; cpu.GsAccess = RealModeAccessByte; cpu.GsShadowSelector = selector;
                    if (!keepLimit) cpu.GsLimit = 0xFFFFu;
                    break;
                default:
                    Logger.Log(
                        $"[8086] SegmentLoader.Load: invalid segIndex {segIndex} (real-mode)",
                        Logger.LogLevel.CPU);
                    break;
            }
        }

        // ── Protected-mode descriptor walk ───────────────────────────────

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LoadProtectedMode(ref CpuState8086 cpu, int segIndex, ushort selector)
        {
            // Null selector handling per Intel SDM Vol 3A §3.4.2 / §3.5.
            // For DS/ES/FS/GS a null selector is legal; segment becomes
            // not-present. For CS/SS it is #GP(0), raised below.
            if ((selector & 0xFFFCu) == 0)
            {
                if (segIndex == 1 || segIndex == 2)
                {
                    // CS/SS null in PE mode is #GP(0).
                    Instructions.Instructions.RaiseFault(ref cpu,
                        Instructions.Instructions.VectorGeneralProtection,
                        errorCode: 0, hasErrorCode: true);
                    return;
                }
                StoreSelector(ref cpu, segIndex, selector);
                StoreShadow(ref cpu, segIndex, baseAddr: 0, limit: 0, access: 0);
                return;
            }

            // selector layout: index[15:3] | TI[2] | RPL[1:0]
            bool useLdt = (selector & 0x4u) != 0;
            uint tableBase = useLdt ? cpu.LdtrBase : cpu.GdtrBase;
            uint tableLimit = useLdt ? cpu.LdtrLimit : cpu.GdtrLimit;
            uint slotOffset = (uint)(selector & 0xFFF8);

            // Selector index must fit within the table. SDM says slotOffset
            // + 7 must be <= tableLimit (the limit is "size minus one"
            // expressed as a byte count). An out-of-range selector
            // raises #GP(selector).
            if (slotOffset + 7u > tableLimit)
            {
                // #GP with the selector as the error code, for SS as for every other segment
                // register (i486 PRM 1992, MOV, 486prm.txt line 31023; only a not-present SS
                // segment is #SS, line 31027).
                Instructions.Instructions.RaiseFault(ref cpu, Instructions.Instructions.VectorGeneralProtection,
                    errorCode: (ushort)(selector & 0xFFFC), hasErrorCode: true);
                return;
            }

            // Fetch the 8 descriptor bytes from the descriptor table. The
            // table base is a linear address: SystemMemory walks the page
            // tables when CR0.PG = 1 (and raises #PF when the page is absent).
            System.Span<byte> blob = stackalloc byte[8];
            uint addr = tableBase + slotOffset;
            for (int i = 0; i < 8; i++)
            {
                blob[i] = SystemMemory.ReadByte(ref cpu, addr + (uint)i);
            }
            SegmentDescriptor d = SegmentDescriptor.Parse(blob);

            // The accessed (A) bit, bit 0 of the access byte, is written back to the
            // descriptor in its table. 80386 Programmer's Reference Manual (1986) §5.1.1
            // (page 93): "Accessed bit: The processor sets this bit when the segment is
            // accessed; i.e., a selector for the descriptor is loaded into a segment register
            // or used by a selector test instruction." 80286 Programmer's Reference Manual
            // (1983), chapter 7 (page 7-12): "Whenever a segment descriptor is loaded into a
            // segment register, the accessed bit in the descriptor table is set to 1." 80386
            // manual §10.4.3 (page 177): the GDT and the LDTs "should reside in RAM, because
            // the processor modifies the accessed bit of descriptors."
            // Only code and data descriptors (S = 1) have an A bit. In a system descriptor
            // bit 0 is part of the type: setting it would turn an LDT (type 2) into a busy
            // 286 TSS (type 3), so those are left alone.
            // When the byte is written depends on the part. i486 Processor Programmer's
            // Reference Manual (1990) §13.1.2 (page 13-4): "Note that the 386 DX processor
            // always updates the Accessed bit, whether it is clear or not. The i486 processor
            // only updates the Accessed bit if it is not already set." The same in §5.2.3
            // (page 5-14) and §21.3.6 (page 21-5): "On the 386 processors, loading a segment
            // descriptor would always cause a locked read and write to set the Accessed bit of
            // the descriptor. On the i486 processor, the locked read and write occur only if
            // the bit is not already set." The 80286 manual (§11.1, page 11-1) describes a
            // read-modify-write on every access ("The reading of the access byte and the
            // restoration of it with the A-bit set is an indivisible operation"), so the 80286
            // is treated like the 80386. With paging on, the write sets the dirty bit of the
            // page that holds the table, which is how the difference shows.
            // The selector test instructions (LAR, LSL, VERR, VERW) are not covered here.
            // The hidden part of the segment register keeps the access byte as it was read; no
            // instruction reads the hidden part back, so the bit there cannot be seen.
            if ((d.AccessByte & 0x10) != 0
                && (cpu.Level < (byte)CpuLevel.Intel80486 || (d.AccessByte & 0x01) == 0))
            {
                SystemMemory.WriteByte(ref cpu, addr + 5u, (byte)(d.AccessByte | 0x01));
            }

            // On an 80286 the descriptor
            // base is 24-bit (byte 7 — base bits 24..31 — is reserved) and the
            // granularity (G) bit does not exist (a real 286 descriptor leaves
            // the flags nibble zero, so Parse performs no G expansion). Mask the
            // base to 24 bits so a stray byte-7 value cannot leak a 32-bit base
            // onto a 286. The 80386+ keep the full 32-bit base: the 80386 uses the
            // last word of every descriptor, which the 80286 leaves reserved
            // (80386 PRM section 13.3.2).
            uint shadowBase = d.Base;
            if (cpu.Level < (byte)CpuLevel.Intel80386)
            {
                shadowBase &= 0x00FFFFFFu;
            }

            StoreSelector(ref cpu, segIndex, selector);
            StoreShadow(ref cpu, segIndex, shadowBase, d.Limit, d.PackAccess());

            // No interrupt hold-off here: it belongs to MOV SS and POP SS, not to every
            // SS load (LSS, far RET, IRET, task switch do not have it; i486 PRM 1992,
            // 486prm.txt lines 10087-10091). Until 2026-11-09 every SS load set it.
        }

        /// <summary>
        /// Puts a selector into a segment register with no descriptor behind it: base 0, limit 0, access 0.
        /// </summary>
        /// <param name="cpu">
        /// CPU state.
        /// </param>
        /// <param name="segIndex">
        /// 0 ES, 1 CS, 2 SS, 3 DS, 4 FS, 5 GS.
        /// </param>
        /// <param name="selector">
        /// The selector to store.
        /// </param>
        /// <remarks>
        /// For a task switch, which puts all the selectors of the new task into the registers before it checks
        /// any of them: "During a task switch, the processor first loads all the segment registers, then checks
        /// their contents for validity" (Intel 386 DX Programmer's Reference Manual, 1990, section 9.9.11, page
        /// 9-18). A register whose check has not been passed must not keep the descriptor of the old task; what
        /// a real processor holds there is not described, so the register is left with nothing, and every use
        /// of it fails its limit check.
        /// </remarks>
        internal static void StoreUnchecked(ref CpuState8086 cpu, int segIndex, ushort selector)
        {
            StoreSelector(ref cpu, segIndex, selector);
            StoreShadow(ref cpu, segIndex, baseAddr: 0, limit: 0, access: 0);
        }

        // ── Helpers ──────────────────────────────────────────────────────

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StoreSelector(ref CpuState8086 cpu, int segIndex, ushort selector)
        {
            switch (segIndex)
            {
                case 0: cpu.ES = selector; break;
                case 1: cpu.CS = selector; break;
                case 2: cpu.SS = selector; break;
                case 3: cpu.DS = selector; break;
                case 4: cpu.FS = selector; break;
                case 5: cpu.GS = selector; break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StoreShadow(ref CpuState8086 cpu, int segIndex, uint baseAddr, uint limit, ushort access)
        {
            // Tag the shadow with the selector it was loaded from
            // (the visible selector was stored by StoreSelector just before)
            // so a later real-mode access on an 80386+ can trust the cached
            // base after CR0.PE is cleared. See CpuState8086.CsShadowSelector.
            switch (segIndex)
            {
                case 0: cpu.EsBase = baseAddr; cpu.EsLimit = limit; cpu.EsAccess = access; cpu.EsShadowSelector = cpu.ES; break;
                case 1:
                    cpu.CsBase = baseAddr; cpu.CsLimit = limit; cpu.CsAccess = access; cpu.CsShadowSelector = cpu.CS;
                    // Refresh the EIP wrap mask from the new
                    // CS descriptor's D bit.
                    CpuState8086.RefreshEipMask(ref cpu);
                    break;
                case 2: cpu.SsBase = baseAddr; cpu.SsLimit = limit; cpu.SsAccess = access; cpu.SsShadowSelector = cpu.SS; break;
                case 3: cpu.DsBase = baseAddr; cpu.DsLimit = limit; cpu.DsAccess = access; cpu.DsShadowSelector = cpu.DS; break;
                case 4: cpu.FsBase = baseAddr; cpu.FsLimit = limit; cpu.FsAccess = access; cpu.FsShadowSelector = cpu.FS; break;
                case 5: cpu.GsBase = baseAddr; cpu.GsLimit = limit; cpu.GsAccess = access; cpu.GsShadowSelector = cpu.GS; break;
            }
        }

        private static string SegName(int segIndex) => segIndex switch
        {
            0 => "ES", 1 => "CS", 2 => "SS", 3 => "DS", 4 => "FS", 5 => "GS", _ => "??",
        };

        // ── Nested types ─────────────────────────────────────────────────

        /// <summary>
        /// A copy of SS and ESP taken by <see cref="SaveStack"/>.
        /// </summary>
        internal readonly struct SavedStack
        {
            /// <summary>
            /// Make a copy.
            /// </summary>
            /// <param name="selector">The SS selector.</param>
            /// <param name="baseAddr">The SS base from the hidden part.</param>
            /// <param name="limit">The SS limit from the hidden part.</param>
            /// <param name="access">The SS access rights from the hidden part.</param>
            /// <param name="shadowSelector">The selector the hidden part was loaded from.</param>
            /// <param name="esp">ESP.</param>
            public SavedStack(ushort selector, uint baseAddr, uint limit, ushort access, ushort shadowSelector, uint esp)
            {
                Selector = selector;
                Base = baseAddr;
                Limit = limit;
                Access = access;
                ShadowSelector = shadowSelector;
                Esp = esp;
            }

            /// <summary>
            /// The SS selector.
            /// </summary>
            public ushort Selector { get; }

            /// <summary>
            /// The SS base.
            /// </summary>
            public uint Base { get; }

            /// <summary>
            /// The SS limit.
            /// </summary>
            public uint Limit { get; }

            /// <summary>
            /// The SS access rights.
            /// </summary>
            public ushort Access { get; }

            /// <summary>
            /// The selector the hidden part of SS was loaded from.
            /// </summary>
            public ushort ShadowSelector { get; }

            /// <summary>
            /// ESP.
            /// </summary>
            public uint Esp { get; }
        }
    }
}
