// 누구구구: 게임 규칙과 방 관리. Node 서버(server.js)와 Cloudflare Worker(worker.js)가 함께 쓴다.
// 규칙: 한 명은 총을 든 건물 경비, 나머지는 한 팀인 비둘기. 비둘기는 NPC 사이에 숨어 제한시간을 버티면 이기고,
// 경비는 그 안에 사람 비둘기를 전부 잡아야 이긴다. 비둘기끼리는 서로를 알아볼 수 있다.
// 접속 하나는 { readyState, send() } 를 가진 소켓으로 다룬다 (ws 와 Workers WebSocket 모두 이 모양이다).
import { MAP, BIRD, ATK, HUNTER, collide, angDiff, pickTarget, rayWorld, raySphere } from './public/shared.js';

const TICK = 1 / 15;
const MAX_PLAYERS = 10;
const MAPS = ['rooftop'];
const NPC_COUNT = 36;
const ROUND_TIMES = [60, 180, 300];   // 방을 만들 때 고르는 제한시간(초)
const COUNTDOWN = 6;
const LIVES = 3;            // 진짜 비둘기를 잘못 덮칠 수 있는 횟수
const HUNGER_SECONDS = (typeof process !== 'undefined' && +process.env.HUNGER_SECONDS) || 75;   // 배가 가득 찬 상태에서 바닥까지 걸리는 시간  // 가득 찬 배가 비는 데 걸리는 시간
const EAT_GAIN = 20;
const MAX_GUARDS = 3;
const PROTO = 2;               // 주고받는 형식이 바뀌면 올린다. 열어 둔 옛 화면은 이 번호를 보고 새로고침한다
const RESULT_SECONDS = 60;    // 결과 화면에 머무는 시간. 방장이 재경기를 누르면 바로 다음 판으로 간다
const RUN_HUNGER = 1.5;       // 빨리 걷는 동안 배고픔이 줄어드는 배수
const AMMO_PER_PIGEON = 3;    // 경비의 총알 수 = 플레이어 비둘기 수 × 3
const HITS_TO_CATCH = 2;     // 사람 비둘기가 잡히기까지 맞아야 하는 횟수
const START_FULL = 70;
const MAX_CRUMBS = 18;          // 옥상에 동시에 놓일 수 있는 식빵 수
const CRUMB_CLUSTER = 3;        // 한 번에 떨어지는 식빵 수
const CRUMB_EVERY = [9, 14];    // 식빵이 떨어지는 간격(초)

const rand = (a, b) => a + Math.random() * (b - a);
const r2 = (v) => Math.round(v * 100) / 100;
const clamp01 = (v) => Math.max(0, Math.min(1, v));
const TAU = Math.PI * 2;

// ---------- 방 ----------
const rooms = new Map();
let nextPid = 1;
const FAKE_WS = { readyState: 0, send() {} };
const BOT_NAMES = ['봇 구구', '봇 모이', '봇 깃털', '봇 부리', '봇 날개', '봇 콩알', '봇 옥상', '봇 빵순', '봇 둥지'];

function send(ws, o) { if (ws.readyState === 1) ws.send(JSON.stringify(o)); }
function bcast(room, o) {
  const s = JSON.stringify(o);
  for (const p of room.players.values()) if (p.ws.readyState === 1) p.ws.send(s);
}
function humans(room) { return [...room.players.values()].filter((p) => !p.bot); }
function removeBots(room) { for (const p of [...room.players.values()]) if (p.bot) room.players.delete(p.id); }
function guards(room) { return [...room.players.values()].filter((p) => p.role === 'guard' && p.hu); }
const guardRows = (room) => guards(room).map((g) => [g.id, r2(g.hu.x), r2(g.hu.z), r2(g.hu.yaw), r2(g.hu.pitch)]);
function alive(room) { return [...room.players.values()].filter((p) => p.role === 'pigeon' && p.alive); }
function lobbyMsg(room) {
  return {
    t: 'lobby', code: room.code, phase: room.phase, host: room.hostId, max: room.max, title: room.title, map: room.map, time: room.roundTime, guards: room.guards || 1, bots: Math.max(0, Math.min(room.bots || 0, room.max - humans(room).length)),
    players: humans(room).map((p) => ({ id: p.id, name: p.name })),
  };
}
function newCode() {
  // 방 고유번호(입장번호): 6자리 숫자
  let c;
  do { c = String((Math.random() * 900000 + 100000) | 0); } while (rooms.has(c));
  return c;
}
function randPoint() {
  const lim = MAP.half - 1.2;
  return collide({ x: rand(-lim, lim), z: rand(-lim, lim) }, BIRD.r + 0.1);
}
function inRound(room) { return room.phase === 'countdown' || room.phase === 'playing'; }

function spawnCluster(room, cx, cz, n = CRUMB_CLUSTER) {
  const added = [];
  for (let i = 0; i < n; i++) {
    const a = rand(0, TAU), d = Math.sqrt(Math.random()) * 1.3;
    const p = collide({ x: cx + Math.sin(a) * d, z: cz + Math.cos(a) * d }, 0.1);
    const c = { id: room.crumbSeq++, x: r2(p.x), z: r2(p.z) };
    room.crumbs.set(c.id, c);
    added.push([c.id, c.x, c.z]);
  }
  room.events.push({ e: 'ca', c: added });
}

