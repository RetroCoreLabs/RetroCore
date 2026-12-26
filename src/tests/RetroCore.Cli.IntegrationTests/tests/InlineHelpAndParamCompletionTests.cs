//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests;

/// <summary>
/// Covers the two dispatcher features added for the "help + tab completion"
/// work: the inline help sentinel (<c>command ?</c> / <c>--help</c> / <c>-h</c>)
/// and parameter-slot Tab completion (the off-by-one slot fix, enum prefix
/// filtering, and <see cref="ParameterType.File"/> path completion).
/// </summary>
[TestFixture]
public sealed class InlineHelpAndParamCompletionTests
{
    // ── Inline help sentinel ────────────────────────────────────────────────

    [Test]
    public void QuestionMark_After_Command_Renders_Help_And_Does_Not_Execute()
    {
        IntegrationHarness h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.mount ?");

        Assert.That(r.Success, Is.True, "help sentinel should be a successful no-op");
        // The command must NOT have run — its capture fields stay at defaults.
        Assert.That(h.DemoModule.LastController, Is.Null, "'?' must show help, not execute the command");
        // Help text was rendered (WriteText) and names the command.
        Assert.That(h.Sink.Text, Is.Not.Empty);
        Assert.That(string.Join('\n', h.Sink.Text), Does.Contain("demo.mount"));
    }

    [Test]
    public void LongHelpFlag_Renders_Help_And_Does_Not_Execute()
    {
        IntegrationHarness h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.ping --help");

        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(0), "--help must not run the command");
        Assert.That(string.Join('\n', h.Sink.Text), Does.Contain("demo.ping"));
    }

    [Test]
    public void ShortHelpFlag_Renders_Help_And_Does_Not_Execute()
    {
        IntegrationHarness h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.ping -h");

        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(0), "-h must not run the command");
        Assert.That(string.Join('\n', h.Sink.Text), Does.Contain("demo.ping"));
    }

    [Test]
    public void Quoted_QuestionMark_Is_A_Value_Not_Help()
    {
        IntegrationHarness h = new IntegrationHarness();
        // A quoted "?" is a legitimate argument value, so the command runs.
        ICommandResult r = h.Dispatch("demo.mount ctrl 0 \"?\"");

        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastController, Is.EqualTo("ctrl"), "quoted '?' must NOT trigger help");
        Assert.That(h.DemoModule.LastFile, Is.EqualTo("?"));
    }

    // ── Parameter-slot Tab completion ───────────────────────────────────────

    [Test]
    public void Enum_Arg_Completes_By_Prefix_While_Typing()
    {
        IntegrationHarness h = new IntegrationHarness();
        // demo.log takes a LogLevel enum. Typing "demo.log D" (no trailing space)
        // must complete the CURRENT slot filtered to names starting with "D"
        // (Debug), proving both the off-by-one fix and enum prefix filtering.
        string line = "demo.log D";
        IReadOnlyList<CompletionItem> items = h.Dispatcher.GetCompletions(line, line.Length, h.Context);

        List<string> labels = new List<string>();
        for (int i = 0; i < items.Count; i++) labels.Add(items[i].Label);

        Assert.That(labels, Does.Contain("Debug"));
        Assert.That(labels, Does.Not.Contain("Trace"), "candidates must be filtered to the typed prefix");
        Assert.That(labels, Does.Not.Contain("Info"));
    }

    [Test]
    public void Enum_Arg_Lists_All_Values_On_Empty_Slot()
    {
        IntegrationHarness h = new IntegrationHarness();
        // Trailing space → empty partial → the whole enum is offered.
        string line = "demo.log ";
        IReadOnlyList<CompletionItem> items = h.Dispatcher.GetCompletions(line, line.Length, h.Context);

        List<string> labels = new List<string>();
        for (int i = 0; i < items.Count; i++) labels.Add(items[i].Label);

        Assert.That(labels, Does.Contain("Trace"));
        Assert.That(labels, Does.Contain("Error"));
    }

    [Test]
    public void File_Typed_Arg_Completes_Files_In_The_Partial_Directory()
    {
        IntegrationHarness h = new IntegrationHarness();

        // Create a throwaway directory with a known file, then complete a partial
        // path that points into it. demo.readfile's arg is a plain string typed as
        // ParameterType.File, so the dispatcher must offer matching files.
        string dir = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "clicomp_" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "alpha.dat"), "x");

            string partial = System.IO.Path.Combine(dir, "al");
            string line = "demo.readfile " + partial;
            IReadOnlyList<CompletionItem> items = h.Dispatcher.GetCompletions(line, line.Length, h.Context);

            bool found = false;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Label.EndsWith("alpha.dat", System.StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }
            Assert.That(found, Is.True, "a File-typed arg must complete files in the typed directory");
        }
        finally
        {
            System.IO.Directory.Delete(dir, true);
        }
    }

    [Test]
    public void Plain_String_Arg_Offers_No_Completions()
    {
        IntegrationHarness h = new IntegrationHarness();
        // demo.mount's first arg is a plain string (ParameterType.String) with no
        // provider — nothing to offer. Guards against accidental over-completion.
        string line = "demo.mount ";
        IReadOnlyList<CompletionItem> items = h.Dispatcher.GetCompletions(line, line.Length, h.Context);

        Assert.That(items, Is.Empty);
    }

    // ── Runtime-registered (dynamic) providers ──────────────────────────────

    [Test]
    public void Registered_Provider_Supplies_Completions_For_A_String_Arg()
    {
        IntegrationHarness h = new IntegrationHarness();
        // Register a runtime provider for demo.mount's plain-string "controller" arg,
        // proving the RegisterCompletion path (used by the bootstrap for IEC kinds,
        // machine ids, and the help argument).
        h.Dispatcher.RegisterCompletion("demo.mount", "controller", (ctx, partial) =>
        {
            List<string> all = new List<string> { "ctrlA", "ctrlB", "other" };
            List<string> hits = new List<string>();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].StartsWith(partial, System.StringComparison.OrdinalIgnoreCase)) hits.Add(all[i]);
            }
            return hits;
        });

        string line = "demo.mount ctrl";
        IReadOnlyList<CompletionItem> items = h.Dispatcher.GetCompletions(line, line.Length, h.Context);
        List<string> labels = new List<string>();
        for (int i = 0; i < items.Count; i++) labels.Add(items[i].Label);

        Assert.That(labels, Does.Contain("ctrlA"));
        Assert.That(labels, Does.Contain("ctrlB"));
        Assert.That(labels, Does.Not.Contain("other"), "provider must prefix-filter on the partial");
    }

    // ── Markdown reference generator ────────────────────────────────────────

    [Test]
    public void HelpExport_Writes_A_Markdown_Reference_Of_Active_Commands()
    {
        IntegrationHarness h = new IntegrationHarness();
        string file = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "cliref_" + System.Guid.NewGuid().ToString("N") + ".md");
        try
        {
            ICommandResult r = h.Dispatch("help.export \"" + file + "\"");

            Assert.That(r.Success, Is.True);
            Assert.That(System.IO.File.Exists(file), Is.True, "help.export should create the file");
            string md = System.IO.File.ReadAllText(file);
            Assert.That(md, Does.Contain("# CLI Command Reference"));
            Assert.That(md, Does.Contain("## demo"), "commands should be grouped by module");
            Assert.That(md, Does.Contain("`demo.ping`"), "each active command should appear");
        }
        finally
        {
            if (System.IO.File.Exists(file)) System.IO.File.Delete(file);
        }
    }
}
