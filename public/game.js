// 누구구구 웹 테스트판 (WASD + 마우스). Unity 클라이언트와 같은 복셀 에셋(/vox)과 같은 서버 규칙을 쓴다.
// 좌표: 게임(x, z)은 Unity 와 같고, three.js 에서는 z 를 뒤집어 (x, y, -z) 로 그린다.
import * as THREE from 'three';
import { BIRD, HUNTER, MAP, collide, angDiff, rayWorld, raySphere } from './shared.js';

const $ = (id) => document.getElementById(id);
const SEND = 0.2;      // 내 위치를 서버에 보내는 간격(초). 움직이지 않으면 보내지 않는다.
const SNAP = 1 / 15, SCALE = 1.17, D2R = Math.PI / 180;

// ------------------------------------------------------------ 렌더러와 월드
const renderer = new THREE.WebGLRenderer({ canvas: $('c'), antialias: true });
renderer.setPixelRatio(Math.min(devicePixelRatio, 1.5));
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.toneMappingExposure = 0.95;
const scene = new THREE.Scene();
scene.background = new THREE.Color(0xccdbed);
scene.fog = new THREE.FogExp2(0xccdbed, 0.0045);
const cam = new THREE.PerspectiveCamera(58, 1, 0.05, 4000);
scene.add(new THREE.HemisphereLight(0xa8c0e8, 0x6a6660, 1.5));
const sun = new THREE.DirectionalLight(0xffeed2, 2.6);
sun.position.set(22.8, 35, -42.8);
sun.castShadow = true;
sun.shadow.mapSize.set(2048, 2048);
Object.assign(sun.shadow.camera, { left: -30, right: 30, top: 30, bottom: -30, near: 1, far: 120 });
sun.shadow.bias = -0.0005; sun.shadow.normalBias = 0.03;
scene.add(sun);
function resize() { renderer.setSize(innerWidth, innerHeight, false); cam.aspect = innerWidth / innerHeight; cam.updateProjectionMatrix(); }
addEventListener('resize', resize); resize();

const texLoader = new THREE.TextureLoader();
function palette(name) {
  const t = texLoader.load('/vox/' + name + '.png');
  t.magFilter = t.minFilter = THREE.NearestFilter; t.generateMipmaps = false; t.colorSpace = THREE.SRGBColorSpace;
  return new THREE.MeshLambertMaterial({ map: t });
}
// VXM1: 4바이트 표식 'VXM1', int32 정점 수, int32 인덱스 수, float32 위치(Unity 좌표), float32 uv, uint32 인덱스
async function loadVox(name) {
  const buf = await (await fetch('/vox/' + name + '.bytes')).arrayBuffer();
  const [nv, ni] = new Int32Array(buf, 4, 2);
  const pos = new Float32Array(buf.slice(12, 12 + nv * 12));
  for (let i = 2; i < pos.length; i += 3) pos[i] = -pos[i];
  const uv = new Float32Array(buf.slice(12 + nv * 12, 12 + nv * 20));
  const idx = new Uint32Array(buf.slice(12 + nv * 20, 12 + nv * 20 + ni * 4));
  for (let i = 0; i < idx.length; i += 3) { const t = idx[i + 1]; idx[i + 1] = idx[i + 2]; idx[i + 2] = t; }   // z 를 뒤집었으니 감는 방향도 뒤집는다
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
  g.setIndex(new THREE.BufferAttribute(idx, 1));
  g.computeVertexNormals();
  return g;
}
const U = (p) => new THREE.Vector3(p[0], p[1], -p[2]);          // Unity 위치 → three
const rot = (o, ux, uy, uz) => o.rotation.set(-ux * D2R, -uy * D2R, uz * D2R, 'YXZ');   // Unity 오일러(도) → three

const PIGEON_PARTS = ['body', 'neck', 'head', 'wingL', 'wingR', 'wingL_open', 'wingR_open', 'legL', 'legR'];
const GUARD_PARTS = ['body', 'legL', 'legR', 'aim'];
const A = { geo: {}, pigeonMats: [], ready: false };
async function loadAssets() {
  const worldMat = palette('palette');
  A.guardMat = palette('guard_pal');
  for (let i = 0; i < 6; i++) A.pigeonMats.push(palette('pigeon_pal_' + i));
  [A.pigeon, A.guard] = await Promise.all(['pigeon', 'guard'].map((n) => fetch('/vox/' + n + '.json').then((r) => r.json())));
  await Promise.all([
    ...PIGEON_PARTS.map(async (p) => { A.geo['pigeon_' + p] = await loadVox('pigeon_' + p); }),
    ...GUARD_PARTS.map(async (p) => { A.geo['guard_' + p] = await loadVox('guard_' + p); }),
  ]);
  A.ready = true;
  for (let i = 0; i < 14; i++) addBird(-1 - i, (Math.random() - 0.5) * 16 - 3, (Math.random() - 0.5) * 10 + 9, Math.random() * 6.28, i);
  const roof = new THREE.Mesh(await loadVox('roof'), worldMat);
  roof.castShadow = roof.receiveShadow = true;
  scene.add(roof);
  scene.add(new THREE.Mesh(await loadVox('city'), worldMat));      // 건물 몸통
  // 주변 풍경 대신 건물 아래로 구름 바다를 깐다
  const clouds = new THREE.Mesh(new THREE.PlaneGeometry(6000, 6000).rotateX(-Math.PI / 2), new THREE.MeshLambertMaterial({ color: 0xeef2fa }));
  clouds.position.y = -38; scene.add(clouds);
  $('loading').remove();
}

