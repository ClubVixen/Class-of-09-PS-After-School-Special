// Class of '09 lobby server: Cloudflare Worker + one Durable Object.
//
//   GET /health  -> "ok"
//   GET /ws      -> WebSocket to the lobby (room list and room chat; brackets in a later stage)
//   GET /admin   -> moderation page (reports, bans); its API needs the ADMIN_TOKEN secret
//
// One Durable Object instance ("global") holds every connection. It uses the WebSocket
// hibernation API, so it costs nothing while players are idle, and keeps each player's state
// in their WebSocket attachment so it survives hibernation.

import { DurableObject } from "cloudflare:workers";
import { Lobby, MAX_MESSAGE_BYTES } from "./core.js";
import { History } from "./history.js";
import { ADMIN_PAGE } from "./admin-page.js";

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname === "/health") return new Response("ok");
    if (url.pathname === "/admin") return new Response(ADMIN_PAGE, { headers: { "content-type": "text/html; charset=utf-8" } });
    if (url.pathname.startsWith("/admin/")) {
      if (!env.ADMIN_TOKEN || !(await sameSecret(request.headers.get("Authorization") ?? "", "Bearer " + env.ADMIN_TOKEN))) {
        return new Response("Unauthorized", { status: 401 });
      }
      return env.LOBBY.get(env.LOBBY.idFromName("global")).fetch(request);
    }
    if (url.pathname !== "/ws") return new Response("Not found", { status: 404 });
    if (request.headers.get("Upgrade") !== "websocket") return new Response("Expected a WebSocket", { status: 426 });
    const stub = env.LOBBY.get(env.LOBBY.idFromName("global"));
    return stub.fetch(request);
  },
};

/** Constant-time comparison of two strings (via their hashes). */
async function sameSecret(a, b) {
  const enc = new TextEncoder();
  const [ha, hb] = await Promise.all([crypto.subtle.digest("SHA-256", enc.encode(a)), crypto.subtle.digest("SHA-256", enc.encode(b))]);
  const x = new Uint8Array(ha);
  const y = new Uint8Array(hb);
  let diff = 0;
  for (let i = 0; i < x.length; i++) diff |= x[i] ^ y[i];
  return diff === 0;
}

const json = (obj, status = 200) => new Response(JSON.stringify(obj, null, 2), { status, headers: { "content-type": "application/json", "cache-control":"no-store" } });

