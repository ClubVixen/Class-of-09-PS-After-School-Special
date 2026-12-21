// Lobby logic, kept free of Cloudflare APIs so it can be tested with plain Node.
//
// Every connected player is a "session". A session's state lives in `session.data` and is
// saved after each change (in the Durable Object it is the WebSocket's attachment, so it
// survives hibernation). A hosted room lives inside its host's session: when the host's
// connection closes, the room disappears with it.
//
// The lobby never sees match traffic and never sends anyone's IP address. The relay join code
// is only handed to a player who picked the room and passed its password check.

import { checkName, checkTitle, checkJoinCode, cleanText, containsBlockedWord } from "./text.js";

export const PROTOCOL_VERSION = 2;
export const MAX_MESSAGE_BYTES = 1024;
export const MAX_SESSIONS_PER_IP = 4;
export const MAX_ROOMS = 200;
export const ROOM_MAX_PLAYERS = 6;
export const ROOM_MAX_WATCHERS = 7;
export const STRIKES_BEFORE_CLOSE = 5;
export const CHAT_MAX_CHARS = 200;
export const HISTORY_LINES = 100;
export const GLOBAL_CHANNEL = "global";
export const RESULT_WINDOW_MS = 120_000;
export const REPORT_LINES = 20;
export const MAX_BLOCKS = 40;
export const MAX_ROOM_LIST = 20;
export const CHAT_FLOOD_MUTE_MS = 60_000;

// Token buckets: capacity, refill per second.
export const LIMITS = {
  any: { capacity: 10, perSecond: 5 },
  host: { capacity: 3, perSecond: 3 / 60 },
  join: { capacity: 10, perSecond: 10 / 60 },
  chat: { capacity: 5, perSecond: 1 },
  report: { capacity: 3, perSecond: 3 / 3600 },
  profile: { capacity: 10, perSecond: 1 },
  result: { capacity: 4, perSecond: 4 / 60 },
  look: { capacity: 6, perSecond: 6 / 60 },
};

/** Profile icons are names from the game's built-in list ("nicole", "block-teal"...). */
export function cleanIcon(v) {
  return typeof v === "string" && /^[a-z0-9-]{1,32}$/.test(v) ? v : "";
}

/** Play background (an id like icons) and block color scheme (a small number). */
export function cleanBlocks(v) {
  return Number.isInteger(v) && v >= 0 && v <= 15 ? v : 0;
}

/** Spend one token from a bucket stored in `buckets[name]`. Returns false when empty. */
export function takeToken(buckets, name, now) {
  const limit = LIMITS[name];
  const b = buckets[name] ?? { tokens: limit.capacity, at: now };
  const refilled = Math.min(limit.capacity, b.tokens + ((now - b.at) / 1000) * limit.perSecond);
  if (refilled < 1) {
    buckets[name] = { tokens: refilled, at: now };
    return false;
  }
  buckets[name] = { tokens: refilled - 1, at: now };
  return true;
}

function randomId(bytes = 6) {
  const a = new Uint8Array(bytes);
  crypto.getRandomValues(a);
  return [...a].map((x) => x.toString(16).padStart(2, "0")).join("");
}

export async function sha256Hex(text) {
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text));
  return [...new Uint8Array(digest)].map((x) => x.toString(16).padStart(2, "0")).join("");
}

/**
 * config: { allowedFingerprints: string[] (empty = accept any, setup mode), allowEditor: boolean }
 * adapter: {
 *   sessions(): [{ socket, data }]   all open connections
 *   save(socket, data)                persist a session's data
 *   send(socket, object)              send one JSON message
 *   close(socket, code, reason)       close a connection
 *   load(key) / store(key, value)     async durable storage (bans, reports)
 * }
 */
export class Lobby {
  constructor(adapter, config) {
    this.adapter = adapter;
    this.config = config;
    // Recent chat per room (and the global channel), kept in memory only (lost if the server sleeps; that's fine).
    this.history = new Map();
    // Match results waiting for the other player's matching report, per room.
    this.pendingResults = new Map();
  }

