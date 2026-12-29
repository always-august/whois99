// blender/voxlib.py 의 export_mesh 가 쓴 VXM1 바이너리를 Unity Mesh 로 읽는다.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public static class VoxMesh
{
    static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();

    public static Mesh Load(string name)
    {
        if (cache.TryGetValue(name, out var m)) return m;
        var ta = Resources.Load<TextAsset>("Vox/" + name);
        if (ta == null) { Debug.LogError("복셀 메시 없음: " + name); return null; }
        byte[] b = ta.bytes;
        int nv = BitConverter.ToInt32(b, 4), ni = BitConverter.ToInt32(b, 8);
        var pos = new Vector3[nv];
        var uv = new Vector2[nv];
        var idx = new int[ni];
        var f = new float[nv * 3];
        Buffer.BlockCopy(b, 12, f, 0, nv * 12);
        for (int i = 0; i < nv; i++) pos[i] = new Vector3(f[i * 3], f[i * 3 + 1], f[i * 3 + 2]);
        var g = new float[nv * 2];
        Buffer.BlockCopy(b, 12 + nv * 12, g, 0, nv * 8);
        for (int i = 0; i < nv; i++) uv[i] = new Vector2(g[i * 2], g[i * 2 + 1]);
        Buffer.BlockCopy(b, 12 + nv * 20, idx, 0, ni * 4);
        m = new Mesh { name = name, indexFormat = nv > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        m.vertices = pos;
        m.uv = uv;
        m.triangles = idx;
        m.RecalculateNormals();
        m.RecalculateBounds();
        m.UploadMeshData(true);
        cache[name] = m;
        Resources.UnloadAsset(ta);
        return m;
    }

    public static GameObject Spawn(string name, Material mat, Transform parent, bool shadows = true)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = Load(name);
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return go;
    }
}
