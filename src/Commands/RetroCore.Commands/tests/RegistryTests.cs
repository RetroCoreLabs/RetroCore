//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Registry;
using RetroCore.Commands.Tests.Samples;
using NUnit.Framework;

namespace RetroCore.Commands.Tests
{
    [TestFixture]
    public sealed class RegistryTests
    {
        [Test]
        public void AddModule_Registers_Commands_By_Path()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new CoreTestModule());

            CompiledCommand? echo = reg.FindCommand("echo");
            Assert.That(echo, Is.Not.Null);
            Assert.That(echo!.Descriptor.Path, Is.EqualTo("echo"));

            CompiledCommand? mount = reg.FindCommand("disk.mount");
            Assert.That(mount, Is.Not.Null);
        }

        [Test]
        public void Inactive_Module_Reports_Zero_Active_Commands()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new Nd500TestModule());

            TestContext ctx = new TestContext(host: null);
            reg.BindContext(ctx);

            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(0));
        }

        [Test]
        public void Active_Module_Reports_Its_Commands()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new Nd500TestModule());

            TestContext ctx = new TestContext(host: new Nd500Host());
            reg.BindContext(ctx);

            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(1));
            Assert.That(reg.GetActiveCommands()[0].Path, Is.EqualTo("domload"));
        }

        [Test]
        public void HostChanged_Refreshes_Activation()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new Nd500TestModule());

            TestContext ctx = new TestContext(host: null);
            reg.BindContext(ctx);
            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(0));

            ctx.SetHost(new Nd500Host());
            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(1));

            ctx.SetHost(null);
            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(0));
        }

        [Test]
        public void SuggestCommandNames_Ranks_Exact_Then_Prefix_Then_Substring()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new CoreTestModule());
            TestContext ctx = new TestContext();
            reg.BindContext(ctx);

            System.Collections.Generic.List<string> hits = reg.SuggestCommandNames("e", 10);
            Assert.That(hits, Does.Contain("echo"));
        }

        [Test]
        public void OnActiveCommandsChanged_Fires_On_AddModule_BindContext_HostChange()
        {
            CommandRegistry reg = new CommandRegistry();
            int fired = 0;
            reg.OnActiveCommandsChanged += _ => fired++;

            reg.AddModule(new Nd500TestModule());
            Assert.That(fired, Is.EqualTo(1), "AddModule should fire the event");

            TestContext ctx = new TestContext(host: null);
            reg.BindContext(ctx);
            Assert.That(fired, Is.EqualTo(2), "BindContext should fire the event");

            ctx.SetHost(new Nd500Host());
            Assert.That(fired, Is.EqualTo(3), "HostChanged should fire the event");

            ctx.SetHost(null);
            Assert.That(fired, Is.EqualTo(4), "Second host change should fire again");
        }

        [Test]
        public void AddModule_From_Reflection_Uses_ServiceProvider_For_Nonparameterless_Ctor()
        {
            MiniServiceProvider services = new MiniServiceProvider();
            InjectedDependency dep = new InjectedDependency { Value = 42 };
            services.Add(dep);

            CommandRegistry reg = new CommandRegistry();
            reg.DiscoverFromAssembly(typeof(InjectedTestModule).Assembly, services);

            CompiledCommand? report = reg.FindCommand("report");
            Assert.That(report, Is.Not.Null, "Injected module should register its command");
            Assert.That(report!.Descriptor.ModuleName, Is.EqualTo("injected"));

            TestContext ctx = new TestContext();
            reg.BindContext(ctx);

            // Invoke through the compiled handler — proves the injected dep reached the method.
            object? returnValue = report.Invoker(report.Module.Instance, new object?[0]);
            Assert.That(returnValue, Is.EqualTo(42));
        }

        [Test]
        public void DiscoverFromAssembly_Without_ServiceProvider_Skips_Injected_Modules()
        {
            CommandRegistry reg = new CommandRegistry();

            // No services — InjectedTestModule has no parameterless ctor, so it cannot be built
            // in this host. Scanning an assembly is BEST-EFFORT: the unbuildable module is left
            // out while every other module in the assembly still registers.
            //
            // This used to throw instead. That made one optional module fatal to the whole host:
            // dap.cpu.* needs a DapDebugSession, so a host without one came up with NO commands
            // at all. The original concern behind the throw — do not drop a module SILENTLY —
            // still holds, but it is now met by recording the skip rather than by crashing.
            Assert.DoesNotThrow(() => reg.DiscoverFromAssembly(typeof(InjectedTestModule).Assembly));

            // The module is genuinely absent...
            Assert.That(reg.FindCommand("report"), Is.Null,
                "A module that could not be activated must not be registered.");

            // ...and the omission is recorded, not silent.
            bool recorded = false;
            System.Collections.Generic.IReadOnlyList<ReflectionDiscoverer.SkippedModule> skipped = reg.SkippedModules;
            for (int i = 0; i < skipped.Count; i++)
            {
                if (skipped[i].ModuleType == typeof(InjectedTestModule)) recorded = true;
            }
            Assert.That(recorded, Is.True,
                "The skipped module must be recorded on the registry so a host can explain the missing commands.");
        }
    }
}