  /** New connection. Returns false (and closes it) when this IP has too many open. */
  open(socket, ip, now) {
    const sameIp = this.adapter.sessions().filter((s) => s.socket !== socket && s.data?.ip === ip).length;
    if (sameIp >= MAX_SESSIONS_PER_IP) {
      this.adapter.close(socket, 1008, "Too many connections");
      return false;
    }
    const data = { ip, id: randomId(), name: null, strikes: 0, buckets: {}, room: null, inRoom: null, blocked: [], mutedUntil: 0, connectedAt: now };
    this.adapter.save(socket, data);
    return true;
  }

  async message(socket, data, raw, now) {
    if (typeof raw !== "string" || raw.length > MAX_MESSAGE_BYTES) return this.strike(socket, data, "bad_message", "Message too large.");
    if (!takeToken(data.buckets, "any", now)) return this.strike(socket, data, "slow_down", "Too many messages. Slow down.");
    let msg;
    try {
      msg = JSON.parse(raw);
    } catch {
      return this.strike(socket, data, "bad_message", "Message could not be read.");
    }
    if (!msg || typeof msg !== "object" || typeof msg.t !== "string") return this.strike(socket, data, "bad_message", "Message could not be read.");

    if (msg.t === "ping") {
      this.adapter.save(socket, data);
      return this.adapter.send(socket, { t: "pong" });
    }
    if (msg.t === "hello") return this.hello(socket, data, msg, now);
    if (!data.name) return this.strike(socket, data, "not_ready", "Say hello first.");

    switch (msg.t) {
      case "list":
        this.adapter.save(socket, data);
        return this.adapter.send(socket, { t: "rooms", rooms: this.roomList() });
      case "host":
        return this.host(socket, data, msg, now);
      case "update":
        return this.update(socket, data, msg);
      case "unhost":
        return this.unhost(socket, data);
      case "join":
        return this.join(socket, data, msg, now, false);
      case "watch":
        return this.join(socket, data, msg, now, true);
      case "leave":
        return this.leave(socket, data);
      case "chat":
        return this.chat(socket, data, msg, now);
      case "block":
        return this.block(socket, data, msg, true);
      case "unblock":
        return this.block(socket, data, msg, false);
      case "report":
        return this.report(socket, data, msg, now);
      case "mute":
        return this.hostAction(socket, data, msg, "mute");
      case "kick":
        return this.hostAction(socket, data, msg, "kick");
      case "profile":
        return this.profile(socket, data, msg, now);
      case "result":
        return this.result(socket, data, msg, now);
      case "look":
        return this.look(socket, data, msg, now);
      default:
        return this.strike(socket, data, "bad_message", "Unknown message.");
    }
  }

  /** A connection closed. Its room (if any) disappears with it. */
  closed(socket, data) {
    if (!data) return;
    if (data.room) {
      this.closeRoom(data.room.id, socket);
      this.broadcastRooms(socket);
    } else if (data.inRoom && data.name) {
      this.systemLine(data.inRoom, data.name + " left.", socket);
      if (data.watching) this.broadcastRooms(socket);
    }
  }

  // ------------------------------------------------------------------ handlers

  async hello(socket, data, msg, now) {
    if (msg.v !== PROTOCOL_VERSION) return this.fail(socket, data, "update_required", "Please update the game to play online.", true);
    if (typeof msg.fp !== "string" || msg.fp.length > 64 || !this.fingerprintAllowed(msg.fp)) {
      return this.fail(socket, data, "update_required", "Online play needs the latest standard version of the game with no mods.", true);
    }
    if (typeof msg.key !== "string" || !/^[a-f0-9]{32,64}$/.test(msg.key)) return this.fail(socket, data, "bad_key", "Player key is invalid.", true);
    const name = checkName(msg.name);
    if (!name.ok) return this.fail(socket, data, "bad_name", name.error, false);
    data.name = name.value;
    data.keyHash = await sha256Hex("c09-player:" + msg.key);
    // Public player id: part of a one-way hash of the private key. Used for block, report and ban.
    data.pid = data.keyHash.slice(0, 16);
    data.fp = msg.fp;
    data.icon = cleanIcon(msg.icon);
    data.bg = cleanIcon(msg.bg);
    data.blocks = cleanBlocks(msg.blocks);
    const ban = this.adapter.load ? await this.adapter.load("ban:" + data.pid) : null;
    if (ban && (!ban.until || ban.until > now)) {
      const until = ban.until ? " until " + new Date(ban.until).toISOString().slice(0, 16).replace("T", " ") + " UTC" : "";
      return this.fail(socket, data, "banned", "You're banned from online play" + until + ".", true);
    }
    const stats = await this.loadStats(data.pid);
    if (stats.name) this.adapter.seen?.(data.pid, stats.name, 0);
    this.adapter.seen?.(data.pid, data.name, now);
    if (stats.name !== data.name || (stats.icon ?? "") !== data.icon) {
      stats.name = data.name;
      stats.icon = data.icon;
      if (!stats.since) stats.since = now;
      await this.saveStats(data.pid, stats);
    }
    this.adapter.save(socket, data);
    this.adapter.send(socket, { t: "welcome", id: data.id, name: data.name, pid: data.pid, wins: stats.wins, losses: stats.losses, draws: stats.draws, icon: data.icon, looks: true });
    this.adapter.send(socket, { t: "rooms", rooms: this.roomList() });
    this.adapter.send(socket, { t: "history", ch: GLOBAL_CHANNEL, lines: this.visibleLines(GLOBAL_CHANNEL, data) });
  }

