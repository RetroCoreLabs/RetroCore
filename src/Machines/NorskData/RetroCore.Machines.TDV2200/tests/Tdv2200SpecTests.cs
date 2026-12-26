//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The shared TDV 2200/9 S terminal specification: the generator (explicit, about half an hour)
    /// and a short check that the generator's way of driving the terminal gives what a plain key
    /// press and a plain host send give.
    /// </summary>
    /// <remarks>
    /// The spec is copied from <see cref="OutputFolder"/> into the RetroTermWeb repository, folder
    /// spec/tdv2200. Run the generator again whenever the firmware model changes.
    /// </remarks>
    [TestFixture]
    public class Tdv2200SpecTests
    {
        /// <summary>
        /// Where the generator writes the spec: a folder in the temporary folder.
        /// </summary>
        private static readonly string OutputFolder =
            Path.Combine(Path.GetTempPath(), "claude", "s", "278162681658", "scratchpad", "tdv2200-spec");

        private static readonly string s_scratch =
            Path.Combine(Path.GetTempPath(), "claude", "s", "278162681658", "scratchpad", "tdv2200-spec-machines");

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_scratch);
        }

        /// <summary>
        /// Generates keys.json, host-sequences.json, pc-keymap.json, font/ and SPEC.md.
        /// </summary>
        [Test]
        [Explicit("generates the TDV 2200 spec")]
        public void GenerateTheTdv2200Spec()
        {
            Stopwatch clock = Stopwatch.StartNew();
            Directory.CreateDirectory(OutputFolder);
            string font = Path.Combine(OutputFolder, "font");
            Directory.CreateDirectory(font);
            int parallel = Math.Max(2, Environment.ProcessorCount / 2);

            byte[] setupA = Tdv2200SpecGenerator.StateASetup();
            byte[] setupB = Tdv2200SpecGenerator.MakeStateBSetup(Path.Combine(s_scratch, "menu"), out string[] menuRows);
            TestContext.Out.WriteLine("state A " + Tdv2200SpecGenerator.Hex(setupA) + ", state B " + Tdv2200SpecGenerator.Hex(setupB));
            string commit = Tdv2200SpecGenerator.RetroCoreCommit(PackageFolder(), out bool dirty);
            int scans;
            {
                Tdv2200SpecRig probe = Tdv2200SpecRig.Boot(setupA, Path.Combine(s_scratch, "scans"));
                scans = probe.Machine.Vtc.ScansPerDataRow;
            }
            Tdv2200SpecGenerator.HeaderWriter header = MakeHeader(setupA, setupB, menuRows, commit, dirty);

            Tdv4580Keyboard keyboard = new Tdv4580Keyboard(Tdv2200TestRoms.Keyboard965313);
            List<Tdv2200SpecGenerator.KeyCase> keyCases = Tdv2200SpecGenerator.BuildKeyCases(keyboard);
            Tdv2200SpecGenerator.MeasureKeyCases(keyCases, setupA, setupB, s_scratch, parallel);
            TestContext.Out.WriteLine("key cases " + keyCases.Count + " at " + clock.Elapsed);
            List<Tdv2200SpecGenerator.HostCase> hostCases = Tdv2200SpecGenerator.BuildHostCases();
            Tdv2200SpecGenerator.MeasureHostCases(hostCases, setupA, setupB, s_scratch, parallel);
            TestContext.Out.WriteLine("host cases " + hostCases.Count + " at " + clock.Elapsed);

            // Runs side by side must give what a run alone gives: three key and three host cases again.
            int[] again = { 0, keyCases.Count / 2, keyCases.Count - 7 };
            for (int i = 0; i < again.Length; i++)
            {
                Tdv2200SpecGenerator.KeyCase c = keyCases[again[i]];
                if (c.Result == null)
                {
                    continue;
                }
                Tdv2200SpecGenerator.Measurement alone = Tdv2200SpecGenerator.MeasureKey(c.State == "A" ? setupA : setupB, c.CapsFirst, c.KeyboardBytes, Path.Combine(s_scratch, "again"));
                Assert.That(Tdv2200SpecGenerator.Hex(alone.HostBytes), Is.EqualTo(Tdv2200SpecGenerator.Hex(c.Result.HostBytes)), "key case " + again[i] + " alone");
                Assert.That(Tdv2200SpecGenerator.CellsText(alone.Before, alone.After), Is.EqualTo(Tdv2200SpecGenerator.CellsText(c.Result.Before, c.Result.After)));
            }
            int[] hostAgain = { 0, hostCases.Count / 2, hostCases.Count - 1 };
            for (int i = 0; i < hostAgain.Length; i++)
            {
                Tdv2200SpecGenerator.HostCase c = hostCases[hostAgain[i]];
                Tdv2200SpecGenerator.Measurement alone = Tdv2200SpecGenerator.MeasureHost(c.State == "A" ? setupA : setupB, c.Bytes, Path.Combine(s_scratch, "again"));
                Assert.That(Tdv2200SpecGenerator.Hex(alone.HostBytes), Is.EqualTo(Tdv2200SpecGenerator.Hex(c.Result!.HostBytes)), "host case " + c.Id + " alone");
                Assert.That(Tdv2200SpecGenerator.CellsText(alone.Before, alone.After), Is.EqualTo(Tdv2200SpecGenerator.CellsText(c.Result.Before, c.Result.After)));
                Assert.That(alone.After.CursorRow * 100 + alone.After.CursorColumn, Is.EqualTo(c.Result.After.CursorRow * 100 + c.Result.After.CursorColumn));
            }

            // The folders again: something may have emptied the temporary folder during the long run.
            Directory.CreateDirectory(OutputFolder);
            Directory.CreateDirectory(font);
            Directory.CreateDirectory(s_scratch);
            Tdv2200SpecGenerator.WriteKeys(Path.Combine(OutputFolder, "keys.json"), keyboard, keyCases, header);
            Tdv2200SpecGenerator.WriteHostCases(Path.Combine(OutputFolder, "host-sequences.json"), hostCases, header);
            Tdv2200SpecOutputs.WritePcKeymap(Path.Combine(OutputFolder, "pc-keymap.json"), keyboard, header, out int conflicts);
            Tdv2200SpecOutputs.WriteFont(Path.Combine(font, "u63-block0.json"), scans, header);
            int images = Tdv2200SpecOutputs.WriteReferenceImages(font, setupB, s_scratch, header);
            Tdv2200SpecOutputs.WriteSpecMarkdown(OutputFolder);
            TestContext.Out.WriteLine("pc map conflicts " + conflicts + ", reference images " + images + ", done at " + clock.Elapsed);
            TestContext.Out.WriteLine("spec written to " + OutputFolder);
        }

        /// <summary>
        /// Writes only pc-keymap.json and SPEC.md again, into a folder that already holds the other
        /// spec files (copy them in first). The key map needs no measurement beyond the set-up
        /// states for its header, so this takes about a minute instead of the full run.
        /// </summary>
        [Test]
        [Explicit("writes the TDV 2200 spec's key map and SPEC.md again")]
        public void RegenerateTheTdv2200KeyMapAndSpecMarkdown()
        {
            Assert.That(File.Exists(Path.Combine(OutputFolder, "keys.json")), Is.True, "copy the spec into " + OutputFolder + " first");
            Assert.That(File.Exists(Path.Combine(OutputFolder, "host-sequences.json")), Is.True, "copy the spec into " + OutputFolder + " first");
            byte[] setupA = Tdv2200SpecGenerator.StateASetup();
            byte[] setupB = Tdv2200SpecGenerator.MakeStateBSetup(Path.Combine(s_scratch, "menu"), out string[] menuRows);
            string commit = Tdv2200SpecGenerator.RetroCoreCommit(PackageFolder(), out bool dirty);
            Tdv2200SpecGenerator.HeaderWriter header = MakeHeader(setupA, setupB, menuRows, commit, dirty);
            Tdv4580Keyboard keyboard = new Tdv4580Keyboard(Tdv2200TestRoms.Keyboard965313);
            Tdv2200SpecOutputs.WritePcKeymap(Path.Combine(OutputFolder, "pc-keymap.json"), keyboard, header, out int conflicts);
            Tdv2200SpecOutputs.WriteSpecMarkdown(OutputFolder);
            TestContext.Out.WriteLine("state B " + Tdv2200SpecGenerator.Hex(setupB) + ", conflicts decided " + conflicts);
        }

        /// <summary>
        /// The generator puts a key's ROM bytes on the keyboard line; a user presses a key. For the
        /// PC Tab key (4580 A49, tab right) both must reach the host as the same bytes, so the generator's way
        /// in measures what a key press does.
        /// </summary>
        [Test]
        public void GeneratorKeyPath_GivesWhatAKeyPressGives()
        {
            Tdv4580Keyboard keyboard = new Tdv4580Keyboard(Tdv2200TestRoms.Keyboard965313);
            Span<byte> codes = stackalloc byte[2];
            int position = Tdv4580Keyboard.PositionOf("A49");
            int n = keyboard.CodesFor(position, false, false, false, codes);
            Assert.That(n, Is.EqualTo(1), "A49 sends one byte plain");
            Tdv2200SpecGenerator.Measurement measured = Tdv2200SpecGenerator.MeasureKey(Tdv2200SpecGenerator.StateASetup(), false, codes.Slice(0, n).ToArray(), Path.Combine(s_scratch, "key"));

            TDV2200Machine machine = PlainBoot(out IMachineConsole line);
            List<byte> got = new List<byte>();
            line.OnByteOutput += got.Add;
            machine.KeyDown(HostKey.Tab);
            machine.KeyUp(HostKey.Tab);
            machine.Run(3_000_000);
            TestContext.Out.WriteLine("generator " + Tdv2200SpecGenerator.Hex(measured.HostBytes) + ", key press " + Tdv2200SpecGenerator.Hex(got.ToArray()));
            Assert.That(measured.HostBytes.Length, Is.GreaterThan(0));
            Assert.That(Tdv2200SpecGenerator.Hex(measured.HostBytes), Is.EqualTo(Tdv2200SpecGenerator.Hex(got.ToArray())));
        }

        /// <summary>
        /// The generator's host case (erase, send, read the cells) against the same bytes sent and
        /// read here by hand: the screen and the cursor must agree.
        /// </summary>
        [Test]
        public void GeneratorHostPath_GivesWhatAPlainSendGives()
        {
            byte[] bytes = { (byte)'A', (byte)'B', 0x0D, (byte)'Z' };
            Tdv2200SpecGenerator.Measurement measured = Tdv2200SpecGenerator.MeasureHost(Tdv2200SpecGenerator.StateASetup(), bytes, Path.Combine(s_scratch, "host"));

            TDV2200Machine machine = PlainBoot(out IMachineConsole line);
            byte[] all = { 0x19, (byte)'A', (byte)'B', 0x0D, (byte)'Z' };
            for (int i = 0; i < all.Length; i++)
            {
                Assert.That(line.TryWriteByte(all[i]), Is.True);
                machine.Run(50_000);
            }
            machine.Run(2_000_000);
            string row0 = machine.Display.GetRowText(0);
            TestContext.Out.WriteLine("generator " + Tdv2200SpecGenerator.CellsText(measured.Before, measured.After) + ", plain row 0 " + row0.TrimEnd('.', ' '));
            Assert.That(measured.After.Characters[0], Is.Not.EqualTo(measured.Before.Characters[0]), "the case wrote to the screen");
            for (int col = 0; col < 4; col++)
            {
                byte b = measured.After.Characters[col];
                Assert.That(b >= 0x20 && b < 0x7F ? (char)b : '.', Is.EqualTo(row0[col]), "column " + col);
            }
            Assert.That(measured.After.CursorRow, Is.EqualTo(0));
            Assert.That(measured.After.CursorColumn, Is.EqualTo(machine.Vtc.CursorCharacterAddress));
        }

        // This file is src/Machines/NorskData/RetroCore.Machines.TDV2200/tests/Tdv2200SpecTests.cs.
        private static string PackageFolder([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
            => Path.GetDirectoryName(Path.GetDirectoryName(sourceFile)!)!;

        private static Tdv2200SpecGenerator.HeaderWriter MakeHeader(byte[] setupA, byte[] setupB, string[] menuRows, string commit, bool dirty)
        {
            return (w, file) =>
            {
                w.WriteString("spec", "TDV 2200/9 S terminal");
                w.WriteString("file", file);
                w.WriteString("specVersion", Tdv2200SpecGenerator.SpecVersion);
                w.WriteString("generatedOn", DateTime.UtcNow.ToString("yyyy-MM-dd"));
                w.WriteString("generator", "RetroCore src/Machines/NorskData/RetroCore.Machines.TDV2200/tests/Tdv2200SpecTests.cs GenerateTheTdv2200Spec (pc-keymap.json and SPEC.md also by RegenerateTheTdv2200KeyMapAndSpecMarkdown)");
                w.WriteString("retroCoreCommit", commit);
                w.WriteBoolean("retroCoreHadUncommittedChanges", dirty);
                w.WriteString("firmware", "main board U93 965090-24 and U32 965094-24 (Rev. Lev. 24), keyboard ROM 965313, character ROM U63 965115, attribute PROM U55 961127; graphics board U61/U53 fitted");
                w.WriteStartObject("setupStates");
                w.WriteStartObject("A");
                w.WriteString("description", "factory set-up (Graphic Rendition Mode Attr., Extended Control Mode Off, Nationality Norwegian) with the Online switch on");
                w.WriteString("setupBytes", Tdv2200SpecGenerator.Hex(setupA));
                w.WriteString("source", "rom");
                w.WriteString("reference", "RetroCore TDV2200Machine.Tdv2115CompatibleParameters (the emulator's factory set-up until 2026-12-07) with byte 3 = 21h (Online), as every host-line test boots");
                w.WriteEndObject();
                w.WriteStartObject("B");
                w.WriteString("description", "state A with Graphic Rendition Mode SGR and Extended Control Mode On, set in the terminal's own set-up menu (Function Switches) and made permanent; the owner's chosen default for emulators");
                w.WriteString("setupBytes", Tdv2200SpecGenerator.Hex(setupB));
                w.WriteString("source", "firmware");
                w.WriteString("reference", "the bytes the firmware wrote to the set-up chip after Make Switches Permanent; menu rows then read: " + menuRows[0].Trim('.') + " / " + menuRows[1].Trim('.'));
                w.WriteEndObject();
                w.WriteEndObject();
            };
        }

        private static TDV2200Machine PlainBoot(out IMachineConsole line)
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = Path.Combine(s_scratch, "plain");
            machine.Cpu.ClockSpeed = 0;
            // State A, as the generator's cases boot: the older TDV 2115 compatible set-up.
            machine.Tdv2115Setup = true;
            machine.ProgramFactorySetupMemory();
            machine.Earom.ProgramPackedByte(3, 0x21);
            line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            Assert.That(machine.CharacterDevices.Attach(line.Name, new NoTransport(), "none"), Is.True);
            machine.Reset();
            machine.Run(Tdv2200SpecRig.BootInstructions);
            return machine;
        }

        private sealed class NoTransport : IConsoleTransport
        {
            public ConsoleTransportState State { get; set; } = ConsoleTransportState.Open;

            public string Name => "none";

            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }

            public void Attach(IMachineConsole console)
            {
            }

            public void Detach()
            {
                State = ConsoleTransportState.Closed;
            }
        }
    }
}
