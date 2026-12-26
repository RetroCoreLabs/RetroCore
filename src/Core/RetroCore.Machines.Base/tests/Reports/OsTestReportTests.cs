//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using RetroCore.Testing;

namespace RetroCore.Machines.Base.Tests.Reports
{
    /// <summary>
    /// Tests of the shared Markdown report of the OS/screen tests
    /// (<c>eng/test-helpers/OsTestReport.cs</c>): what the report says, that its links are
    /// relative to the report, that files from elsewhere are copied beside it, that a failed run
    /// is written with its reason, and what is read from a recording.
    /// </summary>
    /// <remarks>
    /// Every test works in its own folder under the temp folder, deleted afterwards; nothing is
    /// written to the user's RetroCore folder.
    /// </remarks>
    [TestFixture]
    public sealed class OsTestReportTests
    {
        // ── Fields ──

        private string _home = string.Empty;

        // ── Public methods ──

        /// <summary>
        /// Makes a fresh machine home folder for the test.
        /// </summary>
        [SetUp]
        public void MakeHome()
        {
            _home = Path.Combine(Path.GetTempPath(), "retrocore-report-test-" + Guid.NewGuid().ToString("N"), "Machines", "PCAT");
            Directory.CreateDirectory(_home);
        }

        /// <summary>
        /// Deletes the test's folder.
        /// </summary>
        [TearDown]
        public void DeleteHome()
        {
            OsTestReport.End();
            string top = Path.GetDirectoryName(Path.GetDirectoryName(_home)!)!;
            if (Directory.Exists(top))
            {
                Directory.Delete(top, true);
            }
        }

        /// <summary>
        /// The report carries the title, the outcome, the options, the media, each step and each
        /// measurement with its expected value and result.
        /// </summary>
        [Test]
        public void Report_HoldsTitleOptionsStepsAndMeasurements()
        {
            OsTestReport report = new OsTestReport(_home, "PCAT", "Boot_Dos", "PcAtDosTests");
            report.Option("Board", "486 AMI");
            report.Option("Cards", "Cirrus GD5428 | Sound Blaster 2.0");
            report.Media("boot floppy", "dos622.img");
            report.Step("DIR\\r", "the A:> prompt", null);
            report.Measure("lit pixels", "more than 1000", "512", false);
            report.Measure("screen size", "640x480", "640x480", true);
            report.ScreenText("last screen", "A:\\>DIR\n 2 file(s)");
            report.Finish(true, "the prompt came back");

            string md = report.Render();

            Assert.That(md, Does.Contain("### last screen\n\n```text\nA:\\>DIR\n 2 file(s)\n```\n"), "the screen text is shown as it is");
            Assert.That(md, Does.StartWith("# Boot_Dos - PASS\n"));
            Assert.That(md, Does.Contain("| Reason | the prompt came back |"));
            Assert.That(md, Does.Contain("| Machine | PCAT |"));
            Assert.That(md, Does.Contain("| Board | 486 AMI |"));
            Assert.That(md, Does.Contain("| Cards | Cirrus GD5428 \\| Sound Blaster 2.0 |"), "a bar in a cell is escaped");
            Assert.That(md, Does.Contain("| boot floppy | `dos622.img` |"));
            Assert.That(md, Does.Contain("| 1 | DIR\\r | the A:> prompt | - |"));
            Assert.That(md, Does.Contain("| lit pixels | more than 1000 | 512 | **FAIL** |"));
            Assert.That(md, Does.Contain("| screen size | 640x480 | 640x480 | pass |"));
        }

        /// <summary>
        /// Links are relative to the report's folder, with forward slashes, so the machine folder
        /// can be moved; a picture saved somewhere else (a temp run folder) is copied into the
        /// test's Screenshots folder and the link points at the copy.
        /// </summary>
        [Test]
        public void Links_AreRelative_AndOutsidePicturesAreCopied()
        {
            OsTestReport report = new OsTestReport(_home, "PCAT", "Win 3.11 \"Cirrus\"", "PcAtWin311CirrusTests");
            Assert.That(report.FileName, Is.EqualTo("Win-3.11--Cirrus"), "spaces and quotes are made safe");
            string inside = Path.Combine(report.EnsureScreenshotFolder(), "01-desktop.png");
            File.WriteAllBytes(inside, new byte[] { 1, 2, 3 });
            string outsideFolder = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(_home)!)!, "run");
            Directory.CreateDirectory(outsideFolder);
            string outside = Path.Combine(outsideFolder, "02 program manager.png");
            File.WriteAllBytes(outside, new byte[] { 4, 5, 6 });

