//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The Markdown report every long OS/screen test writes (Ronny, 2026-11-20).
//
// This file is compiled into a test project that sets <UseOsTestReport>true</UseOsTestReport>
// in its .csproj (see eng/build/tests.Directory.Build.props), so there is one copy of the
// code for every machine. The project puts one line in any of its test files:
//
//     [assembly: RetroCore.Testing.OsTestReport(typeof(SomeMachine))]
//
// and from then on every [Explicit] test in that assembly writes
// RetroCoreTestReports\<machine>\Reports\<test name>.md in the computer's temporary folder
// (OsTestReport.FolderFor), overwritten each run,
// whether the test passes or fails. A test adds its own steps, measurements, pictures, films,
// recordings and logs through OsTestReport.Current (null when no report is being written, so
// every call is written as OsTestReport.Current?.Step(...)).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Imaging;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using NUnit.Framework.Interfaces;

namespace RetroCore.Testing
{
    /// <summary>
    /// Makes every <c>[Explicit]</c> test it covers write a Markdown report,
    /// <c>Reports\&lt;test name&gt;.md</c> in <see cref="OsTestReport.FolderFor(string)"/>, at the end of the test,
    /// passed or failed.
    /// </summary>
    /// <remarks>
    /// <para>Put it on the assembly (<c>[assembly: OsTestReport(typeof(SomeMachine))]</c>), on a
    /// fixture or on one test. Short unit tests (not <c>[Explicit]</c>) are left alone.</para>
    /// <para>The report is written in <see cref="AfterTest"/>, which NUnit calls after the test and
    /// its tear-down whatever the outcome, so a failed run is reported with the failure message
    /// as the reason.</para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    internal sealed class OsTestReportAttribute : Attribute, ITestAction
    {
        // ── Fields ──

        private readonly string _machineFolder;

        // Reports whose test ended without AfterTest writing them, by the test's full name. Under
        // Avalonia's [AvaloniaTest] the per-test AfterTest runs only when the test method returns:
        // a failing test never reaches it, and a passing one reaches it before its result is set
        // (Avalonia.Headless.NUnit 11.3, AvaloniaTestMethodCommand.ExecuteTestMethod has no
        // try/finally round the call). These are written when the fixture ends, from the results
        // NUnit then holds for its tests.
        private static readonly List<KeyValuePair<string, OsTestReport>> s_unwritten = new List<KeyValuePair<string, OsTestReport>>();

        // ── Constructors ──

        /// <summary>
        /// Initializes a new instance of the <see cref="OsTestReportAttribute"/> class for the
        /// machine the reports are about.
        /// </summary>
        /// <param name="machineType">
        /// A machine class; its folder name (<see cref="RetroCorePaths.GetMachineFolderName(Type)"/>)
        /// names the folder the reports go to.
        /// </param>
        public OsTestReportAttribute(Type machineType)
        {
            _machineFolder = RetroCorePaths.GetMachineFolderName(machineType);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="OsTestReportAttribute"/> class for a
        /// machine folder given by name.
        /// </summary>
        /// <param name="machineFolder">
        /// The machine's folder name, such as <c>PCAT</c>.
        /// </param>
        public OsTestReportAttribute(string machineFolder)
        {
            _machineFolder = machineFolder;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the targets: each test on its own, and each suite, whose end writes the reports
        /// its tests' own ends could not (see <c>s_unwritten</c>).
        /// </summary>
        public ActionTargets Targets => ActionTargets.Test | ActionTargets.Suite;

        // ── Public methods ──

        /// <summary>
        /// Starts the report of an <c>[Explicit]</c> test.
        /// </summary>
        /// <param name="test">
        /// The test about to run.
        /// </param>
        public void BeforeTest(ITest test)
        {
            if (test.IsSuite || !IsExplicit(test))
            {
                return;
            }
            string home = OsTestReport.FolderFor(_machineFolder);
            string fixture = test.ClassName ?? string.Empty;
            int dot = fixture.LastIndexOf('.');
            if (dot >= 0)
            {
                fixture = fixture.Substring(dot + 1);
            }
            OsTestReport report = new OsTestReport(home, _machineFolder, test.Name, fixture);
            report.Option("Test", test.FullName);
            object?[] arguments = test.Arguments;
            for (int i = 0; i < arguments.Length; i++)
            {
                report.Option("Argument " + (i + 1).ToString(CultureInfo.InvariantCulture), Convert.ToString(arguments[i], CultureInfo.InvariantCulture) ?? "null");
            }
            OsTestReport.Begin(report);
            s_unwritten.Add(new KeyValuePair<string, OsTestReport>(test.FullName, report));
        }

        /// <summary>
        /// Writes the report with the test's outcome.
        /// </summary>
        /// <param name="test">
        /// The test that has run.
        /// </param>
        public void AfterTest(ITest test)
        {
            if (test.IsSuite)
            {
                WriteUnwritten();
                return;
            }
            OsTestReport? report = OsTestReport.Current;
            if (report == null)
            {
                return;
            }
            try
            {
                TestContext.ResultAdapter result = TestContext.CurrentContext.Result;
                if (result.Outcome.Status == TestStatus.Inconclusive && string.IsNullOrEmpty(result.Message))
                {
                    // No outcome yet (the [AvaloniaTest] case): the fixture's end writes it.
                    return;
                }
                Forget(report);
                bool passed = result.Outcome.Status == TestStatus.Passed;
                string reason = result.Message ?? string.Empty;
                if (reason.Length == 0)
                {
                    reason = passed ? "Every check passed." : "Outcome: " + result.Outcome;
                }
                report.Finish(passed, reason);
                report.Write();
                TestContext.Progress.WriteLine("report " + report.ReportPath);
            }
            finally
            {
                OsTestReport.End();
            }
        }

        // ── Private methods ──

        // Writes every report still waiting, with the outcome NUnit recorded for its test in the
        // suite now ending (its result's children, searched to any depth).
        private static void WriteUnwritten()
        {
            if (s_unwritten.Count == 0)
            {
                return;
            }
            NUnit.Framework.Internal.TestResult? suite = NUnit.Framework.Internal.TestExecutionContext.CurrentContext.CurrentResult;
            for (int i = s_unwritten.Count - 1; i >= 0; i--)
            {
                ITestResult? found = suite == null ? null : Find(suite, s_unwritten[i].Key);
                if (found == null)
                {
                    continue;
                }
                OsTestReport report = s_unwritten[i].Value;
                s_unwritten.RemoveAt(i);
                bool passed = found.ResultState.Status == TestStatus.Passed;
                string reason = found.Message ?? string.Empty;
                if (reason.Length == 0)
                {
                    reason = passed ? "Every check passed." : "Outcome: " + found.ResultState;
                }
                report.Finish(passed, reason);
                report.Write();
                TestContext.Progress.WriteLine("report " + report.ReportPath);
                if (ReferenceEquals(OsTestReport.Current, report))
                {
                    OsTestReport.End();
                }
            }
        }

        // The result of the test with this full name under a suite's result, or null.
        private static ITestResult? Find(ITestResult result, string fullName)
        {
            if (!result.Test.IsSuite && string.Equals(result.Test.FullName, fullName, StringComparison.Ordinal))
            {
                return result;
            }
            IList<ITestResult> children = new List<ITestResult>(result.Children);
            for (int i = 0; i < children.Count; i++)
            {
                ITestResult? found = Find(children[i], fullName);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        // Takes a report off the waiting list once its own test end has written it.
        private static void Forget(OsTestReport report)
        {
            for (int i = s_unwritten.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(s_unwritten[i].Value, report))
                {
                    s_unwritten.RemoveAt(i);
                }
            }
        }

        // True when the test or one of its fixtures is marked [Explicit].
        private static bool IsExplicit(ITest test)
        {
            ITest? t = test;
            while (t != null)
            {
                if (t.RunState == RunState.Explicit)
                {
                    return true;
                }
                t = t.Parent;
            }
            return false;
        }
    }

    /// <summary>
    /// The Markdown report of one OS/screen test run: what was set up, each step with what was sent
    /// and seen, every measurement with its expected value, the outcome with its reason, and links
    /// to the pictures, films, recordings and logs of the run.
    /// </summary>
    /// <remarks>
    /// <para>Layout under the machine's report folder (<see cref="FolderFor(string)"/>):
    /// <c>Reports\&lt;test&gt;.md</c> (the report), <c>Reports\&lt;test&gt;-files\</c> (logs copied
    /// next to it), <c>Screenshots\&lt;test&gt;\</c> (pictures and GIF films; files from elsewhere,
    /// such as a temp run folder, are copied here so they survive), <c>Recordings\</c> (sound).
    /// Every link is relative to the report, so the machine folder can be moved.</para>
    /// <para>Files that the run wrote into the machine's <c>Screenshots</c> or <c>Recordings</c>
    /// folders after it started, and that the test did not name itself, are listed too, so a test
    /// that saves pictures on its own still links them.</para>
    /// </remarks>
    internal sealed class OsTestReport
    {
        // ── Fields ──

        // The report being written for the test running now, or null.
        private static OsTestReport? s_current;

        private readonly string _machineFolder;
        private readonly string _testName;
        private readonly string _fixture;
        private readonly List<KeyValuePair<string, string>> _options = new List<KeyValuePair<string, string>>();
        private readonly List<KeyValuePair<string, string>> _media = new List<KeyValuePair<string, string>>();
        private readonly List<ReportStep> _steps = new List<ReportStep>();
        private readonly List<ReportMeasurement> _measurements = new List<ReportMeasurement>();
        private readonly List<ReportFile> _pictures = new List<ReportFile>();
        private readonly List<ReportFile> _films = new List<ReportFile>();
        private readonly List<ReportRecording> _recordings = new List<ReportRecording>();
        private readonly List<ReportFile> _logs = new List<ReportFile>();
        private readonly List<string> _notes = new List<string>();
        // The originals of the files copied into the report's folders.
        private readonly List<string> _copiedFrom = new List<string>();
        private readonly List<KeyValuePair<string, string>> _screens = new List<KeyValuePair<string, string>>();
        // The number of the last screen picture saved with SaveScreen.
        private int _screenNumber;
        // Kept apart from Started so the scan of new files compares UTC to UTC.
        private readonly DateTime _startedUtc;
        private bool _finished;
        private bool _passed;
        private string _reason = string.Empty;

        // ── Constructors ──

        /// <summary>
        /// Initializes a new instance of the <see cref="OsTestReport"/> class.
        /// </summary>
        /// <param name="machineHome">
        /// The machine's report folder, <see cref="FolderFor(string)"/>; the <c>Reports</c>,
        /// <c>Screenshots</c> and <c>Recordings</c> folders are under it.
        /// </param>
        /// <param name="machineFolder">
        /// The machine's folder name, shown in the report.
        /// </param>
        /// <param name="testName">
        /// The test's name; it names the report file and the run's picture folder.
        /// </param>
        /// <param name="fixture">
        /// The test class's name, shown in the report.
        /// </param>
        public OsTestReport(string machineHome, string machineFolder, string testName, string fixture)
        {
            _machineFolder = machineFolder;
            _testName = testName;
            _fixture = fixture;
            FileName = SafeFileName(testName);
            MachineHome = machineHome;
            ReportsFolder = Path.Combine(machineHome, "Reports");
            ReportPath = Path.Combine(ReportsFolder, FileName + ".md");
            FilesFolder = Path.Combine(ReportsFolder, FileName + "-files");
            ScreenshotsRoot = Path.Combine(machineHome, "Screenshots");
            ScreenshotFolder = Path.Combine(ScreenshotsRoot, FileName);
            RecordingsFolder = Path.Combine(machineHome, "Recordings");
            Started = DateTime.Now;
            // No slack: a test run just before this one must not have its files listed here.
            _startedUtc = FileSystemNowUtc(machineHome);
        }

        // ── Properties ──

        /// <summary>
        /// Gets the report of the test running now, or <c>null</c> when none is being written
        /// (a short unit test, or a test without <see cref="OsTestReportAttribute"/>).
        /// </summary>
        public static OsTestReport? Current => s_current;

        /// <summary>
        /// Gets the test name made safe as a file name; it names the report and the picture folder.
        /// </summary>
        public string FileName { get; }

        /// <summary>
        /// Gets the machine's report folder.
        /// </summary>
        public string MachineHome { get; }

        /// <summary>
        /// Gets the folder of the reports, <c>Reports</c> in the machine's report folder.
        /// </summary>
        public string ReportsFolder { get; }

        /// <summary>
        /// Gets the full path of the report file.
        /// </summary>
        public string ReportPath { get; }

        /// <summary>
        /// Gets the folder that logs are copied to, beside the report.
        /// </summary>
        public string FilesFolder { get; }

        /// <summary>
        /// Gets the machine's <c>Screenshots</c> folder.
        /// </summary>
        public string ScreenshotsRoot { get; }

        /// <summary>
        /// Gets this test's picture folder, <c>Screenshots\&lt;test&gt;</c>; a test may save its
        /// pictures straight into it (call <see cref="EnsureScreenshotFolder"/> first).
        /// </summary>
        public string ScreenshotFolder { get; }

        /// <summary>
        /// Gets the machine's <c>Recordings</c> folder.
        /// </summary>
        public string RecordingsFolder { get; }

        /// <summary>
        /// Gets the local time the run started.
        /// </summary>
        public DateTime Started { get; }

        // ── Public methods ──

        /// <summary>
        /// Gives the folder a machine's test reports, pictures and recordings go to:
        /// <c>RetroCoreTestReports\&lt;machine&gt;</c> in the computer's temporary folder.
        /// </summary>
        /// <remarks>
        /// Not the user's data folder: that one holds the user's machines, and one full test run
        /// wrote thousands of files there. Not deleted after the test either, because the files are
        /// there to be read.
        /// </remarks>
        /// <param name="machineFolder">
        /// The machine's folder name, for example <c>C128</c>.
        /// </param>
        /// <returns>
        /// The full path; the folder may not be there yet.
        /// </returns>
        public static string FolderFor(string machineFolder)
        {
            return Path.Combine(Path.GetTempPath(), "RetroCoreTestReports", machineFolder);
        }

        /// <summary>
        /// Gives the folder of <see cref="FolderFor(string)"/> for a machine class.
        /// </summary>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <returns>
        /// The full path; the folder may not be there yet.
        /// </returns>
        public static string FolderFor(Type machineType)
        {
            return FolderFor(RetroCorePaths.GetMachineFolderName(machineType));
        }

        /// <summary>
        /// Makes <paramref name="report"/> the report of the test running now.
        /// </summary>
        /// <param name="report">
        /// The report.
        /// </param>
        public static void Begin(OsTestReport report)
        {
            s_current = report;
        }

        /// <summary>
        /// Ends the report of the test running now.
        /// </summary>
        public static void End()
        {
            s_current = null;
        }

        /// <summary>
        /// Creates this test's picture folder if it is not there, and returns it.
        /// </summary>
        /// <returns>
        /// The full path of <see cref="ScreenshotFolder"/>.
        /// </returns>
        public string EnsureScreenshotFolder()
        {
            Directory.CreateDirectory(ScreenshotFolder);
            return ScreenshotFolder;
        }

        /// <summary>
        /// Records a setting of the run: board, cards, BIOS, memory, speed and so on.
        /// </summary>
        /// <param name="name">
        /// What the setting is.
        /// </param>
        /// <param name="value">
        /// Its value.
        /// </param>
        public void Option(string name, string value)
        {
            for (int i = 0; i < _options.Count; i++)
            {
                if (_options[i].Key == name)
                {
                    _options[i] = new KeyValuePair<string, string>(name, value);
                    return;
                }
            }
            _options.Add(new KeyValuePair<string, string>(name, value));
        }

        /// <summary>
        /// Records a disk, CD or tape image the run used.
        /// </summary>
        /// <param name="what">
        /// What it is, such as <c>boot floppy</c>.
        /// </param>
        /// <param name="path">
        /// The image file (the original, not the run's temporary copy).
        /// </param>
        public void Media(string what, string path)
        {
            _media.Add(new KeyValuePair<string, string>(what, path));
        }

        /// <summary>
        /// Records a step: what was sent to the guest and what was seen after it.
        /// </summary>
        /// <param name="sent">
        /// The keys, clicks or commands sent; empty when nothing was sent.
        /// </param>
        /// <param name="seen">
        /// What the screen (or the guest) showed.
        /// </param>
        /// <param name="picturePath">
        /// A picture of the step, or <c>null</c>; it is copied into
        /// <see cref="ScreenshotFolder"/> when it is somewhere else.
        /// </param>
        public void Step(string sent, string seen, string? picturePath)
        {
            string? kept = picturePath == null ? null : Keep(picturePath, ScreenshotFolder);
            _steps.Add(new ReportStep(sent, seen, kept));
        }

        /// <summary>
        /// Records a measurement with the value expected and the value found.
        /// </summary>
        /// <param name="what">
        /// What was measured.
        /// </param>
        /// <param name="expected">
        /// The value it must have, with the source when there is one.
        /// </param>
        /// <param name="actual">
        /// The value found.
        /// </param>
        /// <param name="passed">
        /// Whether the value found is right.
        /// </param>
        public void Measure(string what, string expected, string actual, bool passed)
        {
            _measurements.Add(new ReportMeasurement(what, expected, actual, passed));
        }

        /// <summary>
        /// Records a picture; it is copied into <see cref="ScreenshotFolder"/> when it is somewhere
        /// else.
        /// </summary>
        /// <param name="path">
        /// The picture file.
        /// </param>
        /// <param name="caption">
        /// What it shows.
        /// </param>
        public void Picture(string path, string caption)
        {
            string? kept = Keep(path, ScreenshotFolder);
            if (kept != null)
            {
                _pictures.Add(new ReportFile(kept, caption));
            }
        }

        /// <summary>
        /// Records an animated GIF (a slide show of the steps or a film of the run). It is copied
        /// into <see cref="ScreenshotFolder"/> when the report is written, so the copy holds every
        /// frame; the further parts made after a change of screen size (<c>name-02.gif</c> and on)
        /// go with it.
        /// </summary>
        /// <param name="path">
        /// The GIF file (it need not exist yet).
        /// </param>
        /// <param name="caption">
        /// What it shows.
        /// </param>
        public void Film(string path, string caption)
        {
            for (int i = 0; i < _films.Count; i++)
            {
                if (string.Equals(_films[i].Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            _films.Add(new ReportFile(path, caption));
        }

        /// <summary>
        /// Records a sound recording (a <c>.wav</c> file); it is copied into
        /// <see cref="RecordingsFolder"/> when it is somewhere else, and its rate, length and peak
        /// are read from the file.
        /// </summary>
        /// <param name="path">
        /// The <c>.wav</c> file.
        /// </param>
        /// <param name="what">
        /// What it is.
        /// </param>
        /// <param name="match">
        /// How it compared with the source sound (for example "matches the source file sample for
        /// sample"), or <c>null</c> when it was not compared.
        /// </param>
        public void Recording(string path, string what, string? match)
        {
            string? kept = Keep(path, RecordingsFolder);
            if (kept != null)
            {
                _recordings.Add(new ReportRecording(kept, what, match, WavFacts.Read(kept)));
            }
        }

        /// <summary>
        /// Records a log of the run (port, DSP, ATAPI log and so on); it is copied into
        /// <see cref="FilesFolder"/> beside the report.
        /// </summary>
        /// <param name="path">
        /// The log file.
        /// </param>
        /// <param name="what">
        /// What it holds.
        /// </param>
        public void Log(string path, string what)
        {
            string? kept = Keep(path, FilesFolder);
            if (kept != null)
            {
                _logs.Add(new ReportFile(kept, what));
            }
        }

        /// <summary>
        /// Saves the display's frame now as <c>NN-name.gif</c> in <see cref="ScreenshotFolder"/>
        /// (a one-frame GIF: exact for up to 256 colours, see <see cref="GifAnimationWriter"/>),
        /// for any machine with a display chip.
        /// </summary>
        /// <param name="display">
        /// The display chip whose buffer is saved.
        /// </param>
        /// <param name="name">
        /// What the picture shows, used in the file name.
        /// </param>
        /// <returns>
        /// The full path of the picture, or <c>null</c> when the display had no whole frame (noted
        /// in the report).
        /// </returns>
        public string? SaveScreen(IDisplayChip display, string name)
        {
            uint[]? frame = display.GetDisplayBuffer();
            int width = display.Capabilities.Width;
            int height = display.Capabilities.Height;
            if (frame == null || width <= 0 || height <= 0 || frame.Length < width * height)
            {
                _notes.Add("No whole frame on the display for the picture " + name + ".");
                return null;
            }
            _screenNumber++;
            string path = Path.Combine(EnsureScreenshotFolder(), _screenNumber.ToString("D2", CultureInfo.InvariantCulture) + "-" + SafeFileName(name) + ".gif");
            GifAnimationWriter gif = new GifAnimationWriter(path, width, height);
            gif.AddFrame(new ReadOnlySpan<uint>(frame, 0, width * height), width, height, 0);
            return path;
        }

        /// <summary>
        /// Adds the text of a screen (or any captured text) to the report, shown as it is.
        /// </summary>
        /// <param name="caption">
        /// What the text is, such as <c>last screen</c>.
        /// </param>
        /// <param name="text">
        /// The text.
        /// </param>
        public void ScreenText(string caption, string text)
        {
            _screens.Add(new KeyValuePair<string, string>(caption, text));
        }

        /// <summary>
        /// Adds a line of free text to the report.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        public void Note(string text)
        {
            _notes.Add(text);
        }

        /// <summary>
        /// Sets the outcome.
        /// </summary>
        /// <param name="passed">
        /// Whether the test passed.
        /// </param>
        /// <param name="reason">
        /// Why: the failure message, or what the pass rests on.
        /// </param>
        public void Finish(bool passed, string reason)
        {
            _finished = true;
            _passed = passed;
            _reason = reason;
        }

        /// <summary>
        /// Writes the report to <see cref="ReportPath"/>, replacing the last one, after copying the
        /// films into the picture folder.
        /// </summary>
        public void Write()
        {
            for (int i = 0; i < _films.Count; i++)
            {
                KeepFilm(i);
            }
            Directory.CreateDirectory(ReportsFolder);
            File.WriteAllText(ReportPath, Render(), new UTF8Encoding(false));
        }

        /// <summary>
        /// Builds the Markdown text of the report.
        /// </summary>
        /// <returns>
        /// The report.
        /// </returns>
        public string Render()
        {
            StringBuilder md = new StringBuilder(4096);
            string outcome = !_finished ? "NOT FINISHED" : _passed ? "PASS" : "FAIL";
            md.Append("# ").Append(_testName).Append(" - ").Append(outcome).Append("\n\n");
            md.Append("| | |\n|---|---|\n");
            Row(md, "Result", "**" + outcome + "**");
            Row(md, "Reason", _reason.Length == 0 ? "(none given)" : _reason);
            Row(md, "Machine", _machineFolder);
            Row(md, "Test class", _fixture);
            Row(md, "Started", Started.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            Row(md, "Written", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            md.Append('\n');

            md.Append("## Machine and options\n\n");
            if (_options.Count == 0)
            {
                md.Append("(none recorded)\n\n");
            }
            else
            {
                md.Append("| Setting | Value |\n|---|---|\n");
                for (int i = 0; i < _options.Count; i++)
                {
                    Row(md, _options[i].Key, _options[i].Value);
                }
                md.Append('\n');
            }

            if (_media.Count > 0)
            {
                md.Append("## Media\n\n| What | File |\n|---|---|\n");
                for (int i = 0; i < _media.Count; i++)
                {
                    Row(md, _media[i].Key, "`" + _media[i].Value + "`");
                }
                md.Append('\n');
            }

            if (_steps.Count > 0)
            {
                md.Append("## Steps\n\n| # | Sent | Seen | Picture |\n|---|---|---|---|\n");
                for (int i = 0; i < _steps.Count; i++)
                {
                    ReportStep s = _steps[i];
                    md.Append("| ").Append((i + 1).ToString(CultureInfo.InvariantCulture))
                      .Append(" | ").Append(Cell(s.Sent.Length == 0 ? "-" : s.Sent))
                      .Append(" | ").Append(Cell(s.Seen))
                      .Append(" | ").Append(s.Picture == null ? "-" : "[picture](" + Link(s.Picture) + ")")
                      .Append(" |\n");
                }
                md.Append('\n');
            }

            if (_measurements.Count > 0)
            {
                md.Append("## Measurements\n\n| What | Expected | Found | Result |\n|---|---|---|---|\n");
                for (int i = 0; i < _measurements.Count; i++)
                {
                    ReportMeasurement m = _measurements[i];
                    md.Append("| ").Append(Cell(m.What))
                      .Append(" | ").Append(Cell(m.Expected))
                      .Append(" | ").Append(Cell(m.Actual))
                      .Append(" | ").Append(m.Passed ? "pass" : "**FAIL**")
                      .Append(" |\n");
                }
                md.Append('\n');
            }

            if (_recordings.Count > 0)
            {
                md.Append("## Recordings\n\n| Recording | What | Rate | Length | Peak | Match |\n|---|---|---|---|---|---|\n");
                for (int i = 0; i < _recordings.Count; i++)
                {
                    ReportRecording r = _recordings[i];
                    md.Append("| [").Append(Cell(Path.GetFileName(r.Path))).Append("](").Append(Link(r.Path)).Append(')')
                      .Append(" | ").Append(Cell(r.What))
                      .Append(" | ").Append(r.Facts.Valid ? r.Facts.Rate.ToString(CultureInfo.InvariantCulture) + " Hz, " + r.Facts.Bits.ToString(CultureInfo.InvariantCulture) + "-bit, " + r.Facts.Channels.ToString(CultureInfo.InvariantCulture) + " ch" : "not a PCM .wav")
                      .Append(" | ").Append(r.Facts.Valid ? r.Facts.Seconds.ToString("0.000", CultureInfo.InvariantCulture) + " s" : "-")
                      .Append(" | ").Append(r.Facts.Valid ? r.Facts.PeakPercent.ToString("0.0", CultureInfo.InvariantCulture) + " % of full scale" : "-")
                      .Append(" | ").Append(Cell(r.Match ?? "not compared"))
                      .Append(" |\n");
                }
                md.Append('\n');
            }

            if (_pictures.Count > 0)
            {
                md.Append("## Pictures\n\n");
                for (int i = 0; i < _pictures.Count; i++)
                {
                    md.Append("- ").Append(Cell(_pictures[i].Caption)).Append(": ![")
                      .Append(Cell(_pictures[i].Caption)).Append("](").Append(Link(_pictures[i].Path)).Append(")\n");
                }
                md.Append('\n');
            }

            if (_films.Count > 0)
            {
                md.Append("## Films\n\n");
                for (int i = 0; i < _films.Count; i++)
                {
                    md.Append("- ").Append(Cell(_films[i].Caption)).Append(": ");
                    if (File.Exists(_films[i].Path))
                    {
                        md.Append('[').Append(Path.GetFileName(_films[i].Path)).Append("](").Append(Link(_films[i].Path)).Append(')');
                    }
                    else
                    {
                        md.Append("not made in this run");
                    }
                    md.Append('\n');
                }
                md.Append('\n');
            }

            if (_logs.Count > 0)
            {
                md.Append("## Logs\n\n");
                for (int i = 0; i < _logs.Count; i++)
                {
                    md.Append("- [").Append(Path.GetFileName(_logs[i].Path)).Append("](").Append(Link(_logs[i].Path)).Append("): ")
                      .Append(Cell(_logs[i].Caption)).Append('\n');
                }
                md.Append('\n');
            }

            List<string> found = NewFilesNotListed();
            if (found.Count > 0)
            {
                md.Append("## Other files this run saved\n\n");
                for (int i = 0; i < found.Count; i++)
                {
                    md.Append("- [").Append(Path.GetRelativePath(MachineHome, found[i]).Replace('\\', '/'))
                      .Append("](").Append(Link(found[i])).Append(")\n");
                }
                md.Append('\n');
            }

            if (_screens.Count > 0)
            {
                md.Append("## Screen text\n\n");
                for (int i = 0; i < _screens.Count; i++)
                {
                    md.Append("### ").Append(_screens[i].Key).Append("\n\n```text\n")
                      .Append(_screens[i].Value.Replace("```", "` ` `").TrimEnd()).Append("\n```\n\n");
                }
            }

            if (_notes.Count > 0)
            {
                md.Append("## Notes\n\n");
                for (int i = 0; i < _notes.Count; i++)
                {
                    md.Append("- ").Append(_notes[i]).Append('\n');
                }
                md.Append('\n');
            }
            return md.ToString();
        }

        /// <summary>
        /// Gives the link to <paramref name="target"/> as written in the report: relative to the
        /// report's folder, forward slashes, in angle brackets so spaces need no escaping.
        /// </summary>
        /// <param name="target">
        /// The full path of the file linked to.
        /// </param>
        /// <returns>
        /// The link text.
        /// </returns>
        public string Link(string target)
        {
            return "<" + Path.GetRelativePath(ReportsFolder, target).Replace('\\', '/') + ">";
        }

        /// <summary>
        /// Makes a test name safe as a file name: characters a file name cannot hold, quotes and
        /// spaces become <c>-</c>, and the name is cut to 120 characters.
        /// </summary>
        /// <param name="name">
        /// The test name.
        /// </param>
        /// <returns>
        /// The file name, without an extension.
        /// </returns>
        public static string SafeFileName(string name)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length && sb.Length < 120; i++)
            {
                char c = name[i];
                bool replace = c == '"' || c == '\'' || c == ' ' || c == '/' || c == '\\' || c == ':' || c == '*' || c == '?' || c == '<' || c == '>' || c == '|';
                for (int j = 0; !replace && j < bad.Length; j++)
                {
                    replace = bad[j] == c;
                }
                sb.Append(replace ? '-' : c);
            }
            return sb.ToString().TrimEnd('-', '.');
        }

        // ── Private methods ──

        // Copies a file into a folder unless it is there already; returns the kept path, or null
        // when the file does not exist (noted in the report). A picture or film anywhere under the
        // machine's Screenshots folder (a test's own run folder there) is linked where it is, not
        // copied. The original of a copy is remembered, so it is not listed again as another file.
        private string? Keep(string path, string folder)
        {
            string full = Path.GetFullPath(path);
            if (!File.Exists(full))
            {
                _notes.Add("Missing file, not linked: `" + full + "`");
                return null;
            }
            string inPlaceRoot = string.Equals(folder, ScreenshotFolder, StringComparison.OrdinalIgnoreCase) ? ScreenshotsRoot : folder;
            string rootFull = Path.GetFullPath(inPlaceRoot).TrimEnd('\\', '/');
            if (full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return full;
            }
            string folderFull = Path.GetFullPath(folder);
            Directory.CreateDirectory(folderFull);
            string target = Path.Combine(folderFull, Path.GetFileName(full));
            File.Copy(full, target, true);
            _copiedFrom.Add(full);
            return target;
        }

        // Copies film i (and its further parts) into the picture folder, and points the entry at
        // the copy.
        private void KeepFilm(int index)
        {
            ReportFile film = _films[index];
            if (!File.Exists(film.Path))
            {
                return;
            }
            string? kept = Keep(film.Path, ScreenshotFolder);
            if (kept == null)
            {
                return;
            }
            _films[index] = new ReportFile(kept, film.Caption);
            string dir = Path.GetDirectoryName(Path.GetFullPath(film.Path))!;
            string stem = Path.GetFileNameWithoutExtension(film.Path);
            for (int part = 2; part < 100; part++)
            {
                string next = Path.Combine(dir, stem + "-" + part.ToString("D2", CultureInfo.InvariantCulture) + ".gif");
                if (!File.Exists(next))
                {
                    break;
                }
                string? keptPart = Keep(next, ScreenshotFolder);
                if (keptPart != null)
                {
                    _films.Add(new ReportFile(keptPart, film.Caption + " (part " + part.ToString(CultureInfo.InvariantCulture) + ", after a change of screen size)"));
                }
            }
        }

        // The files written into the machine's Screenshots and Recordings folders since the run
        // started that the report does not link already.
        private List<string> NewFilesNotListed()
        {
            List<string> found = new List<string>();
            AddNewFiles(ScreenshotsRoot, SearchOption.AllDirectories, found);
            AddNewFiles(RecordingsFolder, SearchOption.TopDirectoryOnly, found);
            return found;
        }

        // The time as the file system stamps it: the write time of a file written now in the
        // machine's folder, then deleted. Windows stamps write times from a clock that moves in
        // steps of several milliseconds, so DateTime.UtcNow can be later than the stamp of a file
        // written after it, and that file was left out of the list (OsTestReportTests
        // AFileSavedStraightAfterTheStart_IsListed_EveryTime). Files saved after this one carry a
        // stamp from the same clock, never earlier.
        private static DateTime FileSystemNowUtc(string machineHome)
        {
            Directory.CreateDirectory(machineHome);
            string stamp = Path.Combine(machineHome, ".report-start-" + Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(stamp, Array.Empty<byte>());
            try
            {
                return File.GetLastWriteTimeUtc(stamp);
            }
            finally
            {
                File.Delete(stamp);
            }
        }

        private void AddNewFiles(string folder, SearchOption depth, List<string> found)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }
            string[] files = Directory.GetFiles(folder, "*", depth);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                if (File.GetLastWriteTimeUtc(files[i]) >= _startedUtc && !Listed(files[i]))
                {
                    found.Add(files[i]);
                }
            }
        }

        private bool Listed(string path)
        {
            for (int i = 0; i < _copiedFrom.Count; i++)
            {
                if (SamePath(_copiedFrom[i], path))
                {
                    return true;
                }
            }
            for (int i = 0; i < _steps.Count; i++)
            {
                if (_steps[i].Picture != null && SamePath(_steps[i].Picture!, path))
                {
                    return true;
                }
            }
            if (ListedIn(_pictures, path) || ListedIn(_films, path) || ListedIn(_logs, path))
            {
                return true;
            }
            for (int i = 0; i < _recordings.Count; i++)
            {
                if (SamePath(_recordings[i].Path, path))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ListedIn(List<ReportFile> files, string path)
        {
            for (int i = 0; i < files.Count; i++)
            {
                if (SamePath(files[i].Path, path))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool SamePath(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        // A table row of two cells.
        private static void Row(StringBuilder md, string name, string value)
        {
            md.Append("| ").Append(Cell(name)).Append(" | ").Append(Cell(value)).Append(" |\n");
        }

        // Text made safe for a table cell: a bar is escaped, a line break becomes <br>.
        private static string Cell(string text)
        {
            return text.Replace("|", "\\|").Replace("\r\n", "<br>").Replace("\n", "<br>").Replace("\r", string.Empty);
        }

        // ── Nested types ──

        // One step: what was sent, what was seen, the kept picture (or null).
        private readonly struct ReportStep
        {
            public ReportStep(string sent, string seen, string? picture)
            {
                Sent = sent;
                Seen = seen;
                Picture = picture;
            }

            public string Sent { get; }

            public string Seen { get; }

            public string? Picture { get; }
        }

        // One measurement.
        private readonly struct ReportMeasurement
        {
            public ReportMeasurement(string what, string expected, string actual, bool passed)
            {
                What = what;
                Expected = expected;
                Actual = actual;
                Passed = passed;
            }

            public string What { get; }

            public string Expected { get; }

            public string Actual { get; }

            public bool Passed { get; }
        }

        // A linked file with what it shows.
        private readonly struct ReportFile
        {
            public ReportFile(string path, string caption)
            {
                Path = path;
                Caption = caption;
            }

            public string Path { get; }

            public string Caption { get; }
        }

        // A recording with what it is, how it matched, and what was read from it.
        private readonly struct ReportRecording
        {
            public ReportRecording(string path, string what, string? match, WavFacts facts)
            {
                Path = path;
                What = what;
                Match = match;
                Facts = facts;
            }

            public string Path { get; }

            public string What { get; }

            public string? Match { get; }

            public WavFacts Facts { get; }
        }
    }

    /// <summary>
    /// What a PCM <c>.wav</c> file holds: rate, sample size, channels, length and loudest sample,
    /// read from the file itself (RIFF <c>fmt </c> and <c>data</c> chunks).
    /// </summary>
    internal readonly struct WavFacts
    {
        // ── Constructors ──

        /// <summary>
        /// Initializes a new instance of the <see cref="WavFacts"/> struct.
        /// </summary>
        /// <param name="rate">Samples per second.</param>
        /// <param name="bits">Bits per sample (8 or 16).</param>
        /// <param name="channels">Channels.</param>
        /// <param name="frames">Sample frames (one sample per channel each).</param>
        /// <param name="peakPercent">The loudest sample as a percentage of full scale.</param>
        public WavFacts(int rate, int bits, int channels, long frames, double peakPercent)
        {
            Valid = true;
            Rate = rate;
            Bits = bits;
            Channels = channels;
            Frames = frames;
            PeakPercent = peakPercent;
        }

        // ── Properties ──

        /// <summary>Gets a value indicating whether the file was a PCM .wav that could be read.</summary>
        public bool Valid { get; }

        /// <summary>Gets the samples per second.</summary>
        public int Rate { get; }

        /// <summary>Gets the bits per sample.</summary>
        public int Bits { get; }

        /// <summary>Gets the channel count.</summary>
        public int Channels { get; }

        /// <summary>Gets the number of sample frames.</summary>
        public long Frames { get; }

        /// <summary>Gets the length in seconds.</summary>
        public double Seconds => Rate == 0 ? 0 : (double)Frames / Rate;

        /// <summary>Gets the loudest sample as a percentage of full scale.</summary>
        public double PeakPercent { get; }

        // ── Public methods ──

        /// <summary>
        /// Reads the facts of a <c>.wav</c> file; an unreadable file or one that is not 8- or
        /// 16-bit PCM gives a value whose <see cref="Valid"/> is <c>false</c>.
        /// </summary>
        /// <param name="path">The file.</param>
        /// <returns>The facts.</returns>
        public static WavFacts Read(string path)
        {
            byte[] b;
            try
            {
                b = File.ReadAllBytes(path);
            }
            catch (IOException)
            {
                return default;
            }
            ReadOnlySpan<byte> s = b;
            if (s.Length < 12 || s[0] != 'R' || s[1] != 'I' || s[2] != 'F' || s[3] != 'F' || s[8] != 'W' || s[9] != 'A' || s[10] != 'V' || s[11] != 'E')
            {
                return default;
            }
            int format = 0, channels = 0, rate = 0, bits = 0;
            int pos = 12;
            while (pos + 8 <= s.Length)
            {
                int size = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(pos + 4, 4));
                bool isFmt = s[pos] == 'f' && s[pos + 1] == 'm' && s[pos + 2] == 't' && s[pos + 3] == ' ';
                bool isData = s[pos] == 'd' && s[pos + 1] == 'a' && s[pos + 2] == 't' && s[pos + 3] == 'a';
                int body = pos + 8;
                if (size < 0 || body + size > s.Length)
                {
                    size = s.Length - body;
                }
                if (isFmt && size >= 16)
                {
                    format = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(body, 2));
                    channels = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(body + 2, 2));
                    rate = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(body + 4, 4));
                    bits = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(body + 14, 2));
                }
                else if (isData)
                {
                    if (format != 1 || channels <= 0 || (bits != 8 && bits != 16))
                    {
                        return default;
                    }
                    ReadOnlySpan<byte> data = s.Slice(body, size);
                    int peak = 0;
                    double full;
                    long samples;
                    if (bits == 8)
                    {
                        // 8-bit PCM is unsigned, silence at 128.
                        full = 128.0;
                        samples = data.Length;
                        for (int i = 0; i < data.Length; i++)
                        {
                            int v = Math.Abs(data[i] - 128);
                            if (v > peak)
                            {
                                peak = v;
                            }
                        }
                    }
                    else
                    {
                        full = 32768.0;
                        samples = data.Length / 2;
                        for (int i = 0; i + 1 < data.Length; i += 2)
                        {
                            int v = Math.Abs((int)System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(data.Slice(i, 2)));
                            if (v > peak)
                            {
                                peak = v;
                            }
                        }
                    }
                    return new WavFacts(rate, bits, channels, samples / channels, peak * 100.0 / full);
                }
                pos = body + size + (size & 1);
            }
            return default;
        }
    }
}
