"use strict";

const net = require("node:net");
const fs = require("node:fs/promises");
const readline = require("node:readline");

const pipeName = "\\\\.\\pipe\\Madirex.MadiSoundboard.StreamDeck";
let socket;
let pending;
let queue = Promise.resolve();
const actions = new Map();
const held = new Map();
const displays = new Map();
const args = process.argv.slice(2);
const argument = name => args[args.indexOf(name) + 1];
const ws = new WebSocket("ws://127.0.0.1:" + argument("-port"));

function send(event, context, payload) {
    if (ws.readyState === WebSocket.OPEN)
        ws.send(JSON.stringify({ event, context, payload }));
}

function connect() {
    if (socket && !socket.destroyed) return Promise.resolve();
    return new Promise((resolve, reject) => {
        const client = net.createConnection(pipeName);
        socket = client;
        const lines = readline.createInterface({ input: client });
        client.once("connect", resolve);
        client.on("error", reject);
        client.on("close", () => {
            if (socket === client) {
                socket = undefined;
                if (pending) pending.reject(new Error("Madi Soundboard desconectado"));
            }
        });
        lines.on("line", line => { if (pending) pending.resolve(line); });
    });
}

function request(command) {
    const operation = queue.then(async () => {
        await connect();
        return new Promise((resolve, reject) => {
            const timeout = setTimeout(() => {
                socket?.destroy();
                reject(new Error("Tiempo de espera agotado"));
            }, 2000);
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

async function list() {
    return JSON.parse(await request("list"));
}

async function refresh() {
    let sounds = [];
    let connected = true;
    try { sounds = await list(); } catch { connected = false; }
    for (const [context, settings] of actions) {
        const sound = sounds.find(item => item.id === settings.soundId);
        const title = sound?.name || (connected ? "Elegir sonido" : "Madi cerrado");
        let image;
        if (sound?.cover) {
            try { image = "data:image/jpeg;base64," + (await fs.readFile(sound.cover)).toString("base64"); }
            catch { }
        }
        if (actions.get(context) !== settings) continue;
        const previous = displays.get(context);
        if (!previous || previous.title !== title)
            send("setTitle", context, { title, target: 0 });
        if (!previous || previous.image !== image)
            send("setImage", context, { image, target: 0 });
        displays.set(context, { title, image });
    }
}
let refreshing = false;
async function update() {
    if (refreshing) return;
    refreshing = true;
    try { await refresh(); } finally { refreshing = false; }
}

const playAction = "com.madirex.madisoundboard.play";
ws.addEventListener("open", () => {
    ws.send(JSON.stringify({ event: argument("-registerEvent"), uuid: argument("-pluginUUID") }));
});

ws.addEventListener("message", async ({ data }) => {
    const message = JSON.parse(data);
    const { event, context, action, payload = {} } = message;
    try {
        if (event === "willAppear" || event === "didReceiveSettings") {
            if (action === playAction) {
                actions.set(context, payload.settings || {});
                displays.delete(context);
                await update();
            }
        } else if (event === "willDisappear") {
            const id = held.get(context);
            held.delete(context);
            actions.delete(context);
            displays.delete(context);
            if (id) await request("up\t" + id);
        } else if (event === "sendToPlugin") {
            try {
                const sounds = await list();
                send("sendToPropertyInspector", context, { sounds, connected: true });
            } catch {
                send("sendToPropertyInspector", context, { sounds: [], connected: false });
            }
        } else if (event === "keyDown") {
            if (action !== playAction) {
                if (await request("stop") !== "ok") throw new Error("stop");
                send("showOk", context, {});
                return;
            }
            const id = payload.settings?.soundId;
            if (!id || !/^[a-f0-9]{32}$/i.test(id)) throw new Error("sound");
            held.set(context, id);
            if (await request("down\t" + id) !== "ok") throw new Error("play");
        } else if (event === "keyUp") {
            const id = held.get(context);
            held.delete(context);
            if (id) await request("up\t" + id);
        }
    } catch { send("showAlert", context, {}); }
});
ws.addEventListener("close", () => { socket?.destroy(); process.exit(0); });
setInterval(() => { if (actions.size) update(); }, 3000);
