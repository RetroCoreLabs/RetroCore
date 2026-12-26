// RetroCore WASM host — browser-side glue.
//
// The .NET engine is single-threaded in WebAssembly, so the *browser* owns the frame clock: a
// requestAnimationFrame loop calls back into .NET once per frame to advance the emulation, then the
// .NET side hands us the rendered pixels to blit onto the <canvas>.
//
// Two halves:
//   * the RAF loop (start/stop) — drives EmulationEngine.TickFrame() via the .NET object reference;
//   * draw(...) — paints an RGBA frame the .NET host produced (TryRenderFrame) onto the 2D canvas.
//
// Pixel transfer: .NET -> JS byte[] arguments arrive as a Uint8Array (the optimised Blazor path, no
// base64), so per-frame blits stay cheap. The returned ImageData is drawn 1:1 into the canvas backing
// store; CSS scales it up (image-rendering: pixelated) so the emulated screen stays crisp.

window.retrocore = (function () {
    let dotNetRef = null;     // DotNetObjectReference to the page hosting the engine
    let canvas = null;        // the target <canvas> element
    let ctx = null;           // its 2D context
    let running = false;      // RAF loop guard
    let rafHandle = 0;        // pending requestAnimationFrame id
    let imageData = null;     // reused ImageData, re-created only when the resolution changes
    let inFlight = false;     // prevents overlapping .NET Tick calls if a frame runs long
    let keyDownHandler = null;
    let keyUpHandler = null;
    let dragOverHandler = null;
    let dropHandler = null;
    let cliTabHandler = null;
    let cliWin = null;        // pop-out CLI window
    let cliChannel = null;    // BroadcastChannel to the pop-out
    let cliPoll = 0;          // interval id watching for the pop-out closing
    let dbgWin = null;        // pop-out debugger window
    let dbgChannel = null;    // BroadcastChannel to the debugger
    let dbgPoll = 0;          // interval id watching for the debugger window closing
    let gatewayWs = null;     // WebSocket to the RetroCore gateway (terminals + DAP tunnel)
    let serialPort = null;    // Web Serial port (P5), when bridged to a real serial device

    // ── Web Audio (single-thread friendly) ───────────────────────────────────────────────────────────
    // .NET produces interleaved-stereo float samples each animation frame and pushes them here; a
    // ScriptProcessorNode (its onaudioprocess runs on the main thread, which is all WASM has) drains a
    // circular buffer on the audio clock, smoothing out RAF jitter. Underruns play silence; overruns drop.
    let audioCtx = null, scriptNode = null, audioRate = 0;
    let ring = null, ringCap = 0, rIdx = 0, wIdx = 0, ringCount = 0;

    function startAudio(sampleRate) {
        if (audioCtx && audioRate === sampleRate) { audioCtx.resume(); return; }
        stopAudio();
        const Ctor = window.AudioContext || window.webkitAudioContext;
        if (!Ctor) { return; }
        audioCtx = new Ctor({ sampleRate });
        audioRate = sampleRate;
        ringCap = sampleRate * 2 * 2;          // ~2 s of interleaved stereo headroom
        ring = new Float32Array(ringCap);
        rIdx = 0; wIdx = 0; ringCount = 0;
        scriptNode = audioCtx.createScriptProcessor(2048, 0, 2);
        scriptNode.onaudioprocess = function (e) {
            const outL = e.outputBuffer.getChannelData(0);
            const outR = e.outputBuffer.getChannelData(1);
            for (let i = 0; i < outL.length; i++) {
                if (ringCount >= 2) {
                    outL[i] = ring[rIdx];
                    outR[i] = ring[(rIdx + 1) % ringCap];
                    rIdx = (rIdx + 2) % ringCap;
                    ringCount -= 2;
                } else {
                    outL[i] = 0; outR[i] = 0;   // underrun
                }
            }
        };
        scriptNode.connect(audioCtx.destination);
        audioCtx.resume();   // must be inside a user gesture (the machine-boot click)
    }

    function pushAudio(bytes) {
        if (!ring) { return; }
        // Copy to a fresh, 4-byte-aligned buffer so the Float32Array view is always valid.
        const f = new Float32Array(bytes.slice().buffer);
        for (let i = 0; i < f.length; i++) {
            if (ringCount < ringCap) { ring[wIdx] = f[i]; wIdx = (wIdx + 1) % ringCap; ringCount++; }
        }
    }

    function stopAudio() {
        if (scriptNode) { try { scriptNode.disconnect(); } catch (e) { } scriptNode = null; }
        if (audioCtx) { try { audioCtx.close(); } catch (e) { } audioCtx = null; }
        ring = null; ringCap = 0; rIdx = 0; wIdx = 0; ringCount = 0; audioRate = 0;
    }

    // Keys the emulated machine should swallow so the browser does not act on them (scroll on Space /
    // arrows, focus change on Tab, history-back on Backspace, quick-find on '/'). Function keys and bare
    // modifier presses are deliberately NOT swallowed so F5 / F12 / devtools shortcuts still work.
    function consumes(code) {
        if (/^(Key|Digit|Numpad)/.test(code)) { return true; }
        switch (code) {
            case 'Space':
            case 'Enter':
            case 'Backspace':
            case 'Tab':
            case 'ArrowLeft': case 'ArrowUp': case 'ArrowRight': case 'ArrowDown':
            case 'Minus': case 'Equal':
            case 'BracketLeft': case 'BracketRight': case 'Backslash':
            case 'Semicolon': case 'Quote': case 'Backquote':
            case 'Comma': case 'Period': case 'Slash':
                return true;
            default:
                return false;
        }
    }

    // True when a text field (the CLI input, etc.) is focused — keys should go there, not the machine.
    function typingInField() {
        const a = document.activeElement;
        return a && (a.tagName === 'INPUT' || a.tagName === 'TEXTAREA' || a.isContentEditable);
    }

    // Left-edge drag-resize for the manager panel (right-docked, so dragging LEFT widens it). Registered
    // once at module load — document-delegated so it works whenever a panel + its handle exist.
    (function () {
        let rz = null;
        document.addEventListener('mousedown', function (e) {
            const h = e.target;
            if (!h || !h.classList || !h.classList.contains('rc-panel-resize')) { return; }
            const panel = h.closest('.rc-panel');
            if (!panel) { return; }
            e.preventDefault();
            rz = { panel: panel, startX: e.clientX, startW: panel.offsetWidth };
            document.body.style.userSelect = 'none';
        });
        document.addEventListener('mousemove', function (e) {
            if (!rz) { return; }
            let w = rz.startW - (e.clientX - rz.startX);   // drag left → wider
            w = Math.max(300, Math.min(window.innerWidth * 0.85, w));
            rz.panel.style.width = w + 'px';
        });
        document.addEventListener('mouseup', function () {
            if (rz) { rz = null; document.body.style.userSelect = ''; }
        });
    })();

    // One animation-frame step: ask .NET to advance one frame; .NET will call draw(...) for us if it
    // produced a new frame. We await so a slow frame back-pressures the loop instead of piling up.
    async function step() {
        if (!running) {
            return;
        }

        if (!inFlight && dotNetRef) {
            inFlight = true;
            try {
                await dotNetRef.invokeMethodAsync('OnAnimationFrame');
            } catch (e) {
                // Surface the failure once and stop the loop rather than spamming the console each frame.
                console.error('RetroCore tick failed; stopping loop.', e);
                running = false;
            } finally {
                inFlight = false;
            }
        }

        if (running) {
            rafHandle = requestAnimationFrame(step);
        }
    }

    return {
        // Wire the canvas + .NET reference and start the frame loop.
        start: function (canvasId, ref) {
            canvas = document.getElementById(canvasId);
            if (!canvas) {
                console.error('RetroCore: canvas element not found:', canvasId);
                return;
            }
            ctx = canvas.getContext('2d', { alpha: false });
            dotNetRef = ref;
            running = true;

            // Forward physical key presses to the emulated machine. Listen on window (not the canvas) so
            // the guest receives keys without the user first having to click/focus the canvas. We send the
            // layout-independent KeyboardEvent.code; .NET maps it to a HostKey. preventDefault only when
            // .NET reports it consumed the key, so browser shortcuts (F5, Ctrl+L, etc.) still work otherwise.
            // Send BOTH the layout-resolved character (e.key) and the physical code (e.code). .NET injects
            // printable characters as text (character input) and uses the code only for control keys.
            keyDownHandler = function (e) {
                if (typingInField()) { return; }  // don't steal keys while a CLI/text input is focused
                if (e.repeat) { return; }          // auto-repeat is the host/guest's job, not the OS's
                dotNetRef.invokeMethodAsync('OnKeyDown', e.code, e.key);
                if (consumes(e.code)) { e.preventDefault(); }
            };
            keyUpHandler = function (e) {
                if (typingInField()) { return; }
                dotNetRef.invokeMethodAsync('OnKeyUp', e.code, e.key);
                if (consumes(e.code)) { e.preventDefault(); }
            };
            window.addEventListener('keydown', keyDownHandler);
            window.addEventListener('keyup', keyUpHandler);

            // Drag-and-drop a disk / cartridge / program / .txt onto the screen → auto-route in .NET.
            dragOverHandler = function (e) { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; };
            dropHandler = async function (e) {
                e.preventDefault();
                const f = e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files[0];
                if (!f || !dotNetRef) { return; }
                const bytes = new Uint8Array(await f.arrayBuffer());
                dotNetRef.invokeMethodAsync('OnDrop', f.name, bytes);
            };
            canvas.addEventListener('dragover', dragOverHandler);
            canvas.addEventListener('drop', dropHandler);

            // Tab-completion in the CLI input: intercept Tab (capture phase, so it beats the browser's
            // focus-move), ask .NET to expand the line, and write the result back into the input.
            cliTabHandler = async function (e) {
                if (e.key !== 'Tab') { return; }
                const el = e.target;
                if (!el || !el.classList || !el.classList.contains('rc-cli-in')) { return; }
                e.preventDefault();
                const caret = (el.selectionStart != null) ? el.selectionStart : el.value.length;
                const result = await dotNetRef.invokeMethodAsync('CliTab', el.value, caret);
                el.value = result;
                el.dispatchEvent(new Event('input', { bubbles: true })); // sync Blazor @bind
                el.selectionStart = el.selectionEnd = el.value.length;
            };
            window.addEventListener('keydown', cliTabHandler, true);

            rafHandle = requestAnimationFrame(step);
        },

        // Audio: start the context (at the machine's sample rate) on the boot gesture, push samples
        // each frame, stop on teardown.
        startAudio: function (sampleRate) { startAudio(sampleRate); },
        pushAudio: function (bytes) { pushAudio(bytes); },

        // Pop the CLI out into a separate (dumb) window that talks to this window over a BroadcastChannel.
        // This window keeps running the actual command dispatcher; the pop-out just sends command lines
        // and renders the console text we send back. (Pattern adapted from the nd100x glass terminal.)
        popOutCli: function () {
            if (cliWin && !cliWin.closed) { cliWin.focus(); return; }
            const features = 'width=760,height=520,left=' + (window.screenX + 60) + ',top=' + (window.screenY + 60) +
                ',menubar=no,toolbar=no,location=no,status=no,resizable=yes,scrollbars=no';
            cliWin = window.open('cli-popout.html', 'RetroCoreCli', features);
            if (!cliWin) { return; }
            cliChannel = new BroadcastChannel('retrocore-cli');
            cliChannel.onmessage = async function (ev) {
                const m = ev.data;
                if (!m || !m.type || !dotNetRef) { return; }
                if (m.type === 'ready') {
                    cliChannel.postMessage({ type: 'lines', text: await dotNetRef.invokeMethodAsync('CliText') });
                } else if (m.type === 'command') {
                    cliChannel.postMessage({ type: 'lines', text: await dotNetRef.invokeMethodAsync('RunCli', m.line) });
                } else if (m.type === 'tab') {
                    const line = await dotNetRef.invokeMethodAsync('CliTab', m.line, m.caret);
                    const text = await dotNetRef.invokeMethodAsync('CliText');
                    cliChannel.postMessage({ type: 'complete', line: line, text: text });
                } else if (m.type === 'popback') {
                    window.retrocore.popInCli();
                }
            };
            // Watch for the pop-out being closed by the user.
            cliPoll = setInterval(function () {
                if (cliWin && cliWin.closed) { window.retrocore.popInCli(); }
            }, 700);
        },

        // Restore the CLI into this window (close the pop-out + channel, tell .NET).
        popInCli: function () {
            if (cliPoll) { clearInterval(cliPoll); cliPoll = 0; }
            if (cliChannel) { try { cliChannel.close(); } catch (e) { } cliChannel = null; }
            if (cliWin && !cliWin.closed) { try { cliWin.close(); } catch (e) { } }
            cliWin = null;
            if (dotNetRef) { dotNetRef.invokeMethodAsync('OnCliPoppedIn'); }
        },

        // Open the debugger as a dumb pop-out window (no WASM runtime of its own); it polls this window
        // for live engine state over a BroadcastChannel. Same pattern as the CLI pop-out.
        openDebugger: function () {
            if (dbgWin && !dbgWin.closed) { dbgWin.focus(); return; }
            const features = 'width=900,height=620,left=' + (window.screenX + 80) + ',top=' + (window.screenY + 80) +
                ',menubar=no,toolbar=no,location=no,status=no,resizable=yes,scrollbars=yes';
            dbgWin = window.open('debugger-popout.html', 'RetroCoreDebugger', features);
            if (!dbgWin) { return; }
            dbgChannel = new BroadcastChannel('retrocore-debugger');
            // Attach the debug session (breakpoints/stepping). Detached again in popInDebugger.
            if (dotNetRef) { dotNetRef.invokeMethodAsync('DebuggerEnable'); }
            dbgChannel.onmessage = async function (ev) {
                const m = ev.data;
                if (!m || !m.type || !dotNetRef) { return; }
                switch (m.type) {
                    case 'ready':
                    case 'poll':
                        // Full inspection snapshot. m.mem = memory goto address.
                        dbgChannel.postMessage({ type: 'snapshot', json: await dotNetRef.invokeMethodAsync('DebuggerSnap', m.mem || '') });
                        break;
                    case 'cmd':        // continue | pause | step | restart
                        await dotNetRef.invokeMethodAsync('DebuggerCmd', m.name || '');
                        break;
                    case 'bp':         // toggle breakpoint at hex address
                        await dotNetRef.invokeMethodAsync('DebuggerBp', m.addr || '');
                        break;
                    case 'watch-add':
                        await dotNetRef.invokeMethodAsync('DebuggerWatchAdd', m.expr || '');
                        break;
                    case 'watch-remove':
                        await dotNetRef.invokeMethodAsync('DebuggerWatchRemove', m.expr || '');
                        break;
                    case 'trace':      // enable/disable CPU trace ring
                        await dotNetRef.invokeMethodAsync('DebuggerTrace', !!m.on);
                        break;
                    case 'close':
                        window.retrocore.popInDebugger();
                        break;
                }
            };
            // Watch for the window being closed by the user (no 'close' message).
            dbgPoll = setInterval(function () {
                if (dbgWin && dbgWin.closed) { window.retrocore.popInDebugger(); }
            }, 700);
        },

        // Detach + clean up when the debugger window goes away.
        popInDebugger: function () {
            if (dbgPoll) { clearInterval(dbgPoll); dbgPoll = 0; }
            if (dbgChannel) { try { dbgChannel.close(); } catch (e) { } dbgChannel = null; }
            if (dbgWin && !dbgWin.closed) { try { dbgWin.close(); } catch (e) { } }
            dbgWin = null;
            if (dotNetRef) { dotNetRef.invokeMethodAsync('DebuggerDisable'); }
        },

        // Connect a WebSocket to the RetroCore gateway. Frames are [type][payload]:
        //   0x30 dap-to-emu  → feed the in-browser DAP session; 0x31 dap-from-emu ← we send.
        //   0x01 term-input  → device RX; 0x02 term-output ← we send. (terminals: P4 follow-up)
        // Text frames are control JSON (register / client-connected / dap-connect …).
        connectGateway: function (url) {
            if (gatewayWs && gatewayWs.readyState <= 1) { return; }
            const ws = new WebSocket(url);
            ws.binaryType = 'arraybuffer';
            gatewayWs = ws;
            ws.onopen = async function () {
                // Register the attached machine's character devices (the host enumerates them); DAP rides
                // the same socket via 0x30/0x31.
                const reg = dotNetRef ? await dotNetRef.invokeMethodAsync('GatewayRegister') : JSON.stringify({ type: 'register', terminals: [] });
                ws.send(reg);
            };
            ws.onmessage = function (ev) {
                if (typeof ev.data === 'string') { return; }   // control JSON — informational for now
                const bytes = new Uint8Array(ev.data);
                if (bytes.length < 1) { return; }
                const type = bytes[0];
                if (type === 0x30 && dotNetRef) {                    // dap-to-emu
                    dotNetRef.invokeMethodAsync('DapFeed', new Uint8Array(bytes.subarray(1)));
                } else if (type === 0x01 && dotNetRef && bytes.length >= 2) {   // term-input [0x01][id][data]
                    dotNetRef.invokeMethodAsync('TerminalFeed', bytes[1], new Uint8Array(bytes.subarray(2)));
                }
            };
            ws.onerror = function () { };
            ws.onclose = function () { gatewayWs = null; };
        },

        disconnectGateway: function () {
            if (gatewayWs) { try { gatewayWs.close(); } catch (e) { } gatewayWs = null; }
        },

        // Outbound framed DAP bytes from the session → 0x31 "dap-from-emu" frame on the gateway WebSocket.
        dapSend: function (bytes) {
            if (!gatewayWs || gatewayWs.readyState !== 1) { return; }
            const arr = (bytes instanceof Uint8Array) ? bytes : new Uint8Array(bytes);
            const out = new Uint8Array(arr.length + 1);
            out[0] = 0x31;
            out.set(arr, 1);
            gatewayWs.send(out);
        },

        // Outbound device output — the host already built the complete [0x02][identCode][data] frame.
        terminalSend: function (frame) {
            if (!gatewayWs || gatewayWs.readyState !== 1) { return; }
            gatewayWs.send((frame instanceof Uint8Array) ? frame : new Uint8Array(frame));
        },

        // ── Web Serial (P5) — bridge a character device to a real serial port ──────────────────────
        // Chrome/Edge only. requestPort() needs a user gesture (call from a click handler). UNVERIFIED in
        // CI/headless (no hardware, no gesture); test manually with a real/loopback serial port.
        serialConnect: async function (baud) {
            if (!('serial' in navigator)) { return 'unsupported'; }
            try {
                const port = await navigator.serial.requestPort();   // user-gesture gated permission prompt
                await port.open({ baudRate: baud || 9600 });
                serialPort = port;
                // Read loop: physical port → device RX.
                (async function () {
                    const reader = port.readable.getReader();
                    try {
                        while (true) {
                            const r = await reader.read();
                            if (r.done) { break; }
                            if (r.value && r.value.length && dotNetRef) {
                                dotNetRef.invokeMethodAsync('SerialFeed', new Uint8Array(r.value));
                            }
                        }
                    } catch (e) { } finally { reader.releaseLock(); }
                })();
                return 'open';
            } catch (e) {
                return 'error:' + (e && e.message ? e.message : e);
            }
        },

        // Device TX → physical port writable stream.
        serialWrite: async function (bytes) {
            if (!serialPort || !serialPort.writable) { return; }
            const w = serialPort.writable.getWriter();
            try { await w.write((bytes instanceof Uint8Array) ? bytes : new Uint8Array(bytes)); }
            catch (e) { } finally { w.releaseLock(); }
        },

        serialDisconnect: async function () {
            if (serialPort) { try { await serialPort.close(); } catch (e) { } serialPort = null; }
        },

        // Open a route in a separate browser window. Centred, sized.
        openWindow: function (url, name, width, height) {
            const left = Math.max(0, (window.screen.width - width) / 2);
            const top = Math.max(0, (window.screen.height - height) / 2);
            window.open(url, name, 'width=' + width + ',height=' + height + ',left=' + left + ',top=' + top + ',resizable=yes,scrollbars=yes');
        },

        // Toggle fullscreen for the given element (the screen). In fullscreen the canvas's
        // object-fit:contain + pixelated rendering keep the machine's aspect ratio crisp.
        toggleFullscreen: function (id) {
            const el = document.getElementById(id) || document.documentElement;
            if (!document.fullscreenElement) {
                (el.requestFullscreen || el.webkitRequestFullscreen || function () {}).call(el);
            } else {
                (document.exitFullscreen || document.webkitExitFullscreen || function () {}).call(document);
            }
        },

        // Stop the loop and release references (called when the page is disposed).
        stop: function () {
            running = false;
            if (rafHandle) {
                cancelAnimationFrame(rafHandle);
                rafHandle = 0;
            }
            if (keyDownHandler) { window.removeEventListener('keydown', keyDownHandler); keyDownHandler = null; }
            if (keyUpHandler) { window.removeEventListener('keyup', keyUpHandler); keyUpHandler = null; }
            if (canvas && dragOverHandler) { canvas.removeEventListener('dragover', dragOverHandler); dragOverHandler = null; }
            if (canvas && dropHandler) { canvas.removeEventListener('drop', dropHandler); dropHandler = null; }
            if (cliTabHandler) { window.removeEventListener('keydown', cliTabHandler, true); cliTabHandler = null; }
            stopAudio();
            dotNetRef = null;
            canvas = null;
            ctx = null;
            imageData = null;
        },

        // Paint one RGBA frame. bytes is a Uint8Array of width*height*4 (R,G,B,A) from .NET.
        draw: function (bytes, width, height) {
            if (!ctx || width <= 0 || height <= 0) {
                return;
            }

            // Match the canvas backing store to the machine's native resolution (only on change).
            if (canvas.width !== width || canvas.height !== height) {
                canvas.width = width;
                canvas.height = height;
                imageData = ctx.createImageData(width, height);
            }

            // ImageData wants a Uint8ClampedArray; copy the incoming bytes into the reused buffer.
            imageData.data.set(bytes);
            ctx.putImageData(imageData, 0, 0);
        }
    };
})();
