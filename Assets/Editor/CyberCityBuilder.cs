using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Assembles the CyberCity atmosphere test scene from the Blender-modeled assets in
// Assets/Environment/CyberCity/Models (made by Tools/CyberCity/build_models.py).
// Solid surfaces use the project's toon shader; light effects (glow cards, fog, rain) use CyberCity/* shaders.
// Menu: Tools > Cyber City > Build Test Scene / Capture Screenshots.
// Headless: Unity.exe -batchmode -projectPath . -executeMethod CyberCityBuilder.BatchBuildAndCapture -quit
public static class CyberCityBuilder
{
    const string Root = "Assets/Environment/CyberCity";
    const string ModelDir = Root + "/Models";
    const string TexDir = Root + "/Textures";
    const string MatDir = Root + "/Materials";
    const string MeshDir = Root + "/Meshes";
    const string ToonShaderPath = "Assets/Shader/ToonShader.shadergraph";
    const string SkyShaderName = "Skybox/NeonNight";
    const string ScenePath = "Assets/Scenes/CyberCityTest.unity";
    const string ProfilePath = Root + "/CC_VolumeProfile.asset";
    const string ShotDir = "Screenshots/CyberCity";

    const float LeftFront = -25f; // x of the tower walls across the void

    static readonly Vector3 LightForward = new Vector3(0.45f, -0.7f, 0.55f);
    static readonly Color MoonLight = new Color(0.62f, 0.66f, 0.85f);

    // camera poses for screenshots: position, look-at target, field of view
    static readonly (string name, Vector3 pos, Vector3 target, float fov)[] Shots =
    {
        ("00_Hero", new Vector3(-5.6f, 1.3f, -7f), new Vector3(-17.5f, 20f, 41f), 66f),
        ("06_Props", new Vector3(0.6f, 1.7f, 4.6f), new Vector3(0.3f, 0.4f, 9.6f), 72f),
        ("07_Overview", new Vector3(-12f, 135f, 28f), new Vector3(-12f, 0f, 28f), 40f),
        ("08_Start", new Vector3(16.5f, 3.3f, -44.6f), new Vector3(16.3f, 1.6f, -30f), 64f),
        ("12_Hangar", new Vector3(16f, 3f, -27.5f), new Vector3(13f, 1.6f, -15f), 66f),
        ("09_Market", new Vector3(-16f, 3.2f, 10.5f), new Vector3(-15f, 2f, 26f), 64f),
        ("10_Court", new Vector3(-15f, 4.6f, 33f), new Vector3(-20f, 4f, 52f), 64f),
        ("11_Arena", new Vector3(-20f, 4.8f, 67.5f), new Vector3(-20f, 5f, 92f), 64f),
        ("01_Plaza", new Vector3(3.0f, 1.75f, -9.8f), new Vector3(-5f, 5.0f, 10f), 64f),
        ("02_Void", new Vector3(-5.2f, 1.7f, -7.5f), new Vector3(-20f, 6f, 16f), 62f),
        ("03_Abyss", new Vector3(-7.9f, 2.4f, -9.5f), new Vector3(-17f, -12f, 6f), 72f),
        ("04_Overhead", new Vector3(0.5f, 1.6f, -3f), new Vector3(-1.5f, 15f, 7f), 66f),
        ("05_Reverse", new Vector3(-2f, 1.7f, 8.5f), new Vector3(3f, 3.5f, -10f), 62f),
    };

    static Dictionary<string, Material> mats;
    static Transform root;
    static Shader toon, glowShader, screenShader;

    [MenuItem("Tools/Cyber City/Build Test Scene")]
    public static void Build()
    {
        toon = AssetDatabase.LoadAssetAtPath<Shader>(ToonShaderPath);
        glowShader = Shader.Find("CyberCity/Glow");
        screenShader = Shader.Find("CyberCity/Screen");
        if (toon == null || glowShader == null || screenShader == null)
            throw new System.Exception($"CyberCityBuilder: missing shader (toon {toon != null}, glow {glowShader != null}, screen {screenShader != null})");

        EnsureFolder(MatDir);
        EnsureFolder(MeshDir);
        enemyControllers.Clear(); // rebuilt (and their takes reimported) once per build
        ConfigureTextures();
        CreateMaterials();
        ConfigureModels();

        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        root = new GameObject("CyberCity").transform;

        var cam = SetupCameraAndAtmosphere();
        BuildPlatform();
        BuildBuildings();
        BuildStreetFurniture();
        BuildSigns();
        BuildLandmarks();
        BuildBreakables();
        BuildLevel(cam);
        BuildPipesAndCables();
        BuildTraffic();
        BuildLightEffects();
        DressStages();
        BuildParticles();
        BakeRainCover();

        var first = Shots[0];
        cam.transform.SetPositionAndRotation(first.pos, Quaternion.LookRotation(first.target - first.pos));
        cam.fieldOfView = first.fov;

        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log("CyberCityBuilder: scene saved to " + ScenePath);
    }

    public static void BatchBuildAndCapture()
    {
        Build();
        CaptureScreenshots();
    }

    [MenuItem("Tools/Cyber City/Capture Screenshots")]
    public static void CaptureScreenshots()
    {
        var cam = Camera.main;
        if (cam == null) throw new System.Exception("CyberCityBuilder: no main camera in the open scene");
        Directory.CreateDirectory(ShotDir);

        var city = GameObject.Find("CyberCity");
        if (city != null)
            foreach (var ps in city.GetComponentsInChildren<ParticleSystem>())
                ps.Simulate(4f, true, true);

        bool asyncWas = ShaderUtil.allowAsyncCompilation;
        ShaderUtil.allowAsyncCompilation = false;
        var savedPos = cam.transform.position;
        var savedRot = cam.transform.rotation;
        float savedFov = cam.fieldOfView;
        try
        {
            foreach (var shot in Shots)
            {
                bool overview = shot.name.Contains("Overview");
                var hidden = new List<GameObject>();
                List<GameObject> markers = null;
                bool fogWas = RenderSettings.fog;
                if (overview && city != null)
                {
                    RenderSettings.fog = false;
                    foreach (var t in city.GetComponentsInChildren<Transform>())
                        if (t.name == "HazeSheet" || t.name == "Rain" || t.name == "Steam" || t.name.EndsWith("LampCone")) hidden.Add(t.gameObject);
                    foreach (var t in cam.GetComponentsInChildren<Transform>())
                        if (t.name == "HeightFogVolume") hidden.Add(t.gameObject);
                    foreach (var h in hidden) h.SetActive(false);
                    markers = CreateOverviewMarkers();
                }
                // the overview is top-down with west at the top of the frame so the route runs left to right
                cam.transform.SetPositionAndRotation(shot.pos, Quaternion.LookRotation(shot.target - shot.pos, overview ? Vector3.left : Vector3.up));
                cam.fieldOfView = shot.fov;
                string path = Path.Combine(ShotDir, $"CyberCity_{shot.name}.png");
                RenderToPng(cam, path, 1920, 1080);
                Debug.Log("CyberCityBuilder: wrote " + Path.GetFullPath(path));
                if (overview)
                {
                    foreach (var h in hidden) h.SetActive(true);
                    if (markers != null) foreach (var m in markers) Object.DestroyImmediate(m);
                    RenderSettings.fog = fogWas;
                }
            }
        }
        finally
        {
            ShaderUtil.allowAsyncCompilation = asyncWas;
            cam.transform.SetPositionAndRotation(savedPos, savedRot);
            cam.fieldOfView = savedFov;
        }
    }

    static void RenderToPng(Camera cam, string path, int w, int h)
    {
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
        var prev = cam.targetTexture;
        cam.targetTexture = rt;
        for (int i = 0; i < 4; i++) cam.Render(); // extra frames let temporal effects / shader variants settle
        var active = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        RenderTexture.active = active;
        cam.targetTexture = prev;
        Object.DestroyImmediate(tex);
        rt.Release();
        Object.DestroyImmediate(rt);
    }

    // ================================================================== assets

