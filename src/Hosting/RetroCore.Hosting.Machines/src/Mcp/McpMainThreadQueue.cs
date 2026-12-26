//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;
using RetroCore.Commands.Mcp;

namespace RetroCore.Hosting.Machines.Mcp
{
    /// <summary>
    /// Marshals MCP tool work onto the SDL main-loop thread. MCP requests
    /// arrive on a background socket thread; CLI commands they trigger mutate
    /// machine state, which the per-frame tick in the main loop also touches.
    /// Running both on the same thread removes the race: the socket thread
    /// enqueues an action and blocks until the next frame's <see cref="Drain"/>
    /// runs it.
    /// </summary>
    /// <remarks>
    /// Wire <see cref="Post"/> as the <see cref="McpThreadMarshaller"/> handed
    /// to <see cref="CliMcpBridge"/>, call <see cref="Drain"/> once per frame,
    /// and call <see cref="Shutdown"/> at teardown so any in-flight request is
    /// released instead of blocking forever.
    /// </remarks>
    public sealed class McpMainThreadQueue
    {
        private readonly object _lock = new object();
        private readonly Queue<WorkItem> _queue = new Queue<WorkItem>();
        private volatile bool _shutdown;

        /// <summary>
        /// Enqueue <paramref name="action"/> for the main thread and block until
        /// it has run. Matches the <see cref="McpMarshalledAction"/> shape so it
        /// can be passed straight to <see cref="CliMcpBridge"/> as the
        /// marshaller. After <see cref="Shutdown"/> the action runs inline as a
        /// best-effort fallback rather than blocking on a loop that will never
        /// drain again.
        /// </summary>
        /// <param name="action">The work to run on the main thread.</param>
        public void Post(McpMarshalledAction action)
        {
            if (action == null) return;
            if (_shutdown) { action(); return; }

            WorkItem item = new WorkItem(action);
            lock (_lock)
            {
                if (_shutdown) { action(); return; }
                _queue.Enqueue(item);
            }

            item.Done.Wait();
            // Surface a handler exception on the socket thread so the MCP server
            // can report it as a tool error.
            if (item.Error != null) throw item.Error;
        }

        /// <summary>Run every queued action on the calling (main-loop) thread. Call once per frame.</summary>
        public void Drain()
        {
            while (true)
            {
                WorkItem item;
                lock (_lock)
                {
                    if (_queue.Count == 0) return;
                    item = _queue.Dequeue();
                }
                RunOne(item);
            }
        }

        /// <summary>Drain remaining work and release all waiters; future <see cref="Post"/>s run inline.</summary>
        public void Shutdown()
        {
            _shutdown = true;
            while (true)
            {
                WorkItem item;
                lock (_lock)
                {
                    if (_queue.Count == 0) return;
                    item = _queue.Dequeue();
                }
                RunOne(item);
            }
        }

        private static void RunOne(WorkItem item)
        {
            try { item.Action(); }
            catch (Exception ex) { item.Error = ex; }
            finally { item.Done.Set(); }
        }

        private sealed class WorkItem
        {
            public readonly McpMarshalledAction Action;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
            public Exception? Error;

            public WorkItem(McpMarshalledAction action) { Action = action; }
        }
    }
}