            report.Step("Enter", "the desktop", inside);
            report.Picture(outside, "Program Manager");
            report.Finish(true, "ok");
            string md = report.Render();

            Assert.That(md, Does.Contain("[picture](<../Screenshots/Win-3.11--Cirrus/01-desktop.png>)"));
            Assert.That(md, Does.Contain("![Program Manager](<../Screenshots/Win-3.11--Cirrus/02 program manager.png>)"));
            Assert.That(File.Exists(Path.Combine(report.ScreenshotFolder, "02 program manager.png")), Is.True, "the outside picture was copied");
            Assert.That(md, Does.Not.Contain(Path.GetTempPath().Replace('\\', '/')), "no full path in a link");
        }

        /// <summary>
        /// A picture the test saved in its own run folder under the machine's Screenshots folder is
        /// linked where it is, not copied, and is not listed a second time as another file.
        /// </summary>
        [Test]
        public void PicturesUnderScreenshots_AreLinkedInPlace()
        {
            OsTestReport report = new OsTestReport(_home, "PCAT", "Win311_Sound", "PcAtWin311SoundBlasterTests");
            string own = Path.Combine(_home, "Screenshots", "win311-sound", "01-progman.png");
            Directory.CreateDirectory(Path.GetDirectoryName(own)!);
            File.WriteAllBytes(own, new byte[] { 1 });

            report.Step("Enter", "Program Manager", own);
            report.Finish(true, "ok");
            string md = report.Render();

            Assert.That(md, Does.Contain("[picture](<../Screenshots/win311-sound/01-progman.png>)"));
            Assert.That(Directory.Exists(report.ScreenshotFolder), Is.False, "nothing was copied");
            Assert.That(md, Does.Not.Contain("## Other files this run saved"), "the picture is not listed twice");
        }

        /// <summary>
        /// A film is copied into the Screenshots folder when the report is written, with its
        /// further parts; a log is copied beside the report.
        /// </summary>
        [Test]
        public void FilmsAndLogs_AreCopiedAndLinked()
        {
            OsTestReport report = new OsTestReport(_home, "PCAT", "Os2", "PcAtOs2Tests");
            string run = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(_home)!)!, "run");
            Directory.CreateDirectory(run);
            string steps = Path.Combine(run, "steps.gif");
            report.Film(steps, "slide show of the steps");
            // The film is finished only after it is named: the copy is made at Write.
            File.WriteAllBytes(steps, new byte[] { 0x47, 0x49, 0x46 });
            File.WriteAllBytes(Path.Combine(run, "steps-02.gif"), new byte[] { 0x47, 0x49, 0x46 });
            string log = Path.Combine(run, "dsp-ports.txt");
            File.WriteAllText(log, "port log");
            report.Log(log, "every DSP port access");
            report.Finish(true, "ok");

            report.Write();
            string md = File.ReadAllText(report.ReportPath);

            Assert.That(md, Does.Contain("[steps.gif](<../Screenshots/Os2/steps.gif>)"));
            Assert.That(md, Does.Contain("[steps-02.gif](<../Screenshots/Os2/steps-02.gif>)"));
            Assert.That(md, Does.Contain("[dsp-ports.txt](<Os2-files/dsp-ports.txt>): every DSP port access"));
            Assert.That(File.Exists(Path.Combine(report.ScreenshotFolder, "steps-02.gif")), Is.True);
            Assert.That(File.Exists(Path.Combine(report.FilesFolder, "dsp-ports.txt")), Is.True);
        }

        /// <summary>
        /// The attribute's end-of-test path writes the report of a FAILED test, with the failure
        /// message as the reason: the report is there exactly when it is needed most.
        /// </summary>
        [Test]
        public void AfterTest_WritesTheReportOfAFailedTest()
        {
            OsTestReport report = new OsTestReport(_home, "PCAT", "Boot_Red", "PcAtRedTests");
            report.Measure("prompt seen", "C:\\>", "nothing", false);
            OsTestReport.Begin(report);
            TestResult result = TestExecutionContext.CurrentContext.CurrentResult;
            result.SetResult(ResultState.Failure, "the prompt never came");
            try
            {
                new OsTestReportAttribute("PCAT").AfterTest(TestExecutionContext.CurrentContext.CurrentTest);
            }
            finally
            {
                // This test itself passes: put its own result back.
                result.SetResult(ResultState.Success);
            }

            Assert.That(OsTestReport.Current, Is.Null, "the report is ended");
            Assert.That(File.Exists(report.ReportPath), Is.True, "the report of the failed run was written");
            string md = File.ReadAllText(report.ReportPath);
            Assert.That(md, Does.StartWith("# Boot_Red - FAIL\n"));
            Assert.That(md, Does.Contain("| Reason | the prompt never came |"));
            Assert.That(md, Does.Contain("| prompt seen | C:\\> | nothing | **FAIL** |"));
        }

        /// <summary>
        /// A recording is copied into the Recordings folder and its rate, length and peak are read
        /// from the file: 22050 Hz, 16-bit mono, 11025 samples (0.5 s), loudest sample 16384 (50 %).
        /// </summary>
        [Test]
        public void Recording_IsMeasuredFromTheFile()
        {
            string run = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(_home)!)!, "run");
            Directory.CreateDirectory(run);
            string wav = Path.Combine(run, "chimes-RED.wav");
            short[] samples = new short[11025];
            samples[100] = 16384;
            samples[200] = -8000;
            WriteWav(wav, 22050, samples);
            OsTestReport report = new OsTestReport(_home, "PCAT", "Win311_Sb", "PcAtWin311SoundBlasterTests");

            report.Recording(wav, "CHIMES.WAV played by Windows", "differs from the source at sample 100");
            report.Finish(false, "the recording differs");
            string md = report.Render();

            Assert.That(md, Does.Contain("| [chimes-RED.wav](<../Recordings/chimes-RED.wav>) | CHIMES.WAV played by Windows | 22050 Hz, 16-bit, 1 ch | 0.500 s | 50.0 % of full scale | differs from the source at sample 100 |"));
            Assert.That(File.Exists(Path.Combine(report.RecordingsFolder, "chimes-RED.wav")), Is.True);
            WavFacts facts = WavFacts.Read(wav);
            Assert.That(facts.Frames, Is.EqualTo(11025));
        }

        /// <summary>
        /// A file the run saved into the machine's Screenshots folder on its own, without naming it
        /// to the report, is listed under "Other files this run saved".
        /// </summary>
        [Test]
        public void FilesSavedByTheRun_AreListedToo()
        {
            OsTestReport report = new OsTestReport(_home, "PCAT", "Minix", "PcAtMinixBootTests");
            string own = Path.Combine(_home, "Screenshots", "minix-boot", "login.png");
            Directory.CreateDirectory(Path.GetDirectoryName(own)!);
            File.WriteAllBytes(own, new byte[] { 1 });
            report.Finish(true, "ok");

            string md = report.Render();

            Assert.That(md, Does.Contain("- [Screenshots/minix-boot/login.png](<../Screenshots/minix-boot/login.png>)"));
        }

        /// <summary>
        /// A file saved straight after the report starts is listed, every time. Windows stamps a
        /// file's write time from a clock that moves in steps of several milliseconds, so a start
        /// time read from DateTime.UtcNow can be later than the stamp of a file written after it
        /// (FilesSavedByTheRun_AreListedToo failed that way once in a full run, 2026-11-23). The
        /// run is repeated so the race is met on demand, not by chance.
        /// </summary>
        [Test]
        public void AFileSavedStraightAfterTheStart_IsListed_EveryTime()
        {
            for (int i = 0; i < 300; i++)
            {
                string home = Path.Combine(_home, "run" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                string own = Path.Combine(home, "Screenshots", "boot", "shot.png");
                Directory.CreateDirectory(Path.GetDirectoryName(own)!);
                OsTestReport report = new OsTestReport(home, "PCAT", "Boot", "PcAtBootTests");
                File.WriteAllBytes(own, new byte[] { 1 });
                report.Finish(true, "ok");

                Assert.That(report.Render(), Does.Contain("Screenshots/boot/shot.png"), "run " + i);
            }
        }

        // ── Private methods ──

        // Writes a 16-bit mono PCM .wav.
        private static void WriteWav(string path, int rate, short[] samples)
        {
            using FileStream f = File.Create(path);
            using BinaryWriter w = new BinaryWriter(f);
            w.Write(new[] { 'R', 'I', 'F', 'F' });
            w.Write(36 + samples.Length * 2);
            w.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(rate);
            w.Write(rate * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write(new[] { 'd', 'a', 't', 'a' });
            w.Write(samples.Length * 2);
            for (int i = 0; i < samples.Length; i++)
            {
                w.Write(samples[i]);
            }
        }
    }
}
