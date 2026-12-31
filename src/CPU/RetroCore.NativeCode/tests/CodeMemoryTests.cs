//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using System.IO;
using NUnit.Framework;

namespace RetroCore.NativeCode.Tests
{
    /// <summary>
    /// A computer that gives no memory for generated code is no error: there is one line that says so.
    /// </summary>
    [TestFixture]
    public sealed class CodeMemoryTests
    {
        private static readonly Exception[] s_refusals =
        {
            new InvalidOperationException("not today"),
            new PlatformNotSupportedException("not today"),
            new OutOfMemoryException("not today"),
            new IOException("not today"),
            new Win32Exception("not today"),
            new DllNotFoundException("not today"),
            new EntryPointNotFoundException("not today"),
        };

        [TestCaseSource(nameof(s_refusals))]
        public void ARefusal_IsOneLine(Exception refusal)
        {
            ExecutableMemory? memory = CodeMemory.TryCreate("TEST", 4096, _ => throw refusal, out string? problem);
            Assert.That(memory, Is.Null);
            Assert.That(problem, Does.StartWith("TEST: this computer cannot run generated code ("));
            Assert.That(problem, Does.EndWith("The machine runs without it, only slower."));
            Assert.That(problem, Does.Not.Contain("\n"));
            if (ExecutableMemory.IsSupported) Assert.That(problem, Does.Contain("not today"));
        }

        [Test]
        public void AnotherFault_IsNotHidden()
        {
            if (!ExecutableMemory.IsSupported) Assert.Pass("nothing is asked for here");
            Assert.That(() => CodeMemory.TryCreate("TEST", 4096, _ => throw new NullReferenceException(), out _), Throws.TypeOf<NullReferenceException>());
        }

        [Test]
        public void WithMemory_ThereIsNoLine()
        {
            using ExecutableMemory? memory = CodeMemory.TryCreate("TEST", 4096, null, out string? problem);
            Assert.That(memory != null, Is.EqualTo(ExecutableMemory.IsSupported));
            Assert.That(problem == null, Is.EqualTo(ExecutableMemory.IsSupported));
        }
    }
}