// ------------------------------------------------------------ 비둘기 / 경비 모델
const blobGeo = new THREE.CircleGeometry(1, 16).rotateX(-Math.PI / 2);
const blobMat = new THREE.MeshBasicMaterial({ color: 0, transparent: true, opacity: 0.28, depthWrite: false });
function makeBirdView(variant) {
  const mat = A.pigeonMats[Math.abs(variant) % 6], pv = (n) => U(A.pigeon[n].pivot);
  const root = new THREE.Group(), model = new THREE.Group(), torso = new THREE.Group(), neckT = new THREE.Group();
  root.add(model); model.scale.setScalar(SCALE);
  const hip = new THREE.Vector3(0, A.pigeon.legL.pivot[1], -A.pigeon.legL.pivot[2]);
  torso.position.copy(hip); model.add(torso);
  const part = (n, par, pos) => { const m = new THREE.Mesh(A.geo['pigeon_' + n], mat); m.castShadow = true; m.position.copy(pos); par.add(m); return m; };
  part('body', torso, pv('body').sub(hip));
  const neckRest = pv('neck').sub(hip);
  neckT.position.copy(neckRest); torso.add(neckT);
  const headRel = pv('head').sub(pv('neck'));
  const v = {
    root, model, torso, neckT, neckRest, headRel, legLen: A.pigeon.legL.pivot[1], spread: false,
    neck: part('neck', neckT, new THREE.Vector3()), head: part('head', neckT, headRel),
    wingL: part('wingL', torso, pv('wingL').sub(hip)), wingR: part('wingR', torso, pv('wingR').sub(hip)),
    wingLO: part('wingL_open', torso, pv('wingL_open').sub(hip)), wingRO: part('wingR_open', torso, pv('wingR_open').sub(hip)),
    legL: part('legL', model, pv('legL')), legR: part('legR', model, pv('legR')),
    blob: new THREE.Mesh(blobGeo, blobMat),
  };
  v.wingLO.visible = v.wingRO.visible = false;
  v.blob.position.y = 0.012; root.add(v.blob);
  scene.add(root);
  return v;
}
// Unity BirdView.Pose 와 같은 식
function poseBird(b, time) {
  const v = b.v, s = b.starveA, mv = Math.min(1, b.speed / BIRD.walk), flying = b.fly >= 0;
  const lift = b.hop >= 0 ? Math.sin(b.hop / BIRD.hopTime * Math.PI) * 0.55 : 0;
  const sp = b.hop >= 0 || flying;
  if (sp !== v.spread) { v.spread = sp; v.wingL.visible = v.wingR.visible = !sp; v.wingLO.visible = v.wingRO.visible = sp; }
  const sw = Math.sin(b.phase);
  if (sp) { const f = Math.sin(time * 38 + b.id) * 50; rot(v.wingLO, 0, 0, f); rot(v.wingRO, 0, 0, -f); }
  else { rot(v.wingL, -sw * 24 * s * mv, 0, 26 * s); rot(v.wingR, sw * 24 * s * mv, 0, -26 * s); }
  v.root.position.set(b.x, flying ? b.y : 0, -b.z);
  v.root.rotation.y = -b.h;
  const stretch = 2.2 * s;
  v.model.position.y = lift + Math.abs(sw) * (0.01 + 0.035 * s) * mv + v.legLen * stretch * SCALE;
  rot(v.model, 0, 0, sw * 5 * s * mv);
  rot(v.torso, b.peckA * 16 * (1 - s) + (flying ? -25 : 0) - s * 72, 0, 0);
  v.neckT.position.copy(v.neckRest); v.neckT.position.z -= Math.sin(b.phase * 2) * 0.028 * mv * (1 - s);
  rot(v.neckT, b.peckA * (52 + Math.sin(time * 15 + b.id) * 22 + 60 * s) + s * 72, 0, 0);
  v.neck.scale.y = 1 + 1.5 * s;
  v.head.position.copy(v.headRel); v.head.position.y += v.headRel.y * 1.5 * s;
  const la = sw * (38 - 8 * s) * mv;
  rot(v.legL, la, 0, 0); rot(v.legR, -la, 0, 0);
  v.legL.scale.set(1 + 0.2 * s, 1 + stretch, 1 + 0.2 * s); v.legR.scale.copy(v.legL.scale);
  v.blob.scale.setScalar(0.26 * (1 - lift * 0.7));
}
function makeGuardView() {
  const root = new THREE.Group(), g = { root };
  for (const n of GUARD_PARTS) {
    const m = new THREE.Mesh(A.geo['guard_' + n], A.guardMat);
    m.castShadow = true; m.position.copy(U(A.guard[n].pivot)); root.add(m); g[n] = m;
  }
  g.bodyY = g.body.position.y; g.aimZ = g.aim.position.z;
  scene.add(root);
  return g;
}
function poseGuard() {
  const g = G.v, mv = Math.min(1, G.speed / 2), sw = Math.sin(G.phase) * 32 * mv;
  g.root.position.set(G.x, 0, -G.z); g.root.rotation.y = -G.yaw;
  rot(g.aim, -THREE.MathUtils.clamp(G.pitch + G.recoil * 0.28, -1.2, 0.9) / D2R, 0, 0);
  const hide = fpv && isGuard() && G === MY && S.scr === 'play';     // 1인칭: 내 몸은 숨기고 팔과 총만 보인다
  g.body.visible = g.legL.visible = g.legR.visible = !hide;
  g.aim.position.z = g.aimZ - (hide ? G.recoil * 0.06 : 0);
  rot(g.legL, sw, 0, 0); rot(g.legR, -sw, 0, 0);
  g.body.position.y = g.bodyY + Math.abs(Math.cos(G.phase)) * 0.03 * mv;
}

// ------------------------------------------------------------ 상태
const S = { scr: 'home', myId: 0, hostId: 0, code: '', role: 'none', phase: 'lobby', birdId: 0, alive: false, full: 0, catches: 0, ammo: 0, total: 0, left: 0, cd: 0, time: 0, guardName: '', myName: '', roundTime: 180 };
const birds = new Map(), leaving = [], crumbs = new Map(), fx = [], mates = new Map();   // mates: birdId → { name, el }
// 경비는 여러 명일 수 있다. GS: 번호 → 경비, MY: 내가 조종하는 경비, G: 지금 다루는(또는 보고 있는) 경비
const newG = () => ({ v: null, x: 0, z: 0, yaw: 0, pitch: 0, tx: 0, tz: 0, tyaw: 0, tpitch: 0, speed: 0, phase: 0, recoil: 0 });
const PROTO = 2;      // 서버(game-core.js)의 PROTO 와 같아야 한다
if (sessionStorage.getItem('gugu-reloaded')) { sessionStorage.removeItem('gugu-reloaded'); setTimeout(() => { $('errHome').textContent = '새 버전이 올라와서 화면을 새로 불러왔어요. 다시 들어와 주세요.'; }, 0); }
const GS = new Map();
let G = newG(), MY = null;
const me = { x: 0, z: 0, h: 0, peckT: 0, hopT: -1, hopCd: 0, cooCd: 0, shotCd: 0 };
let yaw = 0, pitch = -0.3, sendAcc = 0, ws = null, formScr = 'home', fpv = false, shake = 0;
const flash = new THREE.PointLight(0xffc860, 0, 14, 1.5);
scene.add(flash);
const keys = new Set();
const isBird = () => S.role === 'pigeon' && S.alive, isGuard = () => S.role === 'guard';

