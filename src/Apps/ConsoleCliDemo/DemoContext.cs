// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen

using RetroCore.Commands.Abstractions;

namespace RetroCore.Tools.ConsoleCliDemo;

internal sealed class DemoContext : ICommandContext
{
    private object? _host;

    public DemoContext(ICommandOutputSink output)
    {
        Output = output;
        State = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        Services = new NullServices();
    }

    public object? Host => _host;
    public ICommandOutputSink Output { get; }
    public IDictionary<string, object?> State { get; }
    public IServiceProvider Services { get; }
    public bool IsOnMachineThread => true;
    public event ContextChanged? HostChanged;
    public void InvokeOnMachineThread(MachineThreadAction action) => action();

    public void SetHost(object? host)
    {
        var prev = _host;
        _host = host;
        HostChanged?.Invoke(null, this);
        _ = prev;
    }

    private sealed class NullServices : IServiceProvider { public object? GetService(Type serviceType) => null; }
}
