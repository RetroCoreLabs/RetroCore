//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;

namespace RetroCore.CPU.ND500.Sintran.FileSystem
{
    /// <summary>
    /// Break strategy constants for SetBreak (MON 4B) and DVINST (MON 503B).
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public static class BreakStrategy
    {
        public const int None = -1;      // No break characters
        public const int All = 0;        // All characters break
        public const int Control = 1;    // Control characters (0-31) break
        public const int Mac = 2;        // MAC: CR, LF, ESC, EOF, 0x27
        public const int System3 = 3;    // System-defined table 3 (placeholder)
        public const int System4 = 4;    // System-defined table 4 (placeholder)
        public const int System5 = 5;    // System-defined table 5 (placeholder)
        public const int System6 = 6;    // System-defined table 6 (placeholder)
        public const int User = 7;       // User-defined 128-bit table
        public const int LastUser = 8;   // Use last user table (same as 7, no resend)
        public const int MaxOnly = 9;    // Break only on max chars count
    }

    /// <summary>
    /// Echo strategy constants for SetEcho (MON 3B) and DVINST (MON 503B).
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public static class EchoStrategy
    {
        public const int None = -1;      // No echo
        public const int All = 0;        // Echo all characters
        public const int NoControl = 1;  // Echo except control chars (32-126)
        public const int Mac = 2;        // MAC echo - printable + CR/LF
        public const int System3 = 3;    // System-defined table 3 (placeholder)
        public const int System4 = 4;    // System-defined table 4 (placeholder)
        public const int System5 = 5;    // System-defined table 5 (placeholder)
        public const int System6 = 6;    // System-defined table 6 (placeholder)
        public const int User = 7;       // User-defined 128-bit table (bit=0 means echo!)
        public const int LastUser = 8;   // Use last user table (same as 7, no resend)
    }

    /// <summary>
    /// 128-bit table for break/echo character selection.
    /// Each bit represents one ASCII character (0-127).
    /// </summary>
    public class BitTable128
    {
        private readonly byte[] _bits = new byte[16];  // 128 bits = 16 bytes

        public void Clear()
        {
            Array.Clear(_bits, 0, 16);
        }

        public void SetBit(int bitNum)
        {
            if (bitNum < 0 || bitNum >= 128) return;
            int byteIdx = bitNum / 8;
            int bitIdx = 7 - (bitNum % 8);  // MSB first within byte
            _bits[byteIdx] |= (byte)(1 << bitIdx);
        }

        public void ClearBit(int bitNum)
        {
            if (bitNum < 0 || bitNum >= 128) return;
            int byteIdx = bitNum / 8;
            int bitIdx = 7 - (bitNum % 8);
            _bits[byteIdx] &= (byte)~(1 << bitIdx);
        }

        public bool TestBit(int bitNum)
        {
            if (bitNum < 0 || bitNum >= 128) return false;
            int byteIdx = bitNum / 8;
            int bitIdx = 7 - (bitNum % 8);
            return (_bits[byteIdx] & (1 << bitIdx)) != 0;
        }

        /// <summary>
        /// Load from 4 x 32-bit words (big-endian format).
        /// </summary>
        public void FromWords(uint[] words)
        {
            Clear();
            int count = Math.Min(words.Length, 4);
            for (int i = 0; i < count; i++)
            {
                uint w = words[i];
                _bits[i * 4 + 0] = (byte)((w >> 24) & 0xFF);
                _bits[i * 4 + 1] = (byte)((w >> 16) & 0xFF);
                _bits[i * 4 + 2] = (byte)((w >> 8) & 0xFF);
                _bits[i * 4 + 3] = (byte)(w & 0xFF);
            }
        }
    }

    /// <summary>
    /// Terminal state for a single device.
    /// Manages break/echo strategies and user-defined tables.
    /// </summary>
    public class TerminalState
    {
        // Break characters for MAC strategy
        public const byte BreakCR = 0x0D;   // Carriage return
        public const byte BreakLF = 0x0A;   // Line feed
        public const byte BreakESC = 0x1B;  // Escape
        public const byte BreakEOF = 0x04;  // Ctrl-D (EOF)
        public const byte BreakEND = 0x27;  // SINTRAN string terminator '

