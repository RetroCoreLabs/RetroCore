//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Tests
{
    internal sealed class TestContext : ICommandContext
    {
        private object? _host;

        public TestContext(object? host = null, ICommandOutputSink? output = null, IServiceProvider? services = null)
        {
            _host = host;
            Output = output ?? new NullSink();
            State = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            Services = services ?? new NullServiceProvider();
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
            object? previous = _host;
            _host = host;
            HostChanged?.Invoke(null, this);
            _ = previous;  // reserved for future tests
        }

        private sealed class NullSink : ICommandOutputSink
        {
            public List<string> Lines { get; } = new List<string>();
            public void WriteText(string text) => Lines.Add(text);
            public void WriteLine(string line) => Lines.Add(line);
            public void WriteError(string message) => Lines.Add("ERROR: " + message);
            public void WriteTable(ITableModel table) => Lines.Add("[table:" + table.Columns.Count + "x" + table.RowCount + "]");
            public void WriteTree(ITreeModel tree) => Lines.Add("[tree]");
            public void WriteProgress(IProgressModel progress) => Lines.Add("[progress:" + progress.Title + "]");
        }

        private sealed class NullServiceProvider : IServiceProvider
        {
            public object? GetService(Type serviceType) => null;
        }
    }
}
