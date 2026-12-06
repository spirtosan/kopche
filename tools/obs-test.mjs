// Test helper for a real OBS on this PC (obs-websocket v5). Used by e2e part "private" and guide-shots.
//   node tools/obs-test.mjs setup     -> switch OBS to the scene collection "Kopche test" (made once): scenes
//                                        Main + BRB, test sources (no camera or extra devices needed)
//   node tools/obs-test.mjs state     -> JSON: scene, mute of each test source, visible items per scene
//   node tools/obs-test.mjs set <requestType> <json>  -> one raw request (e.g. SetInputMute)
//   node tools/obs-test.mjs restore   -> back to the scene collection that was open before "setup"
// The password is read from OBS's own config (like Kopche does). Nothing else on the PC is touched.
import { createHash } from "node:crypto";
import { readFileSync, writeFileSync, existsSync, mkdirSync } from "node:fs";
import { join } from "node:path";

const appData = process.env.APPDATA;
const cfg = JSON.parse(readFileSync(join(appData, "obs-studio", "plugin_config", "obs-websocket", "config.json"), "utf8"));
const stateFile = join(appData, "Kopche-e2e", "obs-collection-before.txt");
const COLLECTION = "Kopche test";
export const SOURCES = { mic: "Test mic", discord: "Test Discord", game: "Test game", music: "Test music", camera: "Test camera", overlay: "Private sign", desktop: "Test desktop" };

function connect() {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(`ws://127.0.0.1:${cfg.server_port || 4455}`, "obswebsocket.json");
    let n = 0;
    const pending = new Map();
    const api = {
      req(type, data) {
        const id = "t" + ++n;
        ws.send(JSON.stringify({ op: 6, d: { requestType: type, requestId: id, requestData: data } }));
        return new Promise((res, rej) => pending.set(id, { res, rej, type }));
      },
      close: () => ws.close(),
    };
    ws.onerror = () => reject(new Error("OBS is not reachable"));
    ws.onmessage = (ev) => {
      const m = JSON.parse(ev.data);
      if (m.op === 0) {
        const id = { rpcVersion: 1, eventSubscriptions: 0 };
        const a = m.d.authentication;
        if (a) {
          const secret = createHash("sha256").update(cfg.server_password + a.salt).digest("base64");
          id.authentication = createHash("sha256").update(secret + a.challenge).digest("base64");
        }
        ws.send(JSON.stringify({ op: 1, d: id }));
      } else if (m.op === 2) resolve(api);
      else if (m.op === 7) {
        const p = pending.get(m.d.requestId);
        if (!p) return;
        pending.delete(m.d.requestId);
        if (m.d.requestStatus.result) p.res(m.d.responseData || {});
        else p.rej(new Error(`${p.type}: ${m.d.requestStatus.code} ${m.d.requestStatus.comment || ""}`));
      }
    };
  });
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function ensureInput(obs, scene, name, kind, settings, enabled = true) {
  const { inputs } = await obs.req("GetInputList");
  if (!inputs.some((i) => i.inputName === name)) {
    await obs.req("CreateInput", { sceneName: scene, inputName: name, inputKind: kind, inputSettings: settings, sceneItemEnabled: enabled });
    return;
  }
  const { sceneItems } = await obs.req("GetSceneItemList", { sceneName: scene });
  if (!sceneItems.some((i) => i.sourceName === name)) {
    const { sceneItemId } = await obs.req("CreateSceneItem", { sceneName: scene, sourceName: name, sceneItemEnabled: enabled });
    return sceneItemId;
  }
}

