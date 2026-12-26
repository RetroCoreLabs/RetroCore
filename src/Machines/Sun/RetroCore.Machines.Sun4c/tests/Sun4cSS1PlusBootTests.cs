//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// SS1+ boot-to-POST regression gate. See <c>docs/PROM-IMAGES.md</c>
    /// for why the briefing's original SS2 target was retargeted to
    /// SPARCstation 1+ (we have its genuine PROM,
    /// <c>525-1108-05_1.3_ver_4.bin</c>; we do not yet have the SS2
    /// <c>ss2-29.rom</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// All wiring is in place: <see cref="Sun4cMachine"/> has a
    /// PROM-loading constructor (<see cref="Sun4cMachine(string,byte[])"/>)
    /// and a directory-resolver factory (<see cref="Sun4cMachine.FromRomDirectory"/>)
    /// that walks the per-variant <see cref="Sun4cMachineConfig.PromFileNames"/>
    /// fallback chain. The SPARC CpuState carries the Translator hook the
    /// MMU plug-in needs; the machine subscribes to
    /// <c>Sun4cSystemEnable.OnNotBootChanged</c> to toggle it at the
    /// instant PROM POST flips the NOTBOOT bit.
    /// </para>
    /// <para>
    /// <c>post_main_init</c> is the legacy Ghidra label for the routine at
    /// <c>0xFFE819A8</c> (file offset <c>0x019A8</c>) of the SS1+ PROM
    /// <c>525-1108-05_1.3_ver_4.bin</c> (SHA1 276EC5CA...). Decoded from the file
    /// on 2026-10-29: the reset vector jumps to the cold path at <c>0xFFE90A7C</c>,
    /// which writes PSR and WIM and then makes the PROM's only call to it, at
    /// <c>0xFFE90AC4</c> (<c>7FFFC3B9</c>). The routine begins
    /// <c>mov %o7,%sp; save</c> and sits just after the string "Bad EPROM checksum".
    /// No MMU register is written before the call and the jump and call are not
    /// remapped, so the PC holds exactly <c>0xFFE819A8</c>; the machine is still in
    /// boot state, so the fetch goes to the EPROM. Earlier text here called this the
    /// SS2 PROM's address; that was wrong, the SS2 PROM has no call to it. The name
    /// itself is only the legacy label; nothing in the PROM confirms it.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Sun4cSS1PlusBootTests
    {
        /// <summary>
        /// Entry of the SS1+ PROM routine the legacy labels <c>post_main_init</c>
        /// (file offset <c>0x019A8</c>, called once from the cold path at <c>0xFFE90AC4</c>).
        /// </summary>
        private const uint PostMainInit = 0xFFE8_19A8u;

        /// <summary>Maximum instructions to retire before declaring the boot path stuck.</summary>
        private const int MaxBootInstructions = 200_000_000;

        // The legacy PROM lives in the original Emulated.* tree. The boot
        // test walks the repo to find it so test runs work without any
        // host-side path resolver setup.
        private static string ResolveLegacyPromDirectory()
        {
            string testDir = TestContext.CurrentContext.TestDirectory;
            // <pkg>/tests/bin/<Config>/net10.0 → up 4 → <pkg> → up 1 → Nuget → up 1 → repo root.
            string pkgRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", ".."));
            string nugetDir = Path.GetFullPath(Path.Combine(pkgRoot, ".."));
            string repoRoot = Path.GetFullPath(Path.Combine(nugetDir, ".."));
            return Path.Combine(repoRoot, "Emulated.Machines", "Sun", "Sun4", "ROMChips");
        }

        [Test]
        public void PromImage_LoadsFromLegacyRomDirectory()
        {
            // New convention: TryLoadFirmwareByFilename resolves through the
            // [MediaDirectory(Firmware, "Roms")] subdir off the romsRoot the
            // caller passes. The legacy layout puts PROMs in ROMChips/ flat,
            // so we walk up one level and pass the parent — the helper then
            // looks under <parent>/Roms/. Inconclusive when that subdir isn't
            // populated locally (will be replaced by the test-fixture zip
            // pattern under tracking elsewhere).
            string romDir = ResolveLegacyPromDirectory();
            string parent = Path.GetDirectoryName(romDir) ?? string.Empty;
            string romsSubdir = Path.Combine(parent, "Roms");
            if (!Directory.Exists(romsSubdir))
            {
                Assert.Inconclusive(
                    $"PROM not available in new-convention layout. Expected: {romsSubdir}\\525-1108-05_1.3_ver_4.bin. " +
                    "Will be satisfied by the test-fixture zip when that lands (see handoff to Sun-3 agent).");
                return;
            }

            Sun4cMachine machine = Sun4cMachine.FromRomDirectory("ss1+", parent, out string loadedPath);
            Assert.That(loadedPath, Is.Not.Empty,
                "TryLoadFirmwareByFilename must find 525-1108-05_1.3_ver_4.bin under <root>/Roms/");
            // The EPROM is type 1 physical space at 0xF6000000 (S4 Chip Set PDF p21), big
            // endian: its first word must be the file's first four bytes.
            byte[] image = File.ReadAllBytes(loadedPath);
            uint firstWord = ((uint)image[0] << 24) | ((uint)image[1] << 16) | ((uint)image[2] << 8) | image[3];
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(bus.ReadPhysical32(0xF600_0000, (int)Chips.Sun.Sun4cMemorySpace.OBIO), Is.EqualTo(firstWord),
                "the EPROM window holds the loaded image");
        }

        [Test]
        public void SS1Plus_Boot_ReachesPostMainInit()
        {
            // FromRomDirectory looks under <root>/Roms/, so pass the folder above ROMChips,
            // as PromImage_LoadsFromLegacyRomDirectory does.
            string romDir = ResolveLegacyPromDirectory();
            string parent = Path.GetDirectoryName(romDir) ?? string.Empty;
            Sun4cMachine machine = Sun4cMachine.FromRomDirectory("ss1+", parent, out string loadedPath);
            Assert.That(loadedPath, Is.Not.Empty,
                "SS1+ PROM must load before the boot test can run");
            machine.Reset();

            bool reached = false;
            for (int i = 0; i < MaxBootInstructions && !reached; i++)
            {
                machine.Step();
                if (machine.Sparc.State.PC == PostMainInit) reached = true;
            }

            Assert.That(reached, Is.True,
                $"Sun-4c SS1+ PROM (525-1108-05_1.3_ver_4.bin) must reach post_main_init "
                + $"(0x{PostMainInit:X8}) within {MaxBootInstructions:N0} instructions.");
        }
    }
}
