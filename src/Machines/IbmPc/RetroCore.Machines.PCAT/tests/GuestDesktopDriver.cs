//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Imaging;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Recording;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Drives a graphical guest (Windows 3.11, Windows 95, OS/2) on a PC/AT through its keyboard,
    /// as a person without a mouse would, and saves a frame after each step so a run can be
    /// followed afterwards.
    /// </summary>
    /// <remarks>
    /// <para>Each key is held for 100 000 instructions and followed by 300 000 more, so the guest
    /// has time to take it. <see cref="Settle(int, int)"/> waits until the screen stops changing.</para>
    /// <para>It also holds the one place where any PC/AT test saves a picture for the
    /// documentation, <see cref="DocsPicture"/>: a small indexed-colour PNG in the package's
    /// <c>docs/images</c> folder, written only when the run's docs switch is on
    /// (<see cref="DocsPicturesParameter"/>), so a normal test run never changes a file in
    /// git.</para>
    /// <para>Every frame saved with <see cref="Shot"/> also goes into a slide show of the run,
    /// steps.gif in the run's folder, a second a frame. With the test run parameter
    /// <see cref="GifFilmParameter"/> set, the whole run is also filmed, film.gif in the run's
    /// folder, at that many frames per second of machine time (<see cref="ScreenGifRecorder"/>).
    /// Both files are whole after every frame, so a failed run leaves them playable.</para>
    /// </remarks>
    public sealed class GuestDesktopDriver
    {
        // ── Fields ──

        // The machine driven, the folder the frames go to, and the number of the next frame.
        private readonly PcAtMachineBase _machine;
        private readonly string _folder;
        private int _shot;

        // The folder under docs/images that each frame also goes to as a documentation
        // picture, or null for none.
        private readonly string? _docsFolder;

        // The slide show of the frames saved with Shot (steps.gif in the run's folder; a new file,
        // steps-02.gif and so on, when the screen size changes), its size and number, and the
        // film of the whole run when the film switch is on (film.gif), or null.
        private GifAnimationWriter? _steps;
        private int _stepsWidth;
        private int _stepsHeight;
        private int _stepsPart;
        private readonly ScreenGifRecorder? _film;

        // What was sent to the guest since the last saved frame, for the step of the test report.
        private readonly System.Text.StringBuilder _sent = new System.Text.StringBuilder();

        // Where the mouse moves have put the pointer, counted from the top left corner.
        private int _mouseX;
        private int _mouseY;

        // ── Constants ──

        /// <summary>
        /// The name of the test run parameter that turns the documentation pictures on: with
        /// it set to 1 (in a .runsettings file, or <c>-- TestRunParameters.Parameter(name="DocsPictures", value="1")</c>
        /// after <c>dotnet test</c>), <see cref="DocsPicture"/> writes its pictures into the
        /// package's <c>docs/images</c> folder. Without it nothing is written.
        /// </summary>
        public const string DocsPicturesParameter = "DocsPictures";

        /// <summary>
        /// The name of the test run parameter that films the whole run: its value is the frames
        /// per second of machine time (1 to 50; for example
        /// <c>-- TestRunParameters.Parameter(name="GifFilm", value="10")</c> after
        /// <c>dotnet test</c>), and the film is film.gif in the run's folder (film-02.gif and so on
        /// after a change of screen size). Without it no film is made, and the run is not slowed.
        /// </summary>
        public const string GifFilmParameter = "GifFilm";

        // How long each frame of the slide show (steps.gif) shows, in hundredths of a second.
        private const int StepDelay = 100;

        // Instructions run after each mouse report: the Microsoft serial mouse sends three bytes
        // at 1200 baud, 25 ms, so the next report must not come before the guest has read them.
        private const int MouseReportInstructions = 600_000;

        // How many pixels may differ between two frames for the screen to count as still: the
        // text cursor of an edit field blinks.
        private const int StillTolerance = 400;

        // ── Constructors ──

        /// <summary>
        /// Initializes a new instance of the <see cref="GuestDesktopDriver"/> class.
        /// </summary>
        /// <param name="machine">
        /// The machine whose keyboard is pressed and whose screen is saved.
        /// </param>
        /// <param name="folder">
        /// The folder the frames are saved to; it must exist.
        /// </param>
        public GuestDesktopDriver(PcAtMachineBase machine, string folder)
            : this(machine, folder, null)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="GuestDesktopDriver"/> class whose frames
        /// are also documentation pictures.
        /// </summary>
        /// <param name="machine">
        /// The machine whose keyboard is pressed and whose screen is saved.
        /// </param>
        /// <param name="folder">
        /// The folder the frames are saved to; it must exist.
        /// </param>
        /// <param name="docsFolder">
        /// The folder under the package's <c>docs/images</c> that each frame saved with
        /// <see cref="Shot"/> also goes to, as <c>NN-name.png</c>, when the docs switch is on
        /// (for example <c>windows-3.11/sound-blaster</c>); null for none.
        /// </param>
        public GuestDesktopDriver(PcAtMachineBase machine, string folder, string? docsFolder)
        {
            _machine = machine;
            _folder = folder;
            _docsFolder = docsFolder;
            // The test report (when one is being written) gets the machine's set-up, and the
            // slide show and the film of the run, copied into its Screenshots folder at the end.
            PcFamilyReport.Describe(machine);
            OsTestReport.Current?.Option("Video", machine.Video.GetType().Name);
            OsTestReport.Current?.Option("Run folder", folder);
            OsTestReport.Current?.Film(Path.Combine(folder, "steps.gif"), "slide show of the saved steps, a second a frame");
            int framesPerSecond = GifFilmFramesPerSecond;
            if (framesPerSecond > 0)
            {
                _film = new ScreenGifRecorder(machine, machine.Video, Path.Combine(folder, "film.gif"), framesPerSecond);
                Assert.That(_film.Start(), Is.True, "the machine has a device scheduler for the film");
                OsTestReport.Current?.Film(Path.Combine(folder, "film.gif"), "film of the whole run, " + framesPerSecond + " frames per second of machine time");
                TestContext.Progress.WriteLine("filming at " + framesPerSecond + " frames per second to " + Path.Combine(folder, "film.gif"));
            }
        }

        // ── Properties ──

        /// <summary>
        /// Gets a value indicating whether the documentation pictures are on for this run: the
        /// test run parameter <see cref="DocsPicturesParameter"/> is 1.
        /// </summary>
        public static bool DocsPicturesOn => TestContext.Parameters.Get(DocsPicturesParameter, string.Empty) == "1";

        /// <summary>
        /// Gets the frames per second asked for with <see cref="GifFilmParameter"/>, or 0 when no
        /// film is asked for (or the value is not a number from 1 to 50).
        /// </summary>
        public static int GifFilmFramesPerSecond
        {
            get
            {
                string value = TestContext.Parameters.Get(GifFilmParameter, string.Empty);
                return int.TryParse(value, out int fps) && fps >= 1 && fps <= 50 ? fps : 0;
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Types the characters, a keystroke each, with time for the guest to take each one.
        /// </summary>
        /// <param name="text">
        /// The characters; \r is Enter.
        /// </param>
        public void Type(string text)
        {
            Sent("type " + text.Replace("\r", "<Enter>"));
            IInputMachine input = _machine;
            for (int i = 0; i < text.Length; i++)
            {
                input.TextInput(text[i]);
                _machine.Run(300_000);
            }
        }

        /// <summary>
        /// Holds Alt over one letter, as Alt+F for a File menu.
        /// </summary>
        /// <param name="letter">
        /// The letter.
        /// </param>
        public void Alt(char letter)
        {
            Sent("Alt+" + letter);
            IInputMachine input = _machine;
            input.KeyDown(HostKey.LeftAlt);
            _machine.Run(100_000);
            input.TextInput(letter);
            _machine.Run(100_000);
            input.KeyUp(HostKey.LeftAlt);
            _machine.Run(300_000);
        }

        /// <summary>
        /// Holds Alt over one key that types no character, as Alt+F4.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        public void AltKey(HostKey key)
        {
            Sent("Alt+" + key);
            Chord(HostKey.LeftAlt, key);
        }

        /// <summary>
        /// Holds Ctrl over one key that types no character, as Ctrl+Escape.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        public void CtrlKey(HostKey key)
        {
            Sent("Ctrl+" + key);
            Chord(HostKey.LeftCtrl, key);
        }

        /// <summary>
        /// Holds Shift over one key that types no character, as Shift+Tab.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        public void ShiftKey(HostKey key)
        {
            Sent("Shift+" + key);
            Chord(HostKey.LeftShift, key);
        }

        /// <summary>
        /// Presses and releases one key.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        public void Key(HostKey key)
        {
            Sent(key.ToString());
            IInputMachine input = _machine;
            input.KeyDown(key);
            _machine.Run(100_000);
            input.KeyUp(key);
            _machine.Run(300_000);
        }

        /// <summary>
        /// Presses one key the given number of times, with time between for a list to move.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <param name="times">
        /// How many times.
        /// </param>
        public void Repeat(HostKey key, int times)
        {
            for (int i = 0; i < times; i++)
            {
                Key(key);
                _machine.Run(1_500_000);
            }
        }

        /// <summary>
        /// Moves the serial mouse (COM1) to the top left corner of the screen: many moves up and
        /// left, which the guest stops at the edge.
        /// </summary>
        public void MouseHome()
        {
            for (int i = 0; i < 40; i++)
            {
                _machine.MovePointer(-60, -60, false, false);
                _machine.Run(MouseReportInstructions);
            }
            _mouseX = 0;
            _mouseY = 0;
        }

        /// <summary>
        /// Moves the serial mouse from where <see cref="MouseHome"/> and earlier moves left it
        /// to the screen position given, in steps of at most two counts so the guest's pointer
        /// speed-up never starts.
        /// </summary>
        /// <param name="x">
        /// The pixel column.
        /// </param>
        /// <param name="y">
        /// The pixel row.
        /// </param>
        public void MouseTo(int x, int y)
        {
            while (_mouseX != x || _mouseY != y)
            {
                int dx = Math.Clamp(x - _mouseX, -2, 2);
                int dy = Math.Clamp(y - _mouseY, -2, 2);
                _machine.MovePointer(dx, dy, false, false);
                _machine.Run(MouseReportInstructions);
                _mouseX += dx;
                _mouseY += dy;
            }
        }

        /// <summary>
        /// Presses and releases the left mouse button where the pointer is.
        /// </summary>
        public void Click()
        {
            Sent("click at " + _mouseX + "," + _mouseY);
            _machine.MovePointer(0, 0, true, false);
            _machine.Run(MouseReportInstructions * 2);
            _machine.MovePointer(0, 0, false, false);
            _machine.Run(MouseReportInstructions * 2);
        }

        /// <summary>
        /// Runs at least <paramref name="minMillions"/> million instructions, then on in steps
        /// of two million until the screen is still between two steps, or
        /// <paramref name="maxMillions"/> is reached.
        /// </summary>
        /// <param name="minMillions">
        /// Least millions of instructions to run.
        /// </param>
        /// <param name="maxMillions">
        /// Most millions of instructions to run.
        /// </param>
        public void Settle(int minMillions, int maxMillions)
        {
            Settle(minMillions, maxMillions, 2);
        }

        /// <summary>
        /// The same, comparing the screen every <paramref name="stepMillions"/> million
        /// instructions: for a long job whose progress bar moves only now and then, such as the
        /// hardware detection of Windows 95.
        /// </summary>
        /// <param name="minMillions">
        /// Least millions of instructions to run.
        /// </param>
        /// <param name="maxMillions">
        /// Most millions of instructions to run.
        /// </param>
        /// <param name="stepMillions">
        /// Millions of instructions between two looks at the screen.
        /// </param>
        public void Settle(int minMillions, int maxMillions, int stepMillions)
        {
            _machine.Run(minMillions * 1_000_000);
            uint[] previous = Frame();
            int run = minMillions;
            while (run < maxMillions)
            {
                _machine.Run(stepMillions * 1_000_000);
                run += stepMillions;
                uint[] now = Frame();
                if (Changed(previous, now) <= StillTolerance)
                {
                    return;
                }
                previous = now;
            }
            TestContext.Progress.WriteLine("screen not still after " + maxMillions + " million instructions");
        }

        /// <summary>
        /// Gets the colour of one pixel of the frame now.
        /// </summary>
        /// <param name="x">
        /// The pixel column.
        /// </param>
        /// <param name="y">
        /// The pixel row.
        /// </param>
        /// <returns>
        /// The colour as 00RRGGBB, or 0 when the point is outside the frame.
        /// </returns>
        public uint Pixel(int x, int y)
        {
            uint[]? frame = _machine.Video.GetDisplayBuffer();
            int width = _machine.Video.Capabilities.Width;
            int height = _machine.Video.Capabilities.Height;
            if (frame == null || x < 0 || y < 0 || x >= width || y >= height)
            {
                return 0;
            }
            return frame[y * width + x] & 0x00FF_FFFFu;
        }

        /// <summary>
        /// Saves the frame as NN-name.png in the run's folder, and adds it to the run's slide show,
        /// steps.gif (a second a frame).
        /// </summary>
        /// <param name="name">
        /// The name of the step.
        /// </param>
        public void Shot(string name)
        {
            _shot++;
            string picture = _shot.ToString("D2") + "-" + name;
            string file = Path.Combine(_folder, picture + ".png");
            uint[] frame = Frame();
            int width = _machine.Video.Capabilities.Width;
            int height = _machine.Video.Capabilities.Height;
            RetroCore.Machines.Sun4m.Tests.FrameProof.WritePng(file, frame, width, height);
            TestContext.Progress.WriteLine("frame " + file);
            // One step of the test report: what was sent since the last frame, and this frame.
            OsTestReport.Current?.Step(_sent.ToString(), name + " (" + width + "x" + height + ")", file);
            _sent.Clear();
            AddStep(frame, width, height);
            if (_docsFolder != null)
            {
                DocsPicture(_machine, _docsFolder, picture);
            }
        }

        /// <summary>
        /// Saves the machine's screen as a documentation picture,
        /// <c>docs/images/&lt;folder&gt;/&lt;picture&gt;.png</c> in the PC/AT package, as a small
        /// indexed-colour PNG - but only when the docs switch is on
        /// (<see cref="DocsPicturesOn"/>); otherwise it does nothing.
        /// </summary>
        /// <remarks>
        /// The documents in <c>docs</c> show these pictures, and the check test
        /// <c>PcAtOsDocsTests</c> fails when a document names a picture that is not there. The
        /// folder is found from where the calling test file was compiled, so it is the
        /// package's own <c>docs</c> folder whichever folder the tests run from.
        /// </remarks>
        /// <param name="machine">
        /// The machine whose screen is saved.
        /// </param>
        /// <param name="folder">
        /// The folder under <c>docs/images</c>, named for the operating system, such as
        /// <c>minix-2.0.4</c>, or for one of its topics, such as <c>windows-3.11/sound-blaster</c>.
        /// </param>
        /// <param name="picture">
        /// The file name without <c>.png</c>: a two-digit step number and what the step shows,
        /// such as <c>01-boot-monitor</c>.
        /// </param>
        /// <param name="callerFile">
        /// Filled in by the compiler with the calling test file's path.
        /// </param>
        public static void DocsPicture(PcAtMachineBase machine, string folder, string picture, [CallerFilePath] string callerFile = "")
        {
            if (!DocsPicturesOn)
            {
                return;
            }
            uint[]? frame = machine.Video.GetDisplayBuffer();
            int width = machine.Video.Capabilities.Width;
            int height = machine.Video.Capabilities.Height;
            Assert.That(frame != null && width > 0 && height > 0 && frame.Length >= width * height, Is.True,
                "docs picture " + picture + ": the display gave no whole frame");
            string target = Path.Combine(DocsFolder(callerFile), "images", folder);
            Directory.CreateDirectory(target);
            string file = Path.Combine(target, picture + ".png");
            RetroCore.Machines.Sun4m.Tests.FrameProof.WriteIndexedPng(file, frame!, width, height);
            TestContext.Progress.WriteLine("docs picture " + file);
        }

        /// <summary>
        /// Gets the package's <c>docs</c> folder: beside <c>src</c> and <c>tests</c>, found from
        /// where the calling test file was compiled.
        /// </summary>
        /// <param name="callerFile">
        /// Filled in by the compiler with the calling test file's path.
        /// </param>
        /// <returns>
        /// The full path of the <c>docs</c> folder.
        /// </returns>
        public static string DocsFolder([CallerFilePath] string callerFile = "")
        {
            string testsFolder = Path.GetDirectoryName(callerFile)!;
            return Path.Combine(Path.GetDirectoryName(testsFolder)!, "docs");
        }

        // ── Private methods ──

        // Adds a saved frame to the slide show, steps.gif; a change of screen size starts the
        // next file (steps-02.gif and so on), so no frame is stretched.
        private void AddStep(uint[] frame, int width, int height)
        {
            if (frame.Length == 0 || width <= 0 || height <= 0)
            {
                return;
            }
            if (_steps == null || width != _stepsWidth || height != _stepsHeight)
            {
                _stepsPart++;
                string name = _stepsPart == 1 ? "steps.gif" : "steps-" + _stepsPart.ToString("D2") + ".gif";
                _steps = new GifAnimationWriter(Path.Combine(_folder, name), width, height);
                _stepsWidth = width;
                _stepsHeight = height;
            }
            _steps.AddFrame(frame, width, height, StepDelay);
        }

        // Notes something sent to the guest for the next step of the test report.
        private void Sent(string what)
        {
            if (_sent.Length > 0)
            {
                _sent.Append(", ");
            }
            _sent.Append(what);
        }

        // Holds a modifier over one key.
        private void Chord(HostKey modifier, HostKey key)
        {
            IInputMachine input = _machine;
            input.KeyDown(modifier);
            _machine.Run(100_000);
            input.KeyDown(key);
            _machine.Run(100_000);
            input.KeyUp(key);
            _machine.Run(100_000);
            input.KeyUp(modifier);
            _machine.Run(300_000);
        }

        // The frame now, copied.
        private uint[] Frame()
        {
            uint[]? frame = _machine.Video.GetDisplayBuffer();
            if (frame == null)
            {
                return Array.Empty<uint>();
            }
            int count = _machine.Video.Capabilities.Width * _machine.Video.Capabilities.Height;
            uint[] copy = new uint[count];
            Array.Copy(frame, copy, count);
            return copy;
        }

        // How many pixels differ; every pixel when the sizes differ.
        private static int Changed(uint[] a, uint[] b)
        {
            if (a.Length != b.Length)
            {
                return int.MaxValue;
            }
            int changed = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if ((a[i] & 0x00FF_FFFFu) != (b[i] & 0x00FF_FFFFu))
                {
                    changed++;
                }
            }
            return changed;
        }
    }
}
