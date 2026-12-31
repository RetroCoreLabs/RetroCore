//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Persistence;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Network;
using RetroIO.Network.Ethernet;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The shared start path every host uses (<see cref="MachineStartSettings"/> through the
    /// machine commands, as <c>retrocore-cli</c> and the desktop app run them): a setup started by
    /// name gets its options and disks before the CPU runs, each setup keeps its own BIOS
    /// settings, the <c>machine.setup.*</c> commands, the test helper that copies a setup, and a
    /// stopped machine letting go of its disk image files. Every test works in its own temporary
    /// settings root, never the user's folder.
    /// </summary>
    [TestFixture]
    public sealed class MachineStartSettingsTests
    {
        /// <summary>The test board's id.</summary>
        private const string BoardId = "setuptest-disk";

        /// <summary>The test board's settings key.</summary>
        private static readonly MachineConfigKey Board = new MachineConfigKey(DiskTestMachine.Folder, BoardId);

        /// <summary>The temporary settings root of the test.</summary>
        private string _root = string.Empty;

        /// <summary>The program NVRAM folder rule before the test.</summary>
        private MachineBase.NvramDirectoryResolver? _oldResolver;

        /// <summary>The user-folder guard before the test.</summary>
        private bool _oldRefuse;

        /// <summary>The command stacks the test built; their machines are stopped at the end.</summary>
        private readonly List<Stack> _stacks = new List<Stack>();

        /// <summary>
        /// Makes an empty settings root, refuses the user's own folder, and sends every machine's
        /// BIOS settings into the temporary root.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RetroCoreStartTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _oldRefuse = MachineConfigStore.RefuseUserSettingsFolder;
            MachineConfigStore.RefuseUserSettingsFolder = true;
            _oldResolver = MachineBase.NvramDirectoryForProgram;
            string loose = Path.Combine(_root, "loose-nvram");
            MachineBase.NvramDirectoryForProgram = _ => loose;
            // These tests are about the saving: the test run otherwise has no battery (TestBatteryFiles).
            MachineBase.NoBatteryInThisProcess = false;
        }

        /// <summary>
        /// Puts the static settings back and removes the settings root.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            // machine.stop lets go of each machine and closes its disk image files, so the root
            // can be deleted.
            for (int i = 0; i < _stacks.Count; i++)
            {
                _stacks[i].Boot.Dispatcher.InvokeText("machine.stop", _stacks[i].Boot.Context);
            }
            _stacks.Clear();
            EthernetBackends.Clear();
            MachineBase.NoBatteryInThisProcess = true;
            MachineBase.NvramDirectoryForProgram = _oldResolver;
            MachineConfigStore.RefuseUserSettingsFolder = _oldRefuse;
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }

        /// <summary>
        /// <c>machine.stop</c> lets go of the machine, and its disk image file is closed: the file
        /// can be deleted at once. Before 2026-11-18 it stayed open until the program ended.
        /// </summary>
        [Test]
        public void Detach_closes_the_disk_image_file_so_it_can_be_deleted()
        {
            string image = MakeFile(Path.Combine(_root, "disk.img"));
            MachineSession session = new MachineSession();
            session.Attach(Entry());
            DiskTestMachine machine = (DiskTestMachine)session.Current!;
            Assert.That(machine.MountFile(DiskTestMachine.Slot, 0, image, false), Is.True, "precondition: mounted");

            session.Detach();

            Assert.DoesNotThrow(() => File.Delete(image), "the image file must be closed when the machine is let go");
            Assert.That(machine.Storage.IsMounted(DiskTestMachine.Slot, 0), Is.False, "the drive is empty");
        }

        /// <summary>
        /// Switching to another machine (also Power Off, which builds the same board again) closes
        /// the old machine's image files.
        /// </summary>
        [Test]
        public void Switch_closes_the_old_machines_disk_image_file()
        {
            string image = MakeFile(Path.Combine(_root, "disk.img"));
            MachineSession session = new MachineSession();
            session.Attach(Entry());
            DiskTestMachine first = (DiskTestMachine)session.Current!;
            Assert.That(first.MountFile(DiskTestMachine.Slot, 0, image, false), Is.True, "precondition: mounted");

            session.Switch(Entry());

            Assert.That(session.Current, Is.Not.SameAs(first));
            Assert.DoesNotThrow(() => File.Delete(image), "the old machine's image file must be closed");
        }

        /// <summary>
        /// <c>machine.start BOARD --setup=NAME</c>, run through the same command stack
        /// <c>retrocore-cli</c> builds: the named setup is put in use, its options reach the
        /// machine, and its disk is in the drive before the CPU is let run.
        /// </summary>
        [Test]
        public void Start_with_a_setup_gives_its_options_and_disk_before_the_cpu_runs()
        {
            string image = MakeImage("HardDisks", "work.img");
            MakeSetup("Work", "4", image, new byte[] { 7, 7, 7, 7 });
            InUse("Default");

            Stack s = Build();
            ICommandResult result = s.Boot.Dispatcher.InvokeText("machine.start " + BoardId + " --setup=Work", s.Boot.Context);

            Assert.That(result.Success, Is.True, string.Join(" | ", s.Sink.Errors));
            Assert.That(s.Sink.Errors, Is.Empty);
            DiskTestMachine machine = (DiskTestMachine)s.Boot.Session.Current!;
            Assert.That(s.Settings.Store!.CurrentSetupName(Board), Is.EqualTo("Work"));
            Assert.That(machine.Args, Does.Contain("--memory=4"), "the setup's option reached the machine");
            Assert.That(machine.Storage.IsMounted(DiskTestMachine.Slot, 0), Is.True, "the setup's disk is in");
            Assert.That(s.Run.IsAutoRunning, Is.True, "and the machine runs");
            Assert.That(s.Run.DiskInAtPowerOn, Is.True, "the disk was in the drive before the CPU was let run");
            Assert.That(machine.Cmos.Data, Is.EqualTo(new byte[] { 7, 7, 7, 7 }), "the setup's BIOS settings");
        }

        /// <summary>
        /// A setup name the board does not have is an error that names the board searched, and no
        /// machine is started.
        /// </summary>
        [Test]
        public void Start_with_an_unknown_setup_names_the_board_and_starts_nothing()
        {
            Stack s = Build();

            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId + " --setup=Nope", s.Boot.Context);

            Assert.That(s.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(s.Sink.Errors[0], Does.Contain(BoardId).And.Contain("'Nope'"));
            Assert.That(s.Boot.Session.IsAttached, Is.False);
        }

        /// <summary>
        /// Starting with no setup named uses the setup in use, with its disk, as the desktop app
        /// always did: a machine started by command is the same as one started from the window.
        /// </summary>
        [Test]
        public void Create_without_a_setup_uses_the_setup_in_use_and_stays_paused()
        {
            string image = MakeImage("HardDisks", "work.img");
            MakeSetup("Work", "2", image, new byte[] { 1, 2, 3, 4 });

            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.create " + BoardId, s.Boot.Context);

            Assert.That(s.Sink.Errors, Is.Empty);
            DiskTestMachine machine = (DiskTestMachine)s.Boot.Session.Current!;
            Assert.That(machine.Storage.IsMounted(DiskTestMachine.Slot, 0), Is.True);
            Assert.That(machine.Args, Does.Contain("--memory=2"));
            Assert.That(s.Run.IsAutoRunning, Is.False, "machine.create leaves it paused");
        }

        /// <summary>
        /// A setup disk another writer already has is not mounted, and the start says why in an error line
        /// (printed by a start with no window too), instead of booting with an empty drive and no word.
        /// </summary>
        [Test]
        public void A_disk_another_writer_has_is_not_mounted_and_the_reason_is_said()
        {
            string image = MakeImage("HardDisks", "busy.img");
            MakeSetup("Work", "1", image, new byte[4]);
            using FileStream other = RetroCore.Machines.Base.Storage.DiskImageFile.Open(image, readOnly: false);

            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);

            DiskTestMachine machine = (DiskTestMachine)s.Boot.Session.Current!;
            Assert.That(machine.Storage.IsMounted(DiskTestMachine.Slot, 0), Is.False);
            string errors = string.Join(" | ", s.Sink.Errors);
            Assert.That(errors, Does.Contain("busy.img was not mounted"));
            Assert.That(errors, Does.Contain("already open for writing"));
        }

        /// <summary>
        /// A setup that names an image that is not on disk starts with that drive empty, says so
        /// naming the file, and keeps the image in the setup.
        /// </summary>
        [Test]
        public void A_missing_image_leaves_the_drive_empty_and_is_named()
        {
            string image = MakeImage("HardDisks", "gone.img");
            MakeSetup("Work", "1", image, new byte[4]);
            File.Delete(image);

            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);

            DiskTestMachine machine = (DiskTestMachine)s.Boot.Session.Current!;
            Assert.That(machine.Storage.IsMounted(DiskTestMachine.Slot, 0), Is.False);
            // Written as an error since 2026-12-10, so a start with no window prints it too.
            Assert.That(string.Join(" | ", s.Sink.Errors), Does.Contain("gone.img was not found in"));
            Assert.That(s.Settings.Store!.GetMachine(Board).Storage!.Disks!.Length, Is.EqualTo(1), "the setup still names it");
        }

        /// <summary>
        /// A setup whose saved machine state names a device that needs a file which is not
        /// installed (the genuine-ROM 1571 disk drive without its ROM): the start says so, naming
        /// the setup and passing the machine's own text on, and still puts the setup's disk in.
        /// </summary>
        [Test]
        public void A_saved_device_whose_file_is_not_installed_is_said_and_the_disk_still_goes_in()
        {
            string image = MakeImage("HardDisks", "work.img");
            MachineConfigStore store = new MachineConfigStore(_root);
            MachineConfig config = store.GetMachine(Board);
            config.Storage = new StorageConfig
            {
                Disks = new[] { new MountedImage { SlotId = DiskTestMachine.Slot, Unit = 0, Path = image } },
            };
            config.State = new Dictionary<string, string>
            {
                [DiskTestMachine.MissingFileStateKey] = "The test drive needs its ROM and none is installed.",
            };
            store.MarkChanged(Board);
            Assert.That(store.SaveSetupAs(Board, "Work", out string? problem), Is.True, problem);

            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);

            DiskTestMachine machine = (DiskTestMachine)s.Boot.Session.Current!;
            string said = string.Join(" | ", s.Sink.Errors) + " | " + string.Join(" | ", s.Sink.Lines);
            Assert.That(said, Does.Contain("Setup 'Work': The test drive needs its ROM and none is installed."));
            Assert.That(machine.Storage.IsMounted(DiskTestMachine.Slot, 0), Is.True, "the setup's disk is still put in");
        }

        // A disk mounted by command belongs to the setup in use like one mounted in the Media window: it is
        // a change to save, it is in the drive at the next start, and an eject takes it out again.
        [Test]
        public void A_disk_mounted_by_command_is_saved_with_the_setup()
        {
            string image = MakeImage("HardDisks", "work.img");
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);
            Assert.That(s.Settings.Store!.HasUnsavedChanges(Board), Is.False, "precondition: nothing to save");

            s.Boot.Dispatcher.InvokeText("machine.mount " + DiskTestMachine.Slot + " \"" + image + "\"", s.Boot.Context);

            Assert.That(s.Settings.Store.HasUnsavedChanges(Board), Is.True, "the disk is a change");
            Assert.That(s.Settings.Store.SaveSetup(Board, out string? problem), Is.True, problem);
            // Only one program may have a disk file open for writing.
            ((DiskTestMachine)s.Boot.Session.Current!).Storage.Unmount(DiskTestMachine.Slot, 0);
            Assert.That(DiskInAfterANewStart(), Is.True, "in the drive at the next start");

            s.Boot.Dispatcher.InvokeText("machine.mount " + DiskTestMachine.Slot + " \"" + image + "\"", s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("machine.unmount " + DiskTestMachine.Slot, s.Boot.Context);
            Assert.That(s.Settings.Store.SaveSetup(Board, out problem), Is.True, problem);
            Assert.That(DiskInAfterANewStart(), Is.False, "taken out");
        }

        // Starts the machine in a second program on the same settings, says whether its disk is in, and ejects it.
        private bool DiskInAfterANewStart()
        {
            Stack next = Build();
            next.Boot.Dispatcher.InvokeText("machine.start " + BoardId, next.Boot.Context);
            DiskTestMachine machine = (DiskTestMachine)next.Boot.Session.Current!;
            bool isIn = machine.Storage.IsMounted(DiskTestMachine.Slot, 0);
            machine.Storage.Unmount(DiskTestMachine.Slot, 0);
            return isIn;
        }

        /// <summary>
        /// Each setup keeps its own BIOS settings: loading another setup with <c>--restart</c>
        /// builds the machine again with that setup's, and the first setup's file is not touched.
        /// </summary>
        [Test]
        public void Each_setup_keeps_its_own_bios_settings()
        {
            MakeSetup("A", "1", null, new byte[] { 1, 1, 1, 1 });
            MakeSetup("B", "2", null, new byte[] { 2, 2, 2, 2 });
            InUse("A");

            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);
            DiskTestMachine first = (DiskTestMachine)s.Boot.Session.Current!;
            Assert.That(first.Cmos.Data, Is.EqualTo(new byte[] { 1, 1, 1, 1 }));
            // The running machine changes its BIOS settings: they are A's, saved without a
            // question, and no reason to refuse the load (Ronny, 2026-12-28).
            first.Cmos.Write(new byte[] { 9, 9, 9, 9 });

            s.Boot.Dispatcher.InvokeText("machine.setup.load B --restart", s.Boot.Context);

            Assert.That(s.Sink.Errors, Is.Empty);
            DiskTestMachine second = (DiskTestMachine)s.Boot.Session.Current!;
            Assert.That(second, Is.Not.SameAs(first), "built again");
            Assert.That(second.Cmos.Data, Is.EqualTo(new byte[] { 2, 2, 2, 2 }), "B's BIOS settings");
            Assert.That(s.Run.IsAutoRunning, Is.True, "running again, as it was");
            Assert.That(File.ReadAllBytes(SetupNvram("A")), Is.EqualTo(new byte[] { 9, 9, 9, 9 }), "the change is in A");
            Assert.That(File.ReadAllBytes(SetupNvram("B")), Is.EqualTo(new byte[] { 2, 2, 2, 2 }), "and not in B");

            // The programs have the old machine save once more after the new one is built.
            first.Cmos.Write(new byte[] { 6, 6, 6, 6 });
            first.SaveNonVolatileMemory();
            Assert.That(File.ReadAllBytes(SetupNvram("A")), Is.EqualTo(new byte[] { 6, 6, 6, 6 }), "a late save of the old machine is A's");
            Assert.That(File.ReadAllBytes(SetupNvram("B")), Is.EqualTo(new byte[] { 2, 2, 2, 2 }), "and not B's");
        }

        /// <summary>
        /// A BIOS setting changed just before Power Off, not written by the autosave yet, is what
        /// the machine built again starts with.
        /// </summary>
        [Test]
        public void A_change_just_before_power_off_is_in_the_next_machine()
        {
            MakeSetup("A", "1", null, new byte[] { 1, 1, 1, 1 });
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId + " --setup=A", s.Boot.Context);
            ((DiskTestMachine)s.Boot.Session.Current!).Cmos.Write(new byte[] { 4, 4, 4, 4 });

            s.Boot.Dispatcher.InvokeText("machine.poweroff", s.Boot.Context);

            Assert.That(((DiskTestMachine)s.Boot.Session.Current!).Cmos.Data, Is.EqualTo(new byte[] { 4, 4, 4, 4 }));
        }

        /// <summary>
        /// Two programs with the same board in use, each with its own setup: each program's machine
        /// saves its BIOS settings into the setup it was started with. Before 2026-12-28 both
        /// wrote the one folder <c>.in-use</c>.
        /// </summary>
        [Test]
        public void Two_programs_with_different_setups_do_not_mix_their_bios_settings()
        {
            MakeSetup("A", "1", null, new byte[] { 1, 1, 1, 1 });
            MakeSetup("B", "2", null, new byte[] { 2, 2, 2, 2 });
            Stack one = Build();
            one.Boot.Dispatcher.InvokeText("machine.start " + BoardId + " --setup=A", one.Boot.Context);
            DiskTestMachine first = (DiskTestMachine)one.Boot.Session.Current!;
            MachineBase.NvramDirectoryResolver oneFolders = MachineBase.NvramDirectoryForProgram!;

            Stack two = Build();
            two.Boot.Dispatcher.InvokeText("machine.start " + BoardId + " --setup=B", two.Boot.Context);
            DiskTestMachine second = (DiskTestMachine)two.Boot.Session.Current!;
            second.Cmos.Write(new byte[] { 8, 8, 8, 8 });
            second.SaveNonVolatileMemory();
            // The rule is one per program; this test runs both programs in one process.
            MachineBase.NvramDirectoryForProgram = oneFolders;
            first.Cmos.Write(new byte[] { 7, 7, 7, 7 });
            first.SaveNonVolatileMemory();

            Assert.That(File.ReadAllBytes(SetupNvram("A")), Is.EqualTo(new byte[] { 7, 7, 7, 7 }));
            Assert.That(File.ReadAllBytes(SetupNvram("B")), Is.EqualTo(new byte[] { 8, 8, 8, 8 }));
        }

        /// <summary>
        /// Two programs with the same setup: they share its files, so the last change written is
        /// what the next start reads. A program that changed nothing writes nothing when its
        /// machine is let go, so it cannot take the other program's change back.
        /// </summary>
        [Test]
        public void Two_programs_with_the_same_setup_keep_the_last_change()
        {
            MakeSetup("A", "1", null, new byte[] { 1, 1, 1, 1 });
            Stack one = Build();
            one.Boot.Dispatcher.InvokeText("machine.start " + BoardId + " --setup=A", one.Boot.Context);
            Stack two = Build();
            two.Boot.Dispatcher.InvokeText("machine.start " + BoardId + " --setup=A", two.Boot.Context);
            DiskTestMachine second = (DiskTestMachine)two.Boot.Session.Current!;
            second.Cmos.Write(new byte[] { 8, 8, 8, 8 });
            two.Settings.SaveBatteryMemory();

            one.Settings.SaveBatteryMemory();
            Assert.That(File.ReadAllBytes(SetupNvram("A")), Is.EqualTo(new byte[] { 8, 8, 8, 8 }), "the first program changed nothing");

            ((DiskTestMachine)one.Boot.Session.Current!).Cmos.Write(new byte[] { 7, 7, 7, 7 });
            one.Settings.SaveBatteryMemory();
            Assert.That(File.ReadAllBytes(SetupNvram("A")), Is.EqualTo(new byte[] { 7, 7, 7, 7 }), "the last change");
        }

        /// <summary>
        /// <c>machine.setup.load</c> without <c>--restart</c> only puts the setup in use, as the
        /// Setups tab does; the machine keeps running as it is until it is built again.
        /// </summary>
        [Test]
        public void Load_without_restart_only_puts_the_setup_in_use()
        {
            MakeSetup("A", "1", null, new byte[4]);
            MakeSetup("B", "2", null, new byte[4]);
            InUse("A");
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);
            object running = s.Boot.Session.Current!;

            s.Boot.Dispatcher.InvokeText("machine.setup.load B", s.Boot.Context);

            Assert.That(s.Sink.Errors, Is.Empty);
            Assert.That(s.Settings.Store!.CurrentSetupName(Board), Is.EqualTo("B"));
            Assert.That(s.Boot.Session.Current, Is.SameAs(running), "not built again");
            Assert.That(string.Join(" | ", s.Sink.Lines), Does.Contain("machine.poweroff, then machine.poweron"));
        }

        /// <summary>
        /// A disk mounted at the console is saved with the setup and is in the drive at the next start,
        /// as a disk mounted in the window is; with <c>--keep false</c> it is in for this run only.
        /// </summary>
        /// <param name="option">What the user typed after the file.</param>
        /// <param name="keep">Whether the disk is kept.</param>
        [TestCase("", true)]
        [TestCase(" --keep true", true)]
        [TestCase(" --keep false", false)]
        public void Mount_is_saved_with_the_setup_unless_keep_is_false(string option, bool keep)
        {
            string image = MakeImage("HardDisks", "new.img");
            MakeSetup("A", "1", null, new byte[4]);
            InUse("A");
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("machine.mount hd \"" + image + "\"" + option, s.Boot.Context);
            Assert.That(((DiskTestMachine)s.Boot.Session.Current!).Storage.IsMounted(DiskTestMachine.Slot, 0), Is.True, "the command put it in");
            s.Boot.Dispatcher.InvokeText("machine.setup.save", s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("machine.stop", s.Boot.Context);
            Assert.That(s.Sink.Errors, Is.Empty);

            Stack next = Build();
            next.Boot.Dispatcher.InvokeText("machine.start " + BoardId, next.Boot.Context);
            Assert.That(next.Run.DiskInAtPowerOn, Is.EqualTo(keep));
            if (!keep) return;

            next.Boot.Dispatcher.InvokeText("machine.unmount hd" + option, next.Boot.Context);
            next.Boot.Dispatcher.InvokeText("machine.setup.save", next.Boot.Context);
            next.Boot.Dispatcher.InvokeText("machine.stop", next.Boot.Context);
            Stack last = Build();
            last.Boot.Dispatcher.InvokeText("machine.start " + BoardId, last.Boot.Context);
            Assert.That(last.Run.DiskInAtPowerOn, Is.False, "taken out for good");
        }

        /// <summary>
        /// The list, save as, rename and delete commands work on the selected board's setups.
        /// </summary>
        [Test]
        public void List_saveas_rename_and_delete_work_on_the_selected_board()
        {
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.create " + BoardId, s.Boot.Context);

            s.Boot.Dispatcher.InvokeText("machine.setup.saveas Copy", s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("machine.setup.rename A Old", s.Boot.Context);
            s.Sink.Lines.Clear();
            s.Boot.Dispatcher.InvokeText("machine.setup.list", s.Boot.Context);
            string list = string.Join(" | ", s.Sink.Lines);
            s.Boot.Dispatcher.InvokeText("machine.setup.delete Old", s.Boot.Context);

            Assert.That(s.Sink.Errors, Is.Empty);
            Assert.That(list, Does.Contain("* Copy").And.Contain("  Old"));
            Assert.That(s.Settings.Store!.Setups.ReadSetup(Board, "Old"), Is.Null, "deleted");
        }

        /// <summary>
        /// The network the machine runs with is part of what <c>machine.setup.save</c> saves, however it
        /// was set: with a <c>net.*</c> command or with <c>machine.start --args</c>. The next start has it.
        /// </summary>
        /// <param name="start">What is added to <c>machine.start</c>.</param>
        /// <param name="commands">The commands typed then, separated by <c>|</c>.</param>
        /// <param name="saved">The options in the setup's file afterwards.</param>
        [TestCase("", "net.link tap:Rc1", "net=tap:Rc1")]
        [TestCase("", "net.link TCP:gateway:3094", "net=tcp:gateway:3094")]
        [TestCase("", "net.pcap eth7", "net=pcap net-device=eth7")]
        [TestCase("", "net.nat|net.forward add tcp:127.0.0.1:2423:10.0.2.15:23", "net=nat net-forward=tcp:127.0.0.1:2423:10.0.2.15:23")]
        [TestCase(" --args \"--net=tap:Rc1\"", "", "net=tap:Rc1")]
        [TestCase("", "net.nat|net.forward add tcp:2323:23|net.link tap:Rc1", "net=tap:Rc1")]
        [TestCase("", "net.nat|net.off", "")]
        public void Save_keeps_the_network_the_machine_runs_with(string start, string commands, string saved)
        {
            EthernetBackends.Register(spec => new CableStandIn());
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId + start, s.Boot.Context);
            foreach (string command in commands.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                s.Boot.Dispatcher.InvokeText(command, s.Boot.Context);
            }

            s.Boot.Dispatcher.InvokeText("machine.setup.save", s.Boot.Context);

            Assert.That(s.Sink.Errors, Is.Empty);
            Dictionary<string, string> options = new MachineConfigStore(_root).GetMachineOptions(Board);
            List<string> network = new List<string>();
            foreach (string name in new[] { "net", "net-device", "net-forward" })
            {
                if (options.TryGetValue(name, out string? value)) network.Add(name + "=" + value);
            }
            Assert.That(string.Join(" ", network), Is.EqualTo(saved));
            Assert.That(options["memory"], Is.EqualTo("1"), "the other options stay");
            if (saved.Length != 0) Assert.That(string.Join(" | ", s.Sink.Lines), Does.Contain(network[0].Replace("=", " = ")), "the answer names it");

            Stack next = Build();
            next.Boot.Dispatcher.InvokeText("machine.start " + BoardId, next.Boot.Context);
            Assert.That(((DiskTestMachine)next.Boot.Session.Current!).Ethernet.Backend != null, Is.EqualTo(saved.Length != 0), "the next start");
        }

        /// <summary>
        /// What <c>machine.print.setup</c> changed is part of what a save keeps, and the next start has it.
        /// A port nobody set up is not written into the setup.
        /// </summary>
        /// <param name="save">The command that saves.</param>
        [TestCase("machine.setup.save")]
        [TestCase("machine.setup.saveas New")]
        public void Save_keeps_the_printer_settings_the_machine_runs_with(string save)
        {
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);
            s.Boot.Dispatcher.InvokeText(save, s.Boot.Context);
            Assert.That(new MachineConfigStore(_root).GetMachinePrinters(Board), Is.Null, "nothing was changed");

            s.Boot.Dispatcher.InvokeText("machine.print.setup lpt pdf=on", s.Boot.Context);
            s.Boot.Dispatcher.InvokeText(save.Replace("New", "Newer"), s.Boot.Context);

            Assert.That(s.Sink.Errors, Is.Empty);
            Assert.That(string.Join(" | ", s.Sink.Lines), Does.Contain("  machine.print.setup lpt"), "the answer names it");
            Stack next = Build();
            next.Boot.Dispatcher.InvokeText("machine.start " + BoardId, next.Boot.Context);
            Assert.That(((DiskTestMachine)next.Boot.Session.Current!).PrinterPorts[0].Settings?.Pdf, Is.True, "the next start");
        }

        /// <summary>
        /// Options given at the start are not in the setup. A save puts them there, says so, and names
        /// what no setup can hold.
        /// </summary>
        [Test]
        public void Save_keeps_the_options_given_at_the_start_and_names_the_rest()
        {
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId + " --args \"--memory=8 --turbo --rom:boot=x.bin\"", s.Boot.Context);

            s.Boot.Dispatcher.InvokeText("machine.setup.save", s.Boot.Context);

            Assert.That(s.Sink.Errors, Is.Empty);
            Dictionary<string, string> saved = new MachineConfigStore(_root).GetMachineOptions(Board);
            Assert.That(saved["memory"], Is.EqualTo("8"));
            string said = string.Join("\n", s.Sink.Lines);
            Assert.That(said, Does.Contain("memory = 8"));
            Assert.That(said, Does.Contain("Not saved: --turbo ").And.Contain("Not saved: --rom:boot=x.bin "));
        }

        /// <summary>What an earlier machine was given is not saved for the one that runs now.</summary>
        [Test]
        public void Save_leaves_out_what_an_earlier_machine_was_given()
        {
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId + " --args \"--memory=8 --turbo\"", s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("machine.poweroff", s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("machine.poweron", s.Boot.Context);

            s.Boot.Dispatcher.InvokeText("machine.setup.save", s.Boot.Context);

            Assert.That(new MachineConfigStore(_root).GetMachineOptions(Board)["memory"], Is.EqualTo("1"));
            Assert.That(string.Join("\n", s.Sink.Lines), Does.Not.Contain("Not saved:"));
        }

        /// <summary>machine.option changes one option of the running settings; the save keeps it, and the machine built next has it.</summary>
        /// <param name="flag">The option of the command.</param>
        /// <param name="next">What is typed after it.</param>
        [TestCase(" --restart", "machine.setup.save")]
        [TestCase("", "machine.setup.save|machine.poweroff|machine.poweron")]
        public void Option_changes_the_setting_and_the_next_machine_has_it(string flag, string next)
        {
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);
            object first = s.Boot.Session.Current!;

            s.Boot.Dispatcher.InvokeText("machine.option MEMORY 4" + flag, s.Boot.Context);
            Assert.That(ReferenceEquals(first, s.Boot.Session.Current), Is.EqualTo(flag.Length == 0), "built again only with --restart");
            Assert.That(new MachineConfigStore(_root).GetMachineOptions(Board)["memory"], Is.EqualTo("1"), "not in the setup before the save");
            foreach (string command in next.Split('|')) s.Boot.Dispatcher.InvokeText(command, s.Boot.Context);

            Assert.That(s.Sink.Errors, Is.Empty);
            Assert.That(new MachineConfigStore(_root).GetMachineOptions(Board)["memory"], Is.EqualTo("4"));
            Assert.That(((DiskTestMachine)s.Boot.Session.Current!).Args, Does.Contain("--memory=4"));
        }

        /// <summary>A later change wins over the value given at the start, and the other given options stay.</summary>
        [Test]
        public void Option_wins_over_the_value_given_at_the_start()
        {
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId + " --args \"--memory=8 --screen=none\"", s.Boot.Context);

            s.Boot.Dispatcher.InvokeText("machine.option memory 4", s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("machine.setup.save", s.Boot.Context);

            Dictionary<string, string> saved = new MachineConfigStore(_root).GetMachineOptions(Board);
            Assert.That(saved["memory"], Is.EqualTo("4"));
            Assert.That(saved["screen"], Is.EqualTo("none"));
        }

        /// <summary>An option that needs no restart reaches the machine at once.</summary>
        [Test]
        public void Option_that_needs_no_restart_is_in_force_at_once()
        {
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);

            s.Boot.Dispatcher.InvokeText("machine.option speed 3", s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("machine.option memory 4", s.Boot.Context);

            Assert.That(((DiskTestMachine)s.Boot.Session.Current!).Args, Does.Contain("--speed=3").And.Not.Contain("--memory=4"));
        }

        /// <summary>A wrong name or value changes nothing and says what is right.</summary>
        /// <param name="command">The command.</param>
        /// <param name="error">Part of the error.</param>
        [TestCase("machine.option colour red", "no option 'colour'")]
        [TestCase("machine.option screen card2", "card|none")]
        [TestCase("machine.option speed 12", "out of range")]
        [TestCase("machine.option screen --restart", "VALUE")]
        public void Option_refuses_what_the_machine_does_not_have(string command, string error)
        {
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);
            object machine = s.Boot.Session.Current!;
            s.Boot.Dispatcher.InvokeText("machine.option", s.Boot.Context);
            string before = string.Join("\n", s.Sink.Lines);
            s.Sink.Lines.Clear();

            s.Boot.Dispatcher.InvokeText(command, s.Boot.Context);

            Assert.That(string.Join("\n", s.Sink.Errors), Does.Contain(error));
            Assert.That(s.Boot.Session.Current, Is.SameAs(machine));
            s.Boot.Dispatcher.InvokeText("machine.option", s.Boot.Context);
            Assert.That(before, Does.EndWith(string.Join("\n", s.Sink.Lines)).And.Contain("memory = 1").And.Contain("speed = 1"));
        }

        /// <summary>One option is shown with its default and everything it can be.</summary>
        [Test]
        public void Option_shows_what_it_can_be()
        {
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);
            s.Sink.Lines.Clear();

            s.Boot.Dispatcher.InvokeText("machine.option screen", s.Boot.Context);

            Assert.That(s.Sink.Lines, Is.EqualTo(new[] { "screen = card", "  A choice.", "  Default: card", "  card", "  none" }));
        }

        /// <summary>
        /// A machine that is let go lets go of its network card too, so the next one can open it.
        /// </summary>
        /// <param name="commands">What puts another machine in its place, separated by <c>|</c>.</param>
        [TestCase("machine.stop|machine.start " + BoardId)]
        [TestCase("machine.stop|machine.create " + BoardId)]
        [TestCase("machine.poweroff|machine.poweron")]
        [TestCase("machine.switch " + BoardId)]
        [TestCase("machine.reset")]
        [TestCase("net.link tap:Rc1")]
        [TestCase("machine.stop|machine.start " + BoardId + " --args \"--net=tap:Rc1\"")]
        public void The_next_machine_gets_the_network_card_of_the_one_before(string commands)
        {
            List<CableStandIn> open = new List<CableStandIn>();
            EthernetBackends.Register(spec => new CableStandIn(open));
            MakeSetup("A", "1", null, new byte[4]);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("net.link tap:Rc1", s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("machine.setup.save", s.Boot.Context);
            Assert.That(open.Count, Is.EqualTo(1), "precondition: the first machine has the card");

            foreach (string command in commands.Split('|'))
            {
                s.Boot.Dispatcher.InvokeText(command, s.Boot.Context);
                if (command == "machine.stop") Assert.That(open, Is.Empty, "a stopped machine holds no card");
            }

            DiskTestMachine now = (DiskTestMachine)s.Boot.Session.Current!;
            Assert.That(now.Ethernet.HostNetworkProblem, Is.Null);
            Assert.That(open.Count, Is.EqualTo(1));
            Assert.That(open[0], Is.SameAs(now.Ethernet.Backend), "the machine that is there now has the card");
            Assert.That(s.Sink.Errors, Is.Empty);
        }

        /// <summary>
        /// A setup asks for generated code and the computer cannot run it: the machine starts and one line says
        /// so.
        /// </summary>
        [Test]
        public void A_computer_that_cannot_run_generated_code_is_said_in_one_line()
        {
            MakeSetup("NoCode", "9", null, new byte[4]);
            InUse("NoCode");
            Stack s = Build();

            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);

            Assert.That(s.Boot.Session.Current, Is.TypeOf<DiskTestMachine>());
            Assert.That(s.Settings.LastNotes, Is.EqualTo(new[] { DiskTestMachine.NoGeneratedCode }));
        }

        /// <summary>
        /// A saved setup with a line for an option the machine no longer has: the machine starts, the log
        /// has one line, the disk and the network are there, and the setup's file is not touched.
        /// </summary>
        [Test]
        public void A_saved_option_that_is_gone_is_left_out_and_the_rest_works()
        {
            string disk = MakeImage("HardDisks", "old.img");
            MakeSetup("Old", "7", disk, new byte[4]);
            string file = Path.Combine(_root, "Machines", DiskTestMachine.Folder, "Setups", BoardId, "Old", "setup.json");
            string text = File.ReadAllText(file);
            string withOldLine = text.Replace("\"memory\": \"7\"", "\"memory\": \"7\", \"display\": \"cgsix\", \"net\": \"nat\"");
            Assert.That(withOldLine, Is.Not.EqualTo(text), "the old line is in the file");
            File.WriteAllText(file, withOldLine);
            byte[] before = File.ReadAllBytes(file);
            InUse("Old");

            List<string> logged = new List<string>();
            RetroCore.Common.Logger.LogMessage collect = message =>
            {
                if (message.LogMessage.Contains("display=cgsix", StringComparison.Ordinal)) logged.Add(message.LogMessage);
            };
            bool wasOn = RetroCore.Common.Logger.IsDestinationEnabled(RetroCore.Common.Logger.LogDestination.Event);
            RetroCore.Common.Logger.EnableDestination(RetroCore.Common.Logger.LogDestination.Event);
            RetroCore.Common.Logger.OnLogDebugMessage += collect;
            Stack s = Build();
            try
            {
                s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);
            }
            finally
            {
                RetroCore.Common.Logger.OnLogDebugMessage -= collect;
                if (!wasOn) RetroCore.Common.Logger.DisableDestination(RetroCore.Common.Logger.LogDestination.Event);
            }

            Assert.That(logged, Has.Count.EqualTo(1), "one line in the log");
            Assert.That(logged[0], Does.Contain("no such option"));
            DiskTestMachine machine = (DiskTestMachine)s.Boot.Session.Current!;
            string args = string.Join(" ", machine.Args);
            Assert.That(args, Does.Contain("--memory=7").And.Contain("--net=nat").And.Not.Contain("display"));
            Assert.That(machine.MountedPath, Is.EqualTo(disk), "the disk");
            Assert.That(s.Sink.Errors, Is.Empty);
            Assert.That(s.Settings.Store!.HasUnsavedChanges(Board), Is.False);
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(before), "the saved file");
        }

        /// <summary>
        /// A setup's own network is not touched by saving when nobody changed it, port forwards in their
        /// short form included; a network that is taken away is taken out of the setup, with its forwards.
        /// </summary>
        [Test]
        public void Save_leaves_the_saved_network_as_written_and_net_off_takes_it_out()
        {
            EthernetBackends.Register(spec => new CableStandIn());
            MakeSetup("A", "1", null, new byte[4]);
            MachineConfigStore store = new MachineConfigStore(_root);
            store.SetMachineOptions(Board, new Dictionary<string, string> { ["memory"] = "1", ["net"] = "nat", ["net-forward"] = "tcp:2323:23" });
            Assert.That(store.SaveSetup(Board, out string? problem), Is.True, problem);
            Stack s = Build();
            s.Boot.Dispatcher.InvokeText("machine.start " + BoardId, s.Boot.Context);

            s.Boot.Dispatcher.InvokeText("machine.setup.save", s.Boot.Context);
            Dictionary<string, string> same = new MachineConfigStore(_root).GetMachineOptions(Board);
            Assert.That(same["net"] + " " + same["net-forward"], Is.EqualTo("nat tcp:2323:23"));

            s.Boot.Dispatcher.InvokeText("net.off", s.Boot.Context);
            s.Boot.Dispatcher.InvokeText("machine.setup.save", s.Boot.Context);
            Dictionary<string, string> off = new MachineConfigStore(_root).GetMachineOptions(Board);
            Assert.That(off.TryGetValue("net", out string? net) ? net : "none", Is.EqualTo("none"));
            Assert.That(off.ContainsKey("net-forward"), Is.False, "forwards without the NAT would be refused at the next start");
            Assert.That(s.Sink.Errors, Is.Empty);
        }

        /// <summary>
        /// A host that keeps no saved settings has no <c>machine.setup.*</c> commands, and
        /// <c>--setup</c> says why it cannot be used.
        /// </summary>
        [Test]
        public void A_host_without_saved_settings_has_no_setup_commands()
        {
            RecordingSink sink = new RecordingSink();
            CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = sink, Prompter = new NoPrompter() });

            Assert.That(boot.Registry.FindCommand("machine.setup.list"), Is.Null);
            boot.Dispatcher.InvokeText("machine.start " + BoardId + " --setup=A", boot.Context);
            Assert.That(sink.Errors, Has.Count.EqualTo(1));
            Assert.That(sink.Errors[0], Does.Contain("no saved settings"));
        }

        /// <summary>
        /// The test helper starts a setup from COPIES: the disk in the drive and the BIOS settings
        /// come from the temporary root, so the source files are never changed.
        /// </summary>
        [Test]
        public void Test_helper_starts_a_setup_from_copies()
        {
            string source = Path.Combine(_root, "repo");
            string setups = Path.Combine(source, "setups");
            string media = Path.Combine(source, "Media");
            string sourceImage = MakeFile(Path.Combine(media, "HardDisks", "os.img"));
            WriteSourceSetup(setups, "OS Test", "HardDisks/os.img", new byte[] { 5, 6, 7, 8 });
            string temp = Path.Combine(_root, "copy");

            MachineStartSettings start = MachineSetupTestCopy.Make(Board, setups, "OS Test", media, temp);
            MachineBase.NvramDirectoryForProgram = start.NvramFolderFor;
            MachineSession session = new MachineSession();
            session.Attach(Entry());
            List<string> notes = new List<string>();
            start.ApplyToAttached(session.Current!, session.CurrentEntry, notes);
            DiskTestMachine machine = (DiskTestMachine)session.Current!;

            Assert.That(notes, Is.Empty);
            Assert.That(machine.MountedPath, Does.StartWith(temp), "the copy is in the drive, not the source");
            Assert.That(machine.Cmos.Data, Is.EqualTo(new byte[] { 5, 6, 7, 8 }));
            session.Detach();
            Assert.DoesNotThrow(() => File.Delete(sourceImage), "the source image was never opened");
        }

        /// <summary>
        /// The test helper fails, naming the setup or the file and its folder, when the setup or
        /// an image it names is missing.
        /// </summary>
        [Test]
        public void Test_helper_names_a_missing_setup_or_image()
        {
            string setups = Path.Combine(_root, "repo", "setups");
            string media = Path.Combine(_root, "repo", "Media");
            WriteSourceSetup(setups, "OS Test", "HardDisks/missing.img", new byte[4]);

            FileNotFoundException? noSetup = Assert.Throws<FileNotFoundException>(
                () => MachineSetupTestCopy.Make(Board, setups, "Other", media, Path.Combine(_root, "c1")));
            FileNotFoundException? noImage = Assert.Throws<FileNotFoundException>(
                () => MachineSetupTestCopy.Make(Board, setups, "OS Test", media, Path.Combine(_root, "c2")));

            Assert.That(noSetup!.Message, Does.Contain(BoardId).And.Contain("'Other'"));
            Assert.That(noImage!.Message, Does.Contain("missing.img").And.Contain(Path.Combine(media, "HardDisks")));
        }

        /// <summary>The test board's catalogue entry.</summary>
        private static MachineCatalogueEntry Entry()
        {
            return new MachineCatalogueEntry
            {
                Id = BoardId,
                DisplayName = "Setup test board",
                FolderName = DiskTestMachine.Folder,
                MachineTypeFullName = typeof(DiskTestMachine).FullName!,
                FilesPresent = true,
            };
        }

        /// <summary>Makes a small file.</summary>
        private static string MakeFile(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[512]);
            return path;
        }

        /// <summary>Makes an image in the temporary root's Media folder.</summary>
        private string MakeImage(string sub, string name)
        {
            return MakeFile(Path.Combine(_root, "Machines", DiskTestMachine.Folder, "Media", sub, name));
        }

        /// <summary>Saves a setup with an option, an optional disk and its BIOS settings.</summary>
        private void MakeSetup(string name, string memory, string? image, byte[] cmos)
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            MachineConfig config = store.GetMachine(Board);
            config.Options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["memory"] = memory };
            config.Storage = image == null ? null : new StorageConfig
            {
                Disks = new[] { new MountedImage { SlotId = DiskTestMachine.Slot, Unit = 0, Path = image } },
            };
            store.MarkChanged(Board);
            Assert.That(store.SaveSetupAs(Board, name, out string? problem), Is.True, problem);
            File.WriteAllBytes(SetupNvram(name), cmos);
        }

        /// <summary>The BIOS settings file of a setup.</summary>
        private string SetupNvram(string name)
        {
            string dir = Path.Combine(_root, "Machines", DiskTestMachine.Folder, "Setups", BoardId, name, "Nvram");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, CmosRegion.Id + ".bin");
        }

        /// <summary>Puts a setup in use, as a previous run of the program left it.</summary>
        private void InUse(string name)
        {
            MachineConfigStore store = new MachineConfigStore(_root);
            Assert.That(store.LoadSetup(Board, name, out string? problem), Is.True, problem);
        }

        /// <summary>Writes a setup folder as it is kept in the repository.</summary>
        private static void WriteSourceSetup(string setups, string name, string relativeImage, byte[] cmos)
        {
            string dir = Path.Combine(setups, name);
            Directory.CreateDirectory(Path.Combine(dir, "Nvram"));
            MachineConfig config = new MachineConfig
            {
                Name = name,
                Model = BoardId,
                Storage = new StorageConfig
                {
                    Disks = new[] { new MountedImage { SlotId = DiskTestMachine.Slot, Unit = 0, Path = relativeImage } },
                },
            };
            MachineConfigStore.Save(Path.Combine(dir, "setup.json"), config);
            File.WriteAllBytes(Path.Combine(dir, "Nvram", CmosRegion.Id + ".bin"), cmos);
        }

        /// <summary>Builds the command stack as <c>retrocore-cli</c> does, over a fresh store of the root.</summary>
        private Stack Build()
        {
            MachineStartSettings settings = new MachineStartSettings(
                new RetroCore.Abstractions.Printing.PrinterSettingsKeeper(),
                new RetroCore.Abstractions.Controllers.ControllerSettingsKeeper())
            {
                Store = new MachineConfigStore(_root),
            };
            MachineBase.NvramDirectoryForProgram = settings.NvramFolderFor;
            RecordingSink sink = new RecordingSink();
            MachineSession session = new MachineSession();
            RunGate run = new RunGate(session);
            CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = new NoPrompter(),
                Session = session,
                ExtraServices = new object[] { run, settings },
            });
            Stack stack = new Stack(boot, sink, run, settings);
            _stacks.Add(stack);
            return stack;
        }

        /// <summary>The command stack of one test.</summary>
        private sealed class Stack
        {
            public Stack(CliBootstrapResult boot, RecordingSink sink, RunGate run, MachineStartSettings settings)
            {
                Boot = boot;
                Sink = sink;
                Run = run;
                Settings = settings;
            }

            public CliBootstrapResult Boot { get; }

            public RecordingSink Sink { get; }

            public RunGate Run { get; }

            public MachineStartSettings Settings { get; }
        }

        /// <summary>A run gate that records whether the disk was in when the CPU was let run.</summary>
        private sealed class RunGate : IMachineRunControl
        {
            private readonly IMachineSession _session;

            public RunGate(IMachineSession session)
            {
                _session = session;
            }

            public bool IsAutoRunning { get; private set; }

            public bool DiskInAtPowerOn { get; private set; }

            public void SetAutoRun(bool enabled)
            {
                if (enabled && !IsAutoRunning && _session.Current is DiskTestMachine m)
                {
                    DiskInAtPowerOn = m.Storage.IsMounted(DiskTestMachine.Slot, 0);
                }
                IsAutoRunning = enabled;
            }
        }

        /// <summary>A network that is always there and holds port forwards, as the NAT does.</summary>
        private sealed class CableStandIn : IEthernetBackend, IEthernetPortForwarding
        {
            private readonly List<string> _rules = new List<string>();
            private readonly List<CableStandIn>? _open;

            /// <summary>Makes one.</summary>
            /// <param name="open">Those that hold the card, when only one can at a time; or null.</param>
            public CableStandIn(List<CableStandIn>? open = null)
            {
                _open = open;
            }

            public event EthernetFrameHandler? OnFrameReceived { add { } remove { } }

            public bool IsRunning { get; private set; }

            public void Start()
            {
                if (_open != null && _open.Count > 0) throw new InvalidOperationException("tap:Rc1: cannot attach - another program already has it open.");
                IsRunning = true;
                _open?.Add(this);
            }

            public void Stop()
            {
                IsRunning = false;
                _open?.Remove(this);
            }

            public void Send(byte[] frame, int offset, int length) { }
            public void Poll() { }

            public bool AddForward(string rule, out string message)
            {
                _rules.Add(RetroIO.Network.Nat.NatPortForward.TryParse(rule, out RetroIO.Network.Nat.NatPortForward? read, out message) ? read!.ToString() : rule);
                message = rule;
                return true;
            }

            public bool RemoveForward(string rule, out string message)
            {
                message = rule;
                return _rules.Remove(rule);
            }

            public string[] GetForwards() => _rules.ToArray();
            public string[] DescribeForwards() => _rules.ToArray();
        }

        /// <summary>Output that keeps every line.</summary>
        private sealed class RecordingSink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void WriteText(string text) { Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        /// <summary>A prompter that never asks.</summary>
        private sealed class NoPrompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }
    }

    /// <summary>Four bytes of battery-backed memory, as a PC's CMOS is.</summary>
    public sealed class CmosRegion : IBatteryBackedMemory
    {
        /// <summary>The region's file name, without .bin.</summary>
        public const string Id = "testcmos";

        /// <summary>Gets the contents.</summary>
        public byte[] Data { get; private set; } = new byte[4];

        /// <inheritdoc/>
        public string NvramId => Id;

        /// <inheritdoc/>
        public int NvramSize => 4;

        /// <inheritdoc/>
        public bool NvramDirty { get; private set; }

        /// <summary>Changes the contents, as a BIOS setup program does.</summary>
        /// <param name="data">The new contents.</param>
        public void Write(byte[] data)
        {
            Data = (byte[])data.Clone();
            NvramDirty = true;
        }

        /// <inheritdoc/>
        public byte[] GetNvramSnapshot() => (byte[])Data.Clone();

        /// <inheritdoc/>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            Data = data.ToArray();
        }

        /// <inheritdoc/>
        public void ClearNvramDirty()
        {
            NvramDirty = false;
        }
    }

    /// <summary>
    /// A board with one hard-disk drive (its image held open by the storage manager, as real
    /// drives are), one option and four bytes of BIOS settings.
    /// </summary>
    [Machine(Id = "setuptest-disk", FolderName = DiskTestMachine.Folder, DisplayName = "Setup test board", Family = "Test")]
    [MachineOption(Name = "memory", Default = "1", Description = "Test option.")]
    [MachineOption(Name = "screen", Default = "card", Values = "card|none", Description = "A choice.")]
    [MachineOption(Name = "speed", Default = "1", Kind = MachineOptionKind.Int, Min = 1, Max = 9, RequiresReset = false, Description = "Needs no restart.")]
    [MachineOption(Name = HostNetworkOptions.Net, Default = "none", Kind = MachineOptionKind.Text, Description = "Network.")]
    [MachineOption(Name = HostNetworkOptions.NetDevice, Default = "", Kind = MachineOptionKind.Text, Description = "Network card.")]
    [MachineOption(Name = HostNetworkOptions.NetForward, Default = "", Repeatable = true, Kind = MachineOptionKind.Text, Description = "Port forwards.")]
    public sealed class DiskTestMachine : MachineBase, IConfigurableMachine, RetroCore.Abstractions.Printing.IPrinterPortMachine
    {
        /// <summary>The machine folder.</summary>
        public const string Folder = "SetupTest";

        /// <summary>The hard-disk slot.</summary>
        public const string Slot = "hd";

        /// <summary>
        /// The saved-state key that makes the board fail to put its saved state back, the way a
        /// Commodore machine does for a saved disk drive whose ROM is not installed. Its value is
        /// the error text.
        /// </summary>
        public const string MissingFileStateKey = "test.missing-file";

        /// <summary>Builds the board and reads its BIOS settings.</summary>
        public DiskTestMachine() : this(new RetroCore.SystemBus.SystemBus())
        {
        }

        private DiskTestMachine(RetroCore.SystemBus.SystemBus bus) : base(bus, new IdleCpu(bus))
        {
            Storage.RegisterSlot(
                new StorageSlotDescriptor(Slot, MachineMediaType.HardDisks, 1, "test disk", new[] { ".img" }),
                mountHandler: (unit, stream, name, readOnly) => false,
                mountFileHandler: (unit, path, readOnly) =>
                {
                    MountedPath = path;
                    return unit == 0 && StorageManager.Mount(Slot, 0, path, readOnly);
                },
                unmountHandler: unit => unit == 0 && StorageManager.Unmount(Slot, 0),
                isMountedHandler: unit => unit == 0 && StorageManager.IsMounted(Slot, 0));
            RegisterNonVolatileMemory(Cmos);
            LoadNonVolatileMemory();
        }

        /// <summary>Gets the BIOS settings.</summary>
        public CmosRegion Cmos { get; } = new CmosRegion();

        /// <summary>Gets the printer port, a text printer nobody has set up.</summary>
        public IReadOnlyList<RetroCore.Abstractions.Printing.PortPrinter> PrinterPorts { get; } = new[]
        {
            new RetroCore.Abstractions.Printing.PortPrinter("lpt", "Test printer", RetroCore.Abstractions.Printing.PrinterConnection.Parallel,
                new RetroCore.Abstractions.Printing.TextPrinterCapture()),
        };

        /// <summary>Gets every option argument the machine was given.</summary>
        public List<string> Args { get; } = new List<string>();

        /// <summary>Gets the last image path put in the drive.</summary>
        public string? MountedPath { get; private set; }

        /// <inheritdoc/>
        public void ConfigureFromArgs(string[] args)
        {
            Args.AddRange(args);
            if (Array.IndexOf(args, "--memory=9") >= 0) ((IdleCpu)Cpu).GetNoCodeMemory(new string(NoGeneratedCode));
            if (HostNetworkOptions.TryReadAll(args, out string net, out string device)) Ethernet.ApplyHostNetworking(net, device);
            PortForwardOptions.Apply(Ethernet, args);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => 0;

        /// <inheritdoc/>
        protected override void ReadPersistentState(IMachineStateReader reader)
        {
            if (reader.TryRead(MissingFileStateKey, out string text))
            {
                throw new FileNotFoundException(text);
            }
        }

        /// <summary>A CPU that never runs.</summary>
        private sealed class IdleCpu : RetroCore.CPU.Base.CpuBase
        {
            public IdleCpu(RetroCore.Abstractions.ISystemBus bus) : base(bus) { }

            /// <summary>
            /// Acts like a CPU on a computer that gives no memory for generated code.
            /// </summary>
            /// <param name="problem">
            /// The line it gives.
            /// </param>
            public void GetNoCodeMemory(string problem) => SetGeneratedCodeProblem(problem);
        }

        /// <summary>
        /// The line the CPU gives when it is started with <c>--memory=9</c>, as one does for <c>--jit=true</c> on a computer
        /// that cannot run generated code.
        /// </summary>
        public const string NoGeneratedCode = "TEST: this computer cannot run generated code (test). The machine runs without it, only slower.";
    }
}
