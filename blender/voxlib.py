# 복셀 도구: 팔레트, 복셀 격자, 그리디 메셔, Blender 오브젝트 생성, Unity 용 메시 내보내기.
# 좌표: Blender X = 게임 x, Blender Y = 게임 z, Blender Z = 위.
import bpy, numpy as np, math, os, struct

rng = np.random.default_rng(7)


class Palette:
    """16x16 팔레트 텍스처. 재질마다 명암 단계(shade)를 여러 칸 차지한다."""

    def __init__(self):
        self.cols = [(0, 0, 0)]
        self.names = {}

    def add(self, name, rgb, shades=3, spread=0.06):
        base = len(self.cols)
        for k in range(shades):
            f = 1 + spread * ((k / max(1, shades - 1)) * 2 - 1) if shades > 1 else 1
            self.cols.append(tuple(min(1.0, max(0.0, c / 255 * f)) for c in rgb))
        self.names[name] = (base, shades)
        assert len(self.cols) <= 256, 'palette full'
        return base

    def idx(self, name, k=None):
        base, n = self.names[name]
        return base + (n // 2 if k is None else k % n)

    def image(self, name):
        img = bpy.data.images.new(name, 16, 16, alpha=False)
        px = np.zeros((256, 4), np.float32)
        px[:, 3] = 1
        px[: len(self.cols), :3] = np.array(self.cols, np.float32)
        img.pixels.foreach_set(px.reshape(-1))
        return img


def save_png(img, path):
    img.filepath_raw = path
    img.file_format = 'PNG'
    img.save()


class Grid:
    def __init__(self, pal, lo, hi, vs):
        self.pal, self.vs = pal, vs
        self.lo = np.array(lo, float)
        self.n = np.round((np.array(hi, float) - self.lo) / vs).astype(int)
        self.a = np.zeros(self.n, np.uint8)

    def i(self, v, axis):
        return int(round((v - self.lo[axis]) / self.vs))

    def sl(self, x0, x1, y0, y1, z0, z1):
        r = []
        for ax, (p, q) in enumerate(((x0, x1), (y0, y1), (z0, z1))):
            a, b = self.i(p, ax), self.i(q, ax)
            r.append(slice(max(0, a), max(0, min(self.n[ax], max(b, a + 1)))))
        return tuple(r)

    def shade(self, mat, shape, noise):
        base, n = self.pal.names[mat]
        if noise is True:
            return (base + rng.integers(0, n, shape)).astype(np.uint8)
        if noise is False or noise is None:
            return np.uint8(base + n // 2)
        return np.uint8(base + int(noise) % n)  # 정수: 고정 명암 단계

    def box(self, x0, x1, y0, y1, z0, z1, mat, noise=True):
        s = self.sl(x0, x1, y0, y1, z0, z1)
        if mat is None:
            self.a[s] = 0
        else:
            self.a[s] = self.shade(mat, self.a[s].shape, noise)
        return s

    def coords(self, s):
        """슬라이스 영역의 복셀 중심 좌표(미터) 격자."""
        ax = [self.lo[k] + (np.arange(s[k].start, s[k].stop) + 0.5) * self.vs for k in range(3)]
        return np.meshgrid(*ax, indexing='ij')

    def where(self, x0, x1, y0, y1, z0, z1, fn, mat, noise=True):
        """fn(X, Y, Z) 가 참인 복셀만 칠한다. mat=None 이면 지운다."""
        s = self.sl(x0, x1, y0, y1, z0, z1)
        X, Y, Z = self.coords(s)
        m = fn(X, Y, Z)
        reg = self.a[s]
        if mat is None:
            reg[m] = 0
        else:
            sh = self.shade(mat, reg.shape, noise)
            reg[m] = sh[m] if isinstance(sh, np.ndarray) else sh
        return s

    def cyl(self, cx, cy, r, z0, z1, mat, noise=True, inner=0):
        return self.where(cx - r, cx + r, cy - r, cy + r, z0, z1,
                          lambda X, Y, Z: ((X - cx) ** 2 + (Y - cy) ** 2 <= r * r) & ((X - cx) ** 2 + (Y - cy) ** 2 >= inner * inner), mat, noise)

    def ball(self, cx, cy, cz, rx, ry, rz, mat, noise=True):
        return self.where(cx - rx, cx + rx, cy - ry, cy + ry, cz - rz, cz + rz,
                          lambda X, Y, Z: ((X - cx) / rx) ** 2 + ((Y - cy) / ry) ** 2 + ((Z - cz) / rz) ** 2 <= 1, mat, noise)


def quads(a, vs, lo):
    """복셀 격자 → 보이는 면만, 같은 색끼리 2D 로 합친 사각형들. (P[Q,4,3] 미터, C[Q] 팔레트 번호)"""
    Ps, Cs = [], []
    for axis in range(3):
        t = np.moveaxis(a, axis, 0)
        others = [k for k in range(3) if k != axis]
        for sign in (1, -1):
            nb = np.zeros_like(t)
            if sign > 0:
                nb[:-1] = t[1:]
            else:
                nb[1:] = t[:-1]
            col = np.where(nb == 0, t, 0)
            if not col.any():
                continue
            prev = np.zeros_like(col); prev[:, :, 1:] = col[:, :, :-1]
            nxt = np.zeros_like(col); nxt[:, :, :-1] = col[:, :, 1:]
            n, u, v0 = np.nonzero((col != 0) & (col != prev))
            v1 = np.nonzero((col != 0) & (col != nxt))[2]
            c = col[n, u, v0]
            del prev, nxt, col, nb
            order = np.lexsort((u, c, v1, v0, n))
            n, u, v0, v1, c = (x[order] for x in (n, u, v0, v1, c))
            brk = np.ones(len(n), bool)
            brk[1:] = (n[1:] != n[:-1]) | (v0[1:] != v0[:-1]) | (v1[1:] != v1[:-1]) | (c[1:] != c[:-1]) | (u[1:] != u[:-1] + 1)
            s = np.nonzero(brk)[0]
            e = np.append(s[1:], len(n)) - 1
            n, u0, u1, v0, v1, c = n[s], u[s], u[e] + 1, v0[s], v1[s] + 1, c[s]
            nn = n + (1 if sign > 0 else 0)
            P = np.stack([np.stack([nn, u0, v0], 1), np.stack([nn, u1, v0], 1), np.stack([nn, u1, v1], 1), np.stack([nn, u0, v1], 1)], 1).astype(np.float32)
            xyz = np.empty_like(P)
            xyz[:, :, axis] = P[:, :, 0]
            xyz[:, :, others[0]] = P[:, :, 1]
            xyz[:, :, others[1]] = P[:, :, 2]
            if (sign > 0) != (axis != 1):
                xyz = xyz[:, ::-1]
            Ps.append(xyz * vs + np.array(lo, np.float32))
            Cs.append(c)
    if not Ps:
        return np.zeros((0, 4, 3), np.float32), np.zeros(0, np.uint8)
    return np.concatenate(Ps), np.concatenate(Cs)


def grid_quads(g):
    return quads(g.a, g.vs, g.lo)


def make_obj(name, P, C, mat, collection=None):
    Q = len(P)
    me = bpy.data.meshes.new(name)
    me.vertices.add(Q * 4)
    me.vertices.foreach_set('co', np.ascontiguousarray(P, np.float32).reshape(-1))
    me.loops.add(Q * 4)
    me.loops.foreach_set('vertex_index', np.arange(Q * 4, dtype=np.int32))
    me.polygons.add(Q)
    me.polygons.foreach_set('loop_start', np.arange(0, Q * 4, 4, dtype=np.int32))
    uv = me.uv_layers.new(name='UVMap')
    C = C.astype(np.int32)
    uvs = np.stack([((C % 16) + 0.5) / 16, ((C // 16) + 0.5) / 16], 1).repeat(4, 0).astype(np.float32)
    uv.data.foreach_set('uv', uvs.reshape(-1))
    me.update()
    me.validate()
    assert len(me.polygons) == Q, (name, len(me.polygons), Q)
    me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    (collection or bpy.context.scene.collection).objects.link(ob)
    return ob


def palette_material(name, img, emission=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes['Principled BSDF']
    tex = nt.nodes.new('ShaderNodeTexImage')
    tex.image = img
    tex.interpolation = 'Closest'
    nt.links.new(tex.outputs['Color'], bsdf.inputs['Base Color'])
    bsdf.inputs['Roughness'].default_value = 0.8
    return m


def export_mesh(ob, path):
    """Blender 메시 → Unity 용 바이너리. (x, y, z) → (x, z, y) 로 뒤집으므로 삼각형 감는 방향도 뒤집는다."""
    me = ob.data
    me.calc_loop_triangles()
    nl = len(me.loops)
    vi = np.empty(nl, np.int32); me.loops.foreach_get('vertex_index', vi)
    co = np.empty(len(me.vertices) * 3, np.float32); me.vertices.foreach_get('co', co)
    pos = co.reshape(-1, 3)[vi][:, [0, 2, 1]]
    uv = np.empty(nl * 2, np.float32); me.uv_layers[0].data.foreach_get('uv', uv)
    tri = np.empty(len(me.loop_triangles) * 3, np.int32); me.loop_triangles.foreach_get('loops', tri)
    tri = tri.reshape(-1, 3)[:, [0, 2, 1]]
    with open(path, 'wb') as f:
        f.write(b'VXM1')
        f.write(struct.pack('<ii', nl, tri.size))
        f.write(np.ascontiguousarray(pos, '<f4').tobytes())
        f.write(np.ascontiguousarray(uv, '<f4').tobytes())
        f.write(np.ascontiguousarray(tri, '<u4').tobytes())
    return nl, tri.shape[0]