  async host(socket, data, msg, now) {
    if (!takeToken(data.buckets, "host", now)) return this.fail(socket, data, "slow_down", "You're creating rooms too fast. Wait a minute.");
    if (this.adapter.sessions().filter((s) => s.data?.room).length >= MAX_ROOMS) return this.fail(socket, data, "lobby_full", "The lobby is full right now. Try again soon.");
    const title = checkTitle(msg.title);
    if (!title.ok) return this.fail(socket, data, "bad_title", title.error);
    // A CPU test room plays on the host's own PC: it's listed so others can see it, but has no join code.
    const demo = msg.demo === true;
    if (!demo && !checkJoinCode(msg.code)) return this.fail(socket, data, "bad_code", "The room couldn't be created. Try again.");
    const mode = msg.mode === "tournament" ? "tournament" : "casual";
    const password = typeof msg.password === "string" ? msg.password : "";
    if (password.length > 32) return this.fail(socket, data, "bad_password", "Passwords can be up to 32 characters.");
    const id = randomId();
    const rules = cleanRules(msg.rules);
    data.room = {
      id,
      title: title.value,
      mode,
      locked: password.length > 0,
      passHash: password.length > 0 ? await sha256Hex(id + ":" + password) : null,
      code: demo ? "" : msg.code,
      demo,
      // People in the room, the host included.
      players: demo ? 0 : 1,
      inMatch: false,
      createdAt: now,
      muted: [],
      kicked: [],
      rules,
    };
    if (data.inRoom) this.leave(socket, data, true);
    data.inRoom = id;
    this.history.set(id, []);
    this.adapter.save(socket, data);
    this.adapter.send(socket, { t: "hosted", room: id });
    this.broadcastRooms();
  }

  update(socket, data, msg) {
    if (!data.room) return this.fail(socket, data, "no_room", "You aren't hosting a room.");
    if (msg.rules && typeof msg.rules === "object") data.room.rules = cleanRules(msg.rules);
    const least = data.room.demo ? 0 : 1;
    const players = Number.isInteger(msg.players) ? Math.max(least, Math.min(roomMax(data.room), msg.players)) : data.room.players;
    data.room.players = players;
    data.room.inMatch = msg.inMatch === true;
    this.adapter.save(socket, data);
    this.broadcastRooms();
  }

  unhost(socket, data) {
    if (!data.room) return;
    this.closeRoom(data.room.id, socket);
    data.room = null;
    data.inRoom = null;
    this.adapter.save(socket, data);
    this.broadcastRooms();
  }

