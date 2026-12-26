//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using RetroCore.Common;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.TestHelpers
{
    /// <summary>
    /// Proves that objects a test has let go of are released: it remembers them by weak reference
    /// and, after a forced collection, names every one something still holds.
    /// </summary>
    /// <remarks>
    /// Make and let go of the objects in a method of their own marked
    /// <c>[MethodImpl(MethodImplOptions.NoInlining)]</c>: a local in the test method keeps its
    /// object alive in a Debug build.
    /// </remarks>
    internal sealed class ReleaseCheck
    {
        /// <summary>What each object is.</summary>
        private readonly List<string> _names = new List<string>();

        /// <summary>The objects.</summary>
        private readonly List<WeakReference> _objects = new List<WeakReference>();

        /// <summary>Remember one object.</summary>
        /// <param name="name">What it is, for the failure text.</param>
        /// <param name="value">The object; null is not remembered.</param>
        public void Add(string name, object? value)
        {
            if (value == null) return;
            _names.Add(name);
            _objects.Add(new WeakReference(value));
        }

        /// <summary>Remember a machine and what every machine has: CPU, bus, scheduler, consoles, character devices.</summary>
        /// <param name="name">Which machine, for the failure text.</param>
        /// <param name="machine">The machine.</param>
        public void AddMachine(string name, MachineBase machine)
        {
            Add(name + " machine", machine);
            Add(name + " CPU", machine.Cpu);
            Add(name + " bus", machine.Bus);
            Add(name + " scheduler", machine.DeviceScheduler);
            Add(name + " character devices", machine.CharacterDevices);
            if (machine is RetroCore.Abstractions.Machines.Console.IConsoleHost consoles)
            {
                for (int i = 0; i < consoles.Consoles.Count; i++) Add(name + " console " + i, consoles.Consoles[i]);
            }
        }

        /// <summary>
        /// Collect everything and tell whether all remembered objects are released; a window test
        /// polls it while it pumps the UI, which lets go of a closed window some jobs later.
        /// </summary>
        /// <returns>True when nothing is held.</returns>
        public bool AllReleased()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            for (int i = 0; i < _objects.Count; i++)
            {
                if (_objects[i].IsAlive) return false;
            }

            return true;
        }

        /// <summary>Collect everything, then fail with the list of remembered objects still held.</summary>
        public void AssertReleased()
        {
            Assert.That(_objects.Count, Is.GreaterThan(0), "precondition: something was remembered");
            for (int i = 0; i < 3; i++)
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
                GC.WaitForPendingFinalizers();
            }

            List<string> held = new List<string>();
            for (int i = 0; i < _objects.Count; i++)
            {
                if (_objects[i].IsAlive) held.Add(_names[i]);
            }

            Assert.That(held, Is.Empty, "still held after a forced collection: " + string.Join(", ", held));
        }

        /// <summary>How many handlers the static logger events have, the one process-wide subscription list a host uses.</summary>
        /// <returns>The number of handlers.</returns>
        public static int LoggerHandlers()
        {
            int count = 0;
            FieldInfo[] fields = typeof(Logger).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].GetValue(null) is Delegate d && typeof(Delegate).IsAssignableFrom(fields[i].FieldType)) count += d.GetInvocationList().Length;
            }

            return count;
        }
    }
}