async function setup(obs) {
  const { currentSceneCollectionName: now, sceneCollections } = await obs.req("GetSceneCollectionList");
  if (now !== COLLECTION) {
    mkdirSync(join(appData, "Kopche-e2e"), { recursive: true });
    writeFileSync(stateFile, now, "utf8");
    if (sceneCollections.includes(COLLECTION)) await obs.req("SetCurrentSceneCollection", { sceneCollectionName: COLLECTION });
    else await obs.req("CreateSceneCollection", { sceneCollectionName: COLLECTION });
    await sleep(2500); // OBS loads the collection
  }
  const { scenes } = await obs.req("GetSceneList");
  for (const s of ["Main", "BRB"]) if (!scenes.some((x) => x.sceneName === s)) await obs.req("CreateScene", { sceneName: s });
  // Sources that need no hardware: media sources stand in for audio (they can be muted), a colour for the camera.
  const audio = { local_file: "", looping: false };
  await ensureInput(obs, "Main", SOURCES.camera, "color_source_v3", { color: 0xff3a7a2a, width: 640, height: 360 });
  await ensureInput(obs, "Main", SOURCES.game, "ffmpeg_source", audio);
  await ensureInput(obs, "Main", SOURCES.discord, "ffmpeg_source", audio);
  await ensureInput(obs, "Main", SOURCES.music, "ffmpeg_source", audio);
  await ensureInput(obs, "Main", SOURCES.mic, "ffmpeg_source", audio);
  // M23: desktop sound as a scene source ("Audio Output Capture"); "Create OBS audio sources" mutes it, Undo unmutes it.
  await ensureInput(obs, "Main", SOURCES.desktop, "wasapi_output_capture", { device_id: "default" });
  await ensureInput(obs, "Main", SOURCES.overlay, "text_gdiplus_v3", { text: "Private chat - back soon", font: { face: "Arial", size: 96 } }, false);
  await ensureInput(obs, "BRB", SOURCES.camera, "color_source_v3", {});
  await ensureInput(obs, "BRB", "BRB text", "text_gdiplus_v3", { text: "Be right back", font: { face: "Arial", size: 96 } });
  // A clean start: everything heard, the sign hidden, on Main.
  for (const n of [SOURCES.mic, SOURCES.discord, SOURCES.game, SOURCES.music]) await obs.req("SetInputMute", { inputName: n, inputMuted: false });
  for (const scene of ["Main", "BRB"]) {
    const { sceneItems } = await obs.req("GetSceneItemList", { sceneName: scene });
    for (const i of sceneItems)
      await obs.req("SetSceneItemEnabled", { sceneName: scene, sceneItemId: i.sceneItemId, sceneItemEnabled: i.sourceName !== SOURCES.overlay });
  }
  await obs.req("SetCurrentProgramScene", { sceneName: "Main" });
  return { collection: COLLECTION, before: now, sources: SOURCES };
}

async function state(obs) {
  const { currentProgramSceneName: scene } = await obs.req("GetCurrentProgramScene");
  const muted = {};
  for (const n of [SOURCES.mic, SOURCES.discord, SOURCES.game, SOURCES.music]) {
    try { muted[n] = (await obs.req("GetInputMute", { inputName: n })).inputMuted; } catch { muted[n] = null; }
  }
  const items = {};
  for (const s of ["Main", "BRB"]) {
    try { items[s] = Object.fromEntries((await obs.req("GetSceneItemList", { sceneName: s })).sceneItems.map((i) => [i.sourceName, i.sceneItemEnabled])); } catch { items[s] = null; }
  }
  const { currentSceneCollectionName: collection } = await obs.req("GetSceneCollectionList");
  return { collection, scene, muted, items };
}

async function restore(obs) {
  if (!existsSync(stateFile)) return { restored: null };
  const before = readFileSync(stateFile, "utf8").trim();
  const { currentSceneCollectionName: now } = await obs.req("GetSceneCollectionList");
  if (before && now !== before) { await obs.req("SetCurrentSceneCollection", { sceneCollectionName: before }); await sleep(2500); }
  return { restored: before };
}

const [cmd, a, b] = process.argv.slice(2);
const obs = await connect();
try {
  let out;
  if (cmd === "setup") out = await setup(obs);
  else if (cmd === "state") out = await state(obs);
  else if (cmd === "restore") out = await restore(obs);
  else if (cmd === "set") out = await obs.req(a, b ? JSON.parse(b.replace(/'/g, '"')) : undefined);
  else throw new Error("use: setup | state | set <type> <json> | restore");
  console.log(JSON.stringify(out));
} catch (e) {
  console.error(e.message);
  process.exitCode = 1;
} finally {
  obs.close();
}
