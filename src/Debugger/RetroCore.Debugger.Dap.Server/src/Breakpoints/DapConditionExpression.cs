//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Common;

namespace RetroCore.Debugger.Dap.Server.Breakpoints
{
    /// <summary>
    /// What a condition reads while it is worked out: the registers of the CPU and the memory
    /// of the machine.
    /// </summary>
    public interface IConditionValues
    {
        /// <summary>Gives the value of a register by its name.</summary>
        /// <param name="name">The name as written in the condition.</param>
        /// <param name="value">Receives the value.</param>
        /// <returns><see langword="false"/> when the CPU has no register of that name.</returns>
        bool TryGetRegister(string name, out long value);

        /// <summary>Gives what stands in memory at an address, without side effects.</summary>
        /// <param name="address">The address inside the square brackets.</param>
        /// <param name="value">Receives the value.</param>
        /// <returns><see langword="false"/> when nothing can be read there.</returns>
        bool TryReadMemory(long address, out long value);
    }

    /// <summary>
    /// A break point condition such as <c>PIL == 1 &amp;&amp; A &gt; 0x100</c> or
    /// <c>[0xE780] &lt; 16</c>, read once when the break point is set and worked out each time
    /// the break point is reached.
    /// </summary>
    /// <remarks>
    /// <para>The form is the one the nd100x debugger takes, so a condition written for one
    /// works in the other. Lowest binding first: <c>||</c> or <c>or</c>; <c>&amp;&amp;</c> or
    /// <c>and</c>; <c>|</c>; <c>^</c>; <c>&amp;</c>; <c>==</c>, <c>=</c> and <c>!=</c>;
    /// <c>&lt;</c>, <c>&gt;</c>, <c>&lt;=</c>, <c>&gt;=</c>; <c>+</c> and <c>-</c>; <c>*</c>,
    /// <c>/</c> and <c>%</c>; then the one-sided <c>!</c> or <c>not</c>, <c>~</c> and
    /// <c>-</c>. A single <c>=</c> compares; nothing is ever assigned. Brackets group.</para>
    /// <para>A value is a number (<c>123</c> or <c>D123</c> ten-based, <c>777B</c> eight-based,
    /// <c>0xFF</c> sixteen-based, and <c>0777</c> eight-based on a machine that counts in eights), a register name, or <c>[expression]</c>: what stands in
    /// memory at that address. The words <c>and</c>, <c>or</c> and <c>not</c> may be written in
    /// capital or small letters.</para>
    /// <para>The text is turned into a list of steps once (operands first, then the
    /// operation). Working it out walks that list with a small stack and makes no objects.</para>
    /// </remarks>
    public sealed class DapConditionExpression
    {
        private enum Step : byte
        {
            Number,
            Register,
            Memory,
            LogicalOr,
            LogicalAnd,
            BitOr,
            BitXor,
            BitAnd,
            Equal,
            NotEqual,
            Less,
            Greater,
            LessOrEqual,
            GreaterOrEqual,
            Add,
            Subtract,
            Multiply,
            Divide,
            Remainder,
            LogicalNot,
            BitNot,
            Negate,
        }

        private readonly Step[] _steps;
        private readonly long[] _numbers;
        private readonly string?[] _names;
        private readonly int _stackDepth;

        private DapConditionExpression(string text, Step[] steps, long[] numbers, string?[] names, int stackDepth)
        {
            Text = text;
            _steps = steps;
            _numbers = numbers;
            _names = names;
            _stackDepth = stackDepth;
        }

        /// <summary>The condition as it was written.</summary>
        public string Text { get; }

        /// <summary>Reads a condition.</summary>
        /// <param name="text">The condition as written.</param>
        /// <param name="expression">Receives the condition, ready to be worked out.</param>
        /// <param name="error">Receives what is wrong with the text, in plain words.</param>
        /// <returns><see langword="false"/> when the text is not a condition.</returns>
        /// <remarks>A zero in front makes a number eight-based here, as in nd100x's debugger.</remarks>
        public static bool TryParse(string? text, out DapConditionExpression? expression, out string error)
        {
            return TryParse(text, true, null, out expression, out error);
        }

