//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Sun;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// The screens of a Sun-3/60: the black and white one on the board and the card in the P4 connector.
    /// </summary>
    /// <remarks>
    /// The two stand side by side in the board's memory, so both can be in use at the same time: the
    /// built-in screen from FF000000 to FF1FFFFF, a P4 card from FF200000 up. SunOS then has bwtwo0 on
    /// the board and cgfour0 with bwtwo1, its overlay, on the card (Sun Field Engineer Handbook,
    /// VID/GRA-33). A place without its screen gives a bus error, which is how the boot PROM and SunOS
    /// see that nothing is there.
    /// </remarks>
    public sealed class Sun3Screens
    {
        // ── Fields ──

        private readonly SystemBus.SystemBus _bus;
        private readonly MemoryMapper _memory;
        private readonly RegisterClock _registerClock;
        private readonly SetLine _setInterrupt;
        private readonly SunCgSix.EmulatedNanosecondsSource _time;
        private readonly SunBwTwo _builtIn;
        private readonly Sun3BwTwoWindowAbsorb _builtInWindow;
        private readonly List<IDisplayChip> _screens = new List<IDisplayChip>(2);
        private SunCgFour? _cgFour;
        private Sun3BwTwoWindowAbsorb? _cgFourWindow;
        private SunCgEight? _cgEight;
        private Sun3BwTwoWindowAbsorb? _cgEightWindow;
        private SunCgSix? _cgSix;
        private Sun3BwTwoWindowAbsorb? _cgSixWindow;
        private bool _hasBuiltIn = true;
        private Sun3P4Card _card;
        private bool _builtInAsks;
        private bool _cgFourAsks;
        private bool _cgSixAsks;
        private bool _cgEightAsks;

        // ── Constants ──

        /// <summary>
        /// The setting of the built-in screen.
        /// </summary>
        public const string BuiltInOption = "screen";

        /// <summary>
        /// The setting of the P4 connector.
        /// </summary>
        public const string CardOption = "p4";

        /// <summary>
        /// The built-in screen is there.
        /// </summary>
        public const string OnValue = "on";

        /// <summary>
        /// The board has no screen of its own.
        /// </summary>
        public const string OffValue = "off";

        /// <summary>
        /// The P4 connector is empty.
        /// </summary>
        public const string EmptyValue = "empty";

        /// <summary>
        /// A CG4 is in the P4 connector.
        /// </summary>
        public const string CgFourValue = "cgfour";

        /// <summary>
        /// A CG6 is in the P4 connector.
        /// </summary>
        public const string CgSixValue = "cgsix";

        /// <summary>
        /// A CG8 is in the P4 connector.
        /// </summary>
        public const string CgEightValue = "cgeight";

        /// <summary>
        /// Vertical syncs per second (cgfour(4S), bwtwo(4S): 66 Hz).
        /// </summary>
        public const double RefreshHz = 66.0;

        // bw2reg.h; the monitor sense byte is 1C0000 further on.
        private const uint BuiltInBase = 0xFF00_0000;
        private const uint BuiltInRegister = 0xFF30_0000;
        private const uint BuiltInMonitorSense = 0xFF1C_0000;
        private const uint BuiltInWindowSize = 0x0020_0000;

        // cg4reg.h and p4reg.h: the places count from the P4 register at FF300000.
        private const uint ColourMapBase = 0xFF20_0000;
        private const uint OverlayBase = 0xFF40_0000;
        private const uint EnableBase = 0xFF60_0000;
        private const uint ColourBase = 0xFF80_0000;
        private const uint CardWindowSize = 0x0070_0000;
        // cg8reg.h: the same places, with four bytes for a pixel.
        private const uint CgEightWindowSize = 0x00A0_0000;

        // cg6reg.h: CG6_ADDR_CMAP is the first place a P4 card answers at.
        private const uint CgSixRegisters = 0xFF20_0000;
        private const uint CgSixMemory = 0xFF80_0000;

        // eed_console, SunOS 4.1.3 sys/stand/mon/h/eeprom.h.
        private const byte ConsoleBuiltIn = 0x00;
        private const byte ConsoleSerialA = 0x10;
        private const byte ConsoleColour = 0x12;
        private const byte ConsoleP4 = 0x20;

        // ── Delegates ──

        /// <summary>
        /// Gives a chip its clock from the machine's scheduler.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <param name="hertz">
        /// Its rate.
        /// </param>
        /// <param name="name">
        /// Its name in the list of clocks.
        /// </param>
        public delegate void RegisterClock(ISchedulableDevice chip, double hertz, string name);

        /// <summary>
        /// Sets an interrupt line.
        /// </summary>
        /// <param name="asserted">
        /// Whether the line is active.
        /// </param>
        public delegate void SetLine(bool asserted);

        // ── Constructors ──

        /// <summary>
        /// Puts the built-in screen on the board and leaves the P4 connector empty.
        /// </summary>
        /// <param name="bus">
        /// The machine's bus.
        /// </param>
        /// <param name="memory">
        /// The memory space of the board, where the screens stand.
        /// </param>
        /// <param name="registerClock">
        /// Gives a chip its clock.
        /// </param>
        /// <param name="setInterrupt">
        /// The video interrupt, which the screens share (SunOS conf.common/master: priority 4 for each).
        /// </param>
        /// <param name="time">
        /// The machine's time; the CG6 counts its lines with it.
        /// </param>
        public Sun3Screens(SystemBus.SystemBus bus, MemoryMapper memory, RegisterClock registerClock, SetLine setInterrupt,
            SunCgSix.EmulatedNanosecondsSource time)
        {
            _bus = bus;
            _memory = memory;
            _registerClock = registerClock;
            _setInterrupt = setInterrupt;
            _time = time;

            _builtIn = new SunBwTwo(SunBwTwo.BwTwoType.P4, SunBwTwo.P4_ID_BWTWO, "BWTWO");
            _builtIn.SetVramBaseAddress(BuiltInBase);
            _builtIn.SetRegisterBaseAddress(BuiltInRegister);
            _builtIn.SetMonitorSenseBaseAddress(BuiltInMonitorSense);
            // The chip's P4 register stays off the bus: FF300000 is the register of the card in the
            // P4 connector, and with one there SunOS finds a second bwtwo that does not exist.
            _memory.InstallDevice(_builtIn.Vram, _builtIn.Name + "_VRAM");
            if (_builtIn.MonitorSense != null)
            {
                _memory.InstallDevice(_builtIn.MonitorSense, _builtIn.Name + "_MONSENSE");
            }
            // The PROM clears 256 KB from FF000000, twice what the chip has; the holes must answer.
            _builtInWindow = new Sun3BwTwoWindowAbsorb(BuiltInBase, BuiltInWindowSize);
            _memory.InstallDevice(_builtInWindow, _builtInWindow.Name);
            _bus.RegisterDevice(_builtIn);
            _registerClock(_builtIn, RefreshHz, "SunBwTwo (framebuffer, 66 Hz VSYNC)");
            _builtIn.OnIRQ += SetBuiltInInterrupt;
            ListScreens();
        }

        // ── Properties ──

        /// <summary>
        /// The screen on the board, also when it is switched off.
        /// </summary>
        public SunBwTwo BuiltIn => _builtIn;

        /// <summary>
        /// Whether the board has its own screen.
        /// </summary>
        public bool HasBuiltIn => _hasBuiltIn;

        /// <summary>
        /// The card in the P4 connector.
        /// </summary>
        public Sun3P4Card Card => _card;

        /// <summary>
        /// The CG4, or null until one was fitted for the first time.
        /// </summary>
        public SunCgFour? CgFour => _cgFour;

        /// <summary>
        /// The CG6, or null until one was fitted for the first time.
        /// </summary>
        public SunCgSix? CgSix => _cgSix;

        /// <summary>
        /// The CG8, or null until one was fitted for the first time.
        /// </summary>
        public SunCgEight? CgEight => _cgEight;

        /// <summary>
        /// Every screen in use, the one on the board first.
        /// </summary>
        public IReadOnlyList<IDisplayChip> Screens => _screens;

        // ── Public methods ──

        /// <summary>
        /// The name of a screen for its tab.
        /// </summary>
        /// <param name="index">
        /// Its place in <see cref="Screens"/>.
        /// </param>
        /// <returns>
        /// The name.
        /// </returns>
        public string NameOfScreen(int index)
        {
            if (ReferenceEquals(_screens[index], _builtIn)) return "Built-in screen";
            return _card switch
            {
                Sun3P4Card.CgSix => "CG6 (P4)",
                Sun3P4Card.CgEight => "CG8 (P4)",
                _ => "CG4 (P4)",
            };
        }

        /// <summary>
        /// Reads the settings of the two places and fits what they say.
        /// </summary>
        /// <param name="args">
        /// The machine's arguments; the others are left alone.
        /// </param>
        /// <returns>
        /// Whether a screen was put in or taken out; the machine must then be reset.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when a value is not known.
        /// </exception>
        public bool ApplyOptions(string[] args)
        {
            bool builtIn = _hasBuiltIn;
            Sun3P4Card card = _card;
            for (int i = 0; i < args.Length; i++)
            {
                string? value = ValueOf(args[i], BuiltInOption);
                if (value != null)
                {
                    builtIn = value switch
                    {
                        OnValue => true,
                        OffValue => false,
                        _ => throw new ArgumentException($"The Sun-3 has no screen setting \"{value}\"; the values are {OnValue} and {OffValue}."),
                    };
                }
                value = ValueOf(args[i], CardOption);
                if (value != null)
                {
                    card = value switch
                    {
                        EmptyValue => Sun3P4Card.Empty,
                        CgFourValue => Sun3P4Card.CgFour,
                        CgSixValue => Sun3P4Card.CgSix,
                        CgEightValue => Sun3P4Card.CgEight,
                        _ => throw new ArgumentException($"The Sun-3 has no P4 card \"{value}\"; the values are {EmptyValue}, {CgFourValue}, {CgSixValue} and {CgEightValue}."),
                    };
                }
            }
            return Fit(builtIn, card);
        }

        /// <summary>
        /// Puts screens in and takes the others out.
        /// </summary>
        /// <param name="builtIn">
        /// Whether the board has its own screen.
        /// </param>
        /// <param name="card">
        /// The card in the P4 connector.
        /// </param>
        /// <returns>
        /// Whether anything changed.
        /// </returns>
        public bool Fit(bool builtIn, Sun3P4Card card)
        {
            if (builtIn == _hasBuiltIn && card == _card) return false;
            _hasBuiltIn = builtIn;
            _card = card;

            _builtIn.IsEnabled = builtIn;
            _builtIn.Vram.IsEnabled = builtIn;
            if (_builtIn.MonitorSense != null) _builtIn.MonitorSense.IsEnabled = builtIn;
            _builtInWindow.IsEnabled = builtIn;

            bool cgFour = card == Sun3P4Card.CgFour;
            if (cgFour && _cgFour == null) MakeCgFour();
            if (_cgFour != null) Switch(_cgFour, _cgFourWindow!, cgFour);

            bool cgEight = card == Sun3P4Card.CgEight;
            if (cgEight && _cgEight == null) MakeCgEight();
            if (_cgEight != null) Switch(_cgEight, _cgEightWindow!, cgEight);

            bool cgSix = card == Sun3P4Card.CgSix;
            if (cgSix && _cgSix == null) MakeCgSix();
            if (_cgSix != null)
            {
                _cgSix.IsEnabled = cgSix;
                _cgSix.Vram.IsEnabled = cgSix;
                _cgSixWindow!.IsEnabled = cgSix;
            }

            ListScreens();
            return true;
        }

        /// <summary>
        /// The console byte for the EEPROM, so that it names a screen that is there.
        /// </summary>
        /// <param name="chosen">
        /// The byte the software in the machine set.
        /// </param>
        /// <returns>
        /// The same byte when its console is there, else that of a screen that is, else serial port A.
        /// </returns>
        public byte ConsoleFor(byte chosen)
        {
            bool isThere = chosen switch
            {
                ConsoleBuiltIn => _hasBuiltIn,
                ConsoleColour => _card == Sun3P4Card.CgFour,
                ConsoleP4 => _card != Sun3P4Card.Empty,
                _ => true,
            };
            if (isThere) return chosen;
            if (_hasBuiltIn) return ConsoleBuiltIn;
            return _card switch
            {
                Sun3P4Card.Empty => ConsoleSerialA,
                Sun3P4Card.CgFour => ConsoleColour,
                _ => ConsoleP4,
            };
        }

        /// <summary>
        /// Resets the chips.
        /// </summary>
        public void Reset()
        {
            _builtIn.Reset();
            _cgFour?.Reset();
            _cgSix?.Reset();
            _cgEight?.Reset();
        }

        // ── Private methods ──

        private static string? ValueOf(string arg, string option)
        {
            if (arg == null || !arg.StartsWith("--" + option + "=", StringComparison.OrdinalIgnoreCase)) return null;
            string value = arg.Substring(option.Length + 3).Trim().ToLowerInvariant();
            return value.Length == 0 ? null : value;
        }

        private void ListScreens()
        {
            _screens.Clear();
            if (_hasBuiltIn) _screens.Add(_builtIn);
            if (_card == Sun3P4Card.CgFour) _screens.Add(_cgFour!);
            if (_card == Sun3P4Card.CgSix) _screens.Add(_cgSix!);
            if (_card == Sun3P4Card.CgEight) _screens.Add(_cgEight!);
        }

        private static void Switch(SunP4ColourCard card, Sun3BwTwoWindowAbsorb window, bool on)
        {
            card.IsEnabled = on;
            card.Overlay.IsEnabled = on;
            card.Enable.IsEnabled = on;
            card.Color.IsEnabled = on;
            window.IsEnabled = on;
        }

        private void MakeCgFour()
        {
            _cgFour = new SunCgFour("CGFOUR");
            _cgFourWindow = Install(_cgFour, CardWindowSize, "Sun-3 CG4 7MB Window Absorb");
            _cgFour.OnIRQ += SetCgFourInterrupt;
        }

        private void MakeCgEight()
        {
            _cgEight = new SunCgEight("CGEIGHT");
            _cgEightWindow = Install(_cgEight, CgEightWindowSize, "Sun-3 CG8 10MB Window Absorb");
            _cgEight.OnIRQ += SetCgEightInterrupt;
        }

        // SunOS loads the colour map from the interrupt of the card's vertical sync.
        private Sun3BwTwoWindowAbsorb Install(SunP4ColourCard card, uint windowSize, string windowName)
        {
            card.SetRegisterBaseAddress(ColourMapBase);
            card.SetOverlayBaseAddress(OverlayBase);
            card.SetEnableBaseAddress(EnableBase);
            card.SetColorBaseAddress(ColourBase);
            _memory.InstallDevice(card, card.Name);
            _memory.InstallDevice(card.Overlay, card.Name + "_OVERLAY");
            _memory.InstallDevice(card.Enable, card.Name + "_ENABLE");
            _memory.InstallDevice(card.Color, card.Name + "_COLOR");
            // The holes between the parts read 0.
            Sun3BwTwoWindowAbsorb window = new Sun3BwTwoWindowAbsorb(ColourMapBase, windowSize, 0x00, windowName);
            _memory.InstallDevice(window, window.Name);
            _bus.RegisterDevice(card);
            _registerClock(card, RefreshHz, card.Name + " (colour framebuffer, 66 Hz VSYNC)");
            return window;
        }

        private void MakeCgSix()
        {
            SunCgSix card = new SunCgSix(1, "CGSIX");
            card.SetRegisterBaseAddress(CgSixRegisters);
            card.SetVramBaseAddress(CgSixMemory);
            // The PROM waits for the vertical sync before it turns the video on.
            card.TimeSource = _time;
            _memory.InstallDevice(card, card.Name);
            _memory.InstallDevice(card.Vram, card.Name + "_VRAM");
            _cgSixWindow = new Sun3BwTwoWindowAbsorb(CgSixRegisters, CardWindowSize, 0xFF, "Sun-3 CG6 7MB Window Absorb");
            _memory.InstallDevice(_cgSixWindow, _cgSixWindow.Name);
            _bus.RegisterDevice(card);
            _registerClock(card, RefreshHz, "SunCgSix (colour framebuffer, 66 Hz VSYNC)");
            card.OnIRQ += SetCgSixInterrupt;
            _cgSix = card;
        }

        private void SetBuiltInInterrupt(bool asserted)
        {
            _builtInAsks = asserted;
            SetInterrupt();
        }

        private void SetCgFourInterrupt(bool asserted)
        {
            _cgFourAsks = asserted;
            SetInterrupt();
        }

        private void SetCgSixInterrupt(bool asserted)
        {
            _cgSixAsks = asserted;
            SetInterrupt();
        }

        private void SetCgEightInterrupt(bool asserted)
        {
            _cgEightAsks = asserted;
            SetInterrupt();
        }

        // The line is one: a card's interrupt may not end with that of the other.
        private void SetInterrupt() => _setInterrupt(_builtInAsks || _cgFourAsks || _cgSixAsks || _cgEightAsks);
    }
}