function roundMsg(room, p) {
  const me = p.birdId ? room.birds.get(p.birdId) : null;
  return {
    t: 'round', role: p.role, birdId: p.birdId || 0,
    // id 순으로 정렬: 목록 순서로 사람과 NPC 를 구분할 수 없게
    birds: [...room.birds.values()].sort((a, b) => a.id - b.id).map((b) => [b.id, r2(b.x), r2(b.z), r2(b.h), b.v]),
    crumbs: [...room.crumbs.values()].map((c) => [c.id, c.x, c.z]),
    you: me ? { x: me.x, z: me.z, h: me.h } : null,
    cd: room.phase === 'countdown' ? room.cd : 0,
    time: room.time, full: p.full, lives: p.lives, total: room.total,
    gs: guardRows(room), hu: (guardRows(room)[0] || [0, 0, 0, 0, 0]).slice(1), guardName: (guards(room)[0] || {}).name || '', ammo: room.ammo,
    guards: guards(room).map((g) => [g.id, g.name]),
    // 같은 편 비둘기는 서로 알아본다 (경비와 관전자에게는 보내지 않는다)
    mates: p.role === 'pigeon' ? [...room.players.values()].filter((q) => q.role === 'pigeon' && q !== p).map((q) => [q.birdId, q.name]) : [],
  };
}

function startRound(room, nBots = 0, want = 'random') {
  removeBots(room);
  nBots = Math.max(0, Math.min(room.max - room.players.size, nBots | 0));
  for (let i = 0; i < nBots; i++) {
    const p = { id: nextPid++, ws: FAKE_WS, room, bot: true, name: BOT_NAMES[i % BOT_NAMES.length] };
    room.players.set(p.id, p);
  }
  const ps = [...room.players.values()];
  for (const p of ps) { p.specSent = null; p.whoSent = null; p.hits = 0; }
  if (ps.length < 2) { removeBots(room); return; }
  room.birds = new Map();
  room.crumbs = new Map();
  room.crumbSeq = 1;
  room.events = [];
  // 경비 뽑기: 방에서 정한 수만큼 무작위로. 직전 판 경비는 되도록 빼고, 비둘기는 적어도 한 명 남긴다
  const host = room.players.get(room.hostId);
  const nGuards = Math.max(1, Math.min(room.guards || 1, ps.length - 1));
  const shuffled = ps.slice().sort(() => Math.random() - 0.5);
  const last = room.lastGuards || [];
  let order = [...shuffled.filter((p) => !last.includes(p.id)), ...shuffled.filter((p) => last.includes(p.id))];
  if (want === 'guard' && host) order = [host, ...order.filter((p) => p !== host)];
  else if (want === 'pigeon' && host) order = [...order.filter((p) => p !== host), host];
  const gList = order.slice(0, nGuards);
  room.lastGuards = gList.map((p) => p.id);
  const pigeons = ps.filter((p) => !gList.includes(p));
  room.total = pigeons.length;
  // 새 id 는 섞어서 부여: id 로 사람과 NPC 를 구분할 수 없게
  const ids = Array.from({ length: NPC_COUNT + pigeons.length }, (_, i) => i + 1);
  for (let i = ids.length - 1; i > 0; i--) { const j = (Math.random() * (i + 1)) | 0; [ids[i], ids[j]] = [ids[j], ids[i]]; }
  const mk = (pid, bot) => {
    const pt = randPoint();
    const b = {
      id: ids.pop(), x: pt.x, z: pt.z, h: rand(0, TAU), peck: false, peckT: 0, hopT: 0, v: (Math.random() * 6) | 0, pid,
      ai: pid && !bot ? null : { s: 'idle', t: rand(0, 3), human: !!bot, atkT: rand(14, 30) },
    };
    room.birds.set(b.id, b);
    return b;
  };
  for (const p of ps) { p.hu = null; p.hb = null; }
  gList.forEach((guard, i) => {
    Object.assign(guard, { role: 'guard', alive: true, status: 'guard', by: '', full: 100, lives: 0, catches: 0, lastShot: 0, birdId: 0 });
    guard.hu = { x: -1 + (i - (gList.length - 1) / 2) * 1.6, z: -6.6, yaw: 0, pitch: 0 };
    collide(guard.hu, HUNTER.r);
    guard.hb = guard.bot ? { shotT: Math.min(rand(9, 14), room.roundTime * 0.15), gap: (room.roundTime * 0.75) * gList.length / (pigeons.length + 3), target: 0, aim: 0, chase: 0, tx: 0, tz: 0, wt: 0 } : null;
  });
  room.ammo = pigeons.length * AMMO_PER_PIGEON * gList.length;      // 경비 한 명당 비둘기 수의 3배. 경비들이 함께 쓴다
  for (const p of pigeons) {
    Object.assign(p, { role: 'pigeon', alive: true, status: 'alive', by: '', full: START_FULL, lives: LIVES, catches: 0, lastHop: 0, lastCoo: 0, lastAtk: 0, susp: 0.12, still: 0 });
    p.birdId = mk(p.id, p.bot).id;
  }
  for (let i = 0; i < NPC_COUNT; i++) mk(0);
  room.time = room.roundTime;
  room.phase = 'countdown';
  room.cd = COUNTDOWN;
  room.crumbTimer = 5;
  room.pendingEnd = null;
  for (let i = 0; i < 4; i++) { const p = randPoint(); spawnCluster(room, p.x, p.z); }
  room.events = [];
  for (const p of ps) send(p.ws, roundMsg(room, p));
}

