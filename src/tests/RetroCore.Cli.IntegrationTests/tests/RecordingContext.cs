//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;

namespace RetroCore.Cli.IntegrationTests;

/// <summary>Test context that records every sink call.</summary>
internal sealed class RecordingContext : ICommandContext
{
    private object? _host;

    public RecordingContext()
    {
        Output = Sink;
        State = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        Services = new NullServices();
    }

    public object? Host => _host;
    public RecordingSink Sink { get; } = new RecordingSink();
    public ICommandOutputSink Output { get; }
    public IDictionary<string, object?> State { get; }
    public IServiceProvider Services { get; }
    public bool IsOnMachineThread => true;
    public event ContextChanged? HostChanged;

    public void InvokeOnMachineThread(MachineThreadAction action) => action();

    public void SetHost(object? host)
    {
        _host = host;
        HostChanged?.Invoke(null, this);
    }

    private sealed class NullServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}

internal sealed class RecordingSink : ICommandOutputSink
{
    public readonly List<string> Text = new();
    public readonly List<string> Lines = new();
    public readonly List<string> Errors = new();
    public int TableCount;
    public int TreeCount;
    public int ProgressCount;

    public string AllText => string.Join('\n', Lines);

    public void Clear()
    {
        Text.Clear();
        Lines.Clear();
        Errors.Clear();
        TableCount = 0;
        TreeCount = 0;
        ProgressCount = 0;
    }

    public void WriteText(string text) { if (text != null) Text.Add(text); }
    public void WriteLine(string line) => Lines.Add(line ?? string.Empty);
    public void WriteError(string message) => Errors.Add(message ?? string.Empty);
    public void WriteTable(ITableModel table) => TableCount++;
    public void WriteTree(ITreeModel tree) => TreeCount++;
    public void WriteProgress(IProgressModel progress) => ProgressCount++;
}
