//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Breakpoints;

namespace RetroCore.Debugger.Dap.Server
{
    // The program's source: break points on a line, the line a stopped program stands on, the
    // list of source files and which lines have code. All of it comes from the symbols of the
    // processor (CpuBase.SymbolProvider), so it works on every machine whose symbols have lines.
    //
    // The client sends its break points in lists: one for the addresses, one for the functions and
    // one for each source file. Each list replaces the earlier list of its own kind only. An address
    // that two lists name keeps its break point until both have let go of it.
    public sealed partial class DapDebugSession
    {
        /// <summary>
        /// How many lines below the asked one a break point may land. A comment or an empty line has
        /// no code, so the next line with code is taken; further away it is another part of the program.
        /// </summary>
        private const int MaxSourceLineDrift = 10;

        // The addresses of the last list of each source file, by the path the client sent.
        private readonly Dictionary<string, HashSet<BreakpointPlace>> _sourceBreakpointAddresses = new Dictionary<string, HashSet<BreakpointPlace>>(StringComparer.Ordinal);

        // The addresses of the last list of instruction break points.
        private readonly HashSet<BreakpointPlace> _instructionBreakpointAddresses = new HashSet<BreakpointPlace>();

        // True when a source file's list names the address. The list of the file "except" does not count.
        private bool IsSourceBreakpoint(BreakpointPlace address, string? except = null)
        {
            Dictionary<string, HashSet<BreakpointPlace>>.Enumerator e = _sourceBreakpointAddresses.GetEnumerator();
            while (e.MoveNext())
            {
                if (except != null && string.Equals(e.Current.Key, except, StringComparison.Ordinal)) continue;
                if (e.Current.Value.Contains(address)) return true;
            }
            return false;
        }

        private void HandleSetBreakpoints(DapRequest req, DapResponse resp)
        {
            SetBreakpointsRequest? args = DeserialiseArgs<SetBreakpointsRequest>(req.Arguments);
            Source source = args?.Source ?? new Source();
            string path = !string.IsNullOrEmpty(source.Path) ? source.Path : source.Name ?? string.Empty;
            ISymbolProvider? symbols = DebugCpu?.SymbolProvider;

            _sourceBreakpointAddresses.TryGetValue(path, out HashSet<BreakpointPlace>? before);
            HashSet<BreakpointPlace> now = new HashSet<BreakpointPlace>();
            List<Protocol.Types.Breakpoint> result = new List<Protocol.Types.Breakpoint>();
            List<Protocol.Types.Breakpoint> added = new List<Protocol.Types.Breakpoint>();
            List<SourceBreakpoint>? wanted = args?.Breakpoints;
            for (int i = 0; wanted != null && i < wanted.Count; i++)
            {
                Protocol.Types.Breakpoint line = PlaceSourceBreakpoint(symbols, source, path, wanted[i], now, out bool isNew);
                result.Add(line);
                if (isNew) added.Add(line);
            }
            _sourceBreakpointAddresses[path] = now;

            List<int> removed = RemoveLinesLetGo(path, before, now);

            resp.Success = true;
            resp.Body = new SetBreakpointsResponseBody { Breakpoints = result };

            for (int i = 0; i < added.Count; i++)
            {
                EmitEvent(new DapEvent
                {
                    Event = DapEventNames.Breakpoint,
                    Body = new BreakpointEventBody { Reason = DapBreakpointEventReason.New, Breakpoint = added[i] },
                });
            }
            TellBreakpointsRemoved(removed);
        }

        // What a file's earlier list had and the new one has not goes, unless another list names the
        // same address. Returns the numbers of the break points that went.
        private List<int> RemoveLinesLetGo(string path, HashSet<BreakpointPlace>? before, HashSet<BreakpointPlace> now)
        {
            List<int> removed = new List<int>();
            if (before == null) return removed;
            HashSet<BreakpointPlace>.Enumerator e = before.GetEnumerator();
            while (e.MoveNext())
            {
                BreakpointPlace address = e.Current;
                if (now.Contains(address) || _breakpoints.GetIdAt(address) == 0) continue;
                if (_functionBreakpointAddresses.Contains(address) || _instructionBreakpointAddresses.Contains(address)
                    || IsSourceBreakpoint(address, path)) continue;
                int id = _breakpoints.GetIdAt(address);
                _breakpoints.Remove(id);
                removed.Add(id);
            }
            return removed;
        }

