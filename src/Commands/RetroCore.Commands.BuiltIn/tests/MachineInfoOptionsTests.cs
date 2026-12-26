//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The settings table machine.info prints: one row per setting, the model's own declaration
    /// winning over its base class's, the same list the machine's Configure window shows.
    /// </summary>
    /// <remarks>
    /// Found 2026-11-09: the PC/AT 486 CS4031 board declares the mouse setting again (its
    /// default is COM1, every other PC/AT's is none), and machine.info printed both rows, with
    /// two different defaults, because it read the attributes on its own instead of through
    /// <see cref="MachineOptionParser.GetOptionAttributes"/>.
    /// </remarks>
    [TestFixture]
    public sealed class MachineInfoOptionsTests
    {
        [Test]
        public void ASettingTheModelDeclaresAgain_IsListedOnce_WithTheModelsDefault()
        {
            CommandRegistry registry = new CommandRegistry();
            FakeCatalogue cat = new FakeCatalogue();
            registry.AddModule(new MachineCommandModule(new FakeSession(), cat));
            CommandDispatcher d = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            cat.Add(new MachineCatalogueEntry
            {
                Id = "model",
                DisplayName = "model",
                MachineTypeFullName = typeof(Model).FullName!,
                FilesPresent = true,
            });

            ICommandResult r = d.InvokeText("machine.info model", ctx);

            Assert.That(r.Success, Is.True);
            ITableModel? options = null;
            for (int i = 0; i < ctx.Sink.Tables.Count; i++)
            {
                if (ctx.Sink.Tables[i].Columns.Count > 0 && ctx.Sink.Tables[i].Columns[0] == "Name")
                {
                    options = ctx.Sink.Tables[i];
                }
            }
            Assert.That(options, Is.Not.Null, "a settings table");
            int mouseRows = 0;
            string mouseDefault = string.Empty;
            for (int row = 0; row < options!.RowCount; row++)
            {
                if (options.Cell(row, 0) == "mouse")
                {
                    mouseRows++;
                    mouseDefault = options.Cell(row, 1);
                }
            }
            Assert.That(mouseRows, Is.EqualTo(1), "one row for the mouse setting");
            Assert.That(mouseDefault, Is.EqualTo("com1"), "the model's own default");
        }

        [Test]
        public void TheHint_ShowsTheDashedForm_TheMachinesRead()
        {
            CommandRegistry registry = new CommandRegistry();
            FakeCatalogue cat = new FakeCatalogue();
            registry.AddModule(new MachineCommandModule(new FakeSession(), cat));
            CommandDispatcher d = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            cat.Add(new MachineCatalogueEntry
            {
                Id = "model",
                DisplayName = "model",
                MachineTypeFullName = typeof(Model).FullName!,
                FilesPresent = true,
            });

            d.InvokeText("machine.info model", ctx);

            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("--args \"--name=value --name=value\""));
        }

        [MachineOption(Name = "mouse", Default = "none", Values = "none|com1")]
        [MachineOption(Name = "ram", Default = "16", Values = "8|16")]
        public class BaseModel
        {
        }

        [MachineOption(Name = "mouse", Default = "com1", Values = "none|com1")]
        public sealed class Model : BaseModel
        {
        }
    }
}
