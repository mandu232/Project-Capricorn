using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Main menu: start / settings / quit. The settings page reuses the same neon labels.
// The title types in alone first, then the buttons one by one; buttons ignore hover and clicks until the page finished typing.
public class MainMenu : MonoBehaviour
{
    public string gameScene = "CyberCityTest";
    public MenuNeonText title;
    public GameObject mainPage, settingsPage;
    public Button startButton, settingsButton, quitButton;
    public Button volumeButton, fullscreenButton, backButton;
    public float stagger = 0.25f;    // gap between labels in the intro
    public float titleGap = 0.3f;    // pause between the finished title and the first button

    float unlockAt;

    void Awake()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        AudioListener.volume = PlayerPrefs.GetFloat("volume", 1f);

        startButton.onClick.AddListener(() => SceneManager.LoadScene(gameScene));
        settingsButton.onClick.AddListener(() => Show(settingsPage));
        quitButton.onClick.AddListener(Quit);
        volumeButton.onClick.AddListener(() =>
        {
            float v = AudioListener.volume >= 0.99f ? 0f : Mathf.Round(AudioListener.volume * 4f + 1f) / 4f; // 0, 25 .. 100 %
            AudioListener.volume = v;
            PlayerPrefs.SetFloat("volume", v);
            RefreshSettings();
        });
        fullscreenButton.onClick.AddListener(() => { Screen.fullScreen = !Screen.fullScreen; Invoke(nameof(RefreshSettings), 0.1f); });
        backButton.onClick.AddListener(() => Show(mainPage));
    }

    void Start()
    {
        title.Restart(0f);
        Show(mainPage, title.EndTime + titleGap);
    }

    void Show(GameObject page, float delay = 0.1f)
    {
        mainPage.SetActive(page == mainPage);
        settingsPage.SetActive(page == settingsPage);
        if (page == settingsPage) RefreshSettings();
        unlockAt = Time.unscaledTime;
        foreach (var label in page.GetComponentsInChildren<MenuNeonText>())
        {
            label.Restart(delay);
            unlockAt = Mathf.Max(unlockAt, Time.unscaledTime + label.EndTime);
            delay += stagger;
        }
        SetInteractable(page, false);
    }

    void Update()
    {
        if (unlockAt > 0f && Time.unscaledTime >= unlockAt)
        {
            unlockAt = 0f;
            SetInteractable(mainPage.activeSelf ? mainPage : settingsPage, true);
        }
    }

    static void SetInteractable(GameObject page, bool on)
    {
        foreach (var b in page.GetComponentsInChildren<Button>()) b.interactable = on;
    }

    void RefreshSettings()
    {
        volumeButton.GetComponent<MenuNeonText>().SetLabel($"음량  {Mathf.RoundToInt(AudioListener.volume * 100f)}%");
        fullscreenButton.GetComponent<MenuNeonText>().SetLabel("전체화면  " + (Screen.fullScreen ? "켜짐" : "꺼짐"));
    }

    void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
