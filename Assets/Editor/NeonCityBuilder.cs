using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Builds a small neon test city around the origin in the open scene, and sets a purple night sky.
// Menu: Tools > Neon City > Build Test City / Remove Test City. Rebuilding replaces the previous city.
public static class NeonCityBuilder
{
    const string RootName = "NeonCity";
    const string MaterialFolder = "Assets/Materials/NeonCity";
    const string ToonShaderPath = "Assets/Shader/ToonShader.shadergraph";
    const string SkyShaderName = "Skybox/NeonNight";
    const string SkyMaterialPath = "Assets/SkyBox/NeonNightSky.mat";

    const int GridRadius = 3;        // blocks from -3..3 on each axis, centre block left empty as a plaza
    const float BlockPitch = 10f;    // distance between block centres; leaves ~3-6 m streets
    const int MaxSignLights = 14;

    static readonly Color[] NeonColors =
    {
        new Color(1.00f, 0.10f, 0.80f), // magenta
        new Color(0.10f, 0.90f, 1.00f), // cyan
        new Color(0.60f, 0.20f, 1.00f), // violet
        new Color(1.00f, 0.30f, 0.50f), // hot pink
        new Color(0.25f, 0.45f, 1.00f), // electric blue
    };

    [MenuItem("Tools/Neon City/Build Test City")]
    static void Build()
    {
        var toon = AssetDatabase.LoadAssetAtPath<Shader>(ToonShaderPath);
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        if (toon == null || lit == null)
        {
            Debug.LogError($"NeonCityBuilder: missing shader (toon: {toon != null}, URP Lit: {lit != null}).");
            return;
        }

        EnsureFolder();
        RemoveExisting();

        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build Neon City");
        var rng = new System.Random(7); // fixed seed: same city every rebuild

        var ground = GetOrCreateMaterial("NC_Ground", lit, m =>
        {
            m.SetColor("_BaseColor", new Color(0.03f, 0.025f, 0.05f));
            m.SetFloat("_Smoothness", 0.85f); // wet asphalt so the neon pools read on the street
            m.SetFloat("_Metallic", 0.2f);
        });

        var buildingMats = new Material[3];
        Color[] wallTints = { new Color(0.12f, 0.10f, 0.18f), new Color(0.08f, 0.08f, 0.14f), new Color(0.16f, 0.11f, 0.20f) };
        for (int i = 0; i < buildingMats.Length; i++)
        {
            var tint = wallTints[i];
            buildingMats[i] = GetOrCreateMaterial($"NC_Building_{i}", toon, m => SetupToon(m, tint, tint * 0.35f, Color.black));
        }

        var neonMats = new Material[NeonColors.Length];
        var windowMats = new Material[NeonColors.Length];
        for (int i = 0; i < NeonColors.Length; i++)
        {
            var c = NeonColors[i];
            neonMats[i] = GetOrCreateMaterial($"NC_Neon_{i}", toon, m => SetupToon(m, Color.black, Color.black, c * 4f));
            windowMats[i] = GetOrCreateMaterial($"NC_Window_{i}", toon, m => SetupToon(m, Color.black, Color.black, c * 1.2f));
        }
        var streetLineMat = GetOrCreateMaterial("NC_StreetLine", toon, m => SetupToon(m, Color.black, Color.black, NeonColors[1] * 2f));

        BuildStreets(root.transform, ground, streetLineMat);

        int lights = 0;
        for (int gx = -GridRadius; gx <= GridRadius; gx++)
        for (int gz = -GridRadius; gz <= GridRadius; gz++)
        {
            if (gx == 0 && gz == 0) continue; // plaza for the character
            var centre = new Vector3(gx * BlockPitch, 0f, gz * BlockPitch);
            BuildBuilding(root.transform, centre, rng, buildingMats, neonMats, windowMats, ref lights);
        }

        ApplyNightSky();
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(root.scene);
        Selection.activeGameObject = root;
        Debug.Log($"NeonCityBuilder: built {root.transform.childCount} objects with {lights} sign lights.");
    }

