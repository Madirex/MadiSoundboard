"use strict";
const net = require("node:net");
const fs = require("node:fs/promises");
const readline = require("node:readline");
const id = "com.madirex.madisoundboard";
const PLAY = id + ".play", STOP = id + ".stop";
const args = process.argv.slice(2);
const argument = name => args[args.indexOf(name) + 1];
const ws = new WebSocket("ws://127.0.0.1:" + argument("-port"));
const actions = new Map(), held = new Map(), displays = new Map();
let socket, pending, queue = Promise.resolve(), refreshPromise;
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
async function soundImage(sound) {
    if (sound?.cover) {
        try { return "data:image/jpeg;base64," + (await fs.readFile(sound.cover)).toString("base64"); }
        catch {}
    }
    return "images/play-key.png";
}
function setVisual(context, image, title) {
    const previous = displays.get(context);
    if (!previous || previous.image !== image) send("setImage", context, { image, target: 0 });
    if (!previous || previous.title !== title) send("setTitle", context, { title, target: 0 });
    displays.set(context, { image, title });
}
async function refresh() {
    try { catalog = JSON.parse(await request("catalog")); }
    catch { catalog = { sounds: [], groups: [] }; }
    for (const [context, action] of actions) {
        let image = "images/play-key.png", title = "";
        if (action.kind === PLAY) {
            const sound = catalog.sounds.find(x => x.id === action.settings.soundId);
            if (sound) { image = await soundImage(sound); title = sound.name; }
        }
        if (actions.get(context) === action) setVisual(context, image, title);
    }
}
function update() {
    if (!refreshPromise) refreshPromise = refresh().finally(() => { refreshPromise = undefined; });
    return refreshPromise;
}
ws.addEventListener("open", () => ws.send(JSON.stringify({ event: argument("-registerEvent"), uuid: argument("-pluginUUID") })));
ws.addEventListener("message", async ({ data }) => {
    const message = JSON.parse(data);
    const { event, context, action, payload = {} } = message;
    try {
        if (event === "willAppear" || event === "didReceiveSettings") {
            if (action === PLAY) {
                actions.set(context, { kind: action, settings: payload.settings || {} });
                displays.delete(context);
                await update();
            }
        } else if (event === "willDisappear") {
            const sound = held.get(context);
            held.delete(context); actions.delete(context); displays.delete(context);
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
                send("showOk", context, {}); return;
            }
            const sound = payload.settings?.soundId;
            if (!sound || !/^[a-f0-9]{32}$/i.test(sound)) return;
            held.set(context, sound);
            if (await request("down\t" + sound) !== "ok") throw new Error("play");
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