        /// <summary>Reads a condition for one machine.</summary>
        /// <param name="text">The condition as written.</param>
        /// <param name="countsInEights">True on a machine where a zero in front makes a number eight-based.</param>
        /// <param name="registers">
        /// Knows the register names, or null. A word such as <c>D7</c> is a register when the CPU has
        /// one of that name, and otherwise the ten-based number 7; with null it is always a name.
        /// </param>
        /// <param name="expression">Receives the condition, ready to be worked out.</param>
        /// <param name="error">Receives what is wrong with the text, in plain words.</param>
        /// <returns><see langword="false"/> when the text is not a condition.</returns>
        public static bool TryParse(string? text, bool countsInEights, IConditionValues? registers, out DapConditionExpression? expression, out string error)
        {
            expression = null;
            error = "";
            if (string.IsNullOrWhiteSpace(text))
            {
                error = "The condition is empty.";
                return false;
            }

            Parser parser = new Parser(text, countsInEights, registers);
            if (!parser.ParseWhole(out error))
            {
                return false;
            }

            expression = new DapConditionExpression(text, parser.Steps.ToArray(), parser.Numbers.ToArray(), parser.Names.ToArray(), parser.MaxDepth);
            return true;
        }

        /// <summary>Lists the register names the condition reads.</summary>
        /// <param name="names">The list to add the names to.</param>
        public void AddRegisterNames(List<string> names)
        {
            for (int i = 0; i < _steps.Length; i++)
            {
                if (_steps[i] == Step.Register)
                {
                    names.Add(_names[i]!);
                }
            }
        }

        /// <summary>Works the condition out.</summary>
        /// <param name="values">Where registers and memory are read.</param>
        /// <param name="value">Receives the value; a condition holds when it is not zero.</param>
        /// <param name="error">Receives why it could not be worked out.</param>
        /// <returns>
        /// <see langword="false"/> when it could not be worked out: an unknown register, memory
        /// that cannot be read, a division by zero.
        /// </returns>
        public bool TryEvaluate(IConditionValues values, out long value, out string error)
        {
            value = 0;
            error = "";
            Span<long> stack = _stackDepth <= 32 ? stackalloc long[32] : new long[_stackDepth];
            int top = 0;

            for (int i = 0; i < _steps.Length; i++)
            {
                Step step = _steps[i];
                switch (step)
                {
                    case Step.Number:
                        stack[top++] = _numbers[i];
                        continue;

                    case Step.Register:
                        if (!values.TryGetRegister(_names[i]!, out long registerValue))
                        {
                            error = "Unknown register name: " + _names[i];
                            return false;
                        }
                        stack[top++] = registerValue;
                        continue;

                    case Step.Memory:
                        if (!values.TryReadMemory(stack[top - 1], out long memoryValue))
                        {
                            error = "Cannot read memory at 0x" + stack[top - 1].ToString("X", CultureInfo.InvariantCulture);
                            return false;
                        }
                        stack[top - 1] = memoryValue;
                        continue;

                    case Step.LogicalNot:
                        stack[top - 1] = stack[top - 1] == 0 ? 1 : 0;
                        continue;

                    case Step.BitNot:
                        stack[top - 1] = ~stack[top - 1];
                        continue;

                    case Step.Negate:
                        stack[top - 1] = -stack[top - 1];
                        continue;
                }

                long right = stack[--top];
                long left = stack[top - 1];
                long result;
                switch (step)
                {
                    case Step.LogicalOr: result = (left != 0 || right != 0) ? 1 : 0; break;
                    case Step.LogicalAnd: result = (left != 0 && right != 0) ? 1 : 0; break;
                    case Step.BitOr: result = left | right; break;
                    case Step.BitXor: result = left ^ right; break;
                    case Step.BitAnd: result = left & right; break;
                    case Step.Equal: result = left == right ? 1 : 0; break;
                    case Step.NotEqual: result = left != right ? 1 : 0; break;
                    case Step.Less: result = left < right ? 1 : 0; break;
                    case Step.Greater: result = left > right ? 1 : 0; break;
                    case Step.LessOrEqual: result = left <= right ? 1 : 0; break;
                    case Step.GreaterOrEqual: result = left >= right ? 1 : 0; break;
                    case Step.Add: result = left + right; break;
                    case Step.Subtract: result = left - right; break;
                    case Step.Multiply: result = left * right; break;
                    case Step.Divide:
                    case Step.Remainder:
                        if (right == 0)
                        {
                            error = "Division by zero.";
                            return false;
                        }
                        // long.MinValue / -1 does not fit; the remainder of it is 0.
                        if (right == -1)
                        {
                            result = step == Step.Divide ? unchecked(-left) : 0;
                        }
                        else
                        {
                            result = step == Step.Divide ? left / right : left % right;
                        }
                        break;
                    default:
                        error = "Internal error: unknown step.";
                        return false;
                }
                stack[top - 1] = result;
            }

            value = stack[0];
            return true;
        }