  /** Join a room as a player, or (watch = true) as a spectator. */
  async join(socket, data, msg, now, watch) {
    if (!takeToken(data.buckets, "join", now)) return this.fail(socket, data, "slow_down", "Too many join attempts. Wait a minute.");
    const host = this.adapter.sessions().find((s) => s.data?.room && s.data.room.id === msg.room);
    if (!host) return this.fail(socket, data, "room_gone", "That room is gone.");
    if (host.socket === socket) return this.fail(socket, data, "own_room", "That's your own room.");
    const room = host.data.room;
    if (room.demo) return this.fail(socket, data, "cpu_room", "That's a CPU test room. It plays on the host's PC, so there's no seat to join or watch.");
    if ((host.data.blocked ?? []).includes(data.pid) || (room.kicked ?? []).includes(data.pid)) return this.fail(socket, data, "not_allowed", "You can't join that room.");
    if (watch) {
      if (room.rules && room.rules.watchers === false) return this.fail(socket, data, "no_watchers", "This room doesn't allow spectators.");
      if (this.watcherCount(room.id, socket) >= ROOM_MAX_WATCHERS) return this.fail(socket, data, "watchers_full", "That room has as many spectators as it can take.");
    } else if (room.players >= roomMax(room)) {
      return this.fail(socket, data, "room_full", "That room is full. You can watch instead.");
    }
    if (room.locked) {
      const given = typeof msg.password === "string" ? msg.password.slice(0, 32) : "";
      if ((await sha256Hex(room.id + ":" + given)) !== room.passHash) {
        this.adapter.save(socket, data);
        return this.adapter.send(socket, { t: "error", code: "wrong_password", msg: "Wrong password." });
      }
    }
    if (data.inRoom && data.inRoom !== room.id) this.leave(socket, data, true);
    data.inRoom = room.id;
    data.watching = watch;
    this.adapter.save(socket, data);
    this.adapter.send(socket, { t: "joinInfo", room: room.id, code: room.code, spectate: watch });
    this.adapter.send(socket, { t: "history", ch: "room", lines: this.visibleLines(room.id, data) });
    // Everyone's looks (background, block colors) both ways, so boards draw the same on every screen.
    for (const m of this.roomMembers(room.id, socket)) {
      if (!m.data.watching) this.adapter.send(socket, this.looksOf(m.data));
      if (!watch) this.adapter.send(m.socket, this.looksOf(data));
    }
    this.systemLine(room.id, data.name + (watch ? " is watching." : " joined."));
    this.broadcastRooms();
  }

  /** Leave the room chat you're in (not your own hosted room; use unhost for that). */
  leave(socket, data, quiet = false) {
    const roomId = data.inRoom;
    if (!roomId || data.room?.id === roomId) return;
    const wasWatching = data.watching;
    data.inRoom = null;
    data.watching = false;
    this.adapter.save(socket, data);
    if (!quiet) this.systemLine(roomId, data.name + " left.", socket);
    if (wasWatching) this.broadcastRooms();
  }

  chat(socket, data, msg, now) {
    const global = msg.ch === GLOBAL_CHANNEL;
    const roomId = data.inRoom;
    const host = !global && roomId ? this.roomHost(roomId) : null;
    if (!global && !host) return this.fail(socket, data, "no_room", "You're not in a room.");
    if (data.mutedUntil > now) return this.fail(socket, data, "muted", "You're sending messages too fast. Wait a moment.");
    if (host && (host.data.room.muted ?? []).includes(data.pid)) return this.fail(socket, data, "muted", "The host muted you in this room.");
    if (!takeToken(data.buckets, "chat", now)) {
      data.mutedUntil = now + CHAT_FLOOD_MUTE_MS;
      return this.fail(socket, data, "muted", "Too many messages. You're muted for a minute.");
    }
    const text = cleanText(typeof msg.text === "string" ? msg.text.slice(0, CHAT_MAX_CHARS * 2) : "");
    if (text.length === 0) return this.adapter.save(socket, data);
    if ([...text].length > CHAT_MAX_CHARS) return this.fail(socket, data, "too_long", "Messages can be up to " + CHAT_MAX_CHARS + " characters.");
    if (containsBlockedWord(text)) return this.fail(socket, data, "filtered", "That message was blocked by the chat filter.");
    this.adapter.save(socket, data);
    if (global) {
      return this.deliver(GLOBAL_CHANNEL, { t: "chat", ch: GLOBAL_CHANNEL, from: data.name, pid: data.pid, icon: data.icon ?? "", role: "", text, system: false, at: now });
    }
    const role = host.socket === socket ? "host" : data.watching ? "watching" : "";
    this.deliver(roomId, { t: "chat", ch: "room", from: data.name, pid: data.pid, icon: data.icon ?? "", role, text, system: false, at: now });
  }