function endRound(room, why) {
  if (!inRound(room)) return;
  room.phase = 'result';
  // 비둘기가 한 마리라도 끝까지 버티면 비둘기 팀 승리, 전부 잡히면 경비 승리
  const ps = [...room.players.values()].filter((p) => p.role === 'pigeon' || p.role === 'guard');
  const side = alive(room).length > 0 ? 'pigeon' : 'guard';
  const winners = ps.filter((p) => p.role === side).map((p) => p.name);
  bcast(room, {
    t: 'end', why, side, winners,
    reveal: ps.map((p) => ({ name: p.name, birdId: p.birdId, status: p.status, by: p.by, catches: p.catches, bot: !!p.bot })),
  });
  room.resultTimer = setTimeout(() => {
    room.phase = 'lobby';
    removeBots(room);
    for (const p of room.players.values()) { p.role = 'none'; p.birdId = 0; }
    bcast(room, lobbyMsg(room));
  }, RESULT_SECONDS * 1000);
}

// ---------- 새 공통 동작 ----------
function turnToward(b, th, dt) {
  const d = angDiff(th, b.h), m = BIRD.turn * dt;
  b.h += Math.abs(d) < m ? d : Math.sign(d) * m;
}
function forward(b, sp, dt) {
  const ox = b.x, oz = b.z;
  b.x += Math.sin(b.h) * sp * dt;
  b.z += Math.cos(b.h) * sp * dt;
  collide(b, BIRD.r);
  return Math.hypot(b.x - ox, b.z - oz);
}
function nearestCrumb(room, b, maxD) {
  let best = null, bd = maxD;
  for (const c of room.crumbs.values()) {
    const d = Math.hypot(c.x - b.x, c.z - b.z);
    if (d < bd) { bd = d; best = c; }
  }
  return best;
}
function eat(room, b) {
  const c = nearestCrumb(room, b, 0.75);
  if (!c) return false;
  room.crumbs.delete(c.id);
  room.events.push({ e: 'cd', id: c.id });
  return true;
}
function hop(room, b) {
  b.hopT = BIRD.hopTime;
  b.peck = false;
  room.events.push({ e: 'hop', id: b.id });
}
function eliminate(room, p, status, by = '') {
  p.alive = false; p.status = status; p.by = by;
  room.birds.delete(p.birdId);
}

// 덮치기: 정면의 새 한 마리를 쫓아낸다. 사람이면 탈락시키고, 진짜 비둘기면 기회를 하나 잃는다.
function attack(room, p, b) {
  const target = pickTarget(b, room.birds.values());
  const ev = { e: 'atk', id: b.id, hit: 0, name: '', by: p.name };
  room.events.push(ev);
  b.peck = false; b.peckT = 0; b.hopT = ATK.time;
  p.susp = clamp01((p.susp || 0) + 0.4);
  p.still = 0;
  if (target) {
    ev.hit = target.id;
    const victim = target.pid && room.players.get(target.pid);
    if (victim) {
      eliminate(room, victim, 'caught', p.name);
      ev.name = victim.name;
      p.catches++;
    } else {
      room.birds.delete(target.id);
      p.lives--;
      if (p.lives <= 0) {
        eliminate(room, p, 'strikes');
        room.events.push({ e: 'away', id: b.id, name: p.name, why: 'strikes' });
      }
    }
  }
  startle(room, b.x, b.z, b.id);
}

