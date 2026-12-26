//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Common;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// The Tandberg 4580 keyboard of the TDV 2200/9 S (layout 965313, the Norwegian ND-320 keyboard
    /// with the NOTIS text keys): every code it sends is read from the keyboard's own ROM.
    /// </summary>
    /// <remarks>
    /// <para><b>The table in the ROM</b></para>
    /// ROM 965313 (a 2716) holds four 128-byte tables, one entry per key position: flags at 600,
    /// normal codes at 680, shifted codes at 700, control codes at 780. The key routine of the ROM
    /// (ProccessKey .. ActuateCtrlKey in the 965313 listing, beside the dump in the Tandberg ROM
    /// archive) reads them like this:
    ///  - Ctrl held: the key counts only with flag bit 3; with bit 4 as well it sends FF first. Then
    ///    the control code.
    ///  - Shift held: flag bit 1 sends the shifted code; flag bit 2 sends it only with Shift (not
    ///    with a lock).
    ///  - Neither: flag bit 0 sends the normal code.
    /// Key positions follow "Keynames in key datatable" in "Keyboards Technical Info.txt" of the same
    /// archive; checked against the dump for C1 (a, 61), E1 (1, 31) and A5 (space, 20).
    /// <para><b>What is not modelled</b></para>
    /// The keyboard's own processor (an 8048 family part) is not run: the terminal only sees the
    /// bytes on the line, and those come from the ROM's tables exactly as its key routine picks them.
    /// The expansion port is not modelled yet.
    /// </remarks>
    [Chip(9600,
        Name = "ND-320 keyboard 4580",
        Description = "TDV 2200/9 S serial keyboard, layout 965313: host keys to the codes in the keyboard ROM, terminal commands answered",
        Manufacturer = "Tandberg",
        PartNumber = "965313",
        Year = 1984)]
    public sealed class Tdv4580Keyboard : TdvKeyboardBase
    {
        /// <summary>
        /// Size of one key table in the ROM: one entry per key position.
        /// </summary>
        public const int KeyCount = 128;

        /// <summary>
        /// Offset of the flags table in the ROM.
        /// </summary>
        public const int FlagsTable = 0x600;

        /// <summary>
        /// Offset of the normal-code table in the ROM.
        /// </summary>
        public const int NormalTable = 0x680;

        /// <summary>
        /// Offset of the shifted-code table in the ROM.
        /// </summary>
        public const int ShiftTable = 0x700;

        /// <summary>
        /// Offset of the control-code table in the ROM.
        /// </summary>
        public const int ControlTable = 0x780;

        /// <summary>
        /// Bit times in one full keyboard scan: the 8048 scans one column per timer tick and sends
        /// one serial bit per tick; a scan is 16 columns plus the special-key column (965313 Main,
        /// r2 up to 16, then DoLastKBColumn).
        /// </summary>
        public const int BitTimesPerScan = 17;

        /// <summary>
        /// Scans before the first repeat: r5 = 71h when a key is sent (965313 CharToTxBuffer),
        /// counted down once a scan (L0206).
        /// </summary>
        public const int ScansBeforeFirstRepeat = 0x71;

        /// <summary>
        /// Scans between repeats: r5 = 07h after each repeat (965313 L025D / L0276).
        /// </summary>
        public const int ScansBetweenRepeats = 0x07;

        private HostKey _heldKey = HostKey.None;
        private byte _repeatCode;
        private bool _heldKeyRepeats;
        private bool _repeatOff;
        private int _bitTimesToRepeat;

        private const byte FlagNormal = 0x01;
        private const byte FlagShift = 0x02;
        private const byte FlagShiftOnly = 0x04;
        private const byte FlagControl = 0x08;
        private const byte FlagControlPrefix = 0x10;
        private const byte FlagNoRepeat = 0x20;
        private const byte ControlPrefix = 0xFF;

        /// <summary>
        /// The key position names in table order, from "Keynames in key datatable". An empty name is
        /// a position with no key.
        /// </summary>
        private static readonly string[] s_positionNames =
        {
            "", "", "", "A50", "A49", "A48", "A47", "C49", "D48", "E48", "B49", "G50", "", "", "E50", "C50",
            "C54", "B53", "C53", "B52", "B51", "B50", "C51", "D54", "D51", "E52", "C52", "E53", "E54", "D52", "E51", "D53",
            "F50", "F49", "F53", "F52", "F51", "F54", "G54", "G53", "D49", "F48", "G52", "G48", "F47", "E49", "G49", "G51",
            "B0", "B1", "B2", "B3", "B4", "B5", "B6", "B7", "B8", "B9", "B10", "A51", "A5", "B48", "B47", "C13",
            "C1", "C2", "C3", "C4", "C5", "C6", "C7", "C8", "C9", "C10", "C11", "B54", "C48", "C47", "C99", "C12",
            "D1", "D2", "D3", "D4", "D5", "D6", "D7", "D8", "D9", "D10", "D11", "D50", "D47", "D99", "D13", "D12",
            "E1", "E2", "E3", "E4", "E5", "E6", "E7", "E8", "E9", "E10", "E11", "A53", "E47", "E14", "E13", "E12",
            "G0", "G1", "G2", "G3", "G4", "G5", "G6", "G7", "G8", "G9", "G10", "G47", "G14", "G13", "G12", "G11",
        };

        /// <summary>
        /// The legends printed on the typewriter keys of layout 965313, as character pairs: key
        /// position, then the unshifted and the shifted legend. From "Keyboard Layout-Definitions
        /// 965313 -0-.txt" (column Name). The Norwegian letters are written as the 7-bit Norwegian
        /// codes the terminal sends for them: { and [ for the AE key, | and backslash for OE,
        /// } and ] for AA.
        /// </summary>
        /// <remarks>
        /// The ROM does not hold these characters. It holds a code per key POSITION (key B10, "- _",
        /// sends 2F and 3F, the codes of the US "/" key), and the main board's firmware turns that
        /// code into the character of the terminal's Nationality switch. Measured on the 9 S
        /// firmware with Nationality Norwegian (2026-12-06): every key sent the character on its
        /// legend; the ROM byte read as a character was wrong for 22 of the 32 punctuation codes.
        /// </remarks>
        private static readonly string[] s_typewriterLegends =
        {
            "E1", "1!", "E2", "2\"", "E3", "3#", "E4", "4$", "E5", "5%", "E6", "6&", "E7", "7/", "E8", "8(",
            "E9", "9)", "E10", "0=", "E11", "+?", "E12", "@`", "D11", "}]", "D12", "^~", "C10", "|\\",
            "C11", "{[", "C12", "'*", "B0", "<>", "B8", ",;", "B9", ".:", "B10", "-_", "A5", "  ",
        };

        private readonly byte[] _rom;

        // Host key -> key position, -1 for a host key with no key on this keyboard.
        private readonly int[] _hostToPosition = new int[256];

        // Host key held with Alt (and no Ctrl) -> key position, -1 for none. These are the keys a
        // PC does not have, reached by Alt + letter (the owner's decision of 2026-12-07: RetroCore's
        // map plus the nd-120 terminal's Alt keys).
        private readonly int[] _altToPosition = new int[256];

        /// <summary>
        /// 4580 position pressed by Ctrl (without Alt) + a host key, or -1: keys the plain PC key now
        /// gives to another 4580 key. Ctrl + Tab is the TAB key left of Q (F47), Ronny 2026-12-11.
        /// </summary>
        private readonly int[] _ctrlToPosition = new int[256];

        /// <summary>
        /// Creates the keyboard over its ROM image.
        /// </summary>
        /// <param name="rom">
        /// ROM 965313, 2 KB.
        /// </param>
        public Tdv4580Keyboard(byte[] rom)
        {
            if (rom == null || rom.Length != 0x800)
            {
                throw new ArgumentException("The 4580 keyboard ROM 965313 is a 2716, 2048 bytes.", nameof(rom));
            }
            _rom = rom;
            Name = "ND-320 keyboard 4580";
            for (int i = 0; i < _hostToPosition.Length; i++)
            {
                _hostToPosition[i] = -1;
                _altToPosition[i] = -1;
                _ctrlToPosition[i] = -1;
            }
            MapHostKeys();
            MapAltKeys();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Read from the ROM, bytes 680-682 and 780-782, as the keyboard's operation 16 sends them:
        /// "531300" in dump 965313.
        /// </remarks>
        protected override string LayoutId
        {
            get
            {
                Span<char> id = stackalloc char[6];
                for (int i = 0; i < 3; i++)
                {
                    id[i] = (char)_rom[NormalTable + i];
                    id[3 + i] = (char)_rom[ControlTable + i];
                }
                return new string(id);
            }
        }

        /// <summary>
        /// Gets a value indicating whether LOCK is latched (its lamp lit).
        /// </summary>
        public bool ShiftLock { get; private set; }

        /// <summary>
        /// Gets a value indicating whether CAPS is on (its lamp lit).
        /// </summary>
        public bool CapsOn { get; private set; }

        /// <summary>
        /// The table index of a key position name, such as C1 or G53.
        /// </summary>
        /// <param name="name">
        /// The position name.
        /// </param>
        /// <returns>
        /// The index, or -1 when the keyboard has no such position.
        /// </returns>
        public static int PositionOf(string name)
        {
            for (int i = 0; i < s_positionNames.Length; i++)
            {
                if (s_positionNames[i].Length > 0 && string.Equals(s_positionNames[i], name, StringComparison.Ordinal))
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// The name of a key position, such as C1, from its table index.
        /// </summary>
        /// <param name="position">
        /// The table index, 0 to 127.
        /// </param>
        /// <returns>
        /// The name, or an empty string for a position with no key.
        /// </returns>
        public static string PositionName(int position)
        {
            return position >= 0 && position < s_positionNames.Length ? s_positionNames[position] : string.Empty;
        }

        /// <summary>
        /// The legend printed on a typewriter key, for the on-screen keyboard: "- _" for B10, the
        /// Norwegian letter for the AE, OE and AA keys.
        /// </summary>
        /// <param name="position">
        /// The position name, such as B10.
        /// </param>
        /// <returns>
        /// The legend, or an empty string for a key not in <see cref="s_typewriterLegends"/>.
        /// </returns>
        public static string LegendLabel(string position)
        {
            for (int i = 0; i < s_typewriterLegends.Length; i += 2)
            {
                if (!string.Equals(s_typewriterLegends[i], position, StringComparison.Ordinal))
                {
                    continue;
                }
                string legends = s_typewriterLegends[i + 1];
                switch (legends[0])
                {
                    case '{':
                        return "Æ";
                    case '|':
                        return "Ø";
                    case '}':
                        return "Å";
                    case ' ':
                        return string.Empty;
                    default:
                        return legends[0] + " " + legends[1];
                }
            }
            return string.Empty;
        }

        /// <summary>
        /// The bytes the keyboard sends for one key position, as its ROM's key routine picks them.
        /// </summary>
        /// <param name="position">
        /// The table index.
        /// </param>
        /// <param name="shift">
        /// True with Shift held.
        /// </param>
        /// <param name="control">
        /// True with Ctrl held.
        /// </param>
        /// <param name="codes">
        /// Receives up to two bytes.
        /// </param>
        /// <returns>
        /// How many bytes: 0 when the key sends nothing in this state.
        /// </returns>
        public int CodesFor(int position, bool shift, bool control, Span<byte> codes)
        {
            return CodesFor(position, shift, false, control, codes);
        }

        /// <summary>
        /// The bytes the keyboard sends for one key position with Shift, LOCK and Ctrl as given.
        /// </summary>
        /// <remarks>
        /// From the ROM's ProccessKey (965313): Ctrl wins; Shift or LOCK both enter the shifted
        /// path, where a key with flag bit 1 sends its shifted code, and a key with only flag bit 2
        /// sends it with Shift held but nothing under LOCK alone (ActuateCapsKey). That is the user
        /// guide's 4.5: "all other function keys are disabled when shift lock is active".
        /// </remarks>
        /// <param name="position">
        /// The table index.
        /// </param>
        /// <param name="shift">
        /// True with Shift held.
        /// </param>
        /// <param name="shiftLock">
        /// True with LOCK latched.
        /// </param>
        /// <param name="control">
        /// True with Ctrl held.
        /// </param>
        /// <param name="codes">
        /// Receives up to two bytes.
        /// </param>
        /// <returns>
        /// How many bytes: 0 when the key sends nothing in this state.
        /// </returns>
        public int CodesFor(int position, bool shift, bool shiftLock, bool control, Span<byte> codes)
        {
            byte flags = _rom[FlagsTable + position];
            if (control)
            {
                if ((flags & FlagControl) == 0)
                {
                    return 0;
                }
                if ((flags & FlagControlPrefix) != 0)
                {
                    codes[0] = ControlPrefix;
                    codes[1] = _rom[ControlTable + position];
                    return 2;
                }
                codes[0] = _rom[ControlTable + position];
                return 1;
            }
            if (shift || shiftLock)
            {
                bool sends = (flags & FlagShift) != 0 || (shift && (flags & FlagShiftOnly) != 0);
                if (!sends)
                {
                    return 0;
                }
                codes[0] = _rom[ShiftTable + position];
                return 1;
            }
            if ((flags & FlagNormal) == 0)
            {
                return 0;
            }
            codes[0] = _rom[NormalTable + position];
            return 1;
        }

        /// <summary>
        /// Whether a held key repeats in this Shift, LOCK and Ctrl state, as the ROM's key routine
        /// decides it.
        /// </summary>
        /// <remarks>
        /// 965313 ProccessKey: r4 bit 6 set means "no repeat" and is set for Ctrl keys
        /// (ActuateCtrlKey), for a Shift-only key sent with Shift (ActuateCapsKey), and for keys
        /// whose flag byte has bit 5 (RepTxNormalKey / RepTxShiftKey). A key that sends nothing in
        /// the state has nothing to repeat.
        /// </remarks>
        /// <param name="position">
        /// The table index.
        /// </param>
        /// <param name="shift">
        /// True with Shift held.
        /// </param>
        /// <param name="shiftLock">
        /// True with LOCK latched.
        /// </param>
        /// <param name="control">
        /// True with Ctrl held.
        /// </param>
        /// <returns>
        /// True when the keyboard sends the key again while it is held.
        /// </returns>
        public bool Repeats(int position, bool shift, bool shiftLock, bool control)
        {
            Span<byte> codes = stackalloc byte[2];
            if (CodesFor(position, shift, shiftLock, control, codes) == 0)
            {
                return false;
            }
            byte flags = _rom[FlagsTable + position];
            bool shifted = shift || shiftLock;
            bool shiftOnlyPath = shifted && (flags & FlagShift) == 0;
            return !control && !shiftOnlyPath && (flags & FlagNoRepeat) == 0;
        }

        /// <summary>
        /// The ROM's flag byte for a key position (the table at 600).
        /// </summary>
        /// <param name="position">
        /// The table index.
        /// </param>
        /// <returns>
        /// The flag byte.
        /// </returns>
        public byte FlagsOf(int position)
        {
            return _rom[FlagsTable + position];
        }

        /// <summary>
        /// The 4580 key position a host key presses.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        /// <returns>
        /// The table index, or -1 when the host key presses no table key. Caps Lock and Scroll Lock
        /// are CAPS and LOCK, which are not in the table.
        /// </returns>
        public int PositionForHostKey(HostKey key)
        {
            int index = (int)key;
            return index >= 0 && index < _hostToPosition.Length ? _hostToPosition[index] : -1;
        }

        /// <summary>
        /// The 4580 key an Alt + host key presses, or -1.
        /// </summary>
        /// <param name="key">
        /// The host key held with Alt.
        /// </param>
        /// <returns>
        /// The table index, or -1 when Alt + this key presses nothing.
        /// </returns>
        public int PositionForAltHostKey(HostKey key)
        {
            int index = (int)key;
            return index >= 0 && index < _altToPosition.Length ? _altToPosition[index] : -1;
        }

        /// <summary>
        /// The PC keys that press a 4580 key: the host keys on their own, then those held with Alt.
        /// </summary>
        /// <param name="position">
        /// The table index of the 4580 key.
        /// </param>
        /// <returns>
        /// The PC keys; empty when no PC key presses it.
        /// </returns>
        /// <remarks>
        /// The on-screen keyboard's key list (<see cref="Tdv4580KeyboardLayout"/>) carries these, so
        /// the hosts read the TDV's PC keys from the same list as its keys (Ronny, 2026-12-09).
        /// </remarks>
        public PcKey[] PcKeysFor(int position)
        {
            int count = 0;
            for (int i = 0; i < _hostToPosition.Length; i++)
            {
                if (_hostToPosition[i] == position) count++;
                if (_altToPosition[i] == position) count++;
                if (_ctrlToPosition[i] == position) count++;
            }
            if (count == 0)
            {
                return System.Array.Empty<PcKey>();
            }
            PcKey[] keys = new PcKey[count];
            int n = 0;
            for (int i = 0; i < _hostToPosition.Length; i++)
            {
                if (_hostToPosition[i] == position) keys[n++] = new PcKey((HostKey)i);
            }
            for (int i = 0; i < _altToPosition.Length; i++)
            {
                if (_altToPosition[i] == position) keys[n++] = new PcKey((HostKey)i, KeyModifiers.Alt);
            }
            for (int i = 0; i < _ctrlToPosition.Length; i++)
            {
                if (_ctrlToPosition[i] == position) keys[n++] = new PcKey((HostKey)i, KeyModifiers.Control);
            }
            return keys;
        }

        /// <summary>
        /// Power-on: LOCK and CAPS off, as the ROM starts with its key state register clear.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            ShiftLock = false;
            CapsOn = false;
            // The ROM clears its RAM at power-on, so r4 bit 5 (repeat off) starts clear: repeat on.
            _repeatOff = false;
            _heldKey = HostKey.None;
        }

        /// <summary>
        /// One character time on the line: sends the next queued byte, then counts the held key's
        /// repeat down by the ten bit times that passed.
        /// </summary>
        /// <remarks>
        /// The real keyboard counts scans of 17 bit times (see <see cref="BitTimesPerScan"/>): the
        /// first repeat after 113 scans, then one every 7. The count here is in bit times, stepped
        /// ten at a time by this tick, so a repeat lands up to nine bit times late.
        /// </remarks>
        public override void Tick()
        {
            base.Tick();
            if (_heldKey == HostKey.None || !_heldKeyRepeats || _repeatOff)
            {
                return;
            }
            _bitTimesToRepeat -= 10;
            if (_bitTimesToRepeat > 0)
            {
                return;
            }
            TransmitKey(_repeatCode);
            _bitTimesToRepeat += ScansBetweenRepeats * BitTimesPerScan;
        }

        /// <summary>
        /// A character from the host's text input: presses the key whose legend carries it, with
        /// Shift when it is the shifted legend, and sends that key's own ROM codes.
        /// </summary>
        /// <remarks>
        /// The firmware turns the key's code into a character by the Nationality switch, exactly
        /// as for a key pressed by hand, so with Nationality Norwegian the host gets the character
        /// asked for. The legends are those of the Norwegian keycaps (see
        /// <see cref="s_typewriterLegends"/>); under another Nationality the host gets what that
        /// key gives there, as it would from a person typing on this keyboard.
        /// </remarks>
        /// <param name="c">
        /// The character.
        /// </param>
        public override void TextInput(char c)
        {
            string position;
            bool shift = false;
            if (c == '\r' || c == '\n')
            {
                position = "C13";
            }
            else if (c >= 'a' && c <= 'z')
            {
                position = LetterPosition((char)(c - 0x20));
            }
            else if (c >= 'A' && c <= 'Z')
            {
                position = LetterPosition(c);
                shift = true;
            }
            else
            {
                position = string.Empty;
                for (int i = 0; i < s_typewriterLegends.Length; i += 2)
                {
                    string legends = s_typewriterLegends[i + 1];
                    if (legends[0] == c)
                    {
                        position = s_typewriterLegends[i];
                        break;
                    }
                    if (legends[1] == c)
                    {
                        position = s_typewriterLegends[i];
                        shift = true;
                        break;
                    }
                }
            }
            int p = position.Length > 0 ? PositionOf(position) : -1;
            if (p < 0)
            {
                Logger.Log($"[TDV keyboard] no key on layout 965313 carries U+{(int)c:X4}", Logger.LogLevel.Device);
                return;
            }
            Span<byte> codes = stackalloc byte[2];
            int n = CodesFor(p, shift, false, codes);
            if (n == 0)
            {
                Logger.Log($"[TDV keyboard] key {position} sends nothing for U+{(int)c:X4}", Logger.LogLevel.Device);
                return;
            }
            TransmitKey(codes[0]);
            if (n == 2)
            {
                Transmit(codes[1]);
            }
        }

        /// <summary>
        /// A host key that is not a modifier went down: the key at its position sends what the ROM
        /// table gives for the Shift and Ctrl state.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        protected override void OnKeyDown(HostKey key)
        {
            if (key == HostKey.CapsLock)
            {
                ToggleCaps();
                return;
            }
            if (key == HostKey.Scroll)
            {
                // LOCK (C0): latches shift and lights the LOCK lamp (port 2 bit 6); nothing is
                // sent (ROM L0197).
                ShiftLock = true;
                return;
            }
            int index = (int)key;
            int position = index >= 0 && index < _hostToPosition.Length ? _hostToPosition[index] : -1;
            bool alt = false;
            // Alt + letter presses a 4580 key the PC lacks. Ctrl with Alt is not taken: Windows
            // reports AltGr as Ctrl + Alt, and AltGr types characters.
            if (IsAltDown && !IsCtrlDown && index >= 0 && index < _altToPosition.Length && _altToPosition[index] >= 0)
            {
                position = _altToPosition[index];
                alt = true;
            }
            // Ctrl (without Alt) + a host key with its own 4580 key: Ctrl + Tab is F47. Ctrl is then
            // the way to the key, not the 4580 CTRL modifier.
            if (!alt && IsCtrlDown && !IsAltDown && index >= 0 && index < _ctrlToPosition.Length && _ctrlToPosition[index] >= 0)
            {
                position = _ctrlToPosition[index];
                alt = true;
            }
            if (position < 0)
            {
                Logger.Log($"[TDV keyboard] unmapped host key {key}", Logger.LogLevel.Device);
                return;
            }
            if (key == _heldKey)
            {
                // The host's own auto-repeat: the real key is still down, and the keyboard repeats
                // it by its own count in Tick, so the host's repeat is not a new press.
                return;
            }
            Span<byte> codes = stackalloc byte[2];
            bool control = !alt && IsCtrlDown;
            int n = CodesFor(position, IsShiftDown, ShiftLock, control, codes);
            _heldKey = key;
            _heldKeyRepeats = false;
            if (n == 0)
            {
                return;
            }
            TransmitKey(codes[0]);
            if (n == 2)
            {
                Transmit(codes[1]);
            }
            // Which keys repeat: see Repeats (965313 ProccessKey).
            _heldKeyRepeats = Repeats(position, IsShiftDown, ShiftLock, control);
            _repeatCode = codes[0];
            _bitTimesToRepeat = ScansBeforeFirstRepeat * BitTimesPerScan;
        }

        /// <summary>
        /// The held key went up: its repeat stops.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        protected override void OnKeyUp(HostKey key)
        {
            if (key == _heldKey)
            {
                _heldKey = HostKey.None;
            }
        }

        /// <summary>
        /// The terminal switched repeat on or off: r4 bit 5 cleared or set (965313 EnableKeyRepeat,
        /// DisableKeyRepeat).
        /// </summary>
        /// <param name="enabled">
        /// True for repeat on.
        /// </param>
        protected override void OnKeyRepeatCommand(bool enabled)
        {
            _repeatOff = !enabled;
        }

        /// <summary>
        /// Shift going down releases LOCK and puts out its lamp, as on a typewriter (ROM L018D).
        /// </summary>
        /// <param name="key">
        /// The modifier host key.
        /// </param>
        protected override void OnModifierDown(HostKey key)
        {
            if (key == HostKey.LeftShift || key == HostKey.RightShift)
            {
                ShiftLock = false;
            }
        }

        /// <summary>
        /// CAPS (E0) flips on each press: on lights its lamp (port 2 bit 7) and sends FF C1, off
        /// sends FF C0 (ROM L01CD / L01E1). The keyboard's own codes do not change; the terminal
        /// does the case change.
        /// </summary>
        private void ToggleCaps()
        {
            CapsOn = !CapsOn;
            TransmitKey(ControlPrefix);
            Transmit(CapsOn ? (byte)0xC1 : (byte)0xC0);
        }

        /// <summary>
        /// The key position of a letter, from the host-key map (the letter keys carry their own
        /// letters on every layout).
        /// </summary>
        /// <param name="upper">
        /// The letter, A to Z.
        /// </param>
        /// <returns>
        /// The position name, or an empty string.
        /// </returns>
        private string LetterPosition(char upper)
        {
            int p = _hostToPosition[(int)HostKey.A + (upper - 'A')];
            return PositionName(p);
        }

        /// <summary>
        /// Alt + letter for the keys a PC keyboard does not have. The list is the nd-120 terminal's
        /// (nd-120 repository, Verilog/Terminals/README.md at commit 213f2b6e, table "Alt + letter"),
        /// the same as the shared spec's pc-keymap.json.
        /// </summary>
        private void MapAltKeys()
        {
            MapAlt(HostKey.S, "G47"); MapAlt(HostKey.A, "D48"); MapAlt(HostKey.M, "G9"); MapAlt(HostKey.F, "G10");
            MapAlt(HostKey.V, "G11"); MapAlt(HostKey.N, "G12"); MapAlt(HostKey.O, "G13"); MapAlt(HostKey.J, "E48");
            MapAlt(HostKey.K, "G48"); MapAlt(HostKey.Y, "G49"); MapAlt(HostKey.P, "G52"); MapAlt(HostKey.U, "G51");
            MapAlt(HostKey.H, "G53"); MapAlt(HostKey.X, "G54"); MapAlt(HostKey.I, "D99"); MapAlt(HostKey.T, "A49");
            MapAlt(HostKey.R, "A47"); MapAlt(HostKey.G, "C49"); MapAlt(HostKey.D, "C47"); MapAlt(HostKey.E, "E13");
            MapAlt(HostKey.B, "E47"); MapAlt(HostKey.C, "E49"); MapAlt(HostKey.W, "F48"); MapAlt(HostKey.Q, "F49");
            MapAlt(HostKey.Z, "C99");

            // Alt + Enter is the keypad ENTER (B54), which the set-up menu waits for, for a PC
            // keyboard with no number pad; the plain Enter stays Carriage Return (C13). Ronny,
            // 2026-12-09.
            MapAlt(HostKey.Return, "B54");
        }

        private void MapAlt(HostKey key, string position)
        {
            int p = PositionOf(position);
            if (p < 0)
            {
                throw new InvalidOperationException("Key position " + position + " is not on the 4580 keyboard.");
            }
            _altToPosition[(int)key] = p;
        }

        private void MapCtrl(HostKey key, string position)
        {
            int p = PositionOf(position);
            if (p < 0)
            {
                throw new InvalidOperationException("Key position " + position + " is not on the 4580 keyboard.");
            }
            _ctrlToPosition[(int)key] = p;
        }

        private void Map(HostKey key, string position)
        {
            int p = PositionOf(position);
            if (p < 0)
            {
                throw new InvalidOperationException("Key position " + position + " is not on the 4580 keyboard.");
            }
            _hostToPosition[(int)key] = p;
        }

        /// <summary>
        /// Which 4580 key each host key presses. The key positions and their legends are those of
        /// "Keyboard Layout-Definitions 965313 -0-.txt"; this list is only the choice of host key.
        /// </summary>
        private void MapHostKeys()
        {
            // Letters.
            Map(HostKey.A, "C1"); Map(HostKey.B, "B5"); Map(HostKey.C, "B3"); Map(HostKey.D, "C3");
            Map(HostKey.E, "D3"); Map(HostKey.F, "C4"); Map(HostKey.G, "C5"); Map(HostKey.H, "C6");
            Map(HostKey.I, "D8"); Map(HostKey.J, "C7"); Map(HostKey.K, "C8"); Map(HostKey.L, "C9");
            Map(HostKey.M, "B7"); Map(HostKey.N, "B6"); Map(HostKey.O, "D9"); Map(HostKey.P, "D10");
            Map(HostKey.Q, "D1"); Map(HostKey.R, "D4"); Map(HostKey.S, "C2"); Map(HostKey.T, "D5");
            Map(HostKey.U, "D7"); Map(HostKey.V, "B4"); Map(HostKey.W, "D2"); Map(HostKey.X, "B2");
            Map(HostKey.Y, "D6"); Map(HostKey.Z, "B1");

            // Number row E1-E10, then E11 (+ ?) and E12 (@ `).
            Map(HostKey.D1, "E1"); Map(HostKey.D2, "E2"); Map(HostKey.D3, "E3"); Map(HostKey.D4, "E4");
            Map(HostKey.D5, "E5"); Map(HostKey.D6, "E6"); Map(HostKey.D7, "E7"); Map(HostKey.D8, "E8");
            Map(HostKey.D9, "E9"); Map(HostKey.D0, "E10");
            Map(HostKey.OemPlus, "E11");

            // Punctuation and the Norwegian letters, by the PC key in the same place.
            Map(HostKey.OemComma, "B8");
            Map(HostKey.OemPeriod, "B9");
            Map(HostKey.OemMinus, "B10");
            Map(HostKey.NordicAA, "D11");
            Map(HostKey.NordicAE, "C11");
            Map(HostKey.NordicOE, "C10");
            Map(HostKey.NordicDiaeresis, "D12");
            Map(HostKey.NordicAposAsterisk, "C12");
            Map(HostKey.NordicLessGreater, "B0");
            Map(HostKey.NordicPipeSection, "E12");

            // Editing and movement.
            Map(HostKey.Space, "A5");
            Map(HostKey.Return, "C13");
            Map(HostKey.Delete, "E14");
            // PC Backspace is E14, the key in the same place on the 4580 (the back-arrow key, DEL,
            // sends 7F, which SINTRAN erases on): Ronny 2026-12-11. Until then it was B47, cursor
            // left (08), which moves without erasing; cursor left stays on the PC Left key.
            Map(HostKey.Back, "E14");
            Map(HostKey.Escape, "G0");
            Map(HostKey.Up, "C48");
            Map(HostKey.Down, "A48");
            Map(HostKey.Right, "B49");
            Map(HostKey.Left, "B47");
            Map(HostKey.Home, "B48");
            Map(HostKey.PageUp, "D47");
            Map(HostKey.PageDown, "D49");
            // The PC Tab key is tab right (A49), the same key as Alt + T: Ronny 2026-12-11, after NOTIS-BG
            // was found to move to the next form field only on A49. Until then (Ronny 2026-12-06) it was
            // the TAB key left of Q (F47), which is now Ctrl + Tab (Ronny 2026-12-11). Both send 09 plain;
            // with Extended Control Mode F47 sends ESC [ 16 _.
            Map(HostKey.Tab, "A49");
            MapCtrl(HostKey.Tab, "F47");

            // P1-P8 on F1-F8, HJELP (MODE) on F11, SLUTT (BREAK) on F12, LOKAL on Pause.
            Map(HostKey.F1, "G1"); Map(HostKey.F2, "G2"); Map(HostKey.F3, "G3"); Map(HostKey.F4, "G4");
            Map(HostKey.F5, "G5"); Map(HostKey.F6, "G6"); Map(HostKey.F7, "G7"); Map(HostKey.F8, "G8");
            Map(HostKey.F11, "G53");
            Map(HostKey.F12, "G54");
            // PC End is SLUTT (EXIT) too, as in every other TDV emulator here (RetroTerm, ndterm);
            // Ronny 2026-12-10. F12 is often taken by the host window for its own menu.
            Map(HostKey.End, "G54");
            Map(HostKey.Pause, "G14");

            // Numeric keypad.
            Map(HostKey.NumPad0, "A51"); Map(HostKey.NumPad1, "B51"); Map(HostKey.NumPad2, "B52");
            Map(HostKey.NumPad3, "B53"); Map(HostKey.NumPad4, "C51"); Map(HostKey.NumPad5, "C52");
            Map(HostKey.NumPad6, "C53"); Map(HostKey.NumPad7, "D51"); Map(HostKey.NumPad8, "D52");
            Map(HostKey.NumPad9, "D53"); Map(HostKey.Subtract, "C54"); Map(HostKey.Decimal, "A53");
            Map(HostKey.NumPadEnter, "B54");
        }
    }
}
