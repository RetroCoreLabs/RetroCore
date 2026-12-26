# Connect Claude Code to the RetroCore MCP server — step by step

This is the exact, copy-paste procedure. Do the steps in order. Every command
says **which directory to run it in**. Windows / PowerShell.

Why a bridge is involved: the RetroCore server listens on a raw **TCP** port
(46000). Claude Code cannot talk to a raw TCP port — it only spawns local
`stdio` programs. So Claude Code spawns a tiny bridge program
(`mcp-stdio-bridge.py`) that forwards its stdin/stdout to the TCP port. Both
sides speak the same newline-JSON-RPC, so the bridge just copies bytes.

```
Claude Code  <--stdio-->  mcp-stdio-bridge.py  <--TCP 46000-->  retrocore-cli (the emulator)
```

**The bridge answers the MCP handshake AND tool listing itself, so Claude Code
connects and lists tools instantly — even with no emulator running.** It does
*not* open the TCP socket to the emulator until the first real `tools/call`.
This means:

- **Startup is immediate and offline.** `initialize` and `tools/list` are
  answered locally, so you never wait on the emulator (no "Restarting MCP server
  process…" hang), you can launch Claude Code *before* the emulator, and `/mcp`
  shows the tools even while the emulator is down.
- **Lazy, delayed connection.** Merely having Claude Code open — or listing
  tools — does not touch the emulator's port; the socket is opened on the first
  `tools/call`.
- **Auto-reconnect on next use.** Stop/restart the emulator (or `mcp.stop` /
  `mcp.start`) freely — the next call reconnects automatically (capped backoff,
  TCP keepalive for abrupt death). No `/mcp` reconnect needed.
- **Live tool refresh.** On each connect the bridge re-reads the tool list from
  the running host and sends a `tools/list_changed` notification **only if it
  actually changed**, so a host that exposes a different tool set is picked up
  automatically. The local list is a seed for the offline case.

The C# server is stateless per request line, so a reconnected socket resumes
without re-initialising.

> **MCP tools vs CLI commands.** The MCP *tools* (`cli_run`, `cli_commands`,
> `cli_output`, `cpu_trace_*`) are few and mostly fixed — refreshed on connect as
> above. The CLI *commands* `cli_run` can invoke (`machine.*`, `cpu.*`, `trace.*`,
> `host.*`, machine-specific) change per machine/config and are discovered at
> runtime with `cli_commands` (`details=true` for parameters). The MCP never
> needs to pre-know them.

---

## Prerequisites (one-time)

- **Python 3** on PATH. Check:
  ```pwsh
  python --version
  ```
  If that prints a version, you're good.
- **Claude Code** on PATH. Check:
  ```pwsh
  claude --version
  ```

---

## Step 1 — Start the emulator with the MCP server ON (run in: retrocore-cli project dir)

Leave this window **open** for the whole session. The emulator is the thing
that actually serves MCP; if it isn't running, Claude Code has nothing to talk to.
`dotnet run` builds first, so there is no separate build step.

```pwsh
cd E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli
dotnet run -c Release -- --mcp
```

> The `--` is required: everything **after** it is passed to the app; everything
> before it is for `dotnet run`. `dotnet run -c Release --mcp` (no `--`) makes
> `dotnet` try to parse `--mcp` itself and fail.

A graphics window opens. Press **F12** to see the CLI overlay. In the
scrollback you must see:

```
MCP listening on localhost:46000  (tools: cli_run / cli_commands / cli_output + cpu_trace_*).
```

If you don't see it, type `mcp.status` at the `cli>` prompt. If it says
stopped, type `mcp.start`. Confirm it reports `running on localhost:46000`.

> Do the next steps in a **second** terminal. You may restart this emulator
> window later without touching Claude Code — the bridge reconnects on its own.

---

## Step 2 — Register the bridge with Claude Code (run in: repo root)

Open a **new** PowerShell window. The directory you run this in decides where
the config is written — running it in the repo root writes
`E:\Dev\Repos\Ronny\RetroCore\.mcp.json`, which is the canonical location.

```pwsh
cd E:\Dev\Repos\Ronny\RetroCore
claude mcp add --transport stdio --scope project retrocore -- python E:\Dev\Repos\Ronny\RetroCore\src\Commands\RetroCore.Commands.Mcp\tools\mcp-stdio-bridge.py 127.0.0.1 46000
```

Expected output:

```
Added stdio MCP server retrocore with command: python E:\Dev\Repos\Ronny\RetroCore\src\Commands\RetroCore.Commands.Mcp\tools\mcp-stdio-bridge.py 127.0.0.1 46000 to project config
File modified: E:\Dev\Repos\Ronny\RetroCore\.mcp.json
```

> ⚠️ **Check the "File modified" path.** It must be the directory you intend to
> launch Claude Code from. If it says `C:\Users\ronny\.mcp.json`, you ran this
> from your home folder — that's fine **only if** you also start Claude Code
> from `C:\Users\ronny`. To move it to the repo: `claude mcp remove retrocore`,
> then `cd` to the repo root and re-run the command above.

You only do Step 2 **once**. It is not needed again unless you change the port
or remove the server.

### Scope: where the registration is stored

`--scope` decides where the `retrocore` entry is written and which projects see
it. Pick one:

| `--scope` | Stored in | Visible from | Use when |
|-----------|-----------|--------------|----------|
| `local` (default) | per-user, per-project state | only you, only the current project | quick personal try-out |
| `project` | `<cwd>\.mcp.json` (e.g. `E:\Dev\Repos\Ronny\RetroCore\.mcp.json`) | anyone who checks out the repo, **only when Claude Code is launched from that dir** | sharing the setup with the repo |
| `user` | your user config (`~/.claude.json`) | **every project you open, any directory** | you just want it always available — **global** |

**Global (recommended for solo use):** register at user scope and you can launch
`claude` from anywhere — no need to be in the repo root.

```pwsh
claude mcp add --transport stdio --scope user retrocore -- python E:\Dev\Repos\Ronny\RetroCore\src\Commands\RetroCore.Commands.Mcp\tools\mcp-stdio-bridge.py 127.0.0.1 46000
```

> The absolute path to the bridge is the same in every scope, so it resolves no
> matter where Claude Code is launched.

> ⚠️ **Don't double-register.** If you already added it at `project` scope and
> now want `user`, remove the project copy first so `/mcp` doesn't list two
> `retrocore` entries: `claude mcp remove --scope project retrocore` (or delete
> the `retrocore` block from the repo's `.mcp.json`), then add it at `user` scope.

Verify the scope took effect: `claude mcp list` (should show `retrocore`) and
`claude mcp get retrocore` (shows the resolved command + scope).

### Removing the server (per scope)

`claude mcp remove` deletes the entry from a **specific** scope — pass the same
`--scope` you registered with. If you don't pass `--scope`, Claude Code removes
the first match it finds (local → project → user), which may not be the copy you
meant, so be explicit.

```pwsh
# Remove the project-scoped copy (deletes the retrocore block from .mcp.json)
cd E:\Dev\Repos\Ronny\RetroCore
claude mcp remove --scope project retrocore

# Remove the global / user-scoped copy
claude mcp remove --scope user retrocore

# Remove the local (default) copy
claude mcp remove --scope local retrocore
```

> Run the `--scope project` removal **from the repo root** — it edits the
> `.mcp.json` in the current directory. `--scope user` and `--scope local` work
> from any directory.

If `/mcp` still lists `retrocore` after a remove, you have a copy in another
scope. List all registrations with `claude mcp list`, then remove each scope that
still has it. As a last resort, delete the `retrocore` block by hand:
`E:\Dev\Repos\Ronny\RetroCore\.mcp.json` (project) or `~/.claude.json` (user).

---

## Step 3 — Launch Claude Code from the SAME directory (run in: repo root)

Claude Code reads `.mcp.json` from the directory you launch it in. It must match
the "File modified" path from Step 2.

```pwsh
cd E:\Dev\Repos\Ronny\RetroCore
claude
```

(First time, Claude Code may ask you to approve the project-scoped MCP server —
approve it.)

---

## Step 4 — Verify (inside Claude Code)

Type:

```
/mcp
```

A healthy `retrocore` entry shows **connected** with the `cli_*` tools
(`cli_run`, `cli_commands`, `cli_output`) plus the `cpu_trace_*` tools. Done —
ask the model to run `cli_commands` and it will discover the whole emulator
command surface.

---

## What the LLM can do once connected

`cli_run` reaches *every* CLI command, so the model can do anything you can type
at `cli>`. The model **discovers** the surface with `cli_commands` first.

| Via | Example | Effect |
|-----|---------|--------|
| `cli_commands` | `{}` | List every command as a usage signature (`path <arg> [--opt=VALUE] — desc`). |
| `cli_commands` | `{"filter":"trace","details":true}` | Full per-parameter/option help for matching commands — how to call them. |
| `cli_run` | `machine.list` / `machine.start dragon32` | Pick and boot a machine. |
| `cli_run` | `cpu.pc` | Read CPU state, registers, etc. |
| `cli_output` | — | Read recent CLI scrollback / machine text output. |
| `cpu_trace_on` | `{"ring":256,"pc":4096}` | Enable tracing, size the ring, set a PC filter (first-class tool). |
| `cpu_trace_off` / `cpu_trace_filter` / `cpu_trace_dump` | — | Disable, adjust the filter, or dump the last N instructions. |

> **Discovery first.** The single most useful call for an LLM is
> `cli_commands` with `details=true` — it returns each command's required and
> optional parameters, options (with aliases), and detailed help, so the model
> knows exactly what to pass to `cli_run` without guessing.

It can also **drive the host like a human** through the `host.*` commands (run
them via `cli_run`), which is how the LLM "sees" and "types into" the emulator:

| Command (run via `cli_run`) | Effect |
|------------------------------|--------|
| `host.overlay.hide` | Close the CLI overlay so keystrokes reach the machine (precondition for typing to the guest). |
| `host.overlay.show` / `host.overlay.toggle` / `host.overlay.status` | Open / toggle / query the overlay. |
| `host.key Return` / `host.key F12` | Inject one key press through the real SDL event pump. |
| `host.keydown "Left Shift"` / `host.keyup "Left Shift"` | Hold / release a key (bracket modifiers). |
| `host.type "LOAD\r"` | Type a string (supports `\r` `\n` `\t`; brackets uppercase with Shift). |
| `host.screenshot C:\temp\shot.png` | Capture the rendered window to a PNG (written on the next frame). |
| `host.screenshot.status` | Report the outcome of the last screenshot. |

Typical loop for the model: `host.overlay.hide` → `host.type "..."` →
`host.screenshot C:\temp\shot.png` → read the PNG to see the result.

---

## Daily use (after the one-time Step 2)

1. **`E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli`:** `dotnet run -c Release -- --mcp`  (leave open)
2. **`E:\Dev\Repos\Ronny\RetroCore`, second terminal:** `claude`
3. **in Claude Code:** `/mcp` to confirm the `cli_*` + `cpu_trace_*` tools.

---

## Troubleshooting

| Symptom | Cause / fix |
|---------|-------------|
| `/mcp` shows `retrocore` failed / disconnected | The bridge answers the handshake locally, so this should be rare. If a tool *call* fails, the emulator isn't reachable: make sure Step 1 is running and `mcp.status` says `running on localhost:46000`. The bridge reconnects on the next request automatically — no `/mcp` reconnect needed. |
| `/mcp` connects instantly but tools are empty / a call errors | Expected if the emulator isn't up yet — the connection is lazy. Start the emulator (Step 1); the next call reconnects and the bridge emits `tools/list_changed` so the tool list repopulates. |
| `/mcp` doesn't list `retrocore` at all | You launched Claude Code from a different directory than the `.mcp.json`. Launch it from the "File modified" path of Step 2, or re-register from the right directory. |
| Bridge error `cannot connect to 127.0.0.1:46000` | Emulator not running yet, or it bound a different port. Start the emulator first; if you used `--mcp=PORT` or `mcp.start PORT`, re-register the bridge with that same port. |
| `python` not found | Install Python 3 / put it on PATH, or use a different bridge: `socat - TCP:127.0.0.1:46000` or `ncat 127.0.0.1 46000` in place of `python E:\Dev\Repos\Ronny\RetroCore\src\Commands\RetroCore.Commands.Mcp\tools\mcp-stdio-bridge.py`. |
| Changed the port | Stop the emulator's server / restart it on the new port, then `claude mcp remove retrocore` and re-run Step 2 with the new port. |

## Useful commands reference

At the emulator `cli>` prompt:

| Command | Effect |
|---------|--------|
| `mcp.status` | Is the server running, and on what port? |
| `mcp.start [port]` | Start the listener (default 46000). |
| `mcp.stop` | Stop it and disconnect clients. |

In a terminal:

| Command | Effect |
|---------|--------|
| `claude mcp list` | List configured MCP servers (all scopes). |
| `claude mcp get retrocore` | Show this server's config + scope. |
| `claude mcp remove --scope project retrocore` | Remove the project copy (from repo root). |
| `claude mcp remove --scope user retrocore` | Remove the global / user copy. |
| `claude mcp remove --scope local retrocore` | Remove the local (default) copy. |
