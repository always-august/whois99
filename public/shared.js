// 서버와 클라이언트가 함께 쓰는 맵 정의와 이동 규칙.
// 좌표: x, z 가 바닥 평면, y 가 위. heading h 의 전방은 (sin h, cos h).

import { MAP_DATA } from './map-data.js';

// 옥상 배치는 blender/build.py 가 만든 map-data.js 에서 온다 (중심 x,z / 크기 w,d / 높이 h).
export const MAP = MAP_DATA;

export const BIRD = {
  walk: 1.1,
  run: 2.6,
  hopSpeed: 3.4,
  hopTime: 0.5,
  turn: 5, // rad/s
  r: 0.28,
  peckTime: 0.9,
  hitY: 0.3,
  hitR: 0.42,
};

export const HUNTER = { speed: 4.2, r: 0.4, eye: 1.5 };

export function angDiff(a, b) {
  let d = (a - b) % (Math.PI * 2);
  if (d > Math.PI) d -= Math.PI * 2;
  if (d < -Math.PI) d += Math.PI * 2;
  return d;
}

// 원(반지름 r)을 옥상 경계와 장애물 밖으로 밀어낸다. p 를 직접 수정.
export function collide(p, r) {
  const lim = MAP.half - 0.25 - r;
  if (p.x > lim) p.x = lim;
  if (p.x < -lim) p.x = -lim;
  if (p.z > lim) p.z = lim;
  if (p.z < -lim) p.z = -lim;
  for (const o of MAP.obstacles) {
    const hx = o.w / 2, hz = o.d / 2;
    const dx = p.x - o.x, dz = p.z - o.z;
    const cx = Math.max(-hx, Math.min(hx, dx));
    const cz = Math.max(-hz, Math.min(hz, dz));
    const ox = dx - cx, oz = dz - cz;
    const d2 = ox * ox + oz * oz;
    if (d2 >= r * r) continue;
    if (d2 > 1e-9) {
      const d = Math.sqrt(d2);
      p.x = o.x + cx + (ox / d) * r;
      p.z = o.z + cz + (oz / d) * r;
    } else {
      // 중심이 상자 안: 가장 가까운 면으로
      const px = hx - Math.abs(dx), pz = hz - Math.abs(dz);
      if (px < pz) p.x = o.x + Math.sign(dx || 1) * (hx + r);
      else p.z = o.z + Math.sign(dz || 1) * (hz + r);
    }
  }
  return p;
}

// 광선이 바닥이나 장애물에 닿는 가장 가까운 거리. 없으면 max.
export function rayWorld(o, d, max = 80) {
  let best = max;
  if (d.y < -1e-6) {
    const t = -o.y / d.y;
    if (t > 0 && t < best) best = t;
  }
  for (const b of MAP.obstacles) {
    const min = [b.x - b.w / 2, 0, b.z - b.d / 2];
    const mx = [b.x + b.w / 2, b.h, b.z + b.d / 2];
    const oo = [o.x, o.y, o.z], dd = [d.x, d.y, d.z];
    let t0 = 0, t1 = best, ok = true;
    for (let i = 0; i < 3; i++) {
      if (Math.abs(dd[i]) < 1e-9) {
        if (oo[i] < min[i] || oo[i] > mx[i]) { ok = false; break; }
      } else {
        let a = (min[i] - oo[i]) / dd[i], c = (mx[i] - oo[i]) / dd[i];
        if (a > c) [a, c] = [c, a];
        if (a > t0) t0 = a;
        if (c < t1) t1 = c;
        if (t0 > t1) { ok = false; break; }
      }
    }
    if (ok && t0 < best) best = t0;
  }
  return best;
}

// 광선-구 교차. 맞으면 거리, 아니면 -1.
export function raySphere(o, d, cx, cy, cz, r) {
  const lx = cx - o.x, ly = cy - o.y, lz = cz - o.z;
  const tca = lx * d.x + ly * d.y + lz * d.z;
  if (tca < 0) return -1;
  const d2 = lx * lx + ly * ly + lz * lz - tca * tca;
  if (d2 > r * r) return -1;
  return tca - Math.sqrt(r * r - d2);
}

// 덮치기: 정면 가까이에 있는 새 한 마리를 고른다. 서버 판정과 클라이언트 표시가 같은 규칙을 쓴다.
export const ATK = { range: 1.45, cone: 0.9, cooldown: 3, time: 0.4, lunge: 2.2 };
export function pickTarget(self, birds) {
  let best = null, bd = ATK.range;
  for (const b of birds) {
    if (b.id === self.id) continue;
    const dx = b.x - self.x, dz = b.z - self.z, d = Math.hypot(dx, dz);
    if (d >= bd || Math.abs(angDiff(Math.atan2(dx, dz), self.h)) > ATK.cone) continue;
    bd = d; best = b;
  }
  return best;
}
