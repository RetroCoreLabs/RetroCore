//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Media.Catalogue.Tests.Fakes
{
    /// <summary>
    /// Builds the shipped-sources list a test's fake machines are given, in place of the real
    /// <c>Sources/online-sources.json</c>, so a test never depends on what the real list holds.
    /// </summary>
    /// <remarks>
    /// A fake without a <c>[Machine]</c> attribute is named by its class name, the same rule
    /// <see cref="MediaCatalogueRegistry.MachineIdOf"/> uses for every machine.
    /// </remarks>
    public static class TestShippedSources
    {
        /// <summary>
        /// A list that gives one machine the sources passed.
        /// </summary>
        /// <param name="machineType">
        /// The fake machine.
        /// </param>
        /// <param name="sources">
        /// Its sources, in order.
        /// </param>
        /// <returns>
        /// The list.
        /// </returns>
        public static ShippedOnlineSources For(Type machineType, params MediaSourceDeclaration[] sources)
        {
            ShippedOnlineSources list = new ShippedOnlineSources();
            string id = MediaCatalogueRegistry.MachineIdOf(machineType);
            for (int i = 0; i < sources.Length; i++)
            {
                list.Add(id, sources[i]);
            }
            return list;
        }

        /// <summary>
        /// Gives <see cref="FakeStorageMachine"/> its one World of Dragon source in a registry.
        /// </summary>
        /// <param name="registry">
        /// The registry under test.
        /// </param>
        /// <returns>
        /// The same registry, so the call can wrap the line that builds it.
        /// </returns>
        public static MediaCatalogueRegistry WithFakeStorageMachine(MediaCatalogueRegistry registry)
        {
            registry.UseShippedSources(For(typeof(FakeStorageMachine), FakeStorageMachine.DragonSource));
            return registry;
        }
    }
}
