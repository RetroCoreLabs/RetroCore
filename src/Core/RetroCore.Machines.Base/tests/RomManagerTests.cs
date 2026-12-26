//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Tests for <see cref="RomManager"/> — the generic <c>[MachineRom]</c> slot
    /// resolver. Like the firmware-loader tests, these drive the resolver through
    /// marker machine types that are only ever reflected over (never constructed);
    /// the temp directory is passed as the <c>romsRootOverride</c> so the tests
    /// never touch the real user machine-home tree.
    /// </summary>
    [TestFixture]
    public class RomManagerTests
    {
        // MD5 of the deterministic 16-byte sequence {0,1,...,15} — baked into RmMd5OkMachine below.
        private const string Md5Seq0To15 = "1ac1ef01e96caf1be0d329331a4fc2a8";

        private string _tempRoot = string.Empty;
        private string _romsDir = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "RetroCore-RomManager-Tests-" + Guid.NewGuid().ToString("N"));
            _romsDir = Path.Combine(_tempRoot, "ROMs");
            Directory.CreateDirectory(_romsDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(_tempRoot) && Directory.Exists(_tempRoot))
            {
                try { Directory.Delete(_tempRoot, recursive: true); } catch { }
            }
        }

        private static byte[] Seq(int n)
        {
            byte[] b = new byte[n];
            for (int i = 0; i < n; i++) b[i] = (byte)i;
            return b;
        }

        // ── Basic resolution ──────────────────────────────────────────────────

        [Test]
        public void Resolve_FileFound_Resolved_WithBytesAndMd5()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(RmRequiredMachine), null, _tempRoot);

            Assert.That(report.Count, Is.EqualTo(1));
            RomSlotResult r = report[0];
            Assert.That(r.Slot, Is.EqualTo("system"));
            Assert.That(r.State, Is.EqualTo(RomSlotState.Resolved));
            Assert.That(r.IsSatisfied, Is.True);
            Assert.That(r.IsCritical, Is.False);
            Assert.That(r.Data.Length, Is.EqualTo(16));
            Assert.That(r.Md5, Is.EqualTo(Md5Seq0To15));
        }

        [Test]
        public void Resolve_RequiredMissing_IsCritical()
        {
            // ROMs dir exists but the file does not.
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(RmRequiredMachine), null, _tempRoot);

            Assert.That(report[0].State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(report[0].IsSatisfied, Is.False);
            Assert.That(report[0].IsCritical, Is.True);
        }

        [Test]
        public void Resolve_OptionalMissing_NotCritical()
        {
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(RmOptionalMachine), null, _tempRoot);

            Assert.That(report[0].State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(report[0].IsCritical, Is.False);
        }

        // ── One slot not on the machine class (a plug-in card's ROM) ─────────────

        private static MachineRomAttribute CardSlot()
        {
            return new MachineRomAttribute("card.dsp") { Files = new[] { "card.bin" }, Sizes = new[] { 16 } };
        }

        [Test]
        public void ResolveSlot_FileInASubfolder_IsFoundOnlyWhenSubfoldersAreSearched()
        {
            string cardFolder = Path.Combine(_romsDir, "card");
            Directory.CreateDirectory(cardFolder);
            File.WriteAllBytes(Path.Combine(cardFolder, "card.bin"), Seq(16));

            RomSlotResult flat = RomManager.ResolveSlot(typeof(RmRequiredMachine), CardSlot(), null, null, false, _tempRoot);
            RomSlotResult deep = RomManager.ResolveSlot(typeof(RmRequiredMachine), CardSlot(), null, null, true, _tempRoot);

            Assert.That(flat.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(deep.State, Is.EqualTo(RomSlotState.Resolved));
            Assert.That(deep.ResolvedPath, Is.EqualTo(Path.Combine(cardFolder, "card.bin")));
        }

        [Test]
        public void ResolveSlot_ExtraFolderIsSearchedAfterTheMachinesOwn()
        {
            string shared = Path.Combine(_tempRoot, "Shared");
            Directory.CreateDirectory(Path.Combine(shared, "card"));
            byte[] sharedBytes = Seq(16);
            sharedBytes[0] = 0xEE;
            File.WriteAllBytes(Path.Combine(shared, "card", "card.bin"), sharedBytes);

            RomSlotResult fromShared = RomManager.ResolveSlot(typeof(RmRequiredMachine), CardSlot(), null, new[] { shared }, true, _tempRoot);
            Assert.That(fromShared.State, Is.EqualTo(RomSlotState.Resolved));
            Assert.That(fromShared.Data[0], Is.EqualTo(0xEE), "only the shared folder has the file");

            File.WriteAllBytes(Path.Combine(_romsDir, "card.bin"), Seq(16));
            RomSlotResult fromMachine = RomManager.ResolveSlot(typeof(RmRequiredMachine), CardSlot(), null, new[] { shared }, true, _tempRoot);
            Assert.That(fromMachine.Data[0], Is.EqualTo(0x00), "the machine's own folder comes first");
        }

        [Test]
        public void ResolveSlot_CallerOverrideWins_AndAMissingFileSaysWhereItLooked()
        {
            string elsewhere = Path.Combine(_tempRoot, "elsewhere.bin");
            File.WriteAllBytes(elsewhere, Seq(16));
            Dictionary<string, string> overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "card.dsp", elsewhere } };

            RomSlotResult over = RomManager.ResolveSlot(typeof(RmRequiredMachine), CardSlot(), overrides, null, true, _tempRoot);
            RomSlotResult missing = RomManager.ResolveSlot(typeof(RmRequiredMachine), CardSlot(), null, null, true, _tempRoot);

            Assert.That(over.State, Is.EqualTo(RomSlotState.Overridden));
            Assert.That(missing.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(missing.Message, Does.Contain("card.bin").And.Contain(_romsDir));
        }

        // ── Integrity checks ──────────────────────────────────────────────────

        [Test]
        public void Resolve_WrongSize_ReportsSizeMismatch()
        {
            // RmRequiredMachine accepts only 16 bytes; write 8.
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(8));

            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(RmRequiredMachine), null, _tempRoot);

            Assert.That(report[0].State, Is.EqualTo(RomSlotState.SizeMismatch));
            Assert.That(report[0].IsCritical, Is.True, "a required slot with a wrong-size file is still critical");
        }

        [Test]
        public void Resolve_Md5Matches_Resolved()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(RmMd5OkMachine), null, _tempRoot);

            Assert.That(report[0].State, Is.EqualTo(RomSlotState.Resolved));
            Assert.That(report[0].Md5, Is.EqualTo(Md5Seq0To15));
        }

        [Test]
        public void Resolve_Md5Mismatch_ReportsChecksumMismatch()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(RmMd5WrongMachine), null, _tempRoot);

            Assert.That(report[0].State, Is.EqualTo(RomSlotState.ChecksumMismatch));
            Assert.That(report[0].Md5, Is.EqualTo(Md5Seq0To15), "the actual md5 is still reported so the user can fix the accepted list");
            Assert.That(report[0].IsSatisfied, Is.False);
        }

        // ── Overrides ─────────────────────────────────────────────────────────

        [Test]
        public void Resolve_DictionaryOverride_Wins()
        {
            // Put a normal (would-resolve) file in the ROMs dir...
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));
            // ...but override 'system' to a different file elsewhere.
            string custom = Path.Combine(_tempRoot, "custom-anywhere.bin");
            File.WriteAllBytes(custom, new byte[] { 0xAA, 0xBB });

            Dictionary<string, string> overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["system"] = custom,
            };

            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(RmRequiredMachine), overrides, _tempRoot);

            Assert.That(report[0].State, Is.EqualTo(RomSlotState.Overridden));
            Assert.That(report[0].IsSatisfied, Is.True);
            Assert.That(report[0].ResolvedPath, Is.EqualTo(custom));
            Assert.That(report[0].Data, Is.EqualTo(new byte[] { 0xAA, 0xBB }));
        }

        [Test]
        public void Resolve_OverrideMissingFile_Missing()
        {
            Dictionary<string, string> overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["system"] = Path.Combine(_tempRoot, "does-not-exist.rom"),
            };

            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(RmRequiredMachine), overrides, _tempRoot);

            Assert.That(report[0].State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(report[0].IsCritical, Is.True);
        }

        [Test]
        public void Resolve_OverrideFile_RomsOverrideJson_Applied()
        {
            string custom = Path.Combine(_tempRoot, "from-json.bin");
            File.WriteAllBytes(custom, new byte[] { 1, 2, 3 });
            // roms.override.json lives in the machine home (the temp root here).
            File.WriteAllText(Path.Combine(_tempRoot, RomManager.OverrideFileName),
                "{ \"system\": " + System.Text.Json.JsonSerializer.Serialize(custom) + " }");

            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(RmRequiredMachine), null, _tempRoot);

            Assert.That(report[0].State, Is.EqualTo(RomSlotState.Overridden));
            Assert.That(report[0].ResolvedPath, Is.EqualTo(custom));
        }

        // ── Per-model overrides in a machine home shared by several models ─────

        // Several models can share one machine home (the four PC/AT models share
        // Machines\PCAT), and so one roms.override.json. A section named after a model's
        // [Machine] Id holds that model's own overrides; a plain "slot": "path" line is shared
        // by every model in the folder. Until 2026-11-10 only the plain form existed, and the
        // PC/AT 486 boards booted the 286 BIOS a user had picked for the 286.

        [Test]
        public void Resolve_OverrideFile_ModelSection_AppliesToThatModelOnly()
        {
            string custom = Path.Combine(_tempRoot, "model-a.bin");
            File.WriteAllBytes(custom, new byte[] { 1, 2, 3 });
            File.WriteAllText(Path.Combine(_tempRoot, RomManager.OverrideFileName),
                "{ \"rm-model-a\": { \"system\": " + System.Text.Json.JsonSerializer.Serialize(custom) + " } }");
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            IReadOnlyList<RomSlotResult> a = RomManager.Resolve(typeof(RmModelAMachine), null, _tempRoot);
            IReadOnlyList<RomSlotResult> b = RomManager.Resolve(typeof(RmModelBMachine), null, _tempRoot);

            Assert.That(a[0].State, Is.EqualTo(RomSlotState.Overridden), "model A uses its own section");
            Assert.That(a[0].ResolvedPath, Is.EqualTo(custom));
            Assert.That(b[0].State, Is.EqualTo(RomSlotState.Resolved), "model B is not affected by model A's section");
        }

        [Test]
        public void Resolve_OverrideFile_ModelSection_WinsOverTheSharedLine()
        {
            string shared = Path.Combine(_tempRoot, "shared.bin");
            string own = Path.Combine(_tempRoot, "own.bin");
            File.WriteAllBytes(shared, new byte[] { 1 });
            File.WriteAllBytes(own, new byte[] { 2 });
            File.WriteAllText(Path.Combine(_tempRoot, RomManager.OverrideFileName),
                "{ \"system\": " + System.Text.Json.JsonSerializer.Serialize(shared)
                + ", \"rm-model-a\": { \"system\": " + System.Text.Json.JsonSerializer.Serialize(own) + " } }");

            IReadOnlyList<RomSlotResult> a = RomManager.Resolve(typeof(RmModelAMachine), null, _tempRoot);
            IReadOnlyList<RomSlotResult> b = RomManager.Resolve(typeof(RmModelBMachine), null, _tempRoot);

            Assert.That(a[0].ResolvedPath, Is.EqualTo(own), "model A's own line wins");
            Assert.That(b[0].ResolvedPath, Is.EqualTo(shared), "model B still gets the shared line");
        }

        [Test]
        public void Resolve_OverrideFile_EmptyModelEntry_SwitchesTheSharedLineOff()
        {
            string shared = Path.Combine(_tempRoot, "shared.bin");
            File.WriteAllBytes(shared, new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));
            File.WriteAllText(Path.Combine(_tempRoot, RomManager.OverrideFileName),
                "{ \"system\": " + System.Text.Json.JsonSerializer.Serialize(shared)
                + ", \"rm-model-a\": { \"system\": \"\" } }");

            IReadOnlyList<RomSlotResult> a = RomManager.Resolve(typeof(RmModelAMachine), null, _tempRoot);

            Assert.That(a[0].State, Is.EqualTo(RomSlotState.Resolved), "model A searches the ROMs folder as normal");
        }

        [Test]
        public void SaveModelOverrides_KeepsOtherModelsAndTheSharedLines()
        {
            string file = Path.Combine(_tempRoot, RomManager.OverrideFileName);
            File.WriteAllText(file, "{ \"system\": \"shared-path\", \"rm-model-b\": { \"system\": \"b-path\" } }");

            Dictionary<string, string> mine = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["system"] = "a-path",
            };
            RomManager.SaveModelOverrides(typeof(RmModelAMachine), _tempRoot, mine);

            Dictionary<string, string> a = RomManager.LoadOverrides(typeof(RmModelAMachine), _tempRoot);
            Dictionary<string, string> b = RomManager.LoadOverrides(typeof(RmModelBMachine), _tempRoot);
            Dictionary<string, string> c = RomManager.LoadOverrides(typeof(RmRequiredMachine), _tempRoot);
            Assert.That(a["system"], Is.EqualTo("a-path"));
            Assert.That(b["system"], Is.EqualTo("b-path"));
            Assert.That(c["system"], Is.EqualTo("shared-path"), "a model with no section still gets the shared line");
        }

        // ── Misc ──────────────────────────────────────────────────────────────

        [Test]
        public void Resolve_NoRomSlots_ReturnsEmpty()
        {
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(RmNoSlotsMachine), null, _tempRoot);
            Assert.That(report, Is.Empty);
        }

        [Test]
        public void ComputeMd5_KnownVector()
        {
            Assert.That(RomManager.ComputeMd5(Seq(16)), Is.EqualTo(Md5Seq0To15));
            // MD5 of the empty input — the canonical d41d8cd9... vector.
            Assert.That(RomManager.ComputeMd5(Array.Empty<byte>()), Is.EqualTo("d41d8cd98f00b204e9800998ecf8427e"));
        }

        // ── Marker machine types (reflected over, never constructed) ───────────

        [MediaDirectory(MachineMediaType.Firmware, "ROMs", "test ROMs folder")]
        [MachineRom("system", Required = true, Files = new[] { "sys.rom" }, Sizes = new[] { 16 },
            Description = "required 16-byte system ROM")]
        private sealed class RmRequiredMachine : MachineBaseTests.LoaderMarkerMachine { }

        // Two models sharing one machine home (the temp root), told apart by their Id.
        [Machine(Id = "rm-model-a")]
        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = true, Files = new[] { "sys.rom" })]
        private sealed class RmModelAMachine : MachineBaseTests.LoaderMarkerMachine { }

        [Machine(Id = "rm-model-b")]
        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = true, Files = new[] { "sys.rom" })]
        private sealed class RmModelBMachine : MachineBaseTests.LoaderMarkerMachine { }

        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("video", Required = false, Files = new[] { "vid.rom" })]
        private sealed class RmOptionalMachine : MachineBaseTests.LoaderMarkerMachine { }

        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = true, Files = new[] { "sys.rom" }, Sizes = new[] { 16 },
            Md5 = new[] { Md5Seq0To15 })]
        private sealed class RmMd5OkMachine : MachineBaseTests.LoaderMarkerMachine { }

        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = true, Files = new[] { "sys.rom" }, Sizes = new[] { 16 },
            Md5 = new[] { "00000000000000000000000000000000" })]
        private sealed class RmMd5WrongMachine : MachineBaseTests.LoaderMarkerMachine { }

        private sealed class RmNoSlotsMachine : MachineBaseTests.LoaderMarkerMachine { }
    }
}
