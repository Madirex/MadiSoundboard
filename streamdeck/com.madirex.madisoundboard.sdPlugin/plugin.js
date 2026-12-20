"use strict";
const net = require("node:net");
const fs = require("node:fs/promises");
const path = require("node:path");
const readline = require("node:readline");
const id = "com.madirex.madisoundboard";
const PLAY = id + ".play", STOP = id + ".stop";
const SEEK = id + ".seek";
const dials = new Map();
let pollingDial = false;
const args = process.argv.slice(2);
const argument = name => args[args.indexOf(name) + 1];
const ws = new WebSocket("ws://127.0.0.1:" + argument("-port"));
const actions = new Map(), held = new Map(), displays = new Map();
const active = new Map(), playbackStates = new Map(), thumbnails = new Map(), titleSettings = new Map();
let socket, pending, queue = Promise.resolve(), refreshPromise, renderPromise, statusPromise, renderDirty = false, animationFrame = 0;
let catalog = { sounds: [], groups: [] };
function send(event, context, payload) {
    if (ws.readyState === WebSocket.OPEN) ws.send(JSON.stringify({ event, context, payload }));
}
function connect() {
    if (socket && !socket.destroyed) return Promise.resolve();
    return new Promise((resolve, reject) => {
        const client = net.createConnection(process.env.MADI_SOUNDBOARD_PIPE || "\\\\.\\pipe\\Madirex.MadiSoundboard.StreamDeck");
        socket = client;
        const lines = readline.createInterface({ input: client });
        client.once("connect", resolve);
        const fail = error => { reject(error); if (socket === client && pending) pending.reject(error); };
        client.on("error", fail);
        lines.on("error", fail);
        client.on("close", () => {
            if (socket === client) { socket = undefined; if (pending) pending.reject(new Error("Madi desconectado")); }
        });
        lines.on("line", line => { if (pending) pending.resolve(line); });
    });
}
function request(command) {
    const operation = queue.then(async () => {
        await connect();
        return new Promise((resolve, reject) => {
            const timeout = setTimeout(() => { socket?.destroy(); reject(new Error("Tiempo agotado")); }, 2000);
            pending = {
                resolve: line => { clearTimeout(timeout); pending = undefined; resolve(line); },
                reject: error => { clearTimeout(timeout); pending = undefined; reject(error); }
            };
            socket.write(command + "\n");
        });
    });
    queue = operation.catch(() => {});
    return operation;
}
const svg = body => "data:image/svg+xml;base64," + Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" width="72" height="72" viewBox="0 0 72 72">' + body + "</svg>").toString("base64");
const escapeXml = value => String(value).replace(/[&<>"']/g, ch => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&apos;" }[ch]));
const clock = ms => {
    const seconds = Math.max(0, Math.ceil(ms / 1000));
    return Math.floor(seconds / 60) + ":" + String(seconds % 60).padStart(2, "0");
};
function dimensions(bytes) {
    if (bytes.length >= 24 && bytes.subarray(0, 8).equals(Buffer.from([137, 80, 78, 71, 13, 10, 26, 10])))
        return { width: bytes.readUInt32BE(16), height: bytes.readUInt32BE(20) };
    if (bytes[0] === 255 && bytes[1] === 216) {
        for (let offset = 2; offset + 4 < bytes.length;) {
            if (bytes[offset++] !== 255) break;
            while (bytes[offset] === 255) offset++;
            const marker = bytes[offset++];
            if (marker === 0xda || marker === 0xd9) break;
            const length = bytes.readUInt16BE(offset);
            if (length < 2 || offset + length > bytes.length) break;
            if ([0xc0, 0xc1, 0xc2, 0xc3, 0xc5, 0xc6, 0xc7, 0xc9, 0xca, 0xcb, 0xcd, 0xce, 0xcf].includes(marker) && length >= 7)
                return { width: bytes.readUInt16BE(offset + 5), height: bytes.readUInt16BE(offset + 3) };
            offset += length;
        }
    }
    return { width: 72, height: 72 };
}
function imageData(bytes, mime) {
    return { data: "data:" + mime + ";base64," + bytes.toString("base64"), ...dimensions(bytes) };
}
function formattedTitle(name, parameters) {
    const text = String(name || "").trim().replace(/\s+/g, " ");
    const fontSize = Math.max(8, Math.min(28, Number(parameters?.fontSize) || 12));
    const condensed = /impact|condensed|narrow/i.test(parameters?.fontFamily || "");
    const maxChars = Math.max(4, Math.floor(68 / (fontSize * (condensed ? .48 : .58))));
    const maxLines = Math.max(2, Math.min(5, Math.floor(66 / (fontSize * 1.05))));
    const length = value => Array.from(value).length;
    if (length(text) <= maxChars) return text;

    const words = text.split(" ").flatMap(word => {
        const letters = Array.from(word);
        const pieces = [];
        for (let i = 0; i < letters.length; i += maxChars) pieces.push(letters.slice(i, i + maxChars).join(""));
        return pieces;
    });
    // Fit as many words as possible, then prefer fewer, evenly filled lines.
    const best = [{ count: 0, cost: 0 }];
    for (let end = 1; end <= words.length; end++) {
        let line = "";
        for (let start = end - 1; start >= 0; start--) {
            line = line ? words[start] + " " + line : words[start];
            const spare = maxChars - length(line);
            if (spare < 0) break;
            const count = best[start].count + 1;
            if (count > maxLines) continue;
            const dangling = end < words.length && /^(a|de|del|en|con|por|para|el|la|los|las|un|una|y|o)$/i.test(words[end - 1]);
            const cost = best[start].cost + spare ** 2 + (dangling ? maxChars : 0);
            const current = best[end];
            if (!current || count < current.count || (count === current.count && cost < current.cost))
                best[end] = { start, line, count, cost };
        }
        if (!best[end]) break;
    }
    const lines = [];
    for (let i = best.length - 1; i > 0; i = best[i].start) lines.unshift(best[i].line);
    if (best.length - 1 < words.length) {
        lines[maxLines - 1] = Array.from(lines[maxLines - 1]).slice(0, maxChars - 1).join("").trimEnd() + "…";
    }
    return lines.join("\n");
}
async function thumbnail(sound) {
    if (thumbnails.has(sound.id)) return thumbnails.get(sound.id);
    let image;
    if (sound.cover) {
        try {
            const result = await request("art-fit\t" + sound.id);
            if (result && result.startsWith("iVBOR")) image = imageData(Buffer.from(result, "base64"), "image/png");
        } catch {}
        // Older versions of Madi only provide the original cover path. The SVG
        // uses the same aspect-ratio-preserving layout for this image too.
        if (!image) {
            try {
                const mime = sound.cover.toLowerCase().endsWith(".png") ? "image/png" : "image/jpeg";
                image = imageData(await fs.readFile(sound.cover), mime);
            } catch {}
        }
    }
    if (!image) image = imageData(await fs.readFile(path.join(__dirname, "images/blank@2x.png")), "image/png");
    thumbnails.set(sound.id, image);
    return image;
}
function keyImage(base, state) {
    const scale = Math.min(72 / Math.max(1, base.width), 72 / Math.max(1, base.height));
    const width = base.width * scale, height = base.height * scale;
    const cover = `<image href="${escapeXml(base.data)}" x="${(72 - width) / 2}" y="${(72 - height) / 2}" width="${width}" height="${height}" preserveAspectRatio="xMidYMid meet"/>`;
    if (!state) return base.width === base.height ? base.data : svg(cover);
    const top = state.overlayTop ? 2 : 42;
    const energy = Math.min(1, Math.sqrt(Math.max(0, state.peak || 0) * 1.8));
    const bars = Array.from({ length: 5 }, (_, i) => {
        const height = state.paused ? 4 : Math.round(3 + energy * (5 + 13 * Math.abs(Math.sin(animationFrame * .7 + i * 1.6))));
        return `<rect x="${8 + i * 5}" y="${top + 22 - height}" width="3" height="${height}" rx="1.5" fill="#52f0d7"/>`;
    }).join("");
    const title = state.title;
    let text = "";
    if (title?.text?.trim()) {
        const size = Math.max(6, Math.min(32, title.fontSize || 12));
        const lines = title.text.split(/\r?\n/);
        const first = title.titleAlignment === "top" ? size : title.titleAlignment === "middle" ? 36 - (lines.length - 1) * size / 2 + size / 3 : 69 - (lines.length - 1) * size;
        text = `<text text-anchor="middle" font-family="${escapeXml(title.fontFamily || "Segoe UI")}" font-size="${size}" fill="${escapeXml(title.titleColor || "white")}" stroke="#111" stroke-width=".7" paint-order="stroke">${lines.map((line, i) => `<tspan x="36" y="${first + i * size}">${escapeXml(line)}</tspan>`).join("")}</text>`;
    }
    const body = cover + text +
        `<rect x="3" y="${top}" width="66" height="28" rx="7" fill="#090a14" fill-opacity=".91"/>${bars}` +
        `<text x="64" y="${top + 19}" text-anchor="end" font-family="Segoe UI,Arial" font-size="15" font-weight="700" fill="white">${clock(state.remainingMs)}</text>`;
    return svg(body);
}
async function playbackImage(context, sound, base, state) {
    const titles = titleSettings.get(context);
    const native = titles?.playing;
    const hasNativeTitle = native?.showTitle === true && native.text?.trim();
    const idle = titles?.idle;
    const frame = {
        remainingMs: state.remainingMs, peak: state.peak, paused: state.paused, frame: animationFrame,
        overlayTop: Boolean(hasNativeTitle && native.titleAlignment !== "top"),
        title: !hasNativeTitle && idle?.showTitle !== false && idle?.text?.trim() ? idle : null
    };
    if (!sound.cover) frame.fallback = base.data.split(",")[1];
    try {
        const result = await request("art-frame\t" + sound.id + "\t" + JSON.stringify(frame));
        if (result?.startsWith("iVBOR")) return "data:image/png;base64," + result;
    } catch {}
    return keyImage(base, frame);
}
function setVisual(context, image, title, state) {
    const previous = displays.get(context);
    if (!previous || previous.state !== state || previous.image !== image) send("setImage", context, { image, state, target: 0 });
    if (!previous || previous.state !== state || previous.title !== title) send("setTitle", context, { title, state, target: 0 });
    if (!previous || previous.state !== state) send("setState", context, { state });
    displays.set(context, { image, title, state });
}
async function renderNow() {
    for (const [context, action] of actions) {
        let image = "images/blank.png", title = "", visualState = 0;
        let sound;
        if (action.kind === PLAY) {
            sound = catalog.sounds.find(x => x.id === action.settings.soundId);
            if (sound) {
                const playing = active.get(context);
                const state = playing?.soundId === sound.id ? playbackStates.get(sound.id) : null;
                const base = await thumbnail(sound);
                image = state ? await playbackImage(context, sound, base, state) : keyImage(base, null);
                title = state ? "" : formattedTitle(sound.name, titleSettings.get(context)?.idle);
                visualState = state ? 1 : 0;
            }
        }
        if (actions.get(context) === action) setVisual(context, image, title, visualState);
    }
}
function render() {
    if (renderPromise) { renderDirty = true; return renderPromise; }
    renderPromise = (async () => {
        do { renderDirty = false; await renderNow(); }
        while (renderDirty);
    })().finally(() => { renderPromise = undefined; });
    return renderPromise;
}
async function refresh() {
    try { catalog = JSON.parse(await request("catalog")); }
    catch { catalog = { sounds: [], groups: [] }; }
    thumbnails.clear();
    await render();
}
function update() {
    if (!refreshPromise) refreshPromise = refresh().finally(() => { refreshPromise = undefined; });
    return refreshPromise;
}
function pollPlayback() {
    if (!active.size || statusPromise) return;
    statusPromise = (async () => {
        try {
            const states = JSON.parse(await request("status"));
            playbackStates.clear();
            for (const state of states) playbackStates.set(state.id, state);
            for (const [context, entry] of active) {
                const state = playbackStates.get(entry.soundId);
                if (state) entry.seen = true;
                else if (entry.seen || Date.now() - entry.started > 5000) active.delete(context);
            }
            animationFrame++;
            await render();
        } catch { active.clear(); playbackStates.clear(); await render(); }
    })().finally(() => { statusPromise = undefined; });
}
async function updateDials(delta = 0) {
    if (!dials.size || (!delta && pollingDial)) return;
    if (!delta) pollingDial = true;
    try {
        const track = JSON.parse(await request(delta ? "seek\t" + delta : "track"));
        const elapsed = track ? Math.max(0, track.durationMs - track.remainingMs) : 0;
        const name = Array.from(track?.name || "Sin pista");
        const feedback = {
            title: name.length > 14 ? name.slice(0, 13).join("") + "…" : name.join(""),
            value: track ? (track.paused ? "Ⅱ " : "") + clock(Math.floor(elapsed / 1000) * 1000) : "–:––",
            indicator: track?.durationMs ? Math.round(elapsed * 100 / track.durationMs) : 0
        };
        showDials(feedback);
        if (delta) pollPlayback();
    } catch {
        showDials({ title: "Sin conexión", value: "–:––", indicator: 0 });
    } finally {
        if (!delta) pollingDial = false;
    }
}
function showDials(feedback) {
    const key = JSON.stringify(feedback);
    for (const [context, previous] of dials) {
        if (previous === key) continue;
        send("setFeedback", context, feedback);
        dials.set(context, key);
    }
}
ws.addEventListener("open", () => ws.send(JSON.stringify({ event: argument("-registerEvent"), uuid: argument("-pluginUUID") })));
ws.addEventListener("message", async ({ data }) => {
    const message = JSON.parse(data);
    const { event, context, action, device, payload = {} } = message;
    try {
        if (event === "willAppear" || event === "didReceiveSettings") {
            if (action === SEEK) {
                dials.set(context, null);
                await updateDials();
            } else if (action === PLAY) {
                const previous = actions.get(context)?.settings.soundId;
                actions.set(context, { kind: action, settings: payload.settings || {} });
                displays.delete(context);
                if (previous !== payload.settings?.soundId) setVisual(context, "images/blank.png", "", 0);
                await update();
            }
        } else if (event === "dialRotate" && action === SEEK) {
            if (Number.isInteger(payload.ticks) && payload.ticks)
                await updateDials(payload.ticks * (payload.pressed ? 1000 : 5000));
        } else if (event === "titleParametersDidChange" && action === PLAY) {
            const titles = titleSettings.get(context) || {};
            const side = payload.state === 1 ? "playing" : "idle";
            const value = { ...payload.titleParameters, text: payload.title || "" };
            if (JSON.stringify(value) !== JSON.stringify(titles[side])) {
                titles[side] = value;
                titleSettings.set(context, titles);
                if (actions.has(context)) await render();
            }
        } else if (event === "willDisappear") {
            dials.delete(context);
            const sound = held.get(context);
            held.delete(context); actions.delete(context); displays.delete(context); active.delete(context); titleSettings.delete(context);
            if (sound) await request("up\t" + sound);
        } else if (event === "sendToPlugin") {
            try {
                catalog = JSON.parse(await request("catalog"));
                send("sendToPropertyInspector", context, { ...catalog, connected: true });
            } catch {
                send("sendToPropertyInspector", context, { sounds: [], groups: [], connected: false });
            }
        } else if (event === "keyDown") {
            if (action === STOP) {
                if (await request("stop") !== "ok") throw new Error("stop");
                active.clear(); playbackStates.clear(); await render();
                send("showOk", context, {}); return;
            }
            const sound = payload.settings?.soundId;
            if (!sound || !/^[a-f0-9]{32}$/i.test(sound)) return;
            held.set(context, sound);
            if (await request("down\t" + sound) !== "ok") throw new Error("play");
            active.set(context, { soundId: sound, started: Date.now(), seen: false });
            pollPlayback();
        } else if (event === "keyUp") {
            const sound = held.get(context);
            held.delete(context);
            if (sound) await request("up\t" + sound);
        }
    } catch (error) {
        console.warn("Madi Soundboard:", error.message);
        send("showAlert", context, {});
    }
});
ws.addEventListener("error", error => console.warn("Stream Deck:", error.message));
ws.addEventListener("close", () => { socket?.destroy(); process.exit(0); });
setInterval(() => { if (actions.size) update(); }, 3000);
setInterval(pollPlayback, 250);
setInterval(() => updateDials(), 500);
