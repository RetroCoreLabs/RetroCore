//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Iec;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    [TestFixture]
    public sealed class MachineCommandModuleTests
    {
        private static MachineCatalogueEntry Entry(string id, string displayName = "", string family = "")
            => new MachineCatalogueEntry
            {
                Id = id,
                DisplayName = string.IsNullOrEmpty(displayName) ? id : displayName,
                Family = family,
                AssemblyPath = @"C:\fake\" + id + ".dll",
                MachineTypeFullName = "Fake." + id,
                FilesPresent = true,
            };

        private static (CommandDispatcher, RecordingContext, FakeCatalogue, FakeSession) Setup()
        {
            FakeCatalogue cat = new FakeCatalogue();
            FakeSession session = new FakeSession();
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, cat));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx, cat, session);
        }

        [Test]
        public void List_On_Empty_Catalogue_Prints_Hint()
        {
            (CommandDispatcher d, RecordingContext ctx, _, _) = Setup();

            ICommandResult r = d.InvokeText("machine.list", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Tables, Is.Empty, "Empty catalogue emits a hint, not a table");
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("No machines in the catalogue"));
        }

        [Test]
        public void List_With_Entries_Emits_Table()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, _) = Setup();
            cat.Add(Entry("tiki100", "Tiki-100", "Z80"));
            cat.Add(Entry("appleiiplus", "Apple II+", "6502"));

            ICommandResult r = d.InvokeText("machine.list", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Tables[0].RowCount, Is.EqualTo(2));
        }

        // Attach a fake IIecTransportMachine and return it (+ dispatcher + context) so a test
        // can drive machine.iec.mode against it.
        private static (CommandDispatcher, RecordingContext, FakeIecTransportMachine) SetupWithTransportMachine(bool supportsFast)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, FakeSession s) = Setup();
            FakeIecTransportMachine machine = new FakeIecTransportMachine { SupportsFastKernalTrap = supportsFast };
            cat.Add(Entry("fake"));
            s.MachineToAttach = machine;
            d.InvokeText("machine.start fake", ctx);
            return (d, ctx, machine);
        }

        [Test]
        public void IecMode_NoArg_ReportsCurrentMode()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeIecTransportMachine _) = SetupWithTransportMachine(supportsFast: true);

            ICommandResult r = d.InvokeText("machine.iec.mode", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("fast"), "default mode is the fast KERNAL trap");
        }

        [Test]
        public void IecMode_SetBitlevel_SwitchesTheMachine()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeIecTransportMachine machine) = SetupWithTransportMachine(supportsFast: true);

            ICommandResult r = d.InvokeText("machine.iec.mode bitlevel", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(machine.IecTransportMode, Is.EqualTo(IecTransportMode.BitLevel), "the machine switched to the bit-level bus");
        }

        [Test]
        public void IecMode_SetFast_OnBitlevelOnlyMachine_IsRejected()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeIecTransportMachine machine) = SetupWithTransportMachine(supportsFast: false);
            machine.IecTransportMode = IecTransportMode.BitLevel;

            ICommandResult r = d.InvokeText("machine.iec.mode fast", ctx);

            Assert.That(ctx.Sink.Errors, Is.Not.Empty, "a machine with no KERNAL trap rejects 'fast'");
            Assert.That(machine.IecTransportMode, Is.EqualTo(IecTransportMode.BitLevel), "mode stays bit-level");
        }

        /// <summary>
        /// The help names every kind of device, the CMD HD's own range of numbers among them, and says
        /// that a detached number is empty (it used to promise a default drive that never came).
        /// </summary>
        [Test]
        public void IecHelp_NamesEveryKind_AndSaysADetachedNumberIsEmpty()
        {
            (CommandDispatcher d, RecordingContext ctx, _, _) = Setup();
            string[] kinds = { "1541", "1571", "1581", "lle1541", "lle1571", "lle1581", "dir", "cmdhd", "8-30", "printer-mps803" };

            d.InvokeText("machine.iec.attach ?", ctx);
            d.InvokeText("machine.iec.list ?", ctx);
            string text = string.Join('\n', ctx.Sink.Lines);
            for (int i = 0; i < kinds.Length; i++)
            {
                Assert.That(text, Does.Contain(kinds[i]));
            }
            Assert.That(text, Does.Not.Contain("C128-only"), "machine.iec.list's table says what a machine takes");

            ctx.Sink.Lines.Clear();
            d.InvokeText("machine.iec.detach ?", ctx);
            text = string.Join('\n', ctx.Sink.Lines);
            Assert.That(text, Does.Contain("the number is empty afterwards"));
            Assert.That(text, Does.Not.Contain("default"));
        }

        [Test]
        public void Info_Unknown_Id_Prints_Error()
        {
            (CommandDispatcher d, RecordingContext ctx, _, _) = Setup();

            ICommandResult r = d.InvokeText("machine.info doesnotexist", ctx);

            Assert.That(r.Success, Is.True, "Handler returns normally; the error is surfaced through the sink");
            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No machine with id"));
        }

        [Test]
        public void Info_Known_Id_Emits_Detail_Table()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, _) = Setup();
            cat.Add(Entry("tiki100", "Tiki-100", "Z80"));

            ICommandResult r = d.InvokeText("machine.info tiki100", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Errors, Is.Empty);
        }

        [Test]
        public void Start_Unknown_Id_Prints_Error()
        {
            (CommandDispatcher d, RecordingContext ctx, _, FakeSession s) = Setup();

            ICommandResult r = d.InvokeText("machine.start doesnotexist", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(s.AttachCount, Is.EqualTo(0));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No machine with id"));
        }

        [Test]
        public void Start_Known_Id_Attaches_And_Confirms()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, FakeSession s) = Setup();
            cat.Add(Entry("tiki100", "Tiki-100"));

            ICommandResult r = d.InvokeText("machine.start tiki100", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(s.AttachCount, Is.EqualTo(1));
            Assert.That(s.IsAttached, Is.True);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("Attached: Tiki-100"));
        }

        [Test]
        public void Start_With_Both_Id_And_Dll_Errors()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, FakeSession s) = Setup();
            cat.Add(Entry("tiki100"));

            ICommandResult r = d.InvokeText("machine.start tiki100 --dll C:\\fake\\x.dll", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(s.AttachCount, Is.EqualTo(0));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("not both"));
        }

        [Test]
        public void Start_With_Neither_Id_Nor_Dll_Errors()
        {
            (CommandDispatcher d, RecordingContext ctx, _, FakeSession s) = Setup();

            ICommandResult r = d.InvokeText("machine.start", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(s.AttachCount, Is.EqualTo(0));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("requires <id> or --dll"));
        }

        /// <summary>
        /// Switches given to a machine that is already there do nothing, and the command says so.
        /// </summary>
        [Test]
        public void Start_When_Already_Attached_Says_That_Args_Are_Not_Used()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, _) = Setup();
            cat.Add(Entry("tiki100", "Tiki-100"));
            d.InvokeText("machine.start tiki100", ctx);
            Assert.That(ctx.Sink.Errors, Is.Empty);
            d.InvokeText("machine.start tiki100 --args \"--a=1 --b=2\"", ctx);
            Assert.That(string.Join('\n', ctx.Sink.Errors), Does.Contain("--args is not used"));
        }

        [Test]
        public void Start_When_Already_Attached_Does_Not_Re_Attach_And_Confirms_Running()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, FakeSession s) = Setup();
            cat.Add(Entry("first"));
            cat.Add(Entry("second"));

            d.InvokeText("machine.start first", ctx);
            ctx.Sink.Errors.Clear();
            ctx.Sink.Lines.Clear();

            // machine.start against an already-attached session acts as
            // machine.run: it does NOT re-attach, does NOT error, and
            // flips the run-control auto-tick on. The id argument is
            // ignored — the user has to 'machine.stop' / 'machine.switch'
            // to change which machine is attached.
            ICommandResult r = d.InvokeText("machine.start second", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(s.AttachCount, Is.EqualTo(1), "Second attach must not happen — machine.start just resumes the existing machine.");
            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(ctx.Sink.Lines[0], Does.Contain("Running"));
        }

        [Test]
        public void Stop_Without_Attached_Prints_Info()
        {
            (CommandDispatcher d, RecordingContext ctx, _, FakeSession s) = Setup();

            ICommandResult r = d.InvokeText("machine.stop", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(s.DetachCount, Is.EqualTo(0));
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("No machine attached"));
        }

        [Test]
        public void Stop_When_Attached_Detaches_And_Confirms()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, FakeSession s) = Setup();
            cat.Add(Entry("tiki100", "Tiki-100"));
            d.InvokeText("machine.start tiki100", ctx);
            ctx.Sink.Lines.Clear();

            ICommandResult r = d.InvokeText("machine.stop", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(s.DetachCount, Is.EqualTo(1));
            Assert.That(s.IsAttached, Is.False);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("Detached:"));
        }

        [Test]
        public void Switch_Calls_Session_SwitchAsync()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, FakeSession s) = Setup();
            cat.Add(Entry("a"));
            cat.Add(Entry("b"));
            d.InvokeText("machine.start a", ctx);
            ctx.Sink.Lines.Clear();

            ICommandResult r = d.InvokeText("machine.switch b", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(s.SwitchCount, Is.EqualTo(1));
            Assert.That(s.CurrentEntry!.Id, Is.EqualTo("b"));
        }

        [Test]
        public void Switch_Unknown_Id_Does_Not_Call_Session()
        {
            (CommandDispatcher d, RecordingContext ctx, _, FakeSession s) = Setup();

            ICommandResult r = d.InvokeText("machine.switch doesnotexist", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(s.SwitchCount, Is.EqualTo(0));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No machine with id"));
        }

        [Test]
        public void Current_Without_Attached_Prints_Info()
        {
            (CommandDispatcher d, RecordingContext ctx, _, _) = Setup();

            d.InvokeText("machine.current", ctx);

            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("No machine attached"));
        }

        [Test]
        public void Current_With_Attached_Emits_Detail_Table()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, _) = Setup();
            cat.Add(Entry("tiki100"));
            d.InvokeText("machine.start tiki100", ctx);
            ctx.Sink.Lines.Clear();

            d.InvokeText("machine.current", ctx);

            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
        }

        [Test]
        public void Rescan_Calls_Catalogue_Rescan_And_Reports_Counts()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, _) = Setup();

            ICommandResult r = d.InvokeText("machine.rescan", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(cat.RescanCount, Is.EqualTo(1));
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("Catalogue rescan"));
        }

        [Test]
        public void Rom_Without_Attached_Prints_Error()
        {
            (CommandDispatcher d, RecordingContext ctx, _, _) = Setup();

            ICommandResult r = d.InvokeText("machine.rom", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No machine attached"));
        }

        [Test]
        public void Start_Attach_Exception_Surfaces_As_Error()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeCatalogue cat, FakeSession s) = Setup();
            cat.Add(Entry("explodey"));
            s.AttachThrows = new InvalidOperationException("simulated explosion");

            d.InvokeText("machine.start explodey", ctx);

            Assert.That(ctx.Sink.Errors[0], Does.Contain("Attach failed").And.Contains("simulated explosion"));
        }
    }
}
