//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Desktop.Hosting.Config;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Covers the layered config service: round-trip, global/per-machine layering, unknown-key
    /// preservation, corrupt/missing degradation, and legacy-prefs migration.
    /// </summary>
    [TestFixture]
    public sealed class ConfigServiceTests
    {
        /// <summary>A unique temp root per test, removed in teardown.</summary>
        private string _root = string.Empty;

        /// <summary>
        /// Creates a fresh temp root for each test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            // GUID-free unique name (Guid.NewGuid is fine in tests, but keep it deterministic-ish).
            _root = Path.Combine(Path.GetTempPath(), "RetroCoreCfgTest_" + TestContext.CurrentContext.Test.ID);
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }

            Directory.CreateDirectory(_root);
        }

        /// <summary>
        /// Removes the temp root after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_root))
                {
                    Directory.Delete(_root, true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }

        /// <summary>
        /// The global config round-trips through disk.
        /// </summary>
        [Test]
        public void Global_round_trips()
        {
            RetroCoreConfigService a = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            a.Global.LastMachineId = "c64";
            a.Global.RecentMachineIds = new string[] { "c64", "dragon32" };
            a.SaveGlobal();

            RetroCoreConfigService b = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            Assert.That(b.Global.LastMachineId, Is.EqualTo("c64"));
            Assert.That(b.Global.RecentMachineIds, Is.EqualTo(new string[] { "c64", "dragon32" }));
        }

        /// <summary>
        /// A per-model config round-trips, once its setup is saved, under
        /// <c>ROOT/Machines/folder/Setups/id/Default/setup.json</c> (machine setups, Ronny's
        /// decisions of 2026-11-18: a setup per board, saved only when the user saves it).
        /// </summary>
        [Test]
        public void Machine_round_trips_under_machine_home()
        {
            RetroCoreConfigService a = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            MachineConfig c64 = a.Machines.GetMachine(new MachineConfigKey("C64", "C64"));
            c64.Cartridge = "game.crt";
            a.Machines.MarkChanged(new MachineConfigKey("C64", "C64"));
            Assert.That(a.Machines.SaveSetup(new MachineConfigKey("C64", "C64"), out string? problem), Is.True, problem);

            // Named for the MODEL, not just the folder: several models can share one folder
            // (every Macintosh shares "Macintosh"), and a single file per folder meant they
            // shared their settings — including their mounted disks.
            string expected = Path.Combine(_root, "Machines", "C64", "Setups", "C64", "Default", "setup.json");
            Assert.That(File.Exists(expected), Is.True,
                "a model's config should live under its machine home, named for the model");

            RetroCoreConfigService b = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            // A name with no folder is a file in the machine's Media folder: a setup names its
            // images relative to that folder (decision 7, 2026-11-18) and reads them back full.
            Assert.That(b.Machines.GetMachine(new MachineConfigKey("C64", "C64")).Cartridge,
                Is.EqualTo(Path.Combine(_root, "Machines", "C64", "Media", "game.crt")));
        }

        /// <summary>
        /// A machine override wins; with no override the global value is used; with neither, empty.
        /// </summary>
        [Test]
        public void Joysticks_layer_machine_over_global()
        {
            RetroCoreConfigService svc = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());

            // Neither layer set → empty.
            Assert.That(svc.GetJoystickAssignments(new MachineConfigKey("C64", "C64")).Length, Is.EqualTo(0));

            // Global only → global value.
            svc.Global.Input = new InputConfig { Joysticks = new[] { new JoystickAssignment { Controller = 0, Port = 0 } } };
            Assert.That(svc.GetJoystickAssignments(new MachineConfigKey("C64", "C64"))[0].Port, Is.EqualTo(0));

            // Machine override wins.
            svc.Machines.GetMachine(new MachineConfigKey("C64", "C64")).Input = new InputConfig { Joysticks = new[] { new JoystickAssignment { Controller = 0, Port = 1 } } };
            Assert.That(svc.GetJoystickAssignments(new MachineConfigKey("C64", "C64"))[0].Port, Is.EqualTo(1));

            // A different machine without an override still sees the global value.
            Assert.That(svc.GetJoystickAssignments(new MachineConfigKey("Dragon64", "Dragon64"))[0].Port, Is.EqualTo(0));
        }

        /// <summary>
        /// Joystick assignments resolve layered and persist.
        /// </summary>
        [Test]
        public void Joystick_assignments_resolve_and_persist()
        {
            RetroCoreConfigService a = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            a.Global.Input = new InputConfig
            {
                Joysticks = new[]
                {
                    new JoystickAssignment { Controller = 0, Port = 0 },
                    new JoystickAssignment { Controller = 1, Port = 1 },
                },
            };
            a.SaveGlobal();

            RetroCoreConfigService b = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            JoystickAssignment[] assigns = b.GetJoystickAssignments(default);
            Assert.That(assigns.Length, Is.EqualTo(2));
            Assert.That(assigns[1].Controller, Is.EqualTo(1));
            Assert.That(assigns[1].Port, Is.EqualTo(1));
        }

        /// <summary>
        /// The typed setters change the running settings, and those reach disk when the setup is saved.
        /// </summary>
        [Test]
        public void Typed_setters_persist_once_the_setup_is_saved()
        {
            RetroCoreConfigService a = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            a.SetLastMachine("tiki100");
            a.SetDapTcp(true, 4712);
            a.Machines.SetMachineControllers(new MachineConfigKey("C64", "C64"),
                new List<RetroCore.Abstractions.Controllers.ControllerPortSettings>
                {
                    new RetroCore.Abstractions.Controllers.ControllerPortSettings { Port = "control2", Pad = 2 },
                },
                true);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            a.Machines.SaveSetup(new MachineConfigKey("C64", "C64"), out _);
            a.SetWindow(800, 600, 10, 20, false);

            // A fresh service reads the persisted values back — no explicit SaveGlobal was called.
            RetroCoreConfigService b = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            Assert.That(b.Global.LastMachineId, Is.EqualTo("tiki100"));
            Assert.That(b.Global.Debug!.DapTcpEnabled, Is.True);
            Assert.That(b.Global.Debug!.DapTcpPort, Is.EqualTo(4712));
            Assert.That(b.Machines.GetMachineControllers(new MachineConfigKey("C64", "C64"))![0].Pad, Is.EqualTo(2));
            Assert.That(b.Machines.GetMachineKeyboardJoystick(new MachineConfigKey("C64", "C64")), Is.True);
            Assert.That(b.Global.Window!.Width, Is.EqualTo(800));
            Assert.That(b.Global.Window!.Maximized, Is.False);
        }

        /// <summary>
        /// An unknown key written by a newer build survives a load-then-save cycle.
        /// </summary>
        [Test]
        public void Unknown_keys_are_preserved()
        {
            string path = Path.Combine(_root, "config.json");
            File.WriteAllText(path, "{ \"LastMachineId\": \"c64\", \"FutureSetting\": { \"x\": 7 } }");

            RetroCoreConfigService svc = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            svc.SaveGlobal();

            // The save goes to the top of the data root, where config.json always was (house UI guide section 17).
            string after = File.ReadAllText(Path.Combine(_root, "config.json"));
            Assert.That(after, Does.Contain("FutureSetting"), "newer-build keys must not be dropped");
        }

        /// <summary>
        /// A corrupt file degrades to defaults without throwing.
        /// </summary>
        [Test]
        public void Corrupt_file_degrades_to_defaults()
        {
            File.WriteAllText(Path.Combine(_root, "config.json"), "{ this is not json");

            RetroCoreConfigService svc = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            Assert.That(svc.Global.LastMachineId, Is.Null);
        }

        /// <summary>
        /// The legacy ui-prefs.json last-machine value is imported when no global config exists.
        /// </summary>
        [Test]
        public void Legacy_prefs_are_migrated()
        {
            string legacy = Path.Combine(_root, "legacy-ui-prefs.json");
            File.WriteAllText(legacy, "{ \"LastMachineId\": \"dragon64\" }");

            RetroCoreConfigService svc = new RetroCoreConfigService(_root, legacyPrefsPathOverride: legacy);
            Assert.That(svc.Global.LastMachineId, Is.EqualTo("dragon64"));

            // And it was written to config.json at the top of the root.
            Assert.That(File.Exists(Path.Combine(_root, "config.json")), Is.True);
        }

        /// <summary>
        /// The per-machine mounted-disk set round-trips, and an empty set drops the section.
        /// </summary>
        [Test]
        public void Machine_storage_round_trips_and_clears()
        {
            RetroCoreConfigService a = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            a.Machines.SetMachineStorage(new MachineConfigKey("C64", "C64"), new[]
            {
                new MountedImage { SlotId = "drive", Unit = 0, Path = OutsideFile("games", "arkanoid.d64"), ReadOnly = true },
                new MountedImage { SlotId = "drive", Unit = 1, Path = OutsideFile("games", "disk2.d81"), ReadOnly = false },
            });
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            a.Machines.SaveSetup(new MachineConfigKey("C64", "C64"), out _);

            RetroCoreConfigService b = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            MountedImage[]? disks = b.Machines.GetMachine(new MachineConfigKey("C64", "C64")).Storage?.Disks;
            Assert.That(disks, Is.Not.Null);
            Assert.That(disks!.Length, Is.EqualTo(2));
            Assert.That(disks[1].Unit, Is.EqualTo(1));
            Assert.That(disks[1].Path, Is.EqualTo(OutsideFile("games", "disk2.d81")));
            Assert.That(disks[0].ReadOnly, Is.True);

            // An empty set clears the section entirely (null, not an empty array).
            b.Machines.SetMachineStorage(new MachineConfigKey("C64", "C64"), System.Array.Empty<MountedImage>());
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            b.Machines.SaveSetup(new MachineConfigKey("C64", "C64"), out _);
            RetroCoreConfigService c = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            Assert.That(c.Machines.GetMachine(new MachineConfigKey("C64", "C64")).Storage, Is.Null);
        }

        /// <summary>
        /// RecordMount remembers each disk until it is ejected: mounting adds it, remounting a
        /// different image on the same slot+unit replaces it, and ejecting (null path) drops it —
        /// all persisted so the set survives an app restart.
        /// </summary>
        [Test]
        public void RecordMount_remembers_until_ejected()
        {
            RetroCoreConfigService a = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());

            // Mount two discs.
            a.Machines.RecordMount(new MachineConfigKey("BBCMicro", "BBCMicro"), "disk", 0, OutsideFile("disks", "exile.ssd"), readOnly: false);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            a.Machines.SaveSetup(new MachineConfigKey("BBCMicro", "BBCMicro"), out _);
            a.Machines.RecordMount(new MachineConfigKey("BBCMicro", "BBCMicro"), "disk", 1, OutsideFile("disks", "elite.ssd"), readOnly: true);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            a.Machines.SaveSetup(new MachineConfigKey("BBCMicro", "BBCMicro"), out _);

            // A fresh service (simulating an app restart) sees both.
            RetroCoreConfigService b = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            MountedImage[] disks = b.Machines.GetMachine(new MachineConfigKey("BBCMicro", "BBCMicro")).Storage!.Disks!;
            Assert.That(disks.Length, Is.EqualTo(2));

            // Remounting drive 0 with a new image REPLACES the entry (not duplicates it).
            b.Machines.RecordMount(new MachineConfigKey("BBCMicro", "BBCMicro"), "disk", 0, OutsideFile("disks", "repton.ssd"), readOnly: false);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            b.Machines.SaveSetup(new MachineConfigKey("BBCMicro", "BBCMicro"), out _);
            RetroCoreConfigService c = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            MountedImage[] afterRemount = c.Machines.GetMachine(new MachineConfigKey("BBCMicro", "BBCMicro")).Storage!.Disks!;
            Assert.That(afterRemount.Length, Is.EqualTo(2), "remount replaces, does not duplicate");
            Assert.That(FindUnit(afterRemount, "disk", 0).Path, Is.EqualTo(OutsideFile("disks", "repton.ssd")));
            Assert.That(FindUnit(afterRemount, "disk", 1).Path, Is.EqualTo(OutsideFile("disks", "elite.ssd")), "the other drive is untouched");

            // Ejecting drive 0 (null path) drops just that entry.
            c.Machines.RecordMount(new MachineConfigKey("BBCMicro", "BBCMicro"), "disk", 0, null, readOnly: false);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            c.Machines.SaveSetup(new MachineConfigKey("BBCMicro", "BBCMicro"), out _);
            RetroCoreConfigService d = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            MountedImage[] afterEject = d.Machines.GetMachine(new MachineConfigKey("BBCMicro", "BBCMicro")).Storage!.Disks!;
            Assert.That(afterEject.Length, Is.EqualTo(1));
            Assert.That(afterEject[0].Unit, Is.EqualTo(1), "only the ejected drive is forgotten");

            // Ejecting the last disc drops the section entirely.
            d.Machines.RecordMount(new MachineConfigKey("BBCMicro", "BBCMicro"), "disk", 1, null, readOnly: false);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            d.Machines.SaveSetup(new MachineConfigKey("BBCMicro", "BBCMicro"), out _);
            RetroCoreConfigService e = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            Assert.That(e.Machines.GetMachine(new MachineConfigKey("BBCMicro", "BBCMicro")).Storage, Is.Null);
        }

        /// <summary>
        /// A SCSI mount keeps its device type and drive model across a save and a reload, so the
        /// machine gets the same drive back on the next launch; remounting the unit replaces both.
        /// </summary>
        [Test]
        public void RecordMount_keeps_device_type_and_drive_model()
        {
            MachineConfigKey sun = new MachineConfigKey("Sun3", "Sun3_60");
            RetroCoreConfigService a = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            a.Machines.RecordMount(sun, "scsi0", 0, @"C:\disks\sunos.img", readOnly: false, deviceType: "disk", driveModel: "Micropolis1375");
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            a.Machines.SaveSetup(sun, out _);

            RetroCoreConfigService b = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            MountedImage[] disks = b.Machines.GetMachine(sun).Storage!.Disks!;
            Assert.That(disks.Length, Is.EqualTo(1));
            Assert.That(disks[0].DeviceType, Is.EqualTo("disk"));
            Assert.That(disks[0].DriveModel, Is.EqualTo("Micropolis1375"));

            b.Machines.RecordMount(sun, "scsi0", 0, @"C:\disks\sunos.img", readOnly: false, deviceType: "disk", driveModel: "Sun3Disk");
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            b.Machines.SaveSetup(sun, out _);
            RetroCoreConfigService c = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            MountedImage[] again = c.Machines.GetMachine(sun).Storage!.Disks!;
            Assert.That(again.Length, Is.EqualTo(1));
            Assert.That(again[0].DriveModel, Is.EqualTo("Sun3Disk"));
        }

        /// <summary>
        /// The pure upsert helper preserves the order of unrelated entries and is case-insensitive on the slot id.
        /// </summary>
        [Test]
        public void UpsertMount_is_order_preserving_and_case_insensitive()
        {
            MountedImage[] start =
            {
                new MountedImage { SlotId = "disk", Unit = 0, Path = "a" },
                new MountedImage { SlotId = "tape", Unit = 0, Path = "t" },
                new MountedImage { SlotId = "disk", Unit = 1, Path = "b" },
            };

            // Replace disk/0 (different case) — order of the rest is preserved.
            MountedImage[] after = MachineConfigStore.UpsertMount(start, "DISK", 0, "a2", readOnly: false);
            Assert.That(after.Length, Is.EqualTo(3));
            Assert.That(after[0].SlotId, Is.EqualTo("tape"), "the replaced entry is re-appended; others keep order");
            Assert.That(after[2].Path, Is.EqualTo("a2"));

            // Eject tape/0 — only the two disk entries remain (slot id kept verbatim per entry).
            MountedImage[] ejected = MachineConfigStore.UpsertMount(after, "tape", 0, null, readOnly: false);
            Assert.That(ejected.Length, Is.EqualTo(2));
            for (int i = 0; i < ejected.Length; i++)
            {
                Assert.That(ejected[i].SlotId, Is.EqualTo("disk").IgnoreCase);
            }
        }

        /// <summary>Find the entry for a slot+unit (test helper).</summary>
        private static MountedImage FindUnit(MountedImage[] disks, string slotId, int unit)
        {
            for (int i = 0; i < disks.Length; i++)
            {
                if (string.Equals(disks[i].SlotId, slotId, StringComparison.OrdinalIgnoreCase) && disks[i].Unit == unit)
                {
                    return disks[i];
                }
            }

            throw new AssertionException($"no entry for {slotId}/{unit}");
        }

        /// <summary>
        /// The per-machine inserted-cartridge path round-trips, and eject (null) clears it.
        /// </summary>
        [Test]
        public void Machine_cartridge_round_trips_and_clears()
        {
            RetroCoreConfigService a = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            a.Machines.SetMachineCartridge(new MachineConfigKey("C64", "C64"), OutsideFile("carts", "simons-basic.crt"));
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            a.Machines.SaveSetup(new MachineConfigKey("C64", "C64"), out _);

            RetroCoreConfigService b = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            Assert.That(b.Machines.GetMachine(new MachineConfigKey("C64", "C64")).Cartridge, Is.EqualTo(OutsideFile("carts", "simons-basic.crt")));

            b.Machines.SetMachineCartridge(new MachineConfigKey("C64", "C64"), null);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            b.Machines.SaveSetup(new MachineConfigKey("C64", "C64"), out _);
            RetroCoreConfigService c = new RetroCoreConfigService(_root, legacyPrefsPathOverride: NoLegacy());
            Assert.That(c.Machines.GetMachine(new MachineConfigKey("C64", "C64")).Cartridge, Is.Null);
        }

        /// <summary>
        /// The full path of a file outside the machine's media folder, on the system the test runs
        /// on. "C:\..." is a full path on Windows only; elsewhere the settings take it as a name
        /// inside the media folder.
        /// </summary>
        /// <param name="folder">The folder, directly under the root of the drive.</param>
        /// <param name="file">The file name.</param>
        /// <returns>The path. The file does not exist; the settings do not look for it.</returns>
        private static string OutsideFile(string folder, string file)
        {
            return Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, folder, file);
        }

        /// <summary>
        /// Returns a legacy-prefs path that does not exist, so migration is a no-op for most tests.
        /// </summary>
        /// <returns>
        /// A non-existent path under the temp root.
        /// </returns>
        private string NoLegacy()
        {
            return Path.Combine(_root, "no-such-legacy.json");
        }
    }
}
