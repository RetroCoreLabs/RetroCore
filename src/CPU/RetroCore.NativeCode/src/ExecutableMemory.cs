//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Windows CreateFileMapping / MapViewOfFile / UnmapViewOfFile / CloseHandle /
//   FlushInstructionCache (Win32 memory API): one pagefile-backed section mapped twice, once
//   read-write and once execute-read, so the code is written through one address and run
//   through the other, and no address is ever writable and executable at once.
//   Linux memfd_create(2), ftruncate(2), mmap(2), munmap(2), close(2): the same on Linux, an
//   anonymous memory file mapped MAP_SHARED twice, PROT_READ|PROT_WRITE and PROT_READ|PROT_EXEC.
//   MFD_EXEC (Linux 6.3) asks for a file that may be mapped executable where the vm.memfd_noexec
//   setting would otherwise refuse it; older kernels reject the flag with EINVAL.
//   Linux <sys/mman.h> and <linux/memfd.h> (x86-64): PROT_READ 1, PROT_WRITE 2, PROT_EXEC 4,
//   MAP_SHARED 1, MFD_CLOEXEC 1, MFD_EXEC 0x10; errno EINVAL 22.
//   Intel 64 and IA-32 Architectures Software Developer's Manual, Volume 3, 11.6 "Self-Modifying
//   Code": the processor checks writes against the code it holds by physical address, so a write
//   through the other view reaches the code the executable view runs.
//

using System;
using System.Runtime.InteropServices;

namespace RetroCore.NativeCode
{
    /// <summary>
    /// Pages for generated x86-64 code: blocks are written one after another, each starting on a
    /// 16-byte boundary, until the pages are full.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The pages are one block of memory seen at two addresses: a read-write view that
    /// <see cref="Write"/> copies code in through, and an execute-read view that the addresses it
    /// hands out are in. No page's protection ever changes, so writing a block costs a copy and an
    /// instruction-cache flush, not two protection changes. The machine that owns the pages runs on
    /// one thread, and nothing runs generated code while it writes.
    /// </para>
    /// <para>
    /// Measured 2026-11-01 on the first 2 billion RISC-V desktop-boot instructions with the JIT on
    /// (about 5,340 blocks, one sampled profile each): writing the blocks took 186 ms with a
    /// protection change to read-write and back around each copy, 91 ms with the two views. The
    /// boot's speed did not change measurably; the generated code is most of its time.
    /// </para>
    /// <para>
    /// x86-64 Windows and Linux only (<see cref="IsSupported"/>); constructing one anywhere else
    /// throws. On Linux the two views are of a memory file (memfd), which is closed once both are
    /// mapped; no instruction-cache flush is made there, as x86-64 needs none (Volume 3, 11.6).
    /// </para>
    /// </remarks>
    public sealed unsafe class ExecutableMemory : IDisposable
    {
        private readonly nint _section;
        private readonly nint _base;
        private readonly nint _writable;
        private readonly int _capacity;
        private int _used;
        private bool _disposed;

        private const int PageSize = 4096;
        private const int BlockAlignment = 16;
        private const uint PageExecuteReadWrite = 0x40;
        private const uint FileMapWrite = 0x0002;
        private const uint FileMapRead = 0x0004;
        private const uint FileMapExecute = 0x0020;
        private const int ProtRead = 1;
        private const int ProtWrite = 2;
        private const int ProtExec = 4;
        private const int MapShared = 1;
        private const uint MfdCloexec = 1;
        private const uint MfdExec = 0x10;
        private const int ErrnoInvalid = 22;
        private static readonly nint InvalidHandleValue = -1;
        private static readonly nint MapFailed = -1;