        /// <summary>Turns the text into the list of steps, one binding level per method.</summary>
        private sealed class Parser
        {
            public readonly List<Step> Steps = new List<Step>();
            public readonly List<long> Numbers = new List<long>();
            public readonly List<string?> Names = new List<string?>();
            public int MaxDepth;

            private readonly string _text;
            private int _position;
            private int _depth;
            private int _nesting;
            private string _error = "";

            // Deep enough for any condition a person writes; stops a text of ten thousand
            // opening brackets from using up the program's stack.
            private const int MaxNesting = 64;

            private readonly bool _countsInEights;
            private readonly IConditionValues? _registers;

            public Parser(string text, bool countsInEights, IConditionValues? registers)
            {
                _text = text;
                _countsInEights = countsInEights;
                _registers = registers;
            }

            public bool ParseWhole(out string error)
            {
                bool ok = ParseLogicalOr();
                if (ok)
                {
                    SkipSpaces();
                    if (_position < _text.Length)
                    {
                        ok = Fail("Unexpected '" + _text.Substring(_position) + "'.");
                    }
                }
                error = _error;
                return ok;
            }

            private bool Fail(string message)
            {
                if (_error.Length == 0)
                {
                    _error = message + " (at position " + (_position + 1).ToString(CultureInfo.InvariantCulture) + " of: " + _text + ")";
                }
                return false;
            }

            private void Emit(Step step, long number, string? name, int stackChange)
            {
                Steps.Add(step);
                Numbers.Add(number);
                Names.Add(name);
                _depth += stackChange;
                if (_depth > MaxDepth)
                {
                    MaxDepth = _depth;
                }
            }

            private void SkipSpaces()
            {
                while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
                {
                    _position++;
                }
            }

            private bool TakeSymbol(string symbol)
            {
                SkipSpaces();
                if (string.CompareOrdinal(_text, _position, symbol, 0, symbol.Length) != 0)
                {
                    return false;
                }
                _position += symbol.Length;
                return true;
            }

            // Takes one symbol only when it is not the start of a longer one: "&" but not "&&".
            private bool TakeSymbolNotFollowedBy(char symbol, char notNext)
            {
                SkipSpaces();
                if (_position >= _text.Length || _text[_position] != symbol)
                {
                    return false;
                }
                if (_position + 1 < _text.Length && _text[_position + 1] == notNext)
                {
                    return false;
                }
                _position++;
                return true;
            }

            // Takes a word such as "and" only when it stands alone: "android" is a name.
            private bool TakeWord(string word)
            {
                SkipSpaces();
                if (string.Compare(_text, _position, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) != 0)
                {
                    return false;
                }
                int after = _position + word.Length;
                if (after < _text.Length && IsNameChar(_text[after]))
                {
                    return false;
                }
                _position = after;
                return true;
            }

            private static bool IsNameStart(char c)
            {
                return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '_';
            }

            private static bool IsNameChar(char c)
            {
                return IsNameStart(c) || (c >= '0' && c <= '9');
            }

            private bool ParseLogicalOr()
            {
                if (!ParseLogicalAnd()) return false;
                while (TakeSymbol("||") || TakeWord("or"))
                {
                    if (!ParseLogicalAnd()) return false;
                    Emit(Step.LogicalOr, 0, null, -1);
                }
                return true;
            }

            private bool ParseLogicalAnd()
            {
                if (!ParseBitOr()) return false;
                while (TakeSymbol("&&") || TakeWord("and"))
                {
                    if (!ParseBitOr()) return false;
                    Emit(Step.LogicalAnd, 0, null, -1);
                }
                return true;
            }

            private bool ParseBitOr()
            {
                if (!ParseBitXor()) return false;
                while (TakeSymbolNotFollowedBy('|', '|'))
                {
                    if (!ParseBitXor()) return false;
                    Emit(Step.BitOr, 0, null, -1);
                }
                return true;
            }

            private bool ParseBitXor()
            {
                if (!ParseBitAnd()) return false;
                while (TakeSymbol("^"))
                {
                    if (!ParseBitAnd()) return false;
                    Emit(Step.BitXor, 0, null, -1);
                }
                return true;
            }

            private bool ParseBitAnd()
            {
                if (!ParseEquality()) return false;
                while (TakeSymbolNotFollowedBy('&', '&'))
                {
                    if (!ParseEquality()) return false;
                    Emit(Step.BitAnd, 0, null, -1);
                }
                return true;
            }