// ---------- NPC 와 봇 ----------
function pickNext(room, b) {
  const a = b.ai;
  let r = Math.random();
  a.wantPeck = false;
  // 사람인 척하는 봇: 뜬금없이 푸드덕거리거나 멍하니 오래 서 있는 버릇이 있다
  if (a.human) {
    if (Math.random() < 0.12) { hop(room, b); a.s = 'idle'; a.t = rand(0.3, 0.8); return; }
    if (Math.random() < 0.15) { a.s = 'idle'; a.t = rand(5, 9); return; }
    r = 0.3 + r * 0.7;
  }
  if (r < 0.07) { hop(room, b); a.s = 'idle'; a.t = rand(0.6, 1.5); return; }
  if (r < 0.14) { a.s = 'peck'; a.t = BIRD.peckTime; b.peck = true; return; } // 허공 쪼기
  if (r < 0.3) { a.s = 'idle'; a.t = rand(0.4, 3.5); return; }
  let tx, tz;
  if (room.crumbs.size && r < 0.78) {
    const cs = [...room.crumbs.values()];
    let c = cs[(Math.random() * cs.length) | 0];
    const c2 = cs[(Math.random() * cs.length) | 0];
    if (Math.hypot(c2.x - b.x, c2.z - b.z) < Math.hypot(c.x - b.x, c.z - b.z)) c = c2;
    tx = c.x + rand(-0.3, 0.3); tz = c.z + rand(-0.3, 0.3);
    a.wantPeck = true;
  } else if (Math.random() < 0.5) {
    const d = rand(1, 5), th = b.h + rand(-1.6, 1.6);
    tx = b.x + Math.sin(th) * d; tz = b.z + Math.cos(th) * d;
  } else {
    const p = randPoint(); tx = p.x; tz = p.z;
  }
  const lim = MAP.half - 0.8;
  a.tx = Math.max(-lim, Math.min(lim, tx));
  a.tz = Math.max(-lim, Math.min(lim, tz));
  a.speed = Math.random() < (a.human ? 0.45 : 0.13) ? BIRD.run : BIRD.walk;
  a.s = 'walk';
  a.t = Math.hypot(a.tx - b.x, a.tz - b.z) / a.speed * 1.4 + 1;
  a.stuck = 0;
}
// ---------- 경비 ----------
function fireShot(room, guard, d) {
  const o = { x: guard.hu.x, y: HUNTER.eye, z: guard.hu.z };
  let best = rayWorld(o, d), hit = null;
  for (const b of room.birds.values()) {
    const t = raySphere(o, d, b.x, BIRD.hitY, b.z, BIRD.hitR);
    if (t >= 0 && t < best) { best = t; hit = b; }
  }
  room.ammo--;
  const end = [r2(o.x + d.x * best), r2(o.y + d.y * best), r2(o.z + d.z * best)];
  const ev = { e: 'shot', p: end, hit: 0, name: '', by: guard.name, g: guard.id };
  if (hit) {
    ev.hit = hit.id;
    const victim = hit.pid && room.players.get(hit.pid);
    if (victim) {
      ev.name = victim.name;
      victim.hits = (victim.hits || 0) + 1;
      if (victim.hits < HITS_TO_CATCH) ev.hurt = 1;      // 사람 비둘기는 한 발은 버틴다
      else { eliminate(room, victim, 'shot', guard.name); guard.catches++; }
    }
    else room.birds.delete(hit.id);
  }
  room.events.push(ev);
  startle(room, end[0], end[2], 0);
}
function botGuard(room, guard, dt) {
  const hb = guard.hb, hu = guard.hu;
  const face = (x, z) => {
    const d = angDiff(Math.atan2(x - hu.x, z - hu.z), hu.yaw), m = 3.5 * dt;
    hu.yaw += Math.abs(d) < m ? d : Math.sign(d) * m;
    return Math.abs(d);
  };
  const walk = (sp) => { hu.x += Math.sin(hu.yaw) * sp * dt; hu.z += Math.cos(hu.yaw) * sp * dt; collide(hu, HUNTER.r); };
  hb.shotT -= dt;
  if (!hb.target && hb.shotT <= 0 && room.ammo > 0) {
    // 수상한 사람일수록 표적이 될 확률이 높다. 아니면 아무 비둘기나 의심한다.
    let pick = null;
    for (const p of humans(room).sort((a, b) => (b.susp || 0) - (a.susp || 0))) {
      if (p.role === 'pigeon' && p.alive && Math.random() < 0.08 + p.susp * 0.8) { pick = room.birds.get(p.birdId); break; }
    }
    if (!pick) {
      const all = [...room.birds.values()].sort((a, b) => Math.hypot(a.x - hu.x, a.z - hu.z) - Math.hypot(b.x - hu.x, b.z - hu.z));
      pick = all[(Math.random() * Math.min(all.length, 12)) | 0];
    }
    if (pick) { hb.target = pick.id; hb.aim = rand(0.7, 1.4); hb.chase = 9; }
  }
  const tb = hb.target && room.birds.get(hb.target);
  if (hb.target && !tb) hb.target = 0;
  if (tb) {
    const dx = tb.x - hu.x, dz = tb.z - hu.z, dist = Math.hypot(dx, dz) || 0.01;
    const clear = rayWorld({ x: hu.x, y: 1.0, z: hu.z }, { x: dx / dist, y: 0, z: dz / dist }) > dist;
    const off = face(tb.x, tb.z);
    hb.chase -= dt;
    hu.pitch = Math.atan2(BIRD.hitY - HUNTER.eye, dist);
    if ((dist > 6.5 || !clear) && hb.chase > 0) { if (off < 0.8) walk(HUNTER.speed * 0.75); }
    else if (off < 0.08) {
      hb.aim -= dt;
      if (hb.aim <= 0) {
        const d = { x: dx + rand(-0.12, 0.12), y: BIRD.hitY - HUNTER.eye, z: dz + rand(-0.12, 0.12) };
        const len = Math.hypot(d.x, d.y, d.z);
        d.x /= len; d.y /= len; d.z /= len;
        fireShot(room, guard, d);
        hb.target = 0;
        hb.shotT = hb.gap * rand(0.7, 1.2);
      }
    }
    return;
  }
  hb.wt -= dt;
  if (hb.wt <= 0 || Math.hypot(hb.tx - hu.x, hb.tz - hu.z) < 1) { const p = randPoint(); hb.tx = p.x; hb.tz = p.z; hb.wt = rand(4, 9); }
  hu.pitch = -0.15;
  if (face(hb.tx, hb.tz) < 0.8) walk(HUNTER.speed * 0.45);
}

