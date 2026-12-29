// 복셀 비둘기 한 마리: Blender 에서 만든 부품(몸통, 목, 머리, 날개, 다리)을 회전축에 맞춰 조립하고 움직인다.
using System.Collections.Generic;
using UnityEngine;

public class BirdView
{
    const float Scale = 1.17f;      // 기존 대비 1.3배
    static Dictionary<string, Vector3> pivots;
    static Material[] mats;
    static Material blobMat;
    static Mesh blobMesh;

    public readonly GameObject root;
    readonly Transform model, torso, neckT, neck, head, wingL, wingR, wingLOpen, wingROpen, legL, legR, blob;
    readonly Vector3 neckRest, headRel;
    bool spread;

    static void Init()
    {
        pivots = new Dictionary<string, Vector3>();
        var d = MiniJson.Parse(Resources.Load<TextAsset>("Vox/pigeon").text).Obj();
        foreach (var kv in d)
        {
            if (kv.Key.StartsWith("_")) continue;
            var p = kv.Value.Obj()["pivot"].Arr();
            pivots[kv.Key] = new Vector3(p[0].F(), p[1].F(), p[2].F());
        }
        mats = new Material[6];
        for (int i = 0; i < 6; i++) mats[i] = Resources.Load<Material>("Mat/Pigeon" + i);
        blobMat = Resources.Load<Material>("Mat/Blob");
        blobMesh = new Mesh();
        var v = new List<Vector3> { Vector3.zero };
        var t = new List<int>();
        for (int i = 0; i < 16; i++)
        {
            float a = i / 16f * Mathf.PI * 2;
            v.Add(new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)));
            t.Add(0); t.Add(1 + i); t.Add(1 + (i + 1) % 16);
        }
        blobMesh.SetVertices(v);
        blobMesh.SetTriangles(t, 0);
        blobMesh.RecalculateNormals();
    }

    static Transform Node(string name, Transform parent, Vector3 pos)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = pos;
        return t;
    }

    public BirdView(int variant, Transform parent)
    {
        if (pivots == null) Init();
        var mat = mats[Mathf.Abs(variant) % mats.Length];
        root = new GameObject("bird");
        root.transform.SetParent(parent, false);
        model = Node("model", root.transform, Vector3.zero);
        model.localScale = Vector3.one * Scale;
        // 몸통 묶음: 골반(다리 회전축)을 축으로 세울 수 있게 한다
        var hip = new Vector3(0, pivots["legL"].y, pivots["legL"].z);
        torso = Node("torso", model, hip);
        Transform Part(string name, Transform par, Vector3 pos)
        {
            var go = VoxMesh.Spawn("pigeon_" + name, mat, par);
            go.transform.localPosition = pos;
            return go.transform;
        }
        Part("body", torso, pivots["body"] - hip);
        neckRest = pivots["neck"] - hip;
        neckT = Node("neckT", torso, neckRest);
        neck = Part("neck", neckT, Vector3.zero);
        headRel = pivots["head"] - pivots["neck"];
        head = Part("head", neckT, headRel);
        wingL = Part("wingL", torso, pivots["wingL"] - hip); wingR = Part("wingR", torso, pivots["wingR"] - hip);
        wingLOpen = Part("wingL_open", torso, pivots["wingL_open"] - hip); wingROpen = Part("wingR_open", torso, pivots["wingR_open"] - hip);
        legL = Part("legL", model, pivots["legL"]); legR = Part("legR", model, pivots["legR"]);
        wingLOpen.gameObject.SetActive(false); wingROpen.gameObject.SetActive(false);
        var b = new GameObject("blob");
        b.transform.SetParent(root.transform, false);
        b.AddComponent<MeshFilter>().sharedMesh = blobMesh;
        var r = b.AddComponent<MeshRenderer>();
        r.sharedMaterial = blobMat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        blob = b.transform;
        blob.localPosition = new Vector3(0, 0.012f, 0);
    }

    public void Destroy() { Object.Destroy(root); }
    public void HideBlob() { blob.gameObject.SetActive(false); }

    // speed: m/s, phase: 걸음 위상, peckA/atkA/starve: 0..1 혼합값, hop/atk: 진행 시간(초) 또는 음수, flying: 날아가는 중
    // (웹 클라이언트 public/game.js 의 poseBird 와 같은 식)
    public void Pose(float x, float y, float z, float h, float speed, float phase, float peckA, float atkA, float hop, float atk, bool flying, float time, int id, float starve = 0f)
    {
        float mv = Mathf.Min(1f, speed / Shared.Walk), s = starve;
        float lift = 0f;
        if (hop >= 0) lift = Mathf.Sin(hop / Shared.HopTime * Mathf.PI) * 0.55f;
        if (atk >= 0) lift = Mathf.Sin(atk / Shared.AtkTime * Mathf.PI) * 0.22f;
        bool sp = hop >= 0 || atk >= 0 || flying;
        if (sp != spread)
        {
            spread = sp;
            wingL.gameObject.SetActive(!sp); wingR.gameObject.SetActive(!sp);
            wingLOpen.gameObject.SetActive(sp); wingROpen.gameObject.SetActive(sp);
        }
        float sw = Mathf.Sin(phase);
        if (spread)
        {
            float f = Mathf.Sin(time * 38f + id) * 50f;
            wingLOpen.localRotation = Quaternion.Euler(0, 0, f);
            wingROpen.localRotation = Quaternion.Euler(0, 0, -f);
        }
        else
        {
            // 굶주리면 날개를 팔처럼 벌리고 걸음에 맞춰 흔든다
            wingL.localRotation = Quaternion.Euler(-sw * 24f * s * mv, 0, 26f * s);
            wingR.localRotation = Quaternion.Euler(sw * 24f * s * mv, 0, -26f * s);
        }
        root.transform.localPosition = new Vector3(x, y, z);
        root.transform.localRotation = Quaternion.Euler(0, h * Mathf.Rad2Deg, 0);
        // 굶주림: 다리가 길어지고, 몸을 곧게 세우고, 목을 길게 빼고 사람처럼 걷는다
        float legLen = pivots["legL"].y, stretch = 2.2f * s;
        model.localPosition = new Vector3(0, lift + Mathf.Abs(sw) * (0.01f + 0.035f * s) * mv + legLen * stretch * Scale, 0);
        model.localRotation = Quaternion.Euler(0, 0, sw * 5f * s * mv);
        torso.localRotation = Quaternion.Euler(peckA * 16f * (1f - s) + atkA * 30f + (flying ? -25f : 0f) - s * 72f, 0, 0);
        neckT.localPosition = neckRest + new Vector3(0, 0, Mathf.Sin(phase * 2f) * 0.028f * mv * (1f - s));   // 고개 까딱
        neckT.localRotation = Quaternion.Euler(peckA * (52f + Mathf.Sin(time * 15f + id) * 22f + 60f * s) + atkA * 38f + s * 72f, 0, 0);
        neck.localScale = new Vector3(1f, 1f + 1.5f * s, 1f);
        head.localPosition = headRel + new Vector3(0, headRel.y * 1.5f * s, 0);
        float la = sw * (38f - 8f * s) * mv;
        legL.localRotation = Quaternion.Euler(la, 0, 0);
        legR.localRotation = Quaternion.Euler(-la, 0, 0);
        legL.localScale = legR.localScale = new Vector3(1f + 0.2f * s, 1f + stretch, 1f + 0.2f * s);
        blob.localScale = Vector3.one * 0.26f * (1f - lift * 0.7f);
    }
}
