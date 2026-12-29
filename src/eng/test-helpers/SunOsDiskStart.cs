//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using NUnit.Framework;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// Starts SunOS from a hard disk on a Sun, as its owner does: once with an empty settings memory,
    /// and from then on by switching it on.
    /// </summary>
    /// <remarks>
    /// Three power-ons on one disk and one NVRAM file:
    ///  1. a new machine: the PROM sets <c>diag-switch?</c> true and tries the network; L1-A stops it
    ///     and <c>setenv diag-switch? false</c> is typed on the machine's own keyboard;
    ///  2. nothing is typed: SunOS comes to its login; root logs in and halts;
    ///  3. nothing is typed: SunOS comes to its login again and finds nothing to repair.
    /// A Sun with a keyboard but no screen writes to its serial terminal ttya and still reads the
    /// keyboard; its text is taken from there.
    /// All times are the machine's own.
    /// </remarks>
    internal sealed class SunOsDiskStart
    {
        /// <summary>SunOS disks are looked for at SCSI target 3, the PROM's <c>disk</c>.</summary>
        private const int DiskTarget = 3;

        private const long PollNanoseconds = 250_000_000;

        private readonly MachineMaker _make;
        private readonly string _name;
        private readonly string _disk;
        private readonly string _nvramFolder;

        // The machine LogIn started, how its screen is read, and how many commands it was given.
        private MachineBase? _machine;
        private SunScreenText? _screen;
        private int _commands;
        private readonly bool _onTtya;

        // What the machine that runs now has sent to ttya, without the carriage returns.
        private readonly StringBuilder _ttya = new StringBuilder();

        // Up to where _ttya has been searched: an answer can come while its line is still being typed.
        private int _ttyaSearched;

        /// <summary>
        /// Makes the machine under test, with its boot PROM and no disk.
        /// </summary>
        /// <returns>
        /// The machine.
        /// </returns>
        public delegate MachineBase MachineMaker();

        /// <summary>
        /// Reads where the pointer on the machine's screen is.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <returns>
        /// Dots from the left and from the top.
        /// </returns>
        public delegate (int X, int Y) PointerReader(MachineBase machine);

        /// <summary>
        /// Prepares a run.
        /// </summary>
        /// <param name="name">
        /// The machine's name, for messages and picture files.
        /// </param>
        /// <param name="make">
        /// Makes the machine.
        /// </param>
        /// <param name="disk">
        /// A copy of a SunOS disk that was halted cleanly. It is written to.
        /// </param>
        /// <param name="nvramFolder">
        /// An empty folder for the machine's NVRAM file.
        /// </param>
        /// <param name="onTtya">
        /// The machine has no screen, so its text comes on ttya.
        /// </param>
        public SunOsDiskStart(string name, MachineMaker make, string disk, string nvramFolder, bool onTtya = false)
        {
            _onTtya = onTtya;
            _name = name;
            _make = make;
            _disk = disk;
            _nvramFolder = nvramFolder;
        }

        /// <summary>
        /// Runs the three power-ons.
        /// </summary>
        /// <param name="secondsToTheNetwork">
        /// How long after power-on a new machine is certain to be trying the network.
        /// </param>
        /// <param name="secondsToTheLogin">
        /// The longest a start from the disk may take.
        /// </param>
        /// <param name="savePicture">
        /// Saves the display's picture under a name, or <see langword="null"/> for none. Not called for ttya.
        /// </param>
        public void Check(double secondsToTheNetwork, double secondsToTheLogin, Action<IDisplayChip, string>? savePicture)
        {
            SunScreenText screen = new SunScreenText();
            SetTheNvram(screen, secondsToTheNetwork);

            MachineBase second = PowerOn();
            string start = RunUntil(second, screen, "login:", secondsToTheLogin);
            Assert.That(start, Does.Contain("SunOS Release 4.1.4"), $"{_name}: what started");
            if (!_onTtya)
            {
                savePicture?.Invoke(DisplayOf(second), _name + "-sunos-login");
            }
            TypeLine(second, "root");
            RunUntil(second, screen, "# ", 60);
            TypeLine(second, "halt");
            RunUntil(second, screen, "Halted", 120);
            RunSeconds(second, 5);
            PowerOff(second);

            MachineBase third = PowerOn();
            string again = RunUntil(third, screen, "login:", secondsToTheLogin);
            PowerOff(third);
            TestContext.Out.WriteLine(again);
            Assert.That(again, Does.Contain("is stable"), $"{_name}: the file system check");
            Assert.That(again, Does.Not.Contain("rebooting"), $"{_name}: the file system check restarted the machine");
            Assert.That(again, Does.Not.Contain("SALVAGED"), $"{_name}: the file system check repaired the disk");
        }

        /// <summary>
        /// Starts SunOS and SunView, moves the mouse as a hand does, and checks that SunView's pointer
        /// follows.
        /// </summary>
        /// <param name="secondsToTheNetwork">
        /// How long after power-on a new machine is certain to be trying the network.
        /// </param>
        /// <param name="secondsToTheLogin">
        /// The longest a start from the disk may take.
        /// </param>
        /// <param name="pointer">
        /// Reads where the pointer is.
        /// </param>
        /// <param name="savePicture">
        /// Saves the display's picture under a name, or <see langword="null"/> for none.
        /// </param>
        /// <remarks>
        /// SunOS opens the mouse line at 9600 bits per second and goes down to 4800 and 1200 by the
        /// breaks it then sees. After a change of speed it throws away some reports of the mouse (13
        /// at 1200, read in its mouse driver), so the first second of a movement does nothing: one
        /// big step proves nothing here.
        /// </remarks>
        public void CheckSunViewPointer(double secondsToTheNetwork, double secondsToTheLogin, PointerReader pointer, Action<IDisplayChip, string>? savePicture)
        {
            const double reportSeconds = 1.0 / 24;      // 5 characters of 10 bits at 1200 bits per second
            SunScreenText screen = new SunScreenText();
            SetTheNvram(screen, secondsToTheNetwork);

            MachineBase machine = PowerOn();
            RunUntil(machine, screen, "login:", secondsToTheLogin);
            TypeLine(machine, "root");
            RunUntil(machine, screen, "# ", 60);
            TypeLine(machine, "sunview");
            (int X, int Y) middle = (1152 / 2, 900 / 2);
            long end = Now(machine) + 60_000_000_000L;
            while (pointer(machine) != middle && Now(machine) < end)
            {
                RunSeconds(machine, 0.25);
            }
            Assert.That(pointer(machine), Is.EqualTo(middle), $"{_name}: SunView shows its pointer in the middle");
            RunSeconds(machine, 10);

            IPointerInputMachine mouse = (IPointerInputMachine)machine;
            for (int i = 0; i < 48; i++)
            {
                mouse.MovePointer(3, 2, false, false);
                RunSeconds(machine, reportSeconds);
            }
            RunSeconds(machine, 1);
            (int X, int Y) moved = pointer(machine);
            savePicture?.Invoke(DisplayOf(machine), _name + "-sunview-pointer");
            Assert.That(moved.X, Is.InRange(middle.X + 30, 1151), $"{_name}: the pointer went to the right");
            Assert.That(moved.Y, Is.InRange(middle.Y + 20, 899), $"{_name}: the pointer went down");

            mouse.MovePointer(-20, -20, false, false);
            RunSeconds(machine, 1);
            (int X, int Y) back = pointer(machine);
            Assert.That(back.X, Is.LessThan(moved.X), $"{_name}: one step follows at once now");
            Assert.That(back.Y, Is.LessThan(moved.Y), $"{_name}: one step follows at once now");
            PowerOff(machine);
        }

        /// <summary>
        /// Starts SunOS on a machine with two screens and SunView on the second one, while the first
        /// keeps the console's text.
        /// </summary>
        /// <param name="secondsToTheNetwork">
        /// How long after power-on a new machine is certain to be trying the network.
        /// </param>
        /// <param name="secondsToTheLogin">
        /// The longest a start from the disk may take.
        /// </param>
        /// <param name="kernelLines">
        /// What the kernel says about the two cards while it starts.
        /// </param>
        /// <param name="device">
        /// The second screen's device, "cgthree0".
        /// </param>
        /// <param name="savePicture">
        /// Saves a display's picture under a name.
        /// </param>
        public void CheckSunViewOnTheSecondScreen(double secondsToTheNetwork, double secondsToTheLogin, string[] kernelLines, string device, Action<IDisplayChip, string> savePicture)
        {
            const int DotsOfSunView = 200_000;      // its grey background alone lights half of 1152 x 900
            SunScreenText screen = new SunScreenText();
            SetTheNvram(screen, secondsToTheNetwork);

            MachineBase machine = PowerOn();
            IReadOnlyList<IDisplayChip> screens = ((IMultiDisplayMachine)machine).Displays;
            Assert.That(screens, Has.Count.EqualTo(2), $"{_name}: the screens");
            string start = RunUntil(machine, screen, "login:", secondsToTheLogin);
            TestContext.Out.WriteLine(start);
            for (int i = 0; i < kernelLines.Length; i++)
            {
                Assert.That(start, Does.Contain(kernelLines[i]), $"{_name}: what the kernel found");
            }
            TypeLine(machine, "root");
            RunUntil(machine, screen, "# ", 60);
            TypeLine(machine, "cd /dev; MAKEDEV cgsix0 cgsix1 cgthree0; cd /; echo made");
            RunSeconds(machine, 10);
            Assert.That(SunScreenSlotCheck.DrawnDots(screens[1]), Is.LessThan(DotsOfSunView), $"{_name}: the second screen before SunView");

            TypeLine(machine, "sunview -d /dev/" + device);
            long end = Now(machine) + 90_000_000_000L;
            while (SunScreenSlotCheck.DrawnDots(screens[1]) < DotsOfSunView && Now(machine) < end)
            {
                RunSeconds(machine, 1);
            }
            RunSeconds(machine, 15);
            string text = screen.Read(screens[0]);
            TestContext.Out.WriteLine(text);
            savePicture(screens[0], _name + "-two-screens-console");
            savePicture(screens[1], _name + "-two-screens-sunview");
            Assert.That(SunScreenSlotCheck.DrawnDots(screens[1]), Is.GreaterThan(DotsOfSunView), $"{_name}: SunView on the second screen");
            Assert.That(text, Does.Contain("sunview -d /dev/" + device), $"{_name}: the first screen keeps the console");
            PowerOff(machine);
        }

        /// <summary>
        /// Starts the machine and logs in as root, for <see cref="Command"/>.
        /// </summary>
        /// <param name="secondsToTheNetwork">
        /// How long after power-on a new machine is certain to be trying the network.
        /// </param>
        /// <param name="secondsToTheLogin">
        /// The longest a start from the disk may take.
        /// </param>
        public void LogIn(double secondsToTheNetwork, double secondsToTheLogin)
        {
            _screen = new SunScreenText();
            SetTheNvram(_screen, secondsToTheNetwork);
            _machine = PowerOn();
            LogInAtThePrompt(secondsToTheLogin);
        }

        /// <summary>
        /// Types a command and waits for its end.
        /// </summary>
        /// <param name="line">
        /// The command.
        /// </param>
        /// <param name="seconds">
        /// The longest it may take. Not used when it is not waited for.
        /// </param>
        /// <param name="wait">
        /// False for a line that a program reads, which has no end of its own.
        /// </param>
        /// <returns>
        /// What was on the screen while it ran.
        /// </returns>
        public string Command(string line, double seconds, bool wait = true)
        {
            if (!wait)
            {
                TypeLine(_machine!, line);
                return "";
            }
            // The quotes keep the typed line from looking like the answer.
            int number = ++_commands;
            TypeLine(_machine!, $"{line}; echo do''ne{number}");
            return RunUntil(_machine!, _screen!, $"done{number}", seconds);
        }

        /// <summary>
        /// Presses Control-D, the end of what a program reads.
        /// </summary>
        public void EndOfInput()
        {
            IInputMachine keys = (IInputMachine)_machine!;
            keys.KeyDown(HostKey.LeftCtrl);
            RunSeconds(_machine!, 0.1);
            keys.KeyDown(HostKey.D);
            RunSeconds(_machine!, 0.1);
            keys.KeyUp(HostKey.D);
            keys.KeyUp(HostKey.LeftCtrl);
            RunSeconds(_machine!, 1);
        }

        /// <summary>
        /// Restarts SunOS with its own command and logs in again.
        /// </summary>
        /// <param name="secondsToTheLogin">
        /// The longest it may take.
        /// </param>
        public void Reboot(double secondsToTheLogin)
        {
            TypeLine(_machine!, "clear; reboot");
            RunUntil(_machine!, _screen!, "rebooted by", 120);
            RunSeconds(_machine!, 5);
            LogInAtThePrompt(secondsToTheLogin);
        }

        /// <summary>
        /// Halts SunOS and switches the machine off.
        /// </summary>
        public void Halt()
        {
            TypeLine(_machine!, "halt");
            RunUntil(_machine!, _screen!, "Halted", 120);
            RunSeconds(_machine!, 5);
            PowerOff(_machine!);
        }

        private void LogInAtThePrompt(double secondsToTheLogin)
        {
            RunUntil(_machine!, _screen!, "login:", secondsToTheLogin);
            TypeLine(_machine!, "root");
            RunUntil(_machine!, _screen!, "# ", 60);
        }

        // The first power-on, with an empty settings memory.
        private void SetTheNvram(SunScreenText screen, double secondsToTheNetwork)
        {
            MachineBase first = PowerOn();
            RunSeconds(first, secondsToTheNetwork);
            PressStopA(first);
            if (!_onTtya)
            {
                Type(first, "\\ " + SunScreenText.Alphabet);
                screen.Learn(DisplayOf(first), "ok \\ " + SunScreenText.Alphabet);
                PressReturn(first);
            }
            TypeLine(first, "setenv diag-switch? false");
            RunSeconds(first, 2);
            Assert.That(_onTtya ? _ttya.ToString() : screen.Read(DisplayOf(first)), Does.Contain("setenv diag-switch? false").And.Not.Contain("Unknown"),
                $"{_name}: the setting was not typed at ok");
            PowerOff(first);
        }

        private MachineBase PowerOn()
        {
            MachineBase machine = _make();
            machine.NvramDirectoryOverride = _nvramFolder;
            machine.LoadNonVolatileMemory();
            _ttya.Clear();
            _ttyaSearched = 0;
            if (_onTtya)
            {
                ((IConsoleHost)machine).PrimaryConsole.OnByteOutput += TakeTtyaByte;
            }
            Assert.That(((IStorageMountable)machine).MountFile("scsi0", DiskTarget, _disk, readOnly: false), Is.True, $"{_name}: mount");
            machine.Reset();
            return machine;
        }

        private void TakeTtyaByte(byte value)
        {
            if (value != '\r')
            {
                _ttya.Append((char)value);
            }
        }

        private static void PowerOff(MachineBase machine)
        {
            machine.SaveNonVolatileMemory();
            ((IStorageMountable)machine).Unmount("scsi0", DiskTarget);
        }

        private static IDisplayChip DisplayOf(MachineBase machine) => ((IGraphicsMachine)machine).Display;

        private static long Now(MachineBase machine)
        {
            return machine.DeviceScheduler!.NanosecondsAtTick(machine.DeviceScheduler.CurrentTick);
        }

        private static void RunSeconds(MachineBase machine, double seconds)
        {
            long end = Now(machine) + (long)(seconds * 1e9);
            while (Now(machine) < end)
            {
                machine.Run(2000);
            }
        }

        private string RunUntilOnTtya(MachineBase machine, string text, double seconds)
        {
            long end = Now(machine) + (long)(seconds * 1e9);
            while (Now(machine) < end)
            {
                RunSeconds(machine, PollNanoseconds / 1e9);
                string now = _ttya.ToString(_ttyaSearched, _ttya.Length - _ttyaSearched);
                int place = now.IndexOf(text, StringComparison.Ordinal);
                if (place >= 0)
                {
                    _ttyaSearched += place + text.Length;
                    return now;
                }
            }
            Assert.Fail($"{_name}: \"{text}\" did not come on ttya in {seconds} machine seconds; it showed:\n{_ttya}");
            return "";
        }

        // Every line that was on the screen while it ran, once each, in the order they came.
        private string RunUntil(MachineBase machine, SunScreenText screen, string text, double seconds)
        {
            if (_onTtya)
            {
                return RunUntilOnTtya(machine, text, seconds);
            }
            HashSet<string> seen = new HashSet<string>();
            StringBuilder lines = new StringBuilder();
            long end = Now(machine) + (long)(seconds * 1e9);
            while (Now(machine) < end)
            {
                RunSeconds(machine, PollNanoseconds / 1e9);
                string now = screen.Read(DisplayOf(machine));
                string[] rows = now.Split('\n');
                for (int i = 0; i < rows.Length; i++)
                {
                    if (rows[i].Length != 0 && seen.Add(rows[i]))
                    {
                        lines.Append(rows[i]).Append('\n');
                    }
                }
                if (now.Contains(text, StringComparison.Ordinal))
                {
                    return lines.ToString();
                }
            }
            Assert.Fail($"{_name}: \"{text}\" did not come on the screen in {seconds} machine seconds; the screen showed:\n{lines}");
            return "";
        }

        // The Sun's L1 key is F11 on the host.
        private static void PressStopA(MachineBase machine)
        {
            IInputMachine keys = (IInputMachine)machine;
            keys.KeyDown(HostKey.F11);
            RunSeconds(machine, 0.1);
            keys.KeyDown(HostKey.A);
            RunSeconds(machine, 0.1);
            keys.KeyUp(HostKey.A);
            keys.KeyUp(HostKey.F11);
            RunSeconds(machine, 2);
        }

        private static void TypeLine(MachineBase machine, string line)
        {
            Type(machine, line);
            PressReturn(machine);
        }

        private static void Type(MachineBase machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                ((IInputMachine)machine).TextInput(text[i]);
                RunSeconds(machine, 0.1);
            }
            RunSeconds(machine, 0.5);
        }

        private static void PressReturn(MachineBase machine)
        {
            IInputMachine keys = (IInputMachine)machine;
            keys.KeyDown(HostKey.Return);
            RunSeconds(machine, 0.1);
            keys.KeyUp(HostKey.Return);
            RunSeconds(machine, 0.5);
        }
    }

    /// <summary>
    /// Reads the text a Sun's PROM and SunOS write on a 1152 x 900 screen.
    /// </summary>
    /// <remarks>
    /// The PROM draws both: 34 lines of 80 characters, 12 x 22 dots each, in the middle of the
    /// screen (measured on the LX, 2026-12-28). The shapes of the characters are not kept here: a
    /// line with known text is typed at the PROM's prompt, and <see cref="Learn"/> takes them from
    /// the screen.
    /// </remarks>
    internal sealed class SunScreenText
    {
        /// <summary>
        /// The characters that are learned. With the prompt they fit one line.
        /// </summary>
        public const string Alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789:.,-/#?%";

        private const int ScreenWidth = 1152;
        private const int ScreenHeight = 900;
        private const int CellWidth = 12;
        private const int CellHeight = 22;
        private const int Columns = 80;
        private const int Rows = 34;
        private const int Left = (ScreenWidth - (Columns * CellWidth)) / 2;
        private const int Top = (ScreenHeight - (Rows * CellHeight)) / 2;

        private readonly Dictionary<ulong, char> _shapes = new Dictionary<ulong, char>();

        /// <summary>
        /// Learns the shapes of the characters from the lowest line on the screen.
        /// </summary>
        /// <param name="display">
        /// The screen.
        /// </param>
        /// <param name="line">
        /// What that line says.
        /// </param>
        public void Learn(IDisplayChip display, string line)
        {
            uint[] pixels = PixelsOf(display);
            ulong blank = Shape(pixels, -1, 0);
            int row = Rows - 1;
            while (row >= 0 && Shape(pixels, row, 0) == blank)
            {
                row--;
            }
            Assert.That(row, Is.GreaterThanOrEqualTo(0), "the screen is empty");
            _shapes.Clear();
            _shapes[blank] = ' ';
            for (int i = 0; i < line.Length; i++)
            {
                ulong shape = Shape(pixels, row, i);
                Assert.That(_shapes.TryGetValue(shape, out char known) && known != line[i], Is.False,
                    $"line {row} of the screen does not say \"{line}\": place {i} looks like '{known}'");
                _shapes[shape] = line[i];
            }
        }

        /// <summary>
        /// Reads the whole screen.
        /// </summary>
        /// <param name="display">
        /// The screen.
        /// </param>
        /// <returns>
        /// The lines, with the blanks at their ends cut off; a shape that was not learned is
        /// <c>~</c>, and the last blank before the cursor is kept.
        /// </returns>
        public string Read(IDisplayChip display)
        {
            uint[] pixels = PixelsOf(display);
            StringBuilder text = new StringBuilder();
            StringBuilder line = new StringBuilder();
            for (int row = 0; row < Rows; row++)
            {
                line.Clear();
                for (int column = 0; column < Columns; column++)
                {
                    line.Append(_shapes.TryGetValue(Shape(pixels, row, column), out char c) ? c : '~');
                }
                text.Append(line.ToString().TrimEnd(' ')).Append('\n');
            }
            return text.ToString();
        }

        private static uint[] PixelsOf(IDisplayChip display)
        {
            Assert.That(display.Capabilities.Width, Is.EqualTo(ScreenWidth), "screen width");
            uint[]? pixels = display.GetDisplayBuffer();
            Assert.That(pixels, Is.Not.Null, "the screen has no picture");
            return pixels!;
        }

        // The dots of one character that differ from the screen's border, as one number. Row -1 is
        // the border above the text: a blank.
        private static ulong Shape(uint[] pixels, int row, int column)
        {
            // Not the dot in the corner: after a reboot the PROM leaves the four bytes 01 23 45 67 of its
            // test of the video memory there (LX, measured 2026-12-29).
            uint background = pixels[Top / 2 * ScreenWidth];
            ulong shape = 14695981039346656037UL;
            int at = ((Top + (row * CellHeight)) * ScreenWidth) + Left + (column * CellWidth);
            for (int y = 0; y < CellHeight; y++)
            {
                uint dots = 0;
                for (int x = 0; x < CellWidth; x++)
                {
                    dots = (dots << 1) | (pixels[at + x] == background ? 0u : 1u);
                }
                shape = (shape ^ dots) * 1099511628211UL;
                at += ScreenWidth;
            }
            return shape;
        }
    }
}
