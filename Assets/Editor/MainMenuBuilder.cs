using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// Builds Assets/Scenes/MainMenu.unity from the CyberCity game scene: gameplay stripped, the station deck
// lengthened to the south, a tower behind it with GEKKOU on the roof looking down at the city, plus the neon menu UI.
// Re-run after rebuilding the city (Tools > Cyber City > Build Test Scene), since the menu copies that scene.
// Menu: Tools > Main Menu > Build Main Menu Scene.
public static class MainMenuBuilder
{
    const string GameScene = "Assets/Scenes/CyberCityTest.unity";
    const string MenuScene = "Assets/Scenes/MainMenu.unity";
    const string FontPath = "Assets/Font/NeoDunggeunmoPro-Regular.ttf";
    const float DeckLength = 18.25f;                       // SM_Deck_Station spans z -45.1..-26.9
    static readonly Vector3 TowerPos = new Vector3(17f, 0f, -77f);
    const float TowerScale = 1.4f;

    [MenuItem("Tools/Main Menu/Build Main Menu Scene")]
    public static void Build()
    {
        AssetDatabase.DeleteAsset(MenuScene);
        if (!AssetDatabase.CopyAsset(GameScene, MenuScene)) throw new System.Exception("MainMenuBuilder: could not copy " + GameScene);
        var scene = EditorSceneManager.OpenScene(MenuScene, OpenSceneMode.Single);

        StripGameplay();
        ExtendStation();
        var roof = BuildTower();
        PlaceCharacterAndCamera(roof);
        BuildUI();

        EditorSceneManager.SaveScene(scene);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(MenuScene, true), new EditorBuildSettingsScene(GameScene, true) };
        Debug.Log("MainMenuBuilder: saved " + MenuScene);
    }

    static GameObject Find(string path) => GameObject.Find(path) ?? throw new System.Exception("MainMenuBuilder: missing " + path);

    static void StripGameplay()
    {
        Object.DestroyImmediate(Find("CyberCity/Level/Encounters"));
        Object.DestroyImmediate(Find("CyberCity/Level/Checkpoints"));
        var gekkou = Find("CyberCity/Player/GEKKOU");
        gekkou.transform.SetParent(null);
        Object.DestroyImmediate(Find("CyberCity/Player"));
        Object.DestroyImmediate(Find("Main Camera").GetComponent("CCThirdPersonCamera"));
    }

    // a second station deck and canopy south of the first; the south-end railings move to the new end
    static void ExtendStation()
    {
        var shift = new Vector3(0f, 0f, -DeckLength);
        foreach (var name in new[] { "SM_Deck_Station", "SM_StationCanopy", "SM_Bench" })
            foreach (var t in AllNamed(name).Where(t => t.position.z < -26f && t.position.z > -46f && t.position.x > 11f))
                Object.Instantiate(t.gameObject, t.position + shift, t.rotation, t.parent);

        foreach (var r in Find("CyberCity/Level").GetComponentsInChildren<Transform>()
                     .Where(t => t.parent != null && t.parent.name == "LevelRailings" && t.position.x > 11.5f && t.position.x < 22.5f).ToList())
        {
            if (Mathf.Abs(r.position.z + 45f) < 0.6f) r.position += shift;                  // south end rail
            else if (Mathf.Abs(r.position.x - 12f) < 0.6f && r.position.z < -26.5f)          // west side rail
                Object.Instantiate(r.gameObject, r.position + shift, r.rotation, r.parent);
        }
    }

    static Transform[] AllNamed(string prefix) =>
        Find("CyberCity").GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith(prefix)).ToArray();

    // returns a point on the north-west corner of the main roof's parapet (city side)
    static Vector3 BuildTower()
    {
        var src = AllNamed("SM_Tower_C").First();
        var tower = Object.Instantiate(src.gameObject, TowerPos, Quaternion.identity, src.parent);
        tower.name = "MenuTower";
        tower.transform.localScale = Vector3.one * TowerScale;

        // find the roof with a throwaway collider
        var cols = tower.GetComponentsInChildren<MeshFilter>().Select(f => f.gameObject.AddComponent<MeshCollider>()).ToList();
        Physics.SyncTransforms();
        var b = tower.GetComponentsInChildren<Renderer>().Aggregate(new Bounds(TowerPos, Vector3.zero), (a, r) => { a.Encapsulate(r.bounds); return a; });
        var probe = new Vector3(TowerPos.x - 5.8f, b.max.y + 5f, b.max.z - 3f);
        Vector3 roof = Physics.Raycast(probe, Vector3.down, out var hit, 200f) ? hit.point : new Vector3(probe.x, b.max.y, probe.z);
        foreach (var c in cols) Object.DestroyImmediate(c);
        Debug.Log($"MainMenuBuilder: tower bounds {b.min}..{b.max}, roof {roof}");
        return roof;
    }

    // camera hangs in the air off the tower's west face so the character stands at the right of the frame (menu on the left)
    static void PlaceCharacterAndCamera(Vector3 roof)
    {
        var city = new Vector3(-6f, 0f, 20f);
        var gekkou = Find("GEKKOU").transform;
        var look = city - roof; look.y = 0f;
        gekkou.SetPositionAndRotation(roof, Quaternion.LookRotation(look));

        var cam = Find("Main Camera").GetComponent<Camera>();
        var camPos = roof + new Vector3(-3.2f, 3.2f, -5.35f);
        cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(new Vector3(1f, 12f, 10f) - camPos));
        cam.fieldOfView = 50f;

        var rim = new GameObject("MenuRimLight").AddComponent<Light>(); // mint rim so the silhouette reads against the city
        rim.type = LightType.Point;
        rim.color = MenuNeonText.Mint;
        rim.range = 8f;
        rim.intensity = 6f;
        rim.transform.position = roof + new Vector3(-1.2f, 2.2f, 2.65f);
    }

    // ================================================================== UI

    static Font font;

    static void BuildUI()
    {
        font = AssetDatabase.LoadAssetAtPath<Font>(FontPath) ?? throw new System.Exception("MainMenuBuilder: missing font " + FontPath);

        var canvasGo = new GameObject("MainMenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        var root = canvasGo.transform;

        new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

        var menu = canvasGo.AddComponent<MainMenu>();
        menu.title = Label(root, "Title", "CAPRICORN", 176, new Vector2(130f, 250f), false);
        menu.title.charInterval = 0.12f;
        menu.title.letterScales = new[] { 1.55f, 0.85f, 1.1f, 0.92f, 0.92f, 0.92f, 0.92f, 0.92f, 0.92f }; // C A P R I C O R N

        menu.mainPage = Page(root, "MainPage");
        menu.startButton = Button(menu.mainPage.transform, "Start", "게임 시작", 0);
        menu.settingsButton = Button(menu.mainPage.transform, "Settings", "설정", 1);
        menu.quitButton = Button(menu.mainPage.transform, "Quit", "종료", 2);

        menu.settingsPage = Page(root, "SettingsPage");
        menu.volumeButton = Button(menu.settingsPage.transform, "Volume", "음량  100%", 0);
        menu.fullscreenButton = Button(menu.settingsPage.transform, "Fullscreen", "전체화면  켜짐", 1);
        menu.backButton = Button(menu.settingsPage.transform, "Back", "뒤로", 2);
        menu.settingsPage.SetActive(false);
    }

    static GameObject Page(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        return go;
    }

    static Button Button(Transform page, string name, string text, int index)
    {
        var label = Label(page, name, text, 54, new Vector2(150f, -10f - index * 95f), true);
        var button = label.gameObject.AddComponent<Button>();
        button.transition = Selectable.Transition.None; // MenuNeonText draws the hover state
        button.targetGraphic = label.text;
        return button;
    }

    // left-anchored label: glitch afterimage first (drawn behind), then the neon text
    static MenuNeonText Label(Transform parent, string name, string text, int size, Vector2 pos, bool hoverable)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(1000f, size * 1.4f);

        var ghost = Text(rt, "Ghost", "", size, Color.white);
        ghost.raycastTarget = false;
        var main = Text(rt, "Text", text, size, MenuNeonText.Mint);
        var glow = main.gameObject.AddComponent<Outline>();
        glow.effectColor = new Color(MenuNeonText.Mint.r, MenuNeonText.Mint.g, MenuNeonText.Mint.b, 0.35f);
        glow.effectDistance = new Vector2(2f, -2f);

        var neon = go.AddComponent<MenuNeonText>();
        neon.text = main;
        neon.ghost = ghost;
        neon.hoverable = hoverable;
        return neon;
    }

    static Text Text(RectTransform parent, string name, string s, int size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var t = go.AddComponent<Text>();
        t.font = font;
        t.fontSize = size;
        t.text = s;
        t.color = color;
        t.alignment = TextAnchor.MiddleLeft;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.supportRichText = true;
        return t;
    }
}
