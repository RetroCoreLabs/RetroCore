//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Chips.Sun.Sun4mBus;
using RetroCore.CPU.SPARC;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The SPARCstation 5 machine on its microSPARC-II CPU and MMU.
    /// </summary>
    [TestFixture]
    public class Sun4mSs5MachineTests
    {
        /// <summary>
        /// After reset the CPU is at PC 0 with the microSPARC-II's PSR identity, and the first
        /// fetch reaches the boot PROM through boot mode (manual Table 40).
        /// </summary>
        [Test]
        public void Reset_FetchesThePromAtPcZero()
        {
            // sethi %hi(0x12345000), %g1 at PROM offset 0, then a nop.
            byte[] prom = new byte[0x1000];
            prom[0] = 0x03; prom[1] = 0x04; prom[2] = 0x8D; prom[3] = 0x14;
            prom[4] = 0x01; prom[5] = 0x00; prom[6] = 0x00; prom[7] = 0x00;
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);

            Assert.That(machine.Sparc.State.PC, Is.EqualTo(0u));
            Assert.That(machine.Sparc.State.PSR >> 24, Is.EqualTo(0x04u), "PSR IMPL 0, VER 4 (manual page 48)");
            Assert.That(machine.Mmu.BootMode, Is.True);

            machine.Step();

            Assert.That(machine.Sparc.State.PC, Is.EqualTo(4u));
            Assert.That(machine.Sparc.Registers.G1, Is.EqualTo(0x1234_5000u));
        }

        /// <summary>
        /// An MFSR read followed by a JMPL: the fetch path the instruction queue can take before
        /// the read ends at the JMPL's delay slot. The JMPL computes its target in E (manual page
        /// 35), and with a data reference and a fetch both waiting the data reference is
        /// translated first (Table 39, page 116), so the target fetch comes after the read.
        /// </summary>
        /// <remarks>
        /// Past the delay slot sits a conditional branch, which the fetch check refuses, and the
        /// target is DRAM at 0x1000, which a fetch would read from main memory. With the rule the
        /// check reaches neither, and the read then fails on the record instead: nothing has been
        /// asked of memory since reset.
        /// </remarks>
        [Test]
        public void MfsrRead_ThenJmpl_TheJumpTargetIsNotOnTheFetchPath()
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x031C_0000u,   // 00 sethi %hi(0x70000000), %g1
                0x81C0_6040u,   // 04 jmpl %g1 + 0x40, %g0  (out of the boot-mode alias, to PA 0x70000040)
                0x0100_0000u,   // 08 nop
            };
            uint[] atPhysical =
            {
                0x2104_0004u,   // 40 sethi %hi(0x10001000), %l0
                0xA014_2050u,   // 44 or %l0, 0x50, %l0      (the MFSR)
                0x0700_0004u,   // 48 sethi %hi(0x1000), %g3  (a DRAM address)
                0xC0A0_0080u,   // 4C sta %g0, [%g0] 4        (PCR = 0: boot mode and the MMU off)
                0xC884_0400u,   // 50 lda [%l0] 0x20, %g4
                0x81C0_E000u,   // 54 jmpl %g3, %g0
                0x0100_0000u,   // 58 nop
                0x1280_0001u,   // 5C bne .+4: never fetched before the read
            };
            Place(prom, 0x00, code);
            Place(prom, 0x40, atPhysical);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);

            for (int i = 0; i < 7; i++)
            {
                machine.Step();
            }
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(0x7000_0050u), "at the MFSR read");
            Assert.That(machine.Mmu.BootMode, Is.False);

            NotSupportedException? e = Assert.Throws<NotSupportedException>(() => machine.Step());
            Assert.That(e!.Message, Does.Contain("since reset"), "the path ended at the delay slot");
        }

        /// <summary>
        /// The VA mask register reads the fitted chip's mask ID in bits 31:24 (manual Table 38,
        /// page 111): 2.4 (0x24) unless the cpu-mask option names another revision.
        /// </summary>
        [TestCase(null, 0x2400_0000u)]
        [TestCase("1.0", 0x0000_0000u)]
        [TestCase("1.1", 0x1100_0000u)]
        [TestCase("2.0", 0x2000_0000u)]
        [TestCase("3.0", 0x3000_0000u)]
        public void TheVaMaskRegister_ReadsTheCpuMaskOption(string? revision, uint expected)
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x2104_000Cu,   // 00 sethi %hi(0x10003000), %l0
                0xA014_2018u,   // 04 or %l0, 0x18, %l0      (the VA mask register)
                0xC884_0400u,   // 08 lda [%l0] 0x20, %g4
            };
            Place(prom, 0x00, code);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);
            if (revision != null)
            {
                machine.ConfigureFromArgs(new[] { "--cpu-mask=" + revision });
            }

            for (int i = 0; i < 3; i++)
            {
                machine.Step();
            }

            Assert.That(machine.Sparc.Registers.G4, Is.EqualTo(expected));
        }

        /// <summary>
        /// A byte store to <c>0x71400002</c> reaches the 82077's digital output register: the 89C105
        /// places the floppy controller core at <c>0x71400000</c>, DOR at +2 (NCR89C105 Table 6-15).
        /// The SS5 PROM writes it at <c>0xFFD16898</c>.
        /// </summary>
        [Test]
        public void AByteStoreTo71400002_ReachesTheFloppyControllerDor()
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x211C_5000u,   // 00 sethi %hi(0x71400000), %l0
                0xA014_2002u,   // 04 or %l0, 0x2, %l0       (the DOR)
                0x8210_200Cu,   // 08 or %g0, 0xC, %g1
                0xC2AC_0400u,   // 0C stba %g1, [%l0] 0x20
            };
            Place(prom, 0x00, code);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);
            uint seenOffset = 0xFFFF_FFFFu;
            byte seenValue = 0;
            bool seenWrite = false;
            machine.FloppyController.OnRegisterAccess += (offset, value, isWrite) =>
            {
                seenOffset = offset;
                seenValue = value;
                seenWrite = isWrite;
            };

            for (int i = 0; i < 4; i++)
            {
                machine.Step();
            }

            Assert.That(seenOffset, Is.EqualTo(2u), "DOR at +2");
            Assert.That(seenValue, Is.EqualTo(0x0C));
            Assert.That(seenWrite, Is.True);
        }

        /// <summary>
        /// The AFX card present register at <c>0x6E000000</c> reads bit 0 clear: no S24 is in the
        /// AFX connector, so the PROM's afx-slot-empty? ("afx_present-pa obmem spacec@ 1 and 0=")
        /// answers true. The SS5 PROM reads it at <c>0xFFD265F8</c> after probing the ESP.
        /// </summary>
        [Test]
        public void TheAfxCardPresentRegister_ReadsNoCard()
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x211B_8000u,   // 00 sethi %hi(0x6E000000), %l0
                0x8810_20FFu,   // 04 or %g0, 0xFF, %g4
                0xC88C_0400u,   // 08 lduba [%l0] 0x20, %g4
            };
            Place(prom, 0x00, code);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);

            for (int i = 0; i < 3; i++)
            {
                machine.Step();
            }

            Assert.That(machine.Sparc.Registers.G4 & 1u, Is.Zero, "bit 0: no S24 fitted");
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(0x0Cu), "no trap");
        }

        /// <summary>
        /// The SCSI DMA2 port answers at <c>0x78400000</c> (espdma@5,8400000 on a real SS5): its
        /// D_CSR reads D_DEV_ID 1010, the DMA2 core, in bits 31:28 (NCR89C100). The SS5 PROM reads it
        /// at <c>0xFFD16718</c> when it probes espdma.
        /// </summary>
        // The PROM's power-on self-test adds +infinity to -infinity with every FP trap enabled
        // and expects tt 8 (PROM offset 0x2BB4); the host-float FPU never traps.
        [Test]
        public void TheFpu_IsTheMicroSparc2s()
        {
            Sun4mSs5Machine machine = new Sun4mSs5Machine(new byte[0x1000]);

            Assert.That(machine.Sparc.Fpu, Is.EqualTo(SparcFpuModel.MicroSparc2));
            Assert.That((machine.Sparc.State.FSR >> 17) & 7, Is.EqualTo(4u), "FSR version 4 (User's Manual Table 6)");
        }

        // The PROM's own user timer test (ss5.bin offsets 0x6648 and 0x672C): user timer mode on
        // and running, the count zeroed, then two LDDs of it with five instructions between. The
        // second must be larger.
        [Test]
        public void TheUserTimer_StepsBetweenTwoReadsFiveInstructionsApart()
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x211C_7440u,   // 00 sethi %hi(0x71D10000), %l0
                0xA014_2010u,   // 04 or %l0, 0x10, %l0
                0xA210_2001u,   // 08 mov 1, %l1
                0xE2A4_0400u,   // 0C sta %l1, [%l0] 0x20         timer configuration: user timer
                0x211C_7400u,   // 10 sethi %hi(0x71D00000), %l0
                0xA014_200Cu,   // 14 or %l0, 0xC, %l0
                0xE2A4_0400u,   // 18 sta %l1, [%l0] 0x20         user timer start/stop: run
                0x211C_7400u,   // 1C sethi %hi(0x71D00000), %l0
                0xA410_0000u,   // 20 clr %l2
                0xA610_0000u,   // 24 clr %l3
                0xE4BC_0400u,   // 28 stda %l2, [%l0] 0x20        count = 0
                0xAE10_2003u,   // 2C mov 3, %l7
                0xE49C_0400u,   // 30 ldda [%l0] 0x20, %l2
                0x0100_0000u,   // 34 nop
                0x0100_0000u,   // 38 nop
                0x0100_0000u,   // 3C nop
                0x0100_0000u,   // 40 nop
                0x0100_0000u,   // 44 nop
                0xE89C_0400u,   // 48 ldda [%l0] 0x20, %l4
            };
            // The PROM runs this long after power-on; 64 NOPs first let the timer's scheduling
            // start (its first call only takes the time it starts from, see BUGS.md).
            const int Lead = 64;
            uint[] nops = new uint[Lead];
            for (int i = 0; i < Lead; i++)
            {
                nops[i] = 0x0100_0000u;
            }
            Place(prom, 0x00, nops);
            Place(prom, Lead * 4, code);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);

            for (int i = 0; i < Lead + code.Length; i++)
            {
                machine.Step();
            }

            Assert.That(machine.Sparc.Registers.L5, Is.GreaterThan(machine.Sparc.Registers.L3), "count low word, second read");
        }

        // An instruction fetched from the boot PROM is four byte cycles on the 89C105's 8-bit EBus
        // (NCR89C105 SBus section), each 11 SBus clocks (Figure 6-27). TRCR SBSP is 0 after reset,
        // two CPU clocks to an SBus clock (User's Manual Table 29), so 88 clocks plus the nop's 1.
        // The PROM's processor counter interrupt test waits about 2.1 s in a loop it runs from the
        // PROM (offset 0x6988); without this wait the loop ended long before the interrupt.
        [Test]
        public void Step_NopFetchedFromThePromTakesFourEpromByteCycles()
        {
            byte[] prom = new byte[0x1000];
            Place(prom, 0x00, new[] { 0x0100_0000u, 0x0100_0000u });
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);
            long before = machine.DeviceScheduler!.CurrentTick;

            machine.Step();

            Assert.That(machine.DeviceScheduler.CurrentTick - before, Is.EqualTo(89L));
        }

        // The PROM's limit-bit test (ss5.bin offset 0x67A4): with the user timer running, write
        // the count as 0x7FFFFFFF:FFFFFFFF, run five instructions, read it back and expect L, bit 31
        // of the MSW. The read samples the count at its acknowledge, 17 SBus clocks after the
        // strobe (NCR89C105 Figure 6-37), so a 500 ns step falls between the write and the sample.
        [Test]
        public void TheUserTimer_SetsLWhenACountOfAllOnesSteps()
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x211C_7440u,   // 00 sethi %hi(0x71D10000), %l0
                0xA014_2010u,   // 04 or %l0, 0x10, %l0
                0xA210_2001u,   // 08 mov 1, %l1
                0xE2A4_0400u,   // 0C sta %l1, [%l0] 0x20         timer configuration: user timer
                0x211C_7400u,   // 10 sethi %hi(0x71D00000), %l0
                0xA014_200Cu,   // 14 or %l0, 0xC, %l0
                0xE2A4_0400u,   // 18 sta %l1, [%l0] 0x20         user timer start/stop: run
                0x211C_7400u,   // 1C sethi %hi(0x71D00000), %l0
                0x251F_FFFFu,   // 20 sethi %hi(0x7FFFFC00), %l2
                0xA414_A3FFu,   // 24 or %l2, 0x3FF, %l2
                0xA610_3FFFu,   // 28 mov -1, %l3
                0xE4BC_0400u,   // 2C stda %l2, [%l0] 0x20        count = 0x7FFFFFFF:FFFFFFFF
                0x0100_0000u,   // 30 nop
                0x0100_0000u,   // 34 nop
                0x0100_0000u,   // 38 nop
                0x0100_0000u,   // 3C nop
                0x2320_0000u,   // 40 sethi %hi(0x80000000), %l1
                0xE49C_0400u,   // 44 ldda [%l0] 0x20, %l2
            };
            // 64 NOPs first, as in TheUserTimer_StepsBetweenTwoReadsFiveInstructionsApart.
            const int Lead = 64;
            uint[] nops = new uint[Lead];
            for (int i = 0; i < Lead; i++)
            {
                nops[i] = 0x0100_0000u;
            }
            Place(prom, 0x00, nops);
            Place(prom, Lead * 4, code);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);

            for (int i = 0; i < Lead + code.Length; i++)
            {
                machine.Step();
            }

            Assert.That(machine.Sparc.Registers.L2 & 0x8000_0000u, Is.Not.Zero, "L, bit 31 of the MSW");
        }

        [Test]
        public void TheScsiDma2Csr_ReadsTheDma2DeviceId()
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x211E_1000u,   // 00 sethi %hi(0x78400000), %l0
                0xC884_0400u,   // 04 lda [%l0] 0x20, %g4
            };
            Place(prom, 0x00, code);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);

            machine.Step();
            machine.Step();

            Assert.That(machine.Sparc.Registers.G4 >> 28, Is.EqualTo(0xAu), "D_DEV_ID 1010");
        }

        /// <summary>
        /// The Ethernet DMA2 channel answers at <c>0x78400010</c> (ledma@5,8400010 on a real SS5): the
        /// PROM's reset of it (offset 0x6FDC) writes E_CSR bit 7 and then 0, and E_CSR reads E_DEV_ID
        /// 1010 in bits 31:28 (NCR89C100).
        /// </summary>
        [Test]
        public void TheEthernetDma2Csr_TakesThePromsResetAndReadsTheDma2DeviceId()
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x111E_1000u,   // 00 sethi %hi(0x78400000), %o0
                0x9012_2010u,   // 04 or %o0, 0x10, %o0
                0x9210_2080u,   // 08 mov 0x80, %o1
                0xD2A2_0400u,   // 0C sta %o1, [%o0] 0x20     E_CSR: reset
                0xC0A2_0400u,   // 10 sta %g0, [%o0] 0x20     E_CSR: 0
                0xC882_0400u,   // 14 lda [%o0] 0x20, %g4
            };
            Place(prom, 0x00, code);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);

            for (int i = 0; i < code.Length; i++)
            {
                machine.Step();
            }

            Assert.That(machine.Sparc.Registers.G4 >> 28, Is.EqualTo(0xAu), "E_DEV_ID 1010");
            Assert.That(machine.Sparc.Registers.G4 & 0x80u, Is.Zero, "E_RESET written back to 0");
        }

        /// <summary>
        /// A byte write the E_CSR refuses is recorded in the AFSR and AFAR and raises ME, as the
        /// PROM's own test at offset 0x436C expects (page 198); the read of the AFSR drops ME
        /// again (ASSUMPTION, Ronny's decision of 2026-11-02).
        /// </summary>
        [Test]
        public void ARefusedByteWrite_IsRecordedInTheAfsrAndAfar_AndRaisesTheModuleErrorUntilTheAfsrIsRead()
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x111E_1000u,   // 00 sethi %hi(0x78400000), %o0
                0x9012_2010u,   // 04 or %o0, 0x10, %o0
                0xD2AA_0400u,   // 08 stba %o1, [%o0] 0x20    E_CSR takes no byte write
                0x191C_7840u,   // 0C sethi %hi(0x71E10000), %o4
                0xCC83_0400u,   // 10 lda [%o4] 0x20, %g6     system interrupt pending
                0x1504_0004u,   // 14 sethi %hi(0x10001000), %o2
                0x9612_A004u,   // 18 or %o2, 4, %o3
                0xC882_C400u,   // 1C lda [%o3] 0x20, %g4     AFAR
                0xCA82_8400u,   // 20 lda [%o2] 0x20, %g5     AFSR
                0xCE83_0400u,   // 24 lda [%o4] 0x20, %g7     system interrupt pending again
            };
            Place(prom, 0x00, code);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);

            for (int i = 0; i < code.Length; i++)
            {
                machine.Step();
            }

            Assert.That(machine.Sparc.Registers.G4, Is.EqualTo(0x7840_0010u), "page 198: save PA in AFAR");
            Assert.That(machine.Sparc.Registers.G5, Is.EqualTo(0x9382_0000u), "ERR, BE, byte, S, forced 1000, FAV");
            Assert.That(machine.Sparc.Registers.G6 & (1u << 30), Is.Not.Zero, "ME, NCR89C105 Figure 6-11 bit 30");
            Assert.That(machine.Sparc.Registers.G7 & (1u << 30), Is.Zero, "the AFSR read drops the request");
        }

        /// <summary>
        /// The DMA2 parallel port's P_CSR at 0x7C800000 takes the PROM's reset and then reads with
        /// the bits its test at offset 0x44D4 checks (0, 1, 2, 3 and 6) clear.
        /// </summary>
        [Test]
        public void TheParallelPortCsr_TakesThePromsReset_AndReadsWithTheCheckedBitsClear()
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x111F_2000u,   // 00 sethi %hi(0x7C800000), %o0
                0x9210_2080u,   // 04 mov 0x80, %o1
                0xD2A2_0400u,   // 08 sta %o1, [%o0] 0x20     P_CSR: reset
                0xC0A2_0400u,   // 0C sta %g0, [%o0] 0x20     P_CSR: 0
                0xC882_0400u,   // 10 lda [%o0] 0x20, %g4
            };
            Place(prom, 0x00, code);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);

            for (int i = 0; i < code.Length; i++)
            {
                machine.Step();
            }

            Assert.That(machine.Sparc.Registers.G4 & 0x4Fu, Is.Zero, "the bits the PROM checks after its reset");
            Assert.That(machine.Sparc.Registers.G4 & 0x80u, Is.Zero, "P_RESET written back to 0");
        }

        /// <summary>
        /// An SBus master's DVMA goes through the microSPARC-II IOMMU to main memory: the PROM-style
        /// set-up of the IOCR, the IBAR and one IOPTE, then an ESP read and write of that page, and
        /// an error acknowledge for a page whose IOPTE is not valid (manual 5.7, page 115, page 198).
        /// </summary>
        [Test]
        public void EspDvma_GoesThroughTheIommuToMainMemory_AndAnInvalidIopteRefusesIt()
        {
            byte[] prom = new byte[0x1000];
            uint[] code =
            {
                0x1104_0000u,   // 00 sethi %hi(0x10000000), %o0
                0x9210_2001u,   // 04 mov 1, %o1
                0xD2A2_0400u,   // 08 sta %o1, [%o0] 0x20     IOCR: ME, RANGE 0
                0x1300_0400u,   // 0C sethi %hi(0x00100000), %o1
                0x9412_2004u,   // 10 or %o0, 4, %o2
                0xD2A2_8400u,   // 14 sta %o1, [%o2] 0x20     IBAR: the table at PA 0x01000000
                0x1700_400Fu,   // 18 sethi %hi(0x01003FFC), %o3
                0x9612_E3FCu,   // 1C or %o3, 0x3FC, %o3
                0x1900_0100u,   // 20 sethi %hi(0x00040006), %o4
                0x9813_2006u,   // 24 or %o4, 6, %o4
                0xD8A2_C400u,   // 28 sta %o4, [%o3] 0x20     IOPTE for 0xFFFFF000: PA 0x00400000, W, V
                0x1B00_1000u,   // 2C sethi %hi(0x00400000), %o5
                0x0328_6CB0u,   // 30 sethi %hi(0xA1B2C3D4), %g1
                0x8210_63D4u,   // 34 or %g1, 0x3D4, %g1
                0x8413_6010u,   // 38 or %o5, 0x10, %g2
                0xC2A0_8400u,   // 3C sta %g1, [%g2] 0x20     PA 0x00400010
                0x0700_0007u,   // 40 sethi %hi(0x1FC5), %g3
                0x8610_E3C5u,   // 44 or %g3, 0x3C5, %g3
                0x0900_0004u,   // 48 sethi %hi(0x1000), %g4
                0xC6A1_0080u,   // 4C sta %g3, [%g4] 0x04     TRCR: WP 63, TC, TLBRC 5
            };
            Place(prom, 0x00, code);
            Sun4mSs5Machine machine = new Sun4mSs5Machine(prom);
            for (int i = 0; i < code.Length; i++)
            {
                machine.Step();
            }
            SunESPBoardDmaRead read = machine.EspBoard.DmaRead!;
            SunESPBoardDmaWrite write = machine.EspBoard.DmaWrite!;

            Assert.That(read(0xFFFF_F012u, out byte b), Is.True);
            Assert.That(b, Is.EqualTo(0xC3), "DVMA 0xFFFFF012 is PA 0x00400012");

            Assert.That(write(0xFFFF_F013u, 0x5A), Is.True);
            Assert.That(machine.DramBanks[0].ReadByte(0x0040_0013u), Is.EqualTo(0x5A), "the write reached main memory");

            // The IOPTE for 0xFFFFE000 (PA 0x01003FF8) is zero: V clear, an error acknowledge.
            Assert.That(read(0xFFFF_E000u, out _), Is.False);
        }

        /// <summary>
        /// A cpu-mask value that is not a Table 38 revision is refused, not replaced.
        /// </summary>
        [Test]
        public void ACpuMaskNotInTable38_IsRefused()
        {
            Sun4mSs5Machine machine = new Sun4mSs5Machine(new byte[0x1000]);

            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--cpu-mask=2.3" }));
        }

        /// <summary>
        /// Diagnostic: disassembles <c>ss5.bin</c> from PROM offset SS5_DIS_FROM to SS5_DIS_TO (hex).
        /// </summary>
        [Test]
        [Explicit("Diagnostic disassembly of the SPARCstation 5 PROM")]
        public void Ss5Prom_Disassemble()
        {
            string promPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "Sun4m", "Roms", "ss5.bin");
            byte[] prom = File.ReadAllBytes(promPath);
            uint from = Convert.ToUInt32(Environment.GetEnvironmentVariable("SS5_DIS_FROM") ?? "0", 16);
            uint to = Convert.ToUInt32(Environment.GetEnvironmentVariable("SS5_DIS_TO") ?? "100", 16);
            for (uint off = from & ~3u; off < to && off + 3 < (uint)prom.Length; off += 4)
            {
                uint word = (uint)((prom[off] << 24) | (prom[off + 1] << 16) | (prom[off + 2] << 8) | prom[off + 3]);
                TestContext.Out.WriteLine($"  {0x7000_0000u + off:X8} {word:X8} {InstructionFormatter.Disassemble(0x7000_0000u + off, word)}");
            }
        }

        /// <summary>
        /// Diagnostic: runs <c>ss5.bin</c> (or <c>ss4.bin</c> with SS5_MODEL=ss4) and reports where it stops and why.
        /// </summary>
        [Test]
        [Explicit("Diagnostic run of the SPARCstation 5 PROM")]
        public void Ss5Prom_RunsAndReportsWhereItStops()
        {
            bool ss4 = Environment.GetEnvironmentVariable("SS5_MODEL") == "ss4";
            string promPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "Sun4m", "Roms", ss4 ? "ss4.bin" : "ss5.bin");
            Assert.That(File.Exists(promPath), Is.True, "PROM not found at " + promPath);
            byte[] prom = File.ReadAllBytes(promPath);
            Sun4mSs5Machine machine = ss4 ? new Sun4mSS4Machine(prom) : new Sun4mSs5Machine(prom);
            System.Text.StringBuilder ttya = new System.Text.StringBuilder();
            machine.SccConsole.OnChannelATransmit += b => ttya.Append(b >= 0x20 && b < 0x7F || b == 10 || b == 13 ? (char)b : '.');
            // SS5_LINE_TIMES: the instruction count at each line feed on ttya.
            long[] now = new long[1];
            if (Environment.GetEnvironmentVariable("SS5_LINE_TIMES") != null)
            {
                machine.SccConsole.OnChannelATransmit += b =>
                {
                    if (b == 10)
                    {
                        TestContext.Out.WriteLine($"L {now[0]}");
                    }
                };
            }

            const int RingSize = 400;
            long TraceFrom = long.Parse(Environment.GetEnvironmentVariable("SS5_TRACE_FROM") ?? "9223372036854775807");
            uint[] ring = new uint[RingSize];
            long WatchFrom = long.Parse(Environment.GetEnvironmentVariable("SS5_WATCH_FROM") ?? "9223372036854775807");
            uint WatchVa = Convert.ToUInt32(Environment.GetEnvironmentVariable("SS5_WATCH_VA") ?? "0", 16);
            bool watchOk = false;
            uint watchPa = 0;
            // SS5_BUDGET: how many instructions to run before stopping (default 500 million).
            long budget = long.Parse(Environment.GetEnvironmentVariable("SS5_BUDGET") ?? "500000000");
            int stopOnReset = int.Parse(Environment.GetEnvironmentVariable("SS5_STOP_ON_RESET") ?? "0");
            int resets = 0;
            bool nvWatch = Environment.GetEnvironmentVariable("SS5_NVRAM_DUMP") != null;
            byte nvByte0 = machine.Nvram.NvramData[0];
            byte nvByte1 = machine.Nvram.NvramData[1];
            uint nvByte1Va = 0;
            long nvStopAfter = long.Parse(Environment.GetEnvironmentVariable("SS5_NVRAM_STOP_AFTER") ?? "9223372036854775807");
            long nvReadsFrom = long.Parse(Environment.GetEnvironmentVariable("SS5_NVRAM_READS_FROM") ?? "-1");
            System.Collections.Generic.List<uint> nvAccesses = new System.Collections.Generic.List<uint>();
            byte[] nvAtChecksum = (byte[])machine.Nvram.NvramData.Clone();
            long sampleEvery = long.Parse(Environment.GetEnvironmentVariable("SS5_SAMPLE") ?? "0");
            long sampleFrom = long.Parse(Environment.GetEnvironmentVariable("SS5_SAMPLE_FROM") ?? "0");
            uint stopPc = Convert.ToUInt32(Environment.GetEnvironmentVariable("SS5_STOP_PC") ?? "1", 16);
            // SS5_STOP_ON_LINE=N: stop at the first byte sent on ttya after its Nth line feed. SS5_JUMPS_FROM=N: from that count
            // on, keep the last JumpRingSize changes of flow (PC not the last PC + 4), leaving out
            // the millisecond delay loop at 0xFFD2BA10 to 0xFFD2BA1C, and show them at the stop.
            int stopOnLine = int.Parse(Environment.GetEnvironmentVariable("SS5_STOP_ON_LINE") ?? "0");
            long jumpsFrom = long.Parse(Environment.GetEnvironmentVariable("SS5_JUMPS_FROM") ?? "9223372036854775807");
            const int JumpRingSize = 4000;
            long[] jumpAt = new long[JumpRingSize];
            uint[] jumpFrom = new uint[JumpRingSize];
            uint[] jumpTo = new uint[JumpRingSize];
            long jumps = 0;
            uint lastPc = 0;
            uint lastPsr = 0;
            long pagesFrom = long.Parse(Environment.GetEnvironmentVariable("SS5_PAGES_FROM") ?? "9223372036854775807");
            System.Collections.Generic.HashSet<uint> pagesSeen = new System.Collections.Generic.HashSet<uint>();
            long trapsFrom = long.Parse(Environment.GetEnvironmentVariable("SS5_TRAPS_FROM") ?? "9223372036854775807");
            // lineFeeds[0] counts line feeds; lineFeeds[1] counts bytes sent after the Nth one.
            int[] lineFeeds = new int[2];
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if (stopOnLine > 0 && lineFeeds[0] >= stopOnLine)
                {
                    lineFeeds[1]++;
                }
                if (b == 10)
                {
                    lineFeeds[0]++;
                }
            };
            long executed = 0;
            string stop = "budget";
            try
            {
                for (; executed < budget && machine.Sparc.State.HaltedFlag == 0; executed++)
                {
                    ring[executed % RingSize] = machine.Sparc.State.PC;
                    now[0] = executed;
                    if (stopOnLine > 0 && lineFeeds[1] > 0)
                    {
                        long jf = jumps > JumpRingSize ? jumps - JumpRingSize : 0;
                        for (long i = jf; i < jumps; i++)
                        {
                            int k = (int)(i % JumpRingSize);
                            uint bpc = jumpFrom[k] - 4;
                            uint bw = PeekVirtualWord(machine, prom, bpc);
                            TestContext.Out.WriteLine($"J {jumpAt[k]} {bpc:X8} {InstructionFormatter.Disassemble(bpc, bw)} -> {jumpTo[k]:X8}");
                        }
                        stop = $"the first byte after line feed {stopOnLine} on ttya";
                        break;
                    }
                    uint curPc = machine.Sparc.State.PC;
                    // SS5_TRAPS_FROM=N: from that count on, log every trap taken (the PC at the trap
                    // table entry TBR names, with ET set before), except the level 14 counter interrupt.
                    if (executed >= trapsFrom && curPc == machine.Sparc.State.TBR && (lastPsr & 0x20u) != 0)
                    {
                        uint tt = (machine.Sparc.State.TBR >> 4) & 0xFFu;
                        if (tt != 0x1E)
                        {
                            TestContext.Out.WriteLine($"TRAP {executed} tt {tt:X2} from {lastPc:X8} PSR {lastPsr:X8} SFSR {machine.Mmu.FaultStatus:X8} SFAR {machine.Mmu.FaultAddress:X8}");
                        }
                    }
                    lastPsr = machine.Sparc.State.PSR;
                    // SS5_PAGES_FROM=N: from that count on, log the first visit to each 4 KB code page.
                    if (executed >= pagesFrom && pagesSeen.Add(curPc >> 12))
                    {
                        TestContext.Out.WriteLine($"PAGE {executed} {curPc:X8} from {lastPc:X8}");
                    }
                    if (executed >= jumpsFrom && curPc != lastPc + 4 && (lastPc < 0xFFD2_BA10u || lastPc > 0xFFD2_BA1Cu))
                    {
                        int k = (int)(jumps % JumpRingSize);
                        jumpAt[k] = executed;
                        jumpFrom[k] = lastPc;
                        jumpTo[k] = curPc;
                        jumps++;
                    }
                    lastPc = curPc;
                    // SS5_STOP_PC: stop the first time the CPU reaches that PC and show how it got there.
                    if (machine.Sparc.State.PC == stopPc)
                    {
                        long sf = executed > RingSize ? executed - RingSize : 0;
                        for (long i = sf; i < executed; i++)
                        {
                            uint spc = ring[i % RingSize];
                            uint sw = PeekVirtualWord(machine, prom, spc);
                            TestContext.Out.WriteLine($"  s {spc:X8} {sw:X8} {InstructionFormatter.Disassemble(spc, sw)}");
                        }
                        stop = $"SS5_STOP_PC {stopPc:X8}";
                        break;
                    }
                    // SS5_NVRAM_READS_FROM: from that count on, record the CPU's NVRAM reads.
                    if (executed == nvReadsFrom)
                    {
                        ((RetroCore.SystemBus.SystemBus)machine.Bus).MemoryAccessed += (address, space, value, isWrite, deviceName, accessType) =>
                        {
                            if (address >= 0x7120_0000u && address < 0x7120_2000u)
                            {
                                nvAccesses.Add(((address - 0x7120_0000u) << 8) | value | (isWrite ? 0x8000_0000u : 0u));
                            }
                        };
                    }
                    if (nvWatch && machine.Nvram.NvramData[1] != nvByte1)
                    {
                        nvByte1 = machine.Nvram.NvramData[1];
                        nvByte1Va = machine.Sparc.ReadIntegerRegister(4);
                        TestContext.Out.WriteLine($"B {executed} PC {machine.Sparc.State.PC:X8} byte 1 = {nvByte1:X2}, stored at VA {nvByte1Va:X8}");
                        long bf = executed > RingSize ? executed - RingSize : 0;
                        for (long i = bf; i < executed; i++)
                        {
                            uint bpc = ring[i % RingSize];
                            uint bw = PeekVirtualWord(machine, prom, bpc);
                            TestContext.Out.WriteLine($"  b {bpc:X8} {bw:X8} {InstructionFormatter.Disassemble(bpc, bw)}");
                        }
                    }
                    if (nvWatch && machine.Nvram.NvramData[0] != nvByte0)
                    {
                        if (executed > nvStopAfter)
                        {
                            // The next pass's first checksum write: what changed since the last one.
                            byte[] cur = machine.Nvram.NvramData;
                            for (int i = 1; i < cur.Length; i++)
                            {
                                if (cur[i] != nvAtChecksum[i])
                                {
                                    TestContext.Out.WriteLine($"Y {i:X4} {nvAtChecksum[i]:X2} -> {cur[i]:X2}");
                                }
                            }
                            stop = "first checksum write after SS5_NVRAM_STOP_AFTER";
                            break;
                        }
                        nvByte0 = machine.Nvram.NvramData[0];
                        nvAtChecksum = (byte[])machine.Nvram.NvramData.Clone();
                        // The PROM's sum (ss5.bin token 0x60AB): #fixed-params AND 0xFF, XOR bytes 0x20 to
                        // 0x1DD7, XOR 0xF0. Its (wlit) pushes the inline value less one.
                        int sum = 0x7B;
                        for (int i = 0x20; i < 0x1DD8; i++)
                        {
                            sum ^= nvAtChecksum[i];
                        }
                        TestContext.Out.WriteLine($"C {executed} PC {machine.Sparc.State.PC:X8} byte 0 = {nvByte0:X2}, the bytes give {sum ^ 0xF0:X2}");
                        // The same bytes through the chip's read path.
                        int viaRead = 0;
                        for (int i = 0x20; i < 0x1DD8; i++)
                        {
                            byte r = machine.Nvram.Read((uint)i);
                            viaRead ^= r;
                            if (r != nvAtChecksum[i])
                            {
                                TestContext.Out.WriteLine($"  read {i:X4} gives {r:X2}, holds {nvAtChecksum[i]:X2}");
                            }
                        }
                        TestContext.Out.WriteLine($"  through Read: {viaRead ^ 0xF1:X2}");
                        // What the CPU read since its last NVRAM write (the PROM's checksum loop).
                        int lastWrite = -1;
                        for (int i = 0; i < nvAccesses.Count - 1; i++)
                        {
                            if ((nvAccesses[i] & 0x8000_0000u) != 0)
                            {
                                lastWrite = i;
                            }
                        }
                        int cpuSum = 0;
                        int reads = 0;
                        int previousWrite = -1;
                        for (int i = 0; i < lastWrite; i++)
                        {
                            if ((nvAccesses[i] & 0x8000_0000u) != 0)
                            {
                                previousWrite = i;
                            }
                        }
                        for (int i = previousWrite + 1; i < lastWrite + 1 && i < nvAccesses.Count; i++)
                        {
                            uint a = nvAccesses[i];
                            if ((a & 0x8000_0000u) == 0)
                            {
                                int off = (int)(a >> 8);
                                byte v = (byte)a;
                                if (off >= 0x20 && off < 0x1DD8)
                                {
                                    cpuSum ^= v;
                                    reads++;
                                    if (v != nvAtChecksum[off])
                                    {
                                        TestContext.Out.WriteLine($"  cpu read {off:X4} saw {v:X2}, holds {nvAtChecksum[off]:X2}");
                                    }
                                }
                            }
                        }
                        TestContext.Out.WriteLine($"  accesses {nvAccesses.Count}, writes at {previousWrite} and {lastWrite}, {reads} reads in range give {cpuSum ^ 0xF1:X2}");
                        for (int i = Math.Max(0, lastWrite - 3); i < nvAccesses.Count && i < lastWrite + 4; i++)
                        {
                            TestContext.Out.WriteLine($"  acc {i} {nvAccesses[i]:X8}");
                        }
                    }
                    // SS5_SAMPLE=N: the PC every N instructions from SS5_SAMPLE_FROM.
                    if (sampleEvery > 0 && executed >= sampleFrom && (executed - sampleFrom) % sampleEvery == 0)
                    {
                        TestContext.Out.WriteLine($"S {executed} PC {machine.Sparc.State.PC:X8} PSR {machine.Sparc.State.PSR:X8} TBR {machine.Sparc.State.TBR:X8}");
                    }
                    // SS5_STOP_ON_RESET=N: stop the Nth time the PROM's first instruction runs again.
                    if (executed > 0 && machine.Sparc.State.PC == 0)
                    {
                        resets++;
                        TestContext.Out.WriteLine($"R {executed} reset {resets}");
                        if (resets == stopOnReset)
                        {
                            stop = "back at the reset vector";
                            break;
                        }
                    }
                    if (executed >= WatchFrom)
                    {
                        // SS5_WATCH_VA: report each time that virtual address starts or stops translating.
                        bool ok = machine.Mmu.TestAddress(WatchVa, AccessKind.Read, 0x0B, out uint wpa, out _, out TranslationFault wfault);
                        if (ok != watchOk || (ok && wpa != watchPa))
                        {
                            TestContext.Out.WriteLine($"W {executed} PC {machine.Sparc.State.PC:X8} {WatchVa:X8} {(ok ? "-> " + wpa.ToString("X8") : "does not translate: " + wfault)} SFSR {machine.Mmu.FaultStatus:X} CTX {machine.Mmu.ContextNumber} PSR {machine.Sparc.State.PSR:X8}");
                            watchOk = ok;
                            watchPa = wpa;
                            // The walk in memory, read without the TLB: context table, then levels 1 to 3.
                            uint wea = ((machine.Mmu.ContextTablePointer & 0x00FF_FFC0u) << 4) | (machine.Mmu.ContextNumber << 2);
                            string walk = $"CTPR {machine.Mmu.ContextTablePointer:X8} TRCR {machine.Mmu.ReadRegister(0x1400):X8}";
                            for (int lv = 0; lv <= 3; lv++)
                            {
                                uint went = PeekPhysicalWord(machine, wea);
                                walk += $" | L{lv}@{wea:X8}={went:X8}";
                                if ((went & 3) != 1)
                                {
                                    break;
                                }
                                uint tb = (went & 0xFFFF_FFFCu) << 4;
                                uint idx = lv == 0 ? (WatchVa >> 24) : lv == 1 ? ((WatchVa >> 18) & 0x3F) : ((WatchVa >> 12) & 0x3F);
                                wea = tb + (idx << 2);
                            }
                            TestContext.Out.WriteLine("  " + walk);
                            if (!ok)
                            {
                                // The TLB by ASI 6 (Table 41): data, lower tag, upper tag; "virt" for a virtually tagged level-2 PTP.
                                for (uint ti = 0; ti < 64; ti++)
                                {
                                    machine.Mmu.ReadDiagnostic(ti << 2, out uint td);
                                    machine.Mmu.ReadDiagnostic(0x100u | (ti << 2), out uint tl);
                                    string tu;
                                    try
                                    {
                                        machine.Mmu.ReadDiagnostic(0x300u | (ti << 2), out uint tuv);
                                        tu = tuv.ToString("X8");
                                    }
                                    catch (NotSupportedException)
                                    {
                                        tu = "virt";
                                    }
                                    TestContext.Out.WriteLine($"  T{ti:D2} D {td:X8} L {tl:X8} U {tu}");
                                }
                            }
                            if (!ok)
                            {
                                long wf = executed > RingSize ? executed - RingSize : 0;
                                for (long i = wf; i < executed; i++)
                                {
                                    uint wpc = ring[i % RingSize];
                                    uint ww = PeekVirtualWord(machine, prom, wpc);
                                    TestContext.Out.WriteLine($"  w {wpc:X8} {ww:X8} {InstructionFormatter.Disassemble(wpc, ww)}");
                                }
                            }
                        }
                    }
                    if (executed >= TraceFrom)
                    {
                        TestContext.Out.WriteLine($"T {executed} PC {machine.Sparc.State.PC:X8} nPC {machine.Sparc.State.NPC:X8} PSR {machine.Sparc.State.PSR:X8} TBR {machine.Sparc.State.TBR:X8}");
                    }
                    machine.Step();
                }
                if (machine.Sparc.State.HaltedFlag != 0)
                {
                    stop = "halted (error mode)";
                }
            }
            catch (NotSupportedException e)
            {
                stop = e.Message;
            }

            TestContext.Out.WriteLine($"Stopped after {executed} instructions: {stop}");
            TestContext.Out.WriteLine($"PC {machine.Sparc.State.PC:X8} nPC {machine.Sparc.State.NPC:X8} PSR {machine.Sparc.State.PSR:X8} TBR {machine.Sparc.State.TBR:X8}");
            TestContext.Out.WriteLine($"g1-g7 {machine.Sparc.Registers.G1:X8} {machine.Sparc.Registers.G2:X8} {machine.Sparc.Registers.G3:X8} {machine.Sparc.Registers.G4:X8} {machine.Sparc.Registers.G5:X8} {machine.Sparc.Registers.G6:X8} {machine.Sparc.Registers.G7:X8}");
            TestContext.Out.WriteLine($"l4-l7 {machine.Sparc.Registers.L4:X8} {machine.Sparc.Registers.L5:X8} {machine.Sparc.Registers.L6:X8} {machine.Sparc.Registers.L7:X8} cycles {machine.Sparc.State.TotalCycles}");
            TestContext.Out.WriteLine($"PCR {machine.Mmu.ProcessorControl:X8} SFSR {machine.Mmu.FaultStatus:X8} SFAR {machine.Mmu.FaultAddress:X8}");
            TestContext.Out.WriteLine("ttya: " + ttya);
            // SS5_STOP_DUMP: the last instructions, every TLB entry by ASI 6 (Table 41), and the
            // CPU table walk for SS5_WALK_VA read from memory without the TLB.
            if (Environment.GetEnvironmentVariable("SS5_STOP_DUMP") != null)
            {
                TestContext.Out.WriteLine($"l0-l3 {machine.Sparc.Registers.L0:X8} {machine.Sparc.Registers.L1:X8} {machine.Sparc.Registers.L2:X8} {machine.Sparc.Registers.L3:X8}");
                long rf = executed > RingSize ? executed - RingSize : 0;
                for (long i = rf; i < executed; i++)
                {
                    uint rpc = ring[i % RingSize];
                    uint rw = PeekVirtualWord(machine, prom, rpc);
                    TestContext.Out.WriteLine($"  r {rpc:X8} {rw:X8} {InstructionFormatter.Disassemble(rpc, rw)}");
                }
                for (uint ti = 0; ti < 64; ti++)
                {
                    machine.Mmu.ReadDiagnostic(ti << 2, out uint td);
                    machine.Mmu.ReadDiagnostic(0x100u | (ti << 2), out uint tl);
                    string tu;
                    try
                    {
                        machine.Mmu.ReadDiagnostic(0x300u | (ti << 2), out uint tuv);
                        tu = tuv.ToString("X8");
                    }
                    catch (NotSupportedException)
                    {
                        tu = "virt";
                    }
                    TestContext.Out.WriteLine($"  T{ti:D2} D {td:X8} L {tl:X8} U {tu}");
                }
                uint walkVa = Convert.ToUInt32(Environment.GetEnvironmentVariable("SS5_WALK_VA") ?? "0", 16);
                uint wea = ((machine.Mmu.ContextTablePointer & 0x00FF_FFC0u) << 4) | (machine.Mmu.ContextNumber << 2);
                string walk = $"walk {walkVa:X8} CTX {machine.Mmu.ContextNumber} CTPR {machine.Mmu.ContextTablePointer:X8}";
                for (int lv = 0; lv <= 3; lv++)
                {
                    uint went = PeekPhysicalWord(machine, wea);
                    walk += $" | L{lv}@{wea:X8}={went:X8}";
                    if ((went & 3) != 1)
                    {
                        break;
                    }
                    uint tb = (went & 0xFFFF_FFFCu) << 4;
                    uint idx = lv == 0 ? (walkVa >> 24) : lv == 1 ? ((walkVa >> 18) & 0x3F) : ((walkVa >> 12) & 0x3F);
                    wea = tb + (idx << 2);
                }
                TestContext.Out.WriteLine(walk);
            }
            // The TLB replacement register, and whether a few addresses translate without a walk now.
            TestContext.Out.WriteLine($"TRCR {machine.Mmu.ReadRegister(0x1000u):X8}");
            uint[] probes = { 0xFFEF0000u, 0xFFD27690u, machine.Sparc.ReadIntegerRegister(7) };
            for (int i = 0; i < probes.Length; i++)
            {
                bool fetchNoWalk = machine.Mmu.TranslatesWithoutWalk(probes[i], AccessKind.InstructionFetch, 0x09);
                bool dataNoWalk = machine.Mmu.TranslatesWithoutWalk(probes[i], AccessKind.Read, 0x0B);
                TestContext.Out.WriteLine($"VA {probes[i]:X8}: fetch in TLB {fetchNoWalk}, data in TLB {dataNoWalk}");
            }
            // The PTEs (an ASI 3 entire probe, page 76; it loads the TLB, which no longer matters here).
            for (int i = 0; i < probes.Length; i++)
            {
                TestContext.Out.WriteLine($"VA {probes[i]:X8}: PTE {machine.Mmu.Probe((probes[i] & 0xFFFF_F000u) | 0x400u):X8}");
            }
            // SS5_NVRAM_DUMP: the NVRAM bytes that are not zero, 16 to a line.
            if (Environment.GetEnvironmentVariable("SS5_NVRAM_DUMP") != null)
            {
                // ASI 3 entire probe (page 76): bit 7 of the PTE is C, cacheable (Figure 5.4).
                uint nvPte = machine.Mmu.Probe((nvByte1Va & 0xFFFF_F000u) | 0x400u);
                TestContext.Out.WriteLine($"NVRAM VA {nvByte1Va:X8}: PTE {nvPte:X8}, C = {(nvPte >> 7) & 1}");
                byte[] nv = machine.Nvram.NvramData;
                for (int line = 0; line < nv.Length; line += 16)
                {
                    bool any = false;
                    for (int i = 0; i < 16; i++)
                    {
                        any |= nv[line + i] != 0;
                    }
                    if (any)
                    {
                        TestContext.Out.WriteLine($"N {line:X4} {Convert.ToHexString(nv, line, 16)}");
                    }
                }
                for (int i = 0; i < nv.Length; i++)
                {
                    if (nv[i] != nvAtChecksum[i])
                    {
                        TestContext.Out.WriteLine($"X {i:X4} {nvAtChecksum[i]:X2} -> {nv[i]:X2} since byte 0 last changed");
                    }
                }
            }
            // SS5_DUMP=FFD28680:64 dumps that many words of virtual memory, read as the trace reads code.
            string? dump = Environment.GetEnvironmentVariable("SS5_DUMP");
            if (dump != null)
            {
                string[] parts = dump.Split(':');
                uint start = Convert.ToUInt32(parts[0], 16) & ~3u;
                int words = int.Parse(parts[1]);
                for (int i = 0; i < words; i++)
                {
                    uint va = start + (uint)(i * 4);
                    TestContext.Out.WriteLine($"D {va:X8} {PeekVirtualWord(machine, prom, va):X8}");
                }
            }
            long first = executed > RingSize ? executed - RingSize : 0;
            for (long i = first; i < executed; i++)
            {
                uint pc = ring[i % RingSize];
                uint word = PeekVirtualWord(machine, prom, pc);
                TestContext.Out.WriteLine($"  {pc:X8} {word:X8} {InstructionFormatter.Disassemble(pc, word)}");
            }
        }

        // The PC or a data address is virtual: translate it without side effects, then read DRAM
        // or the PROM. DEADBEEF when it does not translate or is neither.
        /// <summary>
        /// The SS5 is in the machine list, and the host's path works: built with no PROM, it
        /// loads ss5.bin from the Roms folder and shows the PROM's output on its ttya console.
        /// </summary>
        [Test]
        public void Ss5_IsInTheMachineList_LoadsItsPromFromTheRomsFolder_AndShowsTtya()
        {
            MachineAttribute? entry = (MachineAttribute?)Attribute.GetCustomAttribute(typeof(Sun4mSs5Machine), typeof(MachineAttribute), inherit: false);
            Assert.That(entry, Is.Not.Null, "no [Machine], so the host does not list it");
            Assert.That(entry!.Id, Is.EqualTo("sun4m-ss5"));
            Assert.That(entry.FolderName, Is.EqualTo("Sun4m"));
            MachineRomAttribute? rom = (MachineRomAttribute?)Attribute.GetCustomAttribute(typeof(Sun4mSs5Machine), typeof(MachineRomAttribute), inherit: false);
            Assert.That(rom, Is.Not.Null);
            Assert.That(rom!.Files, Is.EqualTo(new[] { "ss5.bin" }));

            // The host builds it with the parameterless constructor, then loads the PROM.
            Sun4mSs5Machine machine = (Sun4mSs5Machine)Activator.CreateInstance(typeof(Sun4mSs5Machine))!;
            Assert.That(machine.Config.CpuClockHz, Is.EqualTo((uint)entry.CpuClockHz));
            Assert.That(machine.IsRomLoaded, Is.False);
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RetroCore", "Machines", "Sun4m");
            Assert.That(File.Exists(Path.Combine(folder, "Roms", "ss5.bin")), Is.True, "SS5 PROM not in " + folder);
            Assert.That(machine.TryLoadRomFromDirectory(folder), Is.True);
            Assert.That(machine.IsRomLoaded, Is.True);
            machine.Reset();

            IConsoleHost host = machine;
            Assert.That(host.PrimaryConsole.Name, Is.EqualTo("ttya"));
            Assert.That(host.Consoles.Count, Is.EqualTo(2));
            System.Text.StringBuilder ttya = new System.Text.StringBuilder();
            host.PrimaryConsole.OnByteOutput += b => ttya.Append((char)b);
            long executed = 0;
            const long Budget = 60_000_000;
            while (executed < Budget && ttya.ToString().IndexOf("configuration checksum", StringComparison.Ordinal) < 0)
            {
                executed += machine.Run(1_000_000);
            }
            TestContext.Out.WriteLine($"{executed} instructions; ttya: {ttya}");
            Assert.That(ttya.ToString(), Does.Contain("Incorrect configuration checksum"),
                "the PROM's first NVRAM message never reached the ttya console");
        }

        /// <summary>
        /// The SPARCstation 4 is in the machine list on the SS5 board model, loads its own PROM
        /// (ss4.bin) from the Roms folder, and the PROM reaches its first NVRAM message on ttya.
        /// </summary>
        [Test]
        public void Ss4_IsInTheMachineList_LoadsItsOwnPromFromTheRomsFolder_AndShowsTtya()
        {
            MachineAttribute? entry = (MachineAttribute?)Attribute.GetCustomAttribute(typeof(Sun4mSS4Machine), typeof(MachineAttribute), inherit: false);
            Assert.That(entry, Is.Not.Null, "no [Machine], so the host does not list it");
            Assert.That(entry!.Id, Is.EqualTo("sun4m-ss4"));
            Assert.That(entry.FolderName, Is.EqualTo("Sun4m"));
            MachineRomAttribute? rom = (MachineRomAttribute?)Attribute.GetCustomAttribute(typeof(Sun4mSS4Machine), typeof(MachineRomAttribute), inherit: false);
            Assert.That(rom, Is.Not.Null);
            Assert.That(rom!.Files, Is.EqualTo(new[] { "ss4.bin" }));

            Sun4mSS4Machine machine = (Sun4mSS4Machine)Activator.CreateInstance(typeof(Sun4mSS4Machine))!;
            Assert.That(machine.Config.ConfigId, Is.EqualTo("ss4"));
            Assert.That(machine.Config.CpuClockHz, Is.EqualTo((uint)entry.CpuClockHz));
            Assert.That(machine.IsRomLoaded, Is.False);
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RetroCore", "Machines", "Sun4m");
            Assert.That(File.Exists(Path.Combine(folder, "Roms", "ss4.bin")), Is.True, "SS4 PROM not in " + folder);
            Assert.That(machine.TryLoadRomFromDirectory(folder), Is.True);
            machine.Reset();

            IConsoleHost host = machine;
            System.Text.StringBuilder ttya = new System.Text.StringBuilder();
            host.PrimaryConsole.OnByteOutput += b => ttya.Append((char)b);
            long executed = 0;
            // Before its first NVRAM message ss4.bin waits for the MK48T08 seconds to change
            // (read at about 9 M instructions, changed at about 93 M, measured 2026-11-03). The
            // chip updates its clock bytes once a second (ST M48T02 datasheet, p.3), so the wait
            // is up to one emulated second: 110 M cycles at 110 MHz, never more instructions than
            // that. The old 60 M budget held only while the chip read the host clock.
            const long Budget = 200_000_000;
            string stop = "budget";
            try
            {
                while (executed < Budget && machine.Sparc.State.HaltedFlag == 0 && ttya.ToString().IndexOf("configuration checksum", StringComparison.Ordinal) < 0)
                {
                    executed += machine.Run(1_000_000);
                }
                if (machine.Sparc.State.HaltedFlag != 0)
                {
                    stop = "the CPU halted";
                }
            }
            catch (Exception e)
            {
                stop = e.GetType().Name + ": " + e.Message;
            }
            TestContext.Out.WriteLine($"{executed} instructions, PC 0x{machine.Sparc.State.PC:X8}, stop: {stop}; ttya: {ttya}");
            Assert.That(ttya.ToString(), Does.Contain("Incorrect configuration checksum"),
                $"ss4.bin did not reach its first NVRAM message: {stop}, PC 0x{machine.Sparc.State.PC:X8}");
        }

        /// <summary>
        /// The SPARCstation 5 and 4 on the SS5 board model, each on its own PROM, reach the
        /// <c>ok</c> prompt on ttya.
        /// </summary>
        /// <remarks>
        /// A fresh NVRAM fails its checksum, so the PROM sets its defaults (auto-boot? true,
        /// diag-switch? true) and boots from the network, which retries for ever with no network
        /// attached ("Timeout waiting for ARP/RARP packet"). The test then does what an owner does:
        /// presses Stop-A (L1-A) on the Sun keyboard, and the PROM must come to ok on ttya. Explicit
        /// because a run to ok is billions of instructions.
        /// </remarks>
        /// <param name="model">
        /// The model: ss5 or ss4.
        /// </param>
        [Explicit("Runs the real PROM toward ok: billions of instructions, many minutes")]
        [TestCase("ss5")]
        [TestCase("ss4")]
        public void SunProm_ReachesOkPrompt_OnTheSs5Board(string model)
        {
            Sun4mSs5Machine machine = model == "ss4" ? new Sun4mSS4Machine() : new Sun4mSs5Machine();
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RetroCore", "Machines", "Sun4m");
            Assert.That(machine.TryLoadRomFromDirectory(folder), Is.True, $"{model} PROM not in {folder}");
            machine.Reset();

            IConsoleHost host = machine;
            System.Text.StringBuilder ttya = new System.Text.StringBuilder();
            host.PrimaryConsole.OnByteOutput += b => ttya.Append((char)b);
            const long Budget = 3_000_000_000;
            long executed = 0;
            bool atOk = false;
            bool stopAPressed = false;
            string stop = "budget";
            try
            {
                while (executed < Budget && machine.Sparc.State.HaltedFlag == 0)
                {
                    executed += machine.Run(1_000_000);
                    if (!stopAPressed && ttya.ToString().Contains("Timeout waiting for ARP/RARP packet", StringComparison.Ordinal))
                    {
                        TestContext.Out.WriteLine($"[{model}] network boot retrying after {executed:N0} instructions: Stop-A");
                        const int PerKey = 1 << 19;
                        machine.KeyDown(HostKey.F11);
                        executed += machine.Run(PerKey);
                        machine.KeyDown(HostKey.A);
                        executed += machine.Run(PerKey);
                        machine.KeyUp(HostKey.A);
                        executed += machine.Run(PerKey);
                        machine.KeyUp(HostKey.F11);
                        stopAPressed = true;
                    }
                    if (Sun4mNoFaultBitUseTests.EndsWithOkPrompt(ttya))
                    {
                        atOk = true;
                        break;
                    }
                }
                if (machine.Sparc.State.HaltedFlag != 0)
                {
                    stop = "the CPU halted";
                }
            }
            catch (Exception e)
            {
                stop = e.GetType().Name + ": " + e.Message;
            }
            TestContext.Out.WriteLine($"[{model}] {executed:N0} instructions, PC 0x{machine.Sparc.State.PC:X8}, stop: {stop}; ttya ({ttya.Length} chars): {ttya}");
            Assert.That(atOk, Is.True, $"{model} did not reach ok: {stop}, PC 0x{machine.Sparc.State.PC:X8}");
        }

        private static void Place(byte[] prom, int offset, uint[] words)
        {
            for (int i = 0; i < words.Length; i++)
            {
                int o = offset + (i * 4);
                prom[o] = (byte)(words[i] >> 24);
                prom[o + 1] = (byte)(words[i] >> 16);
                prom[o + 2] = (byte)(words[i] >> 8);
                prom[o + 3] = (byte)words[i];
            }
        }

        private static uint PeekPhysicalWord(Sun4mSs5Machine machine, uint pa)
        {
            if (pa >= 0x1000_0000u)
            {
                return 0xDEADBEEFu;
            }
            MicroSparc2DramBank bank = machine.DramBanks[pa >> 25];
            return (uint)((bank.PeekByte(pa) << 24) | (bank.PeekByte(pa + 1) << 16) | (bank.PeekByte(pa + 2) << 8) | bank.PeekByte(pa + 3));
        }

        private static uint PeekVirtualWord(Sun4mSs5Machine machine, byte[] prom, uint va)
        {
            if (!machine.Mmu.TestAddress(va, AccessKind.InstructionFetch, 0x09, out uint pa, out _, out _))
            {
                return 0xDEADBEEFu;
            }
            if (pa < 0x1000_0000u)
            {
                MicroSparc2DramBank bank = machine.DramBanks[pa >> 25];
                return (uint)((bank.PeekByte(pa) << 24) | (bank.PeekByte(pa + 1) << 16) | (bank.PeekByte(pa + 2) << 8) | bank.PeekByte(pa + 3));
            }
            if ((pa & 0x7000_0000u) == 0x7000_0000u && (pa & 0x0FFF_FFFFu) + 3 < (uint)prom.Length)
            {
                uint off = pa & 0x0FFF_FFFFu;
                return (uint)((prom[off] << 24) | (prom[off + 1] << 16) | (prom[off + 2] << 8) | prom[off + 3]);
            }
            return 0xDEADBEEFu;
        }
    }
}
