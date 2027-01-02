//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using RetroCore.Machines.ZXSpectrum.Rom;
using RetroCore.Machines.ZXSpectrum.Tape;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The tape with the real ROM: <c>LOAD ""</c> typed on the emulated keyboard loads a <c>.tzx</c> and a
    /// <c>.pzx</c>, the 128 loads from its menu, and <c>SAVE</c> writes a new <c>.tap</c> file that loads back.
    /// The tests with a ROM are left out cleanly when the ROM files are not there.
    /// </summary>
    [TestFixture]
    public sealed class ZXSpectrumTapeLoadSaveTests
    {
        // The BASIC program "10 REM" as it lies in memory: line number 10 (high byte first), length 2, REM, ENTER.
        private static readonly byte[] s_program = { 0x00, 0x0A, 0x02, 0x00, 0xEA, 0x0D };

        /// <summary>
        /// A <c>.tzx</c> with a text block, the header as a standard block (ID 10) and the program as a pure tone,
        /// a pulse sequence and a pure data block (ID 12, 13, 14) loads with <c>LOAD ""</c>.
        /// </summary>
        [Test]
        [Timeout(180_000)]
        public void RomLoad_Tzx_LoadsBasicProgram()
        {
            Need48KRom();
            byte[] header = TapFile.MakeBlock(0x00, ProgramHeader());
            byte[] data = TapFile.MakeBlock(0xFF, s_program);
            byte[] tzx = Join(
                System.Text.Encoding.ASCII.GetBytes("ZXTape!"), new byte[] { 0x1A, 1, 20 },
                new byte[] { 0x30, 4, (byte)'t', (byte)'e', (byte)'s', (byte)'t' },
                new byte[] { 0x10 }, Word(1000), Word(header.Length), header,
                new byte[] { 0x12 }, Word(2168), Word(3223),
                new byte[] { 0x13, 2 }, Word(667), Word(735),
                new byte[] { 0x14 }, Word(855), Word(1710), new byte[] { 8 }, Word(1000), new byte[] { (byte)data.Length, 0, 0 }, data);

            ZXSpectrumMachine m = Boot48K();
            TypeLoad(m);
            Assert.That(m.PutTapeIn("test.tzx", tzx, play: true, out string problem), Is.True, problem);
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            PlayToTheEnd(m);

            AssertProgramLoaded(m);
        }

        /// <summary>
        /// A <c>.pzx</c> with PULS, DATA and PAUS blocks as the description gives them for the ROM's own blocks loads
        /// with <c>LOAD ""</c>.
        /// </summary>
        [Test]
        [Timeout(180_000)]
        public void RomLoad_Pzx_LoadsBasicProgram()
        {
            Need48KRom();
            byte[] header = TapFile.MakeBlock(0x00, ProgramHeader());
            byte[] data = TapFile.MakeBlock(0xFF, s_program);
            byte[] pzx = Join(
                PzxBlock("PZXT", new byte[] { 1, 0 }),
                PzxBlock("PULS", Word(0x8000 + 8063), Word(2168), Word(667), Word(735)),
                PzxData(header),
                PzxBlock("PAUS", DoubleWord(3_500_000)),
                PzxBlock("PULS", Word(0x8000 + 3223), Word(2168), Word(667), Word(735)),
                PzxData(data),
                PzxBlock("PAUS", DoubleWord(3_500_000)));

            ZXSpectrumMachine m = Boot48K();
            TypeLoad(m);
            Assert.That(m.PutTapeIn("test.pzx", pzx, play: true, out string problem), Is.True, problem);
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            PlayToTheEnd(m);

            AssertProgramLoaded(m);
        }

        /// <summary>
        /// The text <c>j""</c> and ENTER sent to the keyboard as typed characters - what <c>kb.type j""\r</c> and pasting
        /// send - is <c>LOAD ""</c>, and loads a <c>.tap</c>.
        /// </summary>
        [Test]
        [Timeout(180_000)]
        public void RomLoad_Tap_WithTypedCharacters()
        {
            Need48KRom();
            ZXSpectrumMachine m = Boot48K();
            IMatrixKeyboardMachine keyboard = m;

            keyboard.QueueChar('j');
            keyboard.QueueChar('"');
            keyboard.QueueChar('"');
            for (int i = 0; i < 2000 && m.Keyboard.QueuedCount > 0; i++) m.Run(10_000);
            for (int i = 0; i < 20; i++) m.Run(20_000);
            Assert.That(string.Join("\n", m.ReadScreenText()), Does.Contain("LOAD \"\""));

            keyboard.QueueChar('\r');
            for (int i = 0; i < 2000 && m.Keyboard.QueuedCount > 0; i++) m.Run(10_000);
            Assert.That(m.PutTapeIn("test.tap", ProgramTap(), play: true, out string problem), Is.True, problem);
            PlayToTheEnd(m);

            AssertProgramLoaded(m);
        }

        /// <summary>
        /// <c>LOAD ""CODE</c>: after <c>LOAD ""</c>, CAPS SHIFT and SYMBOL SHIFT together give the E cursor, and I is
        /// then the word CODE.
        /// </summary>
        [Test]
        [Timeout(120_000)]
        public void LoadCode_IsTypedWithExtendedModeAndI()
        {
            Need48KRom();
            ZXSpectrumMachine m = Boot48K();
            TypeLoad(m);

            m.Keyboard.KeyDown(HostKey.LeftShift);    // CAPS SHIFT
            m.Keyboard.KeyDown(HostKey.RightShift);   // SYMBOL SHIFT
            ZXTestKeys.RunFrames(m, 3);
            m.Keyboard.KeyUp(HostKey.RightShift);
            m.Keyboard.KeyUp(HostKey.LeftShift);
            ZXTestKeys.RunFrames(m, 14);
            ZXTestKeys.Key(m, HostKey.I, sym: false);

            Assert.That(string.Join("\n", m.ReadScreenText()), Does.Contain("LOAD \"\"CODE"));
        }

        /// <summary>
        /// On the 128, ENTER on "Tape Loader" - the line the menu starts on - loads the tape.
        /// </summary>
        [Test]
        [Timeout(180_000)]
        public void Spectrum128_TapeLoader_LoadsBasicProgram()
        {
            if (!ZXSpectrumRoms.Has128kRoms || !ZXSpectrumRoms.Has128kRom1)
            {
                Assert.Ignore("128 ROMs (128-0.rom + 128-1.rom) not present in ROOT/Machines/ZXSpectrum/ROMs.");
            }

            ZXSpectrumMachine m = new ZXSpectrumMachine("128k");
            m.Reset();
            for (int i = 0; i < 24; i++) m.Run(250_000);   // the menu, with the bar on "Tape Loader"

            m.Keyboard.KeyDown(HostKey.Return);
            for (int i = 0; i < 4; i++) m.Run(70_000);
            m.Keyboard.KeyUp(HostKey.Return);
            for (int i = 0; i < 8; i++) m.Run(70_000);

            Assert.That(m.PutTapeIn("test.tap", ProgramTap(), play: true, out string problem), Is.True, problem);
            PlayToTheEnd(m);

            AssertProgramLoaded(m);
        }

        /// <summary>
        /// On the +2, ENTER on "Tape Loader" - the line the menu starts on - loads the tape: "The option 'Tape
        /// Loader' from the opening menu has the same action as LOAD "", and is much quicker to use - simply switch on
        /// the +2 and press [ENTER]" ("ZX Spectrum +2" manual, Amstrad 1986, page 128).
        /// </summary>
        [Test]
        [Timeout(180_000)]
        public void SpectrumPlus2_TapeLoader_LoadsBasicProgram()
        {
            if (!ZXSpectrumRoms.HasPlus2Roms)
            {
                Assert.Ignore("+2 ROMs (plus2-0.rom + plus2-1.rom) not present in ROOT/Machines/ZXSpectrum/ROMs.");
            }

            ZXSpectrumMachine m = new ZXSpectrumMachine("+2");
            m.Reset();
            for (int i = 0; i < 24; i++) m.Run(250_000);   // the menu, with the bar on "Tape Loader"

            m.Keyboard.KeyDown(HostKey.Return);
            for (int i = 0; i < 4; i++) m.Run(70_000);
            m.Keyboard.KeyUp(HostKey.Return);
            for (int i = 0; i < 8; i++) m.Run(70_000);

            Assert.That(m.PutTapeIn("test.tap", ProgramTap(), play: true, out string problem), Is.True, problem);
            PlayToTheEnd(m);

            AssertProgramLoaded(m);
        }

        /// <summary>
        /// The 16K loads a tape with <c>LOAD ""</c> as the 48K does.
        /// </summary>
        [Test]
        [Timeout(180_000)]
        public void Spectrum16K_RomLoad_LoadsBasicProgram()
        {
            Need48KRom();
            ZXSpectrumMachine m = new ZXSpectrumMachine("16k");
            m.Reset();
            for (int i = 0; i < 40; i++) m.Run(250_000);   // to the copyright line and the K cursor
            TypeLoad(m);
            Assert.That(m.PutTapeIn("test.tap", ProgramTap(), play: true, out string problem), Is.True, problem);
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            PlayToTheEnd(m);

            AssertProgramLoaded(m);
        }

        /// <summary>
        /// The cassette row of the storage window and the tape slot are there on the 16K and on the +2, and the deck
        /// counts its time in the clock of the machine.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="clock">
        /// T-states a second.
        /// </param>
        [TestCase("16k", 3_500_000)]
        [TestCase("+2", 3_546_900)]
        public void TheDeck_IsThereOnThe16KAndThePlus2(string model, int clock)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine(model);
            MachineBase machine = m;

            Assert.That(machine.GetStorageSlots()[0].SlotId, Is.EqualTo(ZXSpectrumMachine.TapeSlotId));
            Assert.That(((RetroCore.Abstractions.Storage.ITapeDeckMachine)m).GetTapeTransport(ZXSpectrumMachine.TapeSlotId, 0), Is.SameAs(m.TapeDeck));
            Assert.That(m.TapeDeck.TStatesPerSecond, Is.EqualTo(clock));
            Assert.That(m.PutTapeIn("test.tap", ProgramTap(), play: true, out string problem), Is.True, problem);
            Assert.That(m.HasTape, Is.True);
            Assert.That(m.TapeDeck.IsPlaying, Is.True);

            // The tape reaches the EAR input of the ULA: bit 6 of port $FE changes while the pilot tone plays.
            int changes = 0;
            int last = m.Bus.ReadIO(0x7FFE) & 0x40;
            m.Bus.WriteMemory(0x6000, 0x18);   // JR to itself
            m.Bus.WriteMemory(0x6001, 0xFE);
            m.Z80.Registers.PC = 0x6000;
            for (int i = 0; i < 2000; i++)
            {
                m.Run(20);
                int now = m.Bus.ReadIO(0x7FFE) & 0x40;
                if (now != last) changes++;
                last = now;
            }
            Assert.That(changes, Is.GreaterThan(10), "the pilot tone is on the EAR input");
        }

        /// <summary>
        /// <c>SAVE "a"</c> typed on the keyboard writes the header and the program as two blocks to a new file
        /// saved-001.tap, and that file loads back into a second machine with <c>LOAD ""</c>.
        /// </summary>
        [Test]
        [Timeout(300_000)]
        public void Save_WritesANewTapFile_ThatLoadsBack()
        {
            Need48KRom();
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreZxTapeSave-" + Guid.NewGuid().ToString("N"));
            try
            {
                ZXSpectrumMachine m = Boot48K();
                m.SavedTapeFolder = folder;

                // 10 REM, ENTER: E after a line number is the keyword REM.
                ZXTestKeys.Key(m, HostKey.D1, sym: false);
                ZXTestKeys.Key(m, HostKey.D0, sym: false);
                ZXTestKeys.Key(m, HostKey.E, sym: false);
                ZXTestKeys.Key(m, HostKey.Return, sym: false);

                // SAVE "a", ENTER: S is the keyword SAVE. The ROM then asks for a key; ENTER is one.
                ZXTestKeys.Key(m, HostKey.S, sym: false);
                ZXTestKeys.Key(m, HostKey.P, sym: true);
                ZXTestKeys.Key(m, HostKey.A, sym: false);
                ZXTestKeys.Key(m, HostKey.P, sym: true);
                ZXTestKeys.Key(m, HostKey.Return, sym: false);
                Assert.That(string.Join("\n", m.ReadScreenText()), Does.Contain("Start tape, then press any key"));
                Assert.That(m.SavedTapeFile, Is.Null, "nothing is written before the ROM sends");
                ZXTestKeys.Key(m, HostKey.Return, sym: false);

                // Header and program with their pilot tones take about nine seconds of the Spectrum's time.
                int wanted = 2 + 19 + 2 + s_program.Length + 2;
                for (int i = 0; i < 2000 && (m.SavedTapeFile == null || new FileInfo(m.SavedTapeFile).Length < wanted); i++) m.Run(50_000);

                Assert.That(m.SavedTapeFile, Is.EqualTo(Path.Combine(folder, "saved-001.tap")));
                Assert.That(((RetroCore.Abstractions.Storage.ITapeTransport)m.TapeDeck).Note, Does.Contain(m.SavedTapeFile!),
                    "the cassette row says which file the recording went to");
                byte[][] blocks = TapFile.ReadBlocks(File.ReadAllBytes(m.SavedTapeFile!));
                Assert.That(blocks.Length, Is.EqualTo(2), "header and program");
                Assert.That(blocks[0].Length, Is.EqualTo(19));
                Assert.That(blocks[0][0], Is.EqualTo(0x00), "flag of a header");
                Assert.That(blocks[0][1], Is.EqualTo(0x00), "type 0: a BASIC program");
                Assert.That(blocks[0][2], Is.EqualTo((byte)'a'), "the name");
                Assert.That(blocks[0][12] | (blocks[0][13] << 8), Is.EqualTo(s_program.Length), "length of the program");
                Assert.That(TapFile.HasGoodChecksum(blocks[0]), Is.True);
                Assert.That(blocks[1], Is.EqualTo(TapFile.MakeBlock(0xFF, s_program)));

                // A second machine saves to the next free name: the first file is never written to again.
                ZXSpectrumMachine second = Boot48K();
                TypeLoad(second);
                Assert.That(second.PutTapeFileIn(m.SavedTapeFile!, out string problem), Is.True, problem);
                ZXTestKeys.Key(second, HostKey.Return, sym: false);
                PlayToTheEnd(second);
                AssertProgramLoaded(second);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
        }

        /// <summary>
        /// Sound on the tape output that is no saved block - a game that clicks the MIC bit, the loudspeaker bit
        /// alone - writes no file.
        /// </summary>
        [Test]
        public void SoundOnTheTapeOutput_WritesNoFile()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreZxTapeSave-" + Guid.NewGuid().ToString("N"));
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            m.SavedTapeFolder = folder;
            m.Reset();

            for (int i = 0; i < 4000; i++)
            {
                // Bit 3 is the tape output, bit 4 the loudspeaker.
                m.Bus.WriteIO(0xFE, (byte)((i & 1) != 0 ? 0x08 : 0x00));
                m.Run(40 + (i % 7));
                m.Bus.WriteIO(0xFE, (byte)((i & 2) != 0 ? 0x18 : 0x08));
                m.Run(25);
            }
            for (int i = 0; i < 20; i++) m.Run(20_000);

            Assert.That(m.SavedTapeFile, Is.Null);
            Assert.That(Directory.Exists(folder), Is.False, "not even the folder is made");
        }

        /// <summary>
        /// A tape file opened the way a dropped file or <c>machine.load</c> opens it goes in the deck and plays; one
        /// that cannot be read is refused with the reason, and the tape that was in stays in.
        /// </summary>
        [Test]
        public void OpenedTapeFiles_GoInTheDeck_AndBadOnesSayWhy()
        {
            string good = Path.Combine(Path.GetTempPath(), "RetroCoreZxTape-" + Guid.NewGuid().ToString("N") + ".tzx");
            string bad = Path.Combine(Path.GetTempPath(), "RetroCoreZxTape-" + Guid.NewGuid().ToString("N") + ".pzx");
            File.WriteAllBytes(good, Join(System.Text.Encoding.ASCII.GetBytes("ZXTape!"), new byte[] { 0x1A, 1, 20, 0x12 }, Word(2168), Word(100)));
            File.WriteAllBytes(bad, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 });
            try
            {
                ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
                MachineBase machine = m;

                Assert.That(machine.TryLoadFile(good), Is.True);
                Assert.That(m.HasTape, Is.True);
                Assert.That(m.TapeName, Is.EqualTo(Path.GetFileName(good)));
                Assert.That(m.TapeDeck.IsPlaying, Is.True);
                Assert.That(machine.IsMounted(ZXSpectrumMachine.TapeSlotId, 0), Is.True, "the storage slot shows the tape");

                InvalidDataException? ex = Assert.Throws<InvalidDataException>(() => machine.TryLoadFile(bad));
                Assert.That(ex!.Message, Does.Contain("PZXT"));
                Assert.That(((IProgramLoadable)m).TryLoadProgramFile(bad, false, out string problem), Is.False);
                Assert.That(problem, Does.Contain("PZXT"));
                Assert.That(machine.MountFile(ZXSpectrumMachine.TapeSlotId, 0, bad, false, null), Is.False);
                Assert.That(m.TapeName, Is.EqualTo(Path.GetFileName(good)), "the tape that was in is still in");

                Assert.That(machine.TryLoadFile(Path.ChangeExtension(good, ".txt")), Is.False, "a file of another kind is not for this machine");

                m.StopTape();
                Assert.That(m.TapeDeck.IsPlaying, Is.False);
                m.RewindTape();
                Assert.That(m.TapeDeck.IsPlaying, Is.True, "rewind plays from the start");
                Assert.That(m.TapeDeck.Position, Is.EqualTo(0));
                Assert.That(m.TakeTapeOut(), Is.True);
                Assert.That(m.HasTape, Is.False);
            }
            finally
            {
                File.Delete(good);
                File.Delete(bad);
            }
        }

        /// <summary>
        /// A tape of Ronny's own, named in the environment variable RETROCORE_ZX_TAPE, loads with <c>LOAD ""</c> on the
        /// machine named in RETROCORE_ZX_MODEL (48k when not set). The screen after the tape has played is printed.
        /// Run by hand only.
        /// </summary>
        [Test]
        [Explicit("Needs a tape file named in the environment variable RETROCORE_ZX_TAPE.")]
        public void OwnTape_Loads()
        {
            string? path = Environment.GetEnvironmentVariable("RETROCORE_ZX_TAPE");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) Assert.Ignore("RETROCORE_ZX_TAPE names no file.");
            string model = Environment.GetEnvironmentVariable("RETROCORE_ZX_MODEL") ?? "48k";

            ZXSpectrumMachine m = new ZXSpectrumMachine(model);
            m.Reset();
            for (int i = 0; i < 40; i++) m.Run(250_000);
            if (model == "128k")
            {
                ZXTestKeys.Key(m, HostKey.Return, sym: false);
            }
            else
            {
                TypeLoad(m);
            }
            Assert.That(m.PutTapeFileIn(path!, out string problem), Is.True, problem);
            if (model != "128k") ZXTestKeys.Key(m, HostKey.Return, sym: false);

            for (int i = 0; i < 20_000 && m.TapeDeck.IsPlaying; i++) m.Run(50_000);
            for (int i = 0; i < 20; i++) m.Run(100_000);
            TestContext.Out.WriteLine("tape: " + m.TapeDeck.StopCause + " at block " + m.TapeDeck.Position + " of " + m.TapeDeck.BlockCount);
            TestContext.Out.WriteLine(string.Join("\n", m.ReadScreenText()));
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        private static void Need48KRom()
        {
            if (!ZXSpectrumRoms.Has48kRom) Assert.Ignore("48.rom not present in ROOT/Machines/ZXSpectrum/ROMs.");
        }

        private static ZXSpectrumMachine Boot48K()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            m.Reset();
            for (int i = 0; i < 40; i++) m.Run(250_000);   // to the copyright line and the K cursor
            return m;
        }

        // LOAD "" without the ENTER: J is the keyword LOAD, SYMBOL SHIFT and P is the quote mark.
        private static void TypeLoad(ZXSpectrumMachine m)
        {
            ZXTestKeys.Key(m, HostKey.J, sym: false);
            ZXTestKeys.Key(m, HostKey.P, sym: true);
            ZXTestKeys.Key(m, HostKey.P, sym: true);
        }

        private static void PlayToTheEnd(ZXSpectrumMachine m)
        {
            for (int i = 0; i < 4000 && m.TapeDeck.IsPlaying; i++) m.Run(20_000);
            Assert.That(m.TapeDeck.StopCause, Is.EqualTo(TapeStopCause.EndOfTape), "the tape played to its end");
            for (int i = 0; i < 20; i++) m.Run(100_000);
        }

        // The program is in memory: PROG ($5C53) to VARS ($5C4B) holds its six bytes.
        private static void AssertProgramLoaded(ZXSpectrumMachine m)
        {
            int prog = m.Bus.ReadMemory(0x5C53) | (m.Bus.ReadMemory(0x5C54) << 8);
            int vars = m.Bus.ReadMemory(0x5C4B) | (m.Bus.ReadMemory(0x5C4C) << 8);
            string screen = string.Join("\n", m.ReadScreenText());
            Assert.That(vars - prog, Is.EqualTo(s_program.Length), "PROG=$" + prog.ToString("X4") + " VARS=$" + vars.ToString("X4") + "\n" + screen);
            for (int i = 0; i < s_program.Length; i++)
            {
                Assert.That(m.Bus.ReadMemory((uint)(prog + i)), Is.EqualTo(s_program[i]), "program byte " + i);
            }
        }

        // The 17 bytes of a tape header for the program: type 0, the name, its length, no line to start at, its length
        // without variables.
        private static byte[] ProgramHeader()
        {
            byte[] header = new byte[17];
            header[0] = 0x00;
            for (int i = 1; i <= 10; i++) header[i] = (byte)' ';
            header[11] = (byte)s_program.Length;
            header[13] = 0x00; header[14] = 0x80;
            header[15] = (byte)s_program.Length;
            return header;
        }

        private static byte[] ProgramTap()
        {
            return TapFile.Write(new[] { TapFile.MakeBlock(0x00, ProgramHeader()), TapFile.MakeBlock(0xFF, s_program) });
        }

        // A PZX DATA block as the description gives it for the ROM: the first pulse high, a tail of 945, two pulses
        // of 855 for a 0 and two of 1710 for a 1.
        private static byte[] PzxData(byte[] bytes)
        {
            return PzxBlock(
                "DATA", DoubleWord(unchecked((int)0x80000000) + (bytes.Length * 8)), Word(945), new byte[] { 2, 2 }, Word(855), Word(855),
                Word(1710), Word(1710), bytes);
        }

        private static byte[] PzxBlock(string tag, params byte[][] fields)
        {
            byte[] body = Join(fields);
            return Join(System.Text.Encoding.ASCII.GetBytes(tag), DoubleWord(body.Length), body);
        }

        private static byte[] Word(int value) => new[] { (byte)value, (byte)(value >> 8) };

        private static byte[] DoubleWord(int value) => new[] { (byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24) };

        private static byte[] Join(params byte[][] parts)
        {
            int length = 0;
            for (int i = 0; i < parts.Length; i++) length += parts[i].Length;
            byte[] all = new byte[length];
            int at = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i].CopyTo(all, at);
                at += parts[i].Length;
            }
            return all;
        }
    }
}
