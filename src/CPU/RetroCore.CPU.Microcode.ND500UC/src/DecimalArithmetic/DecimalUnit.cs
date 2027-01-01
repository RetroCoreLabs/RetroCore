//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The decimal arithmetic (EXUNIT 2), the boards 5103 and 5118. NOT FROM DESIGN DOCUMENTS: the inside is made from the reference manual.
    /// </summary>
    /// <remarks>
    /// <para><b>What is known from the machine</b></para>
    /// The microprogram (001022B to 001040B and 007170B to 007454B) shows everything that goes in and out:
    ///  - the first word of an instruction gives the function, one of 20B to 37B. Bit 3 asks for rounding.
    ///  - function 0 gives a descriptor, the first of its two words: the sign form, the scale and the width.
    ///  - function 10B gives a word of digits to the unit, or asks for the next word of the result.
    ///  - the result comes in words, with zeros where the destination has no digit: half bytes with the last word of the field first, bytes with the first word first.
    ///  - zero, sign, overflow and "invalid operation" go to the trap board (5019 and 5109, sheet 3).
    /// <para><b>What is not known</b></para>
    /// The unit has a microprogram of its own in PROMs that nobody has read, and there is no drawing of the boards. So the rules here are those of ND-05.009.4,
    /// chapter 17, worked out one digit at a time. When the PROMs are read, this class has to be replaced by what they do. Choices that the manual leaves open:
    ///  - a plus sign in a byte of its own is written as 53B. The manual has 40B and 53B for plus.
    ///  - the parity bit of an ASCII byte is not looked at. The manual says so for the letters that hold a sign.
    ///  - how the eight digits of PWCONV are spread over the seven words that the microprogram adds. Only the sum can be seen.
    /// </remarks>
    public sealed class DecimalUnit
    {
        // The digits of the operands and of the result. Place PointPlace is 10 to the power 0, and a higher place is worth more.
        private readonly byte[] _first = new byte[Places];
        private readonly byte[] _second = new byte[Places];
        private readonly byte[] _result = new byte[Places];

        // The words of digits that have come in for one operand, and those of the result in the order of the memory.
        private readonly uint[] _words = new uint[LongestField];
        private Stage _stage;
        private int _function;
        private uint _descriptor;
        private uint _firstDescriptor;
        private int _wordsExpected;
        private int _wordsTaken;
        private int _wordsToGive;
        private int _wordsGiven;
        private int _conversionStep;
        private bool _firstNegative;
        private bool _secondNegative;
        private bool _resultNegative;
        private bool _badDigit;
        private bool _badSign;
        private bool _firstBadDigit;
        private bool _firstBadSign;

        // The range of places: two operands of 30 digits and the scale 31 give a product from 10**-62, and the scale -32 one up to 10**122.
        private const int PointPlace = 64;
        private const int Places = 192;

        // 31 bytes in ASCII are 8 words.
        private const int LongestField = 8;

        private const int FunctionDescriptor = 0;
        private const int FunctionData = 0x08;              // 10B
        private const int FunctionFirst = 0x10;             // 20B, the first of those that start an instruction
        private const int RoundingBit = 0x08;
        private const int Add = 0x10;                       // 20B
        private const int Subtract = 0x11;                  // 21B
        private const int Shift = 0x12;                     // 22B
        private const int Multiply = 0x13;                  // 23B
        private const int Pack = 0x14;                      // 24B
        private const int Compare = 0x15;                   // 25B
        private const int Unpack = 0x16;                    // 26B
        private const int FromBinary = 0x17;                // 27B
        private const int ToBinary = 0x1F;                  // 37B, no rounding

        private const int WidthMask = 0x1F;                 // the microprogram takes the same five bits (001022B)
        private const uint FormSeparate = 1u << 24;
        private const uint FormLeading = 1u << 25;
        private const uint FormUnsigned = 1u << 26;

        private const uint PlusNibble = 0xC;
        private const uint MinusNibble = 0xD;
        private const uint UnsignedNibble = 0xF;

        private const byte AsciiZero = 0x30;
        private const byte AsciiSpace = 0x20;
        private const byte AsciiPlus = 0x2B;
        private const byte AsciiMinus = 0x2D;
        private const byte PositiveZero = 0x7B;
        private const byte NegativeZero = 0x7D;
        private const byte PositiveOne = 0x41;              // 1 to 9 are 101B to 111B
        private const byte NegativeOne = 0x4A;              // and with minus 112B to 122B

        private enum Stage : byte
        {
            // No instruction has been started.
            Idle,

            // The next word is the descriptor of the first operand, its digits, and so on.
            FirstDescriptor,
            FirstDigits,
            SecondDescriptor,
            SecondDigits,
            BinaryNumber,
            BinarySign,
            DestinationDescriptor,
            Result,
        }

        /// <summary>
        /// The result is zero (GBZ).
        /// </summary>
        public bool Zero { get; private set; }

        /// <summary>
        /// The result is negative (GBS).
        /// </summary>
        public bool Negative { get; private set; }

        /// <summary>
        /// The destination is too narrow (GBO, COND,MBO).
        /// </summary>
        public bool Overflow { get; private set; }

        /// <summary>
        /// An operand has a code that is no digit, or no sign, where one should be (GIVO).
        /// </summary>
        /// <remarks>
        /// This is the condition 31B. The mnemonic table calls it COND,MBS, "micro BCD sign", and the drawing 5019 has the sign there. The newer drawing 5109 has GIVO, the guide
        /// calls it COND,MIO, and this microprogram sets the status bit for an invalid operation with it (007453B).
        /// </remarks>
        public bool Invalid { get; private set; }

        /// <summary>
        /// One microword that starts the unit.
        /// </summary>
        /// <param name="function">
        /// The function field of the word.
        /// </param>
        /// <param name="b">
        /// The B bus.
        /// </param>
        /// <param name="result">
        /// The word the unit gives.
        /// </param>
        /// <returns>
        /// True when the unit gives a word, false when it has none.
        /// </returns>
        public bool Execute(int function, uint b, out uint result)
        {
            result = 0;
            switch (function)
            {
                case FunctionDescriptor:
                    TakeDescriptor(b);
                    return false;
                case FunctionData:
                    if (_stage == Stage.Result)
                    {
                        return Give(out result);
                    }

                    TakeWord(b);
                    return false;
                default:
                    Start(function);
                    return false;
            }
        }

        /// <summary>
        /// Master clear.
        /// </summary>
        public void Reset()
        {
            _stage = Stage.Idle;
            ClearStatus();
        }

        private void Start(int function)
        {
            _stage = function < FunctionFirst ? Stage.Idle
                : function == FromBinary ? Stage.BinaryNumber
                : Stage.FirstDescriptor;
            _function = function;
            Array.Clear(_first);
            Array.Clear(_second);
            Array.Clear(_result);
            _firstNegative = false;
            _secondNegative = false;
            _resultNegative = false;
            _badDigit = false;
            _badSign = false;
            _firstBadDigit = false;
            _firstBadSign = false;
            ClearStatus();
        }

        private void ClearStatus()
        {
            Zero = false;
            Negative = false;
            Overflow = false;
            Invalid = false;
        }

        // The operation without the rounding bit. PWCONV is the only one that has that bit and does not round.
        private int Operation => _function == ToBinary ? ToBinary : _function & ~RoundingBit;

        private bool Rounds => _function != ToBinary && (_function & RoundingBit) != 0;

        private static int Width(uint descriptor)
        {
            return (int)(descriptor & WidthMask);
        }

        private static int Scale(uint descriptor)
        {
            return (sbyte)(descriptor >> 16);
        }

        private void TakeDescriptor(uint descriptor)
        {
            switch (_stage)
            {
                case Stage.FirstDescriptor:
                    ExpectDigits(descriptor, Operation == Pack);
                    _stage = Stage.FirstDigits;
                    break;
                case Stage.SecondDescriptor:
                    _firstDescriptor = _descriptor;
                    _firstBadDigit = _badDigit;
                    _firstBadSign = _badSign;
                    _badDigit = false;
                    _badSign = false;
                    ExpectDigits(descriptor, false);
                    _stage = Stage.SecondDigits;
                    break;
                case Stage.DestinationDescriptor:
                    Calculate();
                    Finish(descriptor);
                    _stage = Stage.Result;
                    break;
                default:
                    break;
            }
        }

        // The microprogram counts the words the same way: 007340B to 007343B for digits of four bits, 007345B to 007352B for bytes.
        private void ExpectDigits(uint descriptor, bool ascii)
        {
            _descriptor = descriptor;
            _wordsTaken = 0;
            _wordsExpected = ((Width(descriptor) - 1) >> (ascii ? 2 : 3)) + 1;
        }

        private void TakeWord(uint word)
        {
            switch (_stage)
            {
                case Stage.FirstDigits:
                    _words[_wordsTaken++] = word;
                    if (_wordsTaken >= _wordsExpected)
                    {
                        _firstNegative = Operation == Pack ? ReadAscii(_first) : ReadPacked(_first);
                        _stage = Operation is Add or Subtract or Multiply or Compare ? Stage.SecondDescriptor : Stage.DestinationDescriptor;
                    }

                    break;
                case Stage.SecondDigits:
                    _words[_wordsTaken++] = word;
                    if (_wordsTaken >= _wordsExpected)
                    {
                        _secondNegative = ReadPacked(_second);
                        _stage = Stage.DestinationDescriptor;
                    }

                    break;
                case Stage.BinaryNumber:
                    FromBinaryNumber(word);
                    _stage = Stage.BinarySign;
                    break;
                case Stage.BinarySign:
                    _firstNegative = ReadSign(word & 0xF);
                    _stage = Stage.DestinationDescriptor;
                    break;
                default:
                    break;
            }
        }

        // Four bits for each digit and the sign last, at the right end of (width + 1) / 2 bytes.
        private bool ReadPacked(byte[] digits)
        {
            int width = Width(_descriptor);
            int at = (((width + 1) >> 1) << 1) - width;
            int place = PointPlace - Scale(_descriptor) + width - 2;
            for (int i = 1; i < width; i++)
            {
                uint digit = Nibble(at++);
                if (digit > 9)
                {
                    _badDigit = true;
                    digit = 0;
                }

                digits[place--] = (byte)digit;
            }

            return ReadSign(Nibble(at));
        }

        private uint Nibble(int at)
        {
            return (_words[at >> 3] >> (28 - ((at & 7) << 2))) & 0xF;
        }

        // 17.1: 0, 12B, 14B and 16B are plus, 13B and 15B minus, and 17B is a number without a sign, which counts as plus.
        private bool ReadSign(uint code)
        {
            if (code is not 0 and < 10)
            {
                _badSign = true;
            }

            return code is 0xB or 0xD;
        }

        // A byte for each digit. The sign is in a byte of its own at one of the ends, or in the byte of the digit there.
        private bool ReadAscii(byte[] digits)
        {
            int width = Width(_descriptor);
            bool isUnsigned = (_descriptor & FormUnsigned) != 0;
            bool separate = !isUnsigned && (_descriptor & FormSeparate) != 0;
            bool leading = (_descriptor & FormLeading) != 0;
            int signAt = isUnsigned ? -1 : leading ? 0 : width - 1;
            int place = PointPlace - Scale(_descriptor) + width - (separate ? 2 : 1);
            bool negative = false;
            for (int i = 0; i < width; i++)
            {
                byte code = (byte)((_words[i >> 2] >> (24 - ((i & 3) << 3))) & 0x7F);
                if (i == signAt && separate)
                {
                    negative = code == AsciiMinus;
                    _badSign |= code is not (AsciiMinus or AsciiPlus or AsciiSpace);
                    continue;
                }

                int digit = code - AsciiZero;
                if (digit is < 0 or > 9)
                {
                    digit = i == signAt ? DigitWithSign(code, out negative) : -1;
                    if (digit < 0)
                    {
                        _badDigit = true;
                        digit = 0;
                    }
                }

                digits[place--] = (byte)digit;
            }

            return negative;
        }

        private static int DigitWithSign(byte code, out bool negative)
        {
            negative = code == NegativeZero || (code >= NegativeOne && code < NegativeOne + 9);
            return code is PositiveZero or NegativeZero ? 0
                : negative ? code - NegativeOne + 1
                : code >= PositiveOne && code < PositiveOne + 9 ? code - PositiveOne + 1
                : -1;
        }

        // One bit of the number at a time, the highest first: the digits are doubled and the bit is added.
        private void FromBinaryNumber(uint number)
        {
            for (int bit = 31; bit >= 0; bit--)
            {
                int carry = (int)((number >> bit) & 1);
                for (int place = PointPlace; place < PointPlace + 10; place++)
                {
                    int sum = (_first[place] * 2) + carry;
                    carry = sum > 9 ? 1 : 0;
                    _first[place] = (byte)(sum - (10 * carry));
                }
            }
        }

        private void Calculate()
        {
            switch (Operation)
            {
                case Add:
                    AddOrSubtract(_secondNegative);
                    break;
                case Subtract:
                case Compare:
                    AddOrSubtract(!_secondNegative);
                    break;
                case Multiply:
                    MultiplyDigits();
                    break;
                default:
                    Invalid = _badDigit || _badSign;
                    _resultNegative = _firstNegative;
                    _first.CopyTo(_result, 0);
                    break;
            }
        }

        private void AddOrSubtract(bool secondNegative)
        {
            // 17.1, "restriction on scaling difference".
            int difference = HighEnd(_firstDescriptor) - HighEnd(_descriptor);
            Invalid = _badDigit || _badSign || _firstBadDigit || _firstBadSign || difference is < -32 or > 32;
            _resultNegative = _firstNegative;
            if (_firstNegative == secondNegative)
            {
                int carry = 0;
                for (int place = 0; place < Places; place++)
                {
                    int sum = _first[place] + _second[place] + carry;
                    carry = sum > 9 ? 1 : 0;
                    _result[place] = (byte)(sum - (10 * carry));
                }

                return;
            }

            // Different signs: the second is taken from the first. A borrow at the end says that the second is the larger one; then the
            // digits are turned round to the other side of zero, and the sign with them.
            if (TakeAway(_first, _second) != 0)
            {
                Array.Clear(_first);
                _result.CopyTo(_second, 0);
                TakeAway(_first, _second);
                _resultNegative = !_resultNegative;
            }
        }

        private int TakeAway(byte[] from, byte[] digits)
        {
            int borrow = 0;
            for (int place = 0; place < Places; place++)
            {
                int rest = from[place] - digits[place] - borrow;
                borrow = rest < 0 ? 1 : 0;
                _result[place] = (byte)(rest + (10 * borrow));
            }

            return borrow;
        }

        private static int HighEnd(uint descriptor)
        {
            return (((Width(descriptor) + 1) >> 1) << 1) - Scale(descriptor);
        }

        private void MultiplyDigits()
        {
            // "An operand with invalid digit * ZRO gives the result 0, not IVO" (17.4).
            bool zero = (!_firstBadDigit && IsZero(_first)) || (!_badDigit && IsZero(_second));
            Invalid = _badSign || _firstBadSign || ((_badDigit || _firstBadDigit) && !zero);
            _resultNegative = _firstNegative != _secondNegative;
            if (zero || Invalid)
            {
                return;
            }

            int low = Places;
            int high = 0;
            for (int place = 0; place < Places; place++)
            {
                if (_first[place] != 0)
                {
                    low = Math.Min(low, place);
                    high = place;
                }
            }

            for (int place = 0; place < Places; place++)
            {
                int times = _second[place];
                if (times == 0)
                {
                    continue;
                }

                int carry = 0;
                int at = place + low - PointPlace;
                for (int i = low; i <= high || carry != 0; i++)
                {
                    int sum = _result[at] + ((i <= high ? _first[i] : 0) * times) + carry;
                    carry = sum / 10;
                    _result[at++] = (byte)(sum - (10 * carry));
                }
            }
        }

        private static bool IsZero(ReadOnlySpan<byte> digits)
        {
            return digits.IndexOfAnyExcept((byte)0) < 0;
        }

        // Scales the result to the destination, sets the status and puts the digits in words.
        private void Finish(uint descriptor)
        {
            if (Operation == ToBinary)
            {
                // The microprogram takes 16 digits first. When the unit says "zero", there are no more (007251B).
                Zero = IsZero(_result.AsSpan(PointPlace + 16));
                Negative = _resultNegative && !IsZero(_result.AsSpan(PointPlace));
                _conversionStep = 0;
                return;
            }

            if (Operation == Compare)
            {
                // The destination that the microprogram gives (007205B) has room for the sign alone. The status is that of the whole difference, and there is no overflow (17.5).
                Zero = IsZero(_result);
                Negative = _resultNegative && !Zero;
                _wordsToGive = 0;
                return;
            }

            bool ascii = Operation == Unpack;
            int width = Width(descriptor);
            int digits = ascii && (descriptor & (FormUnsigned | FormSeparate)) != FormSeparate ? width : width - 1;
            int low = PointPlace - Scale(descriptor);
            if (Rounds && _result[low - 1] >= 5)
            {
                for (int place = low; ++_result[place] > 9; place++)
                {
                    _result[place] = 0;
                }
            }

            // A zero is positive, except when the digits that are not zero did not fit.
            Overflow = !IsZero(_result.AsSpan(low + digits));
            Zero = IsZero(_result.AsSpan(low, digits));
            Negative = _resultNegative && !Zero;
            bool minus = _resultNegative && (!Zero || Overflow);
            Array.Clear(_words);
            _wordsGiven = 0;
            _wordsToGive = ((width - 1) >> (ascii ? 2 : 3)) + 1;
            if (ascii)
            {
                WriteAscii(descriptor, width, low + digits - 1, minus);
            }
            else
            {
                WritePacked(descriptor, width, low + digits - 1, minus);
            }
        }

        private void WritePacked(uint descriptor, int width, int place, bool minus)
        {
            int at = (((width + 1) >> 1) << 1) - width;
            for (int i = 1; i < width; i++)
            {
                SetNibble(at++, _result[place--]);
            }

            SetNibble(at, (descriptor & FormUnsigned) != 0 ? UnsignedNibble : minus ? MinusNibble : PlusNibble);
        }

        private void SetNibble(int at, uint value)
        {
            _words[at >> 3] |= value << (28 - ((at & 7) << 2));
        }

        private void WriteAscii(uint descriptor, int width, int place, bool minus)
        {
            bool isUnsigned = (descriptor & FormUnsigned) != 0;
            bool separate = (descriptor & FormSeparate) != 0;
            int signAt = isUnsigned ? -1 : (descriptor & FormLeading) != 0 ? 0 : width - 1;
            for (int i = 0; i < width; i++)
            {
                uint code;
                if (i == signAt && separate)
                {
                    code = minus ? AsciiMinus : AsciiPlus;
                }
                else
                {
                    uint digit = _result[place--];
                    code = i != signAt ? AsciiZero + digit
                        : digit == 0 ? minus ? NegativeZero : PositiveZero
                        : digit - 1 + (minus ? NegativeOne : PositiveOne);
                }

                _words[i >> 2] |= code << (24 - ((i & 3) << 3));
            }
        }

        // The next word of the result. The bits of the destination that are not in the field are kept in one word, and the microprogram puts them into the
        // first one it stores for half bytes (007424B, then 4 down for each of the others, 007426B), and into the last one for bytes (007421B, 4 up).
        private bool Give(out uint word)
        {
            word = 0;
            if (Operation == ToBinary)
            {
                return GiveConverted(out word);
            }

            if (_wordsToGive == 0)
            {
                return false;
            }

            _wordsToGive--;
            word = _words[Operation == Unpack ? _wordsGiven++ : _wordsToGive];
            return true;
        }

        // Eight times for eight digits, and the lowest digits first. The microprogram takes the first seven words, shifts them 24, 20, 16, 12, 8, 4 and 0 places to the
        // right and adds them (007310B to 007337B). So the first word has the two lowest digits, each of the next one digit more, and the eighth has nothing.
        private bool GiveConverted(out uint word)
        {
            word = 0;
            int step = _conversionStep & 7;
            int place = PointPlace + (_conversionStep & ~7);
            _conversionStep++;
            if (step == 7 || place >= PointPlace + 32)
            {
                return false;
            }

            uint value = _result[place + step + 1];
            for (int i = 0; i <= step; i++)
            {
                value *= 10;
            }

            word = (step == 0 ? value + _result[place] : value) << (24 - (4 * step));
            return true;
        }
    }
}