    // Headless entry point: Unity.exe -batchmode -quit -projectPath ... -executeMethod NeonCityBuilder.BuildInGekkouPreview
    public static void BuildInGekkouPreview()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/GekkouPreview.unity", OpenSceneMode.Single);
        Build();
        if (!EditorSceneManager.SaveScene(scene))
            throw new System.Exception("NeonCityBuilder: failed to save GekkouPreview.unity");
    }

    [MenuItem("Tools/Neon City/Remove Test City")]
    static void Remove()
    {
        RemoveExisting();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
    }

    static void RemoveExisting()
    {
        var old = GameObject.Find(RootName);
        if (old != null) Undo.DestroyObjectImmediate(old);
    }

    static void BuildStreets(Transform root, Material ground, Material line)
    {
        float size = (GridRadius * 2 + 2) * BlockPitch;
        var g = Box(root, "Street", new Vector3(0f, -0.06f, 0f), new Vector3(size, 0.1f, size), ground, keepCollider: true);
        g.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;

        // Thin glowing lines down the middle of each street.
        float length = size - 4f;
        for (int i = -GridRadius; i < GridRadius; i++)
        {
            float offset = (i + 0.5f) * BlockPitch;
            Neon(root, "StreetLine", new Vector3(offset, 0.005f, 0f), new Vector3(0.08f, 0.01f, length), line);
            Neon(root, "StreetLine", new Vector3(0f, 0.005f, offset), new Vector3(length, 0.01f, 0.08f), line);
        }
    }

    static void BuildBuilding(Transform root, Vector3 centre, System.Random rng,
        Material[] walls, Material[] neons, Material[] windows, ref int lights)
    {
        float w = Range(rng, 4f, 7f);
        float d = Range(rng, 4f, 7f);
        float ring = Mathf.Max(Mathf.Abs(centre.x), Mathf.Abs(centre.z)) / BlockPitch;
        float h = Range(rng, 5f, 10f) + ring * Range(rng, 3f, 7f); // taller further out, so the plaza stays open

        var building = new GameObject("Building");
        building.transform.SetParent(root, false);
        building.transform.localPosition = centre;
        var t = building.transform;

        var body = Box(t, "Body", new Vector3(0f, h * 0.5f, 0f), new Vector3(w, h, d), walls[rng.Next(walls.Length)], keepCollider: true);
        int neonIndex = rng.Next(neons.Length);
        var neon = neons[neonIndex];

        // Roof trim on all four top edges.
        const float trim = 0.12f;
        Neon(t, "RoofTrim", new Vector3(0f, h, d * 0.5f), new Vector3(w + trim, trim, trim), neon);
        Neon(t, "RoofTrim", new Vector3(0f, h, -d * 0.5f), new Vector3(w + trim, trim, trim), neon);
        Neon(t, "RoofTrim", new Vector3(w * 0.5f, h, 0f), new Vector3(trim, trim, d + trim), neon);
        Neon(t, "RoofTrim", new Vector3(-w * 0.5f, h, 0f), new Vector3(trim, trim, d + trim), neon);

        // One vertical strip on a random corner.
        float sx = rng.Next(2) == 0 ? -1f : 1f, sz = rng.Next(2) == 0 ? -1f : 1f;
        Neon(t, "CornerStrip", new Vector3(sx * w * 0.5f, h * 0.5f, sz * d * 0.5f), new Vector3(trim, h, trim), neon);

        // Window bands on the faces that look toward the plaza.
        var windowMat = windows[rng.Next(windows.Length)];
        foreach (var n in FacesTowardOrigin(centre))
        {
            for (float y = 2f; y < h - 1f; y += 2.5f)
            {
                if (rng.NextDouble() < 0.25) continue; // some floors dark
                var pos = new Vector3(n.x * (w * 0.5f + 0.02f), y, n.z * (d * 0.5f + 0.02f));
                var size = n.x != 0f ? new Vector3(0.04f, 0.3f, d * 0.75f) : new Vector3(w * 0.75f, 0.3f, 0.04f);
                Neon(t, "WindowBand", pos, size, windowMat);
            }
        }

        // Vertical sign board with a coloured light spilling onto the street.
        if (rng.NextDouble() < 0.45)
        {
            var n = FacesTowardOrigin(centre)[0];
            int signIndex = rng.Next(neons.Length);
            float signH = Mathf.Min(h * 0.4f, 6f);
            float signY = Range(rng, 2.5f, Mathf.Max(2.6f, h - signH - 1f)) + signH * 0.5f;
            float along = Range(rng, -0.3f, 0.3f);
            var pos = n.x != 0f
                ? new Vector3(n.x * (w * 0.5f + 0.5f), signY, along * d)
                : new Vector3(along * w, signY, n.z * (d * 0.5f + 0.5f));
            var size = n.x != 0f ? new Vector3(0.8f, signH, 0.15f) : new Vector3(0.15f, signH, 0.8f);
            Neon(t, "Sign", pos, size, neons[signIndex]);

            if (lights < MaxSignLights)
            {
                var lightGo = new GameObject("SignLight");
                lightGo.transform.SetParent(t, false);
                lightGo.transform.localPosition = pos + n * 1.2f;
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = NeonColors[signIndex];
                l.range = 9f;
                l.intensity = 4f;
                l.shadows = LightShadows.None;
                lights++;
            }
        }

        GameObjectUtility.SetStaticEditorFlags(body, StaticEditorFlags.BatchingStatic);
    }

    // Outward face normals of a building that point toward the plaza (one or two of them).
    static Vector3[] FacesTowardOrigin(Vector3 centre)
    {
        var fx = new Vector3(-Mathf.Sign(centre.x), 0f, 0f);
        var fz = new Vector3(0f, 0f, -Mathf.Sign(centre.z));
        if (Mathf.Approximately(centre.x, 0f)) return new[] { fz };
        if (Mathf.Approximately(centre.z, 0f)) return new[] { fx };
        return Mathf.Abs(centre.x) >= Mathf.Abs(centre.z) ? new[] { fx, fz } : new[] { fz, fx };
    }

    static void ApplyNightSky()
    {
        var sky = Shader.Find(SkyShaderName);
        if (sky == null)
        {
            Debug.LogWarning($"NeonCityBuilder: shader '{SkyShaderName}' not found, skybox unchanged.");
        }
        else
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(SkyMaterialPath);
            if (mat == null)
            {
                mat = new Material(sky);
                AssetDatabase.CreateAsset(mat, SkyMaterialPath);
            }
            mat.shader = sky;
            RenderSettings.skybox = mat;
        }

        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.25f, 0.12f, 0.40f);
        RenderSettings.ambientEquatorColor = new Color(0.30f, 0.10f, 0.32f);
        RenderSettings.ambientGroundColor = new Color(0.05f, 0.03f, 0.08f);

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.12f, 0.05f, 0.20f);
        RenderSettings.fogDensity = 0.018f;

        DynamicGI.UpdateEnvironment();
    }

    static void SetupToon(Material m, Color baseColor, Color shadowColor, Color emission)
    {
        m.SetColor("_Color", baseColor);
        m.SetColor("_ShadowColor", shadowColor);
        m.SetColor("_EmissionColor", emission);
        m.SetFloat("_Width", 0.5f);
        m.SetFloat("_Softness", 0.02f);
    }

    static Material GetOrCreateMaterial(string name, Shader shader, System.Action<Material> setup)
    {
        string path = $"{MaterialFolder}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.shader = shader;
        setup(mat);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder(MaterialFolder))
            AssetDatabase.CreateFolder("Assets/Materials", "NeonCity");
    }

    static GameObject Neon(Transform parent, string name, Vector3 localPos, Vector3 size, Material mat)
    {
        var go = Box(parent, name, localPos, size, mat, keepCollider: false);
        go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        return go;
    }

    static GameObject Box(Transform parent, string name, Vector3 localPos, Vector3 size, Material mat, bool keepCollider)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
        return go;
    }

    static float Range(System.Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);
}
