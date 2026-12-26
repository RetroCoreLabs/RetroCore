//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests;

[TestFixture]
public sealed class TypeConversionIntegrationTests
{
    [Test]
    public void Enum_Argument_By_Name_Case_Insensitive()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.log warn");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastLevel, Is.EqualTo(LogLevel.Warn));

        r = h.Dispatch("demo.log DEBUG");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastLevel, Is.EqualTo(LogLevel.Debug));
    }

    [Test]
    public void Enum_Argument_Invalid_Value_Returns_BadInvocation()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.log notreally");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.BadInvocation));
        Assert.That(r.ErrorMessage, Does.Contain("LogLevel").Or.Contain("notreally"));
    }

    [Test]
    public void FileInfo_Argument_Binds_Path_Through_Pipeline()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.fileinfo /tmp/somewhere.txt");
        Assert.That(r.Success, Is.True);
        Assert.That(r.ReturnValue, Is.Not.Null);
        string returned = (string)r.ReturnValue!;
        Assert.That(returned, Does.EndWith("somewhere.txt"));
    }

    [Test]
    public void DirectoryInfo_Argument_Binds_Path_Through_Pipeline()
    {
        var h = new IntegrationHarness();
        string tmp = System.IO.Path.GetTempPath().TrimEnd('/', '\\');
        ICommandResult r = h.Dispatch("demo.dirinfo \"" + tmp + "\"");
        Assert.That(r.Success, Is.True);
        string returned = (string)r.ReturnValue!;
        Assert.That(returned, Does.StartWith(tmp[..1]));    // drive letter or leading slash
    }

    [Test]
    public void Octal_Literal_With_0o_Prefix_Parses()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.add 0o17 1");
        Assert.That(r.Success, Is.True);
        Assert.That(r.ReturnValue, Is.EqualTo(16));   // 017 = 15
    }

    [Test]
    public void Dollar_Prefix_Hex_Literal_Parses()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.add $10 $10");
        Assert.That(r.Success, Is.True);
        Assert.That(r.ReturnValue, Is.EqualTo(32));   // 0x10 + 0x10 = 32
    }

    [Test]
    public void Negative_Integer_Literal_Parses()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.add -5 3");
        Assert.That(r.Success, Is.True);
        Assert.That(r.ReturnValue, Is.EqualTo(-2));
    }

    [Test]
    public void Invalid_Integer_Returns_BadInvocation_With_Specific_Error()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.add notanumber 5");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.BadInvocation));
        Assert.That(r.ErrorMessage, Does.Contain("a"));
    }

    [Test]
    public void Escaped_Quote_Preserved_In_Bound_Argument()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("echo \"she said \\\"hi\\\"\"");
        Assert.That(r.Success, Is.True);
        Assert.That(h.Sink.Lines, Does.Contain("she said \"hi\""));
    }
}
