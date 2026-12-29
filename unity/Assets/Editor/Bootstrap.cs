// 프로젝트 설정을 코드로 만든다: URP 파이프라인, 재질, 씬, 빌드.
// 실행: Unity -batchmode -quit -projectPath unity -executeMethod Bootstrap.BuildMac
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class Bootstrap
{
    const string Settings = "Assets/Settings", MatDir = "Assets/Resources/Mat";

    [MenuItem("GuguNugu/Setup")]
    public static void Setup()
    {
        Directory.CreateDirectory(Settings);
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");
        AssetDatabase.Refresh();
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.productName = "누구구구";
        PlayerSettings.companyName = "GuguNugu";
        PlayerSettings.runInBackground = true;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1440;
        PlayerSettings.defaultScreenHeight = 900;
        PlayerSettings.resizableWindow = true;
        // 모바일: 가로 전용
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToPortrait = false;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.allowedAutorotateToLandscapeLeft = true;
        PlayerSettings.allowedAutorotateToLandscapeRight = true;
        PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.iOS, "com.gugunugu.game");
        PlayerSettings.iOS.iOSUrlSchemes = new[] { "gugu" };
        PlayerSettings.iOS.targetOSVersionString = "15.0";
        PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Standalone, "com.gugunugu.game");

        SetupPipeline();
        SetupTextures();
        SetupMaterials();
        SetupScene();
        AssetDatabase.SaveAssets();
        Debug.Log("[bootstrap] setup done");
    }

    static void SetupPipeline()
    {
        string rdPath = Settings + "/Renderer.asset", urpPath = Settings + "/URP.asset";
        var rd = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rdPath);
        if (rd == null)
        {
            rd = ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(rd, rdPath);
            try { ResourceReloader.ReloadAllNullIn(rd, UniversalRenderPipelineAsset.packagePath); } catch (Exception e) { Debug.LogWarning("[bootstrap] reload: " + e.Message); }
            try
            {
                var pp = AssetDatabase.LoadAssetAtPath<PostProcessData>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
                if (pp != null) rd.postProcessData = pp; else Debug.LogWarning("[bootstrap] PostProcessData 없음");
            }
            catch (Exception e) { Debug.LogWarning("[bootstrap] pp: " + e.Message); }
            AddSsao(rd);
            EditorUtility.SetDirty(rd);
        }
        var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(urpPath);
        if (urp == null)
        {
            urp = UniversalRenderPipelineAsset.Create(rd);
            AssetDatabase.CreateAsset(urp, urpPath);
        }
        urp.shadowDistance = 140f;
        urp.shadowCascadeCount = 2;
        urp.msaaSampleCount = 4;
        urp.supportsHDR = true;
        var so = new SerializedObject(urp);
        Set(so, "m_MainLightShadowmapResolution", 4096);
        Set(so, "m_SoftShadowsSupported", true);
        Set(so, "m_SoftShadowQuality", 3);
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(urp);
        GraphicsSettings.defaultRenderPipeline = urp;
        int cur = QualitySettings.GetQualityLevel();
        for (int i = 0; i < QualitySettings.names.Length; i++)
        {
            QualitySettings.SetQualityLevel(i, false);
            QualitySettings.renderPipeline = urp;
            QualitySettings.antiAliasing = 4;
        }
        QualitySettings.SetQualityLevel(QualitySettings.names.Length - 1, false);
    }

    static void Set(SerializedObject so, string name, object v)
    {
        var p = so.FindProperty(name);
        if (p == null) { Debug.LogWarning("[bootstrap] 속성 없음: " + name); return; }
        if (v is bool b) p.boolValue = b;
        else if (v is int i) p.intValue = i;
        else if (v is float f) p.floatValue = f;
    }

    // 화면 공간 앰비언트 오클루전: 복셀 모서리에 음영을 넣어 입체감을 살린다.
    static void AddSsao(UniversalRendererData rd)
    {
        try
        {
            var type = typeof(UniversalRendererData).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion");
            if (type == null) { Debug.LogWarning("[bootstrap] SSAO 타입 없음"); return; }
            var feat = (ScriptableRendererFeature)ScriptableObject.CreateInstance(type);
            feat.name = "SSAO";
            AssetDatabase.AddObjectToAsset(feat, rd);
            var so = new SerializedObject(feat);
            var st = so.FindProperty("m_Settings");
            if (st != null)
            {
                var p = st.FindPropertyRelative("Intensity"); if (p != null) p.floatValue = 1.6f;
                p = st.FindPropertyRelative("Radius"); if (p != null) p.floatValue = 0.35f;
                p = st.FindPropertyRelative("DirectLightingStrength"); if (p != null) p.floatValue = 0.35f;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out string _, out long localId);
            var rso = new SerializedObject(rd);
            var feats = rso.FindProperty("m_RendererFeatures");
            var map = rso.FindProperty("m_RendererFeatureMap");
            feats.arraySize++;
            feats.GetArrayElementAtIndex(feats.arraySize - 1).objectReferenceValue = feat;
            map.arraySize++;
            map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
            rso.ApplyModifiedPropertiesWithoutUndo();
        }
        catch (Exception e) { Debug.LogWarning("[bootstrap] SSAO 추가 실패: " + e.Message); }
    }

    static void SetupTextures()
    {
        foreach (var path in Directory.GetFiles("Assets/Resources/Vox", "*.png"))
        {
            var imp = (TextureImporter)AssetImporter.GetAtPath(path.Replace('\\', '/'));
            if (imp == null) continue;
            imp.filterMode = FilterMode.Point;
            imp.mipmapEnabled = false;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.sRGBTexture = true;
            imp.SaveAndReimport();
        }
    }

    static Material Mat(string name, Shader shader, Action<Material> init)
    {
        string path = MatDir + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
        m.shader = shader;
        init(m);
        EditorUtility.SetDirty(m);
        return m;
    }

    static void SetupMaterials()
    {
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        Texture2D Tex(string n) => AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/Vox/" + n + ".png");
        Mat("VoxelWorld", lit, m => { m.SetTexture("_BaseMap", Tex("palette")); m.SetFloat("_Smoothness", 0.12f); m.SetColor("_BaseColor", Color.white); });
        for (int i = 0; i < 6; i++)
        {
            int k = i;
            Mat("Pigeon" + i, lit, m => { m.SetTexture("_BaseMap", Tex("pigeon_pal_" + k)); m.SetFloat("_Smoothness", 0.2f); m.SetColor("_BaseColor", Color.white); });
        }
        Mat("Guard", lit, m => { m.SetTexture("_BaseMap", Tex("guard_pal")); m.SetFloat("_Smoothness", 0.15f); m.SetColor("_BaseColor", Color.white); });
        Mat("Flat", lit, m => { m.SetFloat("_Smoothness", 0.1f); m.enableInstancing = true; });
        Mat("Ring", unlit, m => { m.SetColor("_BaseColor", new Color(1f, 0.8f, 0.15f)); });
        Mat("Blob", unlit, m =>
        {
            m.SetFloat("_Surface", 1); m.SetFloat("_Blend", 0);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            m.SetColor("_BaseColor", new Color(0, 0, 0, 0.22f));
        });
        Mat("Sky", Shader.Find("Skybox/Procedural"), m =>
        {
            m.SetFloat("_SunSize", 0.03f); m.SetFloat("_AtmosphereThickness", 0.9f); m.SetFloat("_Exposure", 1.15f);
            m.SetColor("_SkyTint", new Color(0.55f, 0.62f, 0.72f)); m.SetColor("_GroundColor", new Color(0.72f, 0.74f, 0.76f));
        });
    }

    static void SetupScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var go = new GameObject("Game");
        go.AddComponent<Game>();
        EditorSceneManager.SaveScene(scene, "Assets/Scenes/Main.unity");
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Scenes/Main.unity", true) };
    }

    // iOS: Xcode 프로젝트를 내보낸다 (기기 설치는 Xcode 에서 서명 후)
    public static void BuildIOS()
    {
        Setup();
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Scenes/Main.unity" },
            locationPathName = "Builds/iOS",
            target = BuildTarget.iOS,
            options = BuildOptions.None,
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("[bootstrap] ios build result: " + report.summary.result + " errors=" + report.summary.totalErrors);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) EditorApplication.Exit(1);
    }

    public static void BuildMac()
    {
        Setup();
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Scenes/Main.unity" },
            locationPathName = "Builds/GuguNugu.app",
            target = BuildTarget.StandaloneOSX,
            options = BuildOptions.None,
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("[bootstrap] build result: " + report.summary.result + " errors=" + report.summary.totalErrors);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) EditorApplication.Exit(1);
    }
}
