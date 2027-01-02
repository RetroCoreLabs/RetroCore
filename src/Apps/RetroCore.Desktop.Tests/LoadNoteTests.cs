//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Desktop.Hosting;
using RetroCore.Hosting.Drop;
using RetroCore.Machines.Base;
using RetroCore.Machines.ZXSpectrum;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// What a machine has to say about a file it loaded reaches the user: <c>machine.load</c> prints it as a note,
    /// and a file dropped on the window has it in the status line.
    /// </summary>
    /// <remarks>
    /// The machine is a ZX Spectrum and the file a saved game that names the ZX Interface 1, which is loaded without
    /// it. The saved game is written by the machine itself (<c>SaveSnapshotFile</c>); then byte 34 of the
    /// <c>.z80</c> file, the hardware the game was saved on, is set to 1, "48k + If.1" (the same byte the Spectrum's
    /// own test <c>SavedGameWithInterface1_LoadsWithAWarning</c> sets).
    /// </remarks>
    [TestFixture]
    public sealed class LoadNoteTests
    {
        private const string Warning = "Loaded without the ZX Interface 1";

        // What a 48K says about a saved game of the 128 (ZXSpectrumMachine, WhyNotRestorable).
        private const string Refusal = "The file is a saved game of a ZX Spectrum 128, and this machine is a ZX Spectrum 48K. "
            + "Start the ZX Spectrum 128 and open the file there.";

        private RetroCoreHost? _host;
        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "load-note-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            RetroCoreHost.SuppressBackgroundServices = true;
            _host = new RetroCoreHost();
        }

        [TearDown]
        public void TearDown()
        {
            _host?.Shutdown();
            _host = null;
            Directory.Delete(_folder, recursive: true);
        }

        [Test]
        public void MachineLoad_PrintsTheMachinesNote_AndNoneWhenThereIsNone()
        {
            RetroCoreHost host = _host!;
            List<string> lines = new List<string>();
            List<string> errors = new List<string>();
            host.Output.LineEmitted += (line, isError) => (isError ? errors : lines).Add(line);
            MakeSavedGames(host, errors, out string plain, out string withInterface);

            lines.Clear();
            Assert.That(host.RunCommand("machine.load \"" + withInterface + "\""), Is.True, string.Join(" | ", errors));
            Assert.That(errors, Is.Empty);
            string all = string.Join("\n", lines);
            Assert.That(all, Does.Contain("machine.load: with-interface.z80 loaded by"));
            Assert.That(all, Does.Contain("Note: " + Warning));

            lines.Clear();
            Assert.That(host.RunCommand("machine.load \"" + plain + "\""), Is.True, string.Join(" | ", errors));
            all = string.Join("\n", lines);
            Assert.That(all, Does.Contain("machine.load: plain.z80 loaded by"));
            Assert.That(all, Does.Not.Contain("Note:"), "a machine with nothing to say prints no note");
        }

        [Test]
        public void ADroppedFile_HasTheMachinesNoteInItsMessage()
        {
            RetroCoreHost host = _host!;
            List<string> errors = new List<string>();
            host.Output.LineEmitted += (line, isError) => { if (isError) errors.Add(line); };
            MakeSavedGames(host, errors, out string plain, out string withInterface);
            MachineBase machine = host.Engine.CurrentMachine!;

            DropAction action = DropClassifier.Classify(machine, withInterface);
            Assert.That(action.Kind, Is.EqualTo(DropActionKind.Program));
            (bool ok, string message) = DropRouter.Apply(action, machine, host.Engine);
            Assert.That(ok, Is.True);
            Assert.That(message, Does.StartWith(action.Message + "  \u26A0 " + Warning));

            action = DropClassifier.Classify(machine, plain);
            (ok, message) = DropRouter.Apply(action, machine, host.Engine);
            Assert.That(ok, Is.True);
            Assert.That(message, Is.EqualTo(action.Message), "no note, no warning sign");
        }

        /// <summary>
        /// A dropped file that the machine refuses has the machine's reason after "Failed to load" and the name: the
        /// same sentence <c>machine.load</c> prints for that file.
        /// </summary>
        /// <remarks>
        /// The file is the saved game of the 48K with byte 34 of the <c>.z80</c> file, the hardware the game was saved
        /// on, set to 4, which is a 128 in both forms of the file that have the byte. The running machine is a 48K.
        /// </remarks>
        [Test]
        public void ADroppedFileThatIsRefused_HasTheMachinesReasonInItsMessage()
        {
            RetroCoreHost host = _host!;
            List<string> errors = new List<string>();
            host.Output.LineEmitted += (line, isError) => { if (isError) errors.Add(line); };
            MakeSavedGames(host, errors, out string plain, out _);
            string for128 = Path.Combine(_folder, "for-128.z80");
            byte[] file = File.ReadAllBytes(plain);
            file[34] = 4;
            File.WriteAllBytes(for128, file);
            MachineBase machine = host.Engine.CurrentMachine!;

            DropAction action = DropClassifier.Classify(machine, for128);
            Assert.That(action.Kind, Is.EqualTo(DropActionKind.Program));
            (bool ok, string message) = DropRouter.Apply(action, machine, host.Engine);
            Assert.That(ok, Is.False);
            Assert.That(message, Is.EqualTo("Failed to load for-128.z80. " + Refusal));

            // The command gives the same sentence for the same file.
            errors.Clear();
            host.RunCommand("machine.load \"" + for128 + "\"");
            Assert.That(string.Join("\n", errors), Does.EndWith(Refusal));
        }

        /// <summary>
        /// A dropped file that is refused by a machine with no reason to give keeps the short message.
        /// </summary>
        /// <remarks>
        /// The machine is a Commodore 64 and the file a <c>.prg</c> of one byte, too short to hold the two bytes of
        /// the load address. The loader of the C64 answers no and gives no reason.
        /// </remarks>
        [Test]
        public void ADroppedFileThatIsRefusedWithoutAReason_KeepsTheShortMessage()
        {
            RetroCoreHost host = _host!;
            List<string> errors = new List<string>();
            host.Output.LineEmitted += (line, isError) => { if (isError) errors.Add(line); };
            Assert.That(host.RunCommand("machine.start c64"), Is.True, string.Join(" | ", errors));
            MachineBase machine = host.Engine.CurrentMachine!;
            string tooShort = Path.Combine(_folder, "too-short.prg");
            File.WriteAllBytes(tooShort, new byte[] { 1 });

            DropAction action = DropClassifier.Classify(machine, tooShort);
            Assert.That(action.Kind, Is.EqualTo(DropActionKind.Program));
            (bool ok, string message) = DropRouter.Apply(action, machine, host.Engine);
            Assert.That(ok, Is.False);
            Assert.That(message, Is.EqualTo("Failed to load too-short.prg."));
        }

        // Starts a Spectrum, has it save itself, and makes a second copy of the file that names the Interface 1.
        private void MakeSavedGames(RetroCoreHost host, List<string> errors, out string plain, out string withInterface)
        {
            Assert.That(host.RunCommand("machine.start zxspectrum"), Is.True, string.Join(" | ", errors));
            plain = Path.Combine(_folder, "plain.z80");
            withInterface = Path.Combine(_folder, "with-interface.z80");
            string savedTo = plain;
            bool saved = false;
            string problem = string.Empty;
            host.Engine.Invoke(() => saved = ((ZXSpectrumMachine)host.Engine.CurrentMachine!).SaveSnapshotFile(savedTo, out _, out problem));
            Assert.That(saved, Is.True, problem);
            Assert.That(errors, Is.Empty);
            byte[] file = File.ReadAllBytes(plain);
            Assert.That(file[34], Is.EqualTo(0), "the machine saved a plain 48K");
            file[34] = 1;
            File.WriteAllBytes(withInterface, file);
        }
    }
}