  /** Someone's public profile: name and win/loss record. */
  async profile(socket, data, msg, now) {
    if (typeof msg.pid !== "string" || !/^[a-f0-9]{16}$/.test(msg.pid)) return this.fail(socket, data, "bad_player", "Unknown player.");
    if (!takeToken(data.buckets, "profile", now)) return this.fail(socket, data, "slow_down", "Slow down a little.");
    this.adapter.save(socket, data);
    const stats = await this.loadStats(msg.pid);
    const online = this.adapter.sessions().some((s) => s.data?.pid === msg.pid);
    if (!stats.name) return this.fail(socket, data, "bad_player", "No profile for that player yet.");
    this.adapter.send(socket, { t: "profile", pid: msg.pid, name: stats.name, wins: stats.wins, losses: stats.losses, draws: stats.draws, since: stats.since ?? 0, online, icon: stats.icon ?? "" });
  }

  /** The player changed their looks: icon, play background and block colors. */
  async look(socket, data, msg, now) {
    if (!takeToken(data.buckets, "look", now)) return this.fail(socket, data, "slow_down", "You're changing your profile too fast. Wait a moment.");
    data.icon = cleanIcon(msg.icon);
    data.bg = cleanIcon(msg.bg);
    data.blocks = cleanBlocks(msg.blocks);
    this.adapter.save(socket, data);
    const stats = await this.loadStats(data.pid);
    stats.icon = data.icon;
    await this.saveStats(data.pid, stats);
    this.adapter.send(socket, { t: "look", icon: data.icon, bg: data.bg, blocks: data.blocks });
    if (data.inRoom) {
      for (const m of this.roomMembers(data.inRoom, socket)) this.adapter.send(m.socket, this.looksOf(data));
    }
    if (data.room) this.broadcastRooms();
  }

  /** What others in a room need to draw this player's board their way. */
  looksOf(d) {
    const role = d.room ? "host" : d.watching ? "watching" : "player";
    return { t: "looks", pid: d.pid, name: d.name, icon: d.icon ?? "", bg: d.bg ?? "", blocks: d.blocks ?? 0, role };
  }

  /**
   * A player reports how their match ended ("win", "loss" or "draw"). Stats only change when
   * both players of the room report matching results within two minutes, so nobody can add
   * wins on their own.
   */
  async result(socket, data, msg, now) {
    const outcome = msg.outcome;
    if (outcome !== "win" && outcome !== "loss" && outcome !== "draw") return this.strike(socket, data, "bad_message", "Unknown result.");
    if (!takeToken(data.buckets, "result", now)) return this.fail(socket, data, "slow_down", "Slow down a little.");
    const roomId = data.inRoom;
    const host = roomId ? this.roomHost(roomId) : null;
    this.adapter.save(socket, data);
    if (!host || data.watching) return;
    // Reports pair up per match (its id is the match's random seed), so a CPU match or a
    // match someone left can't pair with the next one.
    const match = Number.isInteger(msg.match) ? msg.match : 0;
    // The two reports can come from the host and a player, or (referee rooms) from two players.
    let pending = this.pendingResults.get(roomId);
    if (!pending || now - pending.at > RESULT_WINDOW_MS || pending.match !== match) pending = { at: now, match, first: null, second: null };
    const mine = { pid: data.pid, outcome };
    if (!pending.first || pending.first.pid === data.pid) pending.first = mine;
    else pending.second = mine;
    this.pendingResults.set(roomId, pending);
    if (!pending.first || !pending.second) return;
    this.pendingResults.delete(roomId);
    const a = pending.first.outcome;
    const b = pending.second.outcome;
    const agree = (a === "draw" && b === "draw") || (a === "win" && b === "loss") || (a === "loss" && b === "win");
    if (!agree || pending.first.pid === pending.second.pid) return;
    for (const side of [pending.first, pending.second]) {
      const stats = await this.loadStats(side.pid);
      if (side.outcome === "win") stats.wins++;
      else if (side.outcome === "loss") stats.losses++;
      else stats.draws++;
      await this.saveStats(side.pid, stats);
      const s = this.adapter.sessions().find((x) => x.data?.pid === side.pid);
      if (s) this.adapter.send(s.socket, { t: "stats", wins: stats.wins, losses: stats.losses, draws: stats.draws });
    }
  }

  async loadStats(pid) {
    const saved = this.adapter.load ? await this.adapter.load("stats:" + pid) : null;
    return { name: saved?.name ?? null, wins: saved?.wins ?? 0, losses: saved?.losses ?? 0, draws: saved?.draws ?? 0, since: saved?.since ?? 0, icon: saved?.icon ?? "" };
  }

