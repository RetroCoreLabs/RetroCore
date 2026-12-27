//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// <see cref="MicroSparc2MemoryRequests"/> and the MFSR / MFAR read of
    /// <see cref="MicroSparc2ControlSpace"/>, against the microSPARC-II User's Manual (Rev 1.1,
    /// July 1994): 5.7.8, 5.7.9, Figure 5.22, Table 32, Table 33 and 6.4.
    /// </summary>
    [TestFixture]
    public sealed class MicroSparc2MemoryRequestsSpecTests
    {
        private const uint Base = 0x1000_0000u;
        private const int AsiUserData = 0x0A;
        private const int AsiSupervisorData = 0x0B;
        private const int AsiSupervisorInstruction = 0x09;
        private const uint CacheablePte = 0x0000_008Eu;      // C, ACC 3, ET 2
        private const uint NonCacheablePte = 0x0000_000Eu;   // ACC 3, ET 2

        // SPARC V8 store words (op 3, op3 in bits 24:19).
        private const uint StWord = 0xC020_0000u;    // ST  %g0, [%g0]
        private const uint StbWord = 0xC028_0000u;   // STB
        private const uint StdWord = 0xC038_0000u;   // STD
        private const uint SwapWord = 0xC078_0000u;  // SWAP
        private const uint LdWord = 0xC000_0000u;    // LD

        private MicroSparc2Mmu _mmu = null!;
        private MicroSparc2MemoryRequests _requests = null!;
        private long _instruction;
        private uint _word;

        [SetUp]
        public void SetUp()
        {
            _mmu = new MicroSparc2Mmu();
            _mmu.Reset();
            _mmu.WriteRegister(0x000u, 1u);   // EN, out of boot mode
            _instruction = 100;
            _word = LdWord;
            _requests = new MicroSparc2MemoryRequests(_mmu, () => _instruction, () => _word);
        }

        [Test]
        public void AStore_IsShownWithItsTypeSupervisorBitAndCBit()
        {
            _word = StWord;
            _requests.Store(0x0012_3454u, AsiSupervisorData, CacheablePte, pteKnown: true);

            Sun4mIommu.MemoryRequest r = _requests.LastRequest(forAddress: true);

            Assert.That(r.Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Write32), "Table 32: WR32");
            Assert.That(r.Supervisor, Is.True);
            Assert.That(r.FromCpu, Is.True);
            Assert.That(r.Cacheable, Is.True, "Figure 5.22: C from the PTE");
            Assert.That(r.BootMode, Is.False);
            Assert.That(r.PhysicalAddress, Is.EqualTo(0x0012_3454u));
        }

        [Test]
        public void AUserByteStore_IsWr8_WithSClear()
        {
            _word = StbWord;
            _requests.Store(0x0012_3455u, AsiUserData, NonCacheablePte, pteKnown: true);

            Sun4mIommu.MemoryRequest r = _requests.LastRequest(forAddress: false);

            Assert.That(r.Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Write8));
            Assert.That(r.Supervisor, Is.False);
            Assert.That(r.Cacheable, Is.False);
        }

        [Test]
        public void AnStd_IsOneWr64Request_AtItsFirstWord()
        {
            _word = StdWord;
            _requests.Store(0x0000_1000u, AsiSupervisorData, CacheablePte, pteKnown: true);
            _requests.Store(0x0000_1004u, AsiSupervisorData, CacheablePte, pteKnown: true);

            Sun4mIommu.MemoryRequest r = _requests.LastRequest(forAddress: true);

            Assert.That(r.Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Write64), "page 31: one write buffer entry, one memory access");
            Assert.That(r.PhysicalAddress, Is.EqualTo(0x0000_1000u));
        }

        [Test]
        public void ADataFill_AfterAStore_IsLast_ItsAddressIsNotGiven()
        {
            _word = StWord;
            _requests.Store(0x0000_1000u, AsiSupervisorData, CacheablePte, pteKnown: true);
            _instruction++;
            _requests.DataFill(0x0000_2008u, AsiSupervisorData, CacheablePte);

            Assert.That(_requests.LastRequest(forAddress: false).Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read128),
                "6.4: the write buffer is emptied before a miss fill, so the fill is last");
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: true));
        }

        [Test]
        public void AnInstructionFill_IsRd256()
        {
            _requests.InstructionFill(0x0000_3000u, AsiSupervisorInstruction, CacheablePte);

            Assert.That(_requests.LastRequest(forAddress: false).Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read256));
        }

        [Test]
        public void AnInstructionFill_AfterAStore_Throws_TheStoreMayStillBeInTheBuffer()
        {
            _word = StWord;
            _requests.Store(0x0000_1000u, AsiSupervisorData, CacheablePte, pteKnown: true);
            _instruction += 5;
            _requests.InstructionFill(0x0000_3000u, AsiSupervisorInstruction, CacheablePte);

            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: false));
        }

        [Test]
        public void AnInstructionFill_RightAfterADataFill_Throws_ThePipelineFetchesAhead()
        {
            _requests.DataFill(0x0000_2000u, AsiSupervisorData, CacheablePte);
            _instruction += 2;
            _requests.InstructionFill(0x0000_3000u, AsiSupervisorInstruction, CacheablePte);

            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: false));
        }

        /// <summary>
        /// The SPARCstation 4 PROM's read of the MFAR at 0xFFD2E668 (measured): the walk for the
        /// page of the fetch, then the fill of the line at 0xFFD2E660.
        /// </summary>
        [Test]
        public void AnInstructionFill_RightAfterItsOwnTableWalk_IsLast()
        {
            _requests.CpuSupervisor = () => true;
            _requests.TableWalk(0x01FF_F000u);
            _requests.TableWalk(0x01FE_EFFCu);
            _requests.TableWalk(0x01FE_EBD0u);
            _requests.TableWalk(0x01FE_E9B8u);
            _requests.InstructionFill(0x01FC_1660u, AsiSupervisorInstruction, CacheablePte);
            _instruction += 2;

            Sun4mIommu.MemoryRequest r = _requests.LastRequest(forAddress: true);

            Assert.That(r.Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read256));
            Assert.That(r.PhysicalAddress, Is.EqualTo(0x01FC_1660u));
        }

        [Test]
        public void AnInstructionFill_AfterADataAccessWalk_Throws_WithOrWithoutItsOwnWalk()
        {
            _requests.CpuSupervisor = () => true;
            _requests.TableWalk(0x0000_4008u);
            _instruction += 1;
            _requests.InstructionFill(0x0000_3000u, AsiSupervisorInstruction, CacheablePte);
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: false), "the walk of the instruction before");

            _requests.Reset();
            _requests.TableWalk(0x0000_4008u);
            _instruction += 1;
            _requests.TableWalk(0x0000_4010u);
            _requests.InstructionFill(0x0000_3000u, AsiSupervisorInstruction, CacheablePte);
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: false), "behind the fetch's own walk");
        }

        [Test]
        public void TheMfar_OfALineFill_IsKnownOnlyAtTheStartOfTheLine()
        {
            _requests.InstructionFill(0x0000_3020u, AsiSupervisorInstruction, CacheablePte);
            Assert.That(_requests.LastRequest(forAddress: true).PhysicalAddress, Is.EqualTo(0x0000_3020u), "32-byte line");
            _requests.InstructionFill(0x0000_3030u, AsiSupervisorInstruction, CacheablePte);
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: true));

            _instruction += 3;
            _requests.DataFill(0x0000_3030u, AsiSupervisorData, CacheablePte);
            Assert.That(_requests.LastRequest(forAddress: true).PhysicalAddress, Is.EqualTo(0x0000_3030u), "16-byte line");
            _requests.DataFill(0x0000_3038u, AsiSupervisorData, CacheablePte);
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: true));
        }

        [Test]
        public void AnInstructionFill_WellAfterADataFill_IsLast()
        {
            _requests.DataFill(0x0000_2000u, AsiSupervisorData, CacheablePte);
            _instruction += 3;
            _requests.InstructionFill(0x0000_3000u, AsiSupervisorInstruction, CacheablePte);

            Assert.That(_requests.LastRequest(forAddress: false).Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read256));
        }

        [Test]
        public void ADvmaTransfer_IsTheLastRequest_AndWhatTheRegistersShowForItThrows()
        {
            _requests.InstructionFill(0x0000_3000u, AsiSupervisorInstruction, CacheablePte);
            _instruction += 3;
            // An SBus master's transfer is a request to memory too (CP, Figure 5.22): it is last.
            _requests.DvmaRequest(0x0012_3000u, isWrite: false);

            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: false));
            Assert.That(ex!.Message, Does.Contain("DVMA"), "it throws because the last request is DVMA, not for another reason");

            // The next CPU request is last again.
            _instruction += 3;
            _requests.InstructionFill(0x0000_4000u, AsiSupervisorInstruction, CacheablePte);
            Assert.That(_requests.LastRequest(forAddress: false).Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read256));
        }

        [Test]
        public void AWalk_WithNoCpuMode_AnAtomicStore_OrNoPte_Throw()
        {
            Assert.Throws<NotSupportedException>(() => _requests.TableWalk(0x0000_4000u), "S of a walk is the CPU's mode, and none is given");

            _instruction++;
            _word = SwapWord;
            _requests.Store(0x0000_6000u, AsiSupervisorData, CacheablePte, pteKnown: true);
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: false), "atomic");

            _instruction++;
            _word = StWord;
            _requests.Store(0x0000_7000u, 0x20, 0, pteKnown: false);
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: false), "no PTE gives C");
        }

        [Test]
        public void AnUncachedLoad_IsRd64_WithItsPteCBitAndAddress()
        {
            _requests.UncachedRead(0x0000_5008u, AsiSupervisorData, NonCacheablePte, pteKnown: true, fetch: false);

            Sun4mIommu.MemoryRequest r = _requests.LastRequest(forAddress: true);

            Assert.That(r.Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read64), "Table 46: d.rd.8b is the only read that fills no line");
            Assert.That(r.Cacheable, Is.False);
            Assert.That(r.Supervisor, Is.True);
            Assert.That(r.PhysicalAddress, Is.EqualTo(0x0000_5008u));
        }

        [Test]
        public void AnUncachedFetch_IsRd64()
        {
            _requests.UncachedRead(0x0000_6000u, AsiSupervisorInstruction, NonCacheablePte, pteKnown: true, fetch: true);

            Assert.That(_requests.LastRequest(forAddress: false).Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read64));
        }

        [Test]
        public void AnUncachedLoad_AfterAStore_IsLast_TheBufferIsEmptiedFirst()
        {
            // ASSUMPTION (2026-11-02): the write buffer is emptied before a read that is not
            // cached, as 6.4 says it is before a miss fill.
            _word = StWord;
            _requests.Store(0x0000_1000u, AsiSupervisorData, CacheablePte, pteKnown: true);
            _instruction++;
            _word = LdWord;
            _requests.UncachedRead(0x0000_5008u, AsiSupervisorData, NonCacheablePte, pteKnown: true, fetch: false);

            Sun4mIommu.MemoryRequest r = _requests.LastRequest(forAddress: true);

            Assert.That(r.Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read64));
            Assert.That(r.PhysicalAddress, Is.EqualTo(0x0000_5008u));
        }

        [Test]
        public void AWalkRead_AfterAStore_IsLast_Rd64_WithCClear_AndTheCpuMode()
        {
            bool supervisor = true;
            _requests.CpuSupervisor = () => supervisor;
            _word = StWord;
            _requests.Store(0x0000_1000u, AsiSupervisorData, CacheablePte, pteKnown: true);
            _instruction++;
            _requests.TableWalk(0x0000_4008u);

            Sun4mIommu.MemoryRequest r = _requests.LastRequest(forAddress: true);

            Assert.That(r.Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read64), "the buffer is emptied first (ASSUMPTION 2026-11-02)");
            Assert.That(r.Cacheable, Is.False, "page 131: walk accesses are never cached, so never mapped cacheable");
            Assert.That(r.Supervisor, Is.True, "page 97: S is the CPU's mode");
            Assert.That(r.FromCpu, Is.True, "Table 43: a walk from a fetch or data reference is the CPU's");
            Assert.That(r.PhysicalAddress, Is.EqualTo(0x0000_4008u));

            supervisor = false;
            _instruction++;
            _requests.TableWalkWrite(0x0000_4010u);
            r = _requests.LastRequest(forAddress: true);
            Assert.That(r.Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Write32));
            Assert.That(r.Supervisor, Is.False);
            Assert.That(r.Cacheable, Is.False);
        }

        [Test]
        public void TheMfar_OfAWalkReadNotDoublewordAligned_Throws()
        {
            _requests.CpuSupervisor = () => true;
            _requests.TableWalk(0x0000_4004u);

            Assert.That(_requests.LastRequest(forAddress: false).Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read64));
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: true));
        }

        [Test]
        public void TheMfar_OfAnUncachedReadNotDoublewordAligned_Throws()
        {
            _requests.UncachedRead(0x0000_5004u, AsiSupervisorData, NonCacheablePte, pteKnown: true, fetch: false);

            Assert.That(_requests.LastRequest(forAddress: false).Type, Is.EqualTo(Sun4mIommu.MemoryRequestType.Read64), "the MFSR is settled");
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: true), "whether the MFAR keeps PA bits 2:0 is not given");
        }

        [Test]
        public void NothingRecorded_Throws_AndDevicesAreNotMemory()
        {
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: false));

            _word = StWord;
            _requests.Store(0x7100_0000u, AsiSupervisorData, NonCacheablePte, pteKnown: true);
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: false), "a device store is not a memory request");

            _requests.Reset();
            _requests.Store(0x0000_1000u, AsiSupervisorData, CacheablePte, pteKnown: true);
            _requests.Reset();
            Assert.Throws<NotSupportedException>(() => _requests.LastRequest(forAddress: false), "reset forgets");
        }

        [Test]
        public void TheMfsr_PacksFigure522_TheMfarDropsBit31()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(_mmu, Base)
            {
                LastMemoryRequest = forAddress => new Sun4mIommu.MemoryRequest(
                    Sun4mIommu.MemoryRequestType.Write64, supervisor: true, fromCpu: true, bootMode: true, cacheable: true, 0x8123_4560u),
            };

            // S 24, CP 23, BM 12, C 11, Type 7:4 = 0xC; ERR, ME, ATO and PERR clear.
            Assert.That(Read(cs, 0x1050), Is.EqualTo(0x0180_18C0u));
            Assert.That(Read(cs, 0x1054), Is.EqualTo(0x0123_4560u), "Table 33: bit 31 reads zero");
        }

        [Test]
        public void TheMfar_AsksForTheAddress_TheMfsrDoesNot()
        {
            bool askedForAddress = false;
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(_mmu, Base)
            {
                LastMemoryRequest = forAddress =>
                {
                    askedForAddress = forAddress;
                    return new Sun4mIommu.MemoryRequest(Sun4mIommu.MemoryRequestType.Read128, false, true, false, false, 0);
                },
            };

            Read(cs, 0x1050);
            Assert.That(askedForAddress, Is.False);
            Read(cs, 0x1054);
            Assert.That(askedForAddress, Is.True);
        }

        [Test]
        public void AWriteOfTheMfsr_GoesToTheMachine_AndAReadThrowsUntilTheNextRequest()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(_mmu, Base)
            {
                LastMemoryRequest = _requests.LastRequest,
                MemoryFaultWritten = (address, value) => _requests.FaultRegisterWritten(),
            };
            _word = StWord;
            _requests.Store(0x0000_1000u, AsiSupervisorData, CacheablePte, pteKnown: true);

            Write(cs, 0x1050, 0x0180_00B0u);
            Assert.Throws<NotSupportedException>(() => Read(cs, 0x1050), "what a written value does is not given");
            Assert.Throws<NotSupportedException>(() => Read(cs, 0x1054));

            _instruction++;
            _requests.Store(0x0000_2000u, AsiSupervisorData, CacheablePte, pteKnown: true);
            Assert.That(Read(cs, 0x1054), Is.EqualTo(0x0000_2000u), "pages 96, 98: the next request loads both registers");
        }

        [Test]
        public void TheAfsr_WithNoFault_ReadsItsHardwiredBits_AndTakesAWriteOfNoFault()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(_mmu, Base);

            // Figure 5.19: bits 23:20 forced to binary 1000; everything else zero after reset (10.2).
            Assert.That(Read(cs, 0x1000), Is.EqualTo(0x0080_0000u));
            Write(cs, 0x1000, 0x0080_0000u);
            Assert.That(Read(cs, 0x1000), Is.EqualTo(0x0080_0000u));

            // Zero outside bits 23:20: every reading of a write leaves it holding no fault.
            Write(cs, 0x1000, 0);
            Assert.That(Read(cs, 0x1000), Is.EqualTo(0x0080_0000u));

            Assert.Throws<NotSupportedException>(() => Write(cs, 0x1000, 0x8000_0000u), "what writing ERR does is not given");
            Assert.Throws<NotSupportedException>(() => Write(cs, 0x1000, 0x0000_0001u), "bits 16:0 should be written as zero");
            // The AFAR keeps its last value, zero from reset, while no fault loads it (ASSUMPTION,
            // decided 2026-11-02; page 95 does not say what it reads with no error held).
            Assert.That(Read(cs, 0x1004), Is.EqualTo(0u), "page 95: only a fault loads the AFAR; 10.2: zero from reset");
            Assert.Throws<NotSupportedException>(() => Write(cs, 0x1004, 0));
        }

        [Test]
        public void ASupervisorByteWriteFault_ReadsAsTheSs5PromExpects_AndRaisesTheLevel15Request()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(_mmu, Base);
            int raised = 0;
            int dropped = 0;
            cs.OnModuleErrorChanged += asserted =>
            {
                if (asserted)
                {
                    raised++;
                }
                else
                {
                    dropped++;
                }
            };

            // Page 198: an error acknowledge on a CPU write sets BE, ERR, SIZE, ~RD, FAV and saves
            // the PA. The SS5 PROM's own test of a byte write to E_CSR expects exactly these.
            cs.RecordAsyncWriteFault(0x7840_0010u, timeout: false, widthBytes: 1, supervisor: true);
            Assert.That(raised, Is.EqualTo(1), "page 198: cause L15 interrupt");
            Assert.That(Read(cs, 0x1004), Is.EqualTo(0x7840_0010u), "page 198: save PA in AFAR");
            Assert.That(Read(cs, 0x1000), Is.EqualTo(0x9382_0000u), "ERR, BE, SIZE 001, S, forced 1000, FAV");

            // The read empties it and drops the request (ASSUMPTION, Ronny's decision of
            // 2026-11-02, as on the microSPARC-I); the AFAR keeps the PA.
            Assert.That(dropped, Is.EqualTo(1));
            Assert.That(Read(cs, 0x1000), Is.EqualTo(0x0080_0000u));
            Assert.That(Read(cs, 0x1004), Is.EqualTo(0x7840_0010u));
            // The PROM then writes 0, and reads both again in its routine at offset 0xBA5C.
            Write(cs, 0x1000, 0);
            Assert.That(Read(cs, 0x1000), Is.EqualTo(0x0080_0000u));
            Assert.That(dropped, Is.EqualTo(1));
            Assert.That(raised, Is.EqualTo(1));
        }

        [Test]
        public void AWriteOfTheAfsr_WhileItHoldsAFaultNotYetRead_Throws()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(_mmu, Base);
            cs.RecordAsyncWriteFault(0x7840_0010u, timeout: false, widthBytes: 1, supervisor: true);

            Assert.Throws<NotSupportedException>(() => Write(cs, 0x1000, 0), "what a write does to a held fault is not given");
        }

        [Test]
        public void AUserWordWriteTimeout_SetsTo_AndASecondFaultWhileOneIsHeld_Throws()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(_mmu, Base);

            cs.RecordAsyncWriteFault(0x8000_0004u, timeout: true, widthBytes: 4, supervisor: false);
            Assert.That(Read(cs, 0x1004), Is.EqualTo(0x0000_0004u), "Figure 5.20: bit 31 reads zero");
            Assert.That(Read(cs, 0x1000), Is.EqualTo(0xA082_0000u), "ERR, TO, SIZE 000, S clear, forced 1000, FAV");

            cs.RecordAsyncWriteFault(0x8000_0008u, timeout: true, widthBytes: 4, supervisor: false);
            Assert.Throws<NotSupportedException>(
                () => cs.RecordAsyncWriteFault(0x0000_0008u, timeout: false, widthBytes: 2, supervisor: true),
                "whether the AFAR keeps the first fault once ME is set is not given");
            Assert.Throws<NotSupportedException>(
                () => new MicroSparc2ControlSpace(_mmu, Base).RecordAsyncWriteFault(0, timeout: false, widthBytes: 8, supervisor: true),
                "no SIZE code is given for 8 bytes");
        }

        [Test]
        public void AResetClearsAHeldFault()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(_mmu, Base);
            cs.RecordAsyncWriteFault(0x7840_0010u, timeout: false, widthBytes: 2, supervisor: true);

            cs.Reset();
            Assert.That(Read(cs, 0x1000), Is.EqualTo(0x0080_0000u), "10.2: every field but 23:20 resets to zero");
            Assert.That(Read(cs, 0x1004), Is.EqualTo(0u));
        }

        [Test]
        public void TheVaMaskRegister_ThrowsUntilTheMachineGivesAMaskId_AndTakesOnlyTable38()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(_mmu, Base);

            Assert.Throws<NotSupportedException>(() => Read(cs, 0x3018), "the part fitted is not known");
            Assert.Throws<ArgumentOutOfRangeException>(() => cs.MaskId = 0x21, "not in Table 38");

            cs.MaskId = 0x11;
            Assert.That(Read(cs, 0x3018), Is.EqualTo(0x1100_0000u), "page 111: mask ID in bits 31:24");
        }

        [Test]
        public void AWriteOfTheMfsrOrMfar_Throws()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(_mmu, Base);

            Assert.Throws<NotSupportedException>(() => Write(cs, 0x1050, 0));
            Assert.Throws<NotSupportedException>(() => Write(cs, 0x1054, 0));
        }

        private static uint Read(MicroSparc2ControlSpace cs, uint offset)
        {
            uint a = Base + offset;
            return (uint)((cs.ReadByte(a) << 24) | (cs.ReadByte(a + 1) << 16) | (cs.ReadByte(a + 2) << 8) | cs.ReadByte(a + 3));
        }

        private static void Write(MicroSparc2ControlSpace cs, uint offset, uint value)
        {
            uint a = Base + offset;
            cs.WriteByte(a, (byte)(value >> 24));
            cs.WriteByte(a + 1, (byte)(value >> 16));
            cs.WriteByte(a + 2, (byte)(value >> 8));
            cs.WriteByte(a + 3, (byte)value);
        }
    }
}
