//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Registry;
using NUnit.Framework;

namespace RetroCore.Commands.Tests
{
    /// <summary>
    /// Assembly scanning is best-effort: a module whose constructor dependencies this host does
    /// not register is simply unavailable here, and must NOT take down every other module in the
    /// same assembly.
    ///
    /// <para><b>The defect these tests exist for:</b> <c>DapCpuCommandModule</c> needs a
    /// <c>DapDebugSession</c> and a <c>MultiCpuDapCoordinator</c>. In a host that registers
    /// neither, activation threw <see cref="InvalidOperationException"/> straight out of
    /// <c>CliIntegrationBootstrap.Create</c>, so the host came up with NO commands at all and
    /// 22 unrelated tests failed on it. The workaround was for every host to list such modules by
    /// name in <c>skipNames</c> up front, which does not scale — nobody had listed "dapcpu".</para>
    /// </summary>
    [TestFixture]
    public sealed class DiscoveryToleranceTests
    {
        /// <summary>A module this test assembly can always build.</summary>
        [CommandModule(Name = "buildable", Description = "Always constructible.")]
        public sealed class BuildableModule
        {
            /// <summary>Trivial command so the module has something to register.</summary>
            /// <param name="ctx">Dispatch context.</param>
            [Command("buildable.ping", Description = "Ping.")]
            public void Ping(ICommandContext ctx) { }
        }

        /// <summary>A service no test host registers, so the module below can never be activated.</summary>
        public sealed class NeverRegisteredService { }

        /// <summary>Stands in for DapCpuCommandModule: one required dependency, no parameterless ctor.</summary>
        [CommandModule(Name = "unbuildable", Description = "Needs a service nobody registers.")]
        public sealed class UnbuildableModule
        {
            /// <summary>Only constructor — takes a service that is never in the provider.</summary>
            /// <param name="service">The unregistered dependency.</param>
            public UnbuildableModule(NeverRegisteredService service)
            {
                if (service == null) throw new ArgumentNullException(nameof(service));
            }

            /// <summary>Trivial command; never reachable in these tests.</summary>
            /// <param name="ctx">Dispatch context.</param>
            [Command("unbuildable.ping", Description = "Ping.")]
            public void Ping(ICommandContext ctx) { }
        }

        /// <summary>Service provider that resolves nothing — the shape of a host without DAP.</summary>
        private sealed class EmptyServices : IServiceProvider
        {
            public object? GetService(Type serviceType) => null;
        }

        [Test]
        public void AssemblyScan_SkipsUnactivatableModule_AndStillRegistersTheRest()
        {
            ReflectionDiscoverer discoverer = new ReflectionDiscoverer();

            List<ModuleEntry> found = discoverer.DiscoverFromAssembly(
                typeof(DiscoveryToleranceTests).Assembly, new EmptyServices(), skipNames: null);

            bool sawBuildable = false;
            bool sawUnbuildable = false;
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i].Name == "buildable") sawBuildable = true;
                if (found[i].Name == "unbuildable") sawUnbuildable = true;
            }

            Assert.That(sawBuildable, Is.True,
                "A module with an unresolvable dependency must not stop the rest of the assembly registering.");
            Assert.That(sawUnbuildable, Is.False, "The unactivatable module must not be registered.");
        }

        /// <summary>The skip must be visible, not silent — a host can print why a command group is missing.</summary>
        [Test]
        public void AssemblyScan_RecordsWhyTheModuleWasSkipped()
        {
            ReflectionDiscoverer discoverer = new ReflectionDiscoverer();
            discoverer.DiscoverFromAssembly(
                typeof(DiscoveryToleranceTests).Assembly, new EmptyServices(), skipNames: null);

            bool recorded = false;
            IReadOnlyList<ReflectionDiscoverer.SkippedModule> skipped = discoverer.SkippedModules;
            for (int i = 0; i < skipped.Count; i++)
            {
                if (skipped[i].ModuleType == typeof(UnbuildableModule))
                {
                    recorded = true;
                    Assert.That(skipped[i].Reason, Does.Contain("could be fully resolved"),
                        "The recorded reason must say why activation failed.");
                }
            }

            Assert.That(recorded, Is.True, "A skipped module must be recorded so the omission is not silent.");
        }

        /// <summary>Explicit registration keeps the strict contract — a direct build still throws.</summary>
        [Test]
        public void DirectBuildModule_StillThrows_ForUnresolvableDependency()
        {
            ReflectionDiscoverer discoverer = new ReflectionDiscoverer();

            Assert.Throws<InvalidOperationException>(
                () => discoverer.BuildModule(typeof(UnbuildableModule), instance: null, services: new EmptyServices()),
                "Tolerance is for bulk scanning only; asking for one module by name must still fail loudly.");
        }
    }
}