const cubeGeo = new THREE.BoxGeometry(1, 1, 1);
function cube(x, y, z, size, color) {
  const m = new THREE.Mesh(cubeGeo, new THREE.MeshLambertMaterial({ color }));
  m.position.set(x, y, -z); m.scale.setScalar(size); scene.add(m);
  return m;
}
function addBird(id, x, z, h, variant) {
  const b = { id, v: makeBirdView(variant), x, z, h, px: x, pz: z, ph: h, tx: x, tz: z, th: h, t: 1, speed: 0, peckA: 0, starveA: 0, hop: -1, fly: -1, y: 0, phase: Math.random() * 9, peck: false, starve: false };
  birds.set(id, b);
  return b;
}
function clearRound() {
  for (const b of [...birds.values(), ...leaving]) scene.remove(b.v.root);
  birds.clear(); leaving.length = 0;
  for (const c of crumbs.values()) scene.remove(c);
  crumbs.clear();
  for (const f of fx) scene.remove(f.m);
  fx.length = 0;
  mates.clear(); $('tags').innerHTML = '';
  for (const g of GS.values()) if (g.v) scene.remove(g.v.root);
  GS.clear(); MY = null; G = newG();
}
// 식빵 한 장: 갈색 테두리 안에 흰 속살, 위쪽이 살짝 넓다
function addCrumb(id, x, z) {
  if (crumbs.has(id)) return;
  const c = new THREE.Group();
  const part = (px, py, pz, sx, sy, sz, color) => { const m = new THREE.Mesh(cubeGeo, new THREE.MeshLambertMaterial({ color })); m.position.set(px, py, -pz); m.scale.set(sx, sy, sz); m.castShadow = true; c.add(m); };
  part(0, 0.020, -0.03, 0.24, 0.040, 0.22, 0xb5712e);
  part(0, 0.020, 0.10, 0.29, 0.040, 0.10, 0xb5712e);
  part(0, 0.022, -0.025, 0.20, 0.042, 0.19, 0xf6e7c4);
  part(0, 0.022, 0.095, 0.25, 0.042, 0.07, 0xf6e7c4);
  c.position.set(x, 0, -z); c.rotation.y = id * 0.65; scene.add(c); crumbs.set(id, c);
}
function puff(x, y, z, color, n, sp) {
  for (let i = 0; i < n; i++) fx.push({ m: cube(x, y, z, 0.05, color), vx: (Math.random() - 0.5) * sp * 2, vy: Math.random() * sp + 0.5, vz: (Math.random() - 0.5) * sp * 2, life: 0.7, max: 0.7, size: 0.05 });
}
function beam(a, b, w = 0.07, color = 0xffd94d, life = 0.2) {
  const m = cube((a.x + b.x) / 2, (a.y + b.y) / 2, (a.z + b.z) / 2, 1, color);
  m.material = new THREE.MeshBasicMaterial({ color });
  m.lookAt(b.x, b.y, -b.z);
  const len = Math.hypot(b.x - a.x, b.y - a.y, b.z - a.z);
  m.scale.set(w, w, len);
  fx.push({ m, vx: 0, vy: 0, vz: 0, life, max: life, beam: len, w });
}
// ------------------------------------------------------------ 소리 (파형을 직접 만들어 쓴다)
let actx = null; const clips = {};
function mkClip(sec, fn) {
  const sr = 22050, n = Math.floor(sr * sec), buf = actx.createBuffer(1, n, sr), d = buf.getChannelData(0);
  fn(d, sr, n); return buf;
}
function initAudio() {
  if (actx) { if (actx.state === 'suspended') actx.resume(); return; }
  const AC = window.AudioContext || window.webkitAudioContext; if (!AC) return;
  actx = new AC();
  const rnd = () => Math.random() * 2 - 1, T = 6.283;
  clips.coo = mkClip(0.65, (d, sr, n) => { let ph = 0; for (let i = 0; i < n; i++) { const t = i / sr; let f = 300, env = 0;
    if (t < 0.28) { f = 330 + 70 * t / 0.28; env = Math.sin(t / 0.28 * Math.PI); } else if (t > 0.34 && t < 0.62) { const u = (t - 0.34) / 0.28; f = 370 - 80 * u; env = Math.sin(u * Math.PI); }
    f += Math.sin(t * 28 * T) * 22; ph += f / sr * T; d[i] = Math.sin(ph) * env * 0.5; } });
  clips.flap = mkClip(0.45, (d, sr, n) => { let lp = 0; for (let i = 0; i < n; i++) { const t = i / sr; lp += (rnd() - lp) * 0.25; d[i] = lp * (Math.sin(t * 17 * T) > 0 ? 1 : 0.15) * Math.exp(-t * 5) * 0.9; } });
  clips.bang = mkClip(0.9, (d, sr, n) => { let lp = 0; for (let i = 0; i < n; i++) { const t = i / sr; lp += (rnd() - lp) * 0.5;
    const v = lp * Math.exp(-t * 22) * 1.6 + Math.sin(T * (55 * t + 60 * (1 - Math.exp(-t * 18)) / 18)) * Math.exp(-t * 9) * 1.1 + lp * Math.exp(-t * 4.5) * 0.28;
    d[i] = Math.max(-1, Math.min(1, v)); } });
  clips.step = mkClip(0.16, (d, sr, n) => { let lp = 0; for (let i = 0; i < n; i++) { const t = i / sr; lp += (rnd() - lp) * 0.35;
    d[i] = Math.sin(T * (70 * t + 90 * (1 - Math.exp(-t * 40)) / 40)) * Math.exp(-t * 34) * 0.9 + lp * Math.exp(-t * 60) * 0.45; } });
  clips.eat = mkClip(0.42, (d, sr, n) => { let lp = 0; for (let i = 0; i < n; i++) { const t = i / sr, u = t % 0.13, w = rnd(); lp += (w - lp) * 0.3; d[i] = (w - lp) * Math.exp(-u * 55) * 0.7; } });
  clips.peck = mkClip(0.07, (d, sr, n) => { for (let i = 0; i < n; i++) { const t = i / sr; d[i] = Math.sin(T * 1500 * t) * Math.exp(-t * 110) * 0.5 + Math.sin(T * 640 * t) * Math.exp(-t * 70) * 0.35; } });
  clips.hit = mkClip(0.35, (d, sr, n) => { let ph = 0; for (let i = 0; i < n; i++) { const t = i / sr; ph += (900 - 480 * t / 0.35) / sr * T;
    d[i] = Math.sin(T * 110 * t) * Math.exp(-t * 30) * 0.8 + Math.sin(ph + Math.sin(t * 60 * T) * 1.5) * Math.sin(Math.min(1, t / 0.3) * Math.PI) * 0.35; } });
}
addEventListener('pointerdown', initAudio); addEventListener('keydown', initAudio);
// 카메라에서 멀수록 작게, 좌우 위치에 따라 스테레오로 들린다
function sfx(name, x, z, vol = 1) {
  if (!actx || !clips[name]) return;
  const dx = x - cam.position.x, dz = -z - cam.position.z, dist = Math.hypot(dx, dz);
  const v = Math.pow(Math.max(0, 1 - dist / 26), 1.5) * vol;
  if (v < 0.02) return;
  const src = actx.createBufferSource(), g = actx.createGain(); src.buffer = clips[name]; g.gain.value = v;
  src.playbackRate.value = 0.94 + Math.random() * 0.12;
  let out = g;
  if (actx.createStereoPanner) { const p = actx.createStereoPanner(); const r = new THREE.Vector3(1, 0, 0).applyQuaternion(cam.quaternion); p.pan.value = dist > 0.3 ? Math.max(-1, Math.min(1, (dx * r.x + dz * r.z) / dist)) * 0.7 : 0; g.connect(p); out = p; }
  src.connect(g); out.connect(actx.destination); src.start();
}

// 사격 연출: 총구 화염, 굵은 탄도, 불꽃 파편, 화면 흔들림
function shotFx(from, end) {
  beam(from, end, 0.09, 0xffb030, 0.22); beam(from, end, 0.035, 0xffffff, 0.3);
  const d = { x: Math.sin(G.yaw), z: Math.cos(G.yaw) };
  for (let i = 0; i < 14; i++) {
    const sp = 2 + Math.random() * 5;
    fx.push({ m: cube(from.x, from.y, from.z, 0.1, i % 3 ? 0xffc040 : 0xffffff), vx: d.x * sp + (Math.random() - 0.5) * 3, vy: (Math.random() - 0.3) * 3, vz: d.z * sp + (Math.random() - 0.5) * 3, life: 0.16, max: 0.16, size: 0.16, glow: true });
  }
  for (const f of fx) if (f.glow) f.m.material = new THREE.MeshBasicMaterial({ color: f.m.material.color });
  puff(end.x, end.y, end.z, 0xffd060, 18, 3.2); puff(end.x, end.y, end.z, 0xb8b4ac, 10, 1.4);
  fx.push({ m: cube(G.x + Math.cos(G.yaw) * 0.25, 1.36, G.z - Math.sin(G.yaw) * 0.25, 0.05, 0xd8b040), vx: Math.cos(G.yaw) * 2.2, vy: 2.4, vz: -Math.sin(G.yaw) * 2.2, life: 0.9, max: 0.9, size: 0.05 });   // 탄피
  flash.position.set(from.x, from.y, -from.z); flash.intensity = 60;
  const dist = Math.hypot(cam.position.x - from.x, cam.position.z + from.z);
  shake = Math.max(shake, isGuard() && G === MY ? 1 : Math.max(0, 0.6 - dist / 20));
  G.recoil = 1;
  sfx('bang', from.x, from.z, 2.2);
}
function flyAway(id) {
  const b = birds.get(id);
  if (!b) return;
  birds.delete(id); b.fly = 0; b.v.blob.visible = false; leaving.push(b);
  const m = mates.get(id);
  if (m) { m.el.remove(); mates.delete(id); }
  puff(b.x, 0.3, b.z, 0xdfe3e6, 10, 1.6);
}
function say(text) {
  const d = document.createElement('div'); d.textContent = text; $('feed').append(d);
  while ($('feed').children.length > 4) $('feed').firstChild.remove();
  setTimeout(() => d.remove(), 4500);
}

// ------------------------------------------------------------ 화면
function show(scr) {
  S.scr = scr;
  for (const id of ['home', 'create', 'find', 'lobby', 'result']) $(id).classList.toggle('on', id === scr);
  $('hud').classList.toggle('on', scr === 'play');
  if (scr !== 'play' && document.pointerLockElement) document.exitPointerLock();
}
function setErr(msg) { for (const id of ['errHome', 'errCreate', 'errFind', 'errLobby']) $(id).textContent = msg; }
for (let i = 2; i <= 10; i++) $('inMax').add(new Option(i + '명', i, i === 10, i === 10));
for (let i = 0; i <= 9; i++) $('bots').add(new Option(i + '명', i, i === 3, i === 3));
$('inName').value = localStorage.getItem('gugu-name') || '';
$('goCreate').onclick = () => { setErr(''); show('create'); };
$('goFind').onclick = () => { setErr(''); show('find'); };
for (const b of document.querySelectorAll('.back')) b.onclick = () => show('home');
for (const b of $('inTime').children) b.onclick = () => { for (const o of $('inTime').children) o.classList.toggle('on', o === b); };
$('inRoom').oninput = () => { $('inRoom').value = $('inRoom').value.replace(/\D/g, ''); };
$('doCreate').onclick = () => { formScr = 'create'; connect({ t: 'create', name: $('inName').value, title: $('inTitle').value, max: +$('inMax').value, map: $('inMap').value, bots: +$('bots').value, guards: +$('inGuards').value, time: +$('inTime').querySelector('.on').dataset.v }); };
// 대기실에서 닉네임 바꾸기
const setName = () => { const v = $('lbName').value.trim(); if (!v) return; send({ t: 'name', name: v }); localStorage.setItem('gugu-name', v); $('inName').value = v; $('lbName').blur(); };
$('setName').onclick = setName;
$('lbName').onkeydown = (e) => { e.stopPropagation(); if (e.key === 'Enter') setName(); };
$('doFind').onclick = () => { formScr = 'find'; connect({ t: 'join', name: $('inName').value, room: $('inRoom').value }); };
$('cpCode').onclick = () => navigator.clipboard?.writeText(S.code);
$('cpLink').onclick = () => navigator.clipboard?.writeText($('lbLink').textContent);
$('start').onclick = () => send({ t: 'start' });
const linkRoom = new URLSearchParams(location.search).get('room');
if (linkRoom) { $('inRoom').value = linkRoom.replace(/\D/g, '').slice(0, 6); show('find'); }   // 초대 링크로 들어온 경우

