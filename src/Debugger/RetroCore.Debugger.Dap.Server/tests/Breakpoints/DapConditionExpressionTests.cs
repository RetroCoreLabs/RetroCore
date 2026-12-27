//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Dap.Server.Breakpoints;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Breakpoints
{
    /// <summary>
    /// The condition a break point may carry: numbers, register names, memory in square
    /// brackets, and the operators between them.
    /// </summary>
    [TestFixture]
    public class DapConditionExpressionTests
    {
        /// <summary>Registers and memory from two plain tables.</summary>
        private sealed class TableValues : IConditionValues
        {
            public readonly Dictionary<string, long> Registers = new Dictionary<string, long>();
            public readonly Dictionary<long, long> Memory = new Dictionary<long, long>();

            public bool TryGetRegister(string name, out long value) => Registers.TryGetValue(name, out value);

            public bool TryReadMemory(long address, out long value) => Memory.TryGetValue(address, out value);
        }

        private static long Evaluate(string text, TableValues? values = null)
        {
            Assert.That(DapConditionExpression.TryParse(text, out DapConditionExpression? expression, out string error), Is.True, error);
            Assert.That(expression!.TryEvaluate(values ?? new TableValues(), out long value, out string problem), Is.True, problem);
            return value;
        }

        [TestCase("123", 123)]
        [TestCase("0777", 511)]
        [TestCase("0xFF", 255)]
        [TestCase("0Xff", 255)]
        [TestCase("0", 0)]
        public void Numbers_TenBased_EightBasedWithALeadingZero_SixteenBasedWith0x(string text, long expected)
        {
            Assert.That(Evaluate(text), Is.EqualTo(expected));
        }

        [TestCase("2 + 3 * 4", 14)]
        [TestCase("(2 + 3) * 4", 20)]
        [TestCase("10 - 4 - 3", 3)]
        [TestCase("17 / 5", 3)]
        [TestCase("17 % 5", 2)]
        [TestCase("-5 + 7", 2)]
        [TestCase("~0 & 0xFF", 255)]
        [TestCase("6 & 3", 2)]
        [TestCase("6 | 3", 7)]
        [TestCase("6 ^ 3", 5)]
        public void Arithmetic_FollowsTheUsualOrder(string text, long expected)
        {
            Assert.That(Evaluate(text), Is.EqualTo(expected));
        }

        [TestCase("1 == 1", 1)]
        [TestCase("1 = 1", 1)]
        [TestCase("1 != 1", 0)]
        [TestCase("2 > 1", 1)]
        [TestCase("2 < 1", 0)]
        [TestCase("2 >= 2", 1)]
        [TestCase("2 <= 1", 0)]
        public void Comparisons_GiveOneOrZero_AndASingleEqualsSignCompares(string text, long expected)
        {
            Assert.That(Evaluate(text), Is.EqualTo(expected));
        }

        // The one that shows the binding order: & binds tighter than ==, as in the nd100x
        // debugger, so the brackets in "(PCR & 074000) == 020000" are needed.
        [TestCase("(0x1234 & 0xFF00) == 0x1200", 1)]
        [TestCase("1 | 2 == 2", 1)]
        [TestCase("1 == 1 && 2 == 2", 1)]
        [TestCase("1 == 1 && 2 == 3", 0)]
        [TestCase("1 == 2 || 2 == 2", 1)]
        [TestCase("0 || 0", 0)]
        [TestCase("1 || 0 && 0", 1)]
        public void LogicBindsLoosest(string text, long expected)
        {
            Assert.That(Evaluate(text), Is.EqualTo(expected));
        }

        [TestCase("1 and 1", 1)]
        [TestCase("1 AND 0", 0)]
        [TestCase("0 or 1", 1)]
        [TestCase("0 Or 0", 0)]
        [TestCase("not 0", 1)]
        [TestCase("NOT (1 = 1)", 0)]
        [TestCase("!0", 1)]
        [TestCase("!5", 0)]
        public void TheWordsAndOrNot_WorkInAnyLetterCase(string text, long expected)
        {
            Assert.That(Evaluate(text), Is.EqualTo(expected));
        }

        [Test]
        public void RegisterNames_AreReadWhenTheConditionIsWorkedOut()
        {
            TableValues values = new TableValues();
            values.Registers["PIL"] = 1;
            values.Registers["A"] = 0x200;

            Assert.That(Evaluate("PIL == 1 && A > 0x100", values), Is.EqualTo(1));
            values.Registers["A"] = 0x100;
            Assert.That(Evaluate("PIL == 1 && A > 0x100", values), Is.EqualTo(0));
            Assert.That(Evaluate("PIL=1 and A=0x100", values), Is.EqualTo(1), "no spaces needed");
        }

        [Test]
        public void AWordThatOnlyStartsWithAndOrNot_IsARegisterName()
        {
            TableValues values = new TableValues();
            values.Registers["android"] = 7;
            values.Registers["ORB"] = 8;
            values.Registers["nothing"] = 9;

            Assert.That(Evaluate("android + ORB + nothing", values), Is.EqualTo(24));
        }

        [Test]
        public void SquareBrackets_ReadMemoryAtTheAddressInside()
        {
            TableValues values = new TableValues();
            values.Registers["X"] = 0x10;
            values.Memory[0xE780] = 5;
            values.Memory[0x12] = 0xE780;

            Assert.That(Evaluate("[0xE780] < 0x0010", values), Is.EqualTo(1));
            Assert.That(Evaluate("[X + 2]", values), Is.EqualTo(0xE780));
            Assert.That(Evaluate("[[X + 2]]", values), Is.EqualTo(5), "memory through memory");
        }

        [Test]
        public void RegisterNames_AreListed()
        {
            Assert.That(DapConditionExpression.TryParse("PIL == 1 && (A > [X])", out DapConditionExpression? expression, out _), Is.True);
            List<string> names = new List<string>();

            expression!.AddRegisterNames(names);

            Assert.That(names, Is.EqualTo(new[] { "PIL", "A", "X" }));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("1 +")]
        [TestCase("(1 + 2")]
        [TestCase("[1 + 2")]
        [TestCase("1 2")]
        [TestCase("1 == == 2")]
        [TestCase("089")]
        [TestCase("0xZZ")]
        [TestCase("12abc")]
        [TestCase("A $ B")]
        [TestCase(")")]
        public void TextThatIsNoCondition_IsRefusedWithAReason(string text)
        {
            bool ok = DapConditionExpression.TryParse(text, out DapConditionExpression? expression, out string error);

            Assert.That(ok, Is.False);
            Assert.That(expression, Is.Null);
            Assert.That(error, Is.Not.Empty);
        }

        [Test]
        public void TenThousandOpeningBrackets_AreRefused_NotACrash()
        {
            string text = new string('(', 10000) + "1" + new string(')', 10000);

            Assert.That(DapConditionExpression.TryParse(text, out _, out string error), Is.False);
            Assert.That(error, Does.Contain("nested too deep"));
        }

        [Test]
        public void AnUnknownRegister_IsAProblem_NotZero()
        {
            Assert.That(DapConditionExpression.TryParse("NOSUCH == 0", out DapConditionExpression? expression, out _), Is.True);

            bool ok = expression!.TryEvaluate(new TableValues(), out _, out string problem);

            Assert.That(ok, Is.False);
            Assert.That(problem, Does.Contain("NOSUCH"));
        }

        [Test]
        public void MemoryThatCannotBeRead_IsAProblem_NotZero()
        {
            Assert.That(DapConditionExpression.TryParse("[0x4000] == 0", out DapConditionExpression? expression, out _), Is.True);

            bool ok = expression!.TryEvaluate(new TableValues(), out _, out string problem);

            Assert.That(ok, Is.False);
            Assert.That(problem, Does.Contain("0x4000"));
        }

        [TestCase("1 / 0")]
        [TestCase("1 % 0")]
        public void DivisionByZero_IsAProblem(string text)
        {
            Assert.That(DapConditionExpression.TryParse(text, out DapConditionExpression? expression, out _), Is.True);

            Assert.That(expression!.TryEvaluate(new TableValues(), out _, out string problem), Is.False);
            Assert.That(problem, Does.Contain("zero"));
        }

        [Test]
        public void ALongChainOfAdditions_NeedsNoDeepStack()
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder("1");
            for (int i = 0; i < 500; i++) text.Append(" + 1");

            Assert.That(Evaluate(text.ToString()), Is.EqualTo(501));
        }

        [Test]
        public void ManyNestedOperands_UseAStackOfTheRightDepth()
        {
            // 1 + (1 + (1 + ... )) forty levels deep: more than the 32 values kept on the
            // fast path, so the longer stack is used.
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            for (int i = 0; i < 40; i++) text.Append("1 + (");
            text.Append('1');
            text.Append(')', 40);

            Assert.That(Evaluate(text.ToString()), Is.EqualTo(41));
        }
    }
}
