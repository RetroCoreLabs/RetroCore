//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;

using RetroCore.Hosting.Machines.Config;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// Machine setups on disk (<see cref="MachineSetupStore"/> and the setup half of
    /// <see cref="MachineConfigStore"/>): the first setup made from the older settings, save as,
    /// save over, load, rename, delete, missing images, and changes kept until saved. Every test
    /// works in its own temporary settings root, never the user's real folder.
    /// </summary>
    [TestFixture]
    public sealed class MachineSetupStoreTests
    {
        /// <summary>The model used by the tests.</summary>
        private static readonly MachineConfigKey Board = new MachineConfigKey("PCAT", "pcat486-cs4031");

        /// <summary>The model's BIOS settings file.</summary>
        private const string CmosFile = "cmos-pcat486-cs4031.bin";

        /// <summary>The temporary settings root of the test.</summary>
        private string _root = string.Empty;

        /// <summary>
        /// Makes an empty settings root.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RetroCoreSetupTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        /// <summary>
        /// Removes the settings root.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }

        /// <summary>
        /// The older config file, the model's battery-backed memory files and its ROM choice
        /// become the setup "Default"; images in the Media folder are written relative; the older
        /// file is renamed, not deleted; the older Nvram files stay.
        /// </summary>
        [Test]
        public void Old_settings_become_the_setup_Default()
        {
            string home = Home();
            string floppy = MakeImage("Disks", "pcdos330.img");
            string disk = MakeImage("HardDisks", "hd10.img");
            WriteOldConfig(floppy, disk);
            byte[] cmos = Bytes(128, 7);
            byte[] mac = new byte[] { 0, 0, 0x1B, 1, 2, 3 };
            Directory.CreateDirectory(Path.Combine(home, "Nvram"));
            File.WriteAllBytes(Path.Combine(home, "Nvram", "cmos-pcat486-cs4031.bin"), cmos);
            File.WriteAllBytes(Path.Combine(home, "Nvram", "ne2000-mac-pcat486-cs4031.bin"), mac);
            File.WriteAllBytes(Path.Combine(home, "Nvram", "cmos-pcat286.bin"), Bytes(128, 1));
            File.WriteAllBytes(Path.Combine(home, "Nvram", "shared.bin"), Bytes(8, 5));
            File.WriteAllText(Path.Combine(home, "config-pcat286.json"), "{}");
            Directory.CreateDirectory(Path.Combine(home, "ROMs"));
            string rom = Path.Combine(home, "ROMs", "chips_1.ami");
            File.WriteAllBytes(rom, new byte[16]);
            File.WriteAllText(Path.Combine(home, "roms.override.json"),
                "{ \"pcat486-cs4031\": { \"bios\": " + JsonSerializer.Serialize(rom) + " } }");

            MachineConfigStore store = new MachineConfigStore(_root);
            MachineConfig config = store.GetMachine(Board);

            string setupDir = Path.Combine(home, "Setups", "pcat486-cs4031", "Default");
            Assert.That(store.CurrentSetupName(Board), Is.EqualTo("Default"));
            Assert.That(config.Storage!.Disks!.Length, Is.EqualTo(2), "the mounted disks come along");
            Assert.That(config.Storage.Disks[0].Path, Is.EqualTo(floppy), "read back as a full path");
            string json = File.ReadAllText(Path.Combine(setupDir, "setup.json"));
            Assert.That(json, Does.Contain("\"Disks/pcdos330.img\""), "written relative to the Media folder");
            Assert.That(json, Does.Contain("\"HardDisks/hd10.img\""));
            Assert.That(json, Does.Contain("\"Name\": \"Default\""));
            Assert.That(json, Does.Contain("\"Model\": \"pcat486-cs4031\""));
            Assert.That(json, Does.Contain("\"bios\": \"chips_1.ami\""), "the ROM is named by file name");
            Assert.That(File.ReadAllBytes(Path.Combine(setupDir, "Nvram", "cmos-pcat486-cs4031.bin")), Is.EqualTo(cmos));
            Assert.That(File.ReadAllBytes(Path.Combine(setupDir, "Nvram", "ne2000-mac-pcat486-cs4031.bin")), Is.EqualTo(mac));
            Assert.That(File.Exists(Path.Combine(setupDir, "Nvram", "cmos-pcat286.bin")), Is.False, "another board's file stays out");
            Assert.That(File.Exists(Path.Combine(setupDir, "Nvram", "shared.bin")), Is.True, "a file every model of the folder shares comes along");
            Assert.That(File.Exists(Path.Combine(home, "config-pcat486-cs4031.json")), Is.False);
            Assert.That(File.Exists(Path.Combine(home, "config-pcat486-cs4031.json.converted")), Is.True, "kept, not deleted");
            Assert.That(File.Exists(Path.Combine(home, "Nvram", "cmos-pcat486-cs4031.bin")), Is.True, "the older Nvram file stays");
            Assert.That(store.HasUnsavedChanges(Board), Is.False, "a fresh conversion has nothing to save");
        }

        /// <summary>
        /// Running the conversion again changes nothing.
        /// </summary>
        [Test]
        public void Conversion_runs_once()
        {
            WriteOldConfig(MakeImage("Disks", "a.img"), MakeImage("HardDisks", "b.img"));
            new MachineConfigStore(_root).GetMachine(Board);
            string file = Path.Combine(Home(), "Setups", "pcat486-cs4031", "Default", "setup.json");
            string first = File.ReadAllText(file);

            Assert.That(new MachineSetupStore(_root).EnsureSetups(Board), Is.False, "the second run has nothing to do");
            new MachineConfigStore(_root).GetMachine(Board);
            Assert.That(File.ReadAllText(file), Is.EqualTo(first));
            Assert.That(new MachineSetupStore(_root).List(Board).Count, Is.EqualTo(1));
        }

        /// <summary>
        /// A model with no older settings gets an empty "Default".
        /// </summary>
        [Test]
        public void Model_without_old_settings_gets_an_empty_Default()
        {
            List<MachineSetupInfo> list = new MachineSetupStore(_root).List(Board);
            Assert.That(list.Count, Is.EqualTo(1));
            Assert.That(list[0].Name, Is.EqualTo("Default"));
            Assert.That(list[0].IsCurrent, Is.True);
        }

        /// <summary>
        /// A change is kept while the program runs and reaches the disk only when the setup is
        /// saved (decision 2).
        /// </summary>
        [Test]
        public void Changes_are_kept_until_the_setup_is_saved()
        {
            string disk = MakeImage("HardDisks", "os2.img");
            MachineConfigStore store = new MachineConfigStore(_root);
            store.RecordMount(Board, "hdd", 0, disk, false);

            Assert.That(store.HasUnsavedChanges(Board), Is.True);
            Assert.That(new MachineConfigStore(_root).GetMachine(Board).Storage, Is.Null, "not on disk before Save");

            Assert.That(store.SaveSetup(Board, out string? problem), Is.True, problem);
            Assert.That(store.HasUnsavedChanges(Board), Is.False);
            MountedImage[] disks = new MachineConfigStore(_root).GetMachine(Board).Storage!.Disks!;
            Assert.That(disks[0].Path, Is.EqualTo(disk));
        }

        /// <summary>
        /// Throwing the changes away brings back the saved settings. The BIOS settings stay as they
        /// are: battery-backed memory is always saved (Ronny, 2026-12-28).
        /// </summary>
        [Test]
        public void Throw_away_brings_back_the_saved_setup()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            string nvram = store.Setups.InUseNvramFolder(Board);
            store.SetMachineOptions(Board, new Dictionary<string, string> { { "memory", "16M" } });
            File.WriteAllBytes(Path.Combine(nvram, "cmos-pcat486-cs4031.bin"), Bytes(128, 9));
            Assert.That(store.HasUnsavedChanges(Board), Is.True);

            store.ThrowAwayChanges(Board);

            Assert.That(store.HasUnsavedChanges(Board), Is.False);
            Assert.That(store.GetMachineOptions(Board).Count, Is.EqualTo(0));
            Assert.That(File.ReadAllBytes(SetupCmos("Default")), Is.EqualTo(Bytes(128, 9)));
        }

        /// <summary>
        /// The running machine's BIOS settings are the setup's own files, so a change in them is
        /// in the setup at once and is nothing to ask about (Ronny, 2026-12-28).
        /// </summary>
        [Test]
        public void Changed_bios_settings_are_in_the_setup_and_not_unsaved()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            string nvram = store.Setups.InUseNvramFolder(Board);

            File.WriteAllBytes(Path.Combine(nvram, "cmos-pcat486-cs4031.bin"), Bytes(128, 3));

            Assert.That(File.ReadAllBytes(SetupCmos("Default")), Is.EqualTo(Bytes(128, 3)));
            Assert.That(store.HasUnsavedChanges(Board), Is.False);
        }

        /// <summary>
        /// Saving over another setup, or saving a loaded setup before its machine is built: the
        /// setup that is only loaded keeps its own BIOS settings, not those of the old machine.
        /// </summary>
        [Test]
        public void Saving_a_setup_loaded_for_the_next_machine_keeps_its_own_bios_settings()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            File.WriteAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 1));
            store.SaveSetupAs(Board, "Other", out _);
            File.WriteAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 2));

            Assert.That(store.LoadSetup(Board, "Default", out string? problem, nvramWhenNextMachineIsBuilt: true), Is.True, problem);
            Assert.That(store.SaveSetup(Board, out problem), Is.True, problem);
            Assert.That(File.ReadAllBytes(SetupCmos("Default")), Is.EqualTo(Bytes(128, 1)), "save over the loaded setup");

            Assert.That(store.SaveSetupAs(Board, "Third", out problem), Is.True, problem);
            Assert.That(File.ReadAllBytes(SetupCmos("Third")), Is.EqualTo(Bytes(128, 1)), "a new setup from the loaded one");
            Assert.That(File.ReadAllBytes(SetupCmos("Other")), Is.EqualTo(Bytes(128, 2)), "the old machine's setup");
        }

        /// <summary>
        /// A setup renamed while its machine runs: the machine's next save goes into the renamed setup.
        /// </summary>
        [Test]
        public void Rename_while_the_machine_runs_moves_its_bios_settings_along()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            File.WriteAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 1));

            Assert.That(store.Setups.Rename(Board, "Default", "Work", out string? problem), Is.True, problem);
            File.WriteAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 2));

            Assert.That(File.ReadAllBytes(SetupCmos("Work")), Is.EqualTo(Bytes(128, 2)));
            Assert.That(Directory.Exists(Path.Combine(Home(), "Setups", "pcat486-cs4031", "Default")), Is.False);
        }

        /// <summary>
        /// A program that holds the setup's file for a moment, as a virus scanner does right after a
        /// write, only delays a rename.
        /// </summary>
        /// <param name="share">What the program lets others do with the file meanwhile.</param>
        [TestCase(FileShare.None)]
        [TestCase(FileShare.Read)]
        public void Rename_waits_for_a_file_that_is_held_for_a_moment(FileShare share)
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            _ = store.GetMachine(Board);
            string file = Path.Combine(Home(), "Setups", "pcat486-cs4031", "Default", "setup.json");
            MachineConfig config = MachineConfigStore.LoadOrDefault<MachineConfig>(file);
            config.Description = "kept";
            MachineConfigStore.Save(file, config);
            FileStream held = new FileStream(file, FileMode.Open, FileAccess.Read, share);
            using Timer letGo = new Timer(_ => held.Dispose(), null, 200, Timeout.Infinite);

            Assert.That(store.Setups.Rename(Board, "Default", "Work", out string? problem), Is.True, problem);

            Assert.That(store.Setups.ReadSetup(Board, "Work")!.Description, Is.EqualTo("kept"));
            Assert.That(store.CurrentSetupName(Board), Is.EqualTo("Work"));
        }

        /// <summary>
        /// A setup whose file cannot be read is not renamed, and the file stays as it was.
        /// </summary>
        [Test]
        public void Rename_of_a_setup_that_cannot_be_read_changes_nothing()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            _ = store.GetMachine(Board);
            string file = Path.Combine(Home(), "Setups", "pcat486-cs4031", "Default", "setup.json");
            File.WriteAllText(file, "{ not json");

            Assert.That(store.Setups.Rename(Board, "Default", "Work", out string? problem), Is.False);

            Assert.That(problem, Does.Contain("Default"));
            Assert.That(File.ReadAllText(file), Is.EqualTo("{ not json"));
        }

        /// <summary>
        /// A setup deleted while the machine built with it still runs (another setup was loaded):
        /// the machine's last save neither brings the deleted setup back nor reaches another setup.
        /// </summary>
        [Test]
        public void A_deleted_setup_is_not_brought_back_by_the_machine_that_still_runs()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            File.WriteAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 1));
            store.SaveSetupAs(Board, "Other", out _);
            Assert.That(store.LoadSetup(Board, "Default", out string? problem, nvramWhenNextMachineIsBuilt: true), Is.True, problem);
            Assert.That(store.Setups.Delete(Board, "Other", out problem), Is.True, problem);

            File.WriteAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 2));

            Assert.That(Directory.Exists(Path.Combine(Home(), "Setups", "pcat486-cs4031", "Other")), Is.False);
            Assert.That(File.ReadAllBytes(SetupCmos("Default")), Is.EqualTo(Bytes(128, 1)));
            Assert.That(store.Setups.List(Board).Count, Is.EqualTo(1));
        }

        /// <summary>
        /// Until 2026-12-28 the running machine's BIOS settings were kept in the folder
        /// <c>.in-use</c> and reached the setup only by "Save over". What an older program left
        /// there after the setup was put in use goes into the setup, once; the folder is kept
        /// under another name.
        /// </summary>
        [Test]
        public void Bios_settings_an_older_program_left_in_the_in_use_folder_go_into_the_setup()
        {
            DateTime pointerTime = LeaveOldInUseFolder(Bytes(128, 1), Bytes(128, 2));
            string old = Path.Combine(Home(), "Setups", "pcat486-cs4031", ".in-use");
            File.SetLastWriteTimeUtc(Path.Combine(old, "Nvram", CmosFile), pointerTime.AddMinutes(1));

            MachineConfigStore store = new MachineConfigStore(_root);

            Assert.That(File.ReadAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile)), Is.EqualTo(Bytes(128, 2)));
            Assert.That(File.ReadAllBytes(SetupCmos("Default")), Is.EqualTo(Bytes(128, 2)));
            Assert.That(Directory.Exists(old), Is.False);
            Assert.That(File.ReadAllBytes(Path.Combine(old + ".converted", "Nvram", CmosFile)), Is.EqualTo(Bytes(128, 2)), "kept, not deleted");
        }

        /// <summary>
        /// Files in the older <c>.in-use</c> folder from before the setup was put in use may belong
        /// to another setup: they stay out of the setup and are kept.
        /// </summary>
        [Test]
        public void Bios_settings_older_than_the_choice_of_setup_stay_out_of_the_setup()
        {
            DateTime pointerTime = LeaveOldInUseFolder(Bytes(128, 1), Bytes(128, 2));
            string old = Path.Combine(Home(), "Setups", "pcat486-cs4031", ".in-use");
            File.SetLastWriteTimeUtc(Path.Combine(old, "Nvram", CmosFile), pointerTime.AddMinutes(-1));

            MachineConfigStore store = new MachineConfigStore(_root);

            Assert.That(File.ReadAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile)), Is.EqualTo(Bytes(128, 1)));
            Assert.That(File.ReadAllBytes(Path.Combine(old + ".converted", "Nvram", CmosFile)), Is.EqualTo(Bytes(128, 2)), "kept, not deleted");
        }

        /// <summary>
        /// An older program started after the conversion makes <c>.in-use</c> again, as copies of
        /// the setup's files with the files' own times. What a newer program has saved into the
        /// setup since is newer and stays; the copies are kept.
        /// </summary>
        [Test]
        public void Untouched_copies_of_an_older_program_do_not_replace_newer_bios_settings()
        {
            DateTime pointerTime = LeaveOldInUseFolder(Bytes(128, 1), Bytes(128, 1));
            string old = Path.Combine(Home(), "Setups", "pcat486-cs4031", ".in-use");
            File.SetLastWriteTimeUtc(Path.Combine(old, "Nvram", CmosFile), pointerTime.AddMinutes(1));
            File.WriteAllBytes(SetupCmos("Default"), Bytes(128, 3));
            File.SetLastWriteTimeUtc(SetupCmos("Default"), pointerTime.AddMinutes(2));

            MachineConfigStore store = new MachineConfigStore(_root);

            Assert.That(File.ReadAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile)), Is.EqualTo(Bytes(128, 3)));
            Assert.That(File.ReadAllBytes(Path.Combine(old + ".converted", "Nvram", CmosFile)), Is.EqualTo(Bytes(128, 1)), "kept, not deleted");
        }

        /// <summary>
        /// Each time an older program was used again its folder is converted again. The folders of
        /// earlier times are kept, and so is the setup's file that the older program's replaced.
        /// </summary>
        [Test]
        public void Converting_again_keeps_every_earlier_file()
        {
            string setups = Path.Combine(Home(), "Setups", "pcat486-cs4031");
            DateTime pointerTime = LeaveOldInUseFolder(Bytes(128, 1), Bytes(128, 2));
            File.SetLastWriteTimeUtc(Path.Combine(setups, ".in-use", "Nvram", CmosFile), pointerTime.AddMinutes(1));
            new MachineConfigStore(_root).Setups.InUseNvramFolder(Board);
            LeaveOldInUseFolder(Bytes(128, 3), Bytes(128, 4));
            File.SetLastWriteTimeUtc(Path.Combine(setups, ".in-use", "Nvram", CmosFile), pointerTime.AddMinutes(2));

            string folder = new MachineConfigStore(_root).Setups.InUseNvramFolder(Board);

            Assert.That(File.ReadAllBytes(Path.Combine(folder, CmosFile)), Is.EqualTo(Bytes(128, 4)), "the older program's change is the last one");
            Assert.That(File.ReadAllBytes(Path.Combine(setups, ".in-use.converted", "Nvram", CmosFile)), Is.EqualTo(Bytes(128, 2)), "the first folder");
            Assert.That(File.ReadAllBytes(Path.Combine(setups, ".in-use.converted-2", "Nvram", CmosFile)), Is.EqualTo(Bytes(128, 4)), "the second folder");
            Assert.That(File.ReadAllBytes(Path.Combine(setups, ".in-use.converted-2", "Replaced", CmosFile)), Is.EqualTo(Bytes(128, 3)), "what the setup held before");
        }

        /// <summary>
        /// "Save over" in one program after another program put another setup in use: the settings
        /// and the ROM choice go into the setup the first program runs, and the other setup and the
        /// choice for the next start stay as the other program left them.
        /// </summary>
        [Test]
        public void Save_over_writes_into_the_setup_this_program_runs()
        {
            MachineConfigStore one = new MachineConfigStore(_root);
            one.SaveSetupAs(Board, "B", out _);
            string file = Path.Combine(Home(), "Setups", "pcat486-cs4031", "B", "setup.json");
            MachineConfig b = MachineConfigStore.LoadOrDefault<MachineConfig>(file);
            b.Roms = new Dictionary<string, string> { { "bios", "other.rom" } };
            MachineConfigStore.Save(file, b);
            Assert.That(one.LoadSetup(Board, "Default", out string? problem), Is.True, problem);
            File.WriteAllBytes(Path.Combine(one.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 1));

            MachineConfigStore two = new MachineConfigStore(_root);
            Assert.That(two.LoadSetup(Board, "B", out problem), Is.True, problem);
            File.WriteAllBytes(Path.Combine(two.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 2));
            string before = File.ReadAllText(file);

            Assert.That(one.CurrentSetupName(Board), Is.EqualTo("Default"), "the first program's setup");
            one.SetMachineOptions(Board, new Dictionary<string, string> { { "memory", "16M" } });
            Assert.That(one.HasUnsavedChanges(Board), Is.True);
            Assert.That(one.SaveSetup(Board, out problem), Is.True, problem);

            Assert.That(File.ReadAllText(file), Is.EqualTo(before), "the other program's setup is untouched");
            Assert.That(File.ReadAllBytes(SetupCmos("B")), Is.EqualTo(Bytes(128, 2)));
            MachineConfig saved = one.Setups.ReadSetup(Board, "Default")!;
            Assert.That(saved.Options!["memory"], Is.EqualTo("16M"));
            Assert.That(saved.Roms, Is.Null, "the ROM choice on disk is the other setup's");
            Assert.That(File.ReadAllBytes(SetupCmos("Default")), Is.EqualTo(Bytes(128, 1)));
            Assert.That(one.HasUnsavedChanges(Board), Is.False);
            Assert.That(new MachineConfigStore(_root).CurrentSetupName(Board), Is.EqualTo("B"), "the next start uses what was chosen last");
        }

        /// <summary>
        /// The setup this program runs was renamed or deleted by another program: "Save over" says
        /// so and does not write into another setup. The setup another program put in use is not
        /// deleted either.
        /// </summary>
        [Test]
        public void Save_over_a_setup_another_program_took_away_is_refused()
        {
            MachineConfigStore one = new MachineConfigStore(_root);
            one.SaveSetupAs(Board, "B", out _);
            one.SaveSetupAs(Board, "A", out _);
            MachineConfigStore two = new MachineConfigStore(_root);
            two.LoadSetup(Board, "B", out _);
            Assert.That(one.Setups.Delete(Board, "B", out string? problem), Is.False, "in use by the next start");
            Assert.That(two.Setups.Rename(Board, "A", "Work", out problem), Is.True, problem);
            string before = File.ReadAllText(Path.Combine(Home(), "Setups", "pcat486-cs4031", "B", "setup.json"));

            one.SetMachineOptions(Board, new Dictionary<string, string> { { "memory", "16M" } });
            Assert.That(one.SaveSetup(Board, out problem), Is.False);

            Assert.That(problem, Does.Contain("'A'"));
            Assert.That(File.ReadAllText(Path.Combine(Home(), "Setups", "pcat486-cs4031", "B", "setup.json")), Is.EqualTo(before));
            Assert.That(one.HasUnsavedChanges(Board), Is.True, "still to be saved");
            Assert.That(one.SaveSetupAs(Board, "A", out problem), Is.True, problem);
            Assert.That(new MachineConfigStore(_root).CurrentSetupName(Board), Is.EqualTo("A"), "a new setup is a choice");
        }

        /// <summary>
        /// Save as makes a new folder named after the setup (characters a folder cannot hold
        /// become dashes), copies the BIOS settings and network address, and makes it current.
        /// </summary>
        [Test]
        public void Save_as_makes_a_new_setup_with_the_same_bios_settings_and_address()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            string nvram = store.Setups.InUseNvramFolder(Board);
            byte[] mac = new byte[] { 0, 0, 0x1B, 9, 8, 7 };
            File.WriteAllBytes(Path.Combine(nvram, "ne2000-mac-pcat486-cs4031.bin"), mac);
            store.SetMachineOptions(Board, new Dictionary<string, string> { { "memory", "16M" } });

            Assert.That(store.SaveSetupAs(Board, "OS/2 Warp 3", out string? problem), Is.True, problem);

            string dir = Path.Combine(Home(), "Setups", "pcat486-cs4031", "OS-2 Warp 3");
            Assert.That(File.Exists(Path.Combine(dir, "setup.json")), Is.True);
            Assert.That(File.ReadAllBytes(Path.Combine(dir, "Nvram", "ne2000-mac-pcat486-cs4031.bin")), Is.EqualTo(mac), "same network address");
            Assert.That(store.CurrentSetupName(Board), Is.EqualTo("OS/2 Warp 3"));
            Assert.That(store.HasUnsavedChanges(Board), Is.False);
            List<MachineSetupInfo> list = store.Setups.List(Board);
            Assert.That(list.Count, Is.EqualTo(2));
            Assert.That(list[1].Name, Is.EqualTo("OS/2 Warp 3"), "the list shows the name as typed");
            Assert.That(list[1].IsCurrent, Is.True);
            Assert.That(new MachineConfigStore(_root).GetMachineOptions(Board)["memory"], Is.EqualTo("16M"));

            Assert.That(store.SaveSetupAs(Board, "os/2 warp 3", out problem), Is.False, "the same name again is refused");
            Assert.That(problem, Does.Contain("already there"));
            Assert.That(store.SaveSetupAs(Board, ".hidden", out problem), Is.False);
            Assert.That(store.SaveSetupAs(Board, "   ", out problem), Is.False);
        }

        /// <summary>
        /// Save over writes the running settings into an existing setup.
        /// </summary>
        [Test]
        public void Save_over_replaces_the_setup()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            store.SaveSetupAs(Board, "Slackware 3.3", out _);
            store.SetMachineOptions(Board, new Dictionary<string, string> { { "memory", "8M" } });

            Assert.That(store.SaveSetupOver(Board, "Default", out string? problem), Is.True, problem);

            MachineConfig? saved = store.Setups.ReadSetup(Board, "Default");
            Assert.That(saved!.Options!["memory"], Is.EqualTo("8M"));
            Assert.That(saved.Name, Is.EqualTo("Default"), "the name stays the setup's own");
            Assert.That(store.CurrentSetupName(Board), Is.EqualTo("Default"));
            Assert.That(store.Setups.ReadSetup(Board, "Slackware 3.3")!.Options, Is.Null, "the other setup is untouched");
        }

        /// <summary>
        /// Loading a setup makes it current, its settings are what the store gives, its BIOS
        /// settings are the running machine's, and its ROM is written for the model.
        /// </summary>
        [Test]
        public void Load_switches_settings_bios_settings_and_rom()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            string nvram = store.Setups.InUseNvramFolder(Board);
            File.WriteAllBytes(Path.Combine(nvram, "cmos-pcat486-cs4031.bin"), Bytes(128, 1));
            store.SaveSetup(Board, out _);
            store.SetMachineOptions(Board, new Dictionary<string, string> { { "memory", "4M" } });
            store.SaveSetupAs(Board, "OS/2", out _);
            File.WriteAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 2));
            // Give OS/2 its own BIOS ROM.
            string file = Path.Combine(Home(), "Setups", "pcat486-cs4031", "OS-2", "setup.json");
            MachineConfig os2 = MachineConfigStore.LoadOrDefault<MachineConfig>(file);
            os2.Roms = new Dictionary<string, string> { { "bios", "other.rom" } };
            MachineConfigStore.Save(file, os2);

            Assert.That(store.LoadSetup(Board, "Default", out string? problem), Is.True, problem);
            Assert.That(store.GetMachineOptions(Board).Count, Is.EqualTo(0));
            Assert.That(File.ReadAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile)), Is.EqualTo(Bytes(128, 1)));

            Assert.That(store.LoadSetup(Board, "os/2", out problem), Is.True, problem);
            Assert.That(store.CurrentSetupName(Board), Is.EqualTo("OS/2"));
            Assert.That(store.GetMachineOptions(Board)["memory"], Is.EqualTo("4M"));
            Assert.That(File.ReadAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile)), Is.EqualTo(Bytes(128, 2)));
            Dictionary<string, string> pins = RomManager.LoadOverrides("pcat486-cs4031", Home());
            Assert.That(pins["bios"], Is.EqualTo(Path.Combine(Home(), "ROMs", "other.rom")));

            Assert.That(store.LoadSetup(Board, "Nothing", out problem), Is.False);
        }

        /// <summary>
        /// A load while the old machine still runs leaves the loaded setup's BIOS settings for the
        /// next machine: what the old machine writes as it stops goes into the old machine's own
        /// setup, and the next machine gets the loaded setup's.
        /// </summary>
        [Test]
        public void Load_for_the_next_machine_is_not_overwritten_by_the_old_one()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            File.WriteAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 1));
            store.SaveSetupAs(Board, "Other", out _);
            File.WriteAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 2));

            Assert.That(store.LoadSetup(Board, "Default", out string? problem, nvramWhenNextMachineIsBuilt: true), Is.True, problem);
            Assert.That(store.HasUnsavedChanges(Board), Is.False, "waiting for the next machine is no change");
            // The old machine stops and writes its own.
            File.WriteAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile), Bytes(128, 3));

            Assert.That(store.Setups.TakePendingNvram(Board), Is.True);
            Assert.That(File.ReadAllBytes(Path.Combine(store.Setups.InUseNvramFolder(Board), CmosFile)), Is.EqualTo(Bytes(128, 1)), "the loaded setup's BIOS settings");
            Assert.That(File.ReadAllBytes(SetupCmos("Other")), Is.EqualTo(Bytes(128, 3)), "the old machine's own setup");
            Assert.That(store.Setups.TakePendingNvram(Board), Is.False, "only once");
        }

        /// <summary>
        /// A settings window that writes a setup's values back in another order is no unsaved
        /// change; a real change is, and so is an empty card list (a board with no cards) where
        /// none was saved (the board's own cards).
        /// </summary>
        [Test]
        public void Same_settings_in_another_form_are_no_unsaved_change()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            store.SetMachineOptions(Board, new Dictionary<string, string> { { "memory", "4M" }, { "video", "vga" } });
            store.SaveSetup(Board, out _);

            store.SetMachineOptions(Board, new Dictionary<string, string> { { "video", "vga" }, { "memory", "4M" } });
            Assert.That(store.HasUnsavedChanges(Board), Is.False);

            store.SetMachineIsaSlots(Board, new List<global::RetroCore.Buses.Isa.IsaSlotEntry>());
            Assert.That(store.HasUnsavedChanges(Board), Is.True, "no cards is not the board's own cards");
            store.ThrowAwayChanges(Board);

            store.SetMachineOptions(Board, new Dictionary<string, string> { { "memory", "8M" } });
            Assert.That(store.HasUnsavedChanges(Board), Is.True);
        }
        /// <summary>
        /// Rename moves the folder and the name, and keeps it current when it was.
        /// </summary>
        [Test]
        public void Rename_moves_the_setup()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            store.SaveSetupAs(Board, "Minix", out _);

            Assert.That(store.Setups.Rename(Board, "Minix", "MINIX 2.0.4", out string? problem), Is.True, problem);

            Assert.That(Directory.Exists(Path.Combine(Home(), "Setups", "pcat486-cs4031", "Minix")), Is.False);
            Assert.That(store.Setups.ReadSetup(Board, "MINIX 2.0.4")!.Name, Is.EqualTo("MINIX 2.0.4"));
            Assert.That(store.CurrentSetupName(Board), Is.EqualTo("MINIX 2.0.4"));
            Assert.That(store.Setups.Rename(Board, "MINIX 2.0.4", "Default", out problem), Is.False, "a name in use is refused");
        }

        /// <summary>
        /// Delete removes the setup folder only, never an image, and refuses the setup in use.
        /// </summary>
        [Test]
        public void Delete_removes_the_setup_but_never_an_image()
        {
            string disk = MakeImage("HardDisks", "xenix.img");
            MachineConfigStore store = new MachineConfigStore(_root);
            store.RecordMount(Board, "hdd", 0, disk, false);
            store.SaveSetupAs(Board, "Xenix", out _);

            Assert.That(store.Setups.Delete(Board, "Xenix", out string? problem), Is.False, "the setup in use is refused");
            Assert.That(problem, Does.Contain("in use"));

            store.LoadSetup(Board, "Default", out _);
            Assert.That(store.Setups.Delete(Board, "Xenix", out problem), Is.True, problem);
            Assert.That(Directory.Exists(Path.Combine(Home(), "Setups", "pcat486-cs4031", "Xenix")), Is.False);
            Assert.That(File.Exists(disk), Is.True, "the image is never touched");
        }

        /// <summary>
        /// A setup naming an image that is not there is listed with it, and is not changed.
        /// </summary>
        [Test]
        public void Missing_image_is_listed_and_the_setup_kept()
        {
            string disk = MakeImage("HardDisks", "gone.img");
            MachineConfigStore store = new MachineConfigStore(_root);
            store.RecordMount(Board, "hdd", 0, disk, false);
            store.SaveSetup(Board, out _);
            File.Delete(disk);
            string file = Path.Combine(Home(), "Setups", "pcat486-cs4031", "Default", "setup.json");
            string before = File.ReadAllText(file);

            List<MachineSetupInfo> list = new MachineSetupStore(_root).List(Board);

            Assert.That(list[0].MissingImages.Count, Is.EqualTo(1));
            Assert.That(list[0].MissingImages[0], Is.EqualTo(disk));
            Assert.That(new MachineConfigStore(_root).GetMachine(Board).Storage!.Disks![0].Path, Is.EqualTo(disk), "the name stays");
            Assert.That(File.ReadAllText(file), Is.EqualTo(before));
        }

        /// <summary>
        /// A setup may name an image by a full path outside the Media folder; it reads back as written.
        /// </summary>
        [Test]
        public void Full_path_outside_media_reads_back()
        {
            string outside = Path.Combine(_root, "elsewhere", "x.img");
            Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
            File.WriteAllBytes(outside, new byte[4]);
            MachineConfigStore store = new MachineConfigStore(_root);
            store.RecordMount(Board, "fd", 0, outside, true);
            store.SaveSetup(Board, out _);

            Assert.That(new MachineConfigStore(_root).GetMachine(Board).Storage!.Disks![0].Path, Is.EqualTo(outside));
        }

        /// <summary>
        /// A setup of another board in the folder is refused.
        /// </summary>
        [Test]
        public void Setup_of_another_board_is_refused()
        {
            MachineSetupStore setups = new MachineSetupStore(_root);
            setups.EnsureSetups(Board);
            string dir = Path.Combine(Home(), "Setups", "pcat486-cs4031", "Wrong");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "setup.json"), "{ \"Name\": \"Wrong\", \"Model\": \"pcat286\" }");

            Assert.That(setups.ReadSetup(Board, "Wrong"), Is.Null);
            Assert.That(setups.Load(Board, "Wrong", out string? problem), Is.False);
            Assert.That(problem, Does.Contain("another machine"));
        }

        /// <summary>
        /// Setups kept elsewhere are copied in when missing, never over the user's own.
        /// </summary>
        [Test]
        public void Kept_setups_are_copied_when_missing_and_never_overwrite()
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            store.SetMachineOptions(Board, new Dictionary<string, string> { { "memory", "2M" } });
            store.SaveSetupAs(Board, "PC-DOS 3.30", out _);
            string source = Path.Combine(_root, "repo-setups");
            WriteSetup(source, "PC-DOS 3.30", "{ \"Name\": \"PC-DOS 3.30\", \"Options\": { \"memory\": \"1M\" } }");
            WriteSetup(source, "QNX", "{ \"Name\": \"QNX\" }");

            Assert.That(store.Setups.CopyMissingSetups(Board, source), Is.EqualTo(1));
            Assert.That(store.Setups.ReadSetup(Board, "QNX"), Is.Not.Null);
            Assert.That(store.Setups.ReadSetup(Board, "PC-DOS 3.30")!.Options!["memory"], Is.EqualTo("2M"), "the user's own is kept");
        }

        /// <summary>
        /// Folder names: the characters a folder name cannot hold become dashes.
        /// </summary>
        [Test]
        public void Folder_name_for_a_setup_name()
        {
            Assert.That(MachineSetupStore.FolderNameFor("OS/2 Warp 3", out _), Is.EqualTo("OS-2 Warp 3"));
            Assert.That(MachineSetupStore.FolderNameFor("a:b*c?\"d<e>f|g\\h", out _), Is.EqualTo("a-b-c--d-e-f-g-h"));
            Assert.That(MachineSetupStore.FolderNameFor("", out string? problem), Is.Null);
            Assert.That(problem, Is.Not.Null);
        }

        /// <summary>The model's BIOS settings file in a setup's own folder.</summary>
        private string SetupCmos(string setup)
        {
            return Path.Combine(Home(), "Setups", "pcat486-cs4031", setup, "Nvram", CmosFile);
        }

        /// <summary>
        /// Leaves the setup "Default" with one BIOS settings file and, as a program from before
        /// 2026-12-28 did, another in the running machine's folder <c>.in-use</c>.
        /// </summary>
        /// <param name="inSetup">The file in the setup.</param>
        /// <param name="inUse">The file in <c>.in-use</c>.</param>
        /// <returns>When the setup was put in use.</returns>
        private DateTime LeaveOldInUseFolder(byte[] inSetup, byte[] inUse)
        {
            new MachineSetupStore(_root).EnsureSetups(Board);
            Directory.CreateDirectory(Path.GetDirectoryName(SetupCmos("Default"))!);
            File.WriteAllBytes(SetupCmos("Default"), inSetup);
            string old = Path.Combine(Home(), "Setups", "pcat486-cs4031", ".in-use", "Nvram");
            Directory.CreateDirectory(old);
            File.WriteAllBytes(Path.Combine(old, CmosFile), inUse);
            return File.GetLastWriteTimeUtc(Path.Combine(Home(), "setups-pcat486-cs4031.json"));
        }

        /// <summary>The machine home of the test model.</summary>
        private string Home()
        {
            return Path.Combine(_root, "Machines", "PCAT");
        }

        /// <summary>Makes an image file in the Media folder.</summary>
        private string MakeImage(string sub, string name)
        {
            string dir = Path.Combine(Home(), "Media", sub);
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, name);
            File.WriteAllBytes(path, new byte[512]);
            return path;
        }

        /// <summary>Writes an older settings file with a floppy and a hard disk.</summary>
        private void WriteOldConfig(string floppy, string disk)
        {
            MachineConfig old = new MachineConfig
            {
                Storage = new StorageConfig
                {
                    Disks = new[]
                    {
                        new MountedImage { SlotId = "fd", Unit = 0, Path = floppy },
                        new MountedImage { SlotId = "hdd", Unit = 0, Path = disk },
                    },
                },
            };
            Directory.CreateDirectory(Home());
            MachineConfigStore.Save(Path.Combine(Home(), "config-pcat486-cs4031.json"), old);
        }

        /// <summary>Writes one setup folder in a folder of setups.</summary>
        private static void WriteSetup(string source, string folder, string json)
        {
            string dir = Path.Combine(source, folder);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "setup.json"), json);
        }

        /// <summary>A byte array of one value.</summary>
        private static byte[] Bytes(int length, byte value)
        {
            byte[] b = new byte[length];
            Array.Fill(b, value);
            return b;
        }
    }
}