    static void ConfigureTextures()
    {
        string[] vfx = { "T_GlowRadial", "T_Smoke", "T_Haze", "T_Rain", "T_ScreenA", "T_ScreenB", "T_HoloGrid" };
        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { TexDir }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!(AssetImporter.GetAtPath(path) is TextureImporter imp)) continue; // baked .asset textures (T_RainCover)
            bool isVfx = System.Array.IndexOf(vfx, Path.GetFileNameWithoutExtension(path)) >= 0;
            imp.wrapMode = isVfx ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            imp.alphaIsTransparency = isVfx;
            imp.anisoLevel = isVfx ? 1 : 4;
            imp.SaveAndReimport();
        }
    }

    static Texture2D Tex(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{name}.png");

    // Material.SetColor treats colours as sRGB; this sets an exact linear HDR value instead.
    static void SetLinear(Material m, string prop, Color linear) => m.SetColor(prop, linear.gamma);

    static Material GetMat(string name, Shader shader)
    {
        string path = $"{MatDir}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = shader;
        return m;
    }

    static void Toon(string name, string tex, Color col, Color? shadow = null, Color? emissionLinear = null)
    {
        var m = GetMat(name, toon);
        m.SetTexture("_MainTex", tex != null && !FlatShading ? Tex(tex) : null);
        m.SetColor("_Color", col);
        // anime night palette: shadows go cool blue-violet rather than just darker
        var sh = shadow ?? new Color(col.r * 0.16f + 0.03f, col.g * 0.16f + 0.03f, col.b * 0.17f + 0.05f);
        m.SetColor("_ShadowColor", sh);
        SetLinear(m, "_EmissionColor", emissionLinear ?? Color.black);
        m.SetFloat("_Width", 0.5f);
        m.SetFloat("_Softness", 0.006f); // hard cel terminator
        EditorUtility.SetDirty(m);
        mats[name] = m;
    }

    static void Emissive(string name, Color c, float intensity) =>
        Toon(name, null, Color.black, Color.black, c.linear * intensity);

    static Material Glow(string name, string tex, Color linear, float edgeFade = 0f, float verticalFade = 0f, float softFade = 0.5f)
    {
        var m = GetMat(name, glowShader);
        m.SetTexture("_MainTex", Tex(tex));
        SetLinear(m, "_Color", linear);
        m.SetFloat("_EdgeFade", edgeFade);
        m.SetFloat("_VerticalFade", verticalFade);
        m.SetFloat("_SoftFade", softFade);
        EditorUtility.SetDirty(m);
        return m;
    }

    // Flat low-poly palette: a short grey-violet value ramp for every surface, plus only red and cyan as colour.
    // Surface textures are switched off (FlatShading) so faces read as clean flat planes.
    const bool FlatShading = true;
    static readonly Color G0 = new Color(0.03f, 0.03f, 0.04f);   // rubber, cables
    static readonly Color G1 = new Color(0.12f, 0.125f, 0.16f);  // dark metal, frames
    static readonly Color G2 = new Color(0.2f, 0.205f, 0.26f);   // dark facades, wood
    static readonly Color G3 = new Color(0.29f, 0.3f, 0.36f);    // facades, roofs, props
    static readonly Color G4 = new Color(0.37f, 0.38f, 0.45f);   // ground, plates
    static readonly Color G5 = new Color(0.55f, 0.56f, 0.63f);   // light boards
    static readonly Color Red = new Color(0.62f, 0.07f, 0.07f);
    static readonly Color RedDark = new Color(0.32f, 0.04f, 0.05f);
    static readonly Color GlowRed = new Color(1f, 0.06f, 0.05f);
    static readonly Color GlowCyan = new Color(0.1f, 0.9f, 1f);
    static readonly Color GlowWhite = new Color(0.75f, 0.92f, 1f);

    static void CreateMaterials()
    {
        mats = new Dictionary<string, Material>();
        // ground + structure
        Toon("M_Concrete", "T_Concrete", G4);
        Toon("M_ConcreteDark", "T_Concrete", G3);
        Toon("M_ConcretePatch", "T_ConcretePatch", G3);
        Toon("M_MetalPlate", "T_MetalPlate", G4);
        Toon("M_TreadPlate", "T_TreadPlate", G4);
        Toon("M_MetalDark", "T_MetalPlate", G1);
        Toon("M_Grate", "T_Grate", G0, G0 * 0.5f);
        Toon("M_Facade", "T_Facade", G3);
        Toon("M_FacadeWarm", "T_FacadeWarm", G3 * 0.92f);
        Toon("M_FacadeDark", "T_Facade", G2);
        // props: everything grey except the red accents
        Toon("M_Painted", "T_Painted", G3);
        Toon("M_PaintedTeal", "T_Painted", G2);
        Toon("M_PaintedRed", "T_Painted", Red);
        Toon("M_Hazard", "T_Hazard", Red);
        Toon("M_Shutter", "T_Painted", G3);
        Toon("M_BusPaint", "T_Painted", G3);
        Toon("M_BarrelPaint", "T_Painted", G2);
        Toon("M_CratePaint", "T_Painted", G2);
        Toon("M_Glass", null, new Color(0.07f, 0.08f, 0.11f), new Color(0.02f, 0.025f, 0.04f));
        Toon("M_GlassDark", null, new Color(0.05f, 0.055f, 0.075f), new Color(0.015f, 0.02f, 0.03f));
        Toon("M_SignDark", null, G1);
        Toon("M_SignCream", null, G5);
        Toon("M_SignTeal", null, G2);
        Toon("M_SignYellow", null, Red);
        Toon("M_SignTextRed", null, Red);
        Toon("M_SignTextDark", null, G0);
        Toon("M_Rubber", null, G0, G0 * 0.4f);
        Toon("M_Insulator", null, G3);
        Toon("M_CarPaintA", null, G3);
        Toon("M_CarPaintB", null, RedDark);
        Toon("M_AwningRed", null, Red);
        Toon("M_Cable", null, G0, G0 * 0.4f);
        Toon("M_LacquerRed", "T_Painted", Red);
        Toon("M_PagodaWood", "T_Painted", G1);
        Toon("M_RoofTile", "T_MetalPlate", G2);
        Toon("M_SakuraLeaf", null, new Color(0.78f, 0.1f, 0.13f));
        Toon("M_SakuraLeafDark", null, RedDark);
        Toon("M_Bark", null, G0);
        Holo("M_HoloPanel", "T_HoloGrid", new Color(0.25f, 1.4f, 1.8f), 0.55f);
        Holo("M_HoloText", null, new Color(0.4f, 1.8f, 2.2f), 0.9f);
        Holo("M_HoloPanelRed", "T_HoloGrid", new Color(1.8f, 0.14f, 0.14f), 0.5f);
        Holo("M_HoloTextRed", null, new Color(2.2f, 0.25f, 0.22f), 0.9f);
        // light: only red, cyan and a cool white
        Emissive("E_WinWarm", GlowRed, 3.2f); // above the bloom threshold so windows glow into the night
        Emissive("E_WinWarmDim", GlowRed, 1.5f);
        Emissive("E_WinCool", GlowCyan, 3.0f);
        Emissive("E_WinCoolDim", GlowCyan, 1.4f);
        Emissive("E_WinTV", GlowRed, 2.4f);
        Emissive("E_WinPink", GlowRed, 2.2f);
        Emissive("E_WinRed", GlowRed, 3.0f);
        Emissive("E_WinDim", new Color(0.45f, 0.45f, 0.6f), 0.06f);
        Emissive("E_BlindWarm", G3, 0.05f); // occluders stay neutral so each window reads as one colour
        Emissive("E_BlindCool", G3, 0.05f);
        Emissive("E_CurtainWarm", G3, 0.04f);
        Emissive("E_CurtainRed", G3, 0.04f);
        Emissive("E_ShopGlow", GlowRed, 0.9f);
        Emissive("E_LanternRed", GlowRed, 2.5f);
        Emissive("E_NeonRed", GlowRed, 8f);   // neon brighter than the darker scene so the bloom spreads wide
        Emissive("E_NeonPink", GlowRed, 8f);
        Emissive("E_NeonCyan", GlowCyan, 6.5f);
        Emissive("E_NeonBlue", GlowCyan, 6.5f);
        Emissive("E_LampWarm", GlowWhite, 5f);
        Emissive("E_LampWhite", GlowWhite, 6f);
        Emissive("E_Thruster", GlowCyan, 6f);
        Emissive("E_Tail", GlowRed, 5f);
        Emissive("E_StripCool", GlowCyan, 2.2f);
        Emissive("E_VendGlow", GlowCyan, 2.0f);
        // ad screens tinted into the two accent colours
        foreach (var (n, t, tint) in new[] { ("M_ScreenA", "T_ScreenA", new Color(2.0f, 0.1f, 0.08f)), ("M_ScreenB", "T_ScreenB", new Color(0.1f, 1.8f, 2.0f)) })
        {
            var m = GetMat(n, screenShader);
            m.SetTexture("_MainTex", Tex(t));
            SetLinear(m, "_Color", tint);
            m.SetFloat("_Mono", 1f); // ads become brightness x accent colour
            EditorUtility.SetDirty(m);
            mats[n] = m;
        }
    }

    static void ConfigureModels()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { ModelDir }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var imp = (ModelImporter)AssetImporter.GetAtPath(path);
            imp.importAnimation = false;
            imp.animationType = ModelImporterAnimationType.None;
            imp.importCameras = false;
            imp.importLights = false;
            imp.importBlendShapes = false;
            imp.importNormals = ModelImporterNormals.Import;
            string file = Path.GetFileNameWithoutExtension(path);
            // static mesh colliders on everything a pushed prop could bump into
            string[] solid = { "SM_Platform", "SM_Barrier", "SM_UtilityPole", "SM_StreetLamp", "SM_Torii", "SM_VendingMachine",
                "SM_SakuraTree", "SM_Railing", "SM_RailingPost", "SM_FloorVent", "SM_PipeCluster", "SM_JunctionBox",
                "SM_Pagoda", "SM_Deck_Start", "SM_Deck_Junction", "SM_Deck_Market", "SM_Deck_Court", "SM_Bridge",
                "SM_Stairs", "SM_Steps", "SM_Gantry", "SM_ArenaDisc", "SM_ArenaPillar",
                "SM_Deck_Station", "SM_Deck_Hangar", "SM_MaglevCar", "SM_MaglevRail", "SM_StationCanopy", "SM_TicketGate",
                "SM_Bench", "SM_Container_Red", "SM_Container_Grey", "SM_CargoCrane" };
            imp.addCollider = file.StartsWith("SM_Building") || System.Array.IndexOf(solid, file) >= 0;
            imp.isReadable = file.StartsWith("SM_Break_"); // the katana slices these at runtime (CCMeshSlicer reads the mesh)
            // bake collision at import: static mesh colliders (triangle) and the convex breakable props
            imp.SetPreBakeCollisionMesh(false, imp.addCollider);
            imp.SetPreBakeCollisionMesh(true, file.StartsWith("SM_Break_"));
            foreach (var kv in mats)
                imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), kv.Key), kv.Value);
            imp.SaveAndReimport();
        }
    }

    // ================================================================== scene helpers

    static GameObject Place(string model, Vector3 pos, float yaw, Transform parent = null, Vector3? scale = null, Vector3? euler = null)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModelDir}/{model}.fbx");
        if (prefab == null) throw new System.Exception("CyberCityBuilder: missing model " + model);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent != null ? parent : root);
        go.transform.SetPositionAndRotation(pos, Quaternion.Euler(euler ?? new Vector3(0f, yaw, 0f)));
        if (scale.HasValue) go.transform.localScale = scale.Value;
        return go;
    }

    static Transform Group(string name)
    {
        var t = new GameObject(name).transform;
        t.SetParent(root, false);
        return t;
    }

    static void SwapMaterial(GameObject go, string from, string to)
    {
        foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
        {
            var arr = r.sharedMaterials;
            for (int i = 0; i < arr.Length; i++)
                if (arr[i] == mats[from]) arr[i] = mats[to];
            r.sharedMaterials = arr;
        }
    }

    static Mesh SaveMesh(Mesh mesh, string name)
    {
        string path = $"{MeshDir}/{name}.asset";
        if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
        mesh.name = name;
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    static GameObject MeshObject(string name, Mesh mesh, Material mat, Transform parent, bool shadows)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        r.receiveShadows = shadows;
        return go;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
        AssetDatabase.CreateFolder(Path.GetDirectoryName(path).Replace('\\', '/'), Path.GetFileName(path));
    }

    // ================================================================== camera, light, sky, fog, post

    static Camera SetupCameraAndAtmosphere()
    {
        var lightGo = new GameObject("Moonlight");
        lightGo.transform.rotation = Quaternion.LookRotation(LightForward);
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.color = MoonLight;
        light.intensity = 0.75f; // heavy overcast rain: the moon barely gets through
        light.shadows = LightShadows.Soft;
        light.shadowStrength = 1f;
        RenderSettings.sun = light;

        var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
        var cam = camGo.AddComponent<Camera>();
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 1500f;
        cam.allowHDR = true;
        cam.clearFlags = CameraClearFlags.Skybox;
        var data = camGo.AddComponent<UniversalAdditionalCameraData>();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        data.antialiasingQuality = AntialiasingQuality.High;
        data.requiresDepthOption = CameraOverrideOption.On;
        data.requiresColorOption = CameraOverrideOption.On; // outline pass skips bright (glowing) pixels
        int rainRenderer = SetupRainLensRenderer(); // this scene's own renderer with the rain-on-lens pass
        if (rainRenderer >= 0) data.SetRenderer(rainRenderer);
        camGo.AddComponent<AudioListener>();

        // anime ink lines: same camera-box trick, drawn before the fog so distant lines fade out
        var lineMat = GetMat("CC_Outline", Shader.Find("CyberCity/Outline"));
        lineMat.SetColor("_Color", new Color(0.05f, 0.05f, 0.08f, 0.45f));
        lineMat.SetFloat("_Thickness", 1.2f);
        lineMat.SetFloat("_SilhouetteThreshold", 0.04f);
        lineMat.SetFloat("_CreaseThreshold", 0.16f);
        lineMat.SetFloat("_CreaseSoftness", 0.22f);
        lineMat.SetFloat("_FadeStart", 50f);
        lineMat.SetFloat("_FadeEnd", 260f);
        lineMat.SetFloat("_BrightCutoff", 0.7f);
        var lines = MeshObject("OutlineVolume", Resources.GetBuiltinResource<Mesh>("Cube.fbx"), lineMat, camGo.transform, false);
        lines.transform.localScale = Vector3.one * 190f;

        // height fog volume: an inverted box around the camera, shaded from the depth texture
        var fogMat = GetMat("CC_HeightFog", Shader.Find("CyberCity/HeightFog"));
        fogMat.SetColor("_Color", new Color(0.012f, 0.012f, 0.022f, 1f));
        fogMat.SetColor("_ColorTop", new Color(0.09f, 0.09f, 0.14f, 1f));
        fogMat.SetFloat("_Density", 0.05f);
        fogMat.SetFloat("_Falloff", 0.25f);
        fogMat.SetFloat("_BaseHeight", -3f);
        fogMat.SetFloat("_ColorDepth", 12f);
        fogMat.SetFloat("_MaxDistance", 450f);
        var fog = MeshObject("HeightFogVolume", Resources.GetBuiltinResource<Mesh>("Cube.fbx"), fogMat, camGo.transform, false);
        fog.transform.localScale = Vector3.one * 200f;

        // dark sky with cel-shaded storm clouds lit from below by the city
        var skyMat = GetMat("CC_AnimeSky", Shader.Find("CyberCity/AnimeSky"));
        skyMat.SetColor("_TopColor", new Color(0.045f, 0.045f, 0.08f));
        skyMat.SetColor("_HorizonColor", new Color(0.16f, 0.15f, 0.22f));
        SetLinear(skyMat, "_CityGlow", new Color(0.12f, 0.05f, 0.07f));
        skyMat.SetColor("_CloudDark", new Color(0.06f, 0.06f, 0.09f));
        skyMat.SetColor("_CloudMid", new Color(0.1f, 0.1f, 0.15f));
        skyMat.SetColor("_CloudLit", new Color(0.3f, 0.17f, 0.2f));
        skyMat.SetFloat("_CloudScale", 1.6f);
        skyMat.SetFloat("_CloudCover", 0.72f); // storm deck
        skyMat.SetFloat("_CloudEdge", 0.015f);
        skyMat.SetVector("_MoonDir", new Vector4(-0.1233f, 0.6157f, 0.7783f, 0f)); // framed by the hero shot
        skyMat.SetFloat("_MoonSize", 0.15f);
        SetLinear(skyMat, "_MoonColor", new Color(1.6f, 0.26f, 0.26f));
        SetLinear(skyMat, "_MoonHalo", new Color(0.45f, 0.07f, 0.09f));
        RenderSettings.skybox = skyMat;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.022f, 0.026f, 0.045f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Exponential;
        RenderSettings.fogColor = new Color(0.11f, 0.11f, 0.17f);
        RenderSettings.fogDensity = 0.013f; // rain haze

        var lighting = new LightingSettings { name = "CC_Lighting", bakedGI = false, realtimeGI = false };
        string lightingPath = Root + "/CC_Lighting.lighting";
        AssetDatabase.DeleteAsset(lightingPath);
        AssetDatabase.CreateAsset(lighting, lightingPath);
        Lightmapping.lightingSettings = lighting;

        // post-processing
        AssetDatabase.DeleteAsset(ProfilePath);
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        AssetDatabase.CreateAsset(profile, ProfilePath);
        var bloom = profile.Add<Bloom>();
        bloom.threshold.Override(0.8f);   // lit windows (1.4-3.2) and neon all bloom; dim/off windows stay crisp
        bloom.intensity.Override(3.4f);   // rain: neon bleeds wide into the wet air
        bloom.scatter.Override(0.97f);
        bloom.maxIterations.Override(8);  // more mip levels = a wider glow radius
        bloom.highQualityFiltering.Override(true);
        var tone = profile.Add<Tonemapping>();
        tone.mode.Override(TonemappingMode.Neutral); // keeps saturated, poster-like anime colours
        var color = profile.Add<ColorAdjustments>();
        color.postExposure.Override(-0.45f); // darker rainy night; neon is boosted to stay bright
        color.contrast.Override(18f);
        color.saturation.Override(8f);
        var split = profile.Add<SplitToning>();
        split.shadows.Override(new Color(0.45f, 0.47f, 0.56f));
        split.highlights.Override(new Color(1.0f, 0.5f, 0.45f));
        split.balance.Override(-15f);
        var smh = profile.Add<ShadowsMidtonesHighlights>();
        smh.shadows.Override(new Vector4(1f, 1f, 1.02f, 0f));
        var vignette = profile.Add<Vignette>();
        vignette.intensity.Override(0.38f);
        vignette.smoothness.Override(0.45f);
        var chroma = profile.Add<ChromaticAberration>();
        chroma.intensity.Override(0f);
        var dof = profile.Add<DepthOfField>(); // rain haze: the distance goes soft, the player (3.5 m away) stays sharp
        ConfigureRainBlur(dof);
        foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
        EditorUtility.SetDirty(profile);

        var volGo = new GameObject("PostProcessVolume");
        var vol = volGo.AddComponent<Volume>();
        vol.isGlobal = true;
        vol.sharedProfile = profile;
        return cam;
    }

    public static void ConfigureRainBlur(DepthOfField dof)
    {
        dof.mode.Override(DepthOfFieldMode.Gaussian);
        dof.gaussianStart.Override(10f);
        dof.gaussianEnd.Override(40f);
        dof.gaussianMaxRadius.Override(1.2f);
        dof.highQualitySampling.Override(true);
    }

    // ================================================================== platform & floor

    static void BuildPlatform()
    {
        var g = Group("Platform");
        // Blender X/Y -> Unity X/Z with a 180 degree turn, which keeps the open curb on the -X side.
        Place("SM_Platform", new Vector3(0f, 0f, -1f), 180f, g);

        var floor = Group("FloorDetail");
        // patched steel plates (variant, x, z, yaw, stacking height)
        var plates = new (string v, float x, float z, float yaw, float y)[]
        {
            ("A", -2.5f, -7.5f, 0f, 0f), ("A", 1.8f, -2.0f, 90f, 0f), ("A", -4.2f, 3.0f, 8f, 0f), ("A", 4.0f, 7.4f, 0f, 0f),
            ("B", -1.0f, -6.6f, 15f, 0.024f), ("B", 3.6f, -5.2f, 0f, 0f), ("B", -0.5f, 1.6f, 0f, 0f), ("B", 5.0f, 2.3f, 90f, 0f),
            ("C", -3.0f, -1.6f, 90f, 0f), ("C", 2.5f, 3.4f, 0f, 0.024f), ("C", -1.8f, 8.6f, 0f, 0f), ("C", 0.6f, -10.6f, 4f, 0f),
            ("D", -5.0f, -4.0f, 0f, 0f), ("D", 5.0f, -8.8f, 3f, 0f), ("D", 0.9f, 6.2f, 0f, 0f), ("B", -4.6f, -10.2f, 30f, 0f),
        };
        foreach (var p in plates)
            Place("SM_MetalPlate_" + p.v, new Vector3(p.x, p.y, p.z), p.yaw, floor);

        var patches = new (string v, float x, float z, float yaw)[]
        {
            ("A", -0.6f, -4.0f, 30f), ("A", 3.8f, -0.6f, 110f), ("A", -3.2f, 7.4f, 0f), ("A", 5.2f, 5.2f, 70f),
            ("B", 1.2f, -7.6f, 0f), ("B", -5.5f, -8.8f, 60f), ("B", 4.6f, 4.0f, 200f), ("B", -2.2f, 4.6f, 120f), ("B", 2.0f, 0.2f, 15f),
        };
        foreach (var p in patches)
            Place("SM_ConcretePatch_" + p.v, new Vector3(p.x, 0.003f, p.z), p.yaw, floor);

        Place("SM_Manhole", new Vector3(-1.6f, 0f, -3.2f), 20f, floor);
        Place("SM_Manhole", new Vector3(-0.2f, 0f, 4.3f), 75f, floor);
        Place("SM_FloorVent", new Vector3(0.6f, 0.06f, -5.0f), 0f, floor).name = "FloorVent_Steam";
        Place("SM_FloorVent", new Vector3(-3.8f, 0.06f, 5.6f), 90f, floor).name = "FloorVent_Steam";
        Place("SM_FloorVent", new Vector3(4.6f, 0.06f, -2.6f), 0f, floor);
        for (int i = 0; i < 5; i++)
            Place("SM_DrainChannel", new Vector3(6.5f, 0.045f, -9f + i * 4f), 0f, floor);
        for (int i = 0; i < 3; i++)
            Place("SM_DrainChannel", new Vector3(-4f + i * 4f, 0.045f, 0.5f), 90f, floor);

        // chain-link railing on the open edge (curb top at y = 0.16) and the near end
        var rail = Group("Railing");
        for (int i = 0; i < 11; i++)
            if (i != 8 && i != 9) // gap z 4..8: bridge to the junction pad
                Place("SM_Railing", new Vector3(-6.85f, 0.16f, -12f + i * 2f), 90f, rail);
        for (int i = 0; i <= 11; i++)
            if (i != 9)
                Place("SM_RailingPost", new Vector3(-6.85f, 0.16f, -12f + i * 2f), 0f, rail);
        for (int i = 0; i < 7; i++)
            if (i < 2 || i > 4) // gap x -3..3: entrance from the start pad
                Place("SM_Railing", new Vector3(-7f + i * 2f, 0f, -11.9f), 180f, rail);
        for (int i = 1; i <= 7; i++)
            if (i != 3 && i != 4)
                Place("SM_RailingPost", new Vector3(-7f + i * 2f, 0f, -11.9f), 0f, rail);
    }

    // ================================================================== buildings

    static void BuildBuildings()
    {
        var near = Group("Buildings_Near");
        Place("SM_Building_Front", new Vector3(1f, 0f, 16f), 180f, near);  // front wall at z = 10, facing the camera
        Place("SM_Building_Side", new Vector3(13f, 0f, -1f), -90f, near);  // front wall at x = 7, facing the plaza

        var far = Group("Buildings_Far");
        var towers = new (string m, Vector3 p, float yaw, Vector3 s)[]
        {
            // across the void on the left, facing the platform
            ("SM_Tower_A", new Vector3(LeftFront - 6f, 0f, -2f), 90f, Vector3.one),
            ("SM_Tower_E", new Vector3(LeftFront - 4.5f, 0f, 14f), 90f, Vector3.one),
            ("SM_Tower_C", new Vector3(LeftFront - 3f, 0f, 31f), 90f, Vector3.one),
            ("SM_Tower_B", new Vector3(-50f, 0f, 4f), 90f, Vector3.one),
            ("SM_Tower_D", new Vector3(-55f, 0f, 36f), 75f, Vector3.one),
            ("SM_Tower_A", new Vector3(-40f, 0f, 60f), 120f, new Vector3(1f, 1.3f, 1f)),
            // beyond the front building
            ("SM_Tower_B", new Vector3(6f, 0f, 46f), 180f, Vector3.one),
            ("SM_Tower_D", new Vector3(16f, 0f, 92f), 180f, Vector3.one),
            ("SM_Tower_C", new Vector3(26f, 0f, 40f), 200f, new Vector3(1.2f, 1.5f, 1.2f)),
            ("SM_Tower_E", new Vector3(-45f, 0f, 95f), 160f, new Vector3(1.3f, 1.6f, 1.3f)),
            ("SM_Tower_A", new Vector3(16f, 0f, 82f), 180f, new Vector3(1.2f, 1.5f, 1.2f)),
            // behind the side building and behind the camera
            ("SM_Tower_D", new Vector3(32f, 0f, 8f), -90f, Vector3.one),
            ("SM_Tower_B", new Vector3(44f, 0f, -36f), -90f, Vector3.one),
            ("SM_Tower_C", new Vector3(0f, 0f, -25f), 0f, Vector3.one),
            ("SM_Tower_E", new Vector3(-16f, 0f, -27f), 20f, Vector3.one),
            // distant silhouettes
            ("SM_Tower_D", new Vector3(-95f, 0f, 100f), 140f, new Vector3(1.5f, 1.3f, 1.5f)),
            ("SM_Tower_B", new Vector3(45f, 0f, 130f), 200f, new Vector3(1.5f, 1.4f, 1.5f)),
            ("SM_Tower_D", new Vector3(-100f, 0f, 50f), 100f, new Vector3(1.5f, 1.2f, 1.5f)),
            ("SM_Tower_A", new Vector3(-5f, 0f, 150f), 180f, new Vector3(2f, 1.8f, 2f)),
            ("SM_Tower_B", new Vector3(-62f, 0f, -12f), 80f, new Vector3(1.4f, 1.3f, 1.4f)),
            ("SM_Tower_C", new Vector3(-80f, 0f, 20f), 95f, new Vector3(1.6f, 1.6f, 1.6f)),
        };
        foreach (var t in towers)
        {
            var go = Place(t.m, t.p, t.yaw, far, t.s);
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
                r.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    // ================================================================== props

    static void BuildStreetFurniture()
    {
        var g = Group("Props");
        Place("SM_UtilityPole", new Vector3(-6.1f, 0f, -9.6f), 90f, g);
        Place("SM_UtilityPole", new Vector3(-6.1f, 0f, 5.5f), 90f, g);
        Place("SM_StreetLamp", new Vector3(6.2f, 0f, -3f), -90f, g);
        Place("SM_StreetLamp", new Vector3(-6.3f, 0f, 1f), 90f, g);

        // loose barrels and crates are physics props now: see BuildBreakables
        Place("SM_Barrier", new Vector3(-4.4f, 0f, -11.3f), 0f, g);
        Place("SM_VendingMachine", new Vector3(6.45f, 0f, -6.5f), -90f, g);
        Place("SM_JunctionBox", new Vector3(-6.2f, 1.2f, 10f), 180f, g);
        Place("SM_JunctionBox", new Vector3(7f, 1.0f, -2f), -90f, g);

        // AC units hung on the near facades
        var ac = new (Vector3 p, float yaw)[]
        {
            (new Vector3(-5.2f, 5.3f, 9.79f), 180f), (new Vector3(-0.3f, 5.6f, 9.79f), 180f), (new Vector3(7.6f, 5.2f, 9.79f), 180f),
            (new Vector3(0.6f, 8.6f, 9.79f), 180f), (new Vector3(6.79f, 5.0f, -9.5f), -90f), (new Vector3(6.79f, 8.4f, 5.6f), -90f),
            (new Vector3(6.79f, 4.9f, 8.2f), -90f), (new Vector3(6.79f, 11.5f, -5f), -90f),
        };
        foreach (var a in ac) Place("SM_ACUnit", a.p, a.yaw, g);
    }

    // ================================================================== landmarks: tower, pagoda, torii, lanterns, holograms

    static void BuildLandmarks()
    {
        var g = Group("Landmarks");
        Place("SM_CentralTower", new Vector3(-55f, 0f, 135f), 0f, g);
        Place("SM_Pagoda", new Vector3(-20f, 0f, 58f), 180f, g);
        Place("SM_Torii", new Vector3(-3.8f, 0f, 3f), 180f, g);
        Place("SM_SakuraTree", new Vector3(2.6f, 0f, 1.8f), 30f, g);

        // red paper lanterns strung on two cables over the plaza
        var strings = new[]
        {
            (PoleTip(new Vector3(-6.1f, 0f, 5.5f), 1, 1), new Vector3(-3.5f, 8.6f, 9.95f), 6),
            (new Vector3(6.99f, 7.8f, 2.0f), PoleTip(new Vector3(-6.1f, 0f, 5.5f), 0, 0), 9),
        };
        var cable = new Tubes();
        foreach (var (a, b, count) in strings)
        {
            var pts = Sagging(a, b, Vector3.Distance(a, b) * 0.07f, 40);
            cable.Add(pts, 0.02f, 6);
            for (int k = 1; k <= count; k++)
                Place("SM_Lantern", pts[k * 40 / (count + 1)], k * 37f, g);
        }
        MeshObject("LanternCables", SaveMesh(cable.ToMesh(), "CC_LanternCables"), mats["M_Cable"], g, true);

        // holograms: one on the tower corner across the void, one on the side building, a giant one on the central tower
        Place("SM_Hologram_Cyan", new Vector3(-21.5f, 13f, 26f), 154f, g, Vector3.one * 1.3f);
        Place("SM_Hologram_Red", new Vector3(6.3f, 12.5f, 0f), -90f, g);
        Place("SM_Hologram_Cyan", new Vector3(-49.4f, 30f, 119f), 160f, g, Vector3.one * 4f);
        Place("SM_Hologram_Red", new Vector3(-4f, 20f, 52.5f), 170f, g, Vector3.one * 1.5f);
    }

    static void Holo(string name, string tex, Color linear, float opacity)
    {
        var m = GetMat(name, Shader.Find("CyberCity/Hologram"));
        m.SetTexture("_MainTex", tex != null ? Tex(tex) : null);
        SetLinear(m, "_Color", linear);
        m.SetFloat("_Opacity", opacity);
        EditorUtility.SetDirty(m);
        mats[name] = m;
    }

    // ================================================================== breakable / pushable physics props

    const string PrefabDir = Root + "/Prefabs/Breakables";

    // model, break material, mass (kg), health, explodes when broken
    static readonly (string model, CCBreakable.BreakMaterial mat, float mass, float health, bool explosive)[] BreakableDefs =
    {
        ("SM_Break_Barrel", CCBreakable.BreakMaterial.Metal, 45f, 80f, false),
        ("SM_Break_Crate", CCBreakable.BreakMaterial.Wood, 18f, 40f, false),
        ("SM_Break_CargoCrate", CCBreakable.BreakMaterial.Metal, 70f, 150f, false),
        ("SM_Break_Cardboard", CCBreakable.BreakMaterial.Cardboard, 3f, 10f, false),
        ("SM_Break_TrashBin", CCBreakable.BreakMaterial.Plastic, 15f, 50f, false),
        ("SM_Break_Barricade", CCBreakable.BreakMaterial.Plastic, 10f, 30f, false),
        ("SM_Break_EnergyCell", CCBreakable.BreakMaterial.Energy, 25f, 30f, true),
    };

    // One prefab per prop: convex collider + Rigidbody (pushable) + CCBreakable (data for the future destruction system).
    static Dictionary<string, GameObject> BuildBreakablePrefabs()
    {
        EnsureFolder(PrefabDir);
        var prefabs = new Dictionary<string, GameObject>();
        foreach (var d in BreakableDefs)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModelDir}/{d.model}.fbx");
            if (model == null) throw new System.Exception("CyberCityBuilder: missing model " + d.model);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
            inst.name = "PF_" + d.model.Substring("SM_Break_".Length);
            foreach (var mf in inst.GetComponentsInChildren<MeshFilter>())
            {
                var mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                mc.convex = true;
            }
            var rb = inst.AddComponent<Rigidbody>();
            rb.mass = d.mass;
            rb.linearDamping = 0.2f;
            rb.angularDamping = 0.4f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = d.mass < 20f ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.Discrete;
            var br = inst.AddComponent<CCBreakable>();
            br.breakMaterial = d.mat;
            br.maxHealth = d.health;
            br.explosive = d.explosive;
            var slice = inst.AddComponent<CCSliceable>(); // the katana cuts it in two, red neon inside
            slice.kind = CCSliceable.Kind.Prop;
            slice.cutMaterial = mats["E_NeonRed"];
            if (d.explosive) slice.dustMaterial = Glow("G_Spark", "T_GlowRadial", Color.white * 2.5f, 0f, 0f, 0f); // blast sparks, tinted per particle
            prefabs[d.model] = PrefabUtility.SaveAsPrefabAsset(inst, $"{PrefabDir}/{inst.name}.prefab");
            Object.DestroyImmediate(inst);
        }
        return prefabs;
    }

    static void BuildBreakables()
    {
        var prefabs = BuildBreakablePrefabs();
        var g = Group("Breakables");
        void Put(string model, float x, float y, float z, float yaw, float pitch = 0f)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[model], g);
            go.transform.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(pitch, yaw, 0f));
        }
        // drum cluster by the front building, one tipped over
        Put("SM_Break_Barrel", -5.3f, 0f, 8.7f, 10f);
        Put("SM_Break_Barrel", -4.65f, 0f, 8.95f, 60f);
        Put("SM_Break_Barrel", -5.2f, 0f, 9.4f, 0f);
        Put("SM_Break_Barrel", -3.8f, 0.3f, 8.1f, 35f, 90f);
        // crates stacked against the shop wall, one by the torii
        Put("SM_Break_Crate", 2.2f, 0f, 9.2f, 10f);
        Put("SM_Break_Crate", 3.05f, 0f, 9.25f, -5f);
        Put("SM_Break_Crate", 2.62f, 0.7f, 9.22f, 30f);
        Put("SM_Break_Crate", -0.3f, 0f, 2.3f, 40f);
        // heavy cargo crates
        Put("SM_Break_CargoCrate", 5.6f, 0f, 9.2f, 0f);
        Put("SM_Break_CargoCrate", 4.8f, 0f, -9.6f, 15f);
        // cardboard boxes
        Put("SM_Break_Cardboard", 4.35f, 0f, 9.5f, 15f);
        Put("SM_Break_Cardboard", 4.38f, 0.406f, 9.48f, -12f);
        Put("SM_Break_Cardboard", 3.95f, 0f, 8.8f, 40f);
        Put("SM_Break_Cardboard", 6.0f, 0f, -8.6f, 8f);
        Put("SM_Break_Cardboard", 6.02f, 0.406f, -8.62f, -20f);
        // street bins
        Put("SM_Break_TrashBin", 5.95f, 0f, -5.2f, 0f);
        Put("SM_Break_TrashBin", -5.3f, 0f, 4.5f, 22f);
        // road barricades
        Put("SM_Break_Barricade", 2.4f, 0f, -5.8f, 25f);
        Put("SM_Break_Barricade", 3.8f, 0f, -11.0f, 0f);
        // glowing energy cells by the shop shutter
        Put("SM_Break_EnergyCell", -1.0f, 0f, 9.1f, 0f);
        Put("SM_Break_EnergyCell", -0.45f, 0f, 9.3f, 30f);
        Put("SM_Break_EnergyCell", 0.0f, 0f, 8.8f, 70f);
        // hangar cover
        Put("SM_Break_Barrel", 20.2f, 0f, -23.3f, 0f);
        Put("SM_Break_Barrel", 19.5f, 0f, -23.4f, 40f);
        Put("SM_Break_Crate", 8f, 0f, -23.3f, 10f);
        Put("SM_Break_Crate", 8f, 0.7f, -23.3f, 35f);
        Put("SM_Break_EnergyCell", 15.5f, 0f, -14.2f, 0f);
        Put("SM_Break_EnergyCell", 16.2f, 0f, -14f, 40f);
        // night market cover
        Put("SM_Break_Crate", -20.6f, 0f, 18.2f, 10f);
        Put("SM_Break_Crate", -20.6f, 0.7f, 18.2f, 35f);
        Put("SM_Break_Barrel", -9.3f, 0f, 18.4f, 0f);
        Put("SM_Break_Barrel", -9.5f, 0f, 19.1f, 40f);
        Put("SM_Break_CargoCrate", -15.5f, 0f, 21.2f, 10f);
        Put("SM_Break_Cardboard", -21.1f, 0f, 25.5f, 15f);
        Put("SM_Break_Cardboard", -9f, 0f, 27f, -20f);
        Put("SM_Break_EnergyCell", -16.6f, 0f, 27.4f, 0f);
        Put("SM_Break_EnergyCell", -13.4f, 0f, 27.4f, 45f);
        Put("SM_Break_TrashBin", -21.2f, 0f, 30.8f, 0f);
        // pagoda court cover
        Put("SM_Break_Barrel", -29.6f, 2f, 39.6f, 0f);
        Put("SM_Break_Barrel", -29.4f, 2f, 40.3f, 50f);
        Put("SM_Break_Crate", -10.4f, 2f, 45.3f, 15f);
        Put("SM_Break_Crate", -11.2f, 2f, 45.5f, -10f);
        Put("SM_Break_EnergyCell", -23.5f, 2f, 46f, 0f);
        Put("SM_Break_Cardboard", -30.2f, 2f, 45.2f, 20f);
        // boss arena hazards
        Put("SM_Break_EnergyCell", -27.5f, 2f, 90.5f, 0f);
        Put("SM_Break_EnergyCell", -12.5f, 2f, 90.5f, 0f);
        Put("SM_Break_EnergyCell", -20f, 2f, 101.5f, 0f);
    }

    // ================================================================== playable level: stages, player, enemies, encounters
    //
    // Linear route (Unity coordinates, y = walk height):
    //   Start pad (0,0,-16) -> E1 Torii Plaza -> bridge W -> E2 Junction ambush (-16,0,6) -> bridge N
    //   -> E3 Night Market (-15,0,24) with a sniper gantry (y 2.4) -> bridge -> E4 Pagoda Court (-20,2,42..69)
    //   -> bridge -> E5 Moon Arena boss (-20,2,90)

    static void BuildLevel(Camera cam)
    {
        var g = Group("Level");
        var walk = Group("Walkways");
        walk.SetParent(g, false);

        Place("SM_Deck_Start", new Vector3(0f, 0f, -15.75f), 0f, walk);
        Place("SM_Deck_Junction", new Vector3(-16f, 0f, 6f), 0f, walk);
        Place("SM_Deck_Market", new Vector3(-15f, 0f, 24f), 0f, walk);
        Place("SM_Gantry", new Vector3(-15f, 0f, 30f), 0f, walk);
        Place("SM_Stairs", new Vector3(-18.5f, 0f, 24f), 0f, walk);   // up to the gantry front edge (z 28)
        Place("SM_Stairs", new Vector3(-11.5f, 0f, 24f), 0f, walk);
        Place("SM_Deck_Court", new Vector3(-20f, 2f, 42.5f), 0f, walk);
        Place("SM_Steps", new Vector3(-20f, 2f, 46.1f), 0f, walk);    // onto the pagoda's stone base (y 3.2)
        Place("SM_ArenaDisc", new Vector3(-20f, 2f, 90f), 0f, walk);
        Bridge(walk, new Vector3(-7f, 0f, 6f), new Vector3(-13f, 0f, 6f));
        Bridge(walk, new Vector3(-16f, 0f, 9f), new Vector3(-16f, 0f, 16f));
        Bridge(walk, new Vector3(-15f, 2.4f, 32f), new Vector3(-15f, 2f, 38f));
        Bridge(walk, new Vector3(-20f, 2f, 69f), new Vector3(-20f, 2f, 74.3f));

        var rails = Group("LevelRailings");
        rails.SetParent(g, false);
        // start pad
        RailRun(rails, new Vector3(-5f, 0f, -19.5f), new Vector3(-5f, 0f, -12f));
        RailRun(rails, new Vector3(5f, 0f, -19.5f), new Vector3(5f, 0f, -18f)); // opening z -18..-14: bridge from the hangar
        RailRun(rails, new Vector3(5f, 0f, -14f), new Vector3(5f, 0f, -12f));
        RailRun(rails, new Vector3(-5f, 0f, -19.5f), new Vector3(5f, 0f, -19.5f));
        // junction pad (openings east and north)
        RailRun(rails, new Vector3(-19f, 0f, 3f), new Vector3(-19f, 0f, 9f));
        RailRun(rails, new Vector3(-19f, 0f, 3f), new Vector3(-13f, 0f, 3f));
        RailRun(rails, new Vector3(-19f, 0f, 9f), new Vector3(-18f, 0f, 9f));
        RailRun(rails, new Vector3(-14f, 0f, 9f), new Vector3(-13f, 0f, 9f));
        RailRun(rails, new Vector3(-13f, 0f, 3f), new Vector3(-13f, 0f, 4f));
        RailRun(rails, new Vector3(-13f, 0f, 8f), new Vector3(-13f, 0f, 9f));
        // market deck (opening south for the bridge; the gantry covers the north side)
        RailRun(rails, new Vector3(-22f, 0f, 16f), new Vector3(-22f, 0f, 32f));
        RailRun(rails, new Vector3(-8f, 0f, 16f), new Vector3(-8f, 0f, 32f));
        RailRun(rails, new Vector3(-22f, 0f, 16f), new Vector3(-18f, 0f, 16f));
        RailRun(rails, new Vector3(-14f, 0f, 16f), new Vector3(-8f, 0f, 16f));
        RailRun(rails, new Vector3(-22f, 0f, 32f), new Vector3(-20f, 0f, 32f));
        RailRun(rails, new Vector3(-10f, 0f, 32f), new Vector3(-8f, 0f, 32f));
        RailRun(rails, new Vector3(-20f, 0f, 32f), new Vector3(-10f, 0f, 32f)); // under the gantry
        // gantry (openings at both stair tops and the bridge north)
        RailRun(rails, new Vector3(-17f, 2.4f, 28f), new Vector3(-13f, 2.4f, 28f));
        RailRun(rails, new Vector3(-20f, 2.4f, 32f), new Vector3(-17f, 2.4f, 32f));
        RailRun(rails, new Vector3(-13f, 2.4f, 32f), new Vector3(-10f, 2.4f, 32f));
        RailRun(rails, new Vector3(-20f, 2.4f, 28f), new Vector3(-20f, 2.4f, 32f));
        RailRun(rails, new Vector3(-10f, 2.4f, 28f), new Vector3(-10f, 2.4f, 32f));
        // pagoda court + plinth sides (opening south for the bridge, north for the arena bridge)
        RailRun(rails, new Vector3(-31f, 2f, 38f), new Vector3(-17f, 2f, 38f));
        RailRun(rails, new Vector3(-13f, 2f, 38f), new Vector3(-9f, 2f, 38f));
        RailRun(rails, new Vector3(-31f, 2f, 38f), new Vector3(-31f, 2f, 69f));
        RailRun(rails, new Vector3(-9f, 2f, 38f), new Vector3(-9f, 2f, 69f));
        RailRun(rails, new Vector3(-31f, 2f, 69f), new Vector3(-22f, 2f, 69f));
        RailRun(rails, new Vector3(-18f, 2f, 69f), new Vector3(-9f, 2f, 69f));
        // arena rim, open toward the entrance bridge (-Z side)
        var arena = new Vector3(-20f, 2f, 90f);
        for (int k = 0; k < 16; k++)
        {
            float a0 = Mathf.PI * 2f * (k + 0.5f) / 16f - Mathf.PI / 2f;
            float a1 = Mathf.PI * 2f * (k + 1.5f) / 16f - Mathf.PI / 2f;
            if (k == 15) continue; // the side centred on -Z (between vertex 15 and 0) is the entrance
            RailRun(rails, arena + new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * 15.75f, arena + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * 15.75f);
        }

        // set dressing that frames each stage
        var dress = Group("LevelDressing");
        dress.SetParent(g, false);
        Place("SM_StreetLamp", new Vector3(-21.3f, 0f, 17f), 90f, dress);
        Place("SM_StreetLamp", new Vector3(-8.7f, 0f, 23f), -90f, dress);
        Place("SM_Barrier", new Vector3(-18f, 0f, 20f), 0f, dress);
        Place("SM_Barrier", new Vector3(-11.5f, 0f, 21.5f), 20f, dress);
        Place("SM_ArenaPillar", new Vector3(-18.2f, 2f, 39.2f), 0f, dress);       // gate at the court landing
        Place("SM_ArenaPillar", new Vector3(-11.8f, 2f, 39.2f), 180f, dress);
        Place("SM_Barrier", new Vector3(-26f, 2f, 41f), 90f, dress);
        Place("SM_Barrier", new Vector3(-13.5f, 2f, 42.8f), -15f, dress);
        Place("SM_Torii", new Vector3(-20f, 2f, 76.6f), 180f, dress);
        foreach (float deg in new[] { -40f, 10f, 60f, 120f, 170f, 220f })
        {
            float r = deg * Mathf.Deg2Rad;
            Place("SM_ArenaPillar", arena + new Vector3(Mathf.Cos(r), 0f, Mathf.Sin(r)) * 10.5f, -deg + 90f, dress);
        }

        BuildStationHangar(walk, rails, dress);
        var player = BuildPlayer(cam);
        BuildEncounters(g, player);
    }

    // ---- S1 Moonlight Station (new start) and S2 Hangar, south-east of the old start pad (now the plaza gate)
    static void BuildStationHangar(Transform walk, Transform rails, Transform dress)
    {
        Place("SM_Deck_Station", new Vector3(16.9f, 0f, -36f), 0f, walk);   // x 12..21.8, z -45..-27
        Place("SM_Deck_Hangar", new Vector3(14f, 0f, -18.5f), 0f, walk);    // x 7..21, z -24..-13
        Bridge(walk, new Vector3(16f, 0f, -27f), new Vector3(16f, 0f, -24f));
        Bridge(walk, new Vector3(7f, 0f, -16f), new Vector3(5f, 0f, -16f));
        for (int i = 0; i < 6; i++) Place("SM_MaglevRail", new Vector3(23.5f, 0f, -100f + i * 20f), 0f, walk);
        Place("SM_MaglevCar", new Vector3(23.5f, 0.1f, -36f), 0f, walk);
        Place("SM_StationCanopy", new Vector3(16.3f, 0f, -36f), 0f, walk);
        Place("SM_StationSign", new Vector3(16.3f, 3.2f, -30f), 180f, dress);
        foreach (float x in new[] { 13f, 15.2f, 17.4f, 19.6f }) Place("SM_TicketGate", new Vector3(x, 0f, -28.5f), 0f, dress); // 1.1 m passages
        Place("SM_Bench", new Vector3(13.2f, 0f, -40f), 90f, dress);
        Place("SM_Bench", new Vector3(13.2f, 0f, -34f), 90f, dress);
        Place("SM_VendingMachine", new Vector3(12.6f, 0f, -37f), 90f, dress);
        Place("SM_Container_Red", new Vector3(18.8f, 0f, -19f), 0f, walk);
        Place("SM_Stairs", new Vector3(13.6f, 0f, -16.5f), 90f, walk);        // up onto the red container (y 2.4); keeps a lane open south of it
        Place("SM_Container_Grey", new Vector3(10.2f, 0f, -21.6f), 90f, walk);
        Place("SM_CargoCrane", new Vector3(14f, 0f, -13.8f), 0f, walk);
        var car = Place("SM_HoverCar_B", new Vector3(11.2f, 0f, -14.3f), 80f, dress); // parked, used as cover
        car.AddComponent<BoxCollider>();

        RailRun(rails, new Vector3(12f, 0f, -45f), new Vector3(12f, 0f, -27f));
        RailRun(rails, new Vector3(12f, 0f, -45f), new Vector3(21.8f, 0f, -45f));
        RailRun(rails, new Vector3(12f, 0f, -27f), new Vector3(14f, 0f, -27f));
        RailRun(rails, new Vector3(18f, 0f, -27f), new Vector3(21.8f, 0f, -27f));
        RailRun(rails, new Vector3(7f, 0f, -24f), new Vector3(14f, 0f, -24f));
        RailRun(rails, new Vector3(18f, 0f, -24f), new Vector3(21f, 0f, -24f));
        RailRun(rails, new Vector3(21f, 0f, -24f), new Vector3(21f, 0f, -13f));
        RailRun(rails, new Vector3(7f, 0f, -13f), new Vector3(21f, 0f, -13f));
        RailRun(rails, new Vector3(7f, 0f, -24f), new Vector3(7f, 0f, -18f));
        RailRun(rails, new Vector3(7f, 0f, -14f), new Vector3(7f, 0f, -13f));
    }

    static void DressStationHangar(Transform g, Material wet, Material coneWhite, Material whitePool, Material redPool, Material cyanPool, Material cyanHalo)
    {
        var flat = Quaternion.Euler(90f, 0f, 0f);
        var cab = new Tubes();
        var lan = new Tubes();
        void cable(Vector3 a, Vector3 b, float sag) => cab.Add(Sagging(a, b, Vector3.Distance(a, b) * sag), 0.025f, 6);
        void lanterns(Vector3 a, Vector3 b, int count, float floorY)
        {
            var pts = Sagging(a, b, Vector3.Distance(a, b) * 0.07f, 40);
            lan.Add(pts, 0.02f, 6);
            for (int k = 1; k <= count; k++)
            {
                var p = pts[k * 40 / (count + 1)];
                Place("SM_Lantern", p, k * 41f, g);
                Card(g, "LanternPool", new Vector3(p.x, floorY + 0.07f, p.z), flat, new Vector2(2.4f, 2.4f), redPool);
            }
        }
        Card(g, "WetFilm", new Vector3(16.9f, 0.036f, -36f), flat, new Vector2(9.8f, 18f), wet);
        Card(g, "WetFilm", new Vector3(14f, 0.036f, -18.5f), flat, new Vector2(14f, 11f), wet);
        Card(g, "WetFilm", new Vector3(16f, 0.04f, -25.5f), flat, new Vector2(3.9f, 3f), wet);
        Card(g, "WetFilm", new Vector3(6f, 0.04f, -16f), flat, new Vector2(2f, 3.9f), wet);
        Scatter(g, new Vector3(16.9f, 0f, -36f), new Vector2(9.8f, 18f), 21, 4, 2, false, 0);
        Scatter(g, new Vector3(14f, 0f, -18.5f), new Vector2(14f, 11f), 22, 6, 2, true, 1);
        foreach (var y in new[] { -42f, -38f, -34f, -30f })
            Card(g, "CanopyPool", new Vector3(16.3f, 0.07f, y), flat, new Vector2(6f, 3f), whitePool);
        Card(g, "VendPool", new Vector3(13.6f, 0.07f, -37f), flat, new Vector2(2.2f, 2.6f), cyanPool);
        Card(g, "TrainGlow", new Vector3(21.9f, 1.8f, -36f), Quaternion.Euler(0f, 90f, 0f), new Vector2(16f, 3f), cyanHalo);
        var cone = MeshObject("LampCone", coneMesh, coneWhite, g, false);       // light under the crane trolley
        cone.transform.position = new Vector3(15.5f, 8.4f, -13.8f);
        Card(g, "LampPool", new Vector3(15.5f, 0.07f, -15f), flat, new Vector2(5f, 5f), whitePool);

        SwapMaterial(Place("SM_NeonSign_Red", new Vector3(13f, 7f, -12.9f), 180f, g), "E_NeonRed", "E_NeonCyan");
        Card(g, "NeonHalo", new Vector3(13f, 7f, -13.4f), Quaternion.identity, new Vector2(5f, 8f), cyanHalo);
        Place("SM_Hologram_Red", new Vector3(14f, 10.5f, -13.5f), 180f, g);
        Place("SM_NeonSign_Small", new Vector3(16.3f, 2.6f, -27.6f), 180f, g);
        Place("SM_RailSign_A", new Vector3(21f, 0f, -20f), 0f, g);

        var gatePole = new Vector3(4.4f, 0f, -18.9f);
        lanterns(new Vector3(8.5f, 7.5f, -12.05f), PoleTip(gatePole, 0, 3), 6, 0f);
        lanterns(new Vector3(12f, 4.4f, -27.2f), new Vector3(21f, 4.4f, -27.2f), 5, 0f);
        for (int i = 0; i < 6; i++)
            cable(new Vector3(8f + i * 2f, 10f + i * 1.2f, -12.05f), new Vector3(12f + i * 1.8f, 4.5f, -27.5f - i * 0.5f), 0.06f);
        for (int s = 0; s < 3; s++)
            cable(PoleTip(gatePole, 1, s), new Vector3(7.5f + s * 2f, 9f + s, -12.05f), 0.05f);
        MeshObject("StationCables", SaveMesh(cab.ToMesh(), "CC_StationCables"), mats["M_Cable"], g, true);
        MeshObject("StationLanternCables", SaveMesh(lan.ToMesh(), "CC_StationLanternCables"), mats["M_Cable"], g, true);
    }

    static void Bridge(Transform parent, Vector3 a, Vector3 b)
    {
        var d = b - a;
        var go = Place("SM_Bridge", (a + b) * 0.5f, 0f, parent);
        go.transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
        go.transform.localScale = new Vector3(1f, 1f, d.magnitude / 6f);
    }

    // Chain-link railing from a to b in ~2 m segments, posts at every joint.
    static void RailRun(Transform parent, Vector3 a, Vector3 b)
    {
        var d = b - a;
        float len = d.magnitude;
        if (len < 0.3f) return;
        int n = Mathf.Max(1, Mathf.RoundToInt(len / 2f));
        float seg = len / n;
        var dir = d / len;
        float yaw = Mathf.Atan2(dir.z, -dir.x) * Mathf.Rad2Deg; // the segment mesh runs along its local -X
        for (int i = 0; i < n; i++)
        {
            var r = Place("SM_Railing", a + dir * (seg * i), yaw, parent);
            r.transform.localScale = new Vector3(seg / 2f, 1f, 1f);
        }
        for (int i = 0; i <= n; i++)
            Place("SM_RailingPost", a + dir * (seg * i), 0f, parent);
    }

    static void SetLayer(GameObject go, int layer)
    {
        foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
    }

    static CCPlayerRespawn BuildPlayer(Camera cam)
    {
        var actions = AssetDatabase.LoadAssetAtPath<UnityEngine.InputSystem.InputActionAsset>("Assets/InputSystem_Actions.inputactions");
        if (actions == null) throw new System.Exception("CyberCityBuilder: Assets/InputSystem_Actions.inputactions not found");
        var player = new GameObject("Player");
        player.transform.SetParent(root, false);
        player.transform.SetPositionAndRotation(new Vector3(16.5f, 0.05f, -42.5f), Quaternion.identity);
        var cc = player.AddComponent<CharacterController>();
        cc.height = 2.3f;
        cc.radius = 0.45f;
        cc.center = new Vector3(0f, 1.15f, 0f);
        cc.stepOffset = 0.35f;
        cc.slopeLimit = 50f;
        var pc = player.AddComponent<CCPlayerController>();
        pc.actions = actions;
        pc.cameraTransform = cam.transform;
        player.AddComponent<CCRigidbodyPusher>();
        var respawn = player.AddComponent<CCPlayerRespawn>();
        player.AddComponent<CCPlayerHealth>(); // 100 HP, bar top-left
        player.AddComponent<CCDeathScreen>().font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Font/NeoDunggeunmoPro-Regular.ttf"); // ERROR + rewind
        var controllerAsset = SetupPlayerAnimation(pc.walkSpeed, pc.sprintSpeed, pc.strafeSpeed, pc.guardMoveSpeed);
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerModelPath);
        var vis = (GameObject)PrefabUtility.InstantiatePrefab(model, player.transform);
        vis.name = "GEKKOU";
        vis.transform.localPosition = Vector3.zero;
        vis.transform.localRotation = Quaternion.identity;
        var anim = vis.GetComponent<Animator>();
        if (anim == null) anim = vis.AddComponent<Animator>();
        anim.runtimeAnimatorController = controllerAsset;
        anim.applyRootMotion = false; // CCPlayerController moves the body; clips play in place
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        pc.animator = anim;
        AddPlayerSprings(vis);
        var cutter = player.AddComponent<CCKatanaCutter>(); // swings slice CCSliceable props and enemies
        cutter.animator = anim;
        player.AddComponent<CCExecution>(); // perfect guard -> slow motion: draw cuts with the mouse -> they are performed
        foreach (var t in vis.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Katana_Handle") cutter.bladeBase = t;
            if (t.name == "Katana_Bend.002_end") cutter.bladeTip = t;
        }
        if (cutter.bladeBase == null || cutter.bladeTip == null) Debug.LogWarning("CyberCityBuilder: katana blade bones not found");
        cutter.clashMaterial = Glow("G_Spark", "T_GlowRadial", Color.white * 2.5f, 0f, 0f, 0f); // clash sparks, tinted per particle
        AddStaggerPose(vis, "Katana");
        // the holo ring around the head is skinned to the hips, so it tumbled with every roll and swing: bake it once
        // in the default pose and hang it on the Player root, which only moves and turns
        var ringSkin = vis.transform.Find("Info_circle_Geo")?.GetComponent<SkinnedMeshRenderer>();
        if (ringSkin != null)
        {
            var ringMesh = new Mesh();
            ringSkin.BakeMesh(ringMesh); // already in metres (the renderer's x100 FBX scale is not applied again)
            ringMesh.RecalculateBounds();
            var ring = MeshObject("HeadRing", SaveMesh(ringMesh, "CC_GekkouRing"), ringSkin.sharedMaterial, player.transform, false);
            ring.transform.SetPositionAndRotation(ringSkin.transform.position, ringSkin.transform.rotation);
            ring.GetComponent<MeshRenderer>().sharedMaterials = ringSkin.sharedMaterials;
            ringSkin.gameObject.SetActive(false);
        }
        else Debug.LogWarning("CyberCityBuilder: GEKKOU Info_circle_Geo (head ring) not found");
        SetLayer(player, 2); // Ignore Raycast: the camera's collision probe skips the player
        LogBounds(vis, "player GEKKOU");

        var orbit = cam.gameObject.AddComponent<CCThirdPersonCamera>();
        orbit.target = player.transform;
        orbit.actions = actions;
        orbit.lockMarkerMaterial = Glow("G_LockRing", null, new Color(1f, 0.08f, 0.06f) * 2.2f, 0f, 0f, 0f); // hollow red neon ring
        return respawn;
    }

    // ---- player animation: GEKKOU_lowpoly_shared.fbx carries the Mixamo rig and the clips
    // Idle / Walk / Run / KatanaCombo / YamatoComboA (Blender takes "GEKKOU_Rig|AN_Gekkou_<name>").
    const string PlayerModelPath = "Assets/Models/GEKKOU/GEKKOU_lowpoly_shared.fbx";
    // RunNinja (Run leaning forward), RunSlash (forward-leaning horizontal cut), Guard (block), ... from Tools/Characters/gekkou_extra_anims.py
    const string PlayerExtraAnimPath = "Assets/Models/GEKKOU/GEKKOU_anims_extra.fbx";
    const string PlayerMatDir = "Assets/Materials/Gekkou";
    const string PlayerAnimDir = "Assets/Animation/GEKKOU";
    static readonly string[] PlayerLoopClips = { "Idle", "Walk", "Run", "RunNinja", "WalkBack", "StrafeLeft", "StrafeRight", "BackLeft", "BackRight",
        "KendoIdle", "KendoWalkF", "KendoWalkB", "KendoWalkL", "KendoWalkR", "GuardWalkF", "GuardWalkB", "GuardWalkL", "GuardWalkR" };
    // index = AttackIndex: 0-2 the 3-hit combo, 3 the running slash (CCPlayerController picks it at a run)
    static readonly string[] PlayerAttackClips = { "Yamato1", "Yamato2", "Yamato3", "RunSlash" };
    const int PlayerComboHits = 3;
    // last Blender frame kept: KatanaCombo's cut follows through by frame 39, then it raises the sword overhead and holds
    // it there for ~2 s (ending the hit on that raise read as a wind-up that never comes down)
    static readonly Dictionary<string, int> PlayerClipEnd = new Dictionary<string, int> { { "KatanaCombo", 39 } };
    // the block ("Guard"): a still pose from gekkou_extra_anims.py (KatanaCombo's frame 10 with the blade turned across
    // the chest); not looped, so the state clamps on its last frame
    // the player's combo: YamatoCombo (gekkou_extra_anims.py: YamatoComboA with the katana held rigidly in the hand and
    // hit 2's body snap spread, 2 frames longer from hit 2 on) holds three cuts, each its own hit (Blender frames, split
    // inside the holds), then the sheathing up to the sword seated in the scabbard
    static readonly Dictionary<string, (string name, int first, int last)[]> PlayerClipSplit = new Dictionary<string, (string, int, int)[]>
    {
        { "YamatoCombo", new[] { ("Yamato1", 1, 18), ("Yamato2", 18, 38), ("Yamato3", 38, 59), ("Sheath", 59, 81) } },
    };
    // enemies keep the longer cuts: their wind-up is what makes a blow readable and parryable
    static readonly Dictionary<string, (string name, int first, int last)[]> EnemyClipSplit = new Dictionary<string, (string, int, int)[]>
    {
        { "YamatoComboA", new[] { ("Yamato1", 1, 33), ("Yamato2", 33, 55), ("Yamato3", 55, 75) } },
    };
    const float AttackExitBlend = 0.2f; // s: attack end pose -> locomotion

    static string ClipShortName(string take) => take.Substring(take.LastIndexOf('_') + 1);

    // names each take after its last "_" part, loops the locomotion clips, trims KatanaCombo and splits YamatoComboA
    // into its cuts (player and enemy takes share the same source animation, each with its own split)
    static void SetupClips(ModelImporter mi, Dictionary<string, (string name, int first, int last)[]> split)
    {
        var clips = new List<ModelImporterClipAnimation>();
        foreach (var c in mi.defaultClipAnimations)
        {
            c.name = ClipShortName(c.takeName);
            c.loopTime = System.Array.IndexOf(PlayerLoopClips, c.name) >= 0; // Blender loops end on a copy of frame 1, as Unity expects
            if (PlayerClipEnd.TryGetValue(c.name, out int end)) c.lastFrame = Mathf.Min(c.lastFrame, c.firstFrame + end - 1);
            if (!split.TryGetValue(c.name, out var parts)) { clips.Add(c); continue; }
            foreach (var (part, first, last) in parts)
                clips.Add(new ModelImporterClipAnimation { name = part, takeName = c.takeName,
                    firstFrame = c.firstFrame + first - 1, lastFrame = c.firstFrame + last - 1 });
        }
        mi.clipAnimations = clips.ToArray();
        mi.animationCompression = ModelImporterAnimationCompression.Off; // keep the katana exactly in the hand
        mi.SaveAndReimport();
    }

    // Ground speed of the in-place loops, measured in Blender from the planted toe's velocity
    // (Tools/Characters: Walk 1.14 m/s, Run 4.54 m/s). Unity can't derive it (no root motion in the clips).
    const float WalkClipSpeed = 1.14f;
    const float RunClipSpeed = 4.54f;
    const float StrollSpeed = 1.4f; // Speed at which the blend tree shows the pure walk cycle

    // Imports the rigged model as Generic so every bone plays exactly as authored in Blender (Humanoid retargeting
    // re-solved the arms but not the root-level Katana bone, so the sword left the hand, and it slid the feet),
    // points its materials at the Gekkou toon materials, and builds AC_Gekkou: a Speed blend tree
    // (Idle / Walk / Run, each played at the rate that keeps the planted foot still) plus two attack combos.
    static RuntimeAnimatorController SetupPlayerAnimation(float walkSpeed, float runSpeed, float strafeSpeed, float guardSpeed)
    {
        var imp = (ModelImporter)AssetImporter.GetAtPath(PlayerModelPath);
        if (imp == null) throw new System.Exception("CyberCityBuilder: missing " + PlayerModelPath);
        imp.importAnimation = true;
        imp.animationType = ModelImporterAnimationType.Generic;
        imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        imp.motionNodeName = "";
        imp.optimizeGameObjects = false; // spring bones need the hair / smoke / sleeve transforms
        imp.importCameras = false;
        imp.importLights = false;
        imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        imp.materialLocation = ModelImporterMaterialLocation.InPrefab;
        imp.SaveAndReimport();

        // remap every embedded material by name; "white.001" style duplicates fall back to "white"
        var toonMats = new Dictionary<string, Material>();
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { PlayerMatDir }))
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
            toonMats[m.name] = m;
        }
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(PlayerModelPath))
        {
            if (!(o is Material src)) continue;
            string n = src.name;
            if (!toonMats.ContainsKey(n) && System.Text.RegularExpressions.Regex.IsMatch(n, @"\.\d{3}$")) n = n.Substring(0, n.Length - 4);
            if (toonMats.TryGetValue(n, out var dst)) imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), src.name), dst);
            else Debug.LogWarning($"CyberCityBuilder: no Gekkou material for '{src.name}'");
        }

        SetupClips(imp, PlayerClipSplit);
        // the extra clips' armature-only FBX binds to the same bone paths (Generic animation is path based)
        var extra = (ModelImporter)AssetImporter.GetAtPath(PlayerExtraAnimPath);
        if (extra == null) throw new System.Exception("CyberCityBuilder: missing " + PlayerExtraAnimPath + " (run Tools/Characters/gekkou_extra_anims.py)");
        extra.importAnimation = true;
        extra.animationType = ModelImporterAnimationType.Generic;
        extra.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        extra.motionNodeName = "";
        extra.materialImportMode = ModelImporterMaterialImportMode.None;
        extra.preserveHierarchy = true; // its lone root GEKKOU_Rig must stay in the curve paths, as in the player model
        SetupClips(extra, PlayerClipSplit);

        var clipByName = new Dictionary<string, AnimationClip>();
        foreach (var p in new[] { PlayerModelPath, PlayerExtraAnimPath })
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(p))
                if (o is AnimationClip ac && !ac.name.StartsWith("__preview__")) clipByName[ac.name] = ac;
        AnimationClip Clip(string n)
        {
            if (!clipByName.TryGetValue(n, out var c)) throw new System.Exception($"CyberCityBuilder: GEKKOU clip '{n}' not found (have: {string.Join(", ", clipByName.Keys)})");
            return c;
        }

        EnsureFolder(PlayerAnimDir);
        string path = PlayerAnimDir + "/AC_Gekkou.controller";
        AssetDatabase.DeleteAsset(path);
        var ctrl = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(path);
        ctrl.AddParameter("MoveX", AnimatorControllerParameterType.Float); // local velocity, m/s (right +)
        ctrl.AddParameter("MoveZ", AnimatorControllerParameterType.Float); // (forward +)
        ctrl.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
        ctrl.AddParameter("AttackIndex", AnimatorControllerParameterType.Int);
        var sm = ctrl.layers[0].stateMachine;

        var loco = ctrl.CreateBlendTreeInController("Locomotion", out var tree, 0);
        tree.blendType = UnityEditor.Animations.BlendTreeType.FreeformDirectional2D;
        tree.blendParameter = "MoveX";
        tree.blendParameterY = "MoveZ";
        // each clip sits at the velocity it shows and plays at speed / its ground speed, so the planted foot
        // moves exactly with the floor
        tree.AddChild(Clip("Idle"), Vector2.zero);
        tree.AddChild(Clip("Walk"), new Vector2(0f, StrollSpeed));
        tree.AddChild(Clip("RunNinja"), new Vector2(0f, walkSpeed)); // same legs as Run, so RunClipSpeed still holds
        tree.AddChild(Clip("RunNinja"), new Vector2(0f, runSpeed));
        tree.AddChild(Clip("WalkBack"), new Vector2(0f, -strafeSpeed));
        tree.AddChild(Clip("StrafeLeft"), new Vector2(-strafeSpeed, 0f));
        tree.AddChild(Clip("StrafeRight"), new Vector2(strafeSpeed, 0f));
        tree.AddChild(Clip("BackLeft"), new Vector2(-strafeSpeed, -strafeSpeed) * Mathf.Sqrt(0.5f));
        tree.AddChild(Clip("BackRight"), new Vector2(strafeSpeed, -strafeSpeed) * Mathf.Sqrt(0.5f));
        var ch = tree.children;
        ch[1].timeScale = StrollSpeed / WalkClipSpeed;
        ch[2].timeScale = walkSpeed / RunClipSpeed;
        ch[3].timeScale = runSpeed / RunClipSpeed;
        for (int i = 4; i < ch.Length; i++) ch[i].timeScale = strafeSpeed / WalkClipSpeed;
        tree.children = ch;
        sm.defaultState = loco;
        // the locomotion clips carry the katana in its scabbard: after a cut or a block, sheathe it (the combo take's
        // chiburi + noto) instead of blending it back into the scabbard in 0.2 s. Wired up below, once every state exists.
        var sheathe = sm.AddState("Sheath", new Vector3(560f, 0f, 0f));
        sheathe.motion = Clip("Sheath");

        var attackStates = new UnityEditor.Animations.AnimatorState[PlayerAttackClips.Length];
        for (int i = 0; i < PlayerAttackClips.Length; i++)
        {
            var st = attackStates[i] = sm.AddState(PlayerAttackClips[i], new Vector3(300f, 120f * i, 0f));
            st.motion = Clip(PlayerAttackClips[i]);
            st.tag = "Attack";
            var into = loco.AddTransition(st);
            into.hasExitTime = false;
            into.duration = 0.08f;
            into.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Attack");
            into.AddCondition(UnityEditor.Animations.AnimatorConditionMode.Equals, i, "AttackIndex");
        }
        for (int i = 0; i < PlayerAttackClips.Length; i++)
        {
            var st = attackStates[i];
            float exit = Mathf.Clamp01(1f - AttackExitBlend / st.motion.averageDuration);
            // combo: a press buffered during hit i flows into hit i+1 as hit i winds down (listed first, so it wins
            // over the exit below when both are due)
            if (i + 1 < PlayerComboHits)
            {
                var next = st.AddTransition(attackStates[i + 1]);
                next.hasExitTime = true;
                next.exitTime = exit;
                next.hasFixedDuration = true;
                next.duration = 0.08f; // the next cut peaks within ~6 frames: a longer blend would smear it
                next.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Attack");
                next.AddCondition(UnityEditor.Animations.AnimatorConditionMode.Equals, i + 1, "AttackIndex");
            }
            // start blending out so the blend ends with the clip: no frozen last frame before the sheathing picks up
            var back = st.AddTransition(sheathe);
            back.hasExitTime = true;
            back.hasFixedDuration = true;
            back.duration = AttackExitBlend;
            back.exitTime = exit;
            // CCPlayerController frees the player as soon as this blend starts: let the next state's roll / guard /
            // attack / move transitions cut in instead of waiting 0.2 s (the body slid through a roll in the attack pose)
            back.interruptionSource = UnityEditor.Animations.TransitionInterruptionSource.Destination;
        }
        // roll (Space): in-place clip, CCPlayerController moves the player
        ctrl.AddParameter("Roll", AnimatorControllerParameterType.Trigger);
        var roll = sm.AddState("Roll", new Vector3(300f, -120f, 0f));
        roll.motion = Clip("Roll");
        roll.tag = "Roll";
        var rollIn = loco.AddTransition(roll);
        rollIn.hasExitTime = false;
        rollIn.duration = 0.05f;
        rollIn.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Roll");
        var rollOut = roll.AddTransition(loco);
        rollOut.hasExitTime = true;
        rollOut.hasFixedDuration = true;
        rollOut.duration = 0.12f;
        rollOut.exitTime = Mathf.Clamp01(1f - 0.12f / roll.motion.averageDuration);
        rollOut.interruptionSource = UnityEditor.Animations.TransitionInterruptionSource.Destination;
        // block (right mouse): held guard pose while "Guard" is on
        ctrl.AddParameter("Guard", AnimatorControllerParameterType.Bool);
        var guard = sm.AddState("Guard", new Vector3(300f, -240f, 0f));
        // still block, or stepping slowly in any direction while holding it (CCPlayerController.guardMoveSpeed): each
        // guard-walk clip sits at the velocity it shows and plays at speed / its ground speed, so the feet don't skate
        var guardMove = new UnityEditor.Animations.BlendTree
        {
            name = "GuardMove",
            blendType = UnityEditor.Animations.BlendTreeType.FreeformDirectional2D,
            blendParameter = "MoveX",
            blendParameterY = "MoveZ",
            hideFlags = HideFlags.HideInHierarchy,
        };
        AssetDatabase.AddObjectToAsset(guardMove, ctrl);
        guardMove.AddChild(Clip("Guard"), Vector2.zero);
        guardMove.AddChild(Clip("GuardWalkF"), new Vector2(0f, guardSpeed));
        guardMove.AddChild(Clip("GuardWalkB"), new Vector2(0f, -guardSpeed));
        guardMove.AddChild(Clip("GuardWalkL"), new Vector2(-guardSpeed, 0f));
        guardMove.AddChild(Clip("GuardWalkR"), new Vector2(guardSpeed, 0f));
        var gch = guardMove.children;
        for (int i = 1; i < gch.Length; i++) gch[i].timeScale = guardSpeed / WalkClipSpeed;
        guardMove.children = gch;
        guard.motion = guardMove;
        guard.tag = "Guard";
        var guardIn = loco.AddTransition(guard);
        guardIn.hasExitTime = false;
        guardIn.duration = 0.08f;
        guardIn.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Guard");
        // Space while guarding rolls at once, not after the guard has blended back to Locomotion (listed first: the
        // roll also drops "Guard", and the first transition whose conditions hold wins)
        var guardRoll = guard.AddTransition(roll);
        guardRoll.hasExitTime = false;
        guardRoll.duration = 0.05f;
        guardRoll.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Roll");
        var guardOut = guard.AddTransition(sheathe);
        guardOut.hasExitTime = false;
        guardOut.duration = 0.12f;
        guardOut.AddCondition(UnityEditor.Animations.AnimatorConditionMode.IfNot, 0f, "Guard");
        guardOut.interruptionSource = UnityEditor.Animations.TransitionInterruptionSource.Destination;

        // execution (CCExecution, after a perfect guard): from any state, the whole-body horizontal cut, then sheathe.
        // Tagged "Execute", not "Attack": the katana sweep doesn't run during it (CCExecution cuts the target itself).
        ctrl.AddParameter("Execute", AnimatorControllerParameterType.Trigger);
        var execute = sm.AddState("Execute", new Vector3(300f, -360f, 0f));
        execute.motion = Clip("Execute");
        execute.tag = "Execute";
        var executeIn = sm.AddAnyStateTransition(execute);
        executeIn.hasExitTime = false;
        executeIn.duration = 0.05f;
        executeIn.canTransitionToSelf = false;
        executeIn.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Execute");
        var executeOut = execute.AddTransition(sheathe);
        executeOut.hasExitTime = true;
        executeOut.hasFixedDuration = true;
        executeOut.duration = AttackExitBlend;
        executeOut.exitTime = Mathf.Clamp01(1f - AttackExitBlend / execute.motion.averageDuration);
        executeOut.interruptionSource = UnityEditor.Animations.TransitionInterruptionSource.Destination;

        // blade mode (CCExecution crossfades into these by name): the held coil while the cuts are drawn, then one fast
        // cut per drawn stroke (BladeSlash0-7: 8 directions), the last one blending out into the sheathe
        var bladeReady = sm.AddState("BladeReady", new Vector3(550f, -360f, 0f));
        bladeReady.motion = Clip("BladeReady");
        bladeReady.tag = "Execute";
        for (int k = 0; k < 8; k++)
        {
            var slash = sm.AddState("BladeSlash" + k, new Vector3(550f, -300f + 60f * k, 0f));
            slash.motion = Clip("BladeSlash" + k);
            slash.tag = "Execute";
            slash.speed = 1.6f; // CCExecution.SlashSeconds assumes this
            var slashOut = slash.AddTransition(sheathe);
            slashOut.hasExitTime = true;
            slashOut.hasFixedDuration = true;
            slashOut.duration = 0.1f;
            slashOut.exitTime = 0.9f;
            slashOut.interruptionSource = UnityEditor.Animations.TransitionInterruptionSource.Destination;
        }

        // sheathing: the player is free during it (no tag), so it takes every action Locomotion takes (same transitions,
        // listed in the same order), gives way to Locomotion as soon as the body moves (an in-place clip under a moving
        // body would skate), and otherwise ends seated in the scabbard, matching the idle
        foreach (var t in loco.transitions)
        {
            var c = sheathe.AddTransition(t.destinationState);
            c.hasExitTime = false;
            c.duration = t.duration;
            c.conditions = t.conditions;
        }
        const float MoveStart = 0.5f; // m/s of damped local velocity
        foreach (var (param, mode) in new[] { ("MoveZ", UnityEditor.Animations.AnimatorConditionMode.Greater), ("MoveZ", UnityEditor.Animations.AnimatorConditionMode.Less),
                                              ("MoveX", UnityEditor.Animations.AnimatorConditionMode.Greater), ("MoveX", UnityEditor.Animations.AnimatorConditionMode.Less) })
        {
            var leave = sheathe.AddTransition(loco);
            leave.hasExitTime = false;
            leave.duration = 0.15f;
            leave.AddCondition(mode, mode == UnityEditor.Animations.AnimatorConditionMode.Greater ? MoveStart : -MoveStart, param);
        }
        var seated = sheathe.AddTransition(loco);
        seated.hasExitTime = true;
        seated.hasFixedDuration = true;
        seated.duration = AttackExitBlend;
        seated.exitTime = Mathf.Clamp01(1f - AttackExitBlend / sheathe.motion.averageDuration);
        seated.interruptionSource = UnityEditor.Animations.TransitionInterruptionSource.Destination;

        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();
        Debug.Log($"CyberCityBuilder: AC_Gekkou built (walk x{ch[1].timeScale:F2}, jog x{ch[2].timeScale:F2}, sprint x{ch[3].timeScale:F2})");

        // smoke ribbon: Blender's procedural alpha (baked) + wave modifier, instead of an opaque toon cloth
        var smoke = AssetDatabase.LoadAssetAtPath<Material>(PlayerMatDir + "/smoke.mat");
        var smokeTexPath = "Assets/Models/GEKKOU/T_GekkouSmoke.png";
        var ti = (TextureImporter)AssetImporter.GetAtPath(smokeTexPath);
        if (ti != null)
        {
            ti.sRGBTexture = false;
            ti.alphaSource = TextureImporterAlphaSource.None;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.mipmapEnabled = true;
            ti.SaveAndReimport();
        }
        var smokeShader = Shader.Find("CyberCity/CharacterSmoke");
        if (smoke != null && smokeShader != null)
        {
            smoke.shader = smokeShader;
            smoke.SetTexture("_AlphaTex", AssetDatabase.LoadAssetAtPath<Texture2D>(smokeTexPath));
            smoke.SetFloat("_Opacity", 1.6f); // Blender's alpha (max 0.31) was tuned on a grey viewport; the night city needs a bit more
            smoke.renderQueue = -1;
            EditorUtility.SetDirty(smoke);
        }
        else Debug.LogWarning("CyberCityBuilder: smoke material or CyberCity/CharacterSmoke shader missing");
        return ctrl;
    }

    // Hair, smoke, sleeves and waist cloth swing with CCSpringBones on top of the clips.
    static void AddPlayerSprings(GameObject vis)
    {
        var bones = new Dictionary<string, Transform>();
        foreach (var t in vis.GetComponentsInChildren<Transform>(true)) bones[t.name] = t;
        Transform B(string n) => bones.TryGetValue(n, out var t) ? t : null;
        var sb = vis.AddComponent<CCSpringBones>();
        var chains = new List<CCSpringBones.Chain>();
        void Chain(string name, string root, float hz, float damping, float airDrag, float gravityY, float radius, float maxAngle, float liftSpeed = 0f)
        {
            if (B(root) == null) { Debug.LogWarning($"CyberCityBuilder: spring root '{root}' not found"); return; }
            chains.Add(new CCSpringBones.Chain { name = name, root = B(root), frequency = hz, damping = damping, airDrag = airDrag,
                gravity = new Vector3(0f, gravityY, 0f), radius = radius, maxAngle = maxAngle, liftSpeed = liftSpeed });
        }
        // Hair: gravity -5 lets the 1 m ponytail sag ~0.4 m below its authored line when standing; from 3 m/s the
        // airflow cancels gravity and the drag streams it back (tip ~0.3 m higher and further back while running than
        // with gravity alone), measured in the Editor with the real Animator
        Chain("Hair", "Hair.001", 3f, 0.8f, 12f, -5f, 0.04f, 25f, 3f);
        Chain("Smoke", "Smoke.001", 1.2f, 0.5f, 1f, 0.3f, 0.03f, 35f);   // floaty, drifts up like smoke
        Chain("Sleeve L", "Sleeve.L", 2.5f, 0.5f, 0.3f, -1f, 0.03f, 30f);
        Chain("Sleeve R", "Sleeve.R", 2.5f, 0.5f, 0.3f, -1f, 0.03f, 30f);
        Chain("Tissue", "Tissue", 2.2f, 0.5f, 0.3f, -1f, 0.03f, 25f);
        sb.chains = chains.ToArray();
        var spheres = new List<CCSpringBones.Sphere>();
        void Sphere(string bone, string toward, float t, float r)
        {
            if (B(bone) != null) spheres.Add(new CCSpringBones.Sphere { bone = B(bone), toward = B(toward ?? ""), t = t, radius = r });
        }
        Sphere("mixamorig:Head", "mixamorig:HeadTop_End", 0.45f, 0.11f);
        Sphere("mixamorig:Neck", null, 0f, 0.06f);
        Sphere("mixamorig:Spine2", null, 0f, 0.14f);
        Sphere("mixamorig:Spine1", null, 0f, 0.13f);
        Sphere("mixamorig:Spine", null, 0f, 0.13f);
        Sphere("mixamorig:Hips", null, 0f, 0.14f);
        Sphere("mixamorig:LeftUpLeg", "mixamorig:LeftLeg", 0.35f, 0.08f);
        Sphere("mixamorig:RightUpLeg", "mixamorig:RightLeg", 0.35f, 0.08f);
        sb.spheres = spheres.ToArray();
    }

    static void LogBounds(GameObject go, string label)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return;
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        Debug.Log($"CyberCityBuilder: {label} bounds min {b.min} max {b.max}");
    }

    static readonly Dictionary<CCEnemySpawn.Role, (string model, float scale, float aggro, float height, float radius)> EnemyKinds =
        new Dictionary<CCEnemySpawn.Role, (string, float, float, float, float)>
        {
            { CCEnemySpawn.Role.Grunt, ("SHOGUN/SHOGUN_Lowpoly", 1.25f, 11f, 2.1f, 0.5f) },   // the kendo swordsman
            { CCEnemySpawn.Role.Brute, ("SAMIDALE/SAMIDALE_lowpoly", 1.25f, 9f, 2.1f, 0.45f) },
            { CCEnemySpawn.Role.Ranged, ("DRIZZEL/DRIZZLE_Lowpoly", 1.0f, 24f, 2.2f, 0.45f) },
            { CCEnemySpawn.Role.Elite, ("KASA/KASA_Lowpoly", 1.0f, 12f, 2.3f, 0.6f) },
            { CCEnemySpawn.Role.MiniBoss, ("KURENAI/KURENAI_lowpoly", 1.25f, 14f, 2.7f, 0.6f) },
            { CCEnemySpawn.Role.Boss, ("SHOGUN/SHOGUN_Lowpoly", 1.7f, 30f, 4.4f, 0.9f) },
        };

    static CCEnemySpawn Enemy(Transform parent, CCEnemySpawn.Role role, float x, float y, float z, float yaw, int wave = 0)
    {
        var kind = EnemyKinds[role];
        string modelPath = $"Assets/Models/{kind.model}.fbx";
        var imp = (ModelImporter)AssetImporter.GetAtPath(modelPath);
        if (imp != null && !imp.isReadable) { imp.isReadable = true; imp.SaveAndReimport(); } // sliced at runtime
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
        go.name = $"{role}_{System.IO.Path.GetFileName(kind.model).Split('_')[0]}" + (wave > 0 ? $"_Wave{wave}" : "");
        go.transform.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(0f, yaw, 0f));
        go.transform.localScale = Vector3.one * kind.scale;
        // body: blocks the player, is what the katana cuts, and walks (CCEnemyAI)
        var cc = go.AddComponent<CharacterController>();
        cc.height = kind.height / kind.scale;
        cc.radius = kind.radius / kind.scale;
        cc.center = new Vector3(0f, cc.height * 0.5f, 0f);
        cc.stepOffset = 0.3f / kind.scale;
        cc.slopeLimit = 50f;
        var spawn = go.AddComponent<CCEnemySpawn>();
        spawn.role = role;
        spawn.aggroRadius = kind.aggro;
        spawn.wave = wave;
        var slice = go.AddComponent<CCSliceable>(); // cut: falls apart limp and crumbles into red dust
        slice.kind = CCSliceable.Kind.Enemy;
        slice.cutMaterial = mats["E_NeonRed"];
        slice.dustMaterial = Glow("G_RedDust", "T_GlowRadial", new Color(1f, 0.06f, 0.05f) * 1.6f, 0f, 0f, 0f);
        SetupEnemyAI(go, role, kind.model, kind.scale);
        if (wave > 0) go.SetActive(false); // reinforcements appear when the AI system spawns the wave
        return spawn;
    }

    // ---- enemy animation + AI. Takes come from Tools/Characters/enemy_anims.py (GEKKOU's clips retargeted onto each
    // rig, weapon carried in the right hand): <DIR>/<NAME>_anims.fbx next to each model.
    const string EnemyAnimDir = "Assets/Animation/Enemies";
    static readonly string[] EnemyAttackClips = { "KatanaCombo", "Yamato1", "Yamato2", "Yamato3" };
    // DRIZZLE fights with a staff: its own takes (enemy_anims.py staff_takes): one sweeping melee hit, and the slam
    // that casts the ground rune (state "Cast", trigger "Cast"); the staff meets the floor 0.70 s into the 1.6 s clip
    static readonly Dictionary<string, string[]> EnemyAttackOverride = new Dictionary<string, string[]>
        { { "DRIZZLE", new[] { "StaffSwing" } }, { "SHOGUN", new[] { "KendoStrike" } } };
    static readonly Dictionary<string, (string clip, float impact)> EnemyCast =
        new Dictionary<string, (string, float)> { { "DRIZZLE", ("StaffSlam", 0.70f / 1.6f) } };
    // weapon root bone (kept in the hand by CCStaggerPose; null = unarmed), the edge from base to tip, extra edge past the tip
    static readonly Dictionary<string, (string root, string tipBase, string tip, float extend)> EnemyWeapons =
        new Dictionary<string, (string, string, string, float)>
        {
            { "SAMIDALE", ("Pipe", "Pipe_Handle", "Pipe_Ribon", 0.15f) },
            { "KASA", ("Katana", "Katana_Handle", "Katana_Bend.002", 0.35f) },
            { "KURENAI", (null, "mixamorig:RightForeArm", "mixamorig:RightHand", 0.15f) }, // fists
            { "SHOGUN", ("Katana", "Katana_Handle", "Katana_Bend.002", 0.35f) },
            { "DRIZZLE", ("Stick", "Stick_Handle", "Stick_Bend.002", 0.3f) },
        };
    // attack playback speed (slower = longer, readable wind-up), longest chain, stun / knockback multipliers,
    // health (the player has 100) and the health a landed blow takes from the player
    static readonly Dictionary<CCEnemySpawn.Role, (float attackSpeed, int chain, float stun, float knock, float hp, float dmg)> EnemyTuning =
        new Dictionary<CCEnemySpawn.Role, (float, int, float, float, float, float)>
        {
            { CCEnemySpawn.Role.Grunt, (1f, 1, 1f, 1f, 100f, 25f) },
            { CCEnemySpawn.Role.Brute, (0.85f, 2, 1f, 1f, 100f, 15f) },
            { CCEnemySpawn.Role.Ranged, (0.85f, 1, 1f, 1f, 100f, 10f) },
            { CCEnemySpawn.Role.Elite, (0.95f, 3, 0.85f, 0.8f, 100f, 15f) },
            { CCEnemySpawn.Role.MiniBoss, (0.85f, 3, 0.75f, 0.6f, 200f, 20f) },
            { CCEnemySpawn.Role.Boss, (0.9f, 1, 0.65f, 0.4f, 300f, 30f) },
        };
    // SHOGUN fights kendo-style (enemy_anims.py kendo_takes): 2D footwork, one overhead strike, a parry stance.
    // Strike: the cut lands 0.97 s into the 2.0 s clip; parry: blade up 0.2-1.25 s of 1.6 s
    const string DuelistKey = "SHOGUN";
    static readonly string[] DuelistWalks = { "KendoIdle", "KendoWalkF", "KendoWalkB", "KendoWalkL", "KendoWalkR" };
    static readonly Dictionary<string, RuntimeAnimatorController> enemyControllers = new Dictionary<string, RuntimeAnimatorController>();

    static void SetupEnemyAI(GameObject go, CCEnemySpawn.Role role, string model, float scale)
    {
        string key = Path.GetFileName(model).Split('_')[0];
        var bones = new Dictionary<string, Transform>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true)) bones[t.name] = t;
        Transform B(string n) => n != null && bones.TryGetValue(n, out var t) ? t : null;
        // clip ground speeds scale with the body: GEKKOU's hips stand 0.82 m high
        var hips = B("mixamorig:Hips");
        float size = hips != null ? (hips.position.y - go.transform.position.y) / 0.82f : scale;
        var tune = EnemyTuning[role];

        var anim = go.GetComponent<Animator>();
        if (anim == null) anim = go.AddComponent<Animator>();
        anim.runtimeAnimatorController = EnemyController(model, key, size, tune.attackSpeed);
        anim.applyRootMotion = false;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate; // the weapon is tracked even off screen

        var w = EnemyWeapons[key];
        var ai = go.AddComponent<CCEnemyAI>();
        ai.animator = anim;
        ai.weaponBase = B(w.tipBase);
        ai.weaponTip = B(w.tip);
        ai.tipExtend = w.extend * scale;
        if (!ai.HasWeapon) Debug.LogWarning($"CyberCityBuilder: {go.name} weapon bones {w.tipBase} / {w.tip} not found");
        ai.moveSpeed = 2.2f * size;
        ai.attackRange = (key == "KURENAI" ? 1.5f : 2.1f) * scale;
        ai.holdDistance = ai.attackRange + 1.6f;
        ai.comboHits = EnemyAttackOverride.TryGetValue(key, out var own) ? own.Length : EnemyAttackClips.Length;
        ai.maxChain = Mathf.Min(tune.chain, ai.comboHits);
        ai.staggerScale = tune.stun;
        ai.knockbackScale = tune.knock;
        ai.holdPosition = role == CCEnemySpawn.Role.Ranged; // holds its perch
        if (role == CCEnemySpawn.Role.Ranged)
        {
            // stick slam -> rune under the player -> pillar of light 1.5 s later
            ai.canCast = true;
            if (EnemyCast.TryGetValue(key, out var cast)) ai.castImpactTime = cast.impact;
            ai.runeMaterial = Glow("G_Rune", null, CCRuneBlast.RuneColor * 2f, 0f, 0f, 0f);       // flat on the floor: no depth fade
            ai.pillarMaterial = Glow("G_RunePillar", null, CCRuneBlast.RuneColor * 3f, 1.2f, 1f, 0.3f); // fresnel edges, fades upward
            ai.sparkMaterial = Glow("G_Spark", "T_GlowRadial", Color.white * 2.5f, 0f, 0f, 0f);
        }
        if (role == CCEnemySpawn.Role.Elite) ai.cooldown = new Vector2(0.8f, 1.8f);
        ai.maxHealth = tune.hp;
        ai.hitDamage = tune.dmg;
        if (key == DuelistKey)
        {
            ai.duelist = true;
            ai.attackLunge = 0f;                         // its step-in is timed to the cut instead
            ai.moveSpeed = WalkClipSpeed * size;         // the footwork's own pace: well under the player's
            ai.circleRadius = 3f * scale;
            ai.strikeReach = 1.2f * scale;
            ai.strikeImpactTime = 0.97f / 2f;
            ai.parryWindow = new Vector2(0.2f / 1.6f, 1.25f / 1.6f);
        }
        ai.staggerPose = AddStaggerPose(go, w.root);
    }

    static CCStaggerPose AddStaggerPose(GameObject vis, string weaponRoot)
    {
        var sp = vis.AddComponent<CCStaggerPose>();
        foreach (var t in vis.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "mixamorig:Spine") sp.spine = t;
            if (weaponRoot != null && t.name == weaponRoot && t.parent != null && !t.parent.name.StartsWith("mixamorig")) sp.followers = new[] { t };
        }
        if (sp.spine == null) Debug.LogWarning($"CyberCityBuilder: {vis.name} has no mixamorig:Spine for the stagger pose");
        return sp;
    }

    // AC_<NAME>: Speed blend tree (Idle / Walk / Run at their ground speeds) + the 4 combo hits as a chain, like AC_Gekkou
    static RuntimeAnimatorController EnemyController(string model, string key, float size, float attackSpeed)
    {
        if (enemyControllers.TryGetValue(model, out var cached) && cached != null) return cached;
        string animPath = $"Assets/Models/{Path.GetDirectoryName(model).Replace('\\', '/')}/{key}_anims.fbx";
        var imp = (ModelImporter)AssetImporter.GetAtPath(animPath);
        if (imp == null) throw new System.Exception($"CyberCityBuilder: missing {animPath} (run Tools/Characters/enemy_anims.py)");
        imp.importAnimation = true;
        imp.animationType = ModelImporterAnimationType.Generic;
        imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        imp.motionNodeName = "";
        imp.materialImportMode = ModelImporterMaterialImportMode.None;
        imp.preserveHierarchy = true; // its lone root <NAME>_Rig must stay in the curve paths, as in the model
        SetupClips(imp, EnemyClipSplit);
        var clips = new Dictionary<string, AnimationClip>();
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(animPath))
            if (o is AnimationClip ac && !ac.name.StartsWith("__preview__")) clips[ac.name] = ac;
        AnimationClip Clip(string n) => clips.TryGetValue(n, out var c) ? c
            : throw new System.Exception($"CyberCityBuilder: {key} clip '{n}' not found (have: {string.Join(", ", clips.Keys)})");

        EnsureFolder(EnemyAnimDir);
        string path = $"{EnemyAnimDir}/AC_{key}.controller";
        AssetDatabase.DeleteAsset(path);
        var ctrl = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(path);
        bool duel = key == DuelistKey;
        if (!duel) ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
        ctrl.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
        ctrl.AddParameter("AttackIndex", AnimatorControllerParameterType.Int);
        var sm = ctrl.layers[0].stateMachine;
        var loco = ctrl.CreateBlendTreeInController("Locomotion", out var tree, 0);
        if (duel) // stance footwork in all four directions, by local velocity (like the player's)
        {
            ctrl.AddParameter("MoveX", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("MoveZ", AnimatorControllerParameterType.Float);
            tree.blendType = UnityEditor.Animations.BlendTreeType.FreeformDirectional2D;
            tree.blendParameter = "MoveX";
            tree.blendParameterY = "MoveZ";
            float s = WalkClipSpeed * size;
            var at = new[] { Vector2.zero, new Vector2(0f, s), new Vector2(0f, -s), new Vector2(-s, 0f), new Vector2(s, 0f) };
            for (int i = 0; i < DuelistWalks.Length; i++) tree.AddChild(Clip(DuelistWalks[i]), at[i]);
        }
        else
        {
            tree.blendType = UnityEditor.Animations.BlendTreeType.Simple1D;
            tree.blendParameter = "Speed";
            tree.useAutomaticThresholds = false;
            tree.AddChild(Clip("Idle"), 0f);
            tree.AddChild(Clip("Walk"), WalkClipSpeed * size);
            tree.AddChild(Clip("Run"), RunClipSpeed * size);
        }
        sm.defaultState = loco;
        if (duel) // the parry stance (trigger "Parry", tag "Parry"), back to the footwork as it lowers
        {
            ctrl.AddParameter("Parry", AnimatorControllerParameterType.Trigger);
            var parry = sm.AddState("Parry", new Vector3(300f, -240f, 0f));
            parry.motion = Clip("KendoParry");
            parry.tag = "Parry";
            var into = loco.AddTransition(parry);
            into.hasExitTime = false;
            into.duration = 0.1f;
            into.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Parry");
            var back = parry.AddTransition(loco);
            back.hasExitTime = true;
            back.hasFixedDuration = true;
            back.duration = AttackExitBlend;
            back.exitTime = Mathf.Clamp01(1f - AttackExitBlend / parry.motion.averageDuration);
        }

        var attackClips = EnemyAttackOverride.TryGetValue(key, out var own) ? own : EnemyAttackClips;
        var states = new UnityEditor.Animations.AnimatorState[attackClips.Length];
        for (int i = 0; i < states.Length; i++)
        {
            var st = states[i] = sm.AddState("Attack" + i, new Vector3(300f, 120f * i, 0f));
            st.motion = Clip(attackClips[i]);
            st.tag = "Attack";
            st.speed = attackSpeed;
            var into = loco.AddTransition(st);
            into.hasExitTime = false;
            into.duration = 0.12f;
            into.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Attack");
            into.AddCondition(UnityEditor.Animations.AnimatorConditionMode.Equals, i, "AttackIndex");
        }
        for (int i = 0; i < states.Length; i++)
        {
            var st = states[i];
            float exit = Mathf.Clamp01(1f - AttackExitBlend * attackSpeed / st.motion.averageDuration);
            if (i + 1 < states.Length)
            {
                var next = st.AddTransition(states[i + 1]);
                next.hasExitTime = true;
                next.exitTime = exit;
                next.hasFixedDuration = true;
                next.duration = AttackExitBlend;
                next.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Attack");
                next.AddCondition(UnityEditor.Animations.AnimatorConditionMode.Equals, i + 1, "AttackIndex");
            }
            var back = st.AddTransition(loco);
            back.hasExitTime = true;
            back.hasFixedDuration = true;
            back.duration = AttackExitBlend;
            back.exitTime = exit;
        }
        if (EnemyCast.TryGetValue(key, out var cast))
        {
            ctrl.AddParameter("Cast", AnimatorControllerParameterType.Trigger);
            var st = sm.AddState("Cast", new Vector3(300f, -120f, 0f));
            st.motion = Clip(cast.clip);
            st.tag = "Attack";
            var into = loco.AddTransition(st);
            into.hasExitTime = false;
            into.duration = 0.12f;
            into.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Cast");
            var back = st.AddTransition(loco);
            back.hasExitTime = true;
            back.hasFixedDuration = true;
            back.duration = AttackExitBlend;
            back.exitTime = Mathf.Clamp01(1f - AttackExitBlend / st.motion.averageDuration);
        }
        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();
        enemyControllers[model] = ctrl;
        return ctrl;
    }

    static void Checkpoint(Transform parent, string name, Vector3 pos, float yaw, Vector3 size)
    {
        var go = new GameObject("Checkpoint_" + name);
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.center = new Vector3(0f, 1.5f, 0f);
        box.size = size;
        go.AddComponent<CCCheckpoint>().checkpointName = name;
    }

    static CCEncounterZone Encounter(Transform parent, string name, Vector3 center, Vector3 size, string notes, bool lockExits, params CCEnemySpawn[] enemies)
    {
        var go = new GameObject("Encounter_" + name);
        go.transform.SetParent(parent, false);
        go.transform.position = center;
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = size;
        var zone = go.AddComponent<CCEncounterZone>();
        zone.encounterName = name;
        zone.designNotes = notes;
        zone.enemies = enemies;
        zone.lockExitsDuringFight = lockExits;
        foreach (var e in enemies) e.transform.SetParent(go.transform, true);
        return zone;
    }

    static void BuildEncounters(Transform g, CCPlayerRespawn player)
    {
        var enc = Group("Encounters");
        enc.SetParent(g, false);
        var G = CCEnemySpawn.Role.Grunt;   // SHOGUN swordsman (kendo duelist)
        var Br = CCEnemySpawn.Role.Brute;  // SAMIDALE
        var Rn = CCEnemySpawn.Role.Ranged;
        var El = CCEnemySpawn.Role.Elite;
        // every enemy is a match for the player (100 HP, telegraphed heavy blows): fights are 1-3 at a time

        Encounter(enc, "E0 Hangar", new Vector3(14f, 1.5f, -18.5f), new Vector3(14f, 3f, 11f),
            "First fight after the station: one swordsman among the containers, 1 ranged on the red container (reach it by the stairs). The parked car and containers are cover.",
            false,
            Enemy(enc, G, 12.8f, 0f, -18.5f, 180f),
            Enemy(enc, Rn, 18.8f, 2.4f, -20.5f, 180f));

        Encounter(enc, "E1 Torii Plaza", new Vector3(0f, 1.5f, -1f), new Vector3(14f, 3f, 22f),
            "A swordsman and a brute spread out so they arrive one at a time. Breakable cover and the lantern-lit torii lead the eye to the west exit.",
            false,
            Enemy(enc, G, -1f, 0f, 5f, 190f), Enemy(enc, Br, 4.5f, 0f, -1.5f, 230f));

        Encounter(enc, "E2 Junction Ambush", new Vector3(-16f, 1.5f, 6f), new Vector3(6f, 3f, 6f),
            "Small pad over the void: a brute waits on the far side of the first bridge. Tight space, teaches spacing.",
            false,
            Enemy(enc, Br, -16f, 0f, 6f, 90f));

        Encounter(enc, "E3 Night Market", new Vector3(-15f, 2.5f, 24f), new Vector3(14f, 5f, 16f),
            "Mid-boss KURENAI holds the centre with a swordsman. A ranged sniper on the gantry behind crate cover forces the player to climb a staircase. Energy cells at the gantry foot are explosive cover for later.",
            true,
            Enemy(enc, G, -12f, 0f, 19.5f, 180f),
            Enemy(enc, CCEnemySpawn.Role.MiniBoss, -15f, 0f, 26.2f, 180f),
            Enemy(enc, Rn, -15f, 2.4f, 29.7f, 180f));

        Encounter(enc, "E4 Pagoda Court", new Vector3(-20f, 3.5f, 53.5f), new Vector3(22f, 4f, 31f),
            "An elite and a swordsman in the court; a ranged on the pagoda's stone base covers the steps. Narrow plinth paths around the pagoda lead to the arena bridge.",
            true,
            Enemy(enc, El, -24f, 2f, 43f, 180f), Enemy(enc, G, -16f, 2f, 44.5f, 180f),
            Enemy(enc, Rn, -20f, 3.2f, 49.6f, 180f));

        var boss = Encounter(enc, "E5 Moon Arena", new Vector3(-20f, 4f, 90f), new Vector3(32f, 6f, 32f),
            "Boss SHOGUN under the central tower and red moon. Pillars break line of sight; the second phase calls 2 elites from the back pillars.",
            true,
            Enemy(enc, CCEnemySpawn.Role.Boss, -20f, 2f, 93f, 180f),
            Enemy(enc, El, -29f, 2f, 99f, 200f, 1), Enemy(enc, El, -11f, 2f, 99f, 160f, 1));
        boss.reinforcementPoints = new[] { boss.enemies[1].transform, boss.enemies[2].transform };

        var cps = Group("Checkpoints");
        cps.SetParent(g, false);
        Checkpoint(cps, "Station", new Vector3(16.5f, 0.1f, -42.5f), 0f, new Vector3(9f, 3f, 5f));
        Checkpoint(cps, "Gate", new Vector3(0f, 0.1f, -17.5f), 0f, new Vector3(10f, 3f, 7f));
        Checkpoint(cps, "Junction", new Vector3(-15.5f, 0.1f, 6f), 0f, new Vector3(5f, 3f, 5f));
        Checkpoint(cps, "Gantry", new Vector3(-15f, 2.5f, 31f), 0f, new Vector3(4f, 3f, 2f));
        Checkpoint(cps, "Pagoda", new Vector3(-20f, 2.1f, 40f), 0f, new Vector3(6f, 3f, 3f));
        Checkpoint(cps, "Arena Gate", new Vector3(-20f, 2.1f, 71.6f), 0f, new Vector3(4f, 3f, 4f));
        player.current = cps.Find("Checkpoint_Station").GetComponent<CCCheckpoint>();
        LogBounds(boss.enemies[0].gameObject, "boss SHOGUN");
    }

    // ---- top-down overview markers (only exist while the overview screenshot renders)
    static readonly Vector3[] RoutePoints =
    {
        new Vector3(16.5f, 0f, -42.5f), new Vector3(16f, 0f, -27f), new Vector3(16f, 0f, -22f), new Vector3(9f, 0f, -16.8f),
        new Vector3(3f, 0f, -16f), new Vector3(0f, 0f, 3f), new Vector3(-7f, 0f, 6f), new Vector3(-16f, 0f, 6f),
        new Vector3(-16f, 0f, 16f), new Vector3(-17f, 0f, 22f), new Vector3(-18.5f, 0f, 24f), new Vector3(-18.5f, 2.4f, 28f),
        new Vector3(-15f, 2.4f, 31f), new Vector3(-15f, 2f, 38f), new Vector3(-20f, 2f, 44f), new Vector3(-30f, 2f, 48f),
        new Vector3(-30f, 2f, 68f), new Vector3(-20f, 2f, 69f), new Vector3(-20f, 2f, 90f),
    };

    static List<GameObject> CreateOverviewMarkers()
    {
        var made = new List<GameObject>();
        var quad = AssetDatabase.LoadAssetAtPath<Mesh>($"{MeshDir}/CC_Quad.asset");
        var shader = Shader.Find("CyberCity/Glow");
        var tex = Tex("T_GlowRadial");
        Material M(Color c) { var m = new Material(shader); m.SetTexture("_MainTex", tex); SetLinear(m, "_Color", c); m.SetFloat("_SoftFade", 0f); return m; }
        void Disc(Vector3 p, float size, Material m)
        {
            var go = new GameObject("OverviewMarker");
            go.AddComponent<MeshFilter>().sharedMesh = quad;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            go.transform.SetPositionAndRotation(p + Vector3.up * 0.3f, Quaternion.Euler(90f, 0f, 0f));
            go.transform.localScale = new Vector3(size, size, 1f);
            made.Add(go);
        }
        var route = M(new Color(1f, 1f, 1f) * 1.2f);
        for (int i = 0; i < RoutePoints.Length - 1; i++)
        {
            float len = Vector3.Distance(RoutePoints[i], RoutePoints[i + 1]);
            for (float t = 0f; t < len; t += 2f) Disc(Vector3.Lerp(RoutePoints[i], RoutePoints[i + 1], t / len), 0.9f, route);
        }
        var city = GameObject.Find("CyberCity");
        foreach (var e in city.GetComponentsInChildren<CCEnemySpawn>(true))
        {
            float s = e.role == CCEnemySpawn.Role.Boss ? 7f : e.role == CCEnemySpawn.Role.MiniBoss ? 5f : 3.2f;
            Disc(e.transform.position, s, M(CCEnemySpawn.RoleColor(e.role) * (e.wave > 0 ? 1.5f : 3f)));
        }
        foreach (var c in city.GetComponentsInChildren<CCCheckpoint>(true))
            Disc(c.transform.position, 4.5f, M(new Color(0.1f, 0.9f, 1f) * 2.5f));
        Disc(new Vector3(16.5f, 0f, -42.5f), 6f, M(new Color(0.2f, 1f, 0.3f) * 3f));
        return made;
    }

    // ================================================================== rain-on-lens: a scene-only renderer with a fullscreen pass

    const string RendererPath = Root + "/CC_Renderer.asset";

    // Copies the active pipeline's default renderer, adds the RainLens fullscreen pass to the copy and registers it,
    // so only cameras that opt in (this scene's) get the effect. Returns the renderer index for the camera.
    static int SetupRainLensRenderer()
    {
        var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (rp == null) { Debug.LogWarning("CyberCityBuilder: no URP asset active, rain lens skipped"); return -1; }
        var rpSo = new SerializedObject(rp);
        var list = rpSo.FindProperty("m_RendererDataList");
        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        if (data == null)
        {
            var def = list.GetArrayElementAtIndex(rpSo.FindProperty("m_DefaultRendererIndex").intValue).objectReferenceValue;
            AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(def), RendererPath);
            data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        }

        var mat = GetMat("CC_RainLens", Shader.Find("CyberCity/RainLens"));
        mat.SetFloat("_Intensity", 1f);
        mat.SetFloat("_Blur", 0.45f);  // keep the play view readable: light haze, stronger only at the edges
        mat.SetFloat("_EdgeBlur", 2.2f);
        mat.SetFloat("_Streak", 1.2f);
        EditorUtility.SetDirty(mat);

        FullScreenPassRendererFeature feature = null;
        foreach (var f in data.rendererFeatures)
            if (f is FullScreenPassRendererFeature fs && f.name == "RainLens") feature = fs;
        if (feature == null)
        {
            feature = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
            feature.name = "RainLens";
            AssetDatabase.AddObjectToAsset(feature, data);
            AssetDatabase.SaveAssets();
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string _, out long localId);
            var so = new SerializedObject(data);
            var feats = so.FindProperty("m_RendererFeatures");
            var map = so.FindProperty("m_RendererFeatureMap");
            feats.arraySize++;
            feats.GetArrayElementAtIndex(feats.arraySize - 1).objectReferenceValue = feature;
            map.arraySize++;
            map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        feature.passMaterial = mat;
        feature.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.AfterRenderingPostProcessing;
        feature.fetchColorBuffer = true;
        feature.requirements = ScriptableRenderPassInput.None;
        feature.SetActive(true);
        EditorUtility.SetDirty(feature);
        EditorUtility.SetDirty(data);

        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).objectReferenceValue == data) { AssetDatabase.SaveAssets(); return i; }
        list.arraySize++;
        list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = data;
        rpSo.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(rp);
        AssetDatabase.SaveAssets();
        return list.arraySize - 1;
    }

    // ================================================================== stage dressing beyond the first plaza

    static Vector3 LampHead(Vector3 pos, float yaw) => pos + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 5.69f, 1.68f);

    static void DressStages()
    {
        var g = Group("StageDressing");
        var white = new Color(0.72f, 0.9f, 1f);
        var red = new Color(1f, 0.06f, 0.08f);
        var cyan = new Color(0.1f, 0.85f, 1f);
        var coneWhite = Glow("G_ConeWhite", "T_GlowRadial", white * 0.016f, 1.6f, 1f, 0.6f);
        coneWhite.SetTexture("_MainTex", null);
        var whitePool = Glow("G_WhitePool", "T_GlowRadial", white * 0.09f, 0f, 0f, 0.05f);
        var redPool = Glow("G_RedPool", "T_GlowRadial", red * 0.12f, 0f, 0f, 0.05f);
        var cyanPool = Glow("G_CyanPool", "T_GlowRadial", new Color(0.4f, 0.85f, 1f) * 0.1f, 0f, 0f, 0.05f);
        var redHalo = Glow("G_RedHalo", "T_GlowRadial", red * 0.4f);
        var cyanHalo = Glow("G_CyanHalo", "T_GlowRadial", cyan * 0.32f);
        var flat = Quaternion.Euler(90f, 0f, 0f);

        // ---- wet film on every walkable surface (puddle reflections)
        var wet = mats.ContainsKey("CC_WetFloor") ? mats["CC_WetFloor"] : AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/CC_WetFloor.mat");
        void Wet(Vector3 c, Vector2 size) => Card(g, "WetFilm", c + Vector3.up * 0.036f, flat, size, wet);
        Wet(new Vector3(0f, 0f, -15.75f), new Vector2(10f, 7.5f));
        Wet(new Vector3(-16f, 0f, 6f), new Vector2(6f, 6f));
        Wet(new Vector3(-15f, 0f, 24f), new Vector2(14f, 16f));
        Wet(new Vector3(-15f, 2.4f, 30f), new Vector2(10f, 4f));
        Wet(new Vector3(-20f, 2f, 42.5f), new Vector2(22f, 9f));
        Wet(new Vector3(-20f, 2f, 58f), new Vector2(22f, 22f));
        Wet(new Vector3(-20f, 3.2f, 58f), new Vector2(19f, 19f));
        foreach (var (a, b) in new[] { (new Vector3(-7f, 0f, 6f), new Vector3(-13f, 0f, 6f)), (new Vector3(-16f, 0f, 9f), new Vector3(-16f, 0f, 16f)),
                                       (new Vector3(-15f, 2.4f, 32f), new Vector3(-15f, 2f, 38f)), (new Vector3(-20f, 2f, 69f), new Vector3(-20f, 2f, 74.3f)) })
        {
            var go = MeshObject("WetFilm", quadMesh, wet, g, false);
            go.transform.SetPositionAndRotation((a + b) * 0.5f + Vector3.up * 0.04f, Quaternion.LookRotation(b - a) * Quaternion.Euler(90f, 0f, 0f));
            go.transform.localScale = new Vector3(3.9f, Vector3.Distance(a, b), 1f);
        }
        var disc = MeshObject("WetFilm", SaveMesh(MakeDisc(15.6f, 16), "CC_ArenaDisc"), wet, g, false);
        disc.transform.position = new Vector3(-20f, 2.036f, 90f);

        // ---- patched steel plates, concrete repairs, manholes, vents, drains
        Scatter(g, new Vector3(0f, 0f, -15.75f), new Vector2(10f, 7.5f), 11, 5, 2, false, 0);
        Scatter(g, new Vector3(-16f, 0f, 6f), new Vector2(6f, 6f), 12, 3, 1, true, 0);
        Scatter(g, new Vector3(-15f, 0f, 21f), new Vector2(14f, 9f), 13, 7, 3, true, 2);
        Scatter(g, new Vector3(-20f, 2f, 42.5f), new Vector2(22f, 9f), 14, 8, 3, true, 1);
        Scatter(g, new Vector3(-20f, 2f, 90f), new Vector2(18f, 18f), 15, 6, 3, false, 0);
        for (int i = 0; i < 4; i++) Place("SM_DrainChannel", new Vector3(-8.45f, 0.045f, 18f + i * 4f), 0f, g);
        for (int i = 0; i < 2; i++) Place("SM_DrainChannel", new Vector3(-13f + i * 4f, 2.045f, 46.6f), 90f, g);
        Place("SM_DrainChannel", new Vector3(-4.6f, 0.045f, -15.75f), 0f, g);

        // ---- street lamps with light cones and pools
        foreach (var (p, yaw) in new[] { (new Vector3(-4.4f, 0f, -18.8f), 90f), (new Vector3(4.4f, 0f, -13.6f), -90f), (new Vector3(-18.4f, 0f, 8.4f), 90f),
                                         (new Vector3(-21.3f, 0f, 17f), 90f), (new Vector3(-8.7f, 0f, 23f), -90f), (new Vector3(-30.4f, 2f, 39f), 90f),
                                         (new Vector3(-9.5f, 2f, 44.2f), -90f), (new Vector3(-28.9f, 3.2f, 66.8f), 90f), (new Vector3(-11.1f, 3.2f, 66.8f), -90f) })
        {
            if (!(p.x == -21.3f || p.x == -8.7f)) Place("SM_StreetLamp", p, yaw, g); // the market's two lamps already exist
            var head = LampHead(p, yaw);
            MeshObject("LampCone", coneMesh, coneWhite, g, false).transform.position = head;
            Card(g, "LampPool", new Vector3(head.x, p.y + 0.06f, head.z), flat, new Vector2(5.5f, 5.5f), whitePool);
        }

        // ---- utility poles, cables between buildings and poles
        var poles = new[] { new Vector3(-18.4f, 0f, 3.6f), new Vector3(-21.4f, 0f, 23.5f), new Vector3(-8.6f, 0f, 17.4f),
                            new Vector3(-24f, 3.2f, 66.9f), new Vector3(-16f, 3.2f, 66.9f), new Vector3(4.4f, 0f, -18.9f) };
        foreach (var p in poles) Place("SM_UtilityPole", p, 90f, g);
        var cables = new Tubes();
        var rng = new System.Random(77);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        void Cable(Vector3 a, Vector3 b, float sag, float r = 0.025f) => cables.Add(Sagging(a, b, Vector3.Distance(a, b) * sag), r, 6);
        var plazaP2 = new Vector3(-6.1f, 0f, 5.5f);
        var plazaP1 = new Vector3(-6.1f, 0f, -9.6f);
        for (int s = 0; s < 4; s++)
        {
            Cable(PoleTip(poles[0], 0, s), PoleTip(plazaP2, 0, s), 0.05f);                                      // over the first bridge
            Cable(PoleTip(poles[0], 1, s), new Vector3(LeftFront + 0.05f, 10f + s * 0.8f, 8f + s * 1.5f), 0.06f); // junction -> tower
            Cable(PoleTip(poles[1], 0, s), PoleTip(poles[2], 0, s), 0.05f);                                      // across the market
            Cable(PoleTip(poles[1], 1, s), new Vector3(-22.95f, 9f + s * 0.7f, 27f + s * 1.5f), 0.05f);           // market -> tower C
            Cable(PoleTip(poles[2], 1, s), new Vector3(-7.01f, 9f + s * 0.6f, 12f + s * 2f), 0.05f);              // market -> front building
            Cable(PoleTip(poles[3], 0, s), PoleTip(poles[4], 0, s), 0.04f);                                      // behind the pagoda
            Cable(PoleTip(poles[5], 0, s), PoleTip(plazaP1, 0, s), 0.05f);                                       // start pad -> plaza
            Cable(PoleTip(poles[5], 1, s), new Vector3(-3f + s * 1.5f, 10f + s * 0.5f, -19.95f), 0.06f);          // start pad -> tower behind
        }
        for (int i = 0; i < 10; i++) // dense spans between the facades over the market and the void
            Cable(new Vector3(-7.01f, R(11f, 24f), R(11f, 21f)), new Vector3(R(-23f, -22.95f), R(12f, 26f), R(26f, 35f)), R(0.04f, 0.09f), i % 4 == 0 ? 0.045f : 0.025f);
        for (int i = 0; i < 8; i++)
            Cable(new Vector3(-7.01f, R(13f, 24f), R(11f, 21f)), new Vector3(LeftFront + 0.05f, R(13f, 26f), R(8f, 20f)), R(0.04f, 0.08f));
        for (int i = 0; i < 6; i++)
            Cable(new Vector3(R(-31f, -25f), R(14f, 22f), 36.05f), PoleTip(i % 2 == 0 ? poles[3] : poles[4], 1, i % 4), R(0.04f, 0.07f));
        for (int i = 0; i < 6; i++) // arena to the towers on both sides
            Cable(new Vector3(-20f, 2f, 90f) + Quaternion.Euler(0f, R(0f, 360f), 0f) * Vector3.forward * 10.5f + Vector3.up * 5f,
                  i % 2 == 0 ? new Vector3(6.05f, R(14f, 24f), R(84f, 98f)) : new Vector3(-42f, R(16f, 26f), R(88f, 100f)), R(0.04f, 0.08f));
        MeshObject("StageCables", SaveMesh(cables.ToMesh(), "CC_StageCables"), mats["M_Cable"], g, true);

        // ---- red lantern strings (each lantern gets a faint red pool on the wet floor)
        var lanternCable = new Tubes();
        void Lanterns(Vector3 a, Vector3 b, int count, float floorY)
        {
            var pts = Sagging(a, b, Vector3.Distance(a, b) * 0.07f, 40);
            lanternCable.Add(pts, 0.02f, 6);
            for (int k = 1; k <= count; k++)
            {
                var p = pts[k * 40 / (count + 1)];
                Place("SM_Lantern", p, k * 41f, g);
                Card(g, "LanternPool", new Vector3(p.x, floorY + 0.07f, p.z), flat, new Vector2(2.4f, 2.4f), redPool);
            }
        }
        Lanterns(PoleTip(poles[0], 0, 0), PoleTip(plazaP2, 0, 3), 6, 0f);
        Lanterns(PoleTip(poles[1], 0, 3), PoleTip(poles[2], 0, 0), 9, 0f);
        Lanterns(new Vector3(-22.95f, 8f, 27.5f), new Vector3(-7.01f, 8.5f, 20f), 8, 0f);
        Lanterns(new Vector3(-29.75f, 8.2f, 48.25f), new Vector3(-10.25f, 8.2f, 48.25f), 10, 2f);
        Lanterns(new Vector3(-18.2f, 7f, 39.2f), new Vector3(-29.75f, 8.2f, 48.25f), 5, 2f);
        Lanterns(new Vector3(-11.8f, 7f, 39.2f), new Vector3(-10.25f, 8.2f, 48.25f), 4, 2f);
        var pillarDeg = new[] { -40f, 10f, 60f, 120f, 170f, 220f };
        for (int k = 0; k < pillarDeg.Length - 1; k++) // ring around the arena, open over the entrance
        {
            Vector3 P(float deg) => new Vector3(-20f, 2f, 90f) + new Vector3(Mathf.Cos(deg * Mathf.Deg2Rad), 0f, Mathf.Sin(deg * Mathf.Deg2Rad)) * 10.5f + Vector3.up * 5f;
            Lanterns(P(pillarDeg[k]), P(pillarDeg[k + 1]), 3, 2f);
        }
        MeshObject("LanternCables", SaveMesh(lanternCable.ToMesh(), "CC_StageLanternCables"), mats["M_Cable"], g, true);

        // ---- signs, neon and holograms around each stage
        Place("SM_RailSign_A", new Vector3(-5f, 0f, -16f), 180f, g);
        Place("SM_NeonSign_Small", new Vector3(0f, 3.2f, -19.9f), 0f, g);
        Place("SM_JunctionBox", new Vector3(-2.5f, 1.2f, -20f), 0f, g);
        Place("SM_VendingMachine", new Vector3(2.6f, 0f, -18.75f), 0f, g);
        Card(g, "VendPool", new Vector3(2.6f, 0.07f, -17.8f), flat, new Vector2(2.6f, 2.2f), cyanPool);
        Place("SM_Hologram_Red", new Vector3(0f, 6.5f, -19.6f), 0f, g, Vector3.one * 0.9f);

        Place("SM_RailSign_B", new Vector3(-19f, 0f, 6f), 180f, g);
        Place("SM_NeonSign_Blue", new Vector3(LeftFront + 0.72f, 7f, 9.5f), 90f, g);
        Card(g, "NeonHalo", new Vector3(LeftFront + 1.2f, 7f, 9.5f), Quaternion.Euler(0f, -90f, 0f), new Vector2(7f, 4f), cyanHalo);

        SwapMaterial(Place("SM_NeonSign_Red", new Vector3(-22.1f, 9f, 30f), 90f, g), "E_NeonRed", "E_NeonCyan");
        Card(g, "NeonHalo", new Vector3(-21.6f, 9f, 30f), Quaternion.Euler(0f, -90f, 0f), new Vector2(5f, 8f), cyanHalo);
        Card(g, "NeonPool", new Vector3(-19.5f, 0.07f, 30f), flat, new Vector2(5f, 7f), cyanPool);
        Place("SM_NeonSign_Small", new Vector3(-7.07f, 3f, 16f), -90f, g);
        Place("SM_HangingSign_B", new Vector3(-7f, 5.2f, 18.5f), 180f, g);
        Place("SM_HangingSign_C", new Vector3(-7f, 4.6f, 13.5f), 180f, g);
        Place("SM_Billboard", new Vector3(-21.7f, 16f, 31f), 90f, g);
        Place("SM_Hologram_Red", new Vector3(-15f, 6.2f, 33.6f), 180f, g);
        Place("SM_VendingMachine", new Vector3(-21.3f, 0f, 27.6f), 90f, g);
        Card(g, "VendPool", new Vector3(-20.3f, 0.07f, 27.6f), flat, new Vector2(2.2f, 2.6f), cyanPool);
        Place("SM_RailSign_A", new Vector3(-22f, 0f, 20f), 180f, g);

        Place("SM_RailSign_B", new Vector3(-31f, 2f, 43f), 180f, g);
        Place("SM_RailSign_A", new Vector3(-9f, 2f, 41f), 0f, g);
        Place("SM_NeonSign_Blue", new Vector3(-28f, 9f, 36.72f), 0f, g);
        Card(g, "NeonHalo", new Vector3(-28f, 9f, 37.2f), Quaternion.identity, new Vector2(7f, 4f), cyanHalo);
        Place("SM_HangingSign_B", new Vector3(-18.2f, 5.6f, 39.2f), 90f, g);
        Card(g, "PagodaGlow", new Vector3(-20f, 6f, 51.2f), Quaternion.identity, new Vector2(16f, 8f), redHalo);

        Place("SM_Hologram_Red", new Vector3(-20f, 6f, 106.6f), 180f, g, Vector3.one * 1.8f);
        Card(g, "ArenaCoreGlow", new Vector3(-20f, 2.1f, 90f), flat, new Vector2(9f, 9f), redPool);
        Place("SM_Hologram_Cyan", new Vector3(-36.5f, 4f, 90f), 90f, g, Vector3.one * 1.4f);
        Place("SM_Hologram_Cyan", new Vector3(-3.5f, 4f, 90f), -90f, g, Vector3.one * 1.4f);
        DressStationHangar(g, wet, coneWhite, whitePool, redPool, cyanPool, cyanHalo);
    }

    static void Scatter(Transform parent, Vector3 center, Vector2 size, int seed, int plates, int patches, bool manhole, int vents)
    {
        var rng = new System.Random(seed);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        Vector3 P() => center + new Vector3(R(-size.x / 2 + 1.2f, size.x / 2 - 1.2f), 0f, R(-size.y / 2 + 1.2f, size.y / 2 - 1.2f));
        string[] v = { "A", "B", "C", "D" };
        for (int i = 0; i < plates; i++)
            Place("SM_MetalPlate_" + v[rng.Next(4)], P() + Vector3.up * (0.012f * (i % 3)), rng.Next(4) * 90f + R(-8f, 8f), parent);
        for (int i = 0; i < patches; i++)
            Place("SM_ConcretePatch_" + (rng.Next(2) == 0 ? "A" : "B"), P() + Vector3.up * 0.003f, R(0f, 360f), parent);
        if (manhole) Place("SM_Manhole", P(), R(0f, 360f), parent);
        for (int i = 0; i < vents; i++)
        {
            var go = Place("SM_FloorVent", P() + Vector3.up * 0.06f, rng.Next(2) * 90f, parent);
            if (i == 0) go.name = "FloorVent_Steam";
        }
    }

    static Mesh MakeDisc(float radius, int sides)
    {
        var v = new List<Vector3> { Vector3.zero };
        var uv = new List<Vector2> { new Vector2(0.5f, 0.5f) };
        var tri = new List<int>();
        for (int k = 0; k <= sides; k++)
        {
            float a = Mathf.PI * 2f * (k + 0.5f) / sides - Mathf.PI / 2f;
            v.Add(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius);
            uv.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.5f + Vector2.one * 0.5f);
        }
        for (int k = 1; k <= sides; k++) tri.AddRange(new[] { 0, k + 1, k });
        var m = new Mesh();
        m.SetVertices(v);
        m.SetUVs(0, uv);
        m.SetTriangles(tri, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static void BuildSigns()
    {
        var g = Group("Signs");
        Place("SM_NeonSign_Red", new Vector3(-4.3f, 9.8f, 9.1f), 180f, g);
        Place("SM_NeonSign_Blue", new Vector3(6.28f, 6.4f, 3.0f), -90f, g);
        Place("SM_NeonSign_Small", new Vector3(2.92f, 3.1f, 9.8f), 180f, g);
        Place("SM_Billboard", new Vector3(4.5f, 15f, 8.7f), 180f, g);
        var b2 = Place("SM_Billboard", new Vector3(LeftFront + 1.3f, 18f, 12f), 90f, g);
        SwapMaterial(b2, "M_ScreenA", "M_ScreenB");
        var b3 = Place("SM_Billboard", new Vector3(LeftFront + 3.6f, 24f, 31f), 90f, g, new Vector3(1.4f, 1.4f, 1.4f));
        SwapMaterial(b3, "M_ScreenA", "M_ScreenB");
        // a few far neon signs on the towers across the void, kept small and fogged
        SwapMaterial(Place("SM_NeonSign_Red", new Vector3(LeftFront + 0.95f, 22f, 17f), 90f, g, new Vector3(1.3f, 1.3f, 1.3f)), "E_NeonRed", "E_NeonPink");
        Place("SM_NeonSign_Blue", new Vector3(LeftFront + 0.75f, 31f, -4f), 90f, g);
        SwapMaterial(Place("SM_NeonSign_Red", new Vector3(2f, 30f, 40.1f), 180f, g, new Vector3(1.6f, 1.6f, 1.6f)), "E_NeonRed", "E_NeonCyan");

        // signs clamped to the railing, hanging out over the void
        Place("SM_RailSign_A", new Vector3(-6.85f, 0.16f, -8.6f), 180f, g);
        Place("SM_RailSign_B", new Vector3(-6.85f, 0.16f, 0f), 180f, g);
        // blade signs on the walls
        Place("SM_HangingSign_B", new Vector3(7f, 5.4f, -1.4f), 180f, g);
        Place("SM_HangingSign_C", new Vector3(7f, 4.7f, 6.6f), 180f, g);
        Place("SM_HangingSign_A", new Vector3(-7f, 5.6f, 13f), 180f, g);
    }

    // ================================================================== pipes & cables (procedural tubes)

    class Tubes
    {
        readonly List<Vector3> v = new List<Vector3>();
        readonly List<Vector3> n = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<int> tri = new List<int>();

        public void Add(IList<Vector3> pts, float r, int sides)
        {
            int start = v.Count;
            Vector3 prevN = Vector3.zero;
            float along = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                var t = (pts[Mathf.Min(i + 1, pts.Count - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
                Vector3 nn;
                if (i == 0) nn = Vector3.Cross(t, Mathf.Abs(t.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                else nn = (prevN - t * Vector3.Dot(prevN, t)).normalized;
                prevN = nn;
                var b = Vector3.Cross(t, nn);
                if (i > 0) along += Vector3.Distance(pts[i], pts[i - 1]);
                for (int k = 0; k <= sides; k++)
                {
                    float a = k * Mathf.PI * 2f / sides;
                    var d = nn * Mathf.Cos(a) + b * Mathf.Sin(a);
                    v.Add(pts[i] + d * r);
                    n.Add(d);
                    uv.Add(new Vector2((float)k / sides, along / 2f));
                }
            }
            int ring = sides + 1;
            for (int i = 0; i < pts.Count - 1; i++)
            for (int k = 0; k < sides; k++)
            {
                int a0 = start + i * ring + k, a1 = a0 + 1, b0 = a0 + ring, b1 = b0 + 1;
                // pick the winding whose face normal points outward
                var fn = Vector3.Cross(v[a1] - v[a0], v[b0] - v[a0]);
                if (Vector3.Dot(fn, n[a0]) > 0f) { tri.Add(a0); tri.Add(a1); tri.Add(b0); tri.Add(a1); tri.Add(b1); tri.Add(b0); }
                else { tri.Add(a0); tri.Add(b0); tri.Add(a1); tri.Add(a1); tri.Add(b0); tri.Add(b1); }
            }
        }

        public Mesh ToMesh()
        {
            var m = new Mesh { indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, uv);
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            m.RecalculateTangents();
            return m;
        }
    }

    static List<Vector3> Sagging(Vector3 a, Vector3 b, float sag, int seg = 28)
    {
        var pts = new List<Vector3>();
        for (int i = 0; i <= seg; i++)
        {
            float t = (float)i / seg;
            pts.Add(Vector3.Lerp(a, b, t) + Vector3.down * (sag * 4f * t * (1f - t)));
        }
        return pts;
    }

    // Polyline with rounded corners (bend radius `bend`).
    static List<Vector3> Bent(Vector3[] corners, float bend, int steps = 6)
    {
        var pts = new List<Vector3> { corners[0] };
        for (int i = 1; i < corners.Length - 1; i++)
        {
            var c = corners[i];
            var p0 = c + (corners[i - 1] - c).normalized * bend;
            var p1 = c + (corners[i + 1] - c).normalized * bend;
            for (int s = 0; s <= steps; s++)
            {
                float t = (float)s / steps;
                pts.Add(Vector3.Lerp(Vector3.Lerp(p0, c, t), Vector3.Lerp(c, p1, t), t));
            }
        }
        pts.Add(corners[corners.Length - 1]);
        return pts;
    }

    static void Flanges(Tubes t, Vector3[] corners, float r, float spacing)
    {
        for (int i = 0; i < corners.Length - 1; i++)
        {
            var a = corners[i];
            var b = corners[i + 1];
            float len = Vector3.Distance(a, b);
            var d = (b - a) / len;
            for (float s = spacing * 0.5f; s < len - 0.3f; s += spacing)
            {
                var p = a + d * s;
                t.Add(new[] { p - d * 0.06f, p + d * 0.06f }, r * 1.3f, 12);
            }
        }
    }

    // world-space tip of an insulator on a pole placed with yaw 90 (crossarm along Z)
    static Vector3 PoleTip(Vector3 pole, int arm, int slot)
    {
        float[] top = { -1.2f, -0.585f, 0.585f, 1.2f };
        float[] low = { -1.0f, -0.495f, 0.495f, 1.0f };
        return arm == 0 ? pole + new Vector3(0f, 10.46f, top[slot]) : pole + new Vector3(0f, 9.26f, low[slot]);
    }

    static void BuildPipesAndCables()
    {
        var g = Group("PipesAndCables");

        // ---- pipes
        var teal = new Tubes();
        var dark = new Tubes();
        var main = new[] { new Vector3(-5.5f, 3.4f, 10.05f), new Vector3(-5.5f, 3.4f, 9.3f), new Vector3(LeftFront - 0.05f, 3.4f, 9.3f) };
        teal.Add(Bent(main, 0.6f), 0.32f, 16);
        Flanges(dark, main, 0.32f, 3.0f);
        var second = new[] { new Vector3(-6.4f, 2.7f, 10.05f), new Vector3(-6.4f, 2.7f, 9.6f), new Vector3(LeftFront - 0.05f, 2.7f, 9.6f) };
        dark.Add(Bent(second, 0.35f), 0.17f, 12);
        var drop = new[] { new Vector3(-7.6f, 3.4f, 9.3f), new Vector3(-7.6f, 2.4f, 9.3f), new Vector3(-7.6f, -50f, 9.3f) };
        teal.Add(drop, 0.22f, 14);
        Flanges(dark, new[] { new Vector3(-7.6f, 2.0f, 9.3f), new Vector3(-7.6f, -50f, 9.3f) }, 0.22f, 4.0f);
        var overhead = new[] { new Vector3(6.99f, 9.0f, -6.5f), new Vector3(6.3f, 9.0f, -6.5f), new Vector3(5.0f, 11.2f, -6.5f), new Vector3(LeftFront - 0.05f, 11.2f, -6.5f) };
        dark.Add(Bent(overhead, 0.8f), 0.24f, 14);
        Flanges(dark, overhead, 0.24f, 3.5f);
        var wallRun = new[] { new Vector3(-7.2f, 4.85f, 9.82f), new Vector3(9.2f, 4.85f, 9.82f) };
        dark.Add(wallRun, 0.1f, 10);
        dark.Add(new[] { new Vector3(-7.2f, 5.1f, 9.85f), new Vector3(9.2f, 5.1f, 9.85f) }, 0.07f, 8);
        // pipe hangers down from the overhead pipe to the cable bundle
        for (float x = -21f; x < 4f; x += 4.5f)
            dark.Add(new[] { new Vector3(x, 11.2f, -6.5f), new Vector3(x, 13.5f, -6.5f) }, 0.025f, 6);
        MeshObject("Pipes_Teal", SaveMesh(teal.ToMesh(), "CC_Pipes_Teal"), mats["M_PaintedTeal"], g, true);
        MeshObject("Pipes_Dark", SaveMesh(dark.ToMesh(), "CC_Pipes_Dark"), mats["M_MetalDark"], g, true);

        for (int i = 0; i < 5; i++)
            Place("SM_PipeCluster", new Vector3(7f, 7.6f, -10f + i * 4f), -90f, g);

        // ---- cables
        var cables = new Tubes();
        var rng = new System.Random(5);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        void Cable(Vector3 a, Vector3 b, float sagPerMetre, float r = 0.025f)
        {
            cables.Add(Sagging(a, b, Vector3.Distance(a, b) * sagPerMetre), r, 6);
        }

        var p1 = new Vector3(-6.1f, 0f, -9.6f);
        var p2 = new Vector3(-6.1f, 0f, 5.5f);
        for (int s = 0; s < 4; s++)
        {
            Cable(PoleTip(p1, 0, s), PoleTip(p2, 0, s), 0.04f);
            Cable(PoleTip(p1, 1, s), PoleTip(p2, 1, s), 0.05f);
            Cable(PoleTip(p2, 0, s), new Vector3(-6.6f + s * 0.8f, 11.6f + s * 0.25f, 9.95f), 0.05f);
            Cable(PoleTip(p1, 0, s), new Vector3(-6.5f + s * 1.1f, 12.5f + s * 0.4f, -19.9f), 0.05f);
            Cable(PoleTip(p1, 1, s), new Vector3(LeftFront + 0.05f, 11f + s * 0.6f, -6f + s * 1.2f), 0.06f);
        }
        for (int s = 0; s < 3; s++)
            Cable(PoleTip(p2, 1, s), new Vector3(LeftFront + 0.05f, 10.5f + s * 0.7f, 8f + s * 1.6f), 0.06f);
        // long spans over the plaza from the side building to the towers across the void
        for (int i = 0; i < 7; i++)
            Cable(new Vector3(6.99f, R(10f, 16f), R(-9f, 6f)), new Vector3(LeftFront + 0.05f, R(12f, 18f), R(-7f, 5f)), R(0.04f, 0.08f), i % 3 == 0 ? 0.04f : 0.025f);
        // front building to the towers on the left, and between the near walls
        for (int i = 0; i < 5; i++)
            Cable(new Vector3(-7.01f, R(13f, 20f), R(11f, 20f)), new Vector3(LeftFront + 0.05f, R(14f, 22f), R(8f, 20f)), R(0.05f, 0.09f));
        for (int i = 0; i < 4; i++)
            Cable(new Vector3(R(-6f, 8f), R(16f, 22f), 9.99f), new Vector3(6.99f, R(15f, 22f), R(-8f, 8f)), R(0.04f, 0.07f));
        Cable(new Vector3(6.99f, 9.2f, -4f), PoleTip(p1, 0, 3), 0.05f);
        Cable(new Vector3(6.99f, 9.4f, -3.4f), PoleTip(p1, 0, 2), 0.05f);
        // far spans between distant towers
        for (int i = 0; i < 6; i++)
            Cable(new Vector3(LeftFront, R(20f, 34f), R(8f, 20f)), new Vector3(LeftFront + 2f, R(18f, 30f), R(27f, 35f)), R(0.03f, 0.07f));
        for (int i = 0; i < 5; i++)
            Cable(new Vector3(LeftFront, R(16f, 30f), R(-7f, 3f)), new Vector3(-45f, R(20f, 40f), R(0f, 8f)), R(0.03f, 0.06f));
        // street lamp feeds
        Cable(new Vector3(6.2f, 5.3f, -3f), new Vector3(6.99f, 7.0f, -3f), 0.1f);
        Cable(new Vector3(-6.3f, 5.3f, 1f), PoleTip(p2, 1, 0) + new Vector3(0f, -1f, 0f), 0.08f);
        MeshObject("Cables", SaveMesh(cables.ToMesh(), "CC_Cables"), mats["M_Cable"], g, true);
    }

    // ================================================================== traffic

    static void BuildTraffic()
    {
        var g = Group("FlyingTraffic");
        void Vehicle(string model, Vector3 pos, float yaw, float speed, float travel = 160f)
        {
            var go = Place(model, pos, yaw, g);
            var t = go.AddComponent<CCFlyingTraffic>();
            t.speed = speed;
            t.travel = travel;
        }
        Vehicle("SM_HoverBus", new Vector3(-14f, 30f, 44f), 180f, 9f, 80f);
        Vehicle("SM_HoverCar_A", new Vector3(-11f, 12.5f, 36f), 0f, 18f);
        Vehicle("SM_HoverCar_B", new Vector3(-17f, 6.5f, 28f), 180f, 14f);
        Vehicle("SM_HoverCar_A", new Vector3(-22f, 38f, 55f), 90f, 20f);
        Vehicle("SM_HoverCar_B", new Vector3(-5f, 42f, 64f), -90f, 16f);
        Vehicle("SM_HoverCar_A", new Vector3(1f, 15f, 3f), 90f, 15f);
        Vehicle("SM_HoverCar_A", new Vector3(-50f, 20f, 80f), 90f, 22f, 260f);
        Vehicle("SM_HoverCar_B", new Vector3(20f, 28f, 95f), -90f, 18f, 260f);
        Vehicle("SM_HoverCar_A", new Vector3(-30f, 30f, 130f), 0f, 20f, 260f);
        Vehicle("SM_HoverBus", new Vector3(40f, 18f, 62f), 180f, 10f, 260f);
    }

    // ================================================================== light effects (glow cards)

    static Mesh quadMesh, coneMesh;

    static void BuildLightEffects()
    {
        var g = Group("LightEffects");
        quadMesh = SaveMesh(MakeQuad(), "CC_Quad");
        coneMesh = SaveMesh(MakeCone(0.14f, 1.7f, 5.6f, 24), "CC_LightCone");

        // wet film over the whole deck: puddle reflections of neon / windows / lamps (screen-space)
        var wetMat = GetMat("CC_WetFloor", Shader.Find("CyberCity/WetFloor"));
        wetMat.SetTexture("_Mask", Tex("T_Puddle"));
        wetMat.SetFloat("_TileSize", 7f);
        wetMat.SetFloat("_Reflectivity", 1.15f);
        wetMat.SetFloat("_DampReflectivity", 0.1f); // concrete between puddles: a faint grazing sheen, not a mirror
        wetMat.SetFloat("_Darken", 0.55f);
        wetMat.SetFloat("_DampDarken", 0.12f);
        wetMat.SetFloat("_PuddleMin", 0.35f);
        wetMat.SetFloat("_PuddleMax", 0.6f);
        wetMat.SetColor("_Tint", new Color(0.85f, 0.9f, 1f));
        wetMat.SetFloat("_MinFresnel", 0.04f);
        wetMat.SetFloat("_Streak", 0.013f);
        wetMat.SetFloat("_Ripple", 0.035f);
        wetMat.SetFloat("_Debug", 0f);
        EditorUtility.SetDirty(wetMat);
        Card(g, "WetFloorFilm", new Vector3(0f, 0.036f, -1f), Quaternion.Euler(90f, 0f, 0f), new Vector2(14f, 22f), wetMat);

        var red = new Color(1f, 0.06f, 0.08f);
        var blue = new Color(0.1f, 0.85f, 1f);
        var warm = new Color(1f, 0.08f, 0.06f); // flat palette: "warm" pools are red
        var white = new Color(0.72f, 0.9f, 1f);

        var redHalo = Glow("G_RedHalo", "T_GlowRadial", red * 0.4f);
        var redWash = Glow("G_RedWash", "T_GlowRadial", red * 0.16f, 0f, 0f, 0.2f);
        var bluHalo = Glow("G_BlueHalo", "T_GlowRadial", blue * 0.34f);
        var bluWash = Glow("G_BlueWash", "T_GlowRadial", blue * 0.16f, 0f, 0f, 0.2f);
        var warmPool = Glow("G_WarmPool", "T_GlowRadial", warm * 0.12f, 0f, 0f, 0.05f);
        var whitePool = Glow("G_WhitePool", "T_GlowRadial", white * 0.09f, 0f, 0f, 0.05f);
        var redPool = Glow("G_RedPool", "T_GlowRadial", red * 0.12f, 0f, 0f, 0.05f);
        var bluPool = Glow("G_BluePool", "T_GlowRadial", blue * 0.1f, 0f, 0f, 0.05f);
        var cyanPool = Glow("G_CyanPool", "T_GlowRadial", new Color(0.4f, 0.85f, 1f) * 0.1f, 0f, 0f, 0.05f);
        var coneWhite = Glow("G_ConeWhite", "T_GlowRadial", white * 0.016f, 1.6f, 1f, 0.6f);
        var coneWarm = Glow("G_ConeWarm", "T_GlowRadial", warm * 0.014f, 1.6f, 1f, 0.6f);
        coneWhite.SetTexture("_MainTex", null);
        coneWarm.SetTexture("_MainTex", null);

        var faceCam = Quaternion.Euler(0f, 0f, 0f);       // quad normal along -Z: faces the camera side
        var faceMinusX = Quaternion.Euler(0f, 90f, 0f);
        var flat = Quaternion.Euler(90f, 0f, 0f);

        Card(g, "RedNeon_Halo", new Vector3(-4.3f, 9.8f, 8.9f), faceCam, new Vector2(6f, 9f), redHalo);
        Card(g, "RedNeon_Wash", new Vector3(-4.3f, 9.4f, 9.97f), faceCam, new Vector2(8f, 12f), redWash);
        Card(g, "RedNeon_Pool", new Vector3(-4.3f, 0.06f, 7.6f), flat, new Vector2(9f, 7f), redPool);
        Card(g, "BlueNeon_Halo", new Vector3(6.1f, 6.4f, 3.0f), faceMinusX, new Vector2(7.5f, 4.5f), bluHalo);
        Card(g, "BlueNeon_Wash", new Vector3(6.97f, 6.2f, 3.0f), faceMinusX, new Vector2(9f, 6f), bluWash);
        Card(g, "BlueNeon_Pool", new Vector3(5.0f, 0.06f, 3.0f), flat, new Vector2(6f, 9f), bluPool);
        Card(g, "SmallNeon_Pool", new Vector3(2.9f, 0.06f, 8.8f), flat, new Vector2(3f, 2.5f), redPool);
        Card(g, "ShopFront_Pool", new Vector3(6.3f, 0.06f, 9.0f), flat, new Vector2(4f, 3f), warmPool);
        Card(g, "ShopSide_Pool", new Vector3(6.0f, 0.06f, -8.3f), flat, new Vector2(3f, 4f), warmPool);
        Card(g, "Vending_Pool", new Vector3(5.7f, 0.06f, -6.5f), flat, new Vector2(2.6f, 2.2f), cyanPool);

        // street lamps: light cone + floor pool
        foreach (var head in new[] { new Vector3(4.52f, 5.69f, -3f), new Vector3(-4.62f, 5.69f, 1f) })
        {
            var cone = MeshObject("LampCone", coneMesh, coneWhite, g, false);
            cone.transform.position = head;
            Card(g, "LampPool", new Vector3(head.x, 0.06f, head.z), flat, new Vector2(5.5f, 5.5f), whitePool);
        }
        // sodium lamps on the utility poles
        foreach (var pole in new[] { new Vector3(-6.1f, 0f, -9.6f), new Vector3(-6.1f, 0f, 5.5f) })
        {
            var head = pole + new Vector3(1.0f, 6.23f, 0f);
            var cone = MeshObject("PoleLampCone", coneMesh, coneWarm, g, false);
            cone.transform.position = head;
            cone.transform.localScale = new Vector3(0.7f, 1.1f, 0.7f);
            Card(g, "PolePool", new Vector3(head.x, 0.06f, head.z), flat, new Vector2(4f, 4f), warmPool);
        }

        // blue haze sheets between the towers, each turned toward the main camera
        var haze = Glow("G_Haze", "T_Haze", new Color(0.13f, 0.13f, 0.2f), 0f, 0f, 4f);
        var hazeDeep = Glow("G_HazeDeep", "T_Haze", new Color(0.05f, 0.05f, 0.08f), 0f, 0f, 4f);
        var camPos = Shots[0].pos;
        var sheets = new (Vector3 p, Vector2 s, Material m)[]
        {
            (new Vector3(-16f, -9f, 20f), new Vector2(30f, 16f), haze),
            (new Vector3(-25f, 12f, 45f), new Vector2(50f, 30f), haze),
            (new Vector3(5f, 30f, 60f), new Vector2(60f, 35f), haze),
            (new Vector3(-40f, 20f, 90f), new Vector2(80f, 45f), haze),
            (new Vector3(-16f, -6f, 8f), new Vector2(30f, 10f), hazeDeep),
            (new Vector3(-30f, -10f, 30f), new Vector2(50f, 14f), hazeDeep),
        };
        foreach (var s in sheets)
            Card(g, "HazeSheet", s.p, Quaternion.LookRotation(s.p - camPos), s.s, s.m);
    }

    const float NeonHaloScale = 1.6f; // rain: neon halos / washes spread wider into the wet air

    static void Card(Transform parent, string name, Vector3 pos, Quaternion rot, Vector2 size, Material mat)
    {
        if (mat.name.Contains("Halo") || mat.name.Contains("Wash")) size *= NeonHaloScale;
        var go = MeshObject(name, quadMesh, mat, parent, false);
        go.transform.SetPositionAndRotation(pos, rot);
        go.transform.localScale = new Vector3(size.x, size.y, 1f);
    }

    static Mesh MakeQuad()
    {
        var m = new Mesh();
        m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0) };
        m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
        m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
        m.RecalculateBounds();
        return m;
    }

    // Open cone hanging down from the origin; uv.y = 1 at the lamp, 0 at the floor.
    static Mesh MakeCone(float rTop, float rBottom, float height, int sides)
    {
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        var uv = new List<Vector2>();
        var tri = new List<int>();
        for (int k = 0; k <= sides; k++)
        {
            float a = k * Mathf.PI * 2f / sides;
            var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            v.Add(d * rTop);
            v.Add(d * rBottom + Vector3.down * height);
            n.Add(d);
            n.Add(d);
            uv.Add(new Vector2((float)k / sides, 1f));
            uv.Add(new Vector2((float)k / sides, 0f));
        }
        for (int k = 0; k < sides; k++)
        {
            int a = k * 2;
            tri.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
        }
        var m = new Mesh();
        m.SetVertices(v);
        m.SetNormals(n);
        m.SetUVs(0, uv);
        m.SetTriangles(tri, 0);
        m.RecalculateBounds();
        return m;
    }

    // ================================================================== rain cover

    // Bakes, over every wet film, the height of the topmost surface the rain would hit (raycast down from the sky)
    // into T_RainCover. CC_WetFloor compares it with its own height: a floor with a roof, canopy, deck or sign well
    // above it gets no rain rings, no ripples and only a dry-ish sheen. Thin things (rails, poles, cables, lamps)
    // are eroded away so they don't leave dry stripes.
    const string RainCoverPath = Root + "/Textures/T_RainCover.asset";
    const float RainCoverTexel = 0.25f; // m
    const int RainCoverErode = 2;       // texels: objects narrower than ~1.25 m don't shelter the floor

    static void BakeRainCover()
    {
        var wet = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/CC_WetFloor.mat");
        bool any = false;
        var area = new Bounds();
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
        {
            if (r.sharedMaterial != wet) continue;
            if (!any) { area = r.bounds; any = true; } else area.Encapsulate(r.bounds);
        }
        if (!any) return;
        area.Expand(new Vector3(2f, 0f, 2f));
        int w = Mathf.Clamp(Mathf.CeilToInt(area.size.x / RainCoverTexel), 4, 2048);
        int h = Mathf.Clamp(Mathf.CeilToInt(area.size.z / RainCoverTexel), 4, 2048);

        // temporary mesh colliders on every solid renderer that has none (signs, roofs, props, ...)
        var temp = new List<Collider>();
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
        {
            var m = r.sharedMaterial;
            if (m == null || m.shader == null || m.shader.name.StartsWith("CyberCity/")) continue; // glow, wet film, holograms, screens
            if (r.name.Contains("Cable") || r.GetComponentInParent<CCEnemySpawn>() != null || r.GetComponentInParent<CCPlayerController>() != null) continue;
            if (r.GetComponent<Collider>() != null) continue;
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            var mc = r.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            temp.Add(mc);
        }
        Physics.SyncTransforms();

        const float sky = 400f, none = -1000f;
        var top = new float[w * h];
        int mask = ~(1 << 2); // skip Ignore Raycast (player)
        for (int z = 0; z < h; z++)
        for (int x = 0; x < w; x++)
        {
            var o = new Vector3(area.min.x + (x + 0.5f) * RainCoverTexel, sky, area.min.z + (z + 0.5f) * RainCoverTexel);
            float y = none;
            var hits = Physics.RaycastAll(o, Vector3.down, sky * 2f, mask, QueryTriggerInteraction.Ignore);
            foreach (var hit in hits)
            {
                if (hit.collider.attachedRigidbody != null && !hit.collider.attachedRigidbody.isKinematic) continue; // loose props
                if (hit.collider.GetComponentInParent<CCEnemySpawn>() != null) continue;
                y = Mathf.Max(y, hit.point.y);
            }
            top[z * w + x] = y;
        }
        foreach (var c in temp) Object.DestroyImmediate(c);

        // erode (min filter) so only surfaces wider than the kernel keep their height
        var eroded = new float[w * h];
        for (int z = 0; z < h; z++)
        for (int x = 0; x < w; x++)
        {
            float v = float.MaxValue;
            for (int dz = -RainCoverErode; dz <= RainCoverErode; dz++)
            for (int dx = -RainCoverErode; dx <= RainCoverErode; dx++)
            {
                int xx = Mathf.Clamp(x + dx, 0, w - 1), zz = Mathf.Clamp(z + dz, 0, h - 1);
                v = Mathf.Min(v, top[zz * w + xx]);
            }
            eroded[z * w + x] = v;
        }

        var tex = new Texture2D(w, h, TextureFormat.RFloat, false, true) { name = "T_RainCover", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color[w * h];
        for (int i = 0; i < px.Length; i++) px[i] = new Color(eroded[i], 0f, 0f, 1f);
        tex.SetPixels(px);
        tex.Apply(false, false);
        AssetDatabase.DeleteAsset(RainCoverPath);
        AssetDatabase.CreateAsset(tex, RainCoverPath);

        wet.SetTexture("_RainCover", tex);
        wet.SetVector("_RainCoverRect", new Vector4(area.min.x, area.min.z, 1f / (w * RainCoverTexel), 1f / (h * RainCoverTexel)));
        EditorUtility.SetDirty(wet);
        Debug.Log($"CyberCityBuilder: rain cover baked {w}x{h} over {area.min.x:F0}..{area.max.x:F0}, {area.min.z:F0}..{area.max.z:F0}");
    }

    // ================================================================== particles

    public const float RainBrightness = 1.1f; // streak colour multiplier: bright enough to read against the night

    static void BuildParticles()
    {
        var g = Group("Particles");
        var rainMat = Glow("G_Rain", "T_Rain", new Color(0.5f, 0.6f, 0.8f) * RainBrightness, 0f, 0f, 0f);
        var steamMat = Glow("G_Steam", "T_Smoke", new Color(0.3f, 0.36f, 0.48f) * 0.06f, 0f, 0f, 0.8f);

        var rainGo = new GameObject("Rain");
        rainGo.transform.SetParent(g, false);
        rainGo.transform.SetPositionAndRotation(new Vector3(-2f, 16f, 2f), Quaternion.Euler(90f, 0f, 0f)); // emits downward
        var rain = rainGo.AddComponent<ParticleSystem>();
        var main = rain.main;
        main.loop = true;
        main.prewarm = true;
        main.startLifetime = 1.4f;
        main.startSpeed = 15f;
        main.startSize3D = true;
        main.startSizeX = new ParticleSystem.MinMaxCurve(0.016f, 0.026f);
        main.startSizeY = new ParticleSystem.MinMaxCurve(0.45f, 0.9f);
        main.startSizeZ = 1f;
        main.startColor = new Color(1f, 1f, 1f, 0.65f);
        main.maxParticles = 14000;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = rain.emission;
        em.rateOverTime = 7500f; // heavier downpour
        var shape = rain.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(40f, 40f, 1f);
        // drops stop on roofs, canopies and decks instead of falling through onto sheltered floor
        var hit = rain.collision;
        hit.enabled = true;
        hit.type = ParticleSystemCollisionType.World;
        hit.mode = ParticleSystemCollisionMode.Collision3D;
        hit.quality = ParticleSystemCollisionQuality.Medium;
        hit.lifetimeLoss = 1f;
        hit.bounce = 0f;
        hit.radiusScale = 0.1f;
        hit.collidesWith = ~(1 << 2); // not the player (Ignore Raycast)
        // the emitter rides above the camera, so it rains wherever the player goes (station, hangar, arena...)
        var follow = rainGo.AddComponent<CCRainFollow>();
        var mainCam = GameObject.FindWithTag("MainCamera");
        follow.target = mainCam != null ? mainCam.transform : null;
        follow.offset = new Vector3(0f, 16f, 4f);
        var vel = rain.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-1.2f);
        vel.y = new ParticleSystem.MinMaxCurve(0f);
        vel.z = new ParticleSystem.MinMaxCurve(0.6f);
        var rr = rainGo.GetComponent<ParticleSystemRenderer>();
        rr.renderMode = ParticleSystemRenderMode.VerticalBillboard; // thin upright streaks
        rr.sharedMaterial = rainMat;
        rr.shadowCastingMode = ShadowCastingMode.Off;

        foreach (var t in root.GetComponentsInChildren<Transform>())
        {
            if (t.name != "FloorVent_Steam") continue;
            var sGo = new GameObject("Steam");
            sGo.transform.SetParent(g, false);
            sGo.transform.SetPositionAndRotation(t.position + Vector3.up * 0.1f, Quaternion.Euler(-90f, 0f, 0f));
            var ps = sGo.AddComponent<ParticleSystem>();
            var m = ps.main;
            m.loop = true;
            m.prewarm = true;
            m.startLifetime = new ParticleSystem.MinMaxCurve(3f, 4.5f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.6f, 1.1f);
            m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            var e = ps.emission;
            e.rateOverTime = 9f;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 12f;
            sh.radius = 0.4f;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 2.6f));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.8f, 0.2f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var r = sGo.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = steamMat;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }
    }
}
