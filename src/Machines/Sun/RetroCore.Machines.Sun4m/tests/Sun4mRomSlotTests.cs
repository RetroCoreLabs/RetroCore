//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Validates the Sun-4m <c>[MachineRom("prom")]</c> slot declared for the ROM Manager: an
    /// OpenBIOS image in the ROMs folder resolves through <see cref="RomManager"/> (matched by name,
    /// any size), and the slot is optional (absence is not critical — the machine constructs on the
    /// 0xFF placeholder so it is ready for real PROM-load work).
    /// </summary>
    [TestFixture]
    public sealed class Sun4mRomSlotTests
    {
        /// <summary>A unique temp machine-home per test.</summary>
        private string _home = string.Empty;

        /// <summary>
        /// Creates a fresh temp machine-home with an empty ROMs subfolder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "Sun4mRomSlotTest_" + TestContext.CurrentContext.Test.ID);
            if (Directory.Exists(_home))
            {
                Directory.Delete(_home, true);
            }

            Directory.CreateDirectory(Path.Combine(_home, "ROMs"));
        }

        /// <summary>
        /// Removes the temp machine-home.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_home))
                {
                    Directory.Delete(_home, true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }

        /// <summary>
        /// An OpenBIOS image in the ROMs folder resolves the declared <c>prom</c> slot by name.
        /// </summary>
        [Test]
        public void Prom_slot_resolves_external_openbios()
        {
            // OpenBIOS images vary in size; the slot matches by filename (no Sizes declared).
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "openbios-sparc32"), new byte[64 * 1024]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(Sun4mMachine), null, _home), "prom");

            Assert.That(slot.IsSatisfied, Is.True);
            Assert.That(slot.ResolvedPath, Does.EndWith("openbios-sparc32"));
        }

        /// <summary>
        /// Without OpenBIOS the OpenBIOS entry has nothing to run, so the host shows the missing-ROM
        /// notice. Sun's own SPARCstation 5 PROM is no replacement: it halts on this board.
        /// </summary>
        [Test]
        public void Prom_slot_is_critical_when_openbios_is_absent()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "ss5.bin"), new byte[256 * 1024]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(Sun4mMachine), null, _home), "prom");

            Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(slot.IsCritical, Is.True);
        }

        /// <summary>
        /// The SPARCstation 10 slot takes the real Sun PROM under the name its dump carries,
        /// <c>ss10_v2.25_rom</c>, ahead of OpenBIOS when both are in the folder.
        /// </summary>
        [Test]
        public void SS10_prom_slot_takes_the_real_dump_name_before_openbios()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "openbios-sparc32"), new byte[64 * 1024]);
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "ss10_v2.25_rom"), new byte[512 * 1024]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(Sun4mSS10Machine), null, _home), "prom");

            Assert.That(slot.IsSatisfied, Is.True);
            Assert.That(slot.ResolvedPath, Does.EndWith("ss10_v2.25_rom"));
        }

        /// <summary>
        /// The SPARCstation 10 PROM loader (the list the machine really probes) picks
        /// <c>ss10_v2.25_rom</c> ahead of OpenBIOS.
        /// </summary>
        [Test]
        public void SS10_prom_loader_picks_the_real_dump_before_openbios()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "openbios-sparc32"), new byte[64 * 1024]);
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "ss10_v2.25_rom"), new byte[512 * 1024]);

            bool found = Sun4mMachine.TryLoadPromImage(
                _home, Sun4mMachineConfig.ForVariant(Sun4mMachineVariant.SS10), out byte[] image, out string path);

            Assert.That(found, Is.True);
            Assert.That(path, Does.EndWith("ss10_v2.25_rom"));
            Assert.That(image.Length, Is.EqualTo(512 * 1024));
        }

        /// <summary>
        /// The SPARCstation 20 slot takes the real Sun PROM under the name its dump carries,
        /// <c>ss20_v2.25_rom</c>, ahead of any other SS20 file name and of OpenBIOS.
        /// </summary>
        [Test]
        public void SS20_prom_slot_takes_the_real_dump_name_first()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "openbios-sparc32"), new byte[64 * 1024]);
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "ss20.bin"), new byte[256 * 1024]);
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "ss20_v2.25_rom"), new byte[512 * 1024]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(Sun4mSS20Machine), null, _home), "prom");

            Assert.That(slot.IsSatisfied, Is.True);
            Assert.That(slot.ResolvedPath, Does.EndWith("ss20_v2.25_rom"));
        }

        /// <summary>
        /// The SPARCstation 20 PROM loader (the list the machine really probes) picks
        /// <c>ss20_v2.25_rom</c> ahead of any other SS20 file name and of OpenBIOS.
        /// </summary>
        [Test]
        public void SS20_prom_loader_picks_the_real_dump_first()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "openbios-sparc32"), new byte[64 * 1024]);
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "ss20.bin"), new byte[256 * 1024]);
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "ss20_v2.25_rom"), new byte[512 * 1024]);

            bool found = Sun4mMachine.TryLoadPromImage(
                _home, Sun4mMachineConfig.ForVariant(Sun4mMachineVariant.SS20), out byte[] image, out string path);

            Assert.That(found, Is.True);
            Assert.That(path, Does.EndWith("ss20_v2.25_rom"));
            Assert.That(image.Length, Is.EqualTo(512 * 1024));
        }

        /// <summary>
        /// The SPARCstation 10 and 20 without the real Sun PROM: with only OpenBIOS in the folder
        /// the slot is missing and critical, so the host shows the missing-ROM notice (Ronny's
        /// decision of 2026-11-17), and the loader does not take OpenBIOS either.
        /// </summary>
        /// <param name="variant">
        /// The model.
        /// </param>
        /// <param name="machineType">
        /// Its catalogue class.
        /// </param>
        [TestCase(Sun4mMachineVariant.SS10, typeof(Sun4mSS10Machine))]
        [TestCase(Sun4mMachineVariant.SS20, typeof(Sun4mSS20Machine))]
        public void SS10_and_SS20_without_the_Sun_prom_are_missing_and_critical(Sun4mMachineVariant variant, Type machineType)
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "openbios-sparc32"), new byte[64 * 1024]);

            RomSlotResult slot = Find(RomManager.Resolve(machineType, null, _home), "prom");
            Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(slot.IsCritical, Is.True);

            bool found = Sun4mMachine.TryLoadPromImage(_home, Sun4mMachineConfig.ForVariant(variant), out _, out string path);
            Assert.That(found, Is.False, "the loader took " + path);

            RomSlotResult report = Sun4mMachine.PromSlotReport(machineType, null, string.Empty, _home);
            Assert.That(report.IsCritical, Is.True);
            Assert.That(report.Message, Does.Contain("_v2.25_rom"));
            Assert.That(report.Message, Does.Not.Contain("openbios"));
        }

        /// <summary>
        /// OpenBIOS stays a choice, as an entry of its own. The SPARCstation 5 needs Sun's PROM and does
        /// not take OpenBIOS in its place.
        /// </summary>
        [Test]
        public void Openbios_has_its_own_entry_and_the_SS5_does_not_take_it()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "openbios-sparc32"), new byte[64 * 1024]);

            bool found = Sun4mMachine.TryLoadPromImage(_home, Sun4mMachineConfig.ForVariant(Sun4mMachineVariant.OpenBios), out _, out string path);
            Assert.That(found, Is.True);
            Assert.That(path, Does.EndWith("openbios-sparc32"));

            Sun4mSs5Machine ss5 = new Sun4mSs5Machine();
            Assert.That(ss5.TryLoadRomFromDirectory(_home), Is.False);
            Assert.That(ss5.HasMissingRequiredRoms, Is.True);
        }

        /// <summary>
        /// A PROM that was found is reported as loaded, never critical, on the SPARCstation 10.
        /// </summary>
        [Test]
        public void SS10_prom_report_found_is_not_critical()
        {
            RomSlotResult report = Sun4mMachine.PromSlotReport(typeof(Sun4mSS10Machine), new byte[16], "x" + Path.DirectorySeparatorChar + "ss10_v2.25_rom", _home);

            Assert.That(report.State, Is.EqualTo(RomSlotState.Resolved));
            Assert.That(report.IsCritical, Is.False);
        }

        /// <summary>
        /// Finds a slot result by id, or fails the test.
        /// </summary>
        /// <param name="results">
        /// The resolution results.
        /// </param>
        /// <param name="slot">
        /// The slot id.
        /// </param>
        /// <returns>
        /// The matching result.
        /// </returns>
        private static RomSlotResult Find(IReadOnlyList<RomSlotResult> results, string slot)
        {
            for (int i = 0; i < results.Count; i++)
            {
                if (string.Equals(results[i].Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    return results[i];
                }
            }

            Assert.Fail("slot '" + slot + "' not declared");
            return null!;
        }
    }
}
