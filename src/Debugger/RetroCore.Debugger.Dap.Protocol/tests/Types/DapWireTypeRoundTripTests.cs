//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Protocol.Tests.Types
{
    /// <summary>
    /// Reflects over every <see cref="DapWireTypeAttribute"/>-decorated class in
    /// the Protocol assembly and runs a round-trip JSON assertion: serialise a
    /// default instance, deserialise, serialise again, assert the two JSON
    /// representations match. Cheap catch for forgotten <c>[JsonPropertyName]</c>
    /// attributes or newly-added properties that forgot to round-trip.
    /// </summary>
    [TestFixture]
    public class DapWireTypeRoundTripTests
    {
        /// <summary>
        /// Every DTO the Protocol package marks with <see cref="DapWireTypeAttribute"/>.
        /// Exposed as a static test-case source so NUnit generates one test per type.
        /// </summary>
        public static IEnumerable<Type> WireTypes()
        {
            Assembly asm = typeof(DapProtocolAssemblyMarker).Assembly;
            Type[] all = asm.GetTypes();
            List<Type> wire = new List<Type>();
            for (int i = 0; i < all.Length; i++)
            {
                Type t = all[i];
                if (t.IsAbstract || t.IsInterface) continue;
                if (t.GetCustomAttribute<DapWireTypeAttribute>(inherit: false) == null) continue;
                // Must be publicly constructible with a parameterless ctor.
                if (t.GetConstructor(Type.EmptyTypes) == null) continue;
                wire.Add(t);
            }
            return wire;
        }

        [TestCaseSource(nameof(WireTypes))]
        public void DefaultInstance_RoundTripsToSelf(Type type)
        {
            object? instance = Activator.CreateInstance(type);
            Assert.That(instance, Is.Not.Null, "Could not construct " + type.FullName);

            JsonSerializerOptions opts = DapJsonOptions.Default;
            string first = JsonSerializer.Serialize(instance, type, opts);
            object? roundTrip = JsonSerializer.Deserialize(first, type, opts);
            Assert.That(roundTrip, Is.Not.Null, "Deserialise returned null for " + type.FullName);
            string second = JsonSerializer.Serialize(roundTrip, type, opts);

            Assert.That(second, Is.EqualTo(first), "Round-trip mismatch for " + type.FullName);
        }

        [Test]
        public void WireTypes_AreNonEmpty()
        {
            int count = 0;
            foreach (Type _ in WireTypes()) count++;
            // We've decorated ~90 types (Messages + Types + Requests + Responses + Events).
            // If this plummets below 50 something regressed a whole category.
            Assert.That(count, Is.GreaterThan(50), "Expected at least 50 [DapWireType] DTOs.");
        }
    }
}
