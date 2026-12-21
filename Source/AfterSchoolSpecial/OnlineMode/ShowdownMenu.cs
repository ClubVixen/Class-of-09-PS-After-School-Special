using System;
using System.Collections;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

#if SHOWDOWN_STEAM
[BepInEx.BepInPlugin("showdown.rooms.menu", "Showdown Plus Launcher", "0.2.0")]
public class ShowdownMenu : BepInEx.BaseUnityPlugin
{
    private void Awake()
    {
        SceneManager.sceneLoaded += Install;
        if (Environment.GetCommandLineArgs().Contains("-showdown-ranked"))
            StartCoroutine(GoToRanked());
        else if (!Environment.GetCommandLineArgs().Contains("-showdown-vanilla") && TryLaunch(""))
            Application.Quit();
    }

    private IEnumerator GoToRanked()
    {
        // Wait for Steam sign-in. Never submit a ticket on the player's behalf.
        yield return EnterMenu();
        float end = Time.realtimeSinceStartup + 45;
        while (Time.realtimeSinceStartup < end) {
            yield return null;
            if (SteamAuthManager.FailedInit) yield break;
            if (SteamAuthManager.Instance == null || !SteamAuthManager.Instance.SignInSuccess ||
                !Ready()) continue;
            string scene = SceneManager.GetActiveScene().name;
            if (scene == "MultiplayerMenu")
                GameManager.Instance.PressOnlineRankedPlay();
            yield break;
        }
    }

    private static bool TryLaunch(string arguments)
    {
        try {
            string path = Path.Combine(BepInEx.Paths.ConfigPath, "ShowdownClient.txt");
            if (!File.Exists(path)) return false;
            string client = File.ReadAllText(path).Trim();
            if (!Path.IsPathRooted(client) || !File.Exists(client) ||
                !string.Equals(Path.GetFileName(client), "Class of 09 Puzzle Showdown.exe", StringComparison.OrdinalIgnoreCase))
                return false;
            string folder = Path.GetDirectoryName(client);
            if (!File.Exists(Path.Combine(folder, "Class of 09 Puzzle Showdown_Data", "Managed", "Assembly-CSharp.dll")))
                return false;
            var start = new System.Diagnostics.ProcessStartInfo(client, arguments) {
                WorkingDirectory = folder, UseShellExecute = false
            };
            start.EnvironmentVariables.Remove("DOORSTOP_DISABLE");
            start.EnvironmentVariables.Remove("DOORSTOP_INITIALIZED");
            start.EnvironmentVariables["SHOWDOWN_STEAM_ROOT"] = BepInEx.Paths.GameRootPath;
            using (var process = System.Diagnostics.Process.Start(start))
                return process != null;
        } catch (Exception e) {
            Debug.LogWarning("[Showdown Plus] " + e.Message);
            return false;
        }
    }

    private static void OpenBrowser()
    {
        if (TryLaunch("-showdown-rooms")) Application.Quit();
        else GenericWarningManager.Instance.DisplayGenericWarning("Set the development game path in BepInEx/config/ShowdownClient.txt.");
    }
#else
#if SHOWDOWN_COMPANION
[BepInEx.BepInPlugin("showdown.rooms.companion", "Showdown Menu Companion", "0.1.0")]
public class ShowdownMenu : BepInEx.BaseUnityPlugin
#else
public class ShowdownMenu : MonoBehaviour
#endif
{
#if SHOWDOWN_COMPANION
    private void Awake()
    {
        // Updated development builds already contain this menu.
        if (typeof(GameManager).Assembly.GetType("ShowdownMenu") != null) return;
        SceneManager.sceneLoaded += Install;
        SceneManager.sceneLoaded += OnCodeScene;
        if (Environment.GetCommandLineArgs().Contains("-showdown-rooms")) StartCoroutine(GoToRooms(null));
    }

    private void OnCodeScene(Scene scene, LoadSceneMode mode)
    {
        if (PrivateCode && scene.name == "Matchmake") StartCoroutine(SelectCode(scene));
    }

    private static IEnumerator SelectCode(Scene scene)
    {
        float deadline = Time.realtimeSinceStartup + 10;
        while (scene.isLoaded && Time.realtimeSinceStartup < deadline) {
            yield return null;
            var browser = UnityEngine.Object.FindAnyObjectByType<OnlineRoomBrowser>();
            if (!browser) continue;
            var b = browser.GetComponentsInChildren<Button>(true).FirstOrDefault(x => x.name == "JoinCodeButton");
            if (!b) continue;
            b.onClick.Invoke();
            yield break;
        }
    }
#else
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool SetWindowText(IntPtr window, string text);

    private static IEnumerator SetPlayerTitle(GameObject runner)
    {
        // Preserve Unity's product name so existing preferences and saves remain in place.
        using (var process = System.Diagnostics.Process.GetCurrentProcess()) {
            for (int i = 0; i < 60; ++i) {
                process.Refresh();
                IntPtr window = process.MainWindowHandle;
                if (window != IntPtr.Zero && SetWindowText(window, "Class of '09 Puzzle Showdown")) break;
                yield return new WaitForSecondsRealtime(0.25f);
            }
        }
        Destroy(runner);
    }
#endif
    public static void Register()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        var gameTitleRunner = new GameObject("ShowdownWindowTitle");
        DontDestroyOnLoad(gameTitleRunner);
        gameTitleRunner.AddComponent<ShowdownMenu>().StartCoroutine(SetPlayerTitle(gameTitleRunner));
#endif
        SceneManager.sceneLoaded -= Install;
        SceneManager.sceneLoaded += Install;
        if (Environment.GetCommandLineArgs().Contains("-showdown-rooms")) {
            var runner = new GameObject("ShowdownRoomLaunch");
            DontDestroyOnLoad(runner);
            runner.AddComponent<ShowdownMenu>().StartCoroutine(GoToRooms(runner));
        }
    }

#endif
    public static bool PrivateCode { get; private set; }

