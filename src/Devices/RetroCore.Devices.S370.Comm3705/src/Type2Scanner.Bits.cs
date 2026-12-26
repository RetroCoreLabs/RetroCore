//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>What a bit service does, by the primary control field (GC30-3004-6 pages 7-10 to 7-13 and 7-20 to 7-23).</summary>
    public sealed partial class Type2Scanner
    {
        private void BitService(LineInterface line, ref InterfaceControlWord word)
        {
            // A feedback check stops everything but a set mode (SY27-0107-6 page B-062).
            if (word.Lcd == 0xF && word.Pcf != 0x1) return;
            bool dataSetReady = line.Line.DataSetReady;
            bool carrier = line.Line.CarrierDetect;
            word.Scf = carrier ? word.Scf | InterfaceControlWord.Carrier : word.Scf & ~InterfaceControlWord.Carrier;
            if (word.Pcf >= 2 && word.Lcd == 0x3) NotBuilt("autocall (LCD 3)", word);
            switch (word.Pcf)
            {
                case 0x0:
                    return;
                case 0x1:
                    word.Pcf = 0;
                    InterruptGo(line, ref word, true);
                    return;
                case 0x2:
                    if (!dataSetReady) return;
                    word.Pcf = word.Sdlc || word.Bsc ? 0x4 : 0x0;
                    InterruptGo(line, ref word, true);
                    return;
                case 0x3:
                    if (!dataSetReady && !line.Line.RingIndicator) return;
                    word.Pcf = 0;
                    InterruptGo(line, ref word, true);
                    return;
                case 0xF:
                    line.Reset();
                    line.Strobe = NextStrobe(line, _now);
                    if (dataSetReady || carrier) return;
                    word.Pcf = 0;
                    InterruptGo(line, ref word, true);
                    return;
                case 0xB:
                case 0xE:
                    NotBuilt("a state IBM gives no use for this line control", word);
                    return;
            }

            if (!word.Sdlc && !word.Bsc) NotBuilt("start-stop or a reserved line control", word);
            if (!line.ExternalClock) NotBuilt("data with a business machine clock", word);
            bool clearToSend = line.Line.ClearToSend(_now);
            if ((!dataSetReady && word.Pcf >= 0x5) || (!clearToSend && word.Pcf is 0x9 or 0xA or 0xD)) SetCheck(ref word, InterfaceControlWord.ModemCheck);
            if (word.Pcf <= 0x7) Receive(line, ref word);
            else Transmit(line, ref word, clearToSend);
        }

        /// <summary>States 4 to 7: a received bit (SY27-0107-6 pages B-510 to B-560).</summary>
        private void Receive(LineInterface line, ref InterfaceControlWord word)
        {
            line.TransmitMode = false;
            bool raw = line.ReceiveBuffer;
            bool sdlc = word.Sdlc;
            bool one = raw;
            int ones = word.Ones;
            if (sdlc)
            {
                // With NRZI off the last line state is held at 1, so a bit is the line itself.
                if (!word.Nrzi) word.LastState = true;
                one = raw == word.LastState;
                if (word.Nrzi) word.LastState = raw;
                word.Ones = NextOnes(ones, one);
            }

            int character = (one ? 0x80 : 0) | (word.Sdf >> 3);
            if (word.Pcf is 0x4 or 0x5)
            {
                word.Sdf = Shifted(word.Sdf, one);
                if (sdlc && ones == 7 && !one)
                {
                    FlagDetected(line, ref word);
                    return;
                }

                // A SYN character frames the line (page B-062); no interrupt.
                if (character == 0x32) Phase(ref word, 0xC, word.Lcd is 0x9 or 0xC);
                else if (character == 0x16) Phase(ref word, 0xD, word.Lcd is 0x9 or 0xD);
                return;
            }

            if (word.Pcf == 0x6 && !sdlc) NotBuilt("state 6 outside SDLC", word);
            bool abort = false;
            if (sdlc)
            {
                // Five ones and a zero: the inserted zero is taken out.
                if (ones == 6 && !one) return;
                if (ones == 7)
                {
                    if (!one)
                    {
                        FlagDetected(line, ref word);
                        return;
                    }

                    abort = true;
                    SetCheck(ref word, InterfaceControlWord.Abort);
                }
            }

            if ((word.Sdf & InterfaceControlWord.LastSerial) == 0)
            {
                word.Sdf = Shifted(word.Sdf, one);
                return;
            }

            word.Sdf = InterfaceControlWord.Tag;
            word.Pdf = character;
            word.Pcf = 0x7;
            CheckOverrun(ref word);
            InterruptGo(line, ref word, !abort);
        }

        /// <summary>A flag (page B-062).</summary>
        private void FlagDetected(LineInterface line, ref InterfaceControlWord word)
        {
            // The flag's first seven bits: six ones, the zero, and the tag that came to SDF 9 (page B-530).
            if (word.Pcf == 0x7 && word.Sdf != 0x3F1) SetCheck(ref word, InterfaceControlWord.Overrun);
            bool interrupt = word.Pcf != 0x6;
            word.Lcd = 0x9;
            word.Pcf = 0x6;
            word.Sdf = InterfaceControlWord.Tag;
            word.Scf |= InterfaceControlWord.Flag;
            if (interrupt) InterruptGo(line, ref word, false);
        }

        private static void Phase(ref InterfaceControlWord word, int lineControl, bool matches)
        {
            if (!matches) return;
            word.Lcd = lineControl;
            word.Pcf = 0x7;
            word.Sdf = InterfaceControlWord.Tag;
        }

        /// <summary>States 8 to D: a bit to send (SY27-0107-6 pages B-410 to B-450 and B-540).</summary>
        private void Transmit(LineInterface line, ref InterfaceControlWord word, bool clearToSend)
        {
            line.TransmitMode = true;
            line.RequestToSend = true;
            if (word.Pcf == 0x8)
            {
                line.SendData = true;
                word.LastState = true;
                if (!clearToSend) return;
                word.Pcf = 0x9;
                if (!word.Sdlc) return;
                word.Scf |= InterfaceControlWord.Flag;
                word.Ones = 1;
                return;
            }

            bool sdlc = word.Sdlc;
            bool insert = sdlc && word.Ones == 6 && (word.Scf & InterfaceControlWord.Flag) == 0;
            bool one = false;
            if (!insert)
            {
                bool tag = word.Sdf == InterfaceControlWord.LastSerial;
                if (word.Pcf == 0xC && EndOfState(line, ref word, sdlc, tag, clearToSend)) return;
                if (word.Pcf == 0xD && tag && !sdlc)
                {
                    // Request to send stays on.
                    line.TransmitMode = false;
                    line.SendData = true;
                    word.Pcf = 0x5;
                    InterruptGo(line, ref word, true);
                    return;
                }

                if (tag && word.Pcf != 0xC) one = NextCharacter(line, ref word, sdlc);
                else
                {
                    one = (word.Sdf & InterfaceControlWord.LastSerial) != 0;
                    word.Sdf >>= 1;
                }
            }

            if (!sdlc)
            {
                line.SendData = one;
                return;
            }

            word.Ones = (word.Scf & InterfaceControlWord.Flag) != 0 ? 1 : NextOnes(word.Ones, one);
            bool level = word.Nrzi ? one == word.LastState : one;
            word.LastState = level;
            line.SendData = level;
        }

        /// <summary>State C at the end of the last character.</summary>
        /// <returns>True when nothing is sent any more.</returns>
        private bool EndOfState(LineInterface line, ref InterfaceControlWord word, bool sdlc, bool tag, bool clearToSend)
        {
            if (sdlc ? word.Sdf != 0 : !tag) return false;
            line.ResetTransmit();
            if (sdlc) word.LastState = true;
            else if (clearToSend) return true;
            word.Pcf = 0x5;
            InterruptGo(line, ref word, true);
            return true;
        }

        /// <summary>The tag: the next character goes from the PDF to the SDF, its first bit to the line.</summary>
        private bool NextCharacter(LineInterface line, ref InterfaceControlWord word, bool sdlc)
        {
            bool one = (word.Pdf & 1) != 0;
            word.Sdf = InterfaceControlWord.Tag | (word.Pdf >> 1);
            if (sdlc)
            {
                word.Scf = (word.Scf & InterfaceControlWord.PadFlag) != 0 ? word.Scf | InterfaceControlWord.Flag : word.Scf & ~InterfaceControlWord.Flag;
            }

            // State D repeats the flag "without further interrupts" (GC30-3004-6 page 7-23): one for the first.
            if (word.Pcf == 0xD)
            {
                if (line.TurnaroundTaken) return one;
                line.TurnaroundTaken = true;
            }

            CheckOverrun(ref word);
            InterruptGo(line, ref word, true);
            return one;
        }

        private static int NextOnes(int ones, bool one) => !one ? 1 : ones == 0 ? 0 : (ones + 1) & 7;

        private static int Shifted(int serial, bool one) => (serial >> 1) | (one ? 0x200 : 0);

        private static void SetCheck(ref InterfaceControlWord word, int check) => word.Scf = (word.Scf | check) & ~InterfaceControlWord.Service;

        private static void CheckOverrun(ref InterfaceControlWord word)
        {
            if ((word.Scf & InterfaceControlWord.Service) != 0) SetCheck(ref word, InterfaceControlWord.Overrun);
        }

        private void NotBuilt(string what, in InterfaceControlWord word)
            => _cpu.NotBuilt("type 2 scanner: " + what + string.Format(CultureInfo.InvariantCulture, " (LCD {0:X}, PCF {1:X})", word.Lcd, word.Pcf));
    }
}
