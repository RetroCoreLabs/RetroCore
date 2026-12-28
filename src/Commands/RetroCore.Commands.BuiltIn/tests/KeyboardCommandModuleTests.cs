//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    [TestFixture]
    public sealed class KeyboardCommandModuleTests
    {
        private static MachineCatalogueEntry Entry(string id)
            => new MachineCatalogueEntry
            {
                Id = id,
                DisplayName = id,
                AssemblyPath = @"C:\fake\" + id + ".dll",
                MachineTypeFullName = "Fake." + id,
                FilesPresent = true,
            };

        private sealed class Harness
        {
            public CommandDispatcher Dispatcher = default!;
            public RecordingContext Ctx = default!;
            public FakeSession Session = default!;
            public FakeCatalogue Catalogue = default!;
            public FakeClipboardSource Clipboard = default!;
            public PasteQueue Queue = default!;
        }

        private static Harness Setup(object? machine, bool includeClipboard = true)
        {
            FakeSession session = new FakeSession { MachineToAttach = machine };
            FakeCatalogue catalogue = new FakeCatalogue();
            FakeClipboardSource clip = new FakeClipboardSource();
            PasteQueue queue = new PasteQueue(framesBetweenBatches: 6);

            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, catalogue));
            if (includeClipboard)
                registry.AddModule(new KeyboardCommandModule(session, queue, clip));
            else
                registry.AddModule(new KeyboardCommandModule(session, queue, null!));

            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            catalogue.Add(Entry("fake"));

            return new Harness
            {
                Dispatcher = dispatcher,
                Ctx = ctx,
                Session = session,
                Catalogue = catalogue,
                Clipboard = clip,
                Queue = queue,
            };
        }

        private static Harness SetupDegraded()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new KeyboardCommandModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return new Harness { Dispatcher = dispatcher, Ctx = ctx };
        }

        // ----- kb.type -----

        [Test]
        public void Type_Without_Argument_Errors()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            // No argument at all — the rest-capture parameter is optional (reference type), so it
            // binds to null and the command reports the missing-text error. (Under the verbatim
            // rest contract a "" here would be two literal quote characters, not an empty argument.)
            h.Dispatcher.InvokeText("kb.type", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("requires a text argument"));
            Assert.That(m.QueuedChars, Is.Empty);
        }

        [Test]
        public void Type_Without_Machine_Errors()
        {
            Harness h = Setup(null);
            h.Dispatcher.InvokeText("kb.type hello", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("No machine attached"));
        }

        [Test]
        public void Type_To_Matrix_Routes_Through_QueueChar()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Lines.Clear();

            h.Dispatcher.InvokeText("kb.type HI", h.Ctx);

            Assert.That(m.QueuedChars, Is.EqualTo(new[] { 'H', 'I' }));
            Assert.That(m.TextChars, Is.Empty);
        }

        [Test]
        public void Type_To_Latch_Routes_Through_PasteQueue()
        {
            FakeLatchMachine m = new FakeLatchMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Lines.Clear();

            h.Dispatcher.InvokeText("kb.type AB", h.Ctx);

            // Latch path enqueues to pasteQueue — TextInput is NOT called yet
            // because Tick() hasn't been pumped.
            Assert.That(m.TextChars, Is.Empty);

            // Pump the queue — first frame delivers char, then framesBetweenChars
            // decrement frames must elapse before the next delivery frame fires.
            h.Queue.Tick(m);
            Assert.That(m.TextChars, Is.EqualTo(new[] { 'A' }));

            for (int i = 0; i < 7; i++) h.Queue.Tick(m);
            Assert.That(m.TextChars, Is.EqualTo(new[] { 'A', 'B' }));
        }

        [Test]
        public void Type_Decodes_Backslash_Escapes()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);

            // Unquoted rest-of-line "10\rPRINT" — backslash-r decodes to CR. The rest parameter is
            // captured verbatim (no quoting needed), so the literal backslash-r reaches DecodeEscapes.
            h.Dispatcher.InvokeText("kb.type 10\\rPRINT", h.Ctx);

            Assert.That(m.QueuedChars, Is.EqualTo(new[] { '1', '0', '\r', 'P', 'R', 'I', 'N', 'T' }));
        }

        [Test]
        public void Type_Normalizes_CRLF_To_CR()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);

            h.Dispatcher.InvokeText("kb.type A\\r\\nB", h.Ctx);

            // \r\n collapses to a single \r — matching BASIC line ending convention.
            Assert.That(m.QueuedChars, Is.EqualTo(new[] { 'A', '\r', 'B' }));
        }

        [Test]
        public void Type_Reports_Char_Count()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Lines.Clear();

            h.Dispatcher.InvokeText("kb.type abcd", h.Ctx);

            Assert.That(string.Join('\n', h.Ctx.Sink.Lines), Does.Contain("queued 4 char"));
        }

        // ----- kb.paste -----

        [Test]
        public void Paste_Without_Machine_Errors()
        {
            Harness h = Setup(null);
            h.Clipboard.Text = "stuff";

            h.Dispatcher.InvokeText("kb.paste", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("No machine attached"));
            Assert.That(h.Clipboard.GetCount, Is.EqualTo(0));
        }

        [Test]
        public void Paste_Without_Clipboard_Errors()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m, includeClipboard: false);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            h.Dispatcher.InvokeText("kb.paste", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("does not provide a clipboard"));
        }

        [Test]
        public void Paste_Empty_Clipboard_Errors()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Clipboard.Text = "";
            h.Ctx.Sink.Errors.Clear();

            h.Dispatcher.InvokeText("kb.paste", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("Clipboard is empty"));
        }

        [Test]
        public void Paste_To_Matrix_Routes_Through_QueueChar()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Clipboard.Text = "XY";
            h.Ctx.Sink.Lines.Clear();

            h.Dispatcher.InvokeText("kb.paste", h.Ctx);

            Assert.That(h.Clipboard.GetCount, Is.EqualTo(1));
            Assert.That(m.QueuedChars, Is.EqualTo(new[] { 'X', 'Y' }));
        }

        [Test]
        public void Paste_Normalizes_CRLF_To_CR()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Clipboard.Text = "A\r\nB\nC";

            h.Dispatcher.InvokeText("kb.paste", h.Ctx);

            Assert.That(m.QueuedChars, Is.EqualTo(new[] { 'A', '\r', 'B', '\r', 'C' }));
        }

        // ----- kb.load -----

        [Test]
        public void Load_Without_Path_Errors()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            h.Dispatcher.InvokeText("kb.load \" \"", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("requires a path"));
        }

        [Test]
        public void Load_Missing_File_Errors()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            string nope = Path.Combine(Path.GetTempPath(), "definitely-does-not-exist-" + Guid.NewGuid().ToString("N") + ".bas");

            h.Dispatcher.InvokeText("kb.load " + nope, h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("File not found"));
        }

        [Test]
        public void Load_Text_File_Types_Through_Keyboard()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);

            string tmp = Path.Combine(Path.GetTempPath(), "kbload-" + Guid.NewGuid().ToString("N") + ".bas");
            try
            {
                File.WriteAllText(tmp, "10 PRINT\r\n20 GOTO 10\r\n");
                h.Dispatcher.InvokeText("kb.load " + tmp, h.Ctx);

                // CRLF must collapse to single CR.
                Assert.That(string.Concat(m.QueuedChars), Is.EqualTo("10 PRINT\r20 GOTO 10\r"));
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        [Test]
        public void Load_Binary_File_Refuses_To_Type()
        {
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);

            string tmp = Path.Combine(Path.GetTempPath(), "kbload-" + Guid.NewGuid().ToString("N") + ".bin");
            try
            {
                // NUL byte → instant binary classification.
                byte[] payload = new byte[64];
                payload[3] = 0x00;
                payload[10] = 0xFF;
                File.WriteAllBytes(tmp, payload);
                h.Ctx.Sink.Errors.Clear();

                h.Dispatcher.InvokeText("kb.load " + tmp, h.Ctx);

                Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("looks binary"));
                Assert.That(m.QueuedChars, Is.Empty);
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        [Test]
        public void Load_Types_A_Text_File_And_Never_Asks_The_Machines_Loader()
        {
            // The machine's loader would take a .prg; kb.load is the keyboard, so it must not ask.
            FakeLoaderMachine m = new FakeLoaderMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            string tmp = Path.Combine(Path.GetTempPath(), "kbload-" + Guid.NewGuid().ToString("N") + ".prg");
            try
            {
                File.WriteAllText(tmp, "RUN\r\n");
                h.Dispatcher.InvokeText("kb.load " + tmp, h.Ctx);

                Assert.That(m.LoaderCalls, Is.Empty, "kb.load asked the machine's file loader");
                Assert.That(string.Concat(m.QueuedChars), Is.EqualTo("RUN\r"));
                Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        [Test]
        public void Load_Binary_File_Is_Refused_Even_When_The_Machine_Could_Load_It()
        {
            FakeLoaderMachine m = new FakeLoaderMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            string tmp = Path.Combine(Path.GetTempPath(), "kbload-" + Guid.NewGuid().ToString("N") + ".prg");
            try
            {
                File.WriteAllBytes(tmp, new byte[] { 0x7F, 0x45, 0x4C, 0x46, 0x00, 0x01 });
                h.Dispatcher.InvokeText("kb.load " + tmp, h.Ctx);

                Assert.That(m.LoaderCalls, Is.Empty, "kb.load asked the machine's file loader");
                Assert.That(m.QueuedChars, Is.Empty);
                Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("looks binary"));
                Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("machine.load"));
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        // ----- machine.load -----

        /// <summary>
        /// A loader changes the machine: memory, registers, and for a Spectrum tape the scheduler's
        /// list of devices. So machine.load from a console thread waits for the machine's thread.
        /// </summary>
        [Test]
        public void MachineLoad_FromAnotherThread_RunsOnTheMachinesThread()
        {
            FakeLoaderMachine m = new FakeLoaderMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            m.Context = h.Ctx;
            h.Ctx.CallerIsMachineThread = false;

            string tmp = Path.Combine(Path.GetTempPath(), "machload-" + Guid.NewGuid().ToString("N") + ".prg");
            try
            {
                File.WriteAllText(tmp, "RUN");
                h.Dispatcher.InvokeText("machine.load " + tmp, h.Ctx);

                Assert.That(m.Loaded.Count, Is.EqualTo(1));
                Assert.That(m.LoadedBesideTheMachine, Is.False, "the file was loaded beside the running machine");
            }
            finally { File.Delete(tmp); }
        }

        [Test]
        public void MachineLoad_Hands_The_File_To_The_Machines_Loader_And_Types_Nothing()
        {
            FakeLoaderMachine m = new FakeLoaderMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();
            h.Ctx.Sink.Lines.Clear();

            string tmp = Path.Combine(Path.GetTempPath(), "machload-" + Guid.NewGuid().ToString("N") + ".prg");
            try
            {
                File.WriteAllText(tmp, "RUN\r\n");
                h.Dispatcher.InvokeText("machine.load " + tmp, h.Ctx);

                Assert.That(h.Ctx.Sink.Errors, Is.Empty);
                Assert.That(m.Loaded, Is.EqualTo(new[] { Path.GetFullPath(tmp) }));
                Assert.That(m.QueuedChars, Is.Empty, "machine.load typed the file");
                Assert.That(h.Ctx.Sink.Lines[h.Ctx.Sink.Lines.Count - 1], Does.Contain("loaded by fake"));
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        [Test]
        public void MachineLoad_Takes_A_Path_Relative_To_The_Working_Folder()
        {
            FakeLoaderMachine m = new FakeLoaderMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            string name = "machload-" + Guid.NewGuid().ToString("N") + ".prg";
            string full = Path.Combine(Environment.CurrentDirectory, name);
            try
            {
                File.WriteAllText(full, "x");
                h.Dispatcher.InvokeText("machine.load " + name, h.Ctx);

                Assert.That(h.Ctx.Sink.Errors, Is.Empty);
                Assert.That(m.Loaded, Is.EqualTo(new[] { full }));
            }
            finally { try { File.Delete(full); } catch { } }
        }

        [Test]
        public void MachineLoad_A_File_The_Machine_Does_Not_Load_Is_An_Error_And_Nothing_Is_Typed()
        {
            FakeLoaderMachine m = new FakeLoaderMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            string tmp = Path.Combine(Path.GetTempPath(), "machload-" + Guid.NewGuid().ToString("N") + ".bas");
            try
            {
                File.WriteAllText(tmp, "10 PRINT\r\n");
                h.Dispatcher.InvokeText("machine.load " + tmp, h.Ctx);

                Assert.That(m.LoaderCalls.Count, Is.EqualTo(1));
                Assert.That(m.QueuedChars, Is.Empty, "machine.load fell back to typing");
                Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("does not load this kind of file"));
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        [Test]
        public void MachineLoad_Reports_Why_The_Loader_Could_Not_Use_The_File()
        {
            FakeLoaderMachine m = new FakeLoaderMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            string tmp = Path.Combine(Path.GetTempPath(), "machload-" + Guid.NewGuid().ToString("N") + ".bad");
            try
            {
                File.WriteAllText(tmp, "x");
                h.Dispatcher.InvokeText("machine.load " + tmp, h.Ctx);

                Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("could not load"));
                Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("The file is for RV64, the machine is Rv32."));
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        [Test]
        public void MachineLoad_Missing_File_Errors_Without_Asking_The_Loader()
        {
            FakeLoaderMachine m = new FakeLoaderMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            string nope = Path.Combine(Path.GetTempPath(), "definitely-does-not-exist-" + Guid.NewGuid().ToString("N") + ".prg");
            h.Dispatcher.InvokeText("machine.load " + nope, h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("File not found"));
            Assert.That(m.LoaderCalls, Is.Empty);
        }

        [Test]
        public void MachineLoad_Without_Path_Errors()
        {
            FakeLoaderMachine m = new FakeLoaderMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            h.Dispatcher.InvokeText("machine.load \" \"", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("requires a path"));
        }

        [Test]
        public void MachineLoad_Without_A_Machine_Errors()
        {
            Harness h = Setup(null);
            h.Dispatcher.InvokeText("machine.load some.prg", h.Ctx);
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("No machine attached"));
        }

        [Test]
        public void MachineLoad_On_A_Machine_Without_A_File_Loader_Errors()
        {
            // Not a MachineBase: there is no loader to ask.
            FakeMatrixMachine m = new FakeMatrixMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            string tmp = Path.Combine(Path.GetTempPath(), "machload-" + Guid.NewGuid().ToString("N") + ".prg");
            try
            {
                File.WriteAllText(tmp, "x");
                h.Dispatcher.InvokeText("machine.load " + tmp, h.Ctx);

                Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("has no file loader"));
                Assert.That(m.QueuedChars, Is.Empty);
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        [Test]
        public void FileLooksBinary_Detects_Nul_Byte()
        {
            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(tmp, new byte[] { 0x41, 0x42, 0x00, 0x43 });
                Assert.That(KeyboardCommandModule.FileLooksBinary(tmp), Is.True);
            }
            finally { File.Delete(tmp); }
        }

        [Test]
        public void FileLooksBinary_Accepts_Plain_Ascii()
        {
            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllText(tmp, "Hello\r\nWorld\tTab\n");
                Assert.That(KeyboardCommandModule.FileLooksBinary(tmp), Is.False);
            }
            finally { File.Delete(tmp); }
        }

        [Test]
        public void FileLooksBinary_Accepts_Latin1_Extended()
        {
            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(tmp, new byte[] { 0xE5, 0xE6, 0xF8, 0x41, 0x42 }); // åæø AB
                Assert.That(KeyboardCommandModule.FileLooksBinary(tmp), Is.False);
            }
            finally { File.Delete(tmp); }
        }

        [Test]
        public void FileLooksBinary_Empty_File_Is_Not_Binary()
        {
            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(tmp, Array.Empty<byte>());
                Assert.That(KeyboardCommandModule.FileLooksBinary(tmp), Is.False);
            }
            finally { File.Delete(tmp); }
        }

        // ----- kb.keys (chords) -----

        [Test]
        public void Keys_Chord_PressesDownInOrder_ThenUpInReverse()
        {
            FakeLatchMachine m = new FakeLatchMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Lines.Clear();

            h.Dispatcher.InvokeText("kb.keys CTRL|ALT|ESC", h.Ctx);

            Assert.That(m.KeyDowns, Is.EqualTo(new[] { HostKey.LeftCtrl, HostKey.LeftAlt, HostKey.Escape }));
            Assert.That(m.KeyUps, Is.EqualTo(new[] { HostKey.Escape, HostKey.LeftAlt, HostKey.LeftCtrl }));
            Assert.That(string.Join('\n', h.Ctx.Sink.Lines), Does.Contain("LeftCtrl+LeftAlt+Escape"));
        }

        [Test]
        public void Keys_Accepts_Plus_And_Space_Separators()
        {
            FakeLatchMachine m = new FakeLatchMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);

            // CTRL+ALT+DEL written with '+' separators (the classic reboot combo).
            h.Dispatcher.InvokeText("kb.keys CTRL+ALT+DEL", h.Ctx);

            Assert.That(m.KeyDowns, Is.EqualTo(new[] { HostKey.LeftCtrl, HostKey.LeftAlt, HostKey.Delete }));
        }

        [Test]
        public void Keys_Resolves_Letters_Digits_And_FunctionKeys()
        {
            FakeLatchMachine m = new FakeLatchMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);

            h.Dispatcher.InvokeText("kb.keys SHIFT|A|5|F10", h.Ctx);

            Assert.That(m.KeyDowns, Is.EqualTo(new[] { HostKey.LeftShift, HostKey.A, HostKey.D5, HostKey.F10 }));
        }

        [Test]
        public void Keys_Unknown_Key_Errors_And_Presses_Nothing()
        {
            FakeLatchMachine m = new FakeLatchMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            h.Dispatcher.InvokeText("kb.keys CTRL|FLOOP", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("unknown key 'FLOOP'"));
            // Nothing pressed — validation happens before any KeyDown so no half-chord is stuck.
            Assert.That(m.KeyDowns, Is.Empty);
            Assert.That(m.KeyUps, Is.Empty);
        }

        [Test]
        public void Keys_Without_Machine_Errors()
        {
            Harness h = Setup(null);
            h.Dispatcher.InvokeText("kb.keys CTRL|ALT|ESC", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("No machine attached"));
        }

        [Test]
        public void Keys_Without_Argument_Errors()
        {
            FakeLatchMachine m = new FakeLatchMachine();
            Harness h = Setup(m);
            h.Dispatcher.InvokeText("machine.start fake", h.Ctx);
            h.Ctx.Sink.Errors.Clear();

            h.Dispatcher.InvokeText("kb.keys", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("requires a key combination"));
        }

        // ----- degraded mode -----

        [Test]
        public void Degraded_Type_Errors_Without_Session()
        {
            Harness h = SetupDegraded();
            h.Dispatcher.InvokeText("kb.type hi", h.Ctx);
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("Host did not register"));
        }

        [Test]
        public void Degraded_Paste_Errors_Without_Session()
        {
            Harness h = SetupDegraded();
            h.Dispatcher.InvokeText("kb.paste", h.Ctx);
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("Host did not register"));
        }

        [Test]
        public void Degraded_Load_Errors_Without_Session()
        {
            Harness h = SetupDegraded();
            h.Dispatcher.InvokeText("kb.load some.bas", h.Ctx);
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("Host did not register"));
        }
    }
}