// 봇이 덮칠 상대를 고른다: 수상하게 군 사람일수록 걸리기 쉽고, 가끔은 아무 새나 의심한다.
function botChooseTarget(room, b) {
  for (const p of humans(room).sort((x, y) => y.susp - x.susp)) {
    if (p.role === 'pigeon' && p.alive && Math.random() < 0.05 + p.susp * 0.75) return p.birdId;
  }
  if (Math.random() < 0.25) {
    const near = [...room.birds.values()].filter((o) => o.id !== b.id)
      .sort((x, y) => Math.hypot(x.x - b.x, x.z - b.z) - Math.hypot(y.x - b.x, y.z - b.z)).slice(0, 10);
    if (near.length) return near[(Math.random() * near.length) | 0].id;
  }
  return 0;
}
function npcStep(room, b, dt) {
  const a = b.ai;
  if (b.hopT > 0) { b.hopT -= dt; forward(b, BIRD.hopSpeed, dt); return; }
  a.t -= dt;
  if (a.human && room.phase === 'playing' && a.s !== 'hunt' && a.s !== 'flee') {
    if (false) {   // 봇도 덮치지 않는다 (예전 규칙)
      a.atkT = rand(15, 30);
      const tid = botChooseTarget(room, b);
      if (tid) { a.s = 'hunt'; a.target = tid; a.t = 10; b.peck = false; a.again = false; }
    }
  }
  if (a.s === 'idle') {
    if (a.t <= 0) pickNext(room, b);
  } else if (a.s === 'walk') {
    const dx = a.tx - b.x, dz = a.tz - b.z, dist = Math.hypot(dx, dz);
    if (dist < 0.25 || a.t <= 0) {
      if (a.wantPeck && nearestCrumb(room, b, 0.75)) { a.s = 'peck'; a.t = BIRD.peckTime; b.peck = true; }
      else { a.s = 'idle'; a.t = rand(0.3, 2.5); }
      return;
    }
    turnToward(b, Math.atan2(dx, dz), dt);
    const moved = forward(b, a.speed, dt);
    if (moved < a.speed * dt * 0.35) { if (++a.stuck > 6) { a.s = 'idle'; a.t = rand(0.2, 1); } } else a.stuck = 0;
  } else if (a.s === 'peck') {
    if (a.t <= 0) {
      b.peck = false;
      if (Math.random() < 0.35) eat(room, b); // NPC 는 가끔만 먹어서 사람 몫을 남긴다
      if (nearestCrumb(room, b, 0.75) && Math.random() < 0.6) { a.s = 'idle'; a.t = rand(0.15, 0.6); a.again = true; }
      else { a.s = 'idle'; a.t = rand(0.3, 2); }
    }
  } else if (a.s === 'flee') {
    turnToward(b, a.th, dt);
    forward(b, BIRD.run, dt);
    if (a.t <= 0) { a.s = 'idle'; a.t = rand(0.5, 2.5); }
  } else if (a.s === 'hunt') {
    const tb = room.birds.get(a.target), me = room.players.get(b.pid);
    if (!tb || !me || a.t <= 0) { a.s = 'idle'; a.t = rand(0.5, 2); return; }
    const dx = tb.x - b.x, dz = tb.z - b.z, dist = Math.hypot(dx, dz);
    turnToward(b, Math.atan2(dx, dz), dt);
    if (dist > 0.7) forward(b, dist > 3.5 ? BIRD.run : BIRD.walk, dt);
    else if (pickTarget(b, [tb])) { attack(room, me, b); a.s = 'idle'; a.t = rand(1, 3); }
  }
  if (a.s === 'idle' && a.again && a.t <= 0) { a.again = false; a.s = 'peck'; a.t = BIRD.peckTime; b.peck = true; }
  if (Math.random() < dt / 40) room.events.push({ e: 'coo', id: b.id });
}
function startle(room, x, z, exceptId) {
  for (const b of room.birds.values()) {
    if (!b.ai || b.id === exceptId || b.ai.s === 'hunt' || (b.ai.human && Math.random() < 0.6)) continue; // 봇은 눈치가 느리다
    const dx = b.x - x, dz = b.z - z, d = Math.hypot(dx, dz);
    if (d > 5 || Math.random() < d / 7) continue;
    b.ai.s = 'flee'; b.ai.t = rand(0.7, 1.9); b.ai.again = false;
    b.ai.th = Math.atan2(dx, dz) + rand(-0.6, 0.6);
    b.peck = false;
    if (Math.random() < 0.65) { b.h = b.ai.th; hop(room, b); }
  }
}

