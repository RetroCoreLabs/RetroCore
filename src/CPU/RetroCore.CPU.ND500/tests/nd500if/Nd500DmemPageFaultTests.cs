//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500DmemPageFaultTests.cs
// PURPOSE: A DMEMRD (10B, SINTRAN 3RMED) or DMEMWR (11B, 3WMED) on a page that is
//          not in memory answers 5ERANSWER with TRAPN 46B and the page-fault part
//          of the trap record (fault address 17B-20B, physical segment 21B, MMS
//          status 22B-23B), so SINTRAN's DECOERRMESS starts the swapper for that
//          page (MP-P2-N500.NPL 135240-135367). The request's own fields (N500A,
//          N100A, NRBYT, 5DITN) are kept: SINTRAN sends the same message again
//          after the swap (135654-135670).
//
//          Before: TRAPN kept an older stop's 46B, the swapper was asked for a
//          page that was there, and COBOL-85 K01's first MON 162B was read again
//          for ever (nd-lang BUGS.md P15). Port of nd500x fb39715
//          (test_port_dmem_page_fault).
// ============================================================================

using System.Collections.Generic;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("Servicer")]
    public class Nd500DmemPageFaultTests
    {
        /// <summary>Word-addressable ND-100 memory, no bus hardware.</summary>
        private sealed class FakeHost : IServicerHost
        {
            public readonly Dictionary<uint, ushort> Memory = new Dictionary<uint, ushort>();

            public ushort ReadNd100Word(uint byteAddress)
                => Memory.TryGetValue(byteAddress, out ushort v) ? v : (ushort)0;

            public void WriteNd100Word(uint byteAddress, ushort value) => Memory[byteAddress] = value;

            public uint Nd500AddressBase => 0;
            public uint MailboxHeaderBase => 0;
            public uint CpuExtensionBlockBase => 0;
            public bool TryTakeSemaphore(uint byteAddress) => true;
            public void ReleaseSemaphore(uint byteAddress) { }
            public void AnswerWritten(uint messageByteAddress) { }
            public void ServicerLog(string message) { }
        }

        /// <summary>A process host whose data reads and writes fail, and whose walk reports a fault on demand.</summary>
        private sealed class FaultingProcessHost : INd500ProcessHost
        {
            public bool FaultFound = true;
            public int Calls;
            public uint WalkedLogical;
            public int WalkedCount;
            public bool WalkedAsWrite;

            public bool OnStartProcess(uint msgByteAddress, ushort micfu) => false;
            public bool TryReadDataBytes(uint logicalAddress, byte[] destination, int count) => false;
            public bool TryWriteDataBytes(uint logicalAddress, byte[] source, int count) => false;

            public bool TryFindDataFault(uint logicalAddress, int count, bool isWrite, out Nd500DataFault fault)
            {
                Calls++;
                WalkedLogical = logicalAddress;
                WalkedCount = count;
                WalkedAsWrite = isWrite;
                if (!FaultFound)
                {
                    fault = default;
                    return false;
                }
                // Read: data side, zero 2nd-level PTE (MMWHERE 0xF), STATE 100. Write: STATE 101.
                fault = new Nd500DataFault(logicalAddress + 1u, isWrite ? 0xA000000Fu : 0x8000000Fu, 12);
                return true;
            }
        }

        private const uint MSG = 0x2000;
        private const uint Logical = 0x08002F5Au;   // the address COBOL-85 K01 read
        private const ushort BufferHi = 0x0000;
        private const ushort BufferLo = 0x2400;

        private FakeHost hostMem;
        private FaultingProcessHost processHost;

        private Nd500MicrocodeServicer NewServicer(Nd500Generation generation)
        {
            hostMem = new FakeHost();
            processHost = new FaultingProcessHost();
            var servicer = new Nd500MicrocodeServicer(hostMem, generation);
            servicer.ProcessHost = processHost;
            return servicer;
        }

        private void W(int hw, ushort value) => hostMem.WriteNd100Word(MSG + (uint)(hw * 2), value);
        private ushort Rd(int hw) => hostMem.ReadNd100Word(MSG + (uint)(hw * 2));
        private ushort MsgStatus() => (ushort)(Rd(N5MessageOffsets.N5STA) & 0x1FFF);

        private void PostDmem(N5MicroFunction micfu)
        {
            W(0, 0xFFFF);   // LINK = -1
            W(1, 0xFFFF);
            W(N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            W(N5MessageOffsets.X5CPU, 1);
            W(N5MessageOffsets.MICFU, (ushort)micfu);
            W(N5MessageOffsets.N500A, (ushort)(Logical >> 16));
            W(N5MessageOffsets.N500A_LO, (ushort)(Logical & 0xFFFF));
            W(N5MessageOffsets.STOPR, BufferHi);     // N100A high
            W(N5MessageOffsets.NUMPA, BufferLo);     // N100A low
            W(N5MessageOffsets.MCNO, 2);             // NRBYT
            W(N5MessageOffsets.MSWMC, 0);            // 5DITN
            W(N5MessageOffsets.TRAPN, 0x1234);       // an older value, must be replaced
        }

        private void AssertRequestFieldsKept()
        {
            Assert.That(Rd(N5MessageOffsets.N500A), Is.EqualTo((ushort)(Logical >> 16)), "N500A high kept");
            Assert.That(Rd(N5MessageOffsets.N500A_LO), Is.EqualTo((ushort)(Logical & 0xFFFF)), "N500A low kept");
            Assert.That(Rd(N5MessageOffsets.STOPR), Is.EqualTo(BufferHi), "N100A high (11B) kept");
            Assert.That(Rd(N5MessageOffsets.NUMPA), Is.EqualTo(BufferLo), "N100A low (12B) kept");
            Assert.That(Rd(N5MessageOffsets.MCNO), Is.EqualTo((ushort)2), "NRBYT (13B) kept");
            Assert.That(Rd(N5MessageOffsets.MSWMC), Is.EqualTo((ushort)0), "5DITN (14B) kept");
            Assert.That(Rd(N5MessageOffsets.MSWMC + 1), Is.EqualTo((ushort)0), "15B not written");
        }

        [Test]
        public void Dmemrd_OnMissingPage_AnswersErrorWithPageFaultRecord_Nd5000Layout()
        {
            var servicer = NewServicer(Nd500Generation.ND5000);
            PostDmem(N5MicroFunction.DataMemoryRead);

            servicer.ProcessChain(MSG);

            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.ErrorAnswer), "5ERANSWER(4)");
            Assert.That(processHost.Calls, Is.EqualTo(1));
            Assert.That(processHost.WalkedLogical, Is.EqualTo(Logical), "walked the read's own bytes");
            Assert.That(processHost.WalkedCount, Is.EqualTo(2));
            Assert.That(processHost.WalkedAsWrite, Is.False, "walked as a read");
            Assert.That(Rd(N5MessageOffsets.TRAPN), Is.EqualTo((ushort)0x26), "TRAPN (16B) = 46B");
            Assert.That(Rd(0x0F), Is.EqualTo((ushort)0x0800), "fault address high in 17B");
            Assert.That(Rd(0x10), Is.EqualTo((ushort)0x2F5B), "fault address low in 20B");
            Assert.That(Rd(0x11), Is.EqualTo((ushort)12), "physical segment in 21B");
            Assert.That(Rd(0x12), Is.EqualTo((ushort)0x8000), "MMS status high in 22B");
            Assert.That(Rd(0x13), Is.EqualTo((ushort)0x000F), "MMS status low in 23B");
            AssertRequestFieldsKept();
            Assert.That(servicer.DmemPageFaults, Is.EqualTo(1));
        }

        [Test]
        public void Dmemwr_OnMissingPage_AnswersErrorWithPageFaultRecord_Nd5000Layout()
        {
            var servicer = NewServicer(Nd500Generation.ND5000);
            PostDmem(N5MicroFunction.DataMemoryWrite);

            servicer.ProcessChain(MSG);

            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.ErrorAnswer), "5ERANSWER(4)");
            Assert.That(processHost.WalkedAsWrite, Is.True, "walked as a write");
            Assert.That(processHost.WalkedLogical, Is.EqualTo(Logical));
            Assert.That(Rd(N5MessageOffsets.TRAPN), Is.EqualTo((ushort)0x26), "TRAPN (16B) = 46B");
            Assert.That(Rd(0x0F), Is.EqualTo((ushort)0x0800));
            Assert.That(Rd(0x10), Is.EqualTo((ushort)0x2F5B));
            Assert.That(Rd(0x11), Is.EqualTo((ushort)12));
            Assert.That(Rd(0x12), Is.EqualTo((ushort)0xA000), "a write status in 22B");
            Assert.That(Rd(0x13), Is.EqualTo((ushort)0x000F));
            AssertRequestFieldsKept();
        }

        [Test]
        public void Dmemrd_OnMissingPage_Nd500Generation_UsesTheNd500TrapRecordLayout()
        {
            // The ND500 store writes the 46B record differently (CS 011314-011316, see
            // AnswerTrapStopLocked): segment masked to 12 bits in 21B, ONE status halfword in
            // 22B = subtype | program-side bit | write bit; 23B is not written.
            var servicer = NewServicer(Nd500Generation.ND500);
            PostDmem(N5MicroFunction.DataMemoryRead);
            W(0x13, 0x5555);

            servicer.ProcessChain(MSG);

            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.ErrorAnswer));
            Assert.That(Rd(N5MessageOffsets.TRAPN), Is.EqualTo((ushort)0x26));
            Assert.That(Rd(0x0F), Is.EqualTo((ushort)0x0800));
            Assert.That(Rd(0x10), Is.EqualTo((ushort)0x2F5B));
            Assert.That(Rd(0x11), Is.EqualTo((ushort)12));
            Assert.That(Rd(0x12), Is.EqualTo((ushort)8), "MMWHERE 0xF -> subtype 10B, data side, read");
            Assert.That(Rd(0x13), Is.EqualTo((ushort)0x5555), "23B not written on the ND500 layout");
            AssertRequestFieldsKept();
        }

        [Test]
        public void Dmemrd_NoPageFaultFound_DeclinedAsBefore_TrapnUntouched()
        {
            var servicer = NewServicer(Nd500Generation.ND5000);
            processHost.FaultFound = false;
            PostDmem(N5MicroFunction.DataMemoryRead);

            servicer.ProcessChain(MSG);

            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.ErrorAnswer));
            Assert.That(Rd(N5MessageOffsets.TRAPN), Is.EqualTo((ushort)0x1234), "TRAPN not written");
            Assert.That(servicer.DmemPageFaults, Is.EqualTo(0));
        }
    }
}
