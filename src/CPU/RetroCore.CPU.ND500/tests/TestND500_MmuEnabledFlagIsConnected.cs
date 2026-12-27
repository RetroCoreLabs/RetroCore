//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// <c>MMUConfiguration.MMUEnabled</c> must actually switch translation on and off.
    /// </summary>
    /// <remarks>
    /// <para><b>What went wrong</b></para>
    /// The flag is parsed from the command line (<c>--mmu-enabled</c> / <c>-mmu</c>, and therefore
    /// from RetroCore.ini), it defaults to <c>true</c>, and <c>ApplyToCpu</c> printed
    /// "MMU Enabled: True" while never applying it to anything. That <c>Logger.Log</c> was its ONLY
    /// reader in the whole solution. The CPU's real switches are <c>programMMUEnabled</c> and
    /// <c>dataMMUEnabled</c>, reached only through DMON/DMOF/PMON/PMOF and <c>EnableMMU()</c>.
    /// <para>
    /// So a configuration that asked for the MMU produced a CPU with translation OFF, and with
    /// translation off <c>TranslateVirtualAddress</c> returns the virtual address UNCHANGED. Every
    /// address appears to translate, nothing can page-fault, and a fixture resting on a fault is
    /// inert while its own log says it is configured.
    /// </para>
    /// <para><b>Why this test asserts a FAULT and not the flag</b></para>
    /// Asserting <c>config.MMUEnabled == true</c> is what the older configuration tests do, and it
    /// passes whether or not the flag is connected to anything - it tests that a bool setter
    /// round-trips. The only assertion that can tell a connected control from a disconnected one is
    /// an OBSERVABLE CONSEQUENCE: with the MMU on, an unmapped address must FAIL to translate; with
    /// it off, the same address must come back unchanged. Both directions are checked, because a
    /// translate that always fails would pass a one-directional test just as well.
    /// <para>
    /// Test shape suggested by the ND-500 session, which independently confirmed the defect before
    /// the fix was written.
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("MMU")]
    public class TestND500_MmuEnabledFlagIsConnected : ND500InstructionTestBase
    {
        /// <summary>Segment 22 - outside CreateMinimalConfig's single mapping of segment 0.</summary>
        /// <remarks>
        /// Deliberately the segment the real programs use (LINKER-B01 and LINKAGE-LOAD-H02 both
        /// live at Seg[22]) rather than an address picked for being untouched by anything.
        /// </remarks>
        private const uint UnmappedAddress = 0xB0001628;

        [Test]
        public void MmuEnabledTrue_ActuallyTurnsTranslationOn_SoAnUnmappedAddressFaults()
        {
            var config = MMUConfiguration.CreateMinimalConfig();

            // SET IT EXPLICITLY. The preset deliberately ships MMUEnabled=false, because it
            // establishes capabilities without ever populating a PST entry - see that method's
            // remarks. This test is about whether the FLAG is connected, so it sets the flag
            // itself rather than depending on a preset's default, which would make the test
            // silently change meaning the next time a preset is retuned.
            config.MMUEnabled = true;

            cpu.ApplyMMUConfiguration(config);

            // The demand allocator would BACK this segment and hide the fault - a zero data
            // capability in domain 0 is demand-mapped for segments 1..30 because SINTRAN and NDIX
            // both touch work segments they never allocated. That is correct behaviour and is
            // exactly what made the first version of the double-fault fixture inert, so switch it
            // off to leave the unmapped segment unmapped.
            cpu.DemandSegments = false;

            Assert.Multiple(() =>
            {
                Assert.That(cpu.IsDataMMUEnabled(), Is.True,
                    "a config with MMUEnabled=true must leave the CPU's DATA MMU on - if this "
                    + "fails, ApplyToCpu is not honouring the flag and the log line lies");

                Assert.That(cpu.IsProgramMMUEnabled(), Is.True,
                    "and the PROGRAM MMU too - EnableMMU turns on both");

                // THE ASSERTION THAT COULD NOT BE MADE BEFORE.
                Assert.That(cpu.TryTranslateDataForInspection(UnmappedAddress, out uint _), Is.False,
                    $"with the MMU enabled, unmapped address 0x{UnmappedAddress:X8} (segment 22, "
                    + "outside CreateMinimalConfig's segment 0) must FAIL to translate. If it "
                    + "succeeds, translation is off and every address is passing through "
                    + "unchanged - which is what 'MMU Enabled: True' used to mean.");
            });
        }

        [Test]
        public void MmuEnabledFalse_ActuallyTurnsTranslationOff_SoAddressesPassThroughUnchanged()
        {
            // The other direction. Without it, a translate that ALWAYS refused would satisfy the
            // test above while being just as disconnected from the flag.
            var config = MMUConfiguration.CreateMinimalConfig();
            config.MMUEnabled = false;

            cpu.ApplyMMUConfiguration(config);

            Assert.Multiple(() =>
            {
                Assert.That(cpu.IsDataMMUEnabled(), Is.False,
                    "a config with MMUEnabled=false must leave the CPU's DATA MMU off");

                Assert.That(cpu.IsProgramMMUEnabled(), Is.False,
                    "and the PROGRAM MMU off as well");

                // With the MMU off, translation is the identity - the `if (!mmuActive)` early-out
                // in TranslateVirtualAddress returns the virtual address as-is.
                bool translated = cpu.TryTranslateDataForInspection(UnmappedAddress, out uint physical);
                Assert.That(translated, Is.True,
                    "with the MMU disabled the address must pass straight through, not refuse");
                Assert.That(physical, Is.EqualTo(UnmappedAddress),
                    "and it must come back UNCHANGED - identity mapping is what 'MMU off' means "
                    + "on this CPU, and it is the behaviour that made a disabled MMU look like a "
                    + "working one");
            });
        }
    }
}
