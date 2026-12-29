// 누구구구: Unity 클라이언트. 월드를 조립하고, 서버와 통신하고, 입력·카메라·HUD 를 맡는다.
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class Game : MonoBehaviour
{
    enum Scr { Menu, Create, Find, Lobby, Play, Result }

    class Bird
    {
        public int id; public BirdView v;
        public float x, z, h, px, pz, ph, tx, tz, th, t = 1, speed, peckA, atkA, hop = -1, atk = -1, phase, fly = -1, y, starveA;
        public bool peck, starve;
    }
    class Fx { public Transform tr; public Vector3 vel, size = Vector3.one * 0.05f; public float life, max, grav; public bool beam; }
    class Feed { public string text; public float until; }
    class Reveal { public string name, status, by; public int birdId, catches, score; }

    // ---- 상태
    Scr scr = Scr.Menu;
    Net net;
    int myId, hostId, birdId, lives = 3, catches, timeLeft, left, total, cd, nPlayers = 1, bots = 3;
    string myName = "", code = "", role = "none", phase = "lobby", error = "";
    string inName = "", inRoom = "", inServer = "localhost:3000";
    string nick = ""; bool nickEdited;      // 대기실에서 바꾸는 닉네임
    // 건물 경비
    GuardView gv;
    // 경비는 여러 명일 수 있다. gx, gz 같은 값은 내가 조종하거나 보고 있는 경비(mainGuard)이고 나머지는 others 에 둔다
    class OG { public GuardView v; public float x, z, yaw, pitch, tx, tz, tyaw, tpitch, phase, speed, recoil; }
    readonly Dictionary<int, OG> others = new Dictionary<int, OG>();
    int mainGuard, inGuards = 1, roomGuards = 1;
    void SwapMain(int pid)
    {
        if (pid == mainGuard || !others.TryGetValue(pid, out var o)) return;
        others.Remove(pid);
        others[mainGuard] = new OG { v = gv, x = gx, z = gz, yaw = gyaw, pitch = gpitch, tx = gtx, tz = gtz, tyaw = gtyaw, tpitch = gtpitch, phase = gphase, speed = gspeed, recoil = recoil };
        gv = o.v; gx = o.x; gz = o.z; gyaw = o.yaw; gpitch = o.pitch; gtx = o.tx; gtz = o.tz; gtyaw = o.tyaw; gtpitch = o.tpitch; gphase = o.phase; gspeed = o.speed; recoil = o.recoil;
        mainGuard = pid;
    }
    string guardName = "", wantRole = "random";
    int ammo;
    float gx, gz, gyaw, gpitch, gtx, gtz, gtyaw, gtpitch, gphase, gspeed, shotCd, recoil;
    AudioClip bangClip;
    bool IsGuard => role == "guard";
    bool fpv;            // 경비 1인칭 시점
    float shake;
    Light flash;
    // 방 만들기 / 방 찾기
    static readonly string[] MapIds = { "rooftop" }, MapNames = { "고층 빌딩 옥상" };
    string inTitle = "", roomTitle = "", pendingMsg = "", copied = "";
    int inMax = 10, inMap, roomMax = 10, inTime = 180, roomTime = 180, roomBots;
    bool goingHome;
    readonly Dictionary<int, string> mates = new Dictionary<int, string>();   // 같은 편 비둘기: 새 id → 이름
    string endSide = "";
    bool mapOpen;
    Scr formScr = Scr.Menu;
    GUIStyle sBtn2, sDrop, sCode, sCenter, sTouch;
    // 초대 링크: 웹 주소(브라우저에서 바로 입장). 앱은 gugu://서버/번호 링크도 받는다.
    string RoomLink
    {
        get
        {
            string h = inServer.Trim();
            bool secure = h.StartsWith("https://") || h.StartsWith("wss://") || (!h.Contains("://") && !h.Contains(":") && !h.StartsWith("localhost"));
            foreach (var pre in new[] { "https://", "http://", "wss://", "ws://" }) if (h.StartsWith(pre)) h = h.Substring(pre.Length);
            return (secure ? "https://" : "http://") + h.TrimEnd('/') + "/?room=" + code;
        }
    }
    // 모바일 조작 (왼쪽 조이스틱, 오른쪽 버튼)
    bool touchUI, runHeld;
    Vector2 stick, stickOrigin, lookPrev;
    int stickId = -1, lookId = -1, runId = -1;
    float insL, insR, pressFlash;
    string pressed = "";
    Texture2D texCircle;
    struct TBtn { public Rect r; public string id, label; }
    readonly List<TBtn> tbtns = new List<TBtn>();
    // 프레임 유지
    Light sun;
    Bloom bloom;
    float fpsAcc, fpsWin = 60, fpsMin = 999, fpsSum, lowT;
    int fpsFrames, fpsN, quality;
    bool showFps;
    bool alive, botsTouched;
    float full;
    int hp = 2;      // 남은 체력. 총에 두 번 맞으면 잡힌다
    readonly List<(int id, string name)> lobby = new List<(int, string)>();
    readonly Dictionary<int, Bird> birds = new Dictionary<int, Bird>();
    readonly List<Bird> leaving = new List<Bird>();
    readonly Dictionary<int, GameObject> crumbs = new Dictionary<int, GameObject>();
    readonly List<Fx> fx = new List<Fx>();
    readonly List<Feed> feed = new List<Feed>();
    List<Reveal> reveal = new List<Reveal>();
    List<string> winners = new List<string>();
    string endWhy = "";
    // 내 비둘기
    float mx, mz, mh, peckT, hopT = -1, atkT = -1, atkCd, hopCd, cooCd, yaw, pitch = -0.3f, sendAcc;

    Camera cam;
    Transform world, ring;
    Material flatMat;
    MaterialPropertyBlock mpb;
    AudioClip cooClip, flapClip, stepClip, eatClip, peckClip, hitClip;
    Font font;
    GUIStyle sLabel, sTitle, sBox, sBtn, sField, sBig, sSmall, sCard;
    Texture2D texDark, texPaper, texYellow, texRed, texGreen, texInk;

    bool PlayingBird => role == "pigeon" && alive;
    // 관전: 남아 있는 플레이어 명단(이름, 새 번호. 경비는 0)과 지금 보고 있는 사람
    readonly List<(string name, int id)> specList = new List<(string, int)>();
    int specI;
    // 왼쪽 참가자 현황: 번호, 이름, 상태(g 경비, p 비둘기, x 잡힘, s 관전)
    readonly List<(int id, string name, string st)> whoList = new List<(int, string, string)>();
    bool Watching => scr == Scr.Play && !PlayingBird && !IsGuard && specList.Count > 0;
    void SpecNext(int d) { if (specList.Count > 0) specI = (specI + d + specList.Count) % specList.Count; }
    // 비둘기 둘레를 마우스로 자유롭게 도는 카메라. 위로 올려다볼 수도 있다.
    void OrbitCam(float x, float z, float dt)
    {
        var f = CamFwd; const float dist = 2.4f;
        float cx = x - f.x * dist, cz = z - f.z * dist, cy = Mathf.Max(0.12f, 0.42f - f.y * dist);
        Shared.Collide(ref cx, ref cz, 0.3f, cy + 0.2f);
        cam.transform.position = Vector3.Lerp(cam.transform.position, new Vector3(cx, cy, cz), Mathf.Min(1, dt * 18));
        if (f.y > 0) cam.transform.rotation = Quaternion.LookRotation(f); else cam.transform.LookAt(new Vector3(x, 0.42f, z));
    }
    bool Busy => hopT >= 0 || atkT >= 0;
    static string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    // ============================================================ 월드
    void Start()
    {
        Application.runInBackground = true;
        var cargs = System.Environment.GetCommandLineArgs();
        touchUI = Application.isMobilePlatform || cargs.Contains("-touch");
        showFps = cargs.Contains("-fps") || cargs.Contains("-autotest");
        if (Application.isMobilePlatform)
        {
            // 모바일: 가로 고정, 세로 해상도 720 으로 제한해 발열과 프레임 저하를 막는다
            Screen.orientation = ScreenOrientation.LandscapeLeft;
            Screen.autorotateToPortrait = Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = Screen.autorotateToLandscapeRight = true;
            Screen.orientation = ScreenOrientation.AutoRotation;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            int sw = Mathf.Max(Screen.width, Screen.height), sh = Mathf.Min(Screen.width, Screen.height);
            if (sh > 720) Screen.SetResolution(Mathf.RoundToInt(sw * 720f / sh), 720, true);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            quality = 1;
        }
        else
        {
            QualitySettings.vSyncCount = 1; Application.targetFrameRate = 120;
            // 레티나처럼 픽셀이 많은 화면은 처음부터 렌더 해상도를 낮춰 시작한다
            long px = (long)Screen.width * Screen.height;
            quality = px > 3500000 ? 2 : px > 2300000 ? 1 : 0;
        }
        Application.deepLinkActivated += OnLink;
        if (!string.IsNullOrEmpty(Application.absoluteURL)) OnLink(Application.absoluteURL);
        Shared.LoadMap();
        mpb = new MaterialPropertyBlock();
        flatMat = Resources.Load<Material>("Mat/Flat");
        world = new GameObject("World").transform;
        var wm = Resources.Load<Material>("Mat/VoxelWorld");
        VoxMesh.Spawn("roof", wm, world);
        VoxMesh.Spawn("city", wm, world, false);      // 먼 도시는 그림자를 드리우지 않는다 (가장 큰 부하)
        if (Resources.Load<TextAsset>("Vox/mountains") != null) VoxMesh.Spawn("mountains", wm, world, false);
        // 주변 풍경 대신 건물 아래로 구름 바다를 깐다
        var clouds = GameObject.CreatePrimitive(PrimitiveType.Plane);
        Destroy(clouds.GetComponent<Collider>());
        clouds.transform.SetParent(world, false);
        clouds.transform.localPosition = new Vector3(0, -38f, 0);
        clouds.transform.localScale = Vector3.one * 600f;
        var cr = clouds.GetComponent<MeshRenderer>();
        cr.sharedMaterial = flatMat; cr.shadowCastingMode = ShadowCastingMode.Off; cr.receiveShadows = false;
        mpb.SetColor("_BaseColor", new Color(0.93f, 0.95f, 0.98f));
        cr.SetPropertyBlock(mpb);

        var lg = new GameObject("Sun").AddComponent<Light>();
        lg.type = LightType.Directional;
        lg.color = new Color(1f, 0.93f, 0.82f);
        lg.intensity = 1.55f;
        lg.shadows = LightShadows.Soft;
        lg.shadowStrength = 0.85f;
        lg.transform.rotation = Quaternion.Euler(36f, -152f, 0f);
        RenderSettings.sun = lg; sun = lg;
        RenderSettings.skybox = Resources.Load<Material>("Mat/Sky");
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.60f, 0.70f, 0.88f);
        RenderSettings.ambientEquatorColor = new Color(0.66f, 0.66f, 0.66f);
        RenderSettings.ambientGroundColor = new Color(0.36f, 0.35f, 0.33f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.0045f;
        RenderSettings.fogColor = new Color(0.80f, 0.86f, 0.93f);

        cam = new GameObject("Camera").AddComponent<Camera>();
        cam.tag = "MainCamera";
        cam.nearClipPlane = 0.05f; cam.farClipPlane = 4000f; cam.fieldOfView = 58f; cam.allowHDR = true;
        cam.gameObject.AddComponent<AudioListener>();
        var cd2 = cam.GetUniversalAdditionalCameraData();
        cd2.renderPostProcessing = true;

        var vol = new GameObject("Post").AddComponent<Volume>();
        vol.isGlobal = true;
        var prof = ScriptableObject.CreateInstance<VolumeProfile>();
        vol.profile = prof;
        prof.Add<Tonemapping>(true).mode.Override(TonemappingMode.Neutral);
        var bl = prof.Add<Bloom>(true); bl.intensity.Override(0.3f); bl.threshold.Override(1.05f); bloom = bl;
        ApplyQuality();
        var ca = prof.Add<ColorAdjustments>(true); ca.postExposure.Override(0.1f); ca.contrast.Override(12f); ca.saturation.Override(8f);
        prof.Add<Vignette>(true).intensity.Override(0.2f);

        ring = MakeRing();
        cooClip = MakeCoo(); flapClip = MakeFlap(); bangClip = MakeBang();
        stepClip = MakeStep(); eatClip = MakeEat(); peckClip = MakePeck(); hitClip = MakeHit();
        font = Font.CreateDynamicFontFromOSFont(new[] { "Apple SD Gothic Neo", "AppleGothic", "Malgun Gothic", "Noto Sans CJK KR", "Arial" }, 18);
        inName = PlayerPrefs.GetString("name", "");
        inServer = PlayerPrefs.GetString("server", "localhost:3000");
        // 메뉴 배경용 비둘기
        var rnd = new System.Random(3);
        for (int i = 0; i < 16; i++) AddBird(-1 - i, (float)(rnd.NextDouble() - 0.5) * 16f + 5f, (float)(rnd.NextDouble() - 0.5) * 14f + 8f, (float)rnd.NextDouble() * 6.28f, i);
    }

    Transform MakeRing()
    {
        var m = new Mesh();
        var v = new List<Vector3>(); var t = new List<int>();
        const int n = 28;
        for (int i = 0; i < n; i++)
        {
            float a = i / (float)n * Mathf.PI * 2;
            v.Add(new Vector3(Mathf.Sin(a) * 0.30f, 0, Mathf.Cos(a) * 0.30f));
            v.Add(new Vector3(Mathf.Sin(a) * 0.38f, 0, Mathf.Cos(a) * 0.38f));
            int a0 = i * 2, b0 = ((i + 1) % n) * 2;
            t.AddRange(new[] { a0, a0 + 1, b0 + 1, a0, b0 + 1, b0 });
        }
        m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals();
        var go = new GameObject("Ring");
        go.AddComponent<MeshFilter>().sharedMesh = m;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = Resources.Load<Material>("Mat/Ring");
        r.shadowCastingMode = ShadowCastingMode.Off;
        go.SetActive(false);
        return go.transform;
    }

    AudioClip MakeCoo()
    {
        const int sr = 22050; int n = (int)(sr * 0.65f);
        var d = new float[n]; float ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr, f, env;
            if (t < 0.28f) { f = Mathf.Lerp(330, 400, t / 0.28f); env = Mathf.Sin(t / 0.28f * Mathf.PI); }
            else if (t > 0.34f && t < 0.62f) { float u = (t - 0.34f) / 0.28f; f = Mathf.Lerp(370, 290, u); env = Mathf.Sin(u * Mathf.PI); }
            else { f = 300; env = 0; }
            f += Mathf.Sin(t * 28 * 6.283f) * 22;
            ph += f / sr * 6.283f;
            d[i] = Mathf.Sin(ph) * env * 0.5f;
        }
        var c = AudioClip.Create("coo", n, 1, sr, false); c.SetData(d, 0); return c;
    }

    AudioClip MakeFlap()
    {
        const int sr = 22050; int n = (int)(sr * 0.45f);
        var d = new float[n]; var r = new System.Random(5); float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr;
            lp = Mathf.Lerp(lp, (float)r.NextDouble() * 2 - 1, 0.25f);
            d[i] = lp * (Mathf.Sin(t * 17 * 6.283f) > 0 ? 1f : 0.15f) * Mathf.Exp(-t * 5f) * 0.9f;
        }
        var c = AudioClip.Create("flap", n, 1, sr, false); c.SetData(d, 0); return c;
    }

    AudioClip MakeBang()
    {
        const int sr = 22050; int n = (int)(sr * 0.9f);
        var d = new float[n]; var r = new System.Random(9); float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr;
            lp = Mathf.Lerp(lp, (float)r.NextDouble() * 2 - 1, 0.5f);
            float crack = lp * Mathf.Exp(-t * 22f) * 1.6f;                                        // 날카로운 파열음
            float boom = Mathf.Sin(6.283f * (55f * t + 60f * (1 - Mathf.Exp(-t * 18f)) / 18f)) * Mathf.Exp(-t * 9f) * 1.1f;   // 묵직한 저음
            float tail = lp * Mathf.Exp(-t * 4.5f) * 0.28f;                                       // 옥상에 퍼지는 잔향
            d[i] = Mathf.Clamp(crack + boom + tail, -1f, 1f);
        }
        var c = AudioClip.Create("bang", n, 1, sr, false); c.SetData(d, 0); return c;
    }

    // 구둣발 소리: 낮은 쿵 + 짧은 마찰음
    AudioClip MakeStep()
    {
        const int sr = 22050; int n = (int)(sr * 0.16f);
        var d = new float[n]; var r = new System.Random(3); float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr;
            lp = Mathf.Lerp(lp, (float)r.NextDouble() * 2 - 1, 0.35f);
            d[i] = Mathf.Sin(6.283f * (70f * t + 90f * (1 - Mathf.Exp(-t * 40f)) / 40f)) * Mathf.Exp(-t * 34f) * 0.9f + lp * Mathf.Exp(-t * 60f) * 0.45f;
        }
        var c = AudioClip.Create("step", n, 1, sr, false); c.SetData(d, 0); return c;
    }

    // 식빵 먹는 소리: 바삭한 소리 세 번
    AudioClip MakeEat()
    {
        const int sr = 22050; int n = (int)(sr * 0.42f);
        var d = new float[n]; var r = new System.Random(11); float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr, u = t % 0.13f;
            float w = (float)r.NextDouble() * 2 - 1;
            lp = Mathf.Lerp(lp, w, 0.3f);
            d[i] = (w - lp) * Mathf.Exp(-u * 55f) * 0.7f;
        }
        var c = AudioClip.Create("eat", n, 1, sr, false); c.SetData(d, 0); return c;
    }

    // 부리로 바닥을 쪼는 소리
    AudioClip MakePeck()
    {
        const int sr = 22050; int n = (int)(sr * 0.07f);
        var d = new float[n];
        for (int i = 0; i < n; i++) { float t = i / (float)sr; d[i] = Mathf.Sin(6.283f * 1500f * t) * Mathf.Exp(-t * 110f) * 0.5f + Mathf.Sin(6.283f * 640f * t) * Mathf.Exp(-t * 70f) * 0.35f; }
        var c = AudioClip.Create("peck", n, 1, sr, false); c.SetData(d, 0); return c;
    }

    // 총에 맞은 소리: 둔탁한 퍽 + 놀란 울음
    AudioClip MakeHit()
    {
        const int sr = 22050; int n = (int)(sr * 0.35f);
        var d = new float[n]; float ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr;
            ph += Mathf.Lerp(900f, 420f, t / 0.35f) / sr * 6.283f;
            d[i] = Mathf.Sin(6.283f * 110f * t) * Mathf.Exp(-t * 30f) * 0.8f + Mathf.Sin(ph + Mathf.Sin(t * 60f * 6.283f) * 1.5f) * Mathf.Sin(Mathf.Clamp01(t / 0.3f) * Mathf.PI) * 0.35f;
        }
        var c = AudioClip.Create("hit", n, 1, sr, false); c.SetData(d, 0); return c;
    }

    void Sfx(AudioClip c, float x, float z, float vol = 1f)
    {
        float d = Vector3.Distance(cam.transform.position, new Vector3(x, 0.2f, z));
        float v = Mathf.Pow(Mathf.Clamp01(1 - d / 26f), 1.5f) * vol;
        if (v > 0.02f) AudioSource.PlayClipAtPoint(c, cam.transform.position + (new Vector3(x, 0.2f, z) - cam.transform.position).normalized * 0.5f, v);
    }

    // ============================================================ 새, 식빵, 입자
    Bird AddBird(int id, float x, float z, float h, int variant)
    {
        var b = new Bird { id = id, v = new BirdView(variant, world), x = x, z = z, h = h, px = x, pz = z, ph = h, tx = x, tz = z, th = h, phase = Random.value * 9f };
        birds[id] = b;
        return b;
    }

    void ClearRound()
    {
        foreach (var b in birds.Values) b.v.Destroy();
        birds.Clear();
        foreach (var b in leaving) b.v.Destroy();
        leaving.Clear();
        foreach (var c in crumbs.Values) Destroy(c);
        crumbs.Clear();
        foreach (var f in fx) Destroy(f.tr.gameObject);
        fx.Clear();
        if (gv != null) { gv.Destroy(); gv = null; }
        foreach (var o in others.Values) o.v.Destroy();
        others.Clear();
        ring.gameObject.SetActive(false);
    }

    GameObject Cube(Vector3 pos, float size, Color col, bool shadow)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(world, false);
        go.transform.localPosition = pos;
        go.transform.localScale = Vector3.one * size;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = flatMat;
        r.shadowCastingMode = shadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
        mpb.SetColor("_BaseColor", col);
        r.SetPropertyBlock(mpb);
        return go;
    }

    void AddCrumb(int id, float x, float z)
    {
        if (crumbs.ContainsKey(id)) return;
        // 식빵 한 장: 갈색 테두리 안에 흰 속살, 위쪽이 살짝 넓다
        var go = new GameObject("Bread");
        go.transform.SetParent(world, false);
        go.transform.localPosition = new Vector3(x, 0, z);
        go.transform.localRotation = Quaternion.Euler(0, id * 37f, 0);
        var crust = new Color(0.71f, 0.44f, 0.18f); var crumb = new Color(0.96f, 0.90f, 0.76f);
        void Part(float px, float py, float pz, float sx, float sy, float sz, Color col)
        {
            var seg = Cube(Vector3.zero, 1f, col, true);
            seg.transform.SetParent(go.transform, false);
            seg.transform.localPosition = new Vector3(px, py, pz);
            seg.transform.localScale = new Vector3(sx, sy, sz);
        }
        Part(0, 0.020f, -0.03f, 0.24f, 0.040f, 0.22f, crust);
        Part(0, 0.020f, 0.10f, 0.29f, 0.040f, 0.10f, crust);
        Part(0, 0.022f, -0.025f, 0.20f, 0.042f, 0.19f, crumb);
        Part(0, 0.022f, 0.095f, 0.25f, 0.042f, 0.07f, crumb);
        crumbs[id] = go;
    }

    void Puff(float x, float y, float z, Color col, int n, float sp)
    {
        for (int i = 0; i < n; i++)
        {
            var go = Cube(new Vector3(x, y, z), 0.05f, col, false);
            fx.Add(new Fx { tr = go.transform, life = 0.7f, max = 0.7f, grav = 5f, vel = new Vector3((Random.value - 0.5f) * sp * 2, Random.value * sp + 0.5f, (Random.value - 0.5f) * sp * 2) });
        }
    }

    void FlyAway(int id)
    {
        if (!birds.TryGetValue(id, out var b)) return;
        birds.Remove(id); mates.Remove(id);
        b.fly = 0; b.v.HideBlob();
        leaving.Add(b);
        Sfx(flapClip, b.x, b.z);
        Puff(b.x, 0.3f, b.z, new Color(0.87f, 0.89f, 0.9f), 10, 1.6f);
    }

    void Say(string text) { feed.Add(new Feed { text = text, until = Time.time + 4.5f }); if (feed.Count > 4) feed.RemoveAt(0); }

    // ============================================================ 네트워크
    void Send(string json) { net?.Send(json); }

    // 초대 링크 gugu://서버주소/입장번호
    void OnLink(string url)
    {
        if (!url.StartsWith("gugu://") || myId != 0) return;
        var rest = url.Substring(7).TrimEnd('/');
        int k = rest.LastIndexOf('/');
        if (k <= 0) return;
        inServer = rest.Substring(0, k);
        inRoom = new string(rest.Substring(k + 1).Where(char.IsDigit).Take(6).ToArray());
        error = ""; Show(Scr.Find);
    }

    // 프레임이 떨어지면 화질을 단계적으로 낮춰 30fps 이상을 지킨다
    void ApplyQuality()
    {
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp == null) return;
        float[] scale = { 1f, 0.9f, 0.75f, 0.6f, 0.5f };
        float[] shadow = { 80f, 60f, 45f, 30f, 0f };
        int q = Mathf.Clamp(quality, 0, 4);
        urp.renderScale = scale[q];
        urp.shadowDistance = Mathf.Max(1f, shadow[q]);
        if (sun != null) sun.shadows = q >= 4 ? LightShadows.None : q >= 2 ? LightShadows.Hard : LightShadows.Soft;
        if (bloom != null) bloom.active = q < 3;
        if (cam != null) cam.farClipPlane = q >= 3 ? 1800f : 4000f;
        RenderSettings.fogDensity = 0.0045f;
        if (q >= 2)
        {
            try
            {
                var f = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                foreach (var rd in (ScriptableRendererData[])f.GetValue(urp))
                    foreach (var feat in rd.rendererFeatures) if (feat != null && feat.GetType().Name.Contains("AmbientOcclusion")) feat.SetActive(false);
            }
            catch (System.Exception) { }
        }
    }

    void FpsWatch()
    {
        fpsAcc += Time.unscaledDeltaTime; fpsFrames++;
        if (fpsAcc < 0.5f) return;
        fpsWin = fpsFrames / fpsAcc; fpsAcc = 0; fpsFrames = 0;
        if (Time.timeSinceLevelLoad < 3f) return;          // 로딩 직후는 제외
        if (scr == Scr.Play) { fpsMin = Mathf.Min(fpsMin, fpsWin); fpsSum += fpsWin; fpsN++; }
        lowT = fpsWin < 40f ? lowT + 0.5f : 0f;
        if ((lowT >= 1.5f || fpsWin < 30f) && quality < 4) { quality++; lowT = 0; ApplyQuality(); Debug.Log("[fps] " + fpsWin.ToString("0") + "fps → 화질 단계 " + quality); }
    }

    // ---- 터치 조작
    void LayoutTouch()
    {
        float sc = Screen.height / 900f, w = Screen.width / sc;
        var sa = Screen.safeArea;
        insL = sa.xMin / sc; insR = (Screen.width - sa.xMax) / sc;
        tbtns.Clear();
        float R = w - insR;
        // 오른쪽 아래에 한 줄로 늘어놓는다. 가장 자주 쓰는 버튼이 맨 오른쪽
        var ids = IsGuard ? new[] { ("fire", "사격"), ("run", "달리기"), ("view", fpv ? "3인칭" : "1인칭") }
                          : new[] { ("peck", "쪼기"), ("run", "빨리"), ("hop", "푸드덕"), ("coo", "구구") };
        float bx = R - 24;
        for (int i = 0; i < ids.Length; i++)
        {
            float sz = i == 0 ? 132 : 108;
            bx -= sz;
            tbtns.Add(new TBtn { id = ids[i].Item1, label = ids[i].Item2, r = new Rect(bx, 900 - 28 - sz, sz, sz) });
            bx -= 14;
        }
    }

    void Press(string id)
    {
        pressed = id; pressFlash = 0.15f;
        switch (id)
        {
            case "atk": DoAttack(); break;
            case "peck": DoPeck(); break;
            case "hop": DoHop(); break;
            case "coo": DoCoo(); break;
            case "fire": GuardShoot(); break;
            case "view": fpv = !fpv; break;
        }
    }

    void TouchInput()
    {
        LayoutTouch();
        float sc = Screen.height / 900f, w = Screen.width / sc;
        int n = Input.touchCount;
        bool mouse = n == 0 && !Application.isMobilePlatform;      // PC 에서 -touch 로 시험할 때는 마우스를 손가락 하나로 본다
        if (mouse) n = Input.GetMouseButton(0) || Input.GetMouseButtonUp(0) ? 1 : 0;
        for (int i = 0; i < n; i++)
        {
            int id; Vector2 sp; TouchPhase ph;
            if (mouse) { id = 0; sp = Input.mousePosition; ph = Input.GetMouseButtonDown(0) ? TouchPhase.Began : Input.GetMouseButtonUp(0) ? TouchPhase.Ended : TouchPhase.Moved; }
            else { var t = Input.GetTouch(i); id = t.fingerId; sp = t.position; ph = t.phase; }
            var p = new Vector2(sp.x / sc, (Screen.height - sp.y) / sc);
            if (ph == TouchPhase.Began)
            {
                bool hit = false;
                foreach (var b in tbtns)
                {
                    if (!b.r.Contains(p)) continue;
                    hit = true;
                    if (b.id == "run") { runId = id; runHeld = true; } else Press(b.id);
                    break;
                }
                if (hit) continue;
                if (p.x < w * 0.42f && p.y > 900 * 0.3f && stickId < 0) { stickId = id; stickOrigin = p; stick = Vector2.zero; }
                else if (lookId < 0) { lookId = id; lookPrev = p; }
            }
            else if (ph == TouchPhase.Ended || ph == TouchPhase.Canceled)
            {
                if (id == stickId) { stickId = -1; stick = Vector2.zero; }
                if (id == lookId) lookId = -1;
                if (id == runId) { runId = -1; runHeld = false; }
            }
            else
            {
                if (id == stickId) { stick = Vector2.ClampMagnitude((p - stickOrigin) / 80f, 1f); }
                else if (id == lookId)
                {
                    var d = p - lookPrev; lookPrev = p;
                    yaw += d.x * 0.0055f;
                    pitch = Mathf.Clamp(pitch - d.y * 0.0055f, IsGuard ? -1.1f : -1.35f, IsGuard ? 0.6f : 1.0f);
                }
            }
        }
        if (stick.magnitude > 0.92f && !IsGuard) { }   // 끝까지 밀어도 걷기. 달리기는 버튼으로만.
    }

    void TouchGui()
    {
        var c0 = GUI.color;
        var basePos = stickId >= 0 ? stickOrigin : new Vector2(insL + 300, H - 170);
        GUI.color = new Color(1, 1, 1, 0.28f);
        GUI.DrawTexture(new Rect(basePos.x - 100, basePos.y - 100, 200, 200), texCircle);
        GUI.color = new Color(1, 1, 1, 0.75f);
        var kp = basePos + stick * 80f;
        GUI.DrawTexture(new Rect(kp.x - 45, kp.y - 45, 90, 90), texCircle);
        pressFlash -= Time.deltaTime;
        foreach (var b in tbtns)
        {
            bool on = (b.id == "run" && runHeld) || (b.id == pressed && pressFlash > 0);
            bool cool = (b.id == "atk" && (atkCd > 0 || phase != "playing")) || (b.id == "fire" && (shotCd > 0 || ammo <= 0 || phase != "playing"));
            GUI.color = on ? new Color(0.78f, 0.94f, 0.24f, 0.95f) : new Color(0.067f, 0.075f, 0.094f, cool ? 0.3f : 0.66f);
            GUI.DrawTexture(b.r, texCircle);
            GUI.color = new Color(1, 1, 1, cool ? 0.45f : 1f);
            GUI.Label(b.r, b.label, sTouch);
        }
        GUI.color = c0;
    }

    void Connect(string firstMsg)
    {
        if (net != null) return;
        pendingMsg = firstMsg;
        error = "";
        PlayerPrefs.SetString("name", inName); PlayerPrefs.SetString("server", inServer);
        string host = inServer.Trim();
        // 주소만 적으면: 포트가 붙었거나 localhost 면 ws, 그 밖의 도메인(배포 서버)은 wss 로 붙는다
        bool secure = host.StartsWith("https://") || host.StartsWith("wss://") || (!host.Contains("://") && !host.Contains(":") && !host.StartsWith("localhost"));
        foreach (var pre in new[] { "https://", "http://", "wss://", "ws://" }) if (host.StartsWith(pre)) host = host.Substring(pre.Length);
        host = (secure ? "wss://" : "ws://") + host.TrimEnd('/') + "/ws";
        net = new Net();
        net.Connect(host);
    }

    void Pump()
    {
        if (net == null) return;
        if (net.Open && myId == 0 && !joinSent) { joinSent = true; net.Send(pendingMsg); }
        while (net.Inbox.TryDequeue(out var s))
        {
            try { OnMsg(MiniJson.Parse(s).Obj()); }
            catch (System.Exception e) { Debug.LogError("메시지 처리 오류: " + e + "\n" + s); }
        }
        if (net != null && net.Closed)
        {
            bool inRoomNow = myId != 0;
            error = net.Error != null ? "서버에 연결하지 못했어요. 주소를 확인해 주세요." : (inRoomNow ? (goingHome ? "" : "서버 연결이 끊겼어요.") : error);
            goingHome = false;
            net = null; myId = 0; joinSent = false;
            if (inRoomNow) ClearRound();
            Show(inRoomNow ? Scr.Menu : formScr);
        }
    }
    bool joinSent;

    void Show(Scr s)
    {
        scr = s;
        if (s != Scr.Play) Cursor.lockState = CursorLockMode.None;
    }

    void OnMsg(Dictionary<string, object> m)
    {
        switch (m["t"].S())
        {
            case "joined":
                myId = m["id"].I(); code = m["code"].S();
                ClearRound();
                Show(Scr.Lobby);
                break;
            case "err":
                error = m["msg"].S();
                if (myId == 0) { net.Close(); }
                break;
            case "lobby":
                hostId = m["host"].I(); code = m["code"].S(); roomTitle = m["title"].S(); roomMax = m["max"].I(); roomTime = m["time"].I();
                lobby.Clear();
                foreach (var o in m["players"].Arr()) { var p = o.Obj(); lobby.Add((p["id"].I(), p["name"].S())); if (p["id"].I() == myId) myName = p["name"].S(); }
                if (!nickEdited) nick = myName;
                nPlayers = lobby.Count;
                roomBots = m.ContainsKey("bots") ? m["bots"].I() : 0; roomGuards = m.ContainsKey("guards") ? m["guards"].I() : 1;
                if (m["phase"].S() == "lobby" && myId != 0) { ClearRound(); phase = "lobby"; Show(Scr.Lobby); SetStage(); }
                break;
            case "round":
                ClearRound(); specList.Clear(); whoList.Clear(); specI = 0; hp = 2;
                role = m["role"].S();
                if (!touchUI && role != "spectator" && autoRole == "") Cursor.lockState = CursorLockMode.Locked; birdId = m["birdId"].I(); alive = role == "pigeon";
                full = m["full"].F(); lives = m["lives"].I(); catches = 0; total = m["total"].I();
                cd = Mathf.CeilToInt(m["cd"].F()); phase = cd > 0 ? "countdown" : "playing"; timeLeft = Mathf.CeilToInt(m["time"].F());
                foreach (var o in m["birds"].Arr()) { var a = o.Arr(); AddBird(a[0].I(), a[1].F(), a[2].F(), a[3].F(), a[4].I()); }
                mates.Clear();
                foreach (var o in m["mates"].Arr()) { var a = o.Arr(); mates[a[0].I()] = a[1].S(); }
                foreach (var o in m["crumbs"].Arr()) { var a = o.Arr(); AddCrumb(a[0].I(), a[1].F(), a[2].F()); }
                {
                    var rows = m["gs"].Arr().Select(o => o.Arr()).ToList();
                    mainGuard = IsGuard ? myId : (rows.Count > 0 ? rows[0][0].I() : 0);
                    foreach (var hu in rows)
                    {
                        if (hu[0].I() == mainGuard)
                        {
                            gx = gtx = hu[1].F(); gz = gtz = hu[2].F(); gyaw = gtyaw = hu[3].F(); gpitch = gtpitch = hu[4].F();
                            gv = new GuardView(world);
                            gv.Pose(gx, gz, gyaw, gpitch, 0, 0);
                        }
                        else
                        {
                            var og = new OG { v = new GuardView(world), x = hu[1].F(), z = hu[2].F(), yaw = hu[3].F(), pitch = hu[4].F() };
                            og.tx = og.x; og.tz = og.z; og.tyaw = og.yaw; og.tpitch = og.pitch;
                            og.v.Pose(og.x, og.z, og.yaw, og.pitch, 0, 0);
                            others[hu[0].I()] = og;
                        }
                    }
                    ammo = m["ammo"].I(); guardName = string.Join(", ", m["guards"].Arr().Select(o => o.Arr()[1].S())); shotCd = 0; recoil = 0;
                    if (IsGuard) { alive = true; yaw = gyaw; pitch = -0.1f; }
                }
                if (m.Get("you") != null)
                {
                    var y = m["you"].Obj();
                    mx = y["x"].F(); mz = y["z"].F(); mh = y["h"].F();
                    peckT = 0; hopT = -1; atkT = -1; atkCd = 0; hopCd = 0; yaw = mh; pitch = -0.3f;
                }
                feed.Clear();
                Show(Scr.Play);
                Say(role == "pigeon" ? "경비 " + guardName + " 님에게 들키지 마세요" : IsGuard ? "사람이 조종하는 비둘기를 찾아 쏘세요" : "진행 중인 판을 구경합니다");
                break;
            case "who":
                whoList.Clear();
                foreach (var o in m["list"].Arr()) { var a = o.Arr(); whoList.Add((a[0].I(), a[1].S(), a[2].S())); }
                whoList.Sort((x, y) => "gpxs".IndexOf(x.st).CompareTo("gpxs".IndexOf(y.st)));
                break;
            case "spec":
                specList.Clear();
                foreach (var o in m["list"].Arr()) { var a = o.Arr(); specList.Add((a[0].S(), a[1].I())); }
                if (specI >= specList.Count) specI = 0;
                break;
            case "me": if (m.ContainsKey("hp")) hp = m["hp"].I(); full = m["full"].F(); lives = m["lives"].I(); catches = m["catches"].I(); break;
            case "s": OnSnap(m); break;
            case "end": OnEnd(m); break;
        }
    }

    readonly HashSet<int> seen = new HashSet<int>();
    void OnSnap(Dictionary<string, object> m)
    {
        timeLeft = m["time"].I(); left = m["left"].I(); cd = m["cd"].I();
        phase = cd > 0 ? "countdown" : "playing";
        ammo = m["ammo"].I();
        {
            var live = new HashSet<int>();
            foreach (var row in m["gs"].Arr())
            {
                var hu = row.Arr(); int pid = hu[0].I(); live.Add(pid);
                if (pid == mainGuard) { gtx = hu[1].F(); gtz = hu[2].F(); gtyaw = hu[3].F(); gtpitch = hu[4].F(); }
                else if (others.TryGetValue(pid, out var og)) { og.tx = hu[1].F(); og.tz = hu[2].F(); og.tyaw = hu[3].F(); og.tpitch = hu[4].F(); }
            }
            foreach (var pid in others.Keys.Where(k => !live.Contains(k)).ToList()) { others[pid].v.Destroy(); others.Remove(pid); }     // 나간 경비
        }
        foreach (var e in m["ev"].Arr()) OnEvent(e.Obj());
        seen.Clear();
        foreach (var o in m["b"].Arr())
        {
            var a = o.Arr(); int id = a[0].I();
            seen.Add(id);
            if (!birds.TryGetValue(id, out var b)) continue;
            b.px = b.x; b.pz = b.z; b.ph = b.h;
            b.tx = a[1].F(); b.tz = a[2].F(); b.th = a[3].F(); b.t = 0;
            int fl = a[4].I(); b.peck = (fl & 1) != 0; b.starve = (fl & 2) != 0;
        }
        foreach (int id in birds.Keys.Where(k => !seen.Contains(k)).ToList()) FlyAway(id);
    }

    void Out(string text) { alive = false; ring.gameObject.SetActive(false); Cursor.lockState = CursorLockMode.None; Say(text); }

    void OnEvent(Dictionary<string, object> ev)
    {
        switch (ev["e"].S())
        {
            case "ca": foreach (var o in ev["c"].Arr()) { var a = o.Arr(); AddCrumb(a[0].I(), a[1].F(), a[2].F()); } break;
            case "cd": { int id = ev["id"].I(); if (crumbs.TryGetValue(id, out var c)) { var cp = c.transform.position; Sfx(eatClip, cp.x, cp.z, 0.9f); Destroy(c); crumbs.Remove(id); } break; }
            case "hop": { int id = ev["id"].I(); if (id != birdId && birds.TryGetValue(id, out var b)) { b.hop = 0; Sfx(flapClip, b.x, b.z, 0.6f); } break; }
            case "coo": { if (birds.TryGetValue(ev["id"].I(), out var b)) Sfx(cooClip, b.x, b.z); break; }
            case "go": Say("시작!"); break;
            case "starve": if (ev["id"].I() == birdId && PlayingBird) Say("배가 비어서 몸이 길어졌어요. 식빵을 먹으세요"); break;
            case "shot":
            {
                var p = ev["p"].Arr(); var end = new Vector3(p[0].F(), p[1].F(), p[2].F());
                int hit = ev["hit"].I(); string name = ev["name"].S();
                if (hit != 0) Sfx(hitClip, end.x, end.z, 1.2f);
                int shooter = ev.ContainsKey("g") ? ev["g"].I() : mainGuard, keepMain = mainGuard;
                SwapMain(shooter);      // 쏜 경비 자리에서 효과를 낸다
                var from = gv != null ? gv.Muzzle : new Vector3(gx, Shared.Eye, gz);
                ShotFx(from, end);
                SwapMain(keepMain);
                if (hit == 0) { if (IsGuard && shooter == myId) Say("빗나갔어요"); break; }
                if (ev.ContainsKey("hurt"))      // 사람 비둘기는 한 발은 버틴다
                {
                    Puff(end.x, end.y, end.z, new Color(0.85f, 0.85f, 0.87f), 14, 2.2f);
                    Say(hit == birdId && PlayingBird ? "총에 맞았어요! 한 번 더 맞으면 잡혀요" : IsGuard ? "명중! 한 발 더 맞혀야 잡혀요" : name + " 님이 총에 맞았어요");
                    break;
                }
                if (hit == birdId && PlayingBird) Out("경비에게 잡혔어요");
                else if (name != "") Say(IsGuard ? name + " 님 검거!" : name + " 님이 잡혔어요");
                else Say(IsGuard ? "진짜 비둘기였어요" : "경비가 엉뚱한 비둘기를 쐈어요");
                FlyAway(hit);
                break;
            }
            case "away":
            {
                int id = ev["id"].I();
                if (!(id == birdId && PlayingBird)) Say(ev["name"].S() + " 님이 나갔어요");
                FlyAway(id);
                break;
            }
        }
    }

    void OnEnd(Dictionary<string, object> m)
    {
        phase = "result";
        endWhy = m["why"].S(); endSide = m["side"].S();
        winners = m["winners"].Arr().Select(o => o.S()).ToList();
        reveal = m["reveal"].Arr().Select(o => { var r = o.Obj(); return new Reveal { name = r["name"].S(), status = r["status"].S(), by = r["by"].S(), birdId = r["birdId"].I(), catches = r["catches"].I() }; }).ToList();
        ring.gameObject.SetActive(false);
        Show(Scr.Result);
    }

    // ============================================================ 입력과 시뮬레이션
    // 내 위치를 서버에 보내는 간격(초). 움직이지 않으면 보내지 않는다.
    const float SendEvery = 0.2f;
    float ls0 = 1e9f, ls1, ls2, ls3;
    bool Moved(float a, float b, float c, float d)
    {
        if (Mathf.Abs(a - ls0) < 0.004f && Mathf.Abs(b - ls1) < 0.004f && Mathf.Abs(c - ls2) < 0.004f && Mathf.Abs(d - ls3) < 0.004f) return false;
        ls0 = a; ls1 = b; ls2 = c; ls3 = d; return true;
    }
    void DoPeck() { if (peckT > 0 || Busy) return; peckT = Shared.PeckTime; SendPos(); Send("{\"t\":\"peck\"}"); Sfx(peckClip, mx, mz, 0.7f); }
    void DoHop() { if (Busy || hopCd > 0) return; hopT = 0; hopCd = 1; peckT = 0; Send("{\"t\":\"hop\"}"); Sfx(flapClip, mx, mz, 0.6f); }
    void DoCoo() { if (cooCd > 0) return; cooCd = 1.6f; Send("{\"t\":\"coo\"}"); }
    void SendPos() { Send("{\"t\":\"pos\",\"x\":" + N(mx) + ",\"z\":" + N(mz) + ",\"h\":" + N(mh) + "}"); }
    void DoAttack()
    {
        if (true) return;   // 비둘기는 한 팀이라 서로 덮치지 않는다 (예전 규칙)
        atkT = 0; atkCd = Shared.AtkCooldown; peckT = 0;
        SendPos(); Send("{\"t\":\"atk\"}");
        Sfx(flapClip, mx, mz, 0.8f);
    }

    Bird PickTarget()
    {
        Bird best = null; float bd = Shared.AtkRange;
        foreach (var b in birds.Values)
        {
            if (b.id == birdId) continue;
            float dx = b.x - mx, dz = b.z - mz, d = Mathf.Sqrt(dx * dx + dz * dz);
            if (d >= bd || Mathf.Abs(Shared.AngDiff(Mathf.Atan2(dx, dz), mh)) > Shared.AtkCone) continue;
            bd = d; best = b;
        }
        return best;
    }

    void StepMe(float dt)
    {
        if (Input.GetKeyDown(KeyCode.Escape)) Cursor.lockState = CursorLockMode.None;
        bool locked = Cursor.lockState == CursorLockMode.Locked;
        if (touchUI) TouchInput();
        else if (Input.GetMouseButtonDown(0) && GUIUtility.hotControl == 0)
        {
            if (!locked) Cursor.lockState = CursorLockMode.Locked;
            else DoAttack();
        }
        if (!touchUI)      // 마우스만 움직이면 시점이 돈다 (이동 방향키와 무관)
        {
            yaw += Input.GetAxis("Mouse X") * 0.03f;
            pitch = Mathf.Clamp(pitch + Input.GetAxis("Mouse Y") * 0.03f, -1.35f, 1.0f);
        }
        if (Input.GetKeyDown(KeyCode.E)) DoPeck();
        if (Input.GetKeyDown(KeyCode.Q)) DoCoo();
        if (Input.GetKeyDown(KeyCode.Space)) DoHop();
        if (Input.GetKeyDown(KeyCode.F)) DoAttack();

        hopCd -= dt; cooCd -= dt; atkCd -= dt;
        if (peckT > 0) peckT -= dt;
        float sp = 0;
        if (atkT >= 0) { sp = Shared.AtkLunge; atkT += dt; if (atkT >= Shared.AtkTime) atkT = -1; }
        else if (hopT >= 0) { sp = Shared.HopSpeed; hopT += dt; if (hopT >= Shared.HopTime) hopT = -1; }
        else if (peckT <= 0)
        {
            float ix = (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0) + stick.x, iz = (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0) - stick.y;
            if (Mathf.Abs(ix) > 0.2f || Mathf.Abs(iz) > 0.2f)
            {
                float sx = Mathf.Sin(yaw), sz = Mathf.Cos(yaw);
                float dx = sx * iz + sz * ix, dz = sz * iz - sx * ix;
                float d = Shared.AngDiff(Mathf.Atan2(dx, dz), mh), mxTurn = Shared.Turn * dt;
                mh += Mathf.Abs(d) < mxTurn ? d : Mathf.Sign(d) * mxTurn;
                sp = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || runHeld ? Shared.Run : Shared.Walk;
            }
        }
        if (sp > 0)
        {
            mx += Mathf.Sin(mh) * sp * dt; mz += Mathf.Cos(mh) * sp * dt;
            Shared.Collide(ref mx, ref mz, Shared.BirdR);
        }
        if (birds.TryGetValue(birdId, out var me)) { me.x = mx; me.z = mz; me.h = mh; me.speed = sp; me.peck = peckT > 0; me.hop = hopT; me.atk = atkT; }
        Bird tgt = null;
        ring.gameObject.SetActive(tgt != null);
        if (tgt != null) ring.position = new Vector3(tgt.x, 0.02f, tgt.z);
        sendAcc += dt;
        if (sendAcc >= SendEvery) { sendAcc = 0; if (Moved(mx, mz, mh, 0)) SendPos(); }
    }

    void Beam(Vector3 a, Vector3 b, float w, Color col, float life)
    {
        var go = Cube((a + b) / 2, 1f, col, false);
        go.transform.localRotation = Quaternion.LookRotation(b - a);
        var size = new Vector3(w, w, (b - a).magnitude);
        go.transform.localScale = size;
        fx.Add(new Fx { tr = go.transform, life = life, max = life, grav = 0, vel = Vector3.zero, size = size, beam = true });
    }

    // 사격 연출: 총구 화염, 굵은 탄도, 불꽃 파편, 탄피, 화면 흔들림
    void ShotFx(Vector3 from, Vector3 end)
    {
        Beam(from, end, 0.09f, new Color(4f, 2.2f, 0.5f), 0.22f);
        Beam(from, end, 0.035f, new Color(5f, 5f, 4f), 0.3f);
        var d = new Vector3(Mathf.Sin(gyaw), 0, Mathf.Cos(gyaw));
        for (int i = 0; i < 14; i++)
        {
            var go = Cube(from, 0.16f, i % 3 != 0 ? new Color(2.6f, 1.4f, 0.3f) : new Color(3f, 3f, 2.5f), false);
            fx.Add(new Fx { tr = go.transform, life = 0.16f, max = 0.16f, grav = 0, size = Vector3.one * 0.16f, vel = d * (2f + Random.value * 5f) + new Vector3((Random.value - 0.5f) * 3f, (Random.value - 0.3f) * 3f, (Random.value - 0.5f) * 3f) });
        }
        Puff(end.x, end.y, end.z, new Color(3f, 2f, 0.6f), 18, 3.2f);
        Puff(end.x, end.y, end.z, new Color(0.72f, 0.7f, 0.67f), 10, 1.4f);
        var right = new Vector3(Mathf.Cos(gyaw), 0, -Mathf.Sin(gyaw));
        var shell = Cube(new Vector3(gx, 1.36f, gz) + right * 0.25f, 0.05f, new Color(0.85f, 0.69f, 0.25f), false);
        fx.Add(new Fx { tr = shell.transform, life = 0.9f, max = 0.9f, grav = 5f, vel = right * 2.2f + Vector3.up * 2.4f });
        if (flash == null)
        {
            flash = new GameObject("MuzzleFlash").AddComponent<Light>();
            flash.type = LightType.Point; flash.color = new Color(1f, 0.78f, 0.38f); flash.range = 14f; flash.shadows = LightShadows.None;
        }
        flash.transform.position = from; flash.intensity = 30f;
        Sfx(bangClip, from.x, from.z, 2.2f);
        float dist = Vector3.Distance(cam.transform.position, from);
        shake = Mathf.Max(shake, IsGuard && mainGuard == myId ? 1f : Mathf.Max(0f, 0.6f - dist / 20f));
        recoil = 1;
    }

    Vector3 CamFwd => new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
    Vector3 GuardCamPos()
    {
        if (fpv) { var f = CamFwd; return new Vector3(gx + f.x * 0.12f, Shared.Eye + 0.06f, gz + f.z * 0.12f); }
        var pivot = new Vector3(gx, 1.62f, gz) + new Vector3(Mathf.Cos(yaw), 0, -Mathf.Sin(yaw)) * 0.5f;
        var p = pivot - CamFwd * 2.3f;
        p.y = Mathf.Max(0.3f, p.y);
        float cx = p.x, cz = p.z;
        Shared.Collide(ref cx, ref cz, 0.3f, p.y + 0.2f);
        return new Vector3(cx, p.y, cz);
    }

    void GuardShoot()
    {
        if (phase != "playing" || shotCd > 0 || ammo <= 0) return;
        shotCd = 0.75f;
        // 화면 가운데가 가리키는 지점을 구한 뒤, 경비의 눈에서 그쪽으로 쏜다
        Vector3 o = cam.transform.position, d = cam.transform.forward;
        float skip = Vector3.Dot(new Vector3(gx, Shared.Eye, gz) - o, d);
        float best = 80f;
        float tw = Shared.RayWorld(o + d * skip, d);
        if (tw + skip < best) best = tw + skip;
        foreach (var b in birds.Values)
        {
            float t = Shared.RaySphere(o, d, new Vector3(b.x, Shared.HitY, b.z), Shared.HitR);
            if (t >= skip && t < best) best = t;
        }
        var dir = (o + d * best - new Vector3(gx, Shared.Eye, gz)).normalized;
        Send("{\"t\":\"hpos\",\"x\":" + N(gx) + ",\"z\":" + N(gz) + ",\"yaw\":" + N(yaw) + ",\"pitch\":" + N(pitch) + "}");
        Send("{\"t\":\"shoot\",\"dx\":" + N(dir.x) + ",\"dy\":" + N(dir.y) + ",\"dz\":" + N(dir.z) + "}");
    }

    void StepGuard(float dt)
    {
        if (Input.GetKeyDown(KeyCode.Escape)) Cursor.lockState = CursorLockMode.None;
        bool locked = Cursor.lockState == CursorLockMode.Locked;
        if (touchUI) TouchInput();
        else if (Input.GetMouseButtonDown(0) && GUIUtility.hotControl == 0)
        {
            if (!locked) Cursor.lockState = CursorLockMode.Locked;
            else GuardShoot();
        }
        if (!touchUI && (locked || Input.GetMouseButton(1)))
        {
            yaw += Input.GetAxis("Mouse X") * 0.025f;
            pitch = Mathf.Clamp(pitch + Input.GetAxis("Mouse Y") * 0.025f, -1.1f, 0.6f);
        }
        if (Input.GetKeyDown(KeyCode.F)) GuardShoot();
        if (Input.GetKeyDown(KeyCode.V)) fpv = !fpv;      // 1인칭 / 3인칭 전환
        shotCd -= dt;
        float ix = (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0) + stick.x, iz = (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0) - stick.y;
        gspeed = 0;
        if ((Mathf.Abs(ix) > 0.2f || Mathf.Abs(iz) > 0.2f) && phase == "playing")
        {
            float sx = Mathf.Sin(yaw), sz = Mathf.Cos(yaw), l = Mathf.Sqrt(ix * ix + iz * iz);
            gspeed = Input.GetKey(KeyCode.LeftShift) || runHeld ? Shared.GuardSpeed : Shared.GuardSpeed * 0.6f;
            gx += (sx * iz + sz * ix) / l * gspeed * dt; gz += (sz * iz - sx * ix) / l * gspeed * dt;
            Shared.Collide(ref gx, ref gz, Shared.GuardR);
        }
        gyaw = yaw; gpitch = pitch;
        sendAcc += dt;
        if (sendAcc >= SendEvery && !Moved(gx, gz, yaw, pitch)) sendAcc = 0;
        if (sendAcc >= SendEvery) { sendAcc = 0; Send("{\"t\":\"hpos\",\"x\":" + N(gx) + ",\"z\":" + N(gz) + ",\"yaw\":" + N(yaw) + ",\"pitch\":" + N(pitch) + "}"); }
    }

    void Animate(Bird b, float dt)
    {
        b.starveA = Mathf.Lerp(b.starveA, b.starve && b.fly < 0 ? 1 : 0, Mathf.Min(1, dt * 5));
        b.phase += b.speed * dt * 13f;
        b.peckA = Mathf.Lerp(b.peckA, b.peck ? 1 : 0, Mathf.Min(1, dt * 14));
        b.atkA = Mathf.Lerp(b.atkA, b.atk >= 0 ? 1 : 0, Mathf.Min(1, dt * 18));
        b.v.Pose(b.x, b.fly >= 0 ? b.y : 0, b.z, b.h, b.speed, b.phase, b.peckA, b.atkA, b.hop, b.atk, b.fly >= 0, Time.time, b.id, b.starveA);
    }

    void Update()
    {
        float dt = Mathf.Min(0.05f, Time.deltaTime);
        Pump();
        AutoTest();
        FpsWatch();
        bool play = scr == Scr.Play, inSim = play && (phase == "countdown" || phase == "playing");
        bool iAmBird = PlayingBird;
        if (inSim && iAmBird) StepMe(dt);
        bool iAmGuard = play && IsGuard;
        if (inSim && iAmGuard) StepGuard(dt);
        foreach (var o in others.Values)
        {
            float k2 = Mathf.Min(1, dt * 12), ox2 = o.x, oz2 = o.z;
            o.x = Mathf.Lerp(o.x, o.tx, k2); o.z = Mathf.Lerp(o.z, o.tz, k2);
            o.yaw += Shared.AngDiff(o.tyaw, o.yaw) * k2; o.pitch = Mathf.Lerp(o.pitch, o.tpitch, k2);
            o.speed = Mathf.Lerp(o.speed, phase == "result" ? 0 : Mathf.Sqrt((o.x - ox2) * (o.x - ox2) + (o.z - oz2) * (o.z - oz2)) / Mathf.Max(dt, 1e-4f), Mathf.Min(1, dt * 10));
            o.recoil = Mathf.Max(0, o.recoil - dt * 7);
            float oph2 = o.phase; o.phase += o.speed * dt * 3.2f;
            if (o.speed > 0.6f && Mathf.Floor(o.phase / Mathf.PI) != Mathf.Floor(oph2 / Mathf.PI)) Sfx(stepClip, o.x, o.z, o.speed > 3f ? 1f : 0.7f);
            o.v.Pose(o.x, o.z, o.yaw, o.pitch + o.recoil * 0.28f, o.speed, o.phase);
            o.v.FirstPerson(false, 0);
        }
        if (gv != null)
        {
            if (!iAmGuard)
            {
                float k = Mathf.Min(1, dt * 12);
                float ox = gx, oz = gz;
                gx = Mathf.Lerp(gx, gtx, k); gz = Mathf.Lerp(gz, gtz, k);
                gyaw += Shared.AngDiff(gtyaw, gyaw) * k; gpitch = Mathf.Lerp(gpitch, gtpitch, k);
                gspeed = Mathf.Lerp(gspeed, phase == "result" ? 0 : Mathf.Sqrt((gx - ox) * (gx - ox) + (gz - oz) * (gz - oz)) / Mathf.Max(dt, 1e-4f), Mathf.Min(1, dt * 10));
            }
            recoil = Mathf.Max(0, recoil - dt * 7);
            float oph = gphase;
            gphase += gspeed * dt * 3.2f;
            if (gspeed > 0.6f && Mathf.Floor(gphase / Mathf.PI) != Mathf.Floor(oph / Mathf.PI)) Sfx(stepClip, gx, gz, gspeed > 3f ? 1f : 0.7f);   // 경비 발소리
            gv.Pose(gx, gz, gyaw, gpitch + recoil * 0.28f, gspeed, gphase);
            gv.FirstPerson(fpv && iAmGuard, recoil);
        }

        foreach (var b in birds.Values)
        {
            if (!(iAmBird && play && b.id == birdId))
            {
                b.t = Mathf.Min(1, b.t + dt / Shared.Snap);
                b.x = Mathf.Lerp(b.px, b.tx, b.t); b.z = Mathf.Lerp(b.pz, b.tz, b.t);
                b.h = b.ph + Shared.AngDiff(b.th, b.ph) * b.t;
                float sp = Mathf.Sqrt((b.tx - b.px) * (b.tx - b.px) + (b.tz - b.pz) * (b.tz - b.pz)) / Shared.Snap;
                b.speed = Mathf.Lerp(b.speed, phase == "result" ? 0 : sp, Mathf.Min(1, dt * 12));
                if (b.hop >= 0) { b.hop += dt; if (b.hop >= Shared.HopTime) b.hop = -1; }
                if (b.atk >= 0) { b.atk += dt; if (b.atk >= Shared.AtkTime) b.atk = -1; }
            }
            Animate(b, dt);
        }
        for (int i = leaving.Count - 1; i >= 0; i--)
        {
            var b = leaving[i];
            b.fly += dt;
            b.y += (2 + b.fly * 5) * dt;
            b.x += Mathf.Sin(b.h) * 5 * dt; b.z += Mathf.Cos(b.h) * 5 * dt;
            b.speed = 0; b.peck = false; b.hop = -1; b.atk = -1;
            Animate(b, dt);
            if (b.fly > 3.5f) { b.v.Destroy(); leaving.RemoveAt(i); }
        }
        for (int i = fx.Count - 1; i >= 0; i--)
        {
            var f = fx[i];
            f.life -= dt; f.vel.y -= f.grav * dt;
            f.tr.localPosition += f.vel * dt;
            float fk = Mathf.Max(0, f.life / f.max);
            f.tr.localScale = f.beam ? new Vector3(f.size.x * fk, f.size.y * fk, f.size.z) : f.size * fk;
            if (f.life <= 0) { Destroy(f.tr.gameObject); fx.RemoveAt(i); }
        }

        // 카메라
        if (StepStage(dt)) { }      // 대기실: 모여 있는 비둘기들을 비춘다
        else if (play && iAmBird)
        {
            OrbitCam(mx, mz, dt);
        }
        else if (Watching)
        {
            // 시점 전환: 클릭, 좌우 방향키, 화면 터치
            bool tap = Input.GetMouseButtonDown(0) && GUIUtility.hotControl == 0;
            foreach (var t in Input.touches) if (t.phase == TouchPhase.Began) tap = true;
            if (tap || Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.Space)) SpecNext(1);
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)) SpecNext(-1);
            var (_, sid) = specList[specI];
            if (sid < 0) SwapMain(-sid);
            if (sid < 0)      // 경비가 보는 방향 그대로 어깨 너머에서 본다
            {
                yaw = gyaw; pitch = gpitch;
                var pivot = new Vector3(gx, 1.62f, gz) + new Vector3(Mathf.Cos(yaw), 0, -Mathf.Sin(yaw)) * 0.5f;
                var p = pivot - CamFwd * 2.3f; p.y = Mathf.Max(0.3f, p.y);
                cam.transform.position = p;
                cam.transform.rotation = Quaternion.LookRotation(CamFwd);
            }
            else if (birds.TryGetValue(sid, out var sb))
            {
                if (!touchUI) { yaw += Input.GetAxis("Mouse X") * 0.03f; pitch = Mathf.Clamp(pitch + Input.GetAxis("Mouse Y") * 0.03f, -1.35f, 1.0f); }
                OrbitCam(sb.x, sb.z, dt);
            }
        }
        else if (iAmGuard)
        {
            cam.transform.position = GuardCamPos();
            cam.transform.rotation = Quaternion.Euler(-pitch * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg, 0);
        }
        else
        {
            float a = Time.time * 0.07f, rad = scr == Scr.Menu || scr == Scr.Lobby ? 36f : 30f;
            cam.transform.position = new Vector3(Mathf.Sin(a) * rad, scr == Scr.Result ? 20f : 17f, Mathf.Cos(a) * rad);
            cam.transform.LookAt(new Vector3(0, 0, 0));
        }
        // 사격 반동: 화면이 튀고 흔들린다
        shake = Mathf.Max(0, shake - dt * 4.5f);
        if (flash != null) flash.intensity = Mathf.Max(0, flash.intensity - dt * 350f);
        if (shake > 0)
        {
            cam.transform.position += new Vector3((Random.value - 0.5f) * 0.09f, (Random.value - 0.5f) * 0.09f, 0) * shake;
            cam.transform.rotation *= Quaternion.Euler(-shake * 2.2f, 0, (Random.value - 0.5f) * 2.5f * shake);
        }
        cam.fieldOfView = 58f + shake * 5f;
        feed.RemoveAll(f => f.until < Time.time);
    }

    void OnDestroy() { net?.Close(); }

    // ---- 자동 점검: -autotest <guard|pigeon> -shots <폴더> 로 실행하면 봇과 한 판을 시작하고 화면을 저장한다
    string autoRole, shotDir; float autoT = -1; int autoShot, fireFrame; bool autoLong;
    float autoLobby, autoEnd, autoBurn; bool autoLobbyShot, autoEndShot, autoResult;
    void AutoTest()
    {
        if (autoRole == null)
        {
            var args = System.Environment.GetCommandLineArgs();
            autoRole = "";
            for (int i = 0; i < args.Length - 1; i++) { if (args[i] == "-autotest") autoRole = args[i + 1]; if (args[i] == "-shots") shotDir = args[i + 1]; }
            autoLong = args.Contains("-long"); fpv = args.Contains("-fpv"); autoResult = args.Contains("-result");
            if (autoRole != "") { inName = "테스트"; inTitle = "점검용 방"; inServer = "localhost:3000"; formScr = Scr.Create; Shot("menu"); Connect("{\"t\":\"create\",\"name\":\"테스트\",\"title\":\"점검용 방\",\"max\":8,\"map\":\"rooftop\",\"bots\":5,\"guards\":2,\"role\":\"" + autoRole + "\"}"); }
        }
        if (autoRole == "") return;
        if (scr == Scr.Lobby && autoT < 0 && hostId == myId)
        {
            autoLobby += Time.deltaTime;
            if (autoLobby > 1.5f && !autoLobbyShot) { autoLobbyShot = true; Shot("lobby"); }
            if (autoLobby > 2.2f) { autoT = 0; Send("{\"t\":\"start\"}"); }
        }
        if (scr == Scr.Result && autoT >= 0)      // 결과 화면까지 찍고 끝낸다
        {
            autoEnd += Time.deltaTime;
            if (autoEnd > 1f && !autoEndShot) { autoEndShot = true; Shot("result"); }
            if (autoEnd > 2f) Application.Quit();
        }
        if (autoT < 0 || scr != Scr.Play) return;
        autoT += Time.deltaTime;
        if (IsGuard) { yaw = 0.9f + Mathf.Sin(autoT * 0.5f) * 0.5f; pitch = -0.22f; }
        else { yaw = mh + 2.6f; if (autoLong && autoT > 14f) { stick = new Vector2(0, -1); pitch = -0.12f; } }
        float[] at = { 2f, 8f, 11f, autoLong ? 26f : 14f };
        if (autoShot < at.Length && autoT > at[autoShot]) { Shot("play" + autoShot); autoShot++; if (IsGuard && autoShot == 3) { GuardShoot(); fireFrame = Time.frameCount + 4; } }
        if (fireFrame > 0 && Time.frameCount >= fireFrame && recoil > 0) { Shot("fire"); fireFrame = 0; }
        if (autoResult && IsGuard && autoT > 12f && (autoBurn += Time.deltaTime) > 1.5f) { autoBurn = 0; GuardShoot(); }
        if (autoT > (autoResult ? 70f : autoLong ? 28f : 16f))
        {
            if (shotDir != null) System.IO.File.WriteAllText(System.IO.Path.Combine(shotDir, autoRole + "_fps.txt"),
                "min " + fpsMin.ToString("0.0") + " avg " + (fpsSum / Mathf.Max(1, fpsN)).ToString("0.0") + " quality " + quality + " res " + Screen.width + "x" + Screen.height + " touch " + touchUI);
            Application.Quit();
        }
    }
    void Shot(string n) { if (shotDir != null) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, autoRole + "_" + n + ".png")); }

    // ============================================================ UI (IMGUI)
    static readonly Color cText = new Color(0.96f, 0.96f, 0.97f), cSub = new Color(0.64f, 0.66f, 0.70f), cAccent = new Color(0.78f, 0.94f, 0.24f), cAccentInk = new Color(0.08f, 0.10f, 0.02f), cRed = new Color(1f, 0.42f, 0.34f);
    Texture2D texPanel, texFieldBg, texAccent, texBarBg, texBar, texBarRed, texWhite;
    GUIStyle sSub, sH, sPill, sTag, sTagDark, sBtnOn, sRule;

    // 선형 색공간 프로젝트에서는 IMGUI 텍스처 색이 밝게 떠 보이므로 미리 보정한다
    static Color Fix(Color c) { var l = c.linear; l.a = c.a; return l; }
    Texture2D Tex(Color c) { var t = new Texture2D(1, 1); t.SetPixel(0, 0, Fix(c)); t.Apply(); return t; }
    // 모서리가 둥근 사각형 (9-slice)
    Texture2D Round(Color c, int r)
    {
        int n = r * 2 + 2;
        c = Fix(c);
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            float dx = Mathf.Max(0, Mathf.Max(r - x - 0.5f, x + 0.5f - (n - r))), dy = Mathf.Max(0, Mathf.Max(r - y - 0.5f, y + 0.5f - (n - r)));
            float a = Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
            t.SetPixel(x, y, new Color(c.r, c.g, c.b, c.a * a));
        }
        t.Apply();
        return t;
    }
    // 패널 배경: 위는 남색, 아래는 청록으로 흐르는 그러데이션에 밝은 테두리
    Texture2D Panel(int r, float alpha)
    {
        int w = r * 2 + 2, h = r * 2 + 34;
        Color top = Fix(new Color(0.19f, 0.25f, 0.52f)), bot = Fix(new Color(0.08f, 0.2f, 0.27f)), rim = Fix(new Color(0.67f, 0.78f, 1f));
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            float dx = Mathf.Max(0, Mathf.Max(r - x - 0.5f, x + 0.5f - (w - r))), dy = Mathf.Max(0, Mathf.Max(r - y - 0.5f, y + 0.5f - (h - r)));
            float dist = r - Mathf.Sqrt(dx * dx + dy * dy);
            float edge = Mathf.Min(dist, Mathf.Min(Mathf.Min(x + 0.5f, w - x - 0.5f), Mathf.Min(y + 0.5f, h - y - 0.5f)));
            var c = Color.Lerp(bot, top, y / (h - 1f));
            c = Color.Lerp(c, rim, Mathf.Clamp01(1.6f - edge) * 0.45f);
            t.SetPixel(x, y, new Color(c.r, c.g, c.b, alpha * Mathf.Clamp01(dist + 0.5f)));
        }
        t.Apply();
        return t;
    }
    GUIStyle Bg(GUIStyle s, Texture2D t, int r, Color text)
    {
        s.normal.background = s.hover.background = s.active.background = s.focused.background = t;
        s.normal.textColor = s.hover.textColor = s.active.textColor = s.focused.textColor = text;
        s.border = new RectOffset(r, r, r, r);
        return s;
    }

    void Styles()
    {
        if (sLabel != null) return;
        texPanel = Panel(18, 0.93f);
        texFieldBg = Round(new Color(1f, 1f, 1f, 0.12f), 12);
        texAccent = Round(cAccent, 12);
        texBarBg = Round(new Color(1f, 1f, 1f, 0.16f), 4); texBar = Round(cAccent, 4); texBarRed = Round(cRed, 4);
        texWhite = Tex(Color.white);
        GUI.skin.settings.cursorColor = Color.white;
        GUI.skin.settings.selectionColor = new Color(0.78f, 0.94f, 0.24f, 0.35f);
        sLabel = new GUIStyle { font = font, fontSize = 16, wordWrap = true, richText = true, margin = new RectOffset(0, 0, 3, 3) };
        sLabel.normal.textColor = cText;
        sSub = new GUIStyle(sLabel) { fontSize = 14 }; sSub.normal.textColor = cSub;
        sSmall = sSub;
        sH = new GUIStyle(sLabel) { fontSize = 16, fontStyle = FontStyle.Bold };
        sTitle = new GUIStyle(sLabel) { fontSize = 36, fontStyle = FontStyle.Bold, wordWrap = false };
        sCenter = new GUIStyle(sLabel) { alignment = TextAnchor.MiddleCenter };
        sBig = new GUIStyle(sLabel) { fontSize = 128, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        sCard = Bg(new GUIStyle(), texPanel, 18, cText);
        sRule = Bg(new GUIStyle { padding = new RectOffset(16, 16, 12, 12), margin = new RectOffset(0, 0, 0, 10) }, Round(new Color(1f, 1f, 1f, 0.07f), 14), 14, cText);
        sBox = Bg(new GUIStyle { font = font, fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(16, 16, 8, 8), richText = true }, Panel(14, 0.9f), 14, cText);
        sBtn = Bg(new GUIStyle { font = font, fontSize = 17, fontStyle = FontStyle.Bold, fixedHeight = 48, alignment = TextAnchor.MiddleCenter, margin = new RectOffset(0, 0, 5, 5), padding = new RectOffset(14, 14, 4, 4) }, texAccent, 12, cAccentInk);
        sBtn.active.background = Round(new Color(0.66f, 0.82f, 0.16f), 12);
        sBtn2 = Bg(new GUIStyle(sBtn), texFieldBg, 12, cText);
        sBtn2.active.background = Round(new Color(1f, 1f, 1f, 0.2f), 12);
        sBtnOn = sBtn;
        sDrop = new GUIStyle(sBtn2) { alignment = TextAnchor.MiddleLeft, fixedHeight = 44 };
        sField = Bg(new GUIStyle { font = font, fontSize = 17, fixedHeight = 44, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(14, 14, 4, 4), margin = new RectOffset(0, 0, 4, 4), clipping = TextClipping.Clip }, texFieldBg, 12, cText);
        sField.focused.background = Round(new Color(1f, 1f, 1f, 0.16f), 12);
        sCode = new GUIStyle(sField) { fontSize = 32, fixedHeight = 64, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        sPill = Bg(new GUIStyle { font = font, fontSize = 15, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(16, 16, 6, 6) }, Round(cAccent, 17), 17, cAccentInk);
        sTagDark = Bg(new GUIStyle { font = font, fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(9, 9, 3, 3) }, Panel(11, 0.9f), 11, Color.white);
        sTag = Bg(new GUIStyle { font = font, fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(9, 9, 3, 3) }, Round(cAccent, 11), 11, cAccentInk);
        sTouch = new GUIStyle(sLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 20, fontStyle = FontStyle.Bold };
        texCircle = new Texture2D(96, 96, TextureFormat.RGBA32, false);
        for (int y = 0; y < 96; y++) for (int x = 0; x < 96; x++)
        {
            float d = Mathf.Sqrt((x - 47.5f) * (x - 47.5f) + (y - 47.5f) * (y - 47.5f));
            texCircle.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(47f - d)));
        }
        texCircle.Apply();
    }

    float W, H;
    void OnGUI()
    {
        Styles();
        float sc = Screen.height / 900f;
        GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1));
        W = Screen.width / sc; H = 900f;
        var sa = Screen.safeArea;
        insL = sa.xMin / sc; insR = (Screen.width - sa.xMax) / sc;
        switch (scr)
        {
            case Scr.Menu: MenuGui(); break;
            case Scr.Create: CreateGui(); break;
            case Scr.Find: FindGui(); break;
            case Scr.Lobby: LobbyGui(); break;
            case Scr.Play: PlayGui(); break;
            case Scr.Result: ResultGui(); break;
        }
    }

    Rect Card(float w, float h)
    {
        var r = new Rect(W / 2 - w / 2, H / 2 - h / 2, w, h);
        GUI.Box(r, GUIContent.none, sCard);
        return new Rect(r.x + 30, r.y + 26, r.width - 60, r.height - 52);
    }
    void Field(string label) { GUILayout.Space(8); GUILayout.Label(label, sSub); }
    void ErrorLine() { if (error != "") GUILayout.Label("<color=#ff6b57>" + error + "</color>", sSub); }
    bool Back() { return GUILayout.Button("뒤로", sBtn2, GUILayout.Width(110)); }

    void Rule(string title, string body, string keys)
    {
        GUILayout.BeginVertical(sRule);
        GUILayout.Label(title, sH);
        GUILayout.Label(body, sSub);
        if (keys != "" && !touchUI) GUILayout.Label(keys, sSub);
        GUILayout.EndVertical();
    }

    // 첫 화면: 방 만들기 / 방 찾기, 오른쪽에 게임 방법
    void MenuGui()
    {
        Input.imeCompositionMode = IMECompositionMode.On;
        var a = Card(860, 480);
        GUILayout.BeginArea(new Rect(a.x, a.y, 330, a.height));
        GUILayout.Label("누구<color=#c8f03c>구구</color>", sTitle);
        GUILayout.Label("비둘기 떼에 숨어 경비를 따돌리세요.", sSub);
        Field("서버 주소"); inServer = GUILayout.TextField(inServer, 60, sField);
        GUILayout.Space(14);
        if (GUILayout.Button("방 만들기", sBtn)) { error = ""; Show(Scr.Create); }
        if (GUILayout.Button("방 찾기", sBtn2)) { error = ""; Show(Scr.Find); }
        ErrorLine();
        GUILayout.EndArea();
        GUILayout.BeginArea(new Rect(a.x + 362, a.y, a.width - 362, a.height));
        Rule("비둘기", "진짜 비둘기 틈에 숨어서 제한시간을 버티면 이깁니다. 같은 편은 머리 위 이름표로 알아볼 수 있어요.", "WASD 걷기 · Shift 빨리 걷기 · E 쪼기 · Space 푸드덕 · Q 구구");
        Rule("경비", "제한시간 안에 사람 비둘기를 전부 잡아야 이깁니다. 총알은 경비 한 명당 플레이어 비둘기 수의 3배이고, 플레이어 비둘기는 두 발을 맞혀야 잡힙니다.", "WASD 이동 · Shift 달리기 · 클릭 사격 · V 1인칭 전환");
        Rule("배고픔", "배가 비면 몸이 길어지고 사람처럼 걸어서 금방 들킵니다. 빨리 걸으면 배가 1.5배 빨리 꺼집니다. 식빵은 여기저기 생기니 틈틈이 쪼아 먹으세요.", "");
        GUILayout.EndArea();
    }

    void Stepper(string label, ref int v, int lo, int hi)
    {
        GUILayout.BeginVertical();
        Field(label);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("-", sBtn2, GUILayout.Width(52))) v = Mathf.Max(lo, v - 1);
        GUILayout.Label("<size=20><b>" + v + "명</b></size>", sCenter, GUILayout.Height(52));
        if (GUILayout.Button("+", sBtn2, GUILayout.Width(52))) v = Mathf.Min(hi, v + 1);
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();
    }

    // 방 만들기: 방 설정을 여기서 모두 정한다 (인원, 봇, 제한시간, 맵, 내 닉네임과 역할)
    void CreateGui()
    {
        Input.imeCompositionMode = IMECompositionMode.On;
        GUILayout.BeginArea(Card(500, 800));
        GUILayout.Label("방 만들기", sTitle);
        Field("방 제목"); inTitle = GUILayout.TextField(inTitle, 20, sField);
        GUILayout.BeginHorizontal();
        Stepper("인원", ref inMax, 2, 10);
        GUILayout.Space(16);
        bots = Mathf.Min(bots, inMax - 1);
        Stepper("봇", ref bots, 0, inMax - 1);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        Stepper("경비 수", ref inGuards, 1, 3);
        GUILayout.Space(16);
        GUILayout.BeginVertical(GUILayout.Width(212));
        GUILayout.Space(34);
        GUILayout.Label("경비는 시작할 때 무작위로 뽑힙니다.\n총알은 경비들이 함께 씁니다.", sSub);
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
        Field("제한시간");
        GUILayout.BeginHorizontal();
        foreach (int t in new[] { 60, 180, 300 })
        {
            if (GUILayout.Button(t / 60 + "분", inTime == t ? sBtnOn : sBtn2)) inTime = t;
            GUILayout.Space(6);
        }
        GUILayout.EndHorizontal();
        Field("맵");
        if (GUILayout.Button(MapNames[inMap] + "  ▾", sDrop)) mapOpen = !mapOpen;
        var dropAt = GUILayoutUtility.GetLastRect();
        Field("내 닉네임"); inName = GUILayout.TextField(inName, 12, sField);
        GUILayout.Space(14);
        GUILayout.BeginHorizontal();
        if (Back()) { mapOpen = false; Show(Scr.Menu); }
        GUILayout.Space(8);
        GUI.enabled = net == null;
        if (GUILayout.Button(net == null ? "만들기" : "연결하는 중", sBtn))
        {
            mapOpen = false; formScr = Scr.Create;
            Connect("{\"t\":\"create\",\"name\":" + MiniJson.Quote(inName) + ",\"title\":" + MiniJson.Quote(inTitle) + ",\"max\":" + inMax + ",\"time\":" + inTime + ",\"map\":\"" + MapIds[inMap] + "\",\"bots\":" + bots + ",\"guards\":" + inGuards + "}");
        }
        GUI.enabled = true;
        GUILayout.EndHorizontal();
        ErrorLine();
        if (mapOpen)   // 드롭다운 목록
        {
            for (int i = 0; i < MapNames.Length; i++)
            {
                var ir = new Rect(dropAt.x, dropAt.yMax + 4 + i * 48, dropAt.width, 44);
                GUI.Box(ir, GUIContent.none, sCard);
                if (GUI.Button(ir, (i == inMap ? "✓ " : "   ") + MapNames[i], sDrop)) { inMap = i; mapOpen = false; }
            }
        }
        GUILayout.EndArea();
    }

    void FindGui()
    {
        GUILayout.BeginArea(Card(440, 380));
        GUILayout.Label("방 찾기", sTitle);
        GUILayout.Label("친구에게 받은 입장번호 6자리를 입력하세요.\n닉네임은 들어가서 정할 수 있어요.", sSub);
        Field("입장번호");
        inRoom = new string(GUILayout.TextField(inRoom, 6, sCode).Where(char.IsDigit).ToArray());
        GUILayout.Space(14);
        GUILayout.BeginHorizontal();
        if (Back()) Show(Scr.Menu);
        GUILayout.Space(8);
        GUI.enabled = net == null && inRoom.Length == 6;
        if (GUILayout.Button(net == null ? "들어가기" : "연결하는 중", sBtn))
        {
            formScr = Scr.Find;
            Connect("{\"t\":\"join\",\"name\":" + MiniJson.Quote(inName) + ",\"room\":" + MiniJson.Quote(inRoom) + "}");
        }
        GUI.enabled = true;
        GUILayout.EndHorizontal();
        ErrorLine();
        GUILayout.EndArea();
    }

    // 대기실: 왼쪽에 방 정보, 오른쪽에 참가자 목록. 가운데에는 참가자 비둘기들이 모여 있다.
    void LobbyGui()
    {
        float sc = Screen.height / 900f;
        foreach (var e in stageList.Values)      // 비둘기 머리 위 닉네임
        {
            var sp = cam.WorldToScreenPoint(new Vector3(e.b.x, 0.66f, e.b.z));
            if (sp.z < 0) continue;
            var st = e.me ? sTag : sTagDark;
            var size = st.CalcSize(new GUIContent(e.name));
            GUI.Label(new Rect(sp.x / sc - size.x / 2, (Screen.height - sp.y) / sc - size.y, size.x, size.y), e.name, st);
        }
        var l = new Rect(insL + 24, 24, 360, hostId == myId ? 520 : 500);
        GUI.Box(l, GUIContent.none, sCard);
        GUILayout.BeginArea(new Rect(l.x + 26, l.y + 22, l.width - 52, l.height - 44));
        GUILayout.Label("<size=24><b>" + roomTitle + "</b></size>", sLabel);
        GUILayout.Label(MapNames[0] + " · " + roomTime / 60 + "분 · 최대 " + roomMax + "명 · 경비 " + roomGuards + "명" + (roomBots > 0 ? " · 봇 " + roomBots + "명" : ""), sSub);
        Field("입장번호");
        GUILayout.Label("<size=40><b><color=#c8f03c>" + code + "</color></b></size>", sLabel);
        Field("초대 링크");
        GUILayout.Label(RoomLink, sSub);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("번호 복사", sBtn2)) { GUIUtility.systemCopyBuffer = code; copied = "번호를 복사했어요"; }
        GUILayout.Space(8);
        if (GUILayout.Button("링크 복사", sBtn2)) { GUIUtility.systemCopyBuffer = RoomLink; copied = "링크를 복사했어요"; }
        GUILayout.EndHorizontal();
        if (copied != "") GUILayout.Label("<color=#c8f03c>" + copied + "</color>", sSub);
        Field("내 닉네임");
        GUILayout.BeginHorizontal();
        string nn = GUILayout.TextField(nick, 12, sField);
        if (nn != nick) { nick = nn; nickEdited = true; }
        GUILayout.Space(8);
        if (GUILayout.Button("변경", sBtn2, GUILayout.Width(84)) && nick.Trim() != "")
        {
            Send("{\"t\":\"name\",\"name\":" + MiniJson.Quote(nick.Trim()) + "}");
            inName = nick.Trim(); PlayerPrefs.SetString("name", inName); nickEdited = false; GUI.FocusControl(null);
        }
        GUILayout.EndHorizontal();
        GUILayout.Space(10);
        if (hostId == myId)
        {
            GUI.enabled = nPlayers + roomBots >= 2;
            if (GUILayout.Button("시작", sBtn)) Send("{\"t\":\"start\"}");
            GUI.enabled = true;
            if (nPlayers + roomBots < 2) GUILayout.Label("두 명 이상이어야 시작할 수 있어요.", sSub);
        }
        else GUILayout.Label("방장이 시작하면 바로 들어갑니다.", sSub);
        ErrorLine();
        GUILayout.EndArea();
        // 참가자 목록은 따로 떼어 오른쪽에 둔다
        var r = new Rect(W - insR - 24 - 300, 24, 300, 74 + lobby.Count * 40);
        GUI.Box(r, GUIContent.none, sCard);
        GUILayout.BeginArea(new Rect(r.x + 22, r.y + 18, r.width - 44, r.height - 36));
        GUILayout.Label("<b>참가자 " + lobby.Count + " / " + roomMax + "</b>", sLabel);
        foreach (var p in lobby)
        {
            string tag = (p.id == hostId ? "방장" : "") + (p.id == hostId && p.id == myId ? " · " : "") + (p.id == myId ? "나" : "");
            GUILayout.BeginHorizontal(sRule, GUILayout.Height(34));
            GUILayout.Label(p.name, sLabel);
            GUILayout.FlexibleSpace();
            if (tag != "") GUILayout.Label("<size=13><color=#c8f03c>" + tag + "</color></size>", sLabel);
            GUILayout.EndHorizontal();
        }
        GUILayout.EndArea();
    }

    // ============================================================ 대기실 연출
    // 참가자마다 비둘기 한 마리가 옥상에 모여 서 있고, 머리 위에 닉네임이 뜬다.
    class StageBird { public Bird b; public string name; public bool me; public float nextPeck; }
    readonly Dictionary<string, StageBird> stageList = new Dictionary<string, StageBird>();
    bool stageFound; float stX, stZ, stA;
    void FindStage()
    {
        stageFound = true; stX = 0; stZ = 0; stA = 0;
        bool Clear(float x, float z) { float cx = x, cz = z; Shared.Collide(ref cx, ref cz, 0.4f); return Mathf.Abs(cx - x) + Mathf.Abs(cz - z) < 0.001f; }
        var cands = new List<Vector2>();
        for (float x = -15; x <= 15; x += 1.5f) for (float z = -15; z <= 15; z += 1.5f) cands.Add(new Vector2(x, z));
        cands.Sort((p, q) => p.magnitude.CompareTo(q.magnitude));
        foreach (var c in cands)
            foreach (float a in new[] { 0f, Mathf.PI / 2, Mathf.PI, -Mathf.PI / 2 })
            {
                float fx = Mathf.Sin(a), fz = Mathf.Cos(a), px = Mathf.Cos(a), pz = -Mathf.Sin(a);
                bool ok = true;
                for (float u = -2; u <= 2 && ok; u += 0.5f) for (float v = -1; v <= 5 && ok; v += 0.5f) ok = Clear(c.x + px * u + fx * v, c.y + pz * u + fz * v);
                if (ok) { stX = c.x; stZ = c.y; stA = a; return; }
            }
    }
    void SetStage()
    {
        if (!stageFound) FindStage();
        var want = new List<(string key, string name, bool me, int variant)>();
        foreach (var p in lobby) want.Add(("p" + p.id, p.name, p.id == myId, p.id));
        for (int i = 0; i < roomBots; i++) want.Add(("b" + i, "봇", false, i + 3));
        foreach (var k in stageList.Keys.ToList())
            if (!want.Any(w => w.key == k)) { stageList[k].b.v.Destroy(); stageList.Remove(k); }
        float fx = Mathf.Sin(stA), fz = Mathf.Cos(stA), px = Mathf.Cos(stA), pz = -Mathf.Sin(stA);
        int n = want.Count, per = Mathf.CeilToInt(n / (n > 6 ? 2f : 1f));
        for (int i = 0; i < n; i++)
        {
            var w = want[i];
            if (!stageList.TryGetValue(w.key, out var e))
            {
                e = new StageBird { b = new Bird { v = new BirdView(w.variant % 6, world), phase = Random.value * 9f }, nextPeck = 1 + Random.value * 4 };
                stageList[w.key] = e;
            }
            int row = i / per, col = i % per, cnt = Mathf.Min(per, n - row * per);
            float u = (col - (cnt - 1) / 2f) * 0.66f + (row > 0 ? 0.33f : 0), v = -row * 0.75f;
            e.b.x = stX + px * u + fx * v; e.b.z = stZ + pz * u + fz * v; e.b.h = stA + Mathf.Sin(i * 2.4f) * 0.35f;
            e.name = w.name; e.me = w.me;
        }
    }
    void ClearStage() { foreach (var e in stageList.Values) e.b.v.Destroy(); stageList.Clear(); }
    // 대기실에서 매 프레임 호출. 비둘기를 움직이고 카메라를 맞춘다. 대기실이 아니면 false.
    bool StepStage(float dt)
    {
        if (scr != Scr.Lobby) { if (stageList.Count > 0) ClearStage(); return false; }
        if (!stageFound) return false;
        foreach (var e in stageList.Values)
        {
            var b = e.b;
            e.nextPeck -= dt;
            if (e.nextPeck <= 0) { b.peck = !b.peck; e.nextPeck = b.peck ? 0.45f : 1.5f + Random.value * 5f; if (!b.peck && Random.value < 0.25f) b.hop = 0; }
            if (b.hop >= 0) { b.hop += dt; if (b.hop >= Shared.HopTime) b.hop = -1; }
            Animate(b, dt);
        }
        float fx = Mathf.Sin(stA), fz = Mathf.Cos(stA), d = stageList.Count > 6 ? 4.6f : 3.8f;
        cam.transform.position = new Vector3(stX + fx * d, 1.05f, stZ + fz * d);
        cam.transform.LookAt(new Vector3(stX, 0.45f, stZ));
        return true;
    }

    // 미니맵: 왼쪽 아래. 옥상 구조물과 내 위치, 같은 편 비둘기, 식빵(비둘기만). 경비와 진짜 비둘기는 표시하지 않는다.
    void MiniMap()
    {
        float size = touchUI ? 130 : 176;
        var r = new Rect(insL + 16, H - 16 - size, size, size);
        GUI.Box(r, GUIContent.none, sCard);
        float half = Shared.Half, k = (size - 16) / (half * 2), cx = r.x + size / 2, cy = r.y + size / 2;
        var c0 = GUI.color;
        GUI.color = new Color(1, 1, 1, 0.1f);
        GUI.DrawTexture(new Rect(cx - half * k, cy - half * k, half * 2 * k, half * 2 * k), texWhite);
        GUI.color = new Color(0.75f, 0.83f, 1f, 0.4f);
        foreach (var o in Shared.Obstacles) GUI.DrawTexture(new Rect(cx + (o.x - o.w / 2) * k, cy - (o.z + o.d / 2) * k, o.w * k, o.d * k), texWhite);
        void Dot(float x, float z, float d, Color c) { GUI.color = c; GUI.DrawTexture(new Rect(cx + x * k - d / 2, cy - z * k - d / 2, d, d), texCircle); }
        if (role != "guard")
        {
            foreach (var c in crumbs.Values) if (c != null) Dot(c.transform.position.x, c.transform.position.z, 5, new Color(0.95f, 0.75f, 0.47f));
            foreach (var id in mates.Keys) if (id != birdId && birds.TryGetValue(id, out var mb)) Dot(mb.x, mb.z, 7, new Color(0.5f, 0.83f, 1f));
        }
        if (IsGuard) foreach (var o in others.Values) Dot(o.x, o.z, 7, new Color(1f, 0.69f, 0.38f));     // 동료 경비
        float sx, sz, sh; bool has = true;
        if (PlayingBird) { sx = mx; sz = mz; sh = mh; }
        else if (IsGuard) { sx = gx; sz = gz; sh = yaw; }
        else if (Watching && specList[specI].Item2 < 0) { sx = gx; sz = gz; sh = gyaw; }
        else if (Watching && birds.TryGetValue(specList[specI].Item2, out var wb)) { sx = wb.x; sz = wb.z; sh = wb.h; }
        else { sx = sz = sh = 0; has = false; }
        if (has)
        {
            Dot(sx + Mathf.Sin(sh) * 5f / k, sz + Mathf.Cos(sh) * 5f / k, 7, Color.white);
            Dot(sx, sz, 12, new Color(0.78f, 0.94f, 0.24f));
        }
        GUI.color = c0;
    }

    void Pill(Rect r, string text, GUIStyle st) { GUI.Label(r, text, st); }

    void PlayGui()
    {
        if (showFps) GUI.Label(new Rect(insL + 16, 66, 300, 24), fpsWin.ToString("0") + " fps · 화질 " + quality, sSub);
        bool mine = PlayingBird || IsGuard;
        // 같은 편 이름표
        if (role == "pigeon")
        {
            float sc = Screen.height / 900f;
            foreach (var kv in mates)
            {
                if (!birds.TryGetValue(kv.Key, out var b)) continue;
                var p = cam.WorldToScreenPoint(new Vector3(b.x, 0.62f + 0.55f * b.starveA, b.z));
                if (p.z < 0) continue;
                var size = sTag.CalcSize(new GUIContent(kv.Value));
                GUI.Label(new Rect(p.x / sc - size.x / 2, (Screen.height - p.y) / sc - size.y, size.x, size.y), kv.Value, sTag);
            }
        }
        if (touchUI && mine && (phase == "countdown" || phase == "playing")) TouchGui();
        MiniMap();
        GUI.Label(new Rect(insL + 16, 16, 110, 42), PlayingBird ? "비둘기" : IsGuard ? "경비" : "관전 중", sBox);
        float wy = showFps ? 96 : 68;
        foreach (var w in whoList)
        {
            string tag = w.st == "g" ? "경비" : w.st == "p" ? "비둘기" : w.st == "x" ? "<color=#ff6b6b>잡힘</color>" : "관전";
            string nm = w.st == "x" ? "<color=#ffffff80>" + w.name + "</color>" : w.id == myId ? "<color=#c8f03c>" + w.name + "</color>" : w.name;
            GUI.Label(new Rect(insL + 16, wy, 190, 32), "<size=13>" + nm + "  <color=#c8f03c>" + tag + "</color></size>", new GUIStyle(sBox) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(12, 8, 0, 0) });
            wy += 36;
        }
        if (Watching)
        {
            var (wn, wid) = specList[specI];
            GUI.Label(new Rect(W / 2 - 220, H - 150, 440, 42), "<b>" + wn + (wid < 0 ? " (경비)" : "") + "</b> 시점 · " + (touchUI ? "화면을 누르면" : "클릭하거나 ← → 로") + " 전환", sBox);
        }
        int t = Mathf.Max(0, timeLeft);
        var big = new GUIStyle(sBox) { fontSize = 24 };
        GUI.Label(new Rect(W / 2 - 60, 16, 120, 48), (t / 60) + ":" + (t % 60).ToString("00"), big);
        GUI.Label(new Rect(W - insR - 206, 16, 190, 42), "남은 비둘기 " + left + " / " + total, sBox);
        float fy = 78;
        foreach (var f in feed)
        {
            var size = sPill.CalcSize(new GUIContent(f.text));
            GUI.Label(new Rect(W / 2 - size.x / 2, fy, size.x, 34), f.text, sPill);
            fy += 42;
        }
        if (PlayingBird)
        {
            bool low = full < 28, zero = full <= 0;
            // 체력과 배고픔 게이지를 같은 크기로 나란히 둔다
            var br = new Rect(W / 2 - 230, H - 84, 460, 68);
            GUI.Box(br, GUIContent.none, sBox);
            if (zero || low) GUI.Label(new Rect(br.x, br.y - 46, br.width, 38), zero ? "몸이 길어졌어요! 식빵을 먹으세요" : "배고파요. 식빵을 찾으세요", sBox);
            var bar = new GUIStyle(); bar.border = new RectOffset(4, 4, 4, 4);
            float gw = (br.width - 36 - 16) / 2f;
            void Gauge(float gx0, string label, float v, Texture2D fill)
            {
                GUI.Label(new Rect(gx0, br.y + 8, gw, 26), "<size=13>" + label + "</size>", new GUIStyle(sCenter) { alignment = TextAnchor.MiddleLeft });
                bar.normal.background = texBarBg; GUI.Box(new Rect(gx0, br.y + 44, gw, 8), GUIContent.none, bar);
                float bw = gw * Mathf.Clamp01(v);
                if (bw >= 8) { bar.normal.background = fill; GUI.Box(new Rect(gx0, br.y + 44, bw, 8), GUIContent.none, bar); }
            }
            Gauge(br.x + 18, "체력", hp / 2f, hp <= 1 ? texBarRed : texBar);
            Gauge(br.x + 18 + gw + 16, "배고픔", full / 100f, low ? texBarRed : texBar);
            if (!touchUI) GUI.Label(new Rect(W - insR - 16 - 430, H - 58, 430, 42), "<size=13>WASD 걷기 · Shift 빨리 걷기 · E 쪼기 · Space 푸드덕 · Q 구구</size>", new GUIStyle(sBox) { fontStyle = FontStyle.Normal });
        }
        if (IsGuard)
        {
            GUI.DrawTexture(new Rect(W / 2 - 1, H / 2 - 12, 2, 8), texWhite); GUI.DrawTexture(new Rect(W / 2 - 1, H / 2 + 4, 2, 8), texWhite);
            GUI.DrawTexture(new Rect(W / 2 - 12, H / 2 - 1, 8, 2), texWhite); GUI.DrawTexture(new Rect(W / 2 + 4, H / 2 - 1, 8, 2), texWhite);
            GUI.Label(new Rect(W / 2 - 150, H - 64, 300, 48), "총알 " + ammo + "발 · 검거 " + catches + "명", sBox);
            if (!touchUI) GUI.Label(new Rect(W - insR - 16 - 380, H - 58, 380, 42), "<size=13>WASD 이동 · Shift 달리기 · 클릭 사격 · V 시점 전환</size>", new GUIStyle(sBox) { fontStyle = FontStyle.Normal });
        }
        if (mine && !touchUI && Cursor.lockState != CursorLockMode.Locked) GUI.Label(new Rect(W / 2 - 170, H * 0.62f, 340, 42), "화면을 클릭하면 조작할 수 있어요", sBox);
        if (phase == "countdown" && cd > 0)
        {
            GUI.Label(new Rect(0, H / 2 - 170, W, 160), cd.ToString(), sBig);
            var size = sBox.CalcSize(new GUIContent(IsGuard ? "비둘기들이 숨는 중이에요" : "비둘기 떼에 섞이세요"));
            GUI.Label(new Rect(W / 2 - size.x / 2, H / 2 + 6, size.x, 42), IsGuard ? "비둘기들이 숨는 중이에요" : "비둘기 떼에 섞이세요", sBox);
        }
    }

    void ResultGui()
    {
        // 화면 한가운데 크게: 이긴 편은 WIN, 진 편은 LOSE (관전자에게는 이긴 편을 알려 준다)
        string mine = IsGuard ? "guard" : role == "pigeon" ? "pigeon" : "";
        bool won = mine == endSide;
        string big = mine != "" ? (won ? "WIN" : "LOSE") : (endSide == "pigeon" ? "비둘기 WIN" : "경비 WIN");
        var bigStyle = new GUIStyle(sTitle) { fontSize = mine != "" ? 120 : 64, alignment = TextAnchor.MiddleCenter };
        bigStyle.normal.textColor = Color.black;
        GUI.Label(new Rect(4, H * 0.14f + 4, W, 150), big, bigStyle);
        bigStyle.normal.textColor = mine != "" && !won ? new Color(1f, 0.42f, 0.34f) : new Color(0.78f, 0.94f, 0.24f);
        GUI.Label(new Rect(0, H * 0.14f, W, 150), big, bigStyle);
        float h = 200 + reveal.Count * 30;
        var r = new Rect(W / 2 - 240, H * 0.14f + 170, 480, h);
        GUI.Box(r, GUIContent.none, sCard);
        GUILayout.BeginArea(new Rect(r.x + 28, r.y + 20, r.width - 56, r.height - 40));
        GUILayout.Label("<size=24><b>" + (endSide == "pigeon" ? "비둘기 승리" : "경비 승리") + "</b></size>", sLabel);
        GUILayout.Label(endWhy == "time" ? "비둘기가 끝까지 버텼어요." : endWhy == "ammo" ? "경비의 총알이 떨어졌어요." : endWhy == "none" ? "경비가 비둘기를 전부 잡았어요." : "남은 사람이 없어서 끝났어요.", sSub);
        GUILayout.Space(8);
        foreach (var rv in reveal)
        {
            string st = rv.status == "guard" ? "경비 · " + rv.catches + "명 검거" : rv.status == "alive" ? "비둘기 · 생존" : rv.status == "shot" ? "비둘기 · 잡힘" : "비둘기 · 나감";
            GUILayout.BeginHorizontal();
            GUILayout.Label(rv.name, sLabel);
            GUILayout.FlexibleSpace();
            GUILayout.Label(st, sSub);
            GUILayout.EndHorizontal();
        }
        GUILayout.Space(10);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("홈으로", sBtn2)) { goingHome = true; if (net != null) net.Close(); else Show(Scr.Menu); }
        GUILayout.Space(8);
        GUI.enabled = hostId == myId;
        if (GUILayout.Button("재경기", sBtn)) Send("{\"t\":\"again\"}");
        GUI.enabled = true;
        GUILayout.EndHorizontal();
        if (hostId != myId) GUILayout.Label("재경기는 방장이 시작합니다.", sSub);
        GUILayout.EndArea();
    }
}