        public bool Initialized { get; set; }
        public int BreakStrategyValue { get; set; } = BreakStrategy.Mac;  // Default
        public int EchoStrategyValue { get; set; } = EchoStrategy.All;    // Default
        public uint MaxChars { get; set; }
        public bool EightBitIO { get; set; }  // 8-bit I/O mode (TerminalFunction 112)

        /// <summary>SINTRAN default escape character (VESCAPE): ASCII ESC, octal 033.</summary>
        public const byte DefaultEscapeChar = 0x1B;

        /// <summary>
        /// SINTRAN terminal type. 0 = NOT SET.
        /// </summary>
        /// <remarks>
        /// Read by MON 16B MGTTY, written by MON 17B MSTTY and MON 336B function 101B. Leaving it
        /// 0 is correct emulation, not a gap: on a real system it is set with @SET-TERMINAL-TYPE,
        /// and a program that needs VTM will ASK the user when the type is unset.
        /// </remarks>
        public int TerminalType { get; set; }

        /// <summary>
        /// 5IESC - "inhibit escape". true means the ESCAPE key does NOT user-break.
        /// </summary>
        /// <remarks>
        /// Mirrors the SINTRAN terminal input datafield DFLAG bit 5IESC
        /// (`DFLAG BZERO 5IESC` = enable, `DFLAG BONE 5IESC` = disable). Default false, i.e.
        /// ESCAPE ENABLED - the state SINTRAN restores at logout. Toggled by MON 71B DESCF
        /// (disable) and MON 72B EESCF (enable).
        /// </remarks>
        public bool EscapeInhibited { get; set; }

        /// <summary>True once <see cref="EscapeChar"/> has been explicitly configured.</summary>
        public bool EscapeCharSet { get; set; }

        /// <summary>VESCAPE - the device's escape character. Defaults to <see cref="DefaultEscapeChar"/>.</summary>
        public byte EscapeChar { get; set; } = DefaultEscapeChar;

        /// <summary>
        /// USER-DEFINED escape handling is switched ON - MON 405B USTRK, MON 300B EUSEL (on) and
        /// MON 301B DUSEL (off).
        /// </summary>
        /// <remarks>
        /// When true, pressing ESCAPE is meant to transfer control to <see cref="UserEscapeAddress"/>
        /// in the running program instead of aborting it (ND-500 "USER-ESCAPE", ND-60158 Symbolic
        /// Debugger p.82). This flag + address are RECORDED so the call succeeds and a later read-back
        /// agrees; the ASYNCHRONOUS ESCAPE->transfer itself is NOT delivered by this emulation - a
        /// headless run never presses ESCAPE, and there is no console->PC-jump path here. Default
        /// false = user escape handling off, which is SINTRAN's default (ESCAPE aborts / user-breaks).
        /// This is distinct from <see cref="EscapeInhibited"/> (5IESC), which is whether the ESCAPE key
        /// user-breaks AT ALL (MON 71B/72B).
        /// </remarks>
        public bool UserEscapeEnabled { get; set; }

        /// <summary>
        /// Program address to continue at when ESCAPE is pressed while
        /// <see cref="UserEscapeEnabled"/> is true. Set by MON 405B USTRK / MON 300B EUSEL.
        /// </summary>
        public uint UserEscapeAddress { get; set; }

        /// <summary>True once a user-escape handler address has been configured (405B / 300B).</summary>
        public bool UserEscapeSet { get; set; }

        /// <summary>
        /// MON 52B TERMO mode bits, as stored per device.
        /// </summary>
        /// <remarks>
        /// bit 0 = convert input to upper case, bit 1 = delay after carriage return,
        /// bit 2 = stop output on full page, bit 3 = automatic logout when the line breaks.
        /// The emulated console applies none of them - they are RECORDED so a later read-back
        /// (and the C side's mon_set_terminal_mode) agree, and so TERMO stops being a call that
        /// throws.
        /// </remarks>
        public uint TerminalMode { get; set; }

