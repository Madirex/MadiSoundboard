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
        const fail = error => {
            reject(error);
            if (socket === client && pending) pending.reject(error);
        };
        client.on("error", fail);
        lines.on("error", fail);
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
    return JSON.parse(await request("catalog"));
}

const escapeXml = value => String(value).replace(/[&<>"']/g, char => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&apos;" })[char]);

function keyImage(title, cover, font, position) {
    const words = title.split(/\s+/).filter(Boolean);
    const lines = [""];
    for (const word of words) {
        const last = lines.length - 1;
        if ((lines[last] + " " + word).trim().length > 13 && lines[last] && lines.length < 2) lines.push(word);
        else lines[last] = (lines[last] + " " + word).trim();
    }
    if (lines[1]?.length > 17) lines[1] = lines[1].slice(0, 16) + "…";
    const size = lines.some(line => line.length > 13) ? 11 : 14;
    const firstY = position === "bottom" ? (lines.length > 1 ? 55 : 65) : position === "middle" ? (lines.length > 1 ? 33 : 41) : 18;
    const text = lines.map((line, index) => `<text x="36" y="${firstY + index * 15}" text-anchor="middle" font-family="${escapeXml(font)}" font-size="${size}" fill="white" stroke="#111" stroke-width="2.5" paint-order="stroke" font-weight="bold">${escapeXml(line)}</text>`).join("");
    const art = cover ? `<image href="${cover}" x="0" y="0" width="72" height="72" preserveAspectRatio="xMidYMid slice"/>` : '<rect width="72" height="72" fill="#5342a3"/>';
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="72" height="72" viewBox="0 0 72 72">${art}${text}</svg>`;
    return "data:image/svg+xml;base64," + Buffer.from(svg).toString("base64");
}

async function refresh() {
    let catalog = { sounds: [], groups: [], font: "Impact", position: "top" };
    let connected = true;
    try { catalog = await list(); } catch { connected = false; }
    for (const [context, settings] of actions) {
        const sound = catalog.sounds.find(item => item.id === settings.soundId);
        const title = sound?.name || (connected ? "Elegir sonido" : "Madi cerrado");
        let cover;
        if (sound?.cover) {
            try { cover = "data:image/jpeg;base64," + (await fs.readFile(sound.cover)).toString("base64"); }
            catch { }
        }
        const image = keyImage(title, cover, catalog.font || "Impact", catalog.position || "top");
        if (actions.get(context) !== settings) continue;
        const previous = displays.get(context);
        if (!previous) send("setTitle", context, { title: "", target: 0 });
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
                const catalog = await list();
                send("sendToPropertyInspector", context, { ...catalog, connected: true });
            } catch (error) {
                console.warn("No se pudo consultar la biblioteca:", error.message);
                send("sendToPropertyInspector", context, { sounds: [], groups: [], connected: false });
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
ws.addEventListener("error", event => console.warn("Conexión de Stream Deck:", event.message));
ws.addEventListener("close", () => { socket?.destroy(); process.exit(0); });
setInterval(() => { if (actions.size) update(); }, 3000);