        // An editor leaves: the break points it set on lines of its source files go with it. It sends
        // them again when it comes back. Without this the machine would stop at them with nobody there.
        private void ForgetSourceBreakpoints()
        {
            string[] paths = new string[_sourceBreakpointAddresses.Count];
            _sourceBreakpointAddresses.Keys.CopyTo(paths, 0);
            HashSet<BreakpointPlace> none = new HashSet<BreakpointPlace>();
            for (int i = 0; i < paths.Length; i++)
            {
                List<int> removed = RemoveLinesLetGo(paths[i], _sourceBreakpointAddresses[paths[i]], none);
                _sourceBreakpointAddresses.Remove(paths[i]);
                TellBreakpointsRemoved(removed);
            }
            // The lines that were for another processor of the machine are with the session behind this one.
            DapDebugSession[] behind = _behind;
            for (int i = 0; i < behind.Length; i++) behind[i].ForgetSourceBreakpoints();
        }

        // The source file whose list names the address, or null.
        private Source? SourceOfBreakpoint(BreakpointPlace address)
        {
            Dictionary<string, HashSet<BreakpointPlace>>.Enumerator e = _sourceBreakpointAddresses.GetEnumerator();
            while (e.MoveNext())
            {
                if (e.Current.Value.Contains(address)) return new Source { Name = System.IO.Path.GetFileName(e.Current.Key), Path = e.Current.Key };
            }
            return null;
        }

        private void TellBreakpointsRemoved(List<int> removed)
        {
            for (int i = 0; i < removed.Count; i++)
            {
                EmitEvent(new DapEvent
                {
                    Event = DapEventNames.Breakpoint,
                    Body = new BreakpointEventBody
                    {
                        Reason = DapBreakpointEventReason.Removed,
                        Breakpoint = new Protocol.Types.Breakpoint { Id = removed[i], Verified = false },
                    },
                });
            }
        }

        // One line of the list: finds its address and sets the break point there. When that cannot
        // be done the answer says why, and the request as a whole still succeeds.
        private Protocol.Types.Breakpoint PlaceSourceBreakpoint(ISymbolProvider? symbols, Source source, string path,
            SourceBreakpoint wanted, HashSet<BreakpointPlace> now, out bool isNew)
        {
            isNew = false;
            if (symbols == null) return Refused(source, wanted.Line, "No symbols are loaded, so no address is known for a source line.");

            AddressLookupResult found = symbols.FindAddress(path, wanted.Line);
            if (found.MatchKind == SymbolMatchKind.None)
                return Refused(source, wanted.Line, "The loaded symbols have no code for this file at or below line " + wanted.Line + ": " + path);
            if (found.LineDiff > MaxSourceLineDrift)
                return Refused(source, wanted.Line, "No code at line " + wanted.Line + "; the next line with code is " + found.ResolvedLine + ".");
            if (!TryReadBreakpointCheck(wanted.Condition, wanted.HitCondition, out DapBreakpointCheck? check, out string checkError, logMessage: wanted.LogMessage))
                return Refused(source, wanted.Line, checkError);

            if (!TryReadPlaceOfCode(found.Address, wanted.Processor, wanted.Program, out BreakpointPlace address, out string placeError))
                return Refused(source, wanted.Line, placeError);
            isNew = !_breakpoints.TryFindSame(address, wanted.Condition, wanted.HitCondition, wanted.LogMessage, out int id);
            if (isNew) id = _breakpoints.AddAt(address, wanted.Condition, wanted.HitCondition, check, wanted.LogMessage);
            now.Add(address);
            Protocol.Types.Breakpoint answer = new Protocol.Types.Breakpoint
            {
                Id = id,
                Verified = true,
                Source = source,
                Line = found.ResolvedLine,
            };
            DescribePlace(answer, in address);
            return answer;
        }

        private static Protocol.Types.Breakpoint Refused(Source source, int line, string why)
        {
            return new Protocol.Types.Breakpoint { Verified = false, Source = source, Line = line, Message = why };
        }