// ---------- 틱 ----------
// 위치 전송 주기(0.2초)에 해당하는 틱 수. 이만큼에 걸쳐 목표 위치로 고르게 옮긴다.
const GLIDE_TICKS = 3;
function glide(b) {
  if (!(b.nl > 0)) return;
  b.x += (b.nx - b.x) / b.nl; b.z += (b.nz - b.z) / b.nl; b.h += angDiff(b.nh, b.h) / b.nl;
  b.nl--;
}
function settle(b) { if (b.nl > 0) { b.x = b.nx; b.z = b.nz; b.h = b.nh; b.nl = 0; } }
function glideGuard(hu) {
  if (!(hu.nl > 0)) return;
  hu.x += (hu.nx - hu.x) / hu.nl; hu.z += (hu.nz - hu.z) / hu.nl;
  hu.yaw += angDiff(hu.nyaw, hu.yaw) / hu.nl; hu.pitch += (hu.npitch - hu.pitch) / hu.nl;
  hu.nl--;
}
function settleGuard(hu) { if (hu.nl > 0) { hu.x = hu.nx; hu.z = hu.nz; hu.yaw = hu.nyaw; hu.pitch = hu.npitch; hu.nl = 0; } }

function tick(room) {
  if (!inRound(room)) return;
  const dt = TICK;
  for (const p of room.players.values()) if (!p.bot && p.role === 'pigeon' && p.alive) { const b = room.birds.get(p.birdId); if (b) glide(b); }
  for (const g of guards(room)) glideGuard(g.hu);
  if (room.phase === 'countdown') {
    room.cd -= dt;
    if (room.cd <= 0) { room.phase = 'playing'; room.events.push({ e: 'go' }); }
  }
  for (const b of [...room.birds.values()]) {
    if (!room.birds.has(b.id)) continue; // 이번 틱에 쫓겨난 새
    if (b.ai) { npcStep(room, b, dt); continue; }
    if (b.hopT > 0) b.hopT -= dt;
    if (b.peckT > 0) {
      b.peckT -= dt;
      if (b.peckT <= 0) {
        b.peck = false;
        const p = room.players.get(b.pid);
        if (eat(room, b) && p) { p.full = Math.min(100, p.full + EAT_GAIN); b.starve = false; }
      }
    }
  }
  if (room.phase === 'playing') {
    room.time -= dt;
    for (const p of alive(room)) {
      if (p.bot) continue;
      // 수상함: 오래 가만히 있으면 오르고, 평범하게 지내면 서서히 내려간다 (봇이 참고)
      p.still += dt;
      p.susp = clamp01(p.susp + (p.still > 6 ? 0.05 : -0.025) * dt);
      p.full -= ((dt * 100) / HUNGER_SECONDS) * (p.runUntil > Date.now() ? RUN_HUNGER : 1);   // 빨리 걸으면 배가 더 빨리 꺼진다
      if (p.full <= 0) {
        // 굶주림: 탈락 대신 날개를 펴고 사람처럼 걷게 된다 (먹으면 돌아온다)
        p.full = 0;
        const b = room.birds.get(p.birdId);
        if (b && !b.starve) { b.starve = true; room.events.push({ e: 'starve', id: b.id }); }
        p.susp = 1;
      }
    }
    room.crumbTimer -= dt;
    if (room.crumbTimer <= 0) {
      room.crumbTimer = rand(CRUMB_EVERY[0], CRUMB_EVERY[1]);
      if (room.crumbs.size < MAX_CRUMBS) { const p = randPoint(); spawnCluster(room, p.x, p.z); }
    }
    const gl = guards(room);
    for (const g of gl) if (g.hb) botGuard(room, g, dt);
    const left = alive(room), guard = gl.find((g) => !g.bot);
    const guardCanShoot = gl.length > 0 && room.ammo > 0;
    if (left.length === 0) room.pendingEnd = 'none';
    else if (!guardCanShoot) room.pendingEnd = 'ammo';
    else if (!left.some((p) => !p.bot) && !(guard && !guard.bot)) room.pendingEnd = 'nohuman';
    else if (room.time <= 0) room.pendingEnd = 'time';
  }
  const snap = JSON.stringify({
    t: 's',
    b: [...room.birds.values()].sort((a, b) => a.id - b.id).map((b) => [b.id, r2(b.x), r2(b.z), r2(b.h), (b.peck ? 1 : 0) | (b.starve ? 2 : 0)]),
    gs: guardRows(room), hu: (guardRows(room)[0] || [0, 0, 0, 0, 0]).slice(1), guardName: (guards(room)[0] || {}).name || '', ammo: room.ammo,
    time: Math.max(0, Math.ceil(room.time)), left: alive(room).length,
    cd: room.phase === 'countdown' ? Math.ceil(room.cd) : 0,
    ev: room.events,
  });
  room.events = [];
  // 관전자에게는 시점을 고를 수 있게 남아 있는 플레이어 명단을 보낸다 (바뀔 때만)
  const spec = JSON.stringify({ t: 'spec', list: [...room.players.values()].filter((q) => q.role === 'guard' || (q.role === 'pigeon' && q.alive)).map((q) => [q.name, q.role === 'guard' ? -q.id : q.birdId]) });
  // 참가자 현황: [번호, 이름, 상태] 상태는 g 경비, p 비둘기, x 잡힘, s 관전 (바뀔 때만 보낸다)
  const who = JSON.stringify({ t: 'who', list: [...room.players.values()].map((q) => [q.id, q.name, q.role === 'guard' ? 'g' : q.role === 'pigeon' ? (q.alive ? 'p' : 'x') : 's']) });
  for (const p of room.players.values()) {
    if (p.ws.readyState !== 1) continue;
    p.ws.send(snap);
    if (p.whoSent !== who) { p.whoSent = who; p.ws.send(who); }
    if (!(p.role === 'guard' || (p.role === 'pigeon' && p.alive)) && p.specSent !== spec) { p.specSent = spec; p.ws.send(spec); }
    if ((p.role === 'pigeon' && p.alive) || p.role === 'guard') p.ws.send(JSON.stringify({ t: 'me', hp: HITS_TO_CATCH - (p.hits || 0), full: Math.round(p.full), lives: p.lives, catches: p.catches }));
  }
  if (room.pendingEnd) { const why = room.pendingEnd; room.pendingEnd = null; endRound(room, why); }
}