// ------------------------------------------------------------ 네트워크
function send(o) { if (ws && ws.readyState === 1) ws.send(JSON.stringify(o)); }
// 결과 화면 버튼: 홈으로(방에서 나감), 재경기(방장만)
let goingHome = false;
$('goHome').onclick = () => { goingHome = true; if (ws) ws.close(); else show('home'); };
$('again').onclick = () => send({ t: 'again' });
function connect(first) {
  if (ws) return;
  setErr(''); localStorage.setItem('gugu-name', $('inName').value);
  ws = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws');
  ws.onopen = () => send(first);
  ws.onmessage = (e) => onMsg(JSON.parse(e.data));
  ws.onclose = () => {
    const was = S.myId !== 0;
    ws = null; S.myId = 0;
    if (was) { clearRound(); show('home'); setErr(goingHome ? '' : '서버 연결이 끊겼어요.'); } else show(formScr);
    goingHome = false;
  };
}
function onMsg(m) {
  switch (m.t) {
    case 'joined':
      // 서버가 새 버전인데 이 화면이 옛 코드면 새로고침한다 (배포 전에 열어 둔 탭)
      if (m.v !== PROTO && !sessionStorage.getItem('gugu-reloaded')) { sessionStorage.setItem('gugu-reloaded', '1'); location.reload(); return; }
      S.myId = m.id; S.code = m.code; clearRound(); show('lobby'); break;
    case 'err': setErr(m.msg); if (!S.myId) ws.close(); break;
    case 'lobby': {
      S.hostId = m.host; S.code = m.code; S.roundTime = m.time;
      $('lbTitle').textContent = m.title; $('lbCode').textContent = m.code;
      $('lbInfo').textContent = '고층 빌딩 옥상 · ' + m.time / 60 + '분 · 최대 ' + m.max + '명 · 경비 ' + m.guards + '명' + (m.bots ? ' · 봇 ' + m.bots + '명' : '');
      $('lbLink').textContent = location.origin + '/?room=' + m.code;
      $('lbCount').textContent = '참가자 ' + m.players.length + ' / ' + m.max;
      { const mine = m.players.find((p) => p.id === S.myId); if (mine && document.activeElement !== $('lbName')) $('lbName').value = mine.name; }
      $('lbPlayers').innerHTML = '';
      for (const p of m.players) {
        const d = document.createElement('div'); d.className = 'who';
        d.append(p.name);
        const tag = document.createElement('i'); tag.textContent = [p.id === m.host ? '방장' : '', p.id === S.myId ? '나' : ''].filter(Boolean).join(' · ');
        d.append(tag); $('lbPlayers').append(d);
        if (p.id === S.myId) S.myName = p.name;
      }
      const host = m.host === S.myId;
      $('hostBox').style.display = host ? '' : 'none'; $('waitHost').style.display = host ? 'none' : '';
      setStage(m.players, m.bots || 0);
      if (m.phase === 'lobby' && S.myId) { clearRound(); S.phase = 'lobby'; show('lobby'); }
      break;
    }
    case 'round': {
      clearRound(); spec.list = []; spec.i = 0; S.hp = 2; $('who').innerHTML = '';
      Object.assign(S, { role: m.role, birdId: m.birdId, alive: m.role === 'pigeon' || m.role === 'guard', full: m.full, catches: 0, total: m.total, ammo: m.ammo, time: m.time, cd: Math.ceil(m.cd), phase: m.cd > 0 ? 'countdown' : 'playing' });
      for (const [id, x, z, h, v] of m.birds) addBird(id, x, z, h, v);
      for (const [id, x, z] of m.crumbs) addCrumb(id, x, z);
      for (const [id, name] of m.mates) {          // 같은 편 비둘기 이름표
        if (!birds.has(id)) continue;
        const el = document.createElement('div'); el.className = 'tag'; el.textContent = name; $('tags').append(el);
        mates.set(id, { name, el });
      }
      for (const [pid, x, z, gy, gp] of m.gs) GS.set(pid, Object.assign(newG(), { x, z, yaw: gy, pitch: gp, tx: x, tz: z, tyaw: gy, tpitch: gp, v: makeGuardView() }));
      MY = GS.get(S.myId) || null; G = MY || GS.values().next().value || newG();
      S.guardName = m.guards.map((g) => g[1]).join(', '); S.nGuards = m.guards.length;
      if (m.you) { Object.assign(me, { x: m.you.x, z: m.you.z, h: m.you.h, peckT: 0, hopT: -1, hopCd: 0 }); yaw = me.h; pitch = -0.3; }
      if (isGuard()) { yaw = G.yaw; pitch = -0.1; me.shotCd = 0; }
      $('feed').innerHTML = '';
      $('role').textContent = S.role === 'pigeon' ? '비둘기' : isGuard() ? '경비' : '관전 중';
      $('keys').innerHTML = (isGuard() ? [['WASD', '이동'], ['Shift', '달리기'], ['클릭', '사격'], ['V', '시점 전환']] : [['WASD', '걷기'], ['Shift', '빨리 걷기'], ['E', '쪼기'], ['Space', '푸드덕'], ['Q', '구구']]).map(([k, t]) => '<span><kbd>' + k + '</kbd>' + t + '</span>').join('');
      $('role').className = 'box ' + (isGuard() ? 'guard' : S.role === 'pigeon' ? 'pigeon' : '');
      $('cross').style.display = isGuard() ? 'block' : 'none';
      show('play');
      say(S.role === 'pigeon' ? '경비 ' + S.guardName + ' 님에게 들키지 마세요' : isGuard() ? '사람이 조종하는 비둘기를 찾아 쏘세요' : '진행 중인 판을 구경합니다');
      break;
    }
    case 'me': S.full = m.full; S.catches = m.catches; if (m.hp !== undefined) S.hp = m.hp; break;
    case 'who': {      // 왼쪽 참가자 현황
      $('who').innerHTML = '';
      const order = { g: 0, p: 1, x: 2, s: 3 }, label = { g: '경비', p: '비둘기', x: '잡힘', s: '관전' };
      for (const [id, name, st] of [...m.list].sort((a, b) => order[a[2]] - order[b[2]])) {
        const d = document.createElement('div'); if (id === S.myId) d.classList.add('me'); if (st === 'x') d.classList.add('out');
        const b = document.createElement('b'); b.textContent = name; const i = document.createElement('i'); i.textContent = label[st];
        d.append(b, i); $('who').append(d);
      }
      break;
    }
    case 'spec': spec.list = m.list; if (spec.i >= spec.list.length) spec.i = 0; break;
    case 's': onSnap(m); break;
    case 'end': onEnd(m); break;
  }
}
function onSnap(m) {
  S.time = m.time; S.left = m.left; S.cd = m.cd; S.ammo = m.ammo; S.phase = m.cd > 0 ? 'countdown' : 'playing';
  for (const [pid, x, z, gy, gp] of m.gs) { const g = GS.get(pid); if (g) { g.tx = x; g.tz = z; g.tyaw = gy; g.tpitch = gp; } }
  for (const [pid, g] of GS) if (!m.gs.some((r) => r[0] === pid)) { scene.remove(g.v.root); GS.delete(pid); }     // 나간 경비
  for (const e of m.ev) onEvent(e);
  const seen = new Set();
  for (const [id, x, z, h, fl] of m.b) {
    seen.add(id);
    const b = birds.get(id);
    if (!b) continue;
    b.px = b.x; b.pz = b.z; b.ph = b.h; b.tx = x; b.tz = z; b.th = h; b.t = 0;
    b.peck = (fl & 1) !== 0; b.starve = (fl & 2) !== 0;
  }
  for (const id of [...birds.keys()]) if (!seen.has(id)) flyAway(id);
}
function out(text) { S.alive = false; if (document.pointerLockElement) document.exitPointerLock(); $('role').textContent = '관전 중'; say(text); }
function onEvent(e) {
  switch (e.e) {
    case 'ca': for (const [id, x, z] of e.c) addCrumb(id, x, z); break;
    case 'cd': { const c = crumbs.get(e.id); if (c) { sfx('eat', c.position.x, -c.position.z, 0.9); scene.remove(c); crumbs.delete(e.id); } break; }
    case 'hop': { const b = birds.get(e.id); if (b && e.id !== S.birdId) { b.hop = 0; sfx('flap', b.x, b.z, 0.6); } break; }
    case 'coo': { const b = birds.get(e.id); if (b) sfx('coo', b.x, b.z); break; }
    case 'go': say('시작!'); break;
    case 'starve': if (e.id === S.birdId && isBird()) say('배가 비어서 몸이 길어졌어요. 식빵을 먹으세요'); break;
    case 'shot': {
      const end = { x: e.p[0], y: e.p[1], z: e.p[2] };
      const keep = G; G = GS.get(e.g) || G;      // 쏜 경비 자리에서 효과를 낸다
      const f = { x: G.x + Math.sin(G.yaw) * 1.0, y: 1.36, z: G.z + Math.cos(G.yaw) * 1.0 };
      shotFx(f, end);
      const mineShot = G === MY; G = keep;
      if (!e.hit) { if (mineShot) say('빗나갔어요'); break; }
      sfx('hit', end.x, end.z, 1.2);
      if (e.hurt) {      // 사람 비둘기는 한 발은 버틴다
        puff(end.x, end.y, end.z, 0xd8d8de, 14, 2.2);
        say(e.hit === S.birdId && isBird() ? '총에 맞았어요! 한 번 더 맞으면 잡혀요' : isGuard() ? '명중! 한 발 더 맞혀야 잡혀요' : e.name + ' 님이 총에 맞았어요');
        break;
      }
      if (e.hit === S.birdId && isBird()) out('경비에게 잡혔어요');
      else if (e.name) say(isGuard() ? e.name + ' 님 검거!' : e.name + ' 님이 잡혔어요');
      else say(isGuard() ? '진짜 비둘기였어요' : '경비가 엉뚱한 비둘기를 쐈어요');
      flyAway(e.hit);
      break;
    }
    case 'away':
      if (!(e.id === S.birdId && isBird())) say(e.name + ' 님이 나갔어요');
      flyAway(e.id);
      break;
  }
}
function onEnd(m) {
  S.phase = 'result';
  // 화면 한가운데 크게: 이긴 편은 WIN, 진 편은 LOSE (관전자에게는 이긴 편을 알려 준다)
  const mine = S.role === 'guard' ? 'guard' : S.role === 'pigeon' ? 'pigeon' : '';
  const won = mine === m.side;
  $('resBig').textContent = mine ? (won ? 'WIN' : 'LOSE') : (m.side === 'pigeon' ? '비둘기 WIN' : '경비 WIN');
  $('resBig').className = mine && !won ? 'lose' : ''; $('resBig').style.fontSize = mine ? '' : '48px';
  $('resTitle').textContent = m.side === 'pigeon' ? '비둘기 승리' : '경비 승리';
  const host = S.hostId === S.myId;
  $('again').disabled = !host; $('againHint').textContent = host ? '' : '재경기는 방장이 시작합니다.';
  $('resWhy').textContent = { time: '비둘기가 끝까지 버텼어요.', ammo: '경비의 총알이 떨어졌어요.', none: '경비가 비둘기를 전부 잡았어요.' }[m.why] || '남은 사람이 없어서 끝났어요.';
  $('resList').innerHTML = '';
  const st = (r) => (r.status === 'guard' ? '경비 · ' + r.catches + '명 검거' : r.status === 'alive' ? '비둘기 · 생존' : r.status === 'shot' ? '비둘기 · 잡힘' : '비둘기 · 나감');
  for (const r of m.reveal) {
    const d = document.createElement('div'); d.className = 'who'; d.append(r.name);
    const i = document.createElement('i'); i.textContent = st(r); d.append(i); $('resList').append(d);
  }
  show('result');
}