        public BitTable128 UserBreakTable { get; } = new BitTable128();  // Strategy 7 AND 8
        public BitTable128 UserEchoTable { get; } = new BitTable128();   // Strategy 7 AND 8

        /// <summary>
        /// Check if character is a break character based on current strategy.
        /// </summary>
        public bool IsBreakChar(byte ch)
        {
            // 8-bit I/O mode special handling for chars >= 128
            if (EightBitIO && ch >= 128)
            {
                // If bit 7 (BEL char) is set in break table, all high-bit chars break
                if (UserBreakTable.TestBit(7))
                    return true;
                return false;
            }

            switch (BreakStrategyValue)
            {
                case BreakStrategy.None:
                    return false;

                case BreakStrategy.All:
                    return true;

                case BreakStrategy.Control:
                    return ch < 32;

                case BreakStrategy.Mac:
                    return ch == BreakCR || ch == BreakLF ||
                           ch == BreakESC || ch == BreakEOF ||
                           ch == BreakEND;

                case BreakStrategy.System3:
                case BreakStrategy.System4:
                case BreakStrategy.System5:
                case BreakStrategy.System6:
                    // PLACEHOLDER: use MAC as fallback
                    return ch == BreakCR || ch == BreakLF ||
                           ch == BreakESC || ch == BreakEOF ||
                           ch == BreakEND;

                case BreakStrategy.User:
                case BreakStrategy.LastUser:
                    // Strategy 7 and 8 both use same user table
                    return UserBreakTable.TestBit(ch);

                case BreakStrategy.MaxOnly:
                    // Strategy 9: No character breaks - only count-based
                    return false;

                default:
                    // Unknown - use MAC
                    return ch == BreakCR || ch == BreakLF ||
                           ch == BreakESC || ch == BreakEOF ||
                           ch == BreakEND;
            }
        }

        /// <summary>
        /// Check if character should be echoed based on current strategy.
        /// IMPORTANT: Echo table has INVERTED semantics - bit=0 means echo!
        /// </summary>
        public bool ShouldEchoChar(byte ch)
        {
            // 8-bit I/O mode special handling for chars >= 128
            if (EightBitIO && ch >= 128)
            {
                // If bit 7 (BEL char) is set in echo table, all high-bit chars echoed
                if (UserEchoTable.TestBit(7))
                    return true;
                return false;
            }

            switch (EchoStrategyValue)
            {
                case EchoStrategy.None:
                    return false;

                case EchoStrategy.All:
                    return true;

                case EchoStrategy.NoControl:
                    return ch >= 32 && ch < 127;

                case EchoStrategy.Mac:
                    return (ch >= 32 && ch < 127) ||
                           ch == BreakCR || ch == BreakLF;

                case EchoStrategy.System3:
                case EchoStrategy.System4:
                case EchoStrategy.System5:
                case EchoStrategy.System6:
                    // PLACEHOLDER: use "echo all except control"
                    return ch >= 32 && ch < 127;

                case EchoStrategy.User:
                case EchoStrategy.LastUser:
                    // INVERTED: bit=0 means echo, bit=1 means don't echo
                    return !UserEchoTable.TestBit(ch);

                default:
                    return true;
            }
        }
    }

    /// <summary>
    /// Manages terminal state for all devices.
    /// </summary>
    public class TerminalStateManager
    {
        private const int MaxDevices = 128;
        private readonly TerminalState[] _states = new TerminalState[MaxDevices];

        public TerminalStateManager()
        {
            for (int i = 0; i < MaxDevices; i++)
            {
                _states[i] = new TerminalState();
            }
        }

        public void Reset()
        {
            for (int i = 0; i < MaxDevices; i++)
            {
                _states[i] = new TerminalState();
            }
        }

        public TerminalState Get(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return null;
            return _states[deviceNo];
        }