            private bool ParseEquality()
            {
                if (!ParseComparison()) return false;
                while (true)
                {
                    Step step;
                    if (TakeSymbol("==")) step = Step.Equal;
                    else if (TakeSymbol("!=")) step = Step.NotEqual;
                    else if (TakeSymbol("=")) step = Step.Equal;
                    else return true;

                    if (!ParseComparison()) return false;
                    Emit(step, 0, null, -1);
                }
            }

            private bool ParseComparison()
            {
                if (!ParseAdditive()) return false;
                while (true)
                {
                    Step step;
                    if (TakeSymbol("<=")) step = Step.LessOrEqual;
                    else if (TakeSymbol(">=")) step = Step.GreaterOrEqual;
                    else if (TakeSymbol("<")) step = Step.Less;
                    else if (TakeSymbol(">")) step = Step.Greater;
                    else return true;

                    if (!ParseAdditive()) return false;
                    Emit(step, 0, null, -1);
                }
            }

            private bool ParseAdditive()
            {
                if (!ParseMultiplicative()) return false;
                while (true)
                {
                    Step step;
                    if (TakeSymbol("+")) step = Step.Add;
                    else if (TakeSymbol("-")) step = Step.Subtract;
                    else return true;

                    if (!ParseMultiplicative()) return false;
                    Emit(step, 0, null, -1);
                }
            }

            private bool ParseMultiplicative()
            {
                if (!ParseUnary()) return false;
                while (true)
                {
                    Step step;
                    if (TakeSymbol("*")) step = Step.Multiply;
                    else if (TakeSymbol("/")) step = Step.Divide;
                    else if (TakeSymbol("%")) step = Step.Remainder;
                    else return true;

                    if (!ParseUnary()) return false;
                    Emit(step, 0, null, -1);
                }
            }

            private bool ParseUnary()
            {
                Step step;
                if (TakeSymbolNotFollowedBy('!', '=') || TakeWord("not")) step = Step.LogicalNot;
                else if (TakeSymbol("~")) step = Step.BitNot;
                else if (TakeSymbol("-")) step = Step.Negate;
                else return ParsePrimary();

                if (++_nesting > MaxNesting) return Fail("The condition is nested too deep.");
                bool ok = ParseUnary();
                _nesting--;
                if (!ok) return false;
                Emit(step, 0, null, 0);
                return true;
            }

            private bool ParsePrimary()
            {
                SkipSpaces();
                if (_position >= _text.Length)
                {
                    return Fail("A value is missing at the end.");
                }

                char c = _text[_position];
                if (c == '(' || c == '[')
                {
                    char close = c == '(' ? ')' : ']';
                    _position++;
                    if (++_nesting > MaxNesting) return Fail("The condition is nested too deep.");
                    bool ok = ParseLogicalOr();
                    _nesting--;
                    if (!ok) return false;
                    SkipSpaces();
                    if (_position >= _text.Length || _text[_position] != close)
                    {
                        return Fail("'" + close + "' is missing.");
                    }
                    _position++;
                    if (c == '[')
                    {
                        Emit(Step.Memory, 0, null, 0);
                    }
                    return true;
                }

                if (c >= '0' && c <= '9')
                {
                    return ParseNumber();
                }

                if (IsNameStart(c))
                {
                    int start = _position;
                    while (_position < _text.Length && IsNameChar(_text[_position]))
                    {
                        _position++;
                    }
                    string name = _text.Substring(start, _position - start);
                    if (_registers != null && (c == 'D' || c == 'd')
                        && !_registers.TryGetRegister(name, out _)
                        && NumberText.TryParse(name, _countsInEights, out ulong tenBased) && tenBased <= long.MaxValue)
                    {
                        Emit(Step.Number, (long)tenBased, null, 1);
                        return true;
                    }
                    Emit(Step.Register, 0, name, 1);
                    return true;
                }

                return Fail("Unexpected '" + c + "'.");
            }

            private bool ParseNumber()
            {
                int start = _position;
                while (_position < _text.Length && IsNameChar(_text[_position]))
                {
                    _position++;
                }
                ReadOnlySpan<char> digits = _text.AsSpan(start, _position - start);

                // A number written with 0x may use all 64 bits; the others stop where the sign begins.
                bool sixteenBased = digits.Length > 1 && (digits[1] == 'x' || digits[1] == 'X');
                if (!NumberText.TryParse(digits, _countsInEights, out ulong number) || (!sixteenBased && number > long.MaxValue))
                {
                    _position = start;
                    return Fail("'" + digits.ToString() + "' is not a number (123 or D123 ten-based, 777B eight-based, 0xFF sixteen-based).");
                }

                Emit(Step.Number, unchecked((long)number), null, 1);
                return true;
            }
        }
    }
}
