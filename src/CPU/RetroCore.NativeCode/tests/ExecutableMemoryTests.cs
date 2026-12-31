//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.NativeCode.Tests
{
    /// <summary>
    /// Code written into <see cref="ExecutableMemory"/> runs, lands on 16-byte boundaries, and
    /// stops being written when the pages are full.
    /// </summary>
    [TestFixture]
    public unsafe class ExecutableMemoryTests
    {
        // PAGE_EXECUTE_READ.
        private const uint PageExecuteRead = 0x20;

        [Test]
        public void IsSupported_OnlyOnX64WindowsAndLinux()
        {
            bool x64 = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64;
            Assert.That(ExecutableMemory.IsSupported, Is.EqualTo(x64 && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())));
        }

        [Test]
        public void Write_CodeRunsAndReturnsItsValue()
        {
            RequireSupported();
            using ExecutableMemory memory = new ExecutableMemory(4096);
            nint first = memory.Write(ReturnConstant(42));
            nint second = memory.Write(AddArguments());
            Assert.That(first, Is.Not.EqualTo((nint)0));
            Assert.That(second, Is.Not.EqualTo((nint)0));

            long fortyTwo = ((delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)first)(null, 0);
            long sum = ((delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)second)((byte*)5, 7);
            Assert.That(fortyTwo, Is.EqualTo(42), "the first block ran");
            Assert.That(sum, Is.EqualTo(12), "the second block ran with its arguments where X64Code says they arrive");
        }

        [Test]
        public void Write_BlocksStartOn16ByteBoundaries()
        {
            RequireSupported();
            using ExecutableMemory memory = new ExecutableMemory(4096);
            byte[] code = ReturnConstant(1);   // 6 bytes: mov eax, imm32 / ret
            nint a = memory.Write(code);
            nint b = memory.Write(code);
            Assert.That((long)a % 16, Is.EqualTo(0));
            Assert.That((long)b % 16, Is.EqualTo(0));
            Assert.That((long)(b - a), Is.EqualTo(16), "the second block starts at the next boundary");
            Assert.That(memory.Used, Is.EqualTo(16 + code.Length));
        }

        [Test]
        public void NextAddress_IsWhereTheNextWriteLands_AndZeroWhenItDoesNotFit()
        {
            RequireSupported();
            using ExecutableMemory memory = new ExecutableMemory(4096);
            byte[] code = ReturnConstant(3);
            memory.Write(code);
            nint next = memory.NextAddress(code.Length);
            Assert.That(memory.Write(code), Is.EqualTo(next));
            Assert.That(memory.NextAddress(4096), Is.EqualTo((nint)0), "4096 bytes no longer fit");
            Assert.That(memory.NextAddress(0), Is.EqualTo((nint)0), "nothing to write");
        }

        [Test]
        public void Patch_ChangesCodeAlreadyWritten_WhichThenRunsTheNewBytes()
        {
            RequireSupported();
            using ExecutableMemory memory = new ExecutableMemory(4096);
            nint at = memory.Write(ReturnConstant(5));
            // mov eax, imm32 is B8 id: the immediate is bytes 1 to 4.
            memory.Patch(at + 1, BitConverter.GetBytes(77));
            Assert.That(((delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)at)(null, 0), Is.EqualTo(77));
        }

        [Test]
        public void Patch_OutsideTheCodeWritten_Throws()
        {
            RequireSupported();
            using ExecutableMemory memory = new ExecutableMemory(4096);
            byte[] code = ReturnConstant(5);
            nint at = memory.Write(code);
            Assert.Throws<ArgumentOutOfRangeException>(() => memory.Patch(at + code.Length - 1, new byte[2]), "past the code written");
            Assert.Throws<ArgumentOutOfRangeException>(() => memory.Patch(at - 1, new byte[1]), "before the pages");
            Assert.Throws<ArgumentOutOfRangeException>(() => memory.Patch(at, Array.Empty<byte>()), "nothing to write");
        }

        [Test]
        public void Write_ReturnsZeroWhenFull_AndClearStartsOver()
        {
            RequireSupported();
            using ExecutableMemory memory = new ExecutableMemory(4096);
            Assert.That(memory.Capacity, Is.EqualTo(4096));
            byte[] code = ReturnConstant(7);
            int written = 0;
            nint first = memory.Write(code);
            while (memory.Write(code) != 0) written++;
            Assert.That(written + 1, Is.EqualTo(4096 / 16), "one block per 16 bytes, then no room");

            memory.Clear();
            Assert.That(memory.Used, Is.EqualTo(0));
            nint again = memory.Write(ReturnConstant(9));
            Assert.That(again, Is.EqualTo(first), "after Clear the first block lands where the first one did");
            Assert.That(((delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)again)(null, 0), Is.EqualTo(9), "the new code runs, not the old");
        }

        [Test]
        public void Write_BlockAcrossAPageEnd_Runs()
        {
            RequireSupported();
            using ExecutableMemory memory = new ExecutableMemory(8192);
            X64Assembler a = new X64Assembler();
            for (int i = 0; i < 1000; i++) a.nop();   // 1000 bytes of nop, then the value
            a.mov(eax, 77);
            a.ret();
            byte[] code = X64Code.Assemble(a);
            nint first = memory.Write(code);
            nint block = first;
            for (int i = 1; i < 5; i++) block = memory.Write(code);   // 1006 bytes each, every 1008: the fifth at 4032
            long start = block - first;
            Assert.That(start < 4096 && start + code.Length > 4096, Is.True, $"the fifth block starts at {start} and ends past the page end");
            Assert.That(((delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)block)(null, 0), Is.EqualTo(77));
        }

        [Test]
        public void LeaveAtOnce_ReturnsZero()
        {
            RequireSupported();
            using ExecutableMemory memory = new ExecutableMemory(4096);
            nint block = memory.Write(X64Code.LeaveAtOnce());
            Assert.That(((delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)block)(null, 500), Is.EqualTo(0));
        }

        [Test]
        public void TheAddressABlockRunsAt_IsExecuteReadOnly_BeforeAndAfterAWrite()
        {
            RequireSupported();
            using ExecutableMemory memory = new ExecutableMemory(8192);
            nint first = memory.Write(ReturnConstant(3));
            Assert.That(ProtectionAt(first), Is.EqualTo("execute-read"), "the page a block runs from is execute-read");
            nint second = memory.Write(ReturnConstant(4));
            Assert.That(second - first, Is.EqualTo((nint)16), "the second block is in the same page");
            Assert.That(ProtectionAt(first), Is.EqualTo("execute-read"), "writing a block never makes that page writable");
            Assert.That(ProtectionAt(first + 4096), Is.EqualTo("execute-read"), "nor any other page of the code");
            Assert.That(((delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)first)(null, 0), Is.EqualTo(3), "the first block still runs");
            Assert.That(((delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)second)(null, 0), Is.EqualTo(4), "the block written next to it runs");
        }

        [Test]
        public void Write_AfterDispose_Throws()
        {
            RequireSupported();
            ExecutableMemory memory = new ExecutableMemory(4096);
            memory.Dispose();
            Assert.Throws<ObjectDisposedException>(() => memory.Write(ReturnConstant(1)));
        }

        private static byte[] ReturnConstant(int value)
        {
            X64Assembler a = new X64Assembler();
            a.mov(eax, value);
            a.ret();
            return X64Code.Assemble(a);
        }

        // rax = first + second argument: proves both arrive where X64Code says the host's calling
        // convention puts them.
        private static byte[] AddArguments()
        {
            X64Assembler a = new X64Assembler();
            a.mov(rax, X64Code.FirstArgument);
            a.add(rax, X64Code.SecondArgument);
            a.ret();
            return X64Code.Assemble(a);
        }

        private static void RequireSupported()
        {
            if (!ExecutableMemory.IsSupported) Assert.Fail("generated code runs only on x86-64 Windows and Linux; this host is neither");
        }

        // The protection of the page holding address: "execute-read" when it may be read and run
        // but not written, else what the system reports. Windows: VirtualQuery's Protect. Linux:
        // the permission column of the /proc/self/maps line whose range holds the address
        // ("r-xs" for a shared read-execute mapping).
        private static string ProtectionAt(nint address)
        {
            if (OperatingSystem.IsWindows())
            {
                MemoryBasicInformation info;
                nuint got = VirtualQuery(address, out info, (nuint)sizeof(MemoryBasicInformation));
                Assert.That(got, Is.Not.EqualTo((nuint)0), "VirtualQuery answered");
                return info.Protect == PageExecuteRead ? "execute-read" : $"Protect 0x{info.Protect:X}";
            }
            string[] lines = System.IO.File.ReadAllLines("/proc/self/maps");
            ulong at = (ulong)address;
            for (int i = 0; i < lines.Length; i++)
            {
                // "start-end perms offset dev inode path", the addresses in hex.
                string line = lines[i];
                int dash = line.IndexOf('-');
                int space = line.IndexOf(' ');
                ulong start = Convert.ToUInt64(line.Substring(0, dash), 16);
                ulong end = Convert.ToUInt64(line.Substring(dash + 1, space - dash - 1), 16);
                if (at < start || at >= end) continue;
                string perms = line.Substring(space + 1, 4);
                return perms.StartsWith("r-x", StringComparison.Ordinal) ? "execute-read" : perms;
            }
            Assert.Fail($"no mapping in /proc/self/maps holds 0x{at:X}");
            return "";
        }

        [System.Runtime.InteropServices.DllImport("kernel32", SetLastError = true)]
        private static extern nuint VirtualQuery(nint address, out MemoryBasicInformation buffer, nuint length);

        // MEMORY_BASIC_INFORMATION on 64-bit Windows.
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MemoryBasicInformation
        {
            public nint BaseAddress;
            public nint AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public nuint RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }
    }
}
