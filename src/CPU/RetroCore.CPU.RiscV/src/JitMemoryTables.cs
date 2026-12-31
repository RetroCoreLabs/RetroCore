//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol II: "Physical Memory Protection" (an access must be
//   wholly inside the entry that matches it), "Memory Privilege in mstatus Register" (MPRV, MPP,
//   SUM, MXR), "Supervisor Memory-Management Fence Instruction" (cached translations may be kept
//   until SFENCE.VMA), and the Sdtrig load and store triggers.
//

using System;
using RetroCore.SystemBus;
using RetroCore.NativeCode;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// The JIT's inline page tables for one hart: for each mode the hart runs in, one for loads, one
    /// for stores and one for fetches, each mapping a virtual page to where it lies in the RAM array
    /// (the JIT plan, steps J5, J6 and J7).
    /// </summary>
    /// <remarks>
    /// <para>
    /// An entry is written only after a load or store the hart made itself, straight in the RAM
    /// array, and only when every access of that kind anywhere in the 4 KiB page would also go
    /// straight to the array with no other check: the translation came from the hart's
    /// <see cref="TranslationCache"/> (or there is none: paging off, or M-mode), PMP gives the
    /// whole page the same answer and that answer allows the access, the whole page lies in the
    /// RAM window, and no load or store trigger is armed. A store entry is written only after a
    /// store, so the walk has set D. A fetch entry is written only where the hart is about to enter
    /// generated code for a PC in the page (<see cref="NoteFetch"/>), so <c>CodeAddress</c> would
    /// answer yes for every PC in it; generated code uses it to go on into a block in that page.
    /// </para>
    /// <para>
    /// What the entries depend on, and what empties them:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>the privilege, mstatus.SUM, MXR, MPRV and MPP (the mode): each mode has
    ///   tables of its own (<see cref="LoadsFor"/>, <see cref="StoresFor"/>,
    ///   <see cref="FetchesFor"/>), filled only while the
    ///   hart is in that mode and read only by blocks made for it, whose key holds the same bits, so
    ///   a mode change empties nothing;</description></item>
    ///   <item><description>satp, the armed load and store triggers, and the RAM window: kept with
    ///   the tables, compared on every fill and every block entry (<see cref="Current"/>), and every
    ///   mode's tables emptied when any differs;</description></item>
    ///   <item><description>the translations: the hart's cache empties a page here when it forgets
    ///   one (SFENCE.VMA with an address) and everything when it is flushed (SFENCE.VMA without
    ///   one, a satp write, reset);</description></item>
    ///   <item><description>PMP: a PMP write empties everything.</description></item>
    /// </list>
    /// <para>
    /// One pair for every mode instead of one emptied at every mode change: measured 2026-11-01 on
    /// the first 8 billion instructions of the Debian desktop boot, the one pair was emptied 1.12
    /// million times (487,000 for a privilege change, 647,000 for SUM, MXR, MPRV or MPP, 1,057 for
    /// satp), and a load or store whose page was not in the table ended 33.4 million of the 191.5
    /// million calls to generated code.
    /// </para>
    /// <para>
    /// The tables may hold a translation the hart's own cache has since dropped to make room.
    /// The spec lets a hart keep any translation until SFENCE.VMA, so this is a bigger cache, not a
    /// different answer, while the guest fences after changing a page table.
    /// </para>
    /// </remarks>
    internal sealed class JitMemoryTables : IDisposable
    {
        // A mode's loads at Kinds * ModeIndex, its stores one after, its fetches two after; made
        // when first asked for.
        private readonly JitPageTable?[] _tables = new JitPageTable?[Kinds * Modes];

        // What the entries were made under; see Current.
        private ulong _satp;
        private byte _triggers;
        private byte[]? _ram;
        private uint _ramStart;

        /// <summary>
        /// Entries per table.
        /// </summary>
        /// <remarks>
        /// 8192 was tried and measured 2026-11-02 over 40 billion desktop-boot instructions: the
        /// returns from generated code at a load or store whose slot held another page fell from
        /// 12.2 million to 1.1 million, and the calls to generated code from 181 to 148 million,
        /// but the process CPU time did not change (170 and 175 s against 169 s, at the same
        /// machine load): such an exit costs too little to show.
        /// </remarks>
        public const int Slots = 1024;

        // How many modes there can be: the privilege (2 bits), SUM, MXR, MPRV and MPP (2 bits).
        private const int Modes = 128;

        // The kinds of table each mode has, and their places among its tables.
        private const int Kinds = 3;
        private const int LoadKind = 0;
        private const int StoreKind = 1;
        private const int FetchKind = 2;

        // The mstatus bits that change where a load or store goes or whether it is allowed. The
        // privilege goes in bits 1:0, which none of these use.
        private const uint ModeBits = CSRFile.MSTATUS_SUM | CSRFile.MSTATUS_MXR | CSRFile.MSTATUS_MPRV | CSRFile.MSTATUS_MPP;

        private const int PageShift = 12;
        private const int PageBytes = 1 << PageShift;

        /// <summary>
        /// No tables yet; each mode's are made when first asked for.
        /// </summary>
        public JitMemoryTables()
        {
        }

        /// <summary>
        /// The table the loads of a block made under <paramref name="context"/> look pages up in.
        /// </summary>
        /// <param name="context">
        /// The block's mode word: the privilege in bits 1:0 and mstatus's bits above, of which
        /// SUM, MXR, MPRV and MPP pick the table.
        /// </param>
        /// <returns>The table; its address stays the same until <see cref="Dispose"/>.</returns>
        public JitPageTable LoadsFor(ulong context) => Table(ModeIndex((uint)context), LoadKind);

        /// <summary>
        /// The table the stores of a block made under <paramref name="context"/> look pages up in.
        /// </summary>
        /// <param name="context">
        /// The block's mode word, as for <see cref="LoadsFor"/>.
        /// </param>
        /// <returns>The table; its address stays the same until <see cref="Dispose"/>.</returns>
        public JitPageTable StoresFor(ulong context) => Table(ModeIndex((uint)context), StoreKind);

        /// <summary>
        /// The table a block made under <paramref name="context"/> looks up the page of a block in
        /// another page it goes on into.
        /// </summary>
        /// <param name="context">
        /// The block's mode word, as for <see cref="LoadsFor"/>.
        /// </param>
        /// <returns>The table; its address stays the same until <see cref="Dispose"/>.</returns>
        public JitPageTable FetchesFor(ulong context) => Table(ModeIndex((uint)context), FetchKind);

        /// <summary>
        /// Empties every mode's tables when what the hart's loads and stores depend on, other than
        /// the mode, is not what the entries were made under, and keeps the new state.
        /// </summary>
        /// <param name="s">
        /// The hart.
        /// </param>
        /// <param name="ram">
        /// The RAM array the caller uses.
        /// </param>
        /// <param name="ramStart">
        /// The address of its first byte.
        /// </param>
        /// <returns>
        /// True when entries may be written now: no load or store trigger is armed.
        /// </returns>
        public bool Current(ref CpuStateRiscV s, byte[] ram, uint ramStart)
        {
            CSRFile csrs = s.Csrs;
            byte triggers = (byte)(csrs.TriggerArm & (CSRFile.MCONTROL_LOAD | CSRFile.MCONTROL_STORE));
            if (csrs.Satp != _satp || triggers != _triggers || !ReferenceEquals(ram, _ram) || ramStart != _ramStart)
            {
                ForgetAll();
                _satp = csrs.Satp;
                _triggers = triggers;
                _ram = ram;
                _ramStart = ramStart;
            }
            return triggers == 0;
        }

        /// <summary>
        /// Called after a load the hart made straight in the RAM array.
        /// </summary>
        /// <param name="s">
        /// The hart.
        /// </param>
        /// <param name="vaddr">
        /// The load's virtual address.
        /// </param>
        /// <param name="address">
        /// Its physical address.
        /// </param>
        /// <param name="priv">
        /// The load's privilege (MPP while MPRV is set).
        /// </param>
        public void NoteLoad(ref CpuStateRiscV s, ulong vaddr, uint address, byte priv)
            => Note(ref s, LoadKind, vaddr, address, priv, CSRFile.PMP_R);

        /// <summary>
        /// Called after a store the hart made straight in the RAM array.
        /// </summary>
        /// <param name="s">
        /// The hart.
        /// </param>
        /// <param name="vaddr">
        /// The store's virtual address.
        /// </param>
        /// <param name="address">
        /// Its physical address.
        /// </param>
        /// <param name="priv">
        /// The store's privilege (MPP while MPRV is set).
        /// </param>
        public void NoteStore(ref CpuStateRiscV s, ulong vaddr, uint address, byte priv)
            => Note(ref s, StoreKind, vaddr, address, priv, CSRFile.PMP_W);

        /// <summary>
        /// Called where the hart is about to call generated code for <paramref name="pc"/>, after
        /// <see cref="Current"/>: the fetch, PMP and RAM checks the hart makes before entering
        /// generated code (<c>CodeAddress</c>) have passed for <paramref name="pc"/>, and they
        /// answer for its whole page. Notes the page for the hart's mode when the whole page lies
        /// in the RAM array.
        /// </summary>
        /// <param name="s">
        /// The hart.
        /// </param>
        /// <param name="pc">
        /// The PC.
        /// </param>
        /// <param name="page">
        /// The offset in the RAM array of the first byte of <paramref name="pc"/>'s page, or -1 when
        /// the page is not wholly in it.
        /// </param>
        public void NoteFetch(ref CpuStateRiscV s, ulong pc, int page)
        {
            if (page < 0) return;
            JitPageTable table = Table(ModeIndex((s.Csrs.Mstatus & ModeBits) | s.PrivMode), FetchKind);
            if (table.TryFind(pc >> PageShift, out ulong have) && have == (ulong)page) return;
            table.Fill(pc >> PageShift, (ulong)page);
        }

        /// <summary>
        /// Empties the entry of one virtual page in every mode's tables.
        /// </summary>
        /// <param name="vpn">
        /// The virtual page number.
        /// </param>
        public void Forget(ulong vpn)
        {
            for (int i = 0; i < _tables.Length; i++) _tables[i]?.Forget(vpn);
        }

        /// <summary>
        /// Empties every mode's tables.
        /// </summary>
        public void ForgetAll()
        {
            for (int i = 0; i < _tables.Length; i++) _tables[i]?.Clear();
        }

        /// <summary>
        /// Frees every table.
        /// </summary>
        public void Dispose()
        {
            for (int i = 0; i < _tables.Length; i++)
            {
                _tables[i]?.Dispose();
                _tables[i] = null;
            }
        }

        // Which mode's tables a mode word picks: the privilege, SUM, MXR, MPRV and MPP packed into
        // 7 bits. The word is mstatus's bits with the privilege in bits 1:0, as the hart's block
        // key and Note build it.
        private static int ModeIndex(uint mode)
        {
            uint sum = (mode & CSRFile.MSTATUS_SUM) != 0 ? 1u : 0u;
            uint mxr = (mode & CSRFile.MSTATUS_MXR) != 0 ? 1u : 0u;
            uint mprv = (mode & CSRFile.MSTATUS_MPRV) != 0 ? 1u : 0u;
            uint mpp = (mode & CSRFile.MSTATUS_MPP) >> CSRFile.MSTATUS_MPP_SHIFT;
            return (int)((mode & 3u) | sum << 2 | mxr << 3 | mprv << 4 | mpp << 5);
        }

        // A mode's table of one kind, made the first time it is asked for.
        private JitPageTable Table(int mode, int kind)
        {
            ref JitPageTable? table = ref _tables[Kinds * mode + kind];
            table ??= new JitPageTable(Slots);
            return table;
        }

        // Writes the page's entry when every access of this kind in the page would go straight
        // to the array: see the remarks on the class.
        //
        // The page is almost always there already with the same RAM offset (measured 2026-11-01:
        // 80.0 million of 80.6 million notes in the first 2 billion desktop-boot instructions), and
        // then there is nothing to write, so that is checked first. Returning without Current is
        // safe: nothing is written, and every block entry calls Current before generated code
        // reads the tables, so an entry the hart's mode or address space no longer allows is
        // still emptied before it is used.
        //
        // The table is the one for the hart's mode, which the blocks entered in this mode read.
        private void Note(ref CpuStateRiscV s, int kind, ulong vaddr, uint address, byte priv, byte permission)
        {
            JitPageTable table = Table(ModeIndex((s.Csrs.Mstatus & ModeBits) | s.PrivMode), kind);
            DirectMemoryWindow? held = s.DirectRam;
            if (held != null && table.TryFind(vaddr >> PageShift, out ulong have) && have == (ulong)(((address >> PageShift) << PageShift) - held.Start)) return;
            // Taken once: a debugger that starts to watch may close the window at any moment. No array means that
            // somebody watches, and then no generated code runs that could use the entry.
            byte[]? ram = held?.Data;
            if (ram == null) return;
            uint ramStart = held!.Start;
            if (!Current(ref s, ram, ramStart)) return;
            CSRFile csrs = s.Csrs;
            uint page = address >> PageShift;
            if ((priv != CpuStateRiscV.PRIV_M || csrs.PmpLocksMachine) && !csrs.PmpPageAllows(page, priv, permission)) return;
            uint at = (page << PageShift) - ramStart;
            if (ram.Length < PageBytes || at > (uint)(ram.Length - PageBytes)) return;
            table.Fill(vaddr >> PageShift, at);
        }
    }
}
