"use strict";
const net = require("node:net");
const fs = require("node:fs/promises");
const path = require("node:path");
const readline = require("node:readline");
const id = "com.madirex.madisoundboard";
const PLAY = id + ".play", FOLDER = id + ".folder", SLOT = id + ".folder-slot", STOP = id + ".stop";
const args = process.argv.slice(2);
const argument = name => args[args.indexOf(name) + 1];
const info = JSON.parse(argument("-info") || "{}");
const devices = new Map((info.devices || []).map(x => [x.id, x]));
const profiles = new Map([[12, "Madi Sounds Galleon"], [0, "Madi Sounds Standard"]]);
const ws = new WebSocket("ws://127.0.0.1:" + argument("-port"));
const actions = new Map(), held = new Map(), displays = new Map(), browsing = new Map();
const active = new Map(), playbackStates = new Map(), thumbnails = new Map(), imageCache = new Map();
let socket, pending, queue = Promise.resolve(), refreshPromise, renderPromise, statusPromise, renderDirty = false, animationFrame = 0;
let catalog = { sounds: [], groups: [] };
function send(event, context, payload) {
    if (ws.readyState === WebSocket.OPEN) ws.send(JSON.stringify({ event, context, payload }));
}
function switchProfile(context, device, profile) {
    if (ws.readyState === WebSocket.OPEN)
        ws.send(JSON.stringify({ event: "switchToProfile", context, device, payload: profile ? { profile } : {} }));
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
const folderImage = svg('<rect width="72" height="72" rx="13" fill="#3e315f"/><path d="M11 22h23l6 7h21v27H11z" fill="#aa83f7"/><path d="M11 26h50v6H11z" fill="#d5b9ff"/>');
const backImage = svg('<rect width="72" height="72" rx="13" fill="#282942"/><path d="M44 21 29 36l15 15M29 36h26" fill="none" stroke="white" stroke-width="6" stroke-linecap="round" stroke-linejoin="round"/>');
const nextImage = svg('<rect width="72" height="72" rx="13" fill="#282942"/><path d="m28 21 15 15-15 15m15-15H17" fill="none" stroke="white" stroke-width="6" stroke-linecap="round" stroke-linejoin="round"/>');
async function soundImage(sound) {
    if (sound?.cover) {
        try {
            if (!imageCache.has(sound.cover)) {
                const mime = sound.cover.toLowerCase().endsWith(".png") ? "image/png" : "image/jpeg";
                imageCache.set(sound.cover, "data:" + mime + ";base64," + (await fs.readFile(sound.cover)).toString("base64"));
            }
            return imageCache.get(sound.cover);
        }
        catch {}
    }
    return "images/play-key.png";
}
const folderArt = group => group?.icon ? "data:" + (group.icon.startsWith("iVBOR") ? "image/png" : "image/jpeg") + ";base64," + group.icon : folderImage;

const escapeXml = value => String(value).replace(/[&<>"']/g, ch => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&apos;" }[ch]));
const clock = ms => {
    const seconds = Math.max(0, Math.ceil(ms / 1000));
    return Math.floor(seconds / 60) + ":" + String(seconds % 60).padStart(2, "0");
};
async function thumbnail(sound) {
    if (thumbnails.has(sound.id)) return thumbnails.get(sound.id);
    let image = "data:image/png;base64," + (await fs.readFile(path.join(__dirname, "images/play-key.png"))).toString("base64");
    try {
        if (sound.cover) {
            const result = await request("art\t" + sound.id);
            if (result && result.startsWith("iVBOR")) image = "data:image/png;base64," + result;
        }
    } catch {}
    thumbnails.set(sound.id, image);
    return image;
}
function animatedImage(base, state) {
    const energy = Math.min(1, Math.sqrt(Math.max(0, state.peak || 0) * 1.8));
    const bars = Array.from({ length: 5 }, (_, i) => {
        const height = state.paused ? 4 : Math.round(3 + energy * (5 + 13 * Math.abs(Math.sin(animationFrame * .7 + i * 1.6))));
        return `<rect x="${8 + i * 5}" y="${64 - height}" width="3" height="${height}" rx="1.5" fill="#52f0d7"/>`;
    }).join("");
    const body = `<defs><clipPath id="cover"><rect width="72" height="72" rx="13"/></clipPath></defs>` +
        `<g clip-path="url(#cover)"><image href="${escapeXml(base)}" x="0" y="0" width="72" height="72" preserveAspectRatio="xMidYMid slice"/>` +
        `<rect x="3" y="42" width="66" height="28" rx="7" fill="#090a14" fill-opacity=".86"/>${bars}` +
        `<text x="64" y="61" text-anchor="end" font-family="Segoe UI,Arial" font-size="15" font-weight="700" fill="white">${clock(state.remainingMs)}</text></g>`;
    return svg(body);
}
function setVisual(context, image, title) {
    const previous = displays.get(context);
    if (!previous || previous.image !== image) send("setImage", context, { image, target: 0 });
    if (!previous || previous.title !== title) send("setTitle", context, { title, target: 0 });
    displays.set(context, { image, title });
}
function entries(groupId) {
    return [
        ...catalog.groups.filter(x => (x.parentId || null) === groupId).map(group => ({ group })),
        ...catalog.sounds.filter(x => (x.groupId || null) === groupId).map(sound => ({ sound }))
    ];
}
function slotItem(device, slot) {
    const state = browsing.get(device);
    if (!state) return slot === 0 ? { back: true } : null;
    const size = devices.get(device)?.size;
    const total = (size?.rows || 3) * (size?.columns || 4);
    const list = entries(state.stack[state.stack.length - 1]);
    if (slot === 0) return { back: true };
    if (slot === total - 1) return list.length > total - 2 ? { next: true } : null;
    return list[state.page * (total - 2) + slot - 1] || null;
}
async function renderNow() {
    for (const [context, action] of actions) {
        let image = "images/play-key.png", title = "";
        let sound;
        if (action.kind === PLAY) {
            sound = catalog.sounds.find(x => x.id === action.settings.soundId);
            if (sound) { image = await soundImage(sound); title = sound.name; }
        } else if (action.kind === FOLDER) {
            const group = catalog.groups.find(x => x.id === action.settings.groupId);
            image = folderArt(group); title = group?.name || "Sonidos";
        } else if (action.kind === SLOT) {
            const item = slotItem(action.device, action.slot);
            if (item?.back) { image = backImage; title = "Volver"; }
            else if (item?.next) { image = nextImage; title = "Más"; }
            else if (item?.group) { image = folderArt(item.group); title = item.group.name; }
            else if (item?.sound) { sound = item.sound; image = await soundImage(sound); title = sound.name; }
        }
        const playing = active.get(context);
        const state = playing && sound?.id === playing.soundId ? playbackStates.get(playing.soundId) : null;
        if (state) { image = animatedImage(await thumbnail(sound), state); title = ""; }
        if (actions.get(context) === action) setVisual(context, image, title);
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
    imageCache.clear();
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
ws.addEventListener("open", () => ws.send(JSON.stringify({ event: argument("-registerEvent"), uuid: argument("-pluginUUID") })));
ws.addEventListener("message", async ({ data }) => {
    const message = JSON.parse(data);
    const { event, context, action, device, payload = {} } = message;
    try {
        if (event === "deviceDidConnect" || event === "deviceDidChange")
            devices.set(device, { id: device, ...message.deviceInfo });
        else if (event === "deviceDidDisconnect") { devices.delete(device); browsing.delete(device); }
        else if (event === "willAppear" || event === "didReceiveSettings") {
            if (action === PLAY || action === FOLDER || action === SLOT) {
                actions.set(context, { kind: action, device, settings: payload.settings || {}, slot: Number(payload.settings?.slot) });
                displays.delete(context);
                await update();
            }
        } else if (event === "willDisappear") {
            const sound = held.get(context);
            held.delete(context); actions.delete(context); displays.delete(context); active.delete(context);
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
            if (action === FOLDER) {
                active.delete(context);
                const profile = profiles.get(devices.get(device)?.type);
                if (!profile) throw new Error("Dispositivo sin perfil de carpeta");
                browsing.set(device, { stack: [payload.settings?.groupId || null], page: 0 });
                switchProfile(context, device, profile); return;
            }
            let sound = payload.settings?.soundId;
            if (action === SLOT) {
                const state = browsing.get(device);
                const item = slotItem(device, Number(payload.settings?.slot));
                if (item?.back) {
                    active.delete(context);
                    if (state && state.stack.length > 1) { state.stack.pop(); state.page = 0; await refresh(); }
                    else { browsing.delete(device); switchProfile(context, device); }
                    return;
                }
                if (item?.next) {
                    active.delete(context);
                    const count = entries(state.stack[state.stack.length - 1]).length;
                    const size = devices.get(device)?.size;
                    const capacity = (size?.rows || 3) * (size?.columns || 4) - 2;
                    state.page = (state.page + 1) * capacity >= count ? 0 : state.page + 1;
                    await refresh(); return;
                }
                if (item?.group) { active.delete(context); state.stack.push(item.group.id); state.page = 0; await refresh(); return; }
                sound = item?.sound?.id;
            }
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