  async saveStats(pid, stats) {
    if (this.adapter.store) await this.adapter.store("stats:" + pid, stats);
  }

  block(socket, data, msg, on) {
    if (typeof msg.pid !== "string" || !/^[a-f0-9]{16}$/.test(msg.pid)) return this.fail(socket, data, "bad_player", "Unknown player.");
    const list = (data.blocked ?? []).filter((p) => p !== msg.pid);
    if (on) {
      list.push(msg.pid);
      while (list.length > MAX_BLOCKS) list.shift();
    }
    data.blocked = list;
    this.adapter.save(socket, data);
  }

  async report(socket, data, msg, now) {
    if (typeof msg.pid !== "string" || !/^[a-f0-9]{16}$/.test(msg.pid)) return this.fail(socket, data, "bad_player", "Unknown player.");
    if (!takeToken(data.buckets, "report", now)) return this.fail(socket, data, "slow_down", "You've sent a lot of reports. Try again later.");
    const roomId = data.inRoom;
    const host = roomId ? this.roomHost(roomId) : null;
    const target = this.adapter.sessions().find((s) => s.data?.pid === msg.pid);
    const record = {
      at: now,
      reporter: { pid: data.pid, name: data.name },
      target: { pid: msg.pid, name: target?.data?.name ?? null },
      room: msg.ch === GLOBAL_CHANNEL ? "Global" : host ? host.data.room.title : null,
      reason: cleanText(typeof msg.text === "string" ? msg.text : "").slice(0, CHAT_MAX_CHARS),
      lines: msg.ch === GLOBAL_CHANNEL ? (this.history.get(GLOBAL_CHANNEL) ?? []).slice(-REPORT_LINES) : roomId ? (this.history.get(roomId) ?? []).slice(-REPORT_LINES) : [],
    };
    this.adapter.save(socket, data);
    if (this.adapter.store) await this.adapter.store("report:" + now + ":" + randomId(3), record);
    this.adapter.send(socket, { t: "reported", msg: "Thanks. Your report was sent to the moderators." });
  }

  /** Room host only: mute someone in this room's chat, or kick them from the room. */
  hostAction(socket, data, msg, action) {
    if (!data.room) return this.fail(socket, data, "not_host", "Only the room's host can do that.");
    if (typeof msg.pid !== "string" || !/^[a-f0-9]{16}$/.test(msg.pid) || msg.pid === data.pid) return this.fail(socket, data, "bad_player", "Unknown player.");
    const room = data.room;
    const list = action === "mute" ? (room.muted ??= []) : (room.kicked ??= []);
    if (!list.includes(msg.pid)) list.push(msg.pid);
    while (list.length > MAX_ROOM_LIST) list.shift();
    this.adapter.save(socket, data);
    const target = this.adapter.sessions().find((s) => s.data?.pid === msg.pid && s.data.inRoom === room.id);
    if (!target) return;
    if (action === "kick") {
      target.data.inRoom = null;
      this.adapter.save(target.socket, target.data);
      this.adapter.send(target.socket, { t: "kicked", msg: "The host removed you from the room." });
      this.systemLine(room.id, target.data.name + " was removed by the host.");
    } else {
      this.systemLine(room.id, target.data.name + " was muted by the host.");
    }
  }

  // ------------------------------------------------------------------ chat helpers

  watcherCount(roomId, exclude) {
    return this.adapter.sessions().filter((s) => s.socket !== exclude && s.data?.inRoom === roomId && s.data.watching).length;
  }

  roomHost(roomId) {
    return this.adapter.sessions().find((s) => s.data?.room && s.data.room.id === roomId) ?? null;
  }

  roomMembers(roomId, exclude) {
    if (roomId === GLOBAL_CHANNEL) return this.adapter.sessions().filter((s) => s.socket !== exclude && s.data?.name);
    return this.adapter.sessions().filter((s) => s.socket !== exclude && s.data?.inRoom === roomId);
  }

  /** History without lines from players this person blocked. */
  visibleLines(roomId, data) {
    const blocked = data.blocked ?? [];
    return (this.history.get(roomId) ?? []).filter((l) => !blocked.includes(l.pid));
  }