        /// <summary>
        /// Reserves and commits pages for at least <paramref name="capacity"/> bytes of code.
        /// </summary>
        /// <param name="capacity">
        /// The bytes of code the pages must hold, rounded up to whole 4 KiB pages.
        /// </param>
        /// <exception cref="PlatformNotSupportedException">
        /// This host is not x86-64 Windows or Linux (<see cref="IsSupported"/> is false).
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="capacity"/> is not positive.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// The operating system refused the pages.
        /// </exception>
        public ExecutableMemory(int capacity)
        {
            if (!IsSupported) throw new PlatformNotSupportedException("generated code runs only on x86-64 Windows and Linux");
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "must be positive");
            _capacity = (int)(((long)capacity + PageSize - 1) & ~(long)(PageSize - 1));
            if (!OperatingSystem.IsWindows())
            {
                _section = 0;
                MapLinux(_capacity, out _writable, out _base);
                return;
            }
            // The section allows execute and write; each view asks for only one of them.
            _section = CreateFileMappingW(InvalidHandleValue, 0, PageExecuteReadWrite, 0, (uint)_capacity, 0);
            if (_section == 0) throw new InvalidOperationException($"CreateFileMapping of {_capacity} bytes failed, error {Marshal.GetLastPInvokeError()}");
            _writable = MapViewOfFile(_section, FileMapWrite, 0, 0, (nuint)_capacity);
            if (_writable == 0)
            {
                int error = Marshal.GetLastPInvokeError();
                CloseHandle(_section);
                throw new InvalidOperationException($"MapViewOfFile read-write of {_capacity} bytes failed, error {error}");
            }
            _base = MapViewOfFile(_section, FileMapRead | FileMapExecute, 0, 0, (nuint)_capacity);
            if (_base == 0)
            {
                int error = Marshal.GetLastPInvokeError();
                UnmapViewOfFile(_writable);
                CloseHandle(_section);
                throw new InvalidOperationException($"MapViewOfFile execute-read of {_capacity} bytes failed, error {error}");
            }
        }

        /// <summary>
        /// Frees the pages when the owner never called <see cref="Dispose"/> (a CPU is not
        /// disposed when its machine is dropped).
        /// </summary>
        ~ExecutableMemory()
        {
            Free();
        }

        /// <summary>
        /// True when this host can run generated code: Windows or Linux on x86-64.
        /// </summary>
        public static bool IsSupported => (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) && RuntimeInformation.ProcessArchitecture == Architecture.X64;

        /// <summary>
        /// The bytes of code the pages hold in all.
        /// </summary>
        public int Capacity => _capacity;

        /// <summary>
        /// The bytes written so far, alignment gaps included.
        /// </summary>
        public int Used => _used;

        /// <summary>
        /// The address the code runs at: the first byte of the executable view. Code written by
        /// <see cref="Write"/> lies from here to here plus <see cref="Used"/>.
        /// </summary>
        public nint Start => _base;