        /// <summary>
        /// Set break strategy for a device (MON 4B).
        /// </summary>
        public int SetBreakStrategy(uint deviceNo, int strategy, uint[] userTable, uint maxChars)
        {
            if (deviceNo >= MaxDevices) return -52;  // Invalid parameter

            var state = _states[deviceNo];
            state.Initialized = true;
            state.BreakStrategyValue = strategy;
            state.MaxChars = maxChars;

            // For strategy 7, copy the user table
            if (strategy == BreakStrategy.User && userTable != null)
            {
                state.UserBreakTable.FromWords(userTable);
            }

            return 0;
        }

        /// <summary>
        /// Set echo strategy for a device (MON 3B).
        /// </summary>
        public int SetEchoStrategy(uint deviceNo, int strategy, uint[] userTable)
        {
            if (deviceNo >= MaxDevices) return -52;  // Invalid parameter

            var state = _states[deviceNo];
            state.Initialized = true;
            state.EchoStrategyValue = strategy;

            // For strategy 7, copy the user table
            if (strategy == EchoStrategy.User && userTable != null)
            {
                state.UserEchoTable.FromWords(userTable);
            }

            return 0;
        }

        /// <summary>
        /// Update user break table (for DVINST strategy 7 with inline tables).
        /// </summary>
        public void UpdateUserBreakTable(uint deviceNo, uint[] words)
        {
            if (deviceNo >= MaxDevices || words == null) return;
            var state = _states[deviceNo];
            state.Initialized = true;
            state.UserBreakTable.FromWords(words);
        }

        /// <summary>
        /// Update user echo table (for DVINST strategy 7 with inline tables).
        /// </summary>
        public void UpdateUserEchoTable(uint deviceNo, uint[] words)
        {
            if (deviceNo >= MaxDevices || words == null) return;
            var state = _states[deviceNo];
            state.Initialized = true;
            state.UserEchoTable.FromWords(words);
        }

        /// <summary>
        /// Set 8-bit I/O mode (TerminalFunction 112).
        /// </summary>
        public void SetEightBitIO(uint deviceNo, bool enabled)
        {
            if (deviceNo >= MaxDevices) return;
            var state = _states[deviceNo];
            state.Initialized = true;
            state.EightBitIO = enabled;
        }

        public int GetBreakStrategy(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return BreakStrategy.Mac;
            var state = _states[deviceNo];
            return state.Initialized ? state.BreakStrategyValue : BreakStrategy.Mac;
        }

        public int GetEchoStrategy(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return EchoStrategy.All;
            var state = _states[deviceNo];
            return state.Initialized ? state.EchoStrategyValue : EchoStrategy.All;
        }

        public uint GetMaxChars(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return 0;
            return _states[deviceNo].MaxChars;
        }

        public bool GetEightBitIO(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return false;
            return _states[deviceNo].EightBitIO;
        }

        /// <summary>
        /// Set the SINTRAN terminal type (MON 17B MSTTY, MON 336B function 101B).
        /// </summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <param name="type">Terminal type; 0 means "not set".</param>
        public void SetTerminalType(uint deviceNo, int type)
        {
            if (deviceNo >= MaxDevices) return;
            var state = _states[deviceNo];
            state.Initialized = true;
            state.TerminalType = type;
        }

        /// <summary>
        /// Get the SINTRAN terminal type (MON 16B MGTTY). 0 means "not set".
        /// </summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <returns>Terminal type, or 0 when unset / device out of range.</returns>
        public int GetTerminalType(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return 0;
            return _states[deviceNo].TerminalType;
        }

        /// <summary>
        /// Enable or disable the ESCAPE (user-break) key on a device - MON 72B / MON 71B.
        /// </summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <param name="enabled">true = ESCAPE user-breaks; false = inhibited (5IESC set).</param>
        public void SetEscapeEnabled(uint deviceNo, bool enabled)
        {
            if (deviceNo >= MaxDevices) return;
            var state = _states[deviceNo];
            state.Initialized = true;
            state.EscapeInhibited = !enabled;
        }

