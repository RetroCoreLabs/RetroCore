# RetroCore.Commands.Mcp

Model Context Protocol (MCP) server for the RetroCoreLabs CLI framework —
exposes any `ICommandDispatcher` command surface to an LLM over a synchronous
JSON-RPC 2.0 / newline-delimited TCP transport.

See `src/docs/README.md` for the full description and a
host-wiring quick start, and [`CONNECTING.md`](CONNECTING.md) for how to connect
an LLM client such as Claude Code (including the stdio↔TCP bridge it requires).

## What is MCP here?

[Model Context Protocol](https://modelcontextprotocol.io) is the open standard
LLMs use to call external **tools**. This package runs the **server** side: the
LLM is the client, connects in, and drives the RetroCore CLI through a small set
of tools:

- `cli_run` — run any CLI command line and capture its output.
- `cli_commands` — **discover** every command. Each line is a usage signature
  (`path <required> [optional] [--option=VALUE] [--flag]  —  description`); pass
  `details=true` for each parameter/option's description, which are required,
  aliases, and detailed help. This is how an LLM learns *what to pass to* `cli_run`.
- `cli_output` — read recent CLI scrollback / machine output.
- `cpu_trace_on` / `cpu_trace_off` / `cpu_trace_filter` / `cpu_trace_dump` —
  first-class CPU execution-tracing tools (enable + ring size + PC filter, dump
  the last N retired instructions). Equivalent to the `trace.*` CLI commands but
  directly discoverable as tools.

It is a peer of the DAP debugger, not a replacement.

### Discovering commands and parameters

An LLM should call `cli_commands` first to learn the surface, then `cli_run`:

```
cli_commands {"filter":"trace","details":true}
  -> trace.on [--ring=VALUE] [--pc=VALUE]  —  Enable CPU execution tracing...
       --ring=VALUE  — Ring-buffer capacity to allocate. 0 disables the ring.
       --pc=VALUE    — Trace only the instruction fetched at this PC...
cli_run {"command":"trace.on --ring 256 --pc 0x1000"}
```

The server speaks JSON-RPC 2.0 framed as newline-delimited JSON over a raw TCP
socket (loopback, default port **46000**), synchronously — no async, no deps
beyond `System.Text.Json`. A Cli host enables it with a flag (`--mcp` in
`retrocore-cli`) or at runtime (`mcp.start`).

## Connecting Claude Code

Claude Code has no raw-TCP transport, so a stdio↔TCP bridge
([`tools/mcp-stdio-bridge.py`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Commands/RetroCore.Commands.Mcp/tools/mcp-stdio-bridge.py)) sits between the two.
Both sides speak newline-delimited JSON-RPC, so it forwards `tools/call`
verbatim — but it is **not** a blind pipe: it answers the MCP handshake and tool
listing locally, modelled on libdap's Python MCP server. This makes it stay
"connected" to Claude Code regardless of the emulator's state:

- **Instant + offline** — the bridge answers `initialize` and `tools/list`
  itself, so Claude connects and **lists the tools even when the emulator is not
  running** (no "Restarting MCP server…" hang, and you can launch Claude before
  the host).
- **Lazy connect** — the TCP socket to the host opens only on the first real
  `tools/call`; merely launching Claude, or listing tools, never touches the port.
- **Auto-reconnect** — restart the host (or `mcp.stop`/`mcp.start`) freely; the
  next call reconnects transparently (capped backoff). Calls sent during the gap
  are buffered, in order, and delivered on reconnect.
- **Live tool refresh** — on each connect the bridge re-reads the tool list from
  the running host and emits `notifications/tools/list_changed` **only if it
  changed**, so a host that exposes a different tool set (per config / version)
  is picked up automatically. The local list is just a seed for the offline case.
- **Dead-peer detection** — a clean shutdown (FIN) is seen at once; an abrupt
  kill is detected within a few seconds via TCP keepalive, then reconnected.
- **Configurable port** — host/port resolve `argv > RETROCORE_MCP_PORT env >
  default 46000`, so the same launch line works against any port.

> **Two layers — don't confuse them.** The **MCP tools** (`cli_run`,
> `cli_commands`, `cli_output`, `cpu_trace_*`) are few and mostly fixed; the
> bridge keeps them in sync via the live refresh above. The **CLI commands**
> (`machine.*`, `cpu.*`, `trace.*`, `host.*`, machine-specific ones) are the large
> surface that changes per machine/config/state — they are **not** MCP tools and
> are discovered at runtime through the `cli_commands` tool, which queries the
> live host. So the MCP never needs to know every command in advance; `cli_run`
> reaches whatever the running host currently exposes.

Run the command from this package folder so the relative path resolves:

```pwsh
claude mcp add --transport stdio --scope project retrocore -- python tools/mcp-stdio-bridge.py 127.0.0.1 46000
```

- `--transport stdio` — Claude Code spawns the bridge and talks MCP over its stdin/stdout.
- `--scope project` — writes `.mcp.json` at the repo root (use `local` for just you, `user` for all your projects).
- `retrocore` — the name shown in `/mcp`.
- everything after `--` is the bridge invocation; `127.0.0.1 46000` is the host/port the server is listening on (omit them to use `RETROCORE_MCP_PORT` / the default).

Then start the host with the server running (`retrocore-cli --mcp[=PORT]`, or
`mcp.start [port]` at the `cli>` prompt) and verify in Claude Code with `/mcp` —
a healthy `retrocore` entry shows the `cli_*` and `cpu_trace_*` tools. Full
walkthrough in [`CONNECTING.md`](CONNECTING.md).

Beyond the MCP tools, `cli_run` reaches every CLI command — including the
host's `host.*` controls (in `retrocore-cli`) that let the model drive the
emulator like a human: inject SDL keystrokes (`host.key`, `host.type`), toggle
the overlay (`host.overlay.*`), and capture a window screenshot to PNG
(`host.screenshot`). See [`CONNECTING.md`](CONNECTING.md) for the full list.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Commands.Mcp
```

## Usage

```csharp
using RetroCore.Commands.Mcp;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Commands.Mcp/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Commands.Mcp/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Commands.Mcp/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
