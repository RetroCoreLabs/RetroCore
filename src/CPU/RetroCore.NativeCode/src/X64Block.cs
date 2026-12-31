//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Microsoft x64 calling convention and System V AMD64 ABI: the first two integer arguments in
//   rcx and rdx (Windows) or rdi and rsi (Linux), the result in rax; under both, rax, rcx, rdx and
//   r8 to r11 may be changed by the callee, so a block that uses only those saves nothing.
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.NativeCode
{
    /// <summary>
    /// One block of generated code being written: the calling convention, the step budget and the
    /// exits, shared by every CPU's translator. The translator writes the guest instructions in
    /// between with <see cref="Asm"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The block is called as described on <see cref="X64Code"/>: state in
    /// <see cref="X64Code.FirstArgument"/>, budget in <see cref="X64Code.SecondArgument"/>, the count of guest instructions run returned in rax, the guest PC left in the state.
    /// <see cref="Begin"/> moves them to the registers the block keeps them in for its whole run:
    /// </para>
    /// <list type="bullet">
    ///   <item><description><see cref="State"/> (r10): the CPU's state struct;</description></item>
    ///   <item><description><see cref="Count"/> (r11): guest instructions run so far;</description></item>
    ///   <item><description><see cref="Budget"/> (r9): the most it may run.</description></item>
    /// </list>
    /// <para>
    /// rax, rcx, rdx and r8 are the translator's to use; none of them holds anything across a
    /// guest instruction.
    /// </para>
    /// <para>
    /// Exact steps: the guest code is cut into segments, each starting at a <see cref="Head"/> (the
    /// block's start, every place a jump inside the block lands, every instruction after a
    /// branch) and running to the next control instruction or head. No guest instruction in a
    /// segment can leave it early, so the head counts the whole segment at once, or, when that
    /// would pass the budget, leaves before its first instruction with PC pointing at it. The CPU
    /// then runs those instructions its own way. A block never runs more than its budget and
    /// always reports exactly what it ran.
    /// </para>
    /// <para>
    /// Chaining: a block made with a <see cref="JitBlockCache"/> may leave for a guest PC through
    /// <see cref="ChainTo"/> instead of <see cref="ExitTo"/>. It then looks that PC's entry up in
    /// the cache and, when the entry holds the PC under the block's own two key words and has a
    /// <see cref="JitBlock.ChainEntry"/>, jumps there with the state, count and budget still in
    /// their registers, so one call runs both blocks. The chain entry (<see cref="ChainEntry"/>)
    /// makes the checks the CPU would make before calling the block, and leaves with nothing run
    /// when one fails.
    /// </para>
    /// <para>
    /// With a fetch table (<see cref="UseFetchTable"/>) a block may also go on into a block in
    /// another guest page, for a PC known when the block is made (<see cref="ChainToPage"/>) or
    /// only at run time (<see cref="ChainIndirect"/>): the target's page must be in the table,
    /// and its host address becomes the page the chain entries compare their guest bytes in.
    /// </para>
    /// </remarks>
    public sealed class X64Block
    {
        private readonly X64Assembler _asm;
        private readonly int _pcOffset;
        private readonly List<X64Label> _exitLabels = new List<X64Label>();
        private readonly List<ulong> _exitPcs = new List<ulong>();
        private readonly List<int> _exitNotRun = new List<int>();
        private readonly JitBlockCache? _chainCache;
        private readonly ulong _chainContext;
        private readonly ulong _chainAddressSpace;
        private readonly List<X64Label> _chainLabels = new List<X64Label>();
        private readonly List<ulong> _chainPcs = new List<ulong>();
        private readonly List<bool> _chainOtherPage = new List<bool>();
        private JitPageTable? _fetches;
        private int _fetchRamBaseOffset;
        private int _fetchPageOffset;
        private X64Label _chainEntry;
        private X64Label _chainBody;
        private ulong _chainEntryPc;
        private byte[]? _chainGuest;
        private int _chainPageOffset;
        private int _chainStopOffset;
        private int _chainCountOffset;
        private int _siteOffset = -1;
        private int _leaveOffset = -1;
        private int _notRunOffset = -1;
        private readonly List<X64Label> _siteLabels = new List<X64Label>();
        private readonly List<X64Label> _siteEnds = new List<X64Label>();
        private int[] _siteStarts = Array.Empty<int>();
        private int[] _siteNumbers = Array.Empty<int>();

        // The value a patch site stores until FillSites writes its own offset in: a placeholder
        // that is no site's offset, and keeps the store's 32-bit immediate form.
        private const int SitePlaceholder = 0x7FFFFFFF;

        /// <summary>
        /// The register holding the CPU's state struct.
        /// </summary>
        public static readonly X64Reg64 State = r10;

        /// <summary>
        /// The register holding the guest instructions run so far.
        /// </summary>
        public static readonly X64Reg64 Count = r11;

        /// <summary>
        /// The register holding the most guest instructions the block may run.
        /// </summary>
        public static readonly X64Reg64 Budget = r9;

        /// <summary>
        /// A block that leaves the guest PC at <paramref name="pcOffset"/> in the state struct.
        /// </summary>
        /// <param name="pcOffset">
        /// Byte offset of the 64-bit guest PC in the state struct.
        /// </param>
        public X64Block(int pcOffset)
        {
            _asm = new X64Assembler();
            _pcOffset = pcOffset;
        }

        /// <summary>
        /// A block that leaves the guest PC at <paramref name="pcOffset"/> in the state struct and
        /// may jump on into the blocks of <paramref name="chain"/> made under the same two key words.
        /// </summary>
        /// <param name="pcOffset">
        /// Byte offset of the 64-bit guest PC in the state struct.
        /// </param>
        /// <param name="chain">
        /// The cache whose entries <see cref="ChainTo"/> looks up; null for a block that never chains.
        /// </param>
        /// <param name="context">The CPU's mode word the block is made under.</param>
        /// <param name="addressSpace">The CPU's address-space word the block is made under.</param>
        public X64Block(int pcOffset, JitBlockCache? chain, ulong context, ulong addressSpace)
            : this(pcOffset, chain, context, addressSpace, new X64Assembler())
        {
        }

        /// <summary>
        /// Like <see cref="X64Block(int, JitBlockCache?, ulong, ulong)"/>, written with
        /// <paramref name="assembler"/>, which is emptied first: a translator that makes block after
        /// block passes the same one, so its instruction list keeps the room it grew to instead of
        /// growing again, for every block.
        /// </summary>
        /// <param name="pcOffset">
        /// Byte offset of the 64-bit guest PC in the state struct.
        /// </param>
        /// <param name="chain">
        /// The cache whose entries <see cref="ChainTo"/> looks up; null for a block that never chains.
        /// </param>
        /// <param name="context">The CPU's mode word the block is made under.</param>
        /// <param name="addressSpace">The CPU's address-space word the block is made under.</param>
        /// <param name="assembler">
        /// An assembler; whatever it holds is thrown away. Only one block may use it at a time.
        /// </param>
        public X64Block(int pcOffset, JitBlockCache? chain, ulong context, ulong addressSpace, X64Assembler assembler)
        {
            assembler.Reset();
            _asm = assembler;
            _pcOffset = pcOffset;
            _chainCache = chain;
            _chainContext = context;
            _chainAddressSpace = addressSpace;
        }

        /// <summary>
        /// The assembler the translator writes guest instructions with.
        /// </summary>
        public X64Assembler Asm => _asm;

        /// <summary>
        /// The block's start: the arguments to the registers the block keeps them in, and no
        /// instruction run yet.
        /// </summary>
        public void Begin()
        {
            _asm.mov(State, X64Code.FirstArgument);
            _asm.mov(Budget, X64Code.SecondArgument);
            _asm.xor(Count, Count);
        }

        /// <summary>
        /// A segment of <paramref name="instructions"/> guest instructions starts here, at guest
        /// <paramref name="pc"/>: counts them all, or leaves with PC at <paramref name="pc"/> when
        /// that would pass the budget.
        /// </summary>
        /// <param name="label">
        /// The label jumps to this segment use; placed here.
        /// </param>
        /// <param name="pc">
        /// The guest PC of the segment's first instruction.
        /// </param>
        /// <param name="instructions">
        /// How many guest instructions the segment holds; at least 1.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="instructions"/> is less than 1.
        /// </exception>
        /// <param name="loop">
        /// True when a jump from further on in the block comes here. With <see cref="UseLeaveByte"/> the segment then
        /// leaves with PC at <paramref name="pc"/> while that byte is not 0, so that a loop ends when the CPU is
        /// wanted elsewhere.
        /// </param>
        public void Head(ref X64Label label, ulong pc, int instructions, bool loop = false)
        {
            if (instructions < 1) throw new ArgumentOutOfRangeException(nameof(instructions), instructions, "a segment holds at least one instruction");
            _asm.Label(ref label);
            if (loop && _leaveOffset >= 0)
            {
                _asm.cmp(__byte_ptr[State + _leaveOffset], 0);
                _asm.jne(ExitTo(pc));
            }
            _asm.lea(r8, __[Count + instructions]);
            _asm.cmp(r8, Budget);
            _asm.ja(ExitTo(pc));
            _asm.mov(Count, r8);
        }

        /// <summary>
        /// Lets loops inside the block end when the CPU is wanted elsewhere: see <see cref="Head"/>. Call it before
        /// the first head.
        /// </summary>
        /// <param name="leaveOffset">
        /// Byte offset in the state of a byte that is not 0 while generated code has to leave. Another thread may
        /// write it.
        /// </param>
        public void UseLeaveByte(int leaveOffset)
        {
            _leaveOffset = leaveOffset;
        }

        /// <summary>
        /// Lets every exit in the middle of a segment (<see cref="ExitTo"/> with instructions that did not run) store how
        /// many they were, for a CPU that has noted the whole segment (<see cref="X64InstructionNotes"/>) and has to take
        /// them back. Any other exit stores nothing, so the CPU sets the number to 0 before each call.
        /// </summary>
        /// <param name="notRunOffset">
        /// Byte offset in the state of the 32-bit number.
        /// </param>
        public void UseNotRunCount(int notRunOffset)
        {
            _notRunOffset = notRunOffset;
        }

        /// <summary>
        /// A label that leaves the block with the guest PC set to <paramref name="pc"/>; its code is
        /// written by <see cref="Finish()"/>.
        /// </summary>
        /// <param name="pc">
        /// The guest PC to leave with.
        /// </param>
        /// <param name="notRun">
        /// How many of the instructions the current segment's head counted did not run: 0 at the
        /// segment's end; for a leave before instruction k of a segment of n, n - k. The exit takes
        /// them off the count, so the count is exact.
        /// </param>
        /// <returns>
        /// The label to jump to.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="notRun"/> is negative.
        /// </exception>
        public X64Label ExitTo(ulong pc, int notRun = 0)
        {
            if (notRun < 0) throw new ArgumentOutOfRangeException(nameof(notRun), notRun, "cannot be negative");
            X64Label exit = _asm.CreateLabel();
            _exitLabels.Add(exit);
            _exitPcs.Add(pc);
            _exitNotRun.Add(notRun);
            return exit;
        }

        /// <summary>
        /// A label that goes on to the block for guest <paramref name="pc"/> in the same call when
        /// the cache has one with a chain entry under this block's two key words, and otherwise
        /// leaves the block with the guest PC set to <paramref name="pc"/>, as
        /// <see cref="ExitTo"/> does. Its code is written by <see cref="Finish()"/>.
        /// </summary>
        /// <param name="pc">
        /// The guest PC to go on at; the CPU must allow the block there to be entered without its
        /// own checks, which the chain entry makes instead (see <see cref="ChainEntry"/>).
        /// </param>
        /// <returns>
        /// The label to jump to, at a segment's end (every instruction the head counted ran).
        /// </returns>
        public X64Label ChainTo(ulong pc)
        {
            if (_chainCache == null) return ExitTo(pc);
            X64Label chain = _asm.CreateLabel();
            _chainLabels.Add(chain);
            _chainPcs.Add(pc);
            _chainOtherPage.Add(false);
            return chain;
        }

        /// <summary>
        /// Lets the block go on into blocks in other 4 KiB guest pages (<see cref="ChainToPage"/>,
        /// <see cref="ChainIndirect"/>): before it jumps, it looks the target's page up in
        /// <paramref name="fetches"/> and writes the page's host address where
        /// <see cref="ChainEntry"/>'s <c>pageOffset</c> says, so the target's chain entry compares
        /// its guest bytes in that page.
        /// </summary>
        /// <param name="fetches">
        /// The pages code may be run from with no other check than a block's own chain entry, by
        /// guest page number, each holding its offset in the RAM array; the CPU fills it only where
        /// it would itself enter generated code for any PC in the page.
        /// </param>
        /// <param name="ramBaseOffset">
        /// Byte offset in the state of the host address of the RAM array the offsets count from.
        /// </param>
        /// <param name="pageOffset">
        /// Byte offset in the state of the host address of the 4 KiB guest page being run, the one
        /// the chain entries read.
        /// </param>
        public void UseFetchTable(JitPageTable fetches, int ramBaseOffset, int pageOffset)
        {
            _fetches = fetches;
            _fetchRamBaseOffset = ramBaseOffset;
            _fetchPageOffset = pageOffset;
        }

        /// <summary>
        /// Makes every <see cref="ChainTo"/> and <see cref="ChainToPage"/> exit a patch site in
        /// place of a cache lookup: the exit stores where its site is (its offset from the code
        /// pages' first byte, written in by <see cref="FillSites"/>) at <paramref name="siteOffset"/>
        /// in the state and leaves with the guest PC at its target. The CPU, having found the
        /// block there, may write a direct jump to that block's chain entry over the site
        /// (<see cref="JumpTo"/>), so later runs go straight on. A <see cref="ChainToPage"/> exit
        /// still looks its page up first, every time, and leaves without storing when the page is
        /// not in the fetch table.
        /// </summary>
        /// <remarks>
        /// Such a jump never has to be undone while the code pages hold it: the target's code
        /// depends only on its PC, its guest bytes and the mode word, and its chain entry checks
        /// the bytes, the stop byte and the page on every entry; code pages are only emptied all
        /// at once. The CPU must patch only for a target made under this block's two key words.
        /// </remarks>
        /// <param name="siteOffset">Byte offset in the state of a 32-bit site offset.</param>
        public void UseExitSites(int siteOffset)
        {
            _siteOffset = siteOffset;
        }

        /// <summary>
        /// How many patch sites the block's code holds (<see cref="UseExitSites"/>); valid after
        /// <see cref="Finish(out int)"/>.
        /// </summary>
        public int SiteCount => _siteStarts.Length;

        /// <summary>
        /// Writes each patch site's own offset from <paramref name="pagesStart"/> into the
        /// block's code, for the code to run at <paramref name="at"/>: call it after
        /// <see cref="Finish(out int)"/>, before the code is copied into the pages.
        /// </summary>
        /// <param name="code">The bytes <see cref="Finish(out int)"/> returned.</param>
        /// <param name="at">The address the code will run at.</param>
        /// <param name="pagesStart">The code pages' first byte.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// A site lies more than 2 GiB past <paramref name="pagesStart"/>, or before it.
        /// </exception>
        public void FillSites(Span<byte> code, nint at, nint pagesStart)
        {
            for (int i = 0; i < _siteStarts.Length; i++)
            {
                long offset = (long)at + _siteStarts[i] - pagesStart;
                if (offset <= 0 || offset >= int.MaxValue) throw new ArgumentOutOfRangeException(nameof(at), $"a site at 0x{at + _siteStarts[i]:X} is not within 2 GiB after the code pages' start 0x{pagesStart:X}");
                BinaryPrimitives.WriteInt32LittleEndian(code.Slice(_siteNumbers[i]), (int)offset);
            }
        }

        /// <summary>
        /// The 5 bytes of a <c>JMP rel32</c> at <paramref name="from"/> to <paramref name="to"/>,
        /// to write over a patch site.
        /// </summary>
        /// <param name="from">The site's address.</param>
        /// <param name="to">The chain entry to go to.</param>
        /// <param name="jump">Receives the 5 bytes.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="to"/> is out of a 32-bit jump's reach.
        /// </exception>
        public static void JumpTo(nint from, nint to, Span<byte> jump)
        {
            long rel = (long)to - ((long)from + 5);
            if (rel < int.MinValue || rel > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(to), $"0x{to:X} is out of a 32-bit jump's reach from 0x{from:X}");
            jump[0] = 0xE9;
            BinaryPrimitives.WriteInt32LittleEndian(jump.Slice(1), (int)rel);
        }

        /// <summary>
        /// Like <see cref="ChainTo"/>, for a guest <paramref name="pc"/> in another 4 KiB page:
        /// goes on only when the page is in the fetch table (<see cref="UseFetchTable"/>), and
        /// makes it the page being run first.
        /// </summary>
        /// <param name="pc">The guest PC to go on at.</param>
        /// <returns>
        /// The label to jump to, at a segment's end (every instruction the head counted ran).
        /// </returns>
        public X64Label ChainToPage(ulong pc)
        {
            if (_chainCache == null || _fetches == null) return ExitTo(pc);
            X64Label chain = _asm.CreateLabel();
            _chainLabels.Add(chain);
            _chainPcs.Add(pc);
            _chainOtherPage.Add(true);
            return chain;
        }

        /// <summary>
        /// Goes on into the block for the guest PC in <paramref name="target"/>, known only at run
        /// time, in the same call when its page is in the fetch table (<see cref="UseFetchTable"/>)
        /// and the cache has a block for it with a chain entry under this block's two key words;
        /// otherwise leaves the block with the guest PC set to it, as <see cref="ExitWith"/> does.
        /// Written here, at a segment's end.
        /// </summary>
        /// <param name="target">
        /// The register holding the guest PC; it must be <c>rax</c>. rcx, rdx and r8 are changed.
        /// </param>
        /// <exception cref="ArgumentException">
        /// <paramref name="target"/> is not <c>rax</c>.
        /// </exception>
        public void ChainIndirect(X64Reg64 target)
        {
            if (target != rax) throw new ArgumentException("the target must be in rax", nameof(target));
            if (_chainCache == null || _fetches == null)
            {
                ExitWith(rax);
                return;
            }
            X64Label plain = _asm.CreateLabel();
            // The page: its fetch table entry, then its host address as the page being run.
            _asm.mov(rcx, rax);
            _asm.shr(rcx, 12);
            _asm.mov(edx, ecx);
            _asm.and(edx, (int)_fetches.SlotMask);
            _asm.shl(edx, 4);                                           // JitPageTable.EntryBytes
            _asm.mov(r8, (long)_fetches.Address);
            _asm.add(rdx, r8);
            _asm.inc(rcx);
            _asm.cmp(rcx, __qword_ptr[rdx + JitPageTable.TagOffset]);
            _asm.jne(plain);
            _asm.mov(rcx, __qword_ptr[rdx + JitPageTable.RamOffset]);
            _asm.add(rcx, __qword_ptr[State + _fetchRamBaseOffset]);
            _asm.mov(__qword_ptr[State + _fetchPageOffset], rcx);
            // The block: its entry, checked for the PC and both key words, and its chain entry.
            _asm.mov(rcx, rax);
            _asm.shr(rcx, 1);
            _asm.and(ecx, _chainCache.SlotMask);
            _asm.shl(rcx, (byte)_chainCache.SlotShift);
            _asm.mov(r8, (long)_chainCache.Address);
            _asm.add(rcx, r8);
            _asm.cmp(__qword_ptr[rcx + JitBlockCache.PcOffset], rax);
            _asm.jne(plain);
            _asm.mov(r8, unchecked((long)_chainContext));
            _asm.cmp(__qword_ptr[rcx + JitBlockCache.ContextOffset], r8);
            _asm.jne(plain);
            _asm.mov(r8, unchecked((long)_chainAddressSpace));
            _asm.cmp(__qword_ptr[rcx + JitBlockCache.AddressSpaceOffset], r8);
            _asm.jne(plain);
            _asm.mov(rcx, __qword_ptr[rcx + JitBlockCache.ChainEntryOffset]);
            _asm.test(rcx, rcx);
            _asm.jz(plain);
            _asm.jmp(rcx);
            _asm.Label(ref plain);
            ExitWith(rax);
        }

        /// <summary>
        /// Gives the block a chain entry, written by <see cref="Finish(out int)"/>: where another
        /// block jumps in through <see cref="ChainTo"/>. It leaves with the guest PC at
        /// <paramref name="pc"/> and nothing run when the byte at <paramref name="stopOffset"/> in the
        /// state is not 0, when the host address at <paramref name="pageOffset"/> is 0, or when the
        /// guest bytes at that address plus the offset of <paramref name="pc"/> in its 4 KiB page
        /// are not <paramref name="guest"/>; otherwise it adds 1 to the 64-bit count at
        /// <paramref name="countOffset"/> and goes on to <paramref name="body"/>.
        /// </summary>
        /// <param name="body">The block's first head, which counts its first segment.</param>
        /// <param name="pc">The guest PC the block starts at.</param>
        /// <param name="guest">
        /// The guest bytes the block's code was made from, from <paramref name="pc"/>; all in
        /// <paramref name="pc"/>'s page.
        /// </param>
        /// <param name="pageOffset">
        /// Byte offset in the state of the host address of the 4 KiB guest page being run, or 0.
        /// </param>
        /// <param name="stopOffset">Byte offset in the state of the stop byte.</param>
        /// <param name="countOffset">Byte offset in the state of the count of chained entries.</param>
        /// <exception cref="ArgumentException">
        /// <paramref name="guest"/> is empty or runs past the end of <paramref name="pc"/>'s page.
        /// </exception>
        public void ChainEntry(X64Label body, ulong pc, ReadOnlySpan<byte> guest, int pageOffset, int stopOffset, int countOffset)
        {
            if (guest.Length == 0 || (int)(pc & 0xFFFul) + guest.Length > 0x1000) throw new ArgumentException($"{guest.Length} guest bytes at 0x{pc:X} are not all in one page", nameof(guest));
            _chainEntry = _asm.CreateLabel();
            _chainBody = body;
            _chainEntryPc = pc;
            _chainGuest = guest.ToArray();
            _chainPageOffset = pageOffset;
            _chainStopOffset = stopOffset;
            _chainCountOffset = countOffset;
        }

        /// <summary>
        /// Leaves the block here with the guest PC in <paramref name="pc"/>.
        /// </summary>
        /// <param name="pc">
        /// The register holding the guest PC to leave with; not <see cref="Count"/>.
        /// </param>
        public void ExitWith(X64Reg64 pc)
        {
            _asm.mov(__qword_ptr[State + _pcOffset], pc);
            _asm.mov(rax, Count);
            _asm.ret();
        }

        /// <summary>
        /// Writes the code of every exit asked for with <see cref="ExitTo"/> and
        /// <see cref="ChainTo"/> and assembles the block.
        /// </summary>
        /// <returns>
        /// The block's machine code.
        /// </returns>
        public byte[] Finish() => Finish(out _);

        /// <summary>
        /// Writes the code of every exit asked for with <see cref="ExitTo"/> and
        /// <see cref="ChainTo"/>, and the chain entry when <see cref="ChainEntry"/> asked for one,
        /// and assembles the block.
        /// </summary>
        /// <param name="chainEntryOffset">
        /// Where the chain entry starts in the code, or -1 when the block has none.
        /// </param>
        /// <returns>
        /// The block's machine code.
        /// </returns>
        public byte[] Finish(out int chainEntryOffset)
        {
            if (_chainGuest != null) WriteChainEntry();
            for (int i = 0; i < _chainLabels.Count; i++)
            {
                WriteChainExit(_chainLabels[i], _chainPcs[i], _chainOtherPage[i]);
            }
            for (int i = 0; i < _exitLabels.Count; i++)
            {
                X64Label exit = _exitLabels[i];
                _asm.Label(ref exit);
                if (_exitNotRun[i] != 0)
                {
                    _asm.sub(Count, _exitNotRun[i]);
                    if (_notRunOffset >= 0) _asm.mov(__dword_ptr[State + _notRunOffset], _exitNotRun[i]);
                }
                _asm.mov(rax, unchecked((long)_exitPcs[i]));
                ExitWith(rax);
            }
            byte[] bytes;
            if (_chainGuest == null)
            {
                chainEntryOffset = -1;
                bytes = X64Code.Assemble(_asm);
            }
            else
            {
                bytes = X64Code.Assemble(_asm, _chainEntry, out chainEntryOffset);
            }
            int sites = _siteLabels.Count;
            _siteStarts = sites == 0 ? Array.Empty<int>() : new int[sites];
            _siteNumbers = sites == 0 ? Array.Empty<int>() : new int[sites];
            for (int i = 0; i < sites; i++)
            {
                _siteStarts[i] = _asm.OffsetOf(_siteLabels[i]);
                // The store's 32-bit immediate is its last 4 bytes, just before the label after it.
                _siteNumbers[i] = _asm.OffsetOf(_siteEnds[i]) - 4;
            }
            return bytes;
        }

        // The chain entry: the stop byte, the page's host address, then the guest bytes eight at a
        // time against constants (the rest four, two and one at a time), any difference leaving
        // with nothing run. rax and rdx are free here: nothing is held across the jump in.
        private void WriteChainEntry()
        {
            byte[] guest = _chainGuest!;
            X64Label miss = ExitTo(_chainEntryPc);
            _asm.Label(ref _chainEntry);
            _asm.cmp(__byte_ptr[State + _chainStopOffset], 0);
            _asm.jne(miss);
            _asm.mov(rdx, __qword_ptr[State + _chainPageOffset]);
            _asm.test(rdx, rdx);
            _asm.jz(miss);
            int at = (int)(_chainEntryPc & 0xFFFul);
            int k = 0;
            for (; guest.Length - k >= 8; k += 8)
            {
                _asm.mov(rax, BinaryPrimitives.ReadInt64LittleEndian(guest.AsSpan(k)));
                _asm.cmp(__qword_ptr[rdx + (at + k)], rax);
                _asm.jne(miss);
            }
            if (guest.Length - k >= 4)
            {
                _asm.cmp(__dword_ptr[rdx + (at + k)], BinaryPrimitives.ReadInt32LittleEndian(guest.AsSpan(k)));
                _asm.jne(miss);
                k += 4;
            }
            if (guest.Length - k >= 2)
            {
                _asm.cmp(__word_ptr[rdx + (at + k)], (int)BinaryPrimitives.ReadInt16LittleEndian(guest.AsSpan(k)));
                _asm.jne(miss);
                k += 2;
            }
            if (guest.Length - k == 1)
            {
                _asm.cmp(__byte_ptr[rdx + (at + k)], (int)(sbyte)guest[k]);
                _asm.jne(miss);
            }
            _asm.inc(__qword_ptr[State + _chainCountOffset]);
            _asm.jmp(_chainBody);
        }

        // One ChainTo exit: the entry for pc, checked for pc and both key words, and a jump to its
        // chain entry; any difference, or no chain entry, leaves with PC at pc. The entry's address
        // is fixed for the cache's life, so it is a constant here. A ChainToPage exit first finds
        // pc's page in the fetch table (its slot is a constant too) and makes it the page being
        // run; a page not there leaves with PC at pc.
        private void WriteChainExit(X64Label chain, ulong pc, bool otherPage)
        {
            X64Label plain = _asm.CreateLabel();
            _asm.Label(ref chain);
            if (otherPage)
            {
                JitPageTable fetches = _fetches!;
                ulong page = pc >> 12;
                _asm.mov(rax, (long)(fetches.Address + (nint)((page & fetches.SlotMask) * JitPageTable.EntryBytes)));
                _asm.mov(rcx, unchecked((long)(page + 1)));
                _asm.cmp(__qword_ptr[rax + JitPageTable.TagOffset], rcx);
                _asm.jne(plain);
                _asm.mov(rcx, __qword_ptr[rax + JitPageTable.RamOffset]);
                _asm.add(rcx, __qword_ptr[State + _fetchRamBaseOffset]);
                _asm.mov(__qword_ptr[State + _fetchPageOffset], rcx);
            }
            if (_siteOffset >= 0)
            {
                // The patch site: a direct jump to the target's chain entry goes over its first 5
                // bytes, which the store (8 or 11 bytes) covers.
                X64Label site = _asm.CreateLabel();
                X64Label end = _asm.CreateLabel();
                _asm.Label(ref site);
                _asm.mov(__dword_ptr[State + _siteOffset], SitePlaceholder);
                _asm.Label(ref end);
                _siteLabels.Add(site);
                _siteEnds.Add(end);
                _asm.Label(ref plain);
                _asm.mov(rax, unchecked((long)pc));
                ExitWith(rax);
                return;
            }
            _asm.mov(rax, (long)_chainCache!.SlotAddress(pc));
            _asm.mov(rcx, unchecked((long)pc));
            _asm.cmp(__qword_ptr[rax + JitBlockCache.PcOffset], rcx);
            _asm.jne(plain);
            _asm.mov(rcx, unchecked((long)_chainContext));
            _asm.cmp(__qword_ptr[rax + JitBlockCache.ContextOffset], rcx);
            _asm.jne(plain);
            _asm.mov(rcx, unchecked((long)_chainAddressSpace));
            _asm.cmp(__qword_ptr[rax + JitBlockCache.AddressSpaceOffset], rcx);
            _asm.jne(plain);
            _asm.mov(rax, __qword_ptr[rax + JitBlockCache.ChainEntryOffset]);
            _asm.test(rax, rax);
            _asm.jz(plain);
            _asm.jmp(rax);
            _asm.Label(ref plain);
            _asm.mov(rax, unchecked((long)pc));
            ExitWith(rax);
        }
    }
}