// ---------- 메시지 ----------
const num = (v) => (typeof v === 'number' && Number.isFinite(v) ? v : null);

function onMessage(p, m) {
  const room = p.room;
  if (m.t === 'create' || m.t === 'join') {
    if (room) return;
    const name = String(m.name || '').trim().slice(0, 12) || '비둘기' + ((Math.random() * 90 + 10) | 0);
    let r, code;
    if (m.t === 'create') {
      // 방 만들기: 방 제목, 인원 수, 맵
      code = newCode();
      const max = Math.max(2, Math.min(MAX_PLAYERS, (m.max | 0) || MAX_PLAYERS));
      const title = String(m.title || '').trim().slice(0, 20) || name + '의 방';
      const map = MAPS.includes(m.map) ? m.map : MAPS[0];
      const roundTime = ROUND_TIMES.includes(m.time | 0) ? m.time | 0 : 180;
      // 봇 수와 방장 역할도 방을 만들 때 정해 둔다
      const bots = Math.max(0, Math.min(max - 1, m.bots === undefined ? 0 : m.bots | 0));
      const wantRole = ['guard', 'pigeon'].includes(m.role) ? m.role : 'random';
      const nGuard = Math.max(1, Math.min(MAX_GUARDS, (m.guards | 0) || 1));
      r = { code, title, max, map, roundTime, bots, wantRole, guards: nGuard, players: new Map(), hostId: 0, phase: 'lobby', birds: new Map(), crumbs: new Map(), events: [], time: 0, total: 0, ammo: 0, guardId: 0, hu: { x: 0, z: 0, yaw: 0, pitch: 0 } };
      r.timer = setInterval(() => tick(r), TICK * 1000);
      rooms.set(code, r);
    } else {
      // 방 찾기: 이미 만들어진 방의 입장번호로만 들어갈 수 있다
      code = String(m.room || '').replace(/[^0-9]/g, '').slice(0, 6);
      r = rooms.get(code);
      if (!r) { send(p.ws, { t: 'err', msg: code ? '입장번호 ' + code + ' 방을 찾을 수 없어요.' : '입장번호를 입력하세요.' }); return; }
      if (r.players.size >= r.max) { send(p.ws, { t: 'err', msg: '방이 가득 찼어요 (최대 ' + r.max + '명).' }); return; }
    }
    Object.assign(p, { name, room: r, role: 'none', birdId: 0, alive: false, full: 0, lives: 0, catches: 0 });
    r.players.set(p.id, p);
    if (!r.hostId) r.hostId = p.id;
    send(p.ws, { t: 'joined', id: p.id, code, v: PROTO });
    bcast(r, lobbyMsg(r));
    if (inRound(r)) { p.role = 'spectator'; send(p.ws, roundMsg(r, p)); }
    return;
  }
  if (!room) return;
  const now = Date.now();
  const mine = () => (inRound(room) && p.role === 'pigeon' && p.alive ? room.birds.get(p.birdId) : null);
  switch (m.t) {
    case 'name': {      // 대기실에서 닉네임 바꾸기
      const name = String(m.name || '').trim().slice(0, 12);
      if (room.phase !== 'lobby' || !name || name === p.name) break;
      p.name = name;
      bcast(room, lobbyMsg(room));
      break;
    }
    case 'again':      // 결과 화면에서 방장이 재경기를 누름: 같은 설정으로 바로 다음 판
      if (p.id === room.hostId && room.phase === 'result') {
        clearTimeout(room.resultTimer);
        room.phase = 'lobby';
        removeBots(room);
        for (const q of room.players.values()) { q.role = 'none'; q.birdId = 0; }
        if (humans(room).length + room.bots < 2) bcast(room, lobbyMsg(room));
        else startRound(room, room.bots, room.wantRole);
      }
      break;
    case 'start':
      if (p.id === room.hostId && room.phase === 'lobby') {
        const nb = Math.max(0, Math.min(9, (m.bots === undefined ? room.bots : m.bots) | 0));
        if (humans(room).length + nb < 2) send(p.ws, { t: 'err', msg: '2명 이상이어야 시작할 수 있어요. 봇을 추가해 보세요.' });
        else startRound(room, nb, m.role || room.wantRole);
      }
      break;
    case 'pos': {
      const b = mine(), x = num(m.x), z = num(m.z), h = num(m.h);
      if (!b || x === null || z === null || h === null) break;
      // 클라이언트는 위치를 1초에 5번만 보낸다. 받은 위치는 목표로 두고, 틱마다 그쪽으로 고르게 옮긴다 (glide).
      const fx = b.nl > 0 ? b.nx : b.x, fz = b.nl > 0 ? b.nz : b.z;
      const step = Math.hypot(x - fx, z - fz);
      const gap = Math.max(TICK, Math.min(0.5, (now - (p.lastPos || 0)) / 1000));
      p.lastPos = now;
      if (step > 3) break; // 순간이동 방지
      if (step > 0.01) p.still = 0;
      if (step / gap > (BIRD.walk + BIRD.run) / 2 && b.hopT <= 0) p.runUntil = now + 450;      // 빨리 걷는 중
      if (step > BIRD.walk * gap * 1.5 && b.hopT <= 0) p.susp = clamp01(p.susp + 0.06); // 뛰어다니면 눈에 띈다
      const t = { x, z }; collide(t, BIRD.r);
      b.nx = t.x; b.nz = t.z; b.nh = h; b.nl = GLIDE_TICKS;
      break;
    }
    case 'hop': {
      const b = mine();
      if (!b || now - p.lastHop < 900) break;
      p.lastHop = now; b.peckT = 0; p.susp = clamp01(p.susp + 0.06); p.still = 0;
      hop(room, b);
      break;
    }
    case 'coo': {
      const b = mine();
      if (!b || now - p.lastCoo < 1500) break;
      p.lastCoo = now;
      room.events.push({ e: 'coo', id: b.id });
      break;
    }
    case 'peck': {
      const b = mine();
      if (b) settle(b);
      if (b && !b.peck && b.hopT <= 0) { b.peck = true; b.peckT = BIRD.peckTime; p.still = 0; }
      break;
    }
    case 'hpos': {
      if (!inRound(room) || p.role !== 'guard') break;
      const x = num(m.x), z = num(m.z), yaw = num(m.yaw), pitch = num(m.pitch);
      if (x === null || z === null || yaw === null || pitch === null) break;
      const hu = p.hu;
      if (!hu) break;
      hu.nyaw = yaw; hu.npitch = pitch; hu.nl = GLIDE_TICKS;
      if (hu.nx === undefined) { hu.nx = hu.x; hu.nz = hu.z; }
      if (room.phase === 'countdown' || Math.hypot(x - hu.nx, z - hu.nz) > 4) break;
      const t = { x, z }; collide(t, HUNTER.r);
      hu.nx = t.x; hu.nz = t.z;
      break;
    }
    case 'shoot': {
      if (room.phase !== 'playing' || p.role !== 'guard' || !p.hu || room.ammo <= 0 || now - p.lastShot < 700) break;
      settleGuard(p.hu);
      const d = { x: num(m.dx), y: num(m.dy), z: num(m.dz) };
      if (d.x === null || d.y === null || d.z === null) break;
      const len = Math.hypot(d.x, d.y, d.z);
      if (len < 0.5) break;
      d.x /= len; d.y /= len; d.z /= len;
      p.lastShot = now;
      fireShot(room, p, d);
      break;
    }
    case 'atk': {
      break;   // 비둘기는 한 팀이라 서로 덮치지 않는다 (예전 규칙)
      const b = mine();
      if (!b || room.phase !== 'playing' || now - p.lastAtk < ATK.cooldown * 1000 - 100) break;
      p.lastAtk = now;
      attack(room, p, b);
      break;
    }
  }
}

function onClose(p) {
  const room = p.room;
  if (!room) return;
  room.players.delete(p.id);
  if (humans(room).length === 0) {
    clearInterval(room.timer);
    clearTimeout(room.resultTimer);
    rooms.delete(room.code);
    return;
  }
  if (room.hostId === p.id) room.hostId = humans(room)[0].id;
  if (inRound(room) && p.role === 'pigeon' && p.alive) {
    room.birds.delete(p.birdId);
    room.events.push({ e: 'away', id: p.birdId, name: p.name, why: 'left' });
  }
  bcast(room, lobbyMsg(room));
}


// 새 접속을 등록한다. 돌려준 객체를 onMessage / onClose 에 넘긴다.
export function newPlayer(ws) { return { id: nextPid++, ws, room: null }; }
export function handleRaw(p, data) {
  if (typeof data !== 'string') data = String(data);
  if (data.length > 4096) return;
  let m;
  try { m = JSON.parse(data); } catch { return; }
  if (m && typeof m === 'object') onMessage(p, m);
}
export { onMessage, onClose };
