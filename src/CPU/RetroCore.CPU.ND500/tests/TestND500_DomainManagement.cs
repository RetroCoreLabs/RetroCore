//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: TestND500_DomainManagement.cs
// PURPOSE: Creating, allocating, switching and freeing ND-500 domains.
//
// Covers the domain-management API of CpuND500:
//   AllocateDomain / FreeDomain      (CpuND500.Loader.cs)
//   InitializeDomainSystem           (CpuND500.Domain.cs)
//   PerformDomainSwitch / PerformDomainReturn / GetDomainInfo
//   LoadDOMFile into a fresh domain  (integration, needs the real DOM sample)
//
// SINTRAN context: on a real system a new domain is created by ND-500-MON
// DEFINE-DOMAIN (MON 60B subfn 127B DEFDOM / 161B DEFINE-DOMAIN-NEWFMT) and
// populated by PLACE (006B/160B). The emulator's LoadDOMFile performs the
// equivalent bring-up directly from a :DOM file.
// ============================================================================

using System;
using System.IO;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("DOM")]
    [Category("Domains")]
    public class TestND500_DomainManagement
    {
        // Same real-world sample the existing DOM loading tests use
        private static readonly string TEST_DOM_FILE = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd500Domains"), "nc-a06.dom");

        private RetroCore.SystemBus.SystemBus mem;
        private RetroCore.SystemBus.SystemBus systemBus;
        private CpuND500 cpu;
        private Registers regs;

        [SetUp]
        public void Setup()
        {
            mem = TestMemory.Create(16 * 1024 * 1024);
            systemBus = mem;
            cpu = new CpuND500(new Registers(), systemBus);
            // NOTE: CpuND500's constructor ignores the Registers argument and creates
            // its own instance - the live registers are cpu.CpuRegisters.
            regs = (Registers)cpu.CpuRegisters;
        }

        [TearDown]
        public void Teardown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
            regs = null;
        }

        // ─── Domain allocation / creation ───

        [Test]
        public void AllocateDomain_ReturnsFirstFreeUserDomain()
        {
            // Domain 0 is the kernel and always in use - first allocation must be 1
            int d1 = cpu.AllocateDomain();
            int d2 = cpu.AllocateDomain();

            Assert.That(d1, Is.EqualTo(1), "first free user domain");
            Assert.That(d2, Is.EqualTo(2), "next free user domain");
        }

        [Test]
        public void FreeDomain_MakesDomainReusable()
        {
            int d1 = cpu.AllocateDomain(); // 1
            cpu.AllocateDomain();          // 2

            cpu.FreeDomain((byte)d1);
            int reused = cpu.AllocateDomain();

            Assert.That(reused, Is.EqualTo(d1), "freed domain must be reused first");
        }

        [Test]
        public void FreeDomain_Kernel_Throws()
        {
            Assert.Throws<ArgumentException>(() => cpu.FreeDomain(0),
                "domain 0 is the kernel and can never be freed");
        }

        [Test]
        public void AllocateDomain_Exhaustion_Throws()
        {
            // 255 user domains (1-255) - allocating all must succeed, one more must throw
            for (int i = 1; i < 256; i++)
            {
                int d = cpu.AllocateDomain();
                Assert.That(d, Is.EqualTo(i), $"allocation {i}");
            }

            Assert.Throws<InvalidOperationException>(() => cpu.AllocateDomain(),
                "256th user allocation must fail - all domains in use");
        }

        // ─── Domain switch / return (no DOM file needed, MMU off) ───

        [Test]
        public void DomainSwitch_UpdatesCadCed_AndMarksBoundary()
        {
            cpu.InitializeDomainSystem();
            cpu.SetupDIT(0x00100000); // DIT/PCB storage - needed for caller-context saves

            Assert.That(regs.CAD, Is.EqualTo(0), "start in kernel domain");

            const uint stackBase = 0x00010000;
            cpu.PerformDomainSwitch(5, stackBase);

            Assert.That(regs.CAD, Is.EqualTo(5), "CAD updated to target domain");
            Assert.That(regs.CED, Is.EqualTo(5), "CED updated to target domain");
            Assert.That(regs.B, Is.EqualTo(stackBase), "B register = new stack base");

            // Domain boundary markers: B.PREVB = 0 and B.RETA = 0
            Assert.That(cpu.IsAtDomainBoundary(), Is.True,
                "stack frame must carry the PREVB=0/RETA=0 domain-boundary marker");
        }

        [Test]
        public void DomainReturn_RestoresCallingDomain()
        {
            cpu.InitializeDomainSystem();
            cpu.SetupDIT(0x00100000);

            uint callerP = regs.P;
            cpu.PerformDomainSwitch(7, 0x00020000);
            Assert.That(regs.CAD, Is.EqualTo(7), "precondition: in domain 7");

            bool returned = cpu.PerformDomainReturn();

            Assert.That(returned, Is.True, "domain return must succeed after a switch");
            Assert.That(regs.CAD, Is.EqualTo(0), "back in the calling (kernel) domain");
            Assert.That(regs.CED, Is.EqualTo(0), "CED restored");
        }

        [Test]
        public void DomainSwitch_RoundTrip_TwoLevels()
        {
            cpu.InitializeDomainSystem();
            cpu.SetupDIT(0x00100000); // without a DIT the PCB caller context cannot
                                      // be stored and every return falls back to 0

            cpu.PerformDomainSwitch(3, 0x00030000);
            cpu.PerformDomainSwitch(9, 0x00040000);
            Assert.That(regs.CAD, Is.EqualTo(9), "nested switch: in domain 9");

            Assert.That(cpu.PerformDomainReturn(), Is.True, "return 9 -> 3");
            Assert.That(regs.CAD, Is.EqualTo(3), "back in domain 3");

            Assert.That(cpu.PerformDomainReturn(), Is.True, "return 3 -> 0");
            Assert.That(regs.CAD, Is.EqualTo(0), "back in kernel");
        }

        [Test]
        public void GetDomainInfo_ReturnsText()
        {
            cpu.InitializeDomainSystem();
            string info = cpu.GetDomainInfo();
            Assert.That(string.IsNullOrEmpty(info), Is.False, "domain info dump must not be empty");
        }

        // ─── Creating a domain from a :DOM file (integration; real sample) ───

        [Test]
        public void LoadDOMFile_MissingFile_Throws()
        {
            Assert.Throws<FileNotFoundException>(
                () => cpu.LoadDOMFile(@"E:\does\not\exist\nothing.dom", targetDomain: 1),
                "missing DOM file must throw FileNotFoundException");
        }

        [Test]
        public void LoadDOMFile_CreatesDomain_SetsTrapBlock()
        {
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test DOM file not found: {TEST_DOM_FILE}");
                return;
            }

            string log = cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 2, autoStart: false);

            Assert.That(string.IsNullOrEmpty(log), Is.False, "load log produced");
            Assert.That(log, Does.Contain("Target Domain: 2"), "log records the created domain");
            // Trap block from the DOM header lands in the live CPU registers
            // (Loader step 3). nc-a06.dom carries a non-zero THA.
            Assert.That(regs.THA, Is.Not.Zero, "THA loaded from the DOM header trap block");
        }

        [Test]
        public void LoadDOMFile_SameFileTwoDomains_BothLoad()
        {
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test DOM file not found: {TEST_DOM_FILE}");
                return;
            }

            Assert.DoesNotThrow(() => cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 2));
            Assert.DoesNotThrow(() => cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 3),
                "a second domain must be creatable from the same DOM file");
        }
    }
}
