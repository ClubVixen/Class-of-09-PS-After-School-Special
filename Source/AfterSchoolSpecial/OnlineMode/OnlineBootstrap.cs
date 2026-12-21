using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Adds to the game's Options screen (the scene with SettingsManager), at runtime so no scene has
/// to be edited:
/// - WINDOW SIZE and DISPLAY rows in the existing VIDEO tab (<see cref="VideoSettingsRows"/>).
/// - A PROFILE entry in the Options list under CONTROLS / AUDIO / VIDEO (a copy of the VIDEO
///   button). It opens the profile rows (<see cref="ProfileEditor"/>) in place of the list, with
///   SAVE and BACK, like the other tabs.
/// </summary>
public static class OnlineBootstrap
{
	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
	private static void Init()
	{
		SceneManager.sceneLoaded -= OnSceneLoaded;
		ShowdownMenu.Register();
		SceneManager.sceneLoaded += OnSceneLoaded;
		OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
	}

	private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
	{
		SettingsManager settings = Object.FindAnyObjectByType<SettingsManager>();
		if (settings == null || settings.GetComponent<OptionsProfileTab>() != null)
		{
			return;
		}
		VideoSettingsRows.Inject(scene);
		OptionsProfileTab tab = settings.gameObject.AddComponent<OptionsProfileTab>();
		tab.Setup(settings);
	}
}

/// <summary>The PROFILE entry of the Options list and its screen.</summary>
public class OptionsProfileTab : MonoBehaviour
{
	private SettingsManager m_settings;

	private GameObject m_main;

	private Button m_entry;

	private Canvas m_canvas;

	private ProfileEditor m_editor;

	private TextMeshProUGUI m_notice;

	private Button m_back;

	public void Setup(SettingsManager settings)
	{
		m_settings = settings;
		FieldInfo field = typeof(SettingsManager).GetField("m_optionPanels", BindingFlags.Instance | BindingFlags.NonPublic);
		List<GameObject> panels = field != null ? field.GetValue(settings) as List<GameObject> : null;
		if (panels == null || panels.Count == 0 || panels[0] == null)
		{
			Debug.LogWarning("[Online] Options: menu list not found; PROFILE entry not added.");
			return;
		}
		m_main = panels[0];
		Transform video = m_main.transform.Find("VIDEO");
		Transform audio = m_main.transform.Find("AUDIO");
		Transform controls = m_main.transform.Find("CONTROLS");
		if (video == null || audio == null || controls == null)
		{
			Debug.LogWarning("[Online] Options: VIDEO / AUDIO / CONTROLS buttons not found; PROFILE entry not added.");
			return;
		}
		// A copy of VIDEO, so it looks exactly like the other entries.
		GameObject copy = Instantiate(video.gameObject, video.parent);
		copy.name = "PROFILE";
		foreach (TMP_Text t in copy.GetComponentsInChildren<TMP_Text>(includeInactive: true))
		{
			t.text = "PROFILE";
		}
		m_entry = copy.GetComponent<Button>();
		if (m_entry != null)
		{
			m_entry.onClick = new Button.ButtonClickedEvent();
			m_entry.onClick.AddListener(Show);
		}
		// Four entries now: CONTROLS, AUDIO, VIDEO, PROFILE, evenly spaced and a little smaller.
		Transform[] order = { controls, audio, video, copy.transform };
		for (int i = 0; i < order.Length; i++)
		{
			RectTransform rt = (RectTransform)order[i];
			rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, 270f - i * 180f);
			rt.localScale = Vector3.one * 0.85f;
		}
		Button[] buttons = new Button[order.Length];
		for (int i = 0; i < order.Length; i++)
		{
			buttons[i] = order[i].GetComponent<Button>();
		}
		for (int i = 0; i < buttons.Length; i++)
		{
			if (buttons[i] == null)
			{
				continue;
			}
			Navigation nav = buttons[i].navigation;
			nav.mode = Navigation.Mode.Explicit;
			nav.selectOnUp = buttons[(i + buttons.Length - 1) % buttons.Length];
			nav.selectOnDown = buttons[(i + 1) % buttons.Length];
			buttons[i].navigation = nav;
		}
		Build();
	}

	private void Build()
	{
		TMP_FontAsset font = OnlineFonts.Modern(GameSettingsPanel.FindFont());
		m_canvas = BattleUI.Canvas("ProfileTabCanvas", transform, 50, overlay: true);
		Transform root = m_canvas.transform;
		Vector2 box = new Vector2(1200f, 900f);
		Image bg = BattleUI.Image("Box", root, new Vector2(0f, 10f), box, BattleUI.RoundedRect(), new Color(BattleUI.Navy.r, BattleUI.Navy.g, BattleUI.Navy.b, 0.94f), sliced: true);
		bg.raycastTarget = true;
		BattleUI.Image("Frame", root, new Vector2(0f, 10f), box, BattleUI.RoundedRing(), BattleUI.Lilac, sliced: true).raycastTarget = false;
		TextMeshProUGUI title = BattleUI.Text("Title", root, new Vector2(0f, 400f), new Vector2(800f, 70f), "PROFILE", 54f, BattleUI.Gold, font);
		title.richText = false;
		m_editor = ProfileEditor.Build(root, font);
		m_editor.GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, 0f);
		m_notice = BattleUI.Text("Notice", root, new Vector2(0f, -360f), new Vector2(1100f, 30f), "", 20f, new Color(1f, 1f, 1f, 0.55f), font);
		m_notice.richText = false;
		Button save = BattleUI.PillButton("Save", root, new Vector2(-150f, -410f), new Vector2(260f, 64f), "SAVE", 30f, font, out Image saveBg, out TextMeshProUGUI _);
		saveBg.color = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.35f);
		save.onClick.AddListener(Save);
		m_back = BattleUI.PillButton("Back", root, new Vector2(150f, -410f), new Vector2(260f, 64f), "BACK", 30f, font, out Image _, out TextMeshProUGUI _);
		m_back.onClick.AddListener(Back);
		m_editor.NameField.onSubmit.AddListener(_ => Save());
		m_canvas.gameObject.SetActive(false);
	}

	private void Show()
	{
		m_main.SetActive(false);
		m_editor.Load();
		m_notice.text = "Everyone sees your name, icon, record, block colors, and your background in rooms you host.";
		m_canvas.gameObject.SetActive(true);
		if (EventSystem.current != null)
		{
			EventSystem.current.SetSelectedGameObject(null);
		}
	}

	private void Save()
	{
		string error = m_editor.Save(requireName: false);
		m_notice.text = error ?? "Saved.";
		m_notice.color = error != null ? BattleUI.CpuRed : BattleUI.Gold;
	}

	private void Back()
	{
		m_canvas.gameObject.SetActive(false);
		m_settings.GotoSelectionMenu();
		if (EventSystem.current != null && m_entry != null)
		{
			EventSystem.current.SetSelectedGameObject(m_entry.gameObject);
		}
	}

	private void Update()
	{
		if (m_canvas == null || !m_canvas.gameObject.activeSelf)
		{
			return;
		}
		if (m_main != null && m_main.activeSelf)
		{
			// The game's own back action already returned to the list.
			m_canvas.gameObject.SetActive(false);
			return;
		}
		Keyboard kb = Keyboard.current;
		if (kb != null && kb.escapeKey.wasPressedThisFrame && !m_editor.NameField.isFocused)
		{
			Back();
		}
	}
}
