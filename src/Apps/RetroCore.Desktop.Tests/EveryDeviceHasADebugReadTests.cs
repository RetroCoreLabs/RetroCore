//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Reflection;
using System.Text;

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Every chip and every memory on a bus has a debug read of its own.
    /// </summary>
    /// <remarks>
    /// The debug windows, the <c>chip.*</c> commands and the memory views read with
    /// <see cref="IMemoryDevice.PeekByte"/> and <see cref="IIODevice.PeekPort"/>, which must leave the chip as it is. A
    /// class that writes neither gets the function of the interface, and that one does the real read: a flag can be
    /// cleared or a byte taken out of a queue because somebody looked. A chip gets the one of <see cref="ChipBase"/>,
    /// which refuses. This test reads the classes themselves, so a class
    /// that no machine builds by default is looked at as well.
    /// </remarks>
    [TestFixture]
    public sealed class EveryDeviceHasADebugReadTests
    {
        /// <summary>
        /// No class in any RetroCore library falls back to the real read for a debug read.
        /// </summary>
        [Test]
        public void EveryDeviceClass_HasADebugReadOfItsOwn()
        {
            StringBuilder problems = new StringBuilder();
            int looked = 0;
            string[] files = Directory.GetFiles(AppContext.BaseDirectory, "RetroCore.*.dll");
            Array.Sort(files, StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                string name = Path.GetFileNameWithoutExtension(files[i]);
                if (name.EndsWith(".Tests", StringComparison.Ordinal)) continue;
                Type[] types = Assembly.Load(new AssemblyName(name)).GetTypes();
                for (int j = 0; j < types.Length; j++)
                {
                    Type type = types[j];
                    if (!type.IsClass || type.IsAbstract || type.ContainsGenericParameters) continue;
                    bool isMemory = typeof(IMemoryDevice).IsAssignableFrom(type);
                    bool isPort = typeof(IIODevice).IsAssignableFrom(type);
                    if (!isMemory && !isPort) continue;
                    looked++;
                    if (isMemory && HasNone(type, typeof(IMemoryDevice), nameof(IMemoryDevice.PeekByte)))
                    {
                        problems.AppendLine($"{type.FullName}: no {nameof(IMemoryDevice.PeekByte)}");
                    }
                    if (isPort && HasNone(type, typeof(IIODevice), nameof(IIODevice.PeekPort)))
                    {
                        problems.AppendLine($"{type.FullName}: no {nameof(IIODevice.PeekPort)}");
                    }
                }
            }
            TestContext.Out.WriteLine($"{looked} device classes");
            Assert.That(looked, Is.GreaterThan(200), "the RetroCore libraries were not found next to the test");
            Assert.That(problems.ToString(), Is.Empty);
        }

        // True when a call of the interface's function on this class ends in the body of the interface (a real read) or
        // of the chip base class (which refuses).
        private static bool HasNone(Type type, Type contract, string function)
        {
            InterfaceMapping map = type.GetInterfaceMap(contract);
            for (int i = 0; i < map.InterfaceMethods.Length; i++)
            {
                if (map.InterfaceMethods[i].Name != function) continue;
                MethodInfo? target = map.TargetMethods[i];
                return target == null || target.DeclaringType == contract || target.DeclaringType == typeof(ChipBase);
            }
            return true;
        }
    }
}