        // Which lines of a file have code, so an editor can show where a break point can go.
        private void HandleBreakpointLocations(DapRequest req, DapResponse resp)
        {
            BreakpointLocationsRequest? args = DeserialiseArgs<BreakpointLocationsRequest>(req.Arguments);
            List<BreakpointLocation> locations = new List<BreakpointLocation>();
            ISymbolProvider? symbols = DebugCpu?.SymbolProvider;
            if (args != null && symbols != null)
            {
                string path = !string.IsNullOrEmpty(args.Source.Path) ? args.Source.Path : args.Source.Name ?? string.Empty;
                IReadOnlyList<SourceLineRef> lines = symbols.GetExecutableLines(path, args.Line, args.EndLine ?? args.Line);
                for (int i = 0; i < lines.Count; i++) locations.Add(new BreakpointLocation { Line = lines[i].Line });
            }
            resp.Success = true;
            resp.Body = new BreakpointLocationsResponseBody { Breakpoints = locations };
        }

        private void HandleLoadedSources(DapResponse resp)
        {
            List<Source> sources = new List<Source>();
            ISymbolProvider? symbols = DebugCpu?.SymbolProvider;
            if (symbols != null)
            {
                IReadOnlyList<SourceFileEntry> files = symbols.EnumerateSourceFiles();
                for (int i = 0; i < files.Count; i++)
                {
                    sources.Add(new Source
                    {
                        Name = files[i].Name,
                        Path = files[i].Path,
                        SourceReference = files[i].SourceReference == 0 ? null : files[i].SourceReference,
                        Origin = files[i].Origin,
                    });
                }
            }
            resp.Success = true;
            resp.Body = new LoadedSourcesResponseBody { Sources = sources };
        }

        // The text of a source file, for a client that cannot open it itself. Only a file the loaded
        // symbols name is read: a client has no business with the other files of this computer.
        private void HandleSource(DapRequest req, DapResponse resp)
        {
            SourceRequest? args = DeserialiseArgs<SourceRequest>(req.Arguments);
            string asked = !string.IsNullOrEmpty(args?.Source?.Path) ? args.Source.Path : args?.Source?.Name ?? string.Empty;
            int reference = args?.Source?.SourceReference ?? args?.SourceReference ?? 0;

            string? path = null;
            bool known = false;
            IReadOnlyList<SourceFileEntry> files = DebugCpu?.SymbolProvider?.EnumerateSourceFiles() ?? Array.Empty<SourceFileEntry>();
            for (int i = 0; i < files.Count && !known; i++)
            {
                known = reference != 0
                    ? files[i].SourceReference == reference
                    : asked.Length > 0 && (string.Equals(files[i].Path, asked, StringComparison.Ordinal) || string.Equals(files[i].Name, asked, StringComparison.Ordinal));
                if (known) path = files[i].Path;
            }

            resp.Success = false;
            if (path == null)
            {
                resp.Message = "The loaded symbols have no source file " + (reference != 0 ? "number " + reference : "'" + asked + "'") + ".";
                return;
            }
            try
            {
                resp.Body = new SourceResponseBody { Content = File.ReadAllText(path) };
                resp.Success = true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                resp.Message = "The source file cannot be read: " + ex.Message;
            }
        }

        // Writes file and line into a stack frame when they are known. A symbol far below the address
        // says nothing about it, and neither does that symbol's line (MaxRenderedSymbolOffset).
        private static void FillFrameSource(Protocol.Types.StackFrame frame, uint pc, ISymbolProvider? symbols)
        {
            if (symbols == null || !symbols.TryGetSourceLocation(pc, out SourceLocation at)) return;
            if (symbols.TryResolveAddress(pc, out SymbolEntry near) && pc - near.Address > MaxRenderedSymbolOffset) return;

            int slash = at.Path.LastIndexOfAny(PathSeparators);
            frame.Source = new Source { Name = at.Path.Substring(slash + 1), Path = at.Path };
            frame.Line = at.Line;
            frame.Column = at.Column > 0 ? at.Column : 1;
        }

        private static readonly char[] PathSeparators = { '/', '\\' };
    }
}
