//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Scripting.Interpreter;
using NUnit.Framework;

namespace RetroCore.Commands.Scripting.Tests
{
    [TestFixture]
    public sealed class VariableExpanderTests
    {
        private readonly Dictionary<string, string> _vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "NAME", "retrocore" },
            { "PATH", "/tmp/images" },
        };

        [Test]
        public void Simple_Expansion()
        {
            Assert.That(VariableExpander.Expand("hello %NAME%", _vars), Is.EqualTo("hello retrocore"));
        }

        [Test]
        public void Case_Insensitive()
        {
            Assert.That(VariableExpander.Expand("hello %name%", _vars), Is.EqualTo("hello retrocore"));
        }

        [Test]
        public void Unknown_Variable_Preserved()
        {
            Assert.That(VariableExpander.Expand("hello %WORLD%", _vars), Is.EqualTo("hello %WORLD%"));
        }

        [Test]
        public void Multiple_Substitutions()
        {
            Assert.That(VariableExpander.Expand("%NAME%:%PATH%", _vars), Is.EqualTo("retrocore:/tmp/images"));
        }

        [Test]
        public void Double_Percent_Emits_Literal()
        {
            Assert.That(VariableExpander.Expand("100%%", _vars), Is.EqualTo("100%"));
        }

        [Test]
        public void No_Substitutions_Returns_Input_Unchanged()
        {
            Assert.That(VariableExpander.Expand("no percents here", _vars), Is.EqualTo("no percents here"));
        }
    }
}
