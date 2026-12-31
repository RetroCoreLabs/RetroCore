//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.NativeCode
{
    /// <summary>
    /// Writes the code with which a block notes the instructions it runs, for the debugger's list of the last ones: a
    /// ring of 64-bit records that the CPU's own routines write too.
    /// </summary>
    /// <remarks>
    /// What a record means is the business of whoever made the ring. Here it is a constant. All code changes the x86
    /// flags, rax, rcx and rdx.
    /// </remarks>
    public sealed class X64InstructionNotes
    {
        private readonly long _ring;
        private readonly int _newestOffset;
        private readonly int _newestMask;

        /// <summary>
        /// Notes into a ring.
        /// </summary>
        /// <param name="ring">
        /// The host address of its first record. The ring must not move or go while the code can run.
        /// </param>
        /// <param name="newestOffset">
        /// The bytes from there to the 32-bit number of the record written last.
        /// </param>
        /// <param name="newestMask">
        /// The number of records, a power of two, less 1.
        /// </param>
        public X64InstructionNotes(nint ring, int newestOffset, int newestMask)
        {
            _ring = ring;
            _newestOffset = newestOffset;
            _newestMask = newestMask;
        }

        /// <summary>
        /// Writes code that puts a record behind the newest one.
        /// </summary>
        /// <param name="a">
        /// The assembler of the block.
        /// </param>
        /// <param name="record">
        /// The record.
        /// </param>
        /// <param name="unlessNewest">
        /// True to leave the ring alone while the newest record is this very one: for a piece that jumps to itself, which
        /// would push everything else out.
        /// </param>
        public void Write(X64Assembler a, ulong record, bool unlessNewest = false)
        {
            X64Label done = a.CreateLabel();
            a.mov(rax, _ring);
            a.mov(ecx, __dword_ptr[rax + _newestOffset]);
            a.mov(rdx, unchecked((long)record));
            if (unlessNewest)
            {
                a.cmp(__qword_ptr[rax + (rcx * 8)], rdx);
                a.je(done);
            }
            a.add(ecx, 1);
            a.and(ecx, _newestMask);
            a.mov(__qword_ptr[rax + (rcx * 8)], rdx);
            a.mov(__dword_ptr[rax + _newestOffset], ecx);
            if (unlessNewest) a.Label(ref done);
        }

        /// <summary>
        /// Writes code that adds a constant to the newest record.
        /// </summary>
        /// <param name="a">
        /// The assembler of the block.
        /// </param>
        /// <param name="change">
        /// What is added.
        /// </param>
        public void Change(X64Assembler a, long change)
        {
            a.mov(rax, _ring);
            a.mov(ecx, __dword_ptr[rax + _newestOffset]);
            a.mov(rdx, change);
            a.add(__qword_ptr[rax + (rcx * 8)], rdx);
        }
    }
}