// ------------------------------------------------------------ 입력
const sendPos = () => send({ t: 'pos', x: +me.x.toFixed(3), z: +me.z.toFixed(3), h: +me.h.toFixed(3) });
const sendHpos = () => send({ t: 'hpos', x: +G.x.toFixed(3), z: +G.z.toFixed(3), yaw: +yaw.toFixed(3), pitch: +pitch.toFixed(3) });
let lastSent = [];
function moved(v) { const ch = v.length !== lastSent.length || v.some((x, i) => Math.abs(x - lastSent[i]) > 0.004); if (ch) lastSent = v; return ch; }
function doPeck() { if (me.peckT > 0 || me.hopT >= 0) return; me.peckT = BIRD.peckTime; sendPos(); send({ t: 'peck' }); sfx('peck', me.x, me.z, 0.7); }
function doHop() { if (me.hopT >= 0 || me.hopCd > 0) return; me.hopT = 0; me.hopCd = 1; me.peckT = 0; send({ t: 'hop' }); sfx('flap', me.x, me.z, 0.6); }
function doCoo() { if (me.cooCd > 0) return; me.cooCd = 1.6; send({ t: 'coo' }); }
// 관전: 남아 있는 플레이어 명단과 지금 보고 있는 사람
const spec = { list: [], i: 0 };
const watching = () => S.scr === 'play' && !isBird() && !isGuard() && spec.list.length > 0;
function specNext(d) { if (spec.list.length) spec.i = (spec.i + d + spec.list.length) % spec.list.length; }
const camFwd = () => ({ x: Math.sin(yaw) * Math.cos(pitch), y: Math.sin(pitch), z: Math.cos(yaw) * Math.cos(pitch) });
function guardCam() {
  const f = camFwd();
  if (fpv) return { x: G.x + f.x * 0.12, y: HUNTER.eye + 0.06, z: G.z + f.z * 0.12 };
  return { x: G.x + Math.cos(yaw) * 0.5 - f.x * 2.3, y: Math.max(0.3, 1.62 - f.y * 2.3), z: G.z - Math.sin(yaw) * 0.5 - f.z * 2.3 };
}
function guardShoot() {
  if (S.phase !== 'playing' || me.shotCd > 0 || S.ammo <= 0) return;
  me.shotCd = 0.75;
  // 화면 가운데가 가리키는 지점을 구한 뒤, 경비의 눈에서 그쪽으로 쏜다
  const o = guardCam(), d = camFwd(), eye = { x: G.x, y: HUNTER.eye, z: G.z };
  const skip = (eye.x - o.x) * d.x + (eye.y - o.y) * d.y + (eye.z - o.z) * d.z;
  let best = Math.min(80, skip + rayWorld({ x: o.x + d.x * skip, y: o.y + d.y * skip, z: o.z + d.z * skip }, d));
  for (const b of birds.values()) { const t = raySphere(o, d, b.x, BIRD.hitY, b.z, BIRD.hitR); if (t >= skip && t < best) best = t; }
  const v = { x: o.x + d.x * best - eye.x, y: o.y + d.y * best - eye.y, z: o.z + d.z * best - eye.z }, len = Math.hypot(v.x, v.y, v.z);
  sendHpos(); send({ t: 'shoot', dx: v.x / len, dy: v.y / len, dz: v.z / len });
}
addEventListener('keydown', (e) => {
  if (e.target.tagName === 'INPUT' || S.scr !== 'play') return;
  keys.add(e.code);
  if (!e.repeat && watching() && (e.code === 'ArrowRight' || e.code === 'KeyD' || e.code === 'Space')) specNext(1);
  if (!e.repeat && watching() && (e.code === 'ArrowLeft' || e.code === 'KeyA')) specNext(-1);
  if (!e.repeat && e.code === 'KeyV' && isGuard()) fpv = !fpv;      // 경비: 1인칭 / 3인칭 전환
  if (e.repeat || !isBird()) return;
  if (e.code === 'KeyE') doPeck();
  if (e.code === 'KeyQ') doCoo();
  if (e.code === 'Space') { e.preventDefault(); doHop(); }
});
addEventListener('keyup', (e) => keys.delete(e.code));
$('c').addEventListener('mousedown', () => {
  if (watching()) { specNext(1); return; }
  if (S.scr !== 'play' || !(isBird() || isGuard())) return;
  if (document.pointerLockElement !== $('c')) { const r = $('c').requestPointerLock(); if (r && r.catch) r.catch(() => {}); return; }
  if (isGuard()) guardShoot();
});
addEventListener('mousemove', (e) => {
  // 마우스 잠금이 안 되는 환경에서도 마우스만 움직이면 시점이 돈다
  if (S.scr !== 'play' || (document.pointerLockElement !== $('c') && e.target !== $('c'))) return;
  yaw += e.movementX * 0.003;
  pitch = THREE.MathUtils.clamp(pitch - e.movementY * 0.003, isGuard() ? -1.1 : -1.35, isGuard() ? 0.6 : 1.0);
});
const axis = () => ({ ix: (keys.has('KeyD') ? 1 : 0) - (keys.has('KeyA') ? 1 : 0) + T.sx, iz: (keys.has('KeyW') ? 1 : 0) - (keys.has('KeyS') ? 1 : 0) + T.sy, run: keys.has('ShiftLeft') || keys.has('ShiftRight') || T.run });