    private static IEnumerator GoToRooms(GameObject runner)
    {
        yield return EnterMenu();
        if (Ready() && SceneManager.GetActiveScene().name == "MultiplayerMenu") GameManager.Instance.PressOnlinePlay();
        if (runner) Destroy(runner);
    }

    private static void OpenBrowser()
    {
        PrivateCode = false;
        GameManager.Instance.PressOnlinePlay();
    }
#endif

    private static IEnumerator EnterMenu()
    {
        // The scene-local GameManager is created only after the multiplayer menu loads.
        while (SceneLoader.Instance == null) yield return null;
        yield return new WaitForSecondsRealtime(2f);
        var name = SceneManager.GetActiveScene().name;
        if (name != "Startup" && name != "SplashScreen" && name != "MainMenu") yield break;
        if (SceneLoader.Instance.IsLoading) yield break;
        SceneLoader.Instance.LoadSceneByEnumRegularFadeNoWater(AllGameScenes.MultiplayerMenu);
        float end = Time.realtimeSinceStartup + 30;
        do {
            yield return null;
        } while (Time.realtimeSinceStartup < end && (!Ready() || SceneManager.GetActiveScene().name != "MultiplayerMenu"));
    }

    private static bool Ready() => SceneLoader.Instance != null && !SceneLoader.Instance.IsLoading && GameManager.Instance != null;

    private static void Install(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "MultiplayerMenu") return;
        var buttons = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Button>(true)).ToArray();
        var local = buttons.FirstOrDefault(b => b.name == "ButtonLocalMP");
        var code = buttons.FirstOrDefault(b => b.name == "ButtonOnline");
        var ranked = buttons.FirstOrDefault(b => b.name == "ButtonOnlineRanked");
        if (!local || !code || code.transform.parent.Find("ShowdownRooms")) return;
#if SHOWDOWN_STEAM
        if (!ranked) return;
        const string rankedNote = "STEAM";
        const string roomNote = "OPENS DEV CLIENT";
#else
        PrivateCode = false;
        if (!ranked) {
            ranked = Copy(code, "ButtonOnlineRanked");
            ranked.onClick.AddListener(() => Application.OpenURL("steam://run/3861730//-showdown-ranked/"));
        }
        code.onClick = new Button.ButtonClickedEvent();
        code.onClick.AddListener(() => { PrivateCode = true; GameManager.Instance.PressOnlinePlay(); });
        const string rankedNote = "OPENS STEAM";
        const string roomNote = "SHOWDOWN PLUS";
#endif
        var rooms = Copy(code, "ShowdownRooms");
        rooms.onClick.AddListener(OpenBrowser);
        var row = new[] {local, code, ranked, rooms};
        var back = buttons.FirstOrDefault(b => b.name == "BackButton");
        var pod = code.transform.parent.Find("Pod") as RectTransform;
        if (pod) pod.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 1650);
        var titles = new[] {"LOCAL\nVERSUS", "PRIVATE\nCODE", "OFFICIAL\nRANKED", "ROOM\nBROWSER"};
        var notes = new[] {"SAME DEVICE", "HOST OR JOIN", rankedNote, roomNote};
        for (int i = 0; i < row.Length; i++) {
            var b = row[i];
            var rect = (RectTransform)b.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
            rect.anchoredPosition = new Vector2((i - 1.5f)*402f, 10);
            rect.sizeDelta = new Vector2(380, 420);
            b.navigation = new Navigation {mode = Navigation.Mode.Explicit,
                selectOnLeft = i == 0 ? null : row[i-1], selectOnRight = i == 3 ? null : row[i+1], selectOnDown = back};
            var face = new GameObject("Tile", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            face.transform.SetParent(rect, false);
            face.rectTransform.sizeDelta = new Vector2(364,404);
            face.raycastTarget = false;
            face.color = new Color(.105f,.095f,.43f);
            b.targetGraphic = face;
            b.transition = Selectable.Transition.ColorTint;
            var colors = ColorBlock.defaultColorBlock;
            colors.selectedColor = colors.highlightedColor = new Color(2.6f,3.7f,2.2f);
            colors.pressedColor = new Color(.7f,.7f,.9f);
            b.colors = colors;
            Label(face.transform, titles[i], 20, 52, new Color(1,.84f,.18f));
            Label(face.transform, notes[i], -127, 24, Color.white);
        }
        if (back) {
            var nav = back.navigation;
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnUp = rooms;
            back.navigation = nav;
        }
    }

    private static Button Copy(Button source, string name)
    {
        var b = Instantiate(source, source.transform.parent, false);
        b.name = name;
        b.onClick = new Button.ButtonClickedEvent();
        return b;
    }

    private static void Label(Transform parent, string text, float y, float size, Color color)
    {
        var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        label.transform.SetParent(parent, false);
        label.rectTransform.anchoredPosition = new Vector2(0,y);
        label.rectTransform.sizeDelta = new Vector2(348, size*2.85f);
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.enableAutoSizing = true;
        label.fontSizeMin = size * .7f;
        label.fontSizeMax = size;
        label.text = text;
        label.alignment = TextAlignmentOptions.Center;
        label.fontStyle = FontStyles.Bold;
        label.fontSize = size;
        label.color = color;
        label.raycastTarget = false;
    }
}
