//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Registry;
using NUnit.Framework;

namespace RetroCore.Commands.Tests
{
    /// <summary>
    /// Verifies the chip / CPU / family gating route — capability tokens
    /// (<c>chip:NAME</c>, <c>cpu:NAME</c>,
    /// <c>family:NAME</c>) published by the Cli host bootstrap into
    /// <see cref="ICommandContext.State"/>. Modules declare gates with
    /// <c>RequireCapabilities = new[] { "chip:ISoundChip" }</c> and the
    /// registry's existing capability-token evaluator handles the rest.
    /// </summary>
    /// <remarks>
    /// The bootstrap (see <c>RetroCore.Hosting.Machines.Bootstrap.CapabilityTokens</c>)
    /// publishes the token set on every <c>session.OnAttached</c> /
    /// <c>OnDetached</c>; these tests simulate that by mutating
    /// <see cref="ICommandContext.State"/> directly + firing
    /// <c>HostChanged</c> via <c>TestContext.SetHost</c>.
    /// </remarks>
    [TestFixture]
    public sealed class AttachmentGateTests
    {
        // ─── chip-interface capability ──────────────────────────────────

        [CommandModule(Name = "sound", RequireCapabilities = new[] { "chip:ISoundChip" })]
        private sealed class SoundModule
        {
            [Command("sound.list", Description = "List")]
            public void List() { }
        }

        [Test]
        public void chip_interface_capability_activates_module()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new SoundModule());

            TestContext ctx = new TestContext(host: new object());
            ctx.State["chip:ISoundChip"] = true;
            reg.BindContext(ctx);

            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(1));
        }

        [Test]
        public void chip_interface_capability_inactive_without_token()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new SoundModule());

            TestContext ctx = new TestContext(host: new object());
            reg.BindContext(ctx);

            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(0));
        }

        // ─── chip-type capability ───────────────────────────────────────

        [CommandModule(Name = "sid", RequireCapabilities = new[] { "chip:Sid" })]
        private sealed class SidModule
        {
            [Command("sid.cw", Description = "")]
            public void Cw() { }
        }

        [Test]
        public void chip_type_capability_activates_for_exact_match()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new SidModule());

            TestContext ctx = new TestContext(host: new object());
            ctx.State["chip:Sid"] = true;
            reg.BindContext(ctx);

            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(1));
        }

        [Test]
        public void chip_type_capability_inactive_for_different_chip()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new SidModule());

            TestContext ctx = new TestContext(host: new object());
            ctx.State["chip:Pokey"] = true;   // present, but not what the module wants
            reg.BindContext(ctx);

            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(0));
        }

        // ─── cpu capability ─────────────────────────────────────────────

        [CommandModule(Name = "68k", RequireCapabilities = new[] { "cpu:CpuMC68K" })]
        private sealed class Mc68kModule
        {
            [Command("68k.sr", Description = "")]
            public void Sr() { }
        }

        [Test]
        public void cpu_capability_activates_module()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new Mc68kModule());

            TestContext ctx = new TestContext(host: new object());
            ctx.State["cpu:CpuMC68K"] = true;
            reg.BindContext(ctx);

            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(1));
        }

        // ─── family capability ──────────────────────────────────────────

        [CommandModule(Name = "sun", RequireCapabilities = new[] { "family:Sun" })]
        private sealed class SunModule
        {
            [Command("sun.idprom", Description = "")]
            public void IdProm() { }
        }

        [Test]
        public void family_capability_activates_module()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new SunModule());

            TestContext ctx = new TestContext(host: new object());
            ctx.State["family:Sun"] = true;
            reg.BindContext(ctx);

            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(1));
        }

        // ─── multiple capabilities require ALL ──────────────────────────

        [CommandModule(Name = "macsid", RequireCapabilities = new[] { "family:Mac", "chip:Sid" })]
        private sealed class MultiGateModule
        {
            [Command("macsid.both", Description = "")]
            public void Both() { }
        }

        [Test]
        public void all_capabilities_must_be_present()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new MultiGateModule());

            TestContext ctx = new TestContext(host: new object());
            ctx.State["family:Mac"] = true;
            reg.BindContext(ctx);
            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(0), "only one of two tokens present — should be inactive");

            ctx.State["chip:Sid"] = true;
            ctx.SetHost(new object());   // fire HostChanged so registry re-evaluates
            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(1), "both tokens present — should activate");
        }

        // ─── attach / detach refresh ────────────────────────────────────

        [Test]
        public void host_changed_refreshes_capability_activation()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new SoundModule());

            TestContext ctx = new TestContext(host: null);
            reg.BindContext(ctx);
            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(0));

            // Simulate attach: token appears, HostChanged fires.
            ctx.State["chip:ISoundChip"] = true;
            ctx.SetHost(new object());
            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(1));

            // Simulate detach: token disappears, HostChanged fires.
            ctx.State.Remove("chip:ISoundChip");
            ctx.SetHost(null);
            Assert.That(reg.GetActiveCommands(), Has.Count.EqualTo(0));
        }
    }
}