export class LobbyObject extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    const config = {
      allowedFingerprints: (env.ALLOWED_FINGERPRINTS ?? "")
        .split(",")
        .map((s) => s.trim())
        .filter(Boolean),
      allowEditor: env.ALLOW_EDITOR === "true",
    };
    this.history = new History(ctx.storage.sql);
    const adapter = {
      seen: (...args) => this.history.seen(...args),
      chat: (line,room) => {
        this.history.chat(line,room);
        if (!this.scheduled && Date.now() >= (this.nextAlarmCheck || 0)) {
          this.scheduled=true;
          ctx.waitUntil(this.scheduleCleanup().finally(()=>{this.scheduled=false}));
        }
      },
      sessions: () => ctx.getWebSockets().map((socket) => ({ socket, data: socket.deserializeAttachment() })),
      save: (socket, data) => socket.serializeAttachment(data),
      send: (socket, obj) => {
        try {
          socket.send(JSON.stringify(obj));
        } catch {
          // Connection already closing.
        }
      },
      load: async (key) => (await ctx.storage.get(key)) ?? null,
      store: async (key, value) => {
        if (key.startsWith("report:")) this.history.report(key,value);
        await ctx.storage.put(key,value);
      },
      close: (socket, code, reason) => {
        try {
          socket.close(code, reason);
        } catch {
          // Already closed.
        }
      },
    };
    this.lobby = new Lobby(adapter, config);
    // Answer keep-alive pings without waking the object.
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair('{"t":"ping"}', '{"t":"pong"}'));
  }

  async scheduleCleanup() {
    if (!(await this.ctx.storage.getAlarm())) await this.ctx.storage.setAlarm(Date.now()+86400000);
    this.nextAlarmCheck=Date.now()+3600000;
  }
  async alarm() {
    this.history.prune(Date.now());
    if(this.history.run("SELECT 1 FROM messages LIMIT 1").length) await this.scheduleCleanup();
  }
  // Page through pre-upgrade records on admin login. New records are indexed as written.
  async importPage() {
    const db=this.ctx.storage;
    const cursor=(await db.get("moderation:cursor")) || {index:0,started:Date.now()};
    const prefix=["stats:","report:","ban:"][cursor.index];
    if(!prefix)return json({done:true});
    const entries=await db.list({prefix,limit:100,...(cursor.last?{startAfter:cursor.last}:{})});
    for (const [k,v] of entries) {
      if(prefix==="stats:")this.history.seen(k.slice(6),v.name,cursor.started);
      if(prefix==="report:")this.history.report(k,v);
      if(prefix==="ban:")this.history.sanction(k.slice(4),v);
      cursor.last=k;
    }
    if(entries.size<100){cursor.index++;delete cursor.last}
    await db.put("moderation:cursor",cursor);
    return json({done:cursor.index===3});
  }

  async fetch(request) {
    const url = new URL(request.url);
    if (url.pathname.startsWith("/admin/")) return this.admin(request, url);
    const pair = new WebSocketPair();
    const [client, server] = Object.values(pair);
    this.ctx.acceptWebSocket(server);
    // The IP is kept only in this connection's memory for the per-IP connection limit.
    const ip = request.headers.get("CF-Connecting-IP") ?? "unknown";
    this.lobby.open(server, ip, Date.now());
    return new Response(null, { status: 101, webSocket: client });
  }

  /** Moderation API (the Worker already checked the admin token). */
  async admin(request, url) {
    const body = request.method === "POST" ? await request.json().catch(() => ({})) : {};
    const pid = typeof body.pid === "string" && /^[a-f0-9]{16}$/.test(body.pid) ? body.pid : null;
    const offset=Number.isSafeInteger(body.offset)&&body.offset>=0?body.offset:0;
    switch (url.pathname) {
      case "/admin/import": return this.importPage();
      case "/admin/search":return json(this.history.search(String(body.q||"").trim().slice(0,64),offset));
      case "/admin/profile":
        if(!pid || !["messages","reports","names","bans"].includes(body.section))return json({error:"Invalid profile"},400);
        return json(this.history.profile(pid,body.section,offset,Date.now()));
      case "/admin/reports": {
        const reports = await this.ctx.storage.list({ prefix: "report:", reverse: true, limit: 200 });
        return json([...reports].map(([key, value]) => ({ key, ...value })));
      }
      case "/admin/reports/delete":
        if (typeof body.key !== "string" || !body.key.startsWith("report:")) return json({ error: "key needed" }, 400);
        this.history.run("UPDATE cases_log SET dismissed=1 WHERE k=?",body.key);
        await this.ctx.storage.delete(body.key);
        return json({ ok: true });
      case "/admin/bans": {
        const bans = await this.ctx.storage.list({ prefix: "ban:" });
        return json([...bans].filter(([,v])=>!v.until||v.until>Date.now()).map(([key, value]) => ({ pid: key.slice(4), name:this.history.name(key.slice(4)), ...value })));
      }
      case "/admin/ban": {
        if (!pid) return json({ error: "pid needed" }, 400);
        const hours = Number(body.hours) > 0 ? Number(body.hours) : 0;
        const ban = { until: hours ? Date.now() + hours * 3600_000 : 0, reason: String(body.reason ?? "").slice(0, 200), at: Date.now() };
        this.history.sanction(pid,ban);
        await this.ctx.storage.put("ban:" + pid, ban);
        for (const socket of this.ctx.getWebSockets()) {
          const data = socket.deserializeAttachment();
          if (data?.pid === pid) {
            this.lobby.closed(socket, data);
            socket.close(1008, "banned");
          }
        }
        return json({ ok: true, ban });
      }
      case "/admin/unban":
        if (!pid) return json({ error: "pid needed" }, 400);
        if(!await this.ctx.storage.get("ban:"+pid))return json({error:"Ban not found"},404);
        this.history.sanction(pid,{at:Date.now()},"Unban");
        await this.ctx.storage.delete("ban:" + pid);
        return json({ ok: true });
      default:
        return json({ error: "not found" }, 404);
    }
  }

  async webSocketMessage(socket, message) {
    const raw = typeof message === "string" ? message : message.byteLength <= MAX_MESSAGE_BYTES ? new TextDecoder().decode(message) : null;
    const data = socket.deserializeAttachment();
    if (!data) return socket.close(1011, "Session lost");
    await this.lobby.message(socket, data, raw, Date.now());
  }

  async webSocketClose(socket) {
    this.lobby.closed(socket, socket.deserializeAttachment());
  }

  async webSocketError(socket) {
    this.lobby.closed(socket, socket.deserializeAttachment());
  }
}
