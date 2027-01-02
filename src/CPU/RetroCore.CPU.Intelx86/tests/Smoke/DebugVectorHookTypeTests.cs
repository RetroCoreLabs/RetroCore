//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Reflection;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Smoke
{
    /// <summary>
    /// The hook <see cref="Cpu8086.DebugVectorRaised"/> has a delegate type of its own. The house rule for
    /// C# in this repository is named delegates only, never a bare Action or Func, so that the type says what
    /// the handler is told.
    /// </summary>
    [TestFixture]
    public class DebugVectorHookTypeTests
    {
        /// <summary>
        /// The field is looked up by name, so the test reports a wrong type instead of failing to build.
        /// </summary>
        [Test]
        public void TheHookHasItsOwnDelegateType()
        {
            FieldInfo? field = typeof(Cpu8086).GetField("DebugVectorRaised", BindingFlags.Public | BindingFlags.Static);

            Assert.That(field, Is.Not.Null, "the public static field DebugVectorRaised");
            Assert.That(field!.FieldType.FullName, Is.EqualTo("RetroCore.CPU.Intelx86.DebugVectorHandler"));
        }

        /// <summary>
        /// A handler written as a method with one byte parameter is called with the vector number.
        /// </summary>
        [Test]
        public void AMethodWithOneByteParameterIsAHandler()
        {
            FieldInfo field = typeof(Cpu8086).GetField("DebugVectorRaised", BindingFlags.Public | BindingFlags.Static)!;
            MethodInfo invoke = field.FieldType.GetMethod("Invoke")!;
            ParameterInfo[] parameters = invoke.GetParameters();

            Assert.That(invoke.ReturnType, Is.EqualTo(typeof(void)));
            Assert.That(parameters.Length, Is.EqualTo(1));
            Assert.That(parameters[0].ParameterType, Is.EqualTo(typeof(byte)));
            Assert.That(parameters[0].Name, Is.EqualTo("vector"));
        }
    }
}