// 휴대폰에서 두 손가락 확대와 두 번 톡 확대를 막는다 (확대되면 이름표와 화면이 어긋난다)
for (const ev of ['gesturestart', 'gesturechange', 'gestureend']) document.addEventListener(ev, (e) => e.preventDefault(), { passive: false });
document.addEventListener('touchmove', (e) => { if (e.touches.length > 1) e.preventDefault(); }, { passive: false });
let lastTap = 0;
document.addEventListener('touchend', (e) => { const now = Date.now(); if (now - lastTap < 320 && !['INPUT', 'SELECT', 'BUTTON'].includes(e.target.tagName)) e.preventDefault(); lastTap = now; }, { passive: false });

// ------------------------------------------------------------ 터치 조작
// 왼쪽 절반을 누르면 그 자리에 조이스틱이 생기고, 오른쪽을 끌면 시점이 돈다. 버튼은 오른쪽 아래 한 줄.
const TOUCH = matchMedia('(pointer: coarse)').matches || new URLSearchParams(location.search).has('touch');
const T = { sx: 0, sy: 0, run: false, stickId: null, ox: 0, oy: 0, lookId: null, lx: 0, ly: 0, moved: 0, role: '' };
if (TOUCH) {
  document.body.classList.add('touch');
  const pad = $('pad'), stick = $('stick'), knob = stick.firstChild, R = 50;
  const place = (x, y, cls) => { stick.style.left = x + 'px'; stick.style.top = y + 'px'; stick.className = cls; };
  const idle = () => { T.sx = T.sy = 0; T.stickId = null; knob.style.transform = ''; place(Math.max(190, innerWidth * 0.24), innerHeight - 86, 'idle'); };
  idle(); addEventListener('resize', () => { if (T.stickId === null) idle(); });
  pad.addEventListener('touchstart', (e) => {
    e.preventDefault(); initAudio();
    for (const t of e.changedTouches) {
      if (t.clientX < innerWidth * 0.45 && T.stickId === null && !watching()) { T.stickId = t.identifier; T.ox = t.clientX; T.oy = t.clientY; place(t.clientX, t.clientY, 'on'); }
      else if (T.lookId === null) { T.lookId = t.identifier; T.lx = t.clientX; T.ly = t.clientY; T.moved = 0; }
    }
  }, { passive: false });
  pad.addEventListener('touchmove', (e) => {
    e.preventDefault();
    for (const t of e.changedTouches) {
      if (t.identifier === T.stickId) {
        let dx = t.clientX - T.ox, dy = t.clientY - T.oy; const l = Math.hypot(dx, dy);
        if (l > R) { dx *= R / l; dy *= R / l; }
        knob.style.transform = 'translate(' + dx + 'px,' + dy + 'px)';
        T.sx = Math.abs(dx) < 8 ? 0 : dx / R; T.sy = Math.abs(dy) < 8 ? 0 : -dy / R;
      } else if (t.identifier === T.lookId) {
        const dx = t.clientX - T.lx, dy = t.clientY - T.ly; T.lx = t.clientX; T.ly = t.clientY; T.moved += Math.abs(dx) + Math.abs(dy);
        if (S.scr === 'play') { yaw += dx * 0.006; pitch = THREE.MathUtils.clamp(pitch - dy * 0.006, isGuard() ? -1.1 : -1.35, isGuard() ? 0.6 : 1.0); }
      }
    }
  }, { passive: false });
  const end = (e) => {
    for (const t of e.changedTouches) {
      if (t.identifier === T.stickId) idle();
      if (t.identifier === T.lookId) { T.lookId = null; if (T.moved < 12 && watching()) specNext(1); }      // 관전 중에는 화면을 톡 치면 다음 사람
    }
  };
  pad.addEventListener('touchend', end); pad.addEventListener('touchcancel', end);
}
// 역할에 맞는 버튼을 깐다. 가장 자주 쓰는 버튼이 맨 오른쪽
function layoutTouch() {
  if (!TOUCH) return;
  const role = isGuard() ? 'guard' : isBird() ? 'pigeon' : '';
  if (role === T.role) return;
  T.role = role; T.run = false;
  const box = $('tbtns'); box.innerHTML = '';
  const defs = role === 'guard' ? [['사격', guardShoot], ['달리기', 'run'], ['시점', () => { fpv = !fpv; }]]
    : role === 'pigeon' ? [['쪼기', doPeck], ['빨리', 'run'], ['푸드덕', doHop], ['구구', doCoo]] : [];
  for (const [label, act] of defs) {
    const b = document.createElement('button'); b.textContent = label;
    b.addEventListener('touchstart', (e) => { e.preventDefault(); initAudio(); if (act === 'run') { T.run = true; b.classList.add('on'); } else act(); }, { passive: false });
    if (act === 'run') { const up = () => { T.run = false; b.classList.remove('on'); }; b.addEventListener('touchend', up); b.addEventListener('touchcancel', up); }
    box.append(b);
  }
}

function stepMe(dt) {
  me.hopCd -= dt; me.cooCd -= dt;
  if (me.peckT > 0) me.peckT -= dt;
  let sp = 0;
  if (me.hopT >= 0) { sp = BIRD.hopSpeed; me.hopT += dt; if (me.hopT >= BIRD.hopTime) me.hopT = -1; }
  else if (me.peckT <= 0) {
    const { ix, iz, run } = axis();
    if (ix || iz) {
      const sx = Math.sin(yaw), sz = Math.cos(yaw);
      const d = angDiff(Math.atan2(sx * iz + sz * ix, sz * iz - sx * ix), me.h), mt = BIRD.turn * dt;
      me.h += Math.abs(d) < mt ? d : Math.sign(d) * mt;
      sp = run ? BIRD.run : BIRD.walk;
    }
  }
  if (sp > 0) { me.x += Math.sin(me.h) * sp * dt; me.z += Math.cos(me.h) * sp * dt; collide(me, BIRD.r); }
  const b = birds.get(S.birdId);
  if (b) Object.assign(b, { x: me.x, z: me.z, h: me.h, speed: sp, peck: me.peckT > 0, hop: me.hopT });
  sendAcc += dt;
  if (sendAcc >= SEND) { sendAcc = 0; if (moved([me.x, me.z, me.h])) sendPos(); }
}
function stepGuard(dt) {
  me.shotCd -= dt;
  const { ix, iz, run } = axis();
  G.speed = 0;
  if ((ix || iz) && S.phase === 'playing') {
    const sx = Math.sin(yaw), sz = Math.cos(yaw), l = Math.hypot(ix, iz);
    G.speed = run ? HUNTER.speed : HUNTER.speed * 0.6;
    G.x += (sx * iz + sz * ix) / l * G.speed * dt; G.z += (sz * iz - sx * ix) / l * G.speed * dt;
    collide(G, HUNTER.r);
  }
  G.yaw = yaw; G.pitch = pitch;
  sendAcc += dt;
  if (sendAcc >= SEND) { sendAcc = 0; if (moved([G.x, G.z, yaw, pitch])) sendHpos(); }
}

