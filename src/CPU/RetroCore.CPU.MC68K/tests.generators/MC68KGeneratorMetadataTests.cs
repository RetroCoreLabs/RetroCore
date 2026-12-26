//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Generators.Tests
{
    /// <summary>
    /// Smoke tests for the MC68K Roslyn source generator. Full
    /// generated-output validation lives in the main MC68K test suite —
    /// the generator runs at compile time on every MC68K build, so the
    /// 1571 instruction-execution tests there are the real correctness
    /// gate. This file guards the contract surface so the generator
    /// project does not silently disappear from the build graph (e.g.
    /// when someone bumps Microsoft.CodeAnalysis and the interface
    /// implementation accidentally breaks).
    /// </summary>
    [TestFixture]
    public class MC68KGeneratorMetadataTests
    {
        [Test]
        public void Generator_Class_ImplementsISourceGenerator()
        {
            Assert.That(typeof(ISourceGenerator).IsAssignableFrom(typeof(MC68KInstructionGenerator)),
                Is.True,
                "MC68KInstructionGenerator must implement ISourceGenerator so the Roslyn pipeline invokes it.");
        }

        [Test]
        public void Generator_Class_HasParameterlessCtor_RequiredByRoslyn()
        {
            // Roslyn instantiates generators reflectively via the no-arg ctor.
            // Adding a required ctor parameter silently disables the generator
            // in every consuming MC68K project — guard against the regression.
            var ctor = typeof(MC68KInstructionGenerator).GetConstructor(Type.EmptyTypes);
            Assert.That(ctor, Is.Not.Null,
                "MC68KInstructionGenerator must keep a parameterless ctor; Roslyn cannot construct generators with required arguments.");
        }
    }
}
