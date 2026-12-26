//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Tests.Samples
{
    [CommandModule(Name = "core", Description = "Test core module")]
    internal sealed class CoreTestModule
    {
        public string? LastCalled;
        public int LastInt;
        public string? LastString;
        public bool LastFlag;

        [Command("echo", Description = "Echo a message")]
        public void Echo(
            [Arg(Name = "message", Description = "Message to echo")] string message,
            ICommandContext ctx)
        {
            LastCalled = "echo";
            LastString = message;
            ctx.Output.WriteLine(message);
        }

        [Command("add", Description = "Add two integers")]
        public int Add(
            [Arg(Name = "a")] int a,
            [Arg(Name = "b")] int b)
        {
            LastCalled = "add";
            LastInt = a + b;
            return a + b;
        }

        [Command("disk.mount", Description = "Mount a disk image")]
        public void Mount(
            [Arg(Name = "controller")] string controller,
            [Arg(Name = "device")] int device,
            [Opt(Name = "readonly", Description = "Mount read-only")] bool readOnly)
        {
            LastCalled = "disk.mount";
            LastString = controller + ":" + device.ToString();
            LastFlag = readOnly;
        }

        // A command and a longer command that starts with its name plus a word that could
        // also be its argument, as console.mux and console.mux.3270 are.
        [Command("port.mux", Description = "Open a port")]
        public void PortMux([Arg(Name = "port")] string port)
        {
            LastCalled = "port.mux";
            LastString = port;
        }

        [Command("port.mux.3270", Description = "3270 setting")]
        public void PortMux3270([Arg(Name = "value", Required = false)] string? value = null)
        {
            LastCalled = "port.mux.3270";
            LastString = value;
        }

        // A command whose last argument takes the rest of the line, as machine.import does.
        [Command("say", Description = "Say the rest of the line")]
        public void Say(
            [Arg(Name = "text", Description = "The rest of the line", Rest = true)] string text)
        {
            LastCalled = "say";
            LastString = text;
        }

        [Command("throws", Description = "Always throws")]
        public void Throws()
        {
            LastCalled = "throws";
            throw new System.InvalidOperationException("boom");
        }
    }

    internal interface IRd500Host { }

    internal sealed class Nd500Host : IRd500Host { }

    [CommandModule(Name = "nd500",
                   Description = "ND500 commands",
                   RequireContextType = typeof(IRd500Host))]
    internal sealed class Nd500TestModule
    {
        public bool DomLoadCalled;

        [Command("domload", Description = "Load a domain file")]
        public void DomLoad([Arg(Name = "file")] string file)
        {
            DomLoadCalled = true;
            _ = file;
        }
    }

    /// <summary>Dependency resolved via service injection.</summary>
    internal sealed class InjectedDependency
    {
        public int Value { get; init; }
    }

    /// <summary>Module with no parameterless constructor — resolved through IServiceProvider.</summary>
    [CommandModule(Name = "injected", Description = "Constructor-injection test module")]
    internal sealed class InjectedTestModule
    {
        private readonly InjectedDependency _dep;

        public InjectedTestModule(InjectedDependency dep)
        {
            _dep = dep;
        }

        public int DependencyValue => _dep.Value;

        [Command("report", Description = "Report injected value")]
        public int Report() => _dep.Value;
    }

    /// <summary>Minimal service provider used by the constructor-injection test.</summary>
    internal sealed class MiniServiceProvider : System.IServiceProvider
    {
        private readonly System.Collections.Generic.Dictionary<System.Type, object> _registry
            = new System.Collections.Generic.Dictionary<System.Type, object>();

        public void Add<T>(T instance) where T : class
        {
            _registry[typeof(T)] = instance;
        }

        public object? GetService(System.Type serviceType)
        {
            return _registry.TryGetValue(serviceType, out object? v) ? v : null;
        }
    }
}