// 비둘기 둘레를 마우스로 자유롭게 도는 카메라. 위로 올려다볼 수도 있다.
function orbitCam(x, z, dt) {
  const dist = 2.4, f = camFwd();
  cam.position.lerp(tmp.set(x - f.x * dist, Math.max(0.12, 0.42 - f.y * dist), -(z - f.z * dist)), Math.min(1, dt * 18));
  if (f.y > 0) cam.lookAt(cam.position.x + f.x, cam.position.y + f.y, cam.position.z - f.z); else cam.lookAt(x, 0.42, -z);
}

// ------------------------------------------------------------ 미니맵
// 왼쪽 아래. 옥상 구조물과 내 위치, 같은 편 비둘기, 식빵(비둘기만)을 보여 준다. 경비와 진짜 비둘기는 표시하지 않는다.
const mini = $('mini').getContext('2d');
function drawMini(bird, guard) {
  const N = 352, H = MAP.half, k = N / (H * 2 + 2), px = (x) => N / 2 + x * k, py = (z) => N / 2 - z * k;
  mini.clearRect(0, 0, N, N);
  mini.fillStyle = 'rgba(255,255,255,.08)'; mini.strokeStyle = 'rgba(200,220,255,.5)'; mini.lineWidth = 2;
  mini.beginPath(); mini.roundRect(px(-H), py(H), H * 2 * k, H * 2 * k, 8); mini.fill(); mini.stroke();
  mini.fillStyle = 'rgba(190,210,255,.34)';
  for (const o of MAP.obstacles) mini.fillRect(px(o.x - o.w / 2), py(o.z + o.d / 2), o.w * k, o.d * k);
  const dot = (x, z, r, c) => { mini.fillStyle = c; mini.beginPath(); mini.arc(px(x), py(z), r, 0, 7); mini.fill(); };
  if (bird || (!guard && S.role !== 'guard')) for (const c of crumbs.values()) dot(c.position.x, -c.position.z, 4, '#f2c078');
  if (!guard) for (const id of mates.keys()) { const b = birds.get(id); if (b && id !== S.birdId) dot(b.x, b.z, 6, '#7fd4ff'); }
  if (guard) for (const g of GS.values()) if (g !== MY) dot(g.x, g.z, 7, '#ffb060');     // 동료 경비
  const w = watching();
  let sx, sz, sh;
  if (bird) { sx = me.x; sz = me.z; sh = me.h; }
  else if (guard) { sx = G.x; sz = G.z; sh = yaw; }
  else if (w && w[1] < 0) { sx = G.x; sz = G.z; sh = G.yaw || 0; }
  else if (w && birds.get(w[1])) { const b = birds.get(w[1]); sx = b.x; sz = b.z; sh = b.h; }
  else return;
  mini.save(); mini.translate(px(sx), py(sz)); mini.rotate(sh);
  mini.fillStyle = '#c8f03c'; mini.strokeStyle = '#151a05'; mini.lineWidth = 2;
  mini.beginPath(); mini.moveTo(0, -13); mini.lineTo(9, 10); mini.lineTo(0, 5); mini.lineTo(-9, 10); mini.closePath(); mini.fill(); mini.stroke();
  mini.restore();
}

// ------------------------------------------------------------ 대기실 연출
// 참가자마다 비둘기 한 마리가 옥상에 모여 서 있고, 머리 위에 닉네임이 뜬다.
const stage = { list: new Map(), spot: null };
function findStage() {
  const clear = (x, z, r) => { const t = { x, z }; collide(t, r); return Math.hypot(t.x - x, t.z - z) < 0.001; };
  const cands = [];
  for (let x = -15; x <= 15; x += 1.5) for (let z = -15; z <= 15; z += 1.5) cands.push([x, z]);
  cands.sort((a, b) => Math.hypot(a[0], a[1]) - Math.hypot(b[0], b[1]));
  for (const [cx, cz] of cands) for (const a of [0, Math.PI / 2, Math.PI, -Math.PI / 2]) {
    const f = { x: Math.sin(a), z: Math.cos(a) }, p = { x: Math.cos(a), z: -Math.sin(a) };
    let ok = true;
    for (let u = -2; u <= 2 && ok; u += 0.5) for (let v = -1; v <= 5 && ok; v += 0.5) ok = clear(cx + p.x * u + f.x * v, cz + p.z * u + f.z * v, 0.4);
    if (ok) return { x: cx, z: cz, a, f, p };
  }
  return { x: 0, z: 0, a: 0, f: { x: 0, z: 1 }, p: { x: 1, z: 0 } };
}
function setStage(players, bots) {
  if (!A.ready) return;
  if (!stage.spot) stage.spot = findStage();
  const want = players.map((p) => ({ key: 'p' + p.id, name: p.name, me: p.id === S.myId, variant: p.id }));
  for (let i = 0; i < bots; i++) want.push({ key: 'b' + i, name: '봇', me: false, variant: i + 3 });
  for (const [k, e] of stage.list) if (!want.some((w) => w.key === k)) { scene.remove(e.b.v.root); e.el.remove(); stage.list.delete(k); }
  const { x, z, a, f, p } = stage.spot, n = want.length, per = Math.ceil(n / (n > 6 ? 2 : 1));
  want.forEach((w, i) => {
    let e = stage.list.get(w.key);
    if (!e) {
      const b = { id: 0, v: makeBirdView(w.variant % 6), x: 0, z: 0, h: 0, speed: 0, peckA: 0, starveA: 0, hop: -1, fly: -1, y: 0, phase: Math.random() * 9, peck: false, starve: false, nextPeck: 1 + Math.random() * 4 };
      const el = document.createElement('div'); $('stageTags').append(el);
      e = { b, el }; stage.list.set(w.key, e);
    }
    const row = Math.floor(i / per), col = i % per, cnt = Math.min(per, n - row * per);
    const u = (col - (cnt - 1) / 2) * 0.66 + (row ? 0.33 : 0), v = -row * 0.75;
    e.b.x = x + p.x * u + f.x * v; e.b.z = z + p.z * u + f.z * v; e.b.h = a + Math.sin(i * 2.4) * 0.35;
    e.el.textContent = w.name; e.el.className = w.me ? 'me' : '';
  });
}
function clearStage() { for (const e of stage.list.values()) { scene.remove(e.b.v.root); e.el.remove(); } stage.list.clear(); }
function stepStage(dt, time) {
  const on = S.scr === 'lobby';
  $('stageTags').style.display = on ? '' : 'none';
  if (!on) { if (stage.list.size) clearStage(); return false; }
  if (!stage.spot) return false;
  for (const e of stage.list.values()) {
    const b = e.b;
    b.nextPeck -= dt;
    if (b.nextPeck <= 0) { b.peck = !b.peck; b.nextPeck = b.peck ? 0.45 : 1.5 + Math.random() * 5; if (!b.peck && Math.random() < 0.25) b.hop = 0; }
    if (b.hop >= 0) { b.hop += dt; if (b.hop >= BIRD.hopTime) b.hop = -1; }
    animate(b, dt, time);
  }
  const { x, z, f } = stage.spot, d = stage.list.size > 6 ? 4.6 : 3.8;
  cam.position.set(x + f.x * d, 1.05, -(z + f.z * d));
  cam.lookAt(x, 0.45, -z);
  cam.updateMatrixWorld();
  for (const e of stage.list.values()) {
    tmp.set(e.b.x, 0.66, -e.b.z).project(cam);
    e.el.style.left = (tmp.x * 0.5 + 0.5) * 100 + '%'; e.el.style.top = (-tmp.y * 0.5 + 0.5) * 100 + '%';
  }
  return true;
}

