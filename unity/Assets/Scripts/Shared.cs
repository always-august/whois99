// 서버(public/shared.js)와 같은 이동·충돌·덮치기 규칙.
using System.Collections.Generic;
using UnityEngine;

public static class Shared
{
    public const float Walk = 1.1f, Run = 2.6f, HopSpeed = 3.4f, HopTime = 0.5f, Turn = 5f, BirdR = 0.28f, PeckTime = 0.9f;
    public const float AtkRange = 1.45f, AtkCone = 0.9f, AtkCooldown = 3f, AtkTime = 0.4f, AtkLunge = 2.2f;
    public const float Snap = 1f / 15f;
    public const float GuardSpeed = 4.2f, GuardR = 0.4f, Eye = 1.5f, HitY = 0.3f, HitR = 0.42f;

    // 광선이 바닥이나 구조물에 닿는 거리 (서버 rayWorld 와 같은 규칙)
    public static float RayWorld(Vector3 o, Vector3 d, float max = 80f)
    {
        float best = max;
        if (d.y < -1e-6f) { float t = -o.y / d.y; if (t > 0 && t < best) best = t; }
        foreach (var b in Obstacles)
        {
            var mn = new Vector3(b.x - b.w / 2, 0, b.z - b.d / 2);
            var mx = new Vector3(b.x + b.w / 2, b.h, b.z + b.d / 2);
            float t0 = 0, t1 = best; bool ok = true;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(d[i]) < 1e-9f) { if (o[i] < mn[i] || o[i] > mx[i]) { ok = false; break; } }
                else
                {
                    float a = (mn[i] - o[i]) / d[i], c = (mx[i] - o[i]) / d[i];
                    if (a > c) { float t = a; a = c; c = t; }
                    if (a > t0) t0 = a;
                    if (c < t1) t1 = c;
                    if (t0 > t1) { ok = false; break; }
                }
            }
            if (ok && t0 < best) best = t0;
        }
        return best;
    }

    public static float RaySphere(Vector3 o, Vector3 d, Vector3 c, float r)
    {
        var l = c - o; float tca = Vector3.Dot(l, d);
        if (tca < 0) return -1;
        float d2 = l.sqrMagnitude - tca * tca;
        if (d2 > r * r) return -1;
        return tca - Mathf.Sqrt(r * r - d2);
    }

    public struct Box { public float x, z, w, d, h; }
    public static float Half = 20f;
    public static readonly List<Box> Obstacles = new List<Box>();

    public static void LoadMap()
    {
        var d = MiniJson.Parse(Resources.Load<TextAsset>("Vox/map").text).Obj();
        Half = d["half"].F();
        Obstacles.Clear();
        foreach (var o in d["obstacles"].Arr())
        {
            var b = o.Obj();
            Obstacles.Add(new Box { x = b["x"].F(), z = b["z"].F(), w = b["w"].F(), d = b["d"].F(), h = b["h"].F() });
        }
    }

    public static float AngDiff(float a, float b)
    {
        float d = (a - b) % (Mathf.PI * 2);
        if (d > Mathf.PI) d -= Mathf.PI * 2;
        if (d < -Mathf.PI) d += Mathf.PI * 2;
        return d;
    }

    // 원(반지름 r)을 옥상 경계와 장애물 밖으로 밀어낸다. minH 보다 낮은 장애물은 무시(카메라용).
    public static void Collide(ref float x, ref float z, float r, float minH = 0f)
    {
        float lim = Half - 0.25f - r;
        x = Mathf.Clamp(x, -lim, lim);
        z = Mathf.Clamp(z, -lim, lim);
        foreach (var o in Obstacles)
        {
            if (o.h < minH) continue;
            float hx = o.w / 2, hz = o.d / 2, dx = x - o.x, dz = z - o.z;
            float cx = Mathf.Clamp(dx, -hx, hx), cz = Mathf.Clamp(dz, -hz, hz);
            float ox = dx - cx, oz = dz - cz, d2 = ox * ox + oz * oz;
            if (d2 >= r * r) continue;
            if (d2 > 1e-9f)
            {
                float d = Mathf.Sqrt(d2);
                x = o.x + cx + ox / d * r;
                z = o.z + cz + oz / d * r;
            }
            else
            {
                float px = hx - Mathf.Abs(dx), pz = hz - Mathf.Abs(dz);
                if (px < pz) x = o.x + (dx >= 0 ? 1 : -1) * (hx + r);
                else z = o.z + (dz >= 0 ? 1 : -1) * (hz + r);
            }
        }
    }
}