        /// <summary>
        /// Copies one block of code into the pages.
        /// </summary>
        /// <param name="code">
        /// The machine code, position-independent: it is written through one address and run
        /// through another.
        /// </param>
        /// <returns>
        /// The address to run the block's first byte at, a multiple of 16; 0 when the pages have no
        /// room left for it (the caller empties them with <see cref="Clear"/> and drops every
        /// address it was given).
        /// </returns>
        /// <exception cref="ObjectDisposedException">
        /// The pages were freed.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="code"/> is empty.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Windows refused to flush the instruction cache.
        /// </exception>
        public nint Write(ReadOnlySpan<byte> code)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (code.Length == 0) throw new ArgumentException("a block holds at least one byte of code", nameof(code));
            int start = (_used + BlockAlignment - 1) & ~(BlockAlignment - 1);
            if (code.Length > _capacity - start) return 0;
            code.CopyTo(new Span<byte>((void*)(_writable + start), code.Length));
            // On Linux nothing more: x86-64 sees the write at the executable address by itself
            // (Volume 3, 11.6), and the call into the block that follows is the jump 11.6 asks for.
            if (OperatingSystem.IsWindows() && !FlushInstructionCache(GetCurrentProcess(), _base + start, (nuint)code.Length)) throw new InvalidOperationException($"FlushInstructionCache failed, error {Marshal.GetLastPInvokeError()}");
            _used = start + code.Length;
            return _base + start;
        }

        /// <summary>
        /// The address the next <see cref="Write"/> of <paramref name="length"/> bytes would return,
        /// for code that must hold its own address before it is written.
        /// </summary>
        /// <param name="length">The size of the code to be written.</param>
        /// <returns>The address, or 0 when the pages have no room left for it.</returns>
        public nint NextAddress(int length)
        {
            int start = (_used + BlockAlignment - 1) & ~(BlockAlignment - 1);
            return length > 0 && length <= _capacity - start ? _base + start : 0;
        }

        /// <summary>
        /// Writes <paramref name="bytes"/> over code already written, at the address it runs at:
        /// how a block's exit is turned into a direct jump once its target is known.
        /// </summary>
        /// <remarks>
        /// No code may be running from the pages while this writes; a CPU's generated code runs
        /// only on the CPU's own thread, between its calls. On Linux nothing more is needed
        /// (Volume 3, 11.6, as for <see cref="Write"/>); on Windows the instruction cache is
        /// flushed for the bytes written.
        /// </remarks>
        /// <param name="address">An address in the code written so far.</param>
        /// <param name="bytes">The bytes; they must end inside the code written so far.</param>
        /// <exception cref="ObjectDisposedException">The pages were freed.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The bytes do not lie wholly in the code written so far.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Windows refused to flush the instruction cache.
        /// </exception>
        public void Patch(nint address, ReadOnlySpan<byte> bytes)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            long at = (long)address - _base;
            if (at < 0 || bytes.Length == 0 || at + bytes.Length > _used) throw new ArgumentOutOfRangeException(nameof(address), $"{bytes.Length} bytes at 0x{address:X} are not all in the {_used} bytes of code written");
            bytes.CopyTo(new Span<byte>((void*)(_writable + (nint)at), bytes.Length));
            if (OperatingSystem.IsWindows() && !FlushInstructionCache(GetCurrentProcess(), address, (nuint)bytes.Length)) throw new InvalidOperationException($"FlushInstructionCache failed, error {Marshal.GetLastPInvokeError()}");
        }

        /// <summary>
        /// Forgets every block written: the next <see cref="Write"/> starts at the first page again.
        /// </summary>
        /// <remarks>
        /// The old code stays in the pages until it is written over, so any address handed out
        /// before must be dropped first.
        /// </remarks>
        public void Clear()
        {
            _used = 0;
        }

        /// <summary>
        /// Frees the pages. Nothing may run from them afterwards.
        /// </summary>
        public void Dispose()
        {
            Free();
            GC.SuppressFinalize(this);
        }

        private void Free()
        {
            if (_disposed) return;
            _disposed = true;
            if (!OperatingSystem.IsWindows())
            {
                munmap(_base, (nuint)_capacity);
                munmap(_writable, (nuint)_capacity);
                return;
            }
            UnmapViewOfFile(_base);
            UnmapViewOfFile(_writable);
            CloseHandle(_section);
        }

        // Linux: a memory file of `bytes` bytes, mapped read-write and read-execute. The file is
        // closed once both views exist; the views keep its memory.
        private static void MapLinux(int bytes, out nint writable, out nint executable)
        {
            int fd = memfd_create("retrocore-jit", MfdCloexec | MfdExec);
            if (fd < 0 && Marshal.GetLastPInvokeError() == ErrnoInvalid) fd = memfd_create("retrocore-jit", MfdCloexec);   // before Linux 6.3
            if (fd < 0) throw new InvalidOperationException($"memfd_create failed, errno {Marshal.GetLastPInvokeError()}");
            if (ftruncate(fd, bytes) != 0)
            {
                int error = Marshal.GetLastPInvokeError();
                close(fd);
                throw new InvalidOperationException($"ftruncate of the code file to {bytes} bytes failed, errno {error}");
            }
            writable = mmap(0, (nuint)bytes, ProtRead | ProtWrite, MapShared, fd, 0);
            if (writable == MapFailed)
            {
                int error = Marshal.GetLastPInvokeError();
                close(fd);
                throw new InvalidOperationException($"mmap read-write of {bytes} bytes failed, errno {error}");
            }
            executable = mmap(0, (nuint)bytes, ProtRead | ProtExec, MapShared, fd, 0);
            if (executable == MapFailed)
            {
                int error = Marshal.GetLastPInvokeError();
                munmap(writable, (nuint)bytes);
                close(fd);
                throw new InvalidOperationException($"mmap read-execute of {bytes} bytes failed, errno {error}");
            }
            close(fd);
        }

        [DllImport("kernel32", SetLastError = true)]
        private static extern nint CreateFileMappingW(nint file, nint attributes, uint protect, uint maximumSizeHigh, uint maximumSizeLow, nint name);

        [DllImport("kernel32", SetLastError = true)]
        private static extern nint MapViewOfFile(nint section, uint desiredAccess, uint offsetHigh, uint offsetLow, nuint bytes);

        [DllImport("kernel32", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnmapViewOfFile(nint address);

        [DllImport("kernel32", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(nint handle);

        [DllImport("kernel32", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlushInstructionCache(nint process, nint address, nuint size);

        [DllImport("kernel32")]
        private static extern nint GetCurrentProcess();

        [DllImport("libc", SetLastError = true)]
        private static extern int memfd_create([MarshalAs(UnmanagedType.LPUTF8Str)] string name, uint flags);

        [DllImport("libc", SetLastError = true)]
        private static extern int ftruncate(int fd, long length);

        [DllImport("libc", SetLastError = true)]
        private static extern nint mmap(nint address, nuint length, int protection, int flags, int fd, long offset);

        [DllImport("libc", SetLastError = true)]
        private static extern int munmap(nint address, nuint length);

        [DllImport("libc", SetLastError = true)]
        private static extern int close(int fd);
    }
}