// ------------------------------------------------------------ 프레임
function animate(b, dt, time) {
  const k = (v, t, r) => v + (t - v) * Math.min(1, dt * r);
  b.phase += b.speed * dt * 13;
  b.peckA = k(b.peckA, b.peck ? 1 : 0, 14);
  b.starveA = k(b.starveA, b.starve && b.fly < 0 ? 1 : 0, 5);
  poseBird(b, time);
}
const tmp = new THREE.Vector3();
let last = performance.now();
function frame(now) {
  requestAnimationFrame(frame);
  const dt = Math.min(0.05, (now - last) / 1000), time = now / 1000;
  last = now;
  if (!A.ready) { renderer.render(scene, cam); return; }
  const play = S.scr === 'play', sim = play && (S.phase === 'countdown' || S.phase === 'playing');
  const bird = play && isBird(), guard = play && isGuard();
  if (sim && bird) stepMe(dt);
  if (sim && guard) stepGuard(dt);
  for (const b of birds.values()) {
    if (!(bird && b.id === S.birdId)) {
      b.t = Math.min(1, b.t + dt / SNAP);
      b.x = b.px + (b.tx - b.px) * b.t; b.z = b.pz + (b.tz - b.pz) * b.t; b.h = b.ph + angDiff(b.th, b.ph) * b.t;
      const sp = Math.hypot(b.tx - b.px, b.tz - b.pz) / SNAP;
      b.speed += ((S.phase === 'result' ? 0 : sp) - b.speed) * Math.min(1, dt * 12);
      if (b.hop >= 0) { b.hop += dt; if (b.hop >= BIRD.hopTime) b.hop = -1; }
    }
    animate(b, dt, time);
  }
  for (let i = leaving.length - 1; i >= 0; i--) {
    const b = leaving[i];
    b.fly += dt; b.y += (2 + b.fly * 5) * dt; b.x += Math.sin(b.h) * 5 * dt; b.z += Math.cos(b.h) * 5 * dt;
    b.speed = 0; b.peck = false; b.hop = -1;
    animate(b, dt, time);
    if (b.fly > 3.5) { scene.remove(b.v.root); leaving.splice(i, 1); }
  }
  for (let i = fx.length - 1; i >= 0; i--) {
    const f = fx[i], k = Math.max(0, (f.life -= dt) / f.max);
    if (f.beam) f.m.scale.set(f.w * k, f.w * k, f.beam);
    else { f.vy -= 5 * dt; f.m.position.x += f.vx * dt; f.m.position.y += f.vy * dt; f.m.position.z -= f.vz * dt; f.m.scale.setScalar(f.size * k); }
    if (f.life <= 0) { scene.remove(f.m); fx.splice(i, 1); }
  }
  const keepG = G;
  for (const g of GS.values()) {
    G = g;
    if (!(guard && g === MY)) {
      const k = Math.min(1, dt * 12), ox = G.x, oz = G.z;
      G.x += (G.tx - G.x) * k; G.z += (G.tz - G.z) * k; G.yaw += angDiff(G.tyaw, G.yaw) * k; G.pitch += (G.tpitch - G.pitch) * k;
      G.speed += ((S.phase === 'result' ? 0 : Math.hypot(G.x - ox, G.z - oz) / Math.max(dt, 1e-4)) - G.speed) * Math.min(1, dt * 10);
    }
    G.recoil = Math.max(0, G.recoil - dt * 7);
    const oph = G.phase; G.phase += G.speed * dt * 3.2;
    if (G.speed > 0.6 && Math.floor(G.phase / Math.PI) !== Math.floor(oph / Math.PI)) sfx('step', G.x, G.z, G.speed > 3 ? 1 : 0.7);   // 경비 발소리
    poseGuard();
  }
  G = keepG;
  // 카메라
  if (stepStage(dt, time)) {
    // 대기실: 모여 있는 비둘기들을 비춘다
  } else if (bird) {
    orbitCam(me.x, me.z, dt);
  } else if (watching()) {
    const [name, id] = spec.list[spec.i];
    const b = id > 0 ? birds.get(id) : null;
    if (id < 0 && GS.get(-id)) G = GS.get(-id);
    if (id < 0) {          // 경비가 보는 방향 그대로 어깨 너머에서 본다
      yaw = G.yaw; pitch = G.pitch;
      const f = camFwd();
      cam.position.set(G.x + Math.cos(yaw) * 0.5 - f.x * 2.3, Math.max(0.3, 1.62 - f.y * 2.3), -(G.z - Math.sin(yaw) * 0.5 - f.z * 2.3));
      cam.lookAt(cam.position.x + f.x, cam.position.y + f.y, cam.position.z - f.z);
    } else if (b) orbitCam(b.x, b.z, dt);
    $('role').textContent = '관전: ' + name + (id < 0 ? ' (경비)' : '');
  } else if (guard) {
    const p = guardCam(), f = camFwd();
    cam.position.set(p.x, p.y, -p.z);
    cam.lookAt(p.x + f.x, p.y + f.y + shake * 0.05, -(p.z + f.z));
  } else {
    const a = time * 0.07, rad = play ? 30 : 36;
    cam.position.set(Math.sin(a) * rad, S.scr === 'result' ? 20 : 17, -Math.cos(a) * rad);
    cam.lookAt(0, 0, 0);
  }
  // 사격 반동: 화면이 튀고 흔들린다
  shake = Math.max(0, shake - dt * 4.5); flash.intensity = Math.max(0, flash.intensity - dt * 700);
  if (shake > 0) { cam.position.x += (Math.random() - 0.5) * 0.09 * shake; cam.position.y += (Math.random() - 0.5) * 0.09 * shake; cam.rotation.z += (Math.random() - 0.5) * 0.03 * shake; }
  cam.fov = 58 + shake * 5; cam.updateProjectionMatrix();
  cam.updateMatrixWorld();
  // 같은 편 이름표
  for (const [id, m] of mates) {
    const b = birds.get(id);
    if (!b || !play) { m.el.style.display = 'none'; continue; }
    tmp.set(b.x, 0.62 + 0.55 * b.starveA, -b.z).project(cam);
    const on = tmp.z < 1 && Math.abs(tmp.x) < 1.1 && Math.abs(tmp.y) < 1.1;
    m.el.style.display = on ? '' : 'none';
    if (on) { m.el.style.left = (tmp.x * 0.5 + 0.5) * 100 + '%'; m.el.style.top = (-tmp.y * 0.5 + 0.5) * 100 + '%'; }
  }
  // HUD
  if (play) {
    const t = Math.max(0, S.time | 0);
    $('timer').textContent = ((t / 60) | 0) + ':' + String(t % 60).padStart(2, '0');
    $('left').textContent = '남은 비둘기 ' + S.left + ' / ' + S.total;
    $('cd').textContent = S.phase === 'countdown' && S.cd > 0 ? S.cd : '';
    $('hint').textContent = watching() ? (TOUCH ? '화면을 누르면 다른 사람 시점으로 바뀝니다' : '클릭하거나 ← → 로 다른 사람 시점 보기') : '화면을 클릭하면 조작할 수 있어요';
    $('hint').style.display = watching() || ((bird || guard) && document.pointerLockElement !== $('c')) ? '' : 'none';
    $('status').style.display = bird || guard ? '' : 'none'; $('keys').style.display = bird || guard ? '' : 'none';
    $('gauges').style.display = bird ? '' : 'none';
    drawMini(bird, guard); layoutTouch();
    if (TOUCH) $('hint').style.display = watching() ? '' : 'none';
    if (bird) {
      $('statusText').textContent = S.full <= 0 ? '몸이 길어졌어요! 식빵을 먹으세요' : S.full < 28 ? '배고파요. 식빵을 찾으세요' : '';
      const hp = S.hp === undefined ? 2 : S.hp;
      $('hpBar').firstChild.style.width = Math.max(0, Math.min(100, hp * 50)) + '%';
      $('hpBar').firstChild.style.background = hp <= 1 ? 'var(--red)' : '#6fd66f';
      $('bar').firstChild.style.width = Math.max(0, Math.min(100, S.full)) + '%';
      $('bar').firstChild.style.background = S.full < 28 ? 'var(--red)' : 'var(--accent)';
    } else if (guard) $('statusText').textContent = '총알 ' + S.ammo + '발 · 검거 ' + S.catches + '명';
  }
  renderer.render(scene, cam);
}
requestAnimationFrame(frame);
loadAssets().catch((e) => { console.error(e); $('loading').textContent = '에셋을 불러오지 못했어요: ' + e.message; });
window.__gugu = { S, get G() { return G; }, GS, me, birds, crumbs, mates, guardShoot };   // 점검용
