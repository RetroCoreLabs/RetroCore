//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.SAM.MC6883;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.SAM
{
    /// <summary>
    /// Tests for the MC6883 SAM chip. Ported from the legacy
    /// <c>Emulated.Tests\Dragon32SAMTests.cs</c> — register-state assertions
    /// preserved verbatim; the legacy <c>DecoderBasedSystemBus</c> /
    /// <c>DecodeAddress</c> tests were replaced with equivalent event-driven
    /// tests that exercise the new NuGet architecture (SAM raises
    /// <see cref="MC6883SAM.OnUpdateRegisters"/>; the Dragon machine toggles
    /// canonical <c>SystemBus</c> overlays in response), per the
    /// "always port SystemBusAdapter / legacy bus to MachineBuilder" rule.
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("SAM")]
    public class MC6883SAMTests
    {
        private const uint SamBase = 0xFFC0;
        private MC6883SAM _sam = null!;

        [SetUp]
        public void SetUp()
        {
            _sam = new MC6883SAM(SamBase, 0x20, "SAM");
        }

        // ── Address / bounds ──────────────────────────────────────────────────

        [Test]
        public void IMemoryDevice_ClaimsFFC0ThroughFFDF()
        {
            Assert.That(_sam.StartAddress, Is.EqualTo(SamBase));
            Assert.That(_sam.EndAddress, Is.EqualTo(0xFFDFu));
            Assert.That(_sam.Size, Is.EqualTo(0x20u));
            Assert.That(_sam.IsMappedAddress(0xFFC0), Is.True);
            Assert.That(_sam.IsMappedAddress(0xFFDF), Is.True);
            Assert.That(_sam.IsMappedAddress(0xFFBF), Is.False);
            Assert.That(_sam.IsMappedAddress(0xFFE0), Is.False);
        }

        // ── Reset / power-on defaults ─────────────────────────────────────────

        [Test]
        public void PowerOnDefaults_MatchDragonROMExpectations()
        {
            SAMRegisters r = _sam.GetRegisters();
            Assert.That(r.VdgMode, Is.EqualTo(VdgMode.AlphaSemigraphics4), "VDG starts in alphanumeric mode (V2=V1=V0=0).");
            Assert.That((byte)r.DisplayOffset, Is.EqualTo(2), "Dragon ROM expects display at $0400 = F0-bit reset to 2.");
            Assert.That(r.PageSelect, Is.EqualTo(PageSelect.Page0));
            Assert.That(r.MpuRate, Is.EqualTo(MpuRate.SlowAddressDependent));
            Assert.That(r.MemorySize, Is.EqualTo(MemorySize.Size16K), "Dragon 32/64 uses 16K DRAM chips (M1=0, M0=1).");
            Assert.That(r.MapType, Is.EqualTo(MapType.Normal), "TY=0 at power-on — ROM at $8000-$BFFF.");
        }

        // ── SAM registers are write-only; reads return 0 ──────────────────────

        [Test]
        public void ReadByte_AlwaysReturnsZero()
        {
            Assert.That(_sam.ReadByte(0xFFC0), Is.EqualTo(0));
            Assert.That(_sam.ReadByte(0xFFDF), Is.EqualTo(0));
            Assert.That(_sam.ReadByte(0xFFD5), Is.EqualTo(0));
        }

        // ── Register-bit write semantics (even=clear, odd=set) ────────────────

        [Test]
        public void WriteToEvenAddress_ClearsBit_WriteToOddAddress_SetsBit()
        {
            // Start: VDG = AlphaSemigraphics4 (0). Write odd address to set V0.
            _sam.WriteByte(0xFFC1, 0);
            Assert.That(_sam.GetRegisters().VdgMode.HasFlag(VdgMode.V0), Is.True);

            // Even address clears V0.
            _sam.WriteByte(0xFFC0, 0);
            Assert.That(_sam.GetRegisters().VdgMode.HasFlag(VdgMode.V0), Is.False);
        }

        [Test]
        public void MapType_TransitionsNormalToAlternateOnWriteFFDF()
        {
            _sam.WriteByte(0xFFDF, 0);   // TY set
            Assert.That(_sam.GetRegisters().MapType, Is.EqualTo(MapType.Alternate));
            Assert.That(_sam.GetRegisters().Is64KMode(), Is.True);

            _sam.WriteByte(0xFFDE, 0);   // TY clear
            Assert.That(_sam.GetRegisters().MapType, Is.EqualTo(MapType.Normal));
            Assert.That(_sam.GetRegisters().Is32KMode(), Is.True);
        }

        [Test]
        public void DisplayOffset_BitFlips_RecomputeGetDisplayAddress()
        {
            // Default F0-F6 = 0000010b = 2 → 0x0400.
            SAMRegisters r = _sam.GetRegisters();
            Assert.That(r.GetDisplayAddress(), Is.EqualTo(0x0400));

            // Set F4 → F = 0001010b = 18 → 18 * 512 = 0x2400.
            _sam.WriteByte(0xFFCF, 0); // F4 set
            Assert.That(_sam.GetRegisters().GetDisplayAddress(), Is.EqualTo(18 * 512));
        }

        [Test]
        public void PageSelect_TogglesOnFFD4FFD5()
        {
            _sam.WriteByte(0xFFD5, 0); // Page 1 set
            Assert.That(_sam.GetRegisters().PageSelect, Is.EqualTo(PageSelect.UpperRam));

            _sam.WriteByte(0xFFD4, 0); // Page 1 clear
            Assert.That(_sam.GetRegisters().PageSelect, Is.EqualTo(PageSelect.Page0));
        }

        [Test]
        public void MemorySize_BitsAccumulate_ForEach16KMode()
        {
            // Start at Size16K. Clear M0 → Size4K.
            _sam.WriteByte(0xFFDA, 0);
            Assert.That(_sam.GetRegisters().MemorySize, Is.EqualTo(MemorySize.Size4K));

            // Set M1 → Size64K (M1 set, M0 still clear).
            _sam.WriteByte(0xFFDD, 0);
            Assert.That(_sam.GetRegisters().MemorySize, Is.EqualTo(MemorySize.Size64K));

            // Set M0 → Static (M1 | M0).
            _sam.WriteByte(0xFFDB, 0);
            Assert.That(_sam.GetRegisters().MemorySize, Is.EqualTo(MemorySize.Static));
        }

        [Test]
        public void MpuRate_BitsAccumulate()
        {
            // Start at SlowAddressDependent (0). Set R0 → FastAddressDependent.
            _sam.WriteByte(0xFFD7, 0);
            Assert.That(_sam.GetRegisters().MpuRate, Is.EqualTo(MpuRate.FastAddressDependent));

            // Set R1 → FastAddressIndependent.
            _sam.WriteByte(0xFFD9, 0);
            Assert.That(_sam.GetRegisters().MpuRate, Is.EqualTo(MpuRate.FastAddressIndependent));

            // Clear R0 → SlowAddressIndependent.
            _sam.WriteByte(0xFFD6, 0);
            Assert.That(_sam.GetRegisters().MpuRate, Is.EqualTo(MpuRate.SlowAddressIndependent));
        }

        // ── Event-driven notifications (replaces the legacy DecodeAddress tests) ──────

        [Test]
        public void EveryRegisterWrite_RaisesOnUpdateRegisters()
        {
            int eventCount = 0;
            SAMRegisters? lastSnapshot = null;
            _sam.OnUpdateRegisters += snapshot => { eventCount++; lastSnapshot = snapshot; };

            _sam.WriteByte(0xFFDF, 0); // Set TY

            Assert.That(eventCount, Is.EqualTo(1), "OnUpdateRegisters must fire once per WriteByte so the machine's overlay-toggle handler stays in sync.");
            Assert.That(lastSnapshot, Is.Not.Null);
            Assert.That(lastSnapshot!.MapType, Is.EqualTo(MapType.Alternate));
        }

        [Test]
        public void MachineCanToggleRomOverlayInResponseToMapType_Transition()
        {
            // Simulates how Dragon32Machine wires the SAM to its SystemBus overlays:
            // on every register change, look at MapType and flip the two ROM overlays.
            bool extendedBasicRomEnabled = true;   // 32K-mode overlay initially on
            bool basicRom64kEnabled = false;        // 64K-mode overlay initially off

            _sam.OnUpdateRegisters += r =>
            {
                bool is32K = r.MapType == MapType.Normal;
                extendedBasicRomEnabled = is32K;
                basicRom64kEnabled = !is32K;
            };

            // Flip to 64K mode
            _sam.WriteByte(0xFFDF, 0);
            Assert.That(extendedBasicRomEnabled, Is.False, "64K-mode must hide the 32K-mode Extended BASIC ROM.");
            Assert.That(basicRom64kEnabled, Is.True, "64K-mode must show the relocated BASIC ROM.");

            // Flip back to 32K mode
            _sam.WriteByte(0xFFDE, 0);
            Assert.That(extendedBasicRomEnabled, Is.True);
            Assert.That(basicRom64kEnabled, Is.False);
        }

        // ── IBankController ───────────────────────────────────────────────────

        [Test]
        public void GetActiveBankForRegion_ReturnsMapTypeValue()
        {
            Assert.That(_sam.GetActiveBankForRegion("any"), Is.EqualTo((int)MapType.Normal));

            _sam.WriteByte(0xFFDF, 0);   // TY set → Alternate
            Assert.That(_sam.GetActiveBankForRegion("any"), Is.EqualTo((int)MapType.Alternate));
        }

        [Test]
        public void SetActiveBankForRegion_ForcesMapType_AndRaisesEvent()
        {
            int eventCount = 0;
            _sam.OnUpdateRegisters += _ => eventCount++;

            _sam.SetActiveBankForRegion("anything", 1);

            Assert.That(_sam.GetRegisters().MapType, Is.EqualTo(MapType.Alternate));
            Assert.That(eventCount, Is.EqualTo(1), "Debugger-forced bank change must fire OnUpdateRegisters to keep overlays in sync.");
        }

        [Test]
        public void Reset_RestoresDefaults_AndRaisesNoEvent()
        {
            // Move SAM off defaults, then reset and check we're back.
            _sam.WriteByte(0xFFDF, 0); // Alternate
            _sam.WriteByte(0xFFC1, 0); // V0 set

            int eventCount = 0;
            _sam.OnUpdateRegisters += _ => eventCount++;

            _sam.Reset();

            Assert.That(_sam.GetRegisters().MapType, Is.EqualTo(MapType.Normal));
            Assert.That(_sam.GetRegisters().VdgMode, Is.EqualTo(VdgMode.AlphaSemigraphics4));
            Assert.That(eventCount, Is.EqualTo(0), "Reset is a chip-level invariant — overlays are rebuilt by the machine; no per-bit event storm.");
        }
    }
}