  /** Store a line and send it to everyone in the room who hasn't blocked its sender. */
  deliver(roomId, line, exclude) {
    if (line.pid) this.adapter.chat?.(line, roomId === GLOBAL_CHANNEL ? "Global" : this.roomHost(roomId)?.data.room.title || "Room");
    const lines = this.history.get(roomId) ?? [];
    lines.push(line);
    while (lines.length > HISTORY_LINES) lines.shift();
    this.history.set(roomId, lines);
    for (const m of this.roomMembers(roomId, exclude)) {
      if (line.pid && (m.data.blocked ?? []).includes(line.pid)) continue;
      this.adapter.send(m.socket, line);
    }
  }

  systemLine(roomId, text, exclude) {
    this.deliver(roomId, { t: "chat", ch: "room", from: "", pid: "", role: "", text, system: true, at: Date.now() }, exclude);
  }

  /** The host closed the room: everyone in it is told, and its chat is forgotten. */
  closeRoom(roomId, hostSocket) {
    for (const m of this.roomMembers(roomId, hostSocket)) {
      m.data.inRoom = null;
      this.adapter.save(m.socket, m.data);
      this.adapter.send(m.socket, { t: "roomClosed", msg: "The host closed the room." });
    }
    this.history.delete(roomId);
    this.pendingResults.delete(roomId);
  }

  // ------------------------------------------------------------------ helpers

  fingerprintAllowed(fp) {
    if (this.config.allowEditor && fp.startsWith("EDITOR-")) return true;
    const list = this.config.allowedFingerprints;
    return list.length === 0 || list.includes(fp);
  }

  /** Public room list. Never includes join codes, password hashes or anything about IPs. */
  roomList(exclude) {
    return this.adapter
      .sessions()
      .filter((s) => s.socket !== exclude && s.data?.room && s.data.name)
      .map((s) => ({
        id: s.data.room.id,
        title: s.data.room.title,
        host: s.data.name,
        hostIcon: s.data.icon ?? "",
        demo: s.data.room.demo === true,
        mode: s.data.room.mode,
        locked: s.data.room.locked,
        players: s.data.room.players,
        max: roomMax(s.data.room),
        inMatch: s.data.room.inMatch,
        watchers: this.watcherCount(s.data.room.id),
        rules: s.data.room.rules ?? cleanRules(null),
      }))
      .sort((a, b) => Number(a.players >= a.max) - Number(b.players >= b.max) || a.title.localeCompare(b.title));
  }

  broadcastRooms(except) {
    const msg = { t: "rooms", rooms: this.roomList(except) };
    for (const s of this.adapter.sessions()) {
      if (s.socket !== except && s.data?.name) this.adapter.send(s.socket, msg);
    }
  }

  fail(socket, data, code, text, closeAfter = false) {
    this.adapter.save(socket, data);
    this.adapter.send(socket, { t: "error", code, msg: text });
    if (closeAfter) this.adapter.close(socket, 1008, code);
  }

  strike(socket, data, code, text) {
    data.strikes = (data.strikes ?? 0) + 1;
    this.adapter.save(socket, data);
    this.adapter.send(socket, { t: "error", code, msg: text });
    if (data.strikes >= STRIKES_BEFORE_CLOSE) this.adapter.close(socket, 1008, "Too many bad messages");
  }
}

/** Room rules the host picks. Anything unknown falls back to the default. */
/** Most people a room takes, host included. */
export function roomMax(room) {
  const m = room?.rules?.maxPlayers;
  return Number.isInteger(m) && m >= 2 && m <= ROOM_MAX_PLAYERS ? m : ROOM_MAX_PLAYERS;
}

export function cleanRules(r) {
  const o = r && typeof r === "object" ? r : {};
  const int = (v, lo, hi, d) => (Number.isInteger(v) && v >= lo && v <= hi ? v : d);
  return {
    bestOf: [1, 3, 5, 7].includes(o.bestOf) ? o.bestOf : 1,
    speed: int(o.speed, 1, 20, 1),
    watchers: o.watchers !== false,
    rematch: o.rematch !== false,
    // People in the room, host included. The host picks who plays; the rest watch.
    maxPlayers: int(o.maxPlayers, 2, ROOM_MAX_PLAYERS, ROOM_MAX_PLAYERS),
  };
}