        /// <summary>
        /// Whether the ESCAPE key currently user-breaks on a device. Default true.
        /// </summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <returns>true when ESCAPE is enabled.</returns>
        public bool GetEscapeEnabled(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return true;
            return !_states[deviceNo].EscapeInhibited;
        }

        /// <summary>
        /// Install or clear the user-defined escape handler for a device - MON 405B USTRK, and the
        /// MON 300B EUSEL (enable) / 301B DUSEL (disable) pair.
        /// </summary>
        /// <param name="deviceNo">Logical device number (1 = own terminal).</param>
        /// <param name="enabled">true = ESCAPE is meant to transfer to <paramref name="address"/>;
        /// false = user escape handling off (ESCAPE aborts as normal).</param>
        /// <param name="address">Program address to continue at on ESCAPE. Kept even when disabling,
        /// so a later re-enable without a fresh address behaves like SINTRAN's "last handler".</param>
        public void SetUserEscapeHandler(uint deviceNo, bool enabled, uint address)
        {
            if (deviceNo >= MaxDevices) return;
            var state = _states[deviceNo];
            state.Initialized = true;
            state.UserEscapeEnabled = enabled;
            // Keep the address on disable too; only overwrite a stored handler with a real one.
            if (enabled || address != 0)
            {
                state.UserEscapeAddress = address;
                state.UserEscapeSet = true;
            }
        }

        /// <summary>Whether user-defined escape handling is currently ON for a device (405B/300B/301B).</summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <returns>true when a user escape handler is active.</returns>
        public bool GetUserEscapeEnabled(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return false;
            return _states[deviceNo].UserEscapeEnabled;
        }

        /// <summary>The user-escape handler address for a device; 0 if never set.</summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <returns>The stored handler address, or 0.</returns>
        public uint GetUserEscapeHandlerAddress(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return 0;
            return _states[deviceNo].UserEscapeAddress;
        }

        /// <summary>Set the device's escape character (VESCAPE).</summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <param name="ch">The escape character.</param>
        public void SetEscapeChar(uint deviceNo, byte ch)
        {
            if (deviceNo >= MaxDevices) return;
            var state = _states[deviceNo];
            state.Initialized = true;
            state.EscapeChar = ch;
            state.EscapeCharSet = true;
        }

        /// <summary>Get the device's escape character; <see cref="TerminalState.DefaultEscapeChar"/> unless changed.</summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <returns>The escape character.</returns>
        public byte GetEscapeChar(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return TerminalState.DefaultEscapeChar;
            var state = _states[deviceNo];
            return state.EscapeCharSet ? state.EscapeChar : TerminalState.DefaultEscapeChar;
        }

        /// <summary>
        /// True if <paramref name="ch"/> should trigger a user break on that terminal - i.e. it IS
        /// the device's escape character AND escape is currently enabled.
        /// </summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <param name="ch">Character just received.</param>
        /// <returns>true when the character must user-break.</returns>
        public bool IsEscapeBreak(uint deviceNo, byte ch)
        {
            if (deviceNo >= MaxDevices) return false;
            return GetEscapeEnabled(deviceNo) && ch == GetEscapeChar(deviceNo);
        }

        /// <summary>
        /// Store the MON 52B TERMO mode bits for a device.
        /// </summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <param name="mode">Mode bits (0 upper case, 1 CR delay, 2 page stop, 3 auto logout).</param>
        public void SetTerminalMode(uint deviceNo, uint mode)
        {
            if (deviceNo >= MaxDevices) return;
            var state = _states[deviceNo];
            state.Initialized = true;
            state.TerminalMode = mode;
        }

        /// <summary>Read back the MON 52B TERMO mode bits for a device.</summary>
        /// <param name="deviceNo">Logical device number.</param>
        /// <returns>The stored mode bits, 0 if never set.</returns>
        public uint GetTerminalMode(uint deviceNo)
        {
            if (deviceNo >= MaxDevices) return 0;
            return _states[deviceNo].TerminalMode;
        }
    }
}

#endif
