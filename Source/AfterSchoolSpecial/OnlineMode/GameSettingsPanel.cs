using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The PROFILE overlay (name, record, icon, play background, block colors, chat bubbles; see
/// ProfileEditor). Built in code and kept across scenes. Options has the same rows as a PROFILE
/// entry in its list (OnlineBootstrap); this overlay is for the online screens: EDIT PROFILE on
/// the room list and in the CPU room, and automatically when you pick Online without a name yet
/// (multiplayer only loads once a valid name is saved).
/// </summary>
public class GameSettingsPanel : MonoBehaviour
{
	public const string BubblesPref = "ChatBubbles";

	private static GameSettingsPanel s_instance;

	private TMP_FontAsset m_font;

	private Canvas m_canvas;

	private ProfileEditor m_editor;

	private TextMeshProUGUI m_notice;

	private bool m_requireName;

	private Action m_onDone;

	private Action m_onCancel;

	private bool m_suppressing;

	private bool m_previousSuppress;

	private GameObject m_previousSelected;

	public static bool IsOpen => s_instance != null && s_instance.m_canvas != null && s_instance.m_canvas.gameObject.activeSelf;

	public static bool BubblesOn => PlayerPrefs.GetInt(BubblesPref, 1) == 1;

	/// <summary>
	/// Shows the panel. With requireName, Save only closes once a valid name is set, then calls
	/// onDone; closing without one calls onCancel.
	/// </summary>
	public static void Open(bool requireName = false, Action onDone = null, Action onCancel = null)
	{
		if (s_instance == null)
		{
			GameObject go = new GameObject("GameSettingsPanel");
			DontDestroyOnLoad(go);
			s_instance = go.AddComponent<GameSettingsPanel>();
		}
		s_instance.Show(requireName, onDone, onCancel);
	}

	/// <summary>Opens the panel first if no valid name is saved; otherwise runs onReady straight away.</summary>
	public static void RequireName(Action onReady, Action onCancel = null)
	{
		if (OnlineIdentity.IsValidName(OnlineIdentity.Name, out string _))
		{
			onReady?.Invoke();
			return;
		}
		Open(requireName: true, onReady, onCancel);
	}

	/// <summary>Font of the first text on screen, so the panel matches whatever menu it opens over.</summary>
	public static TMP_FontAsset FindFont()
	{
		foreach (TMP_Text t in FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
		{
			if (t.font != null && t.gameObject.activeInHierarchy && t.GetComponentInParent<GameSettingsPanel>() == null && t.GetComponentInParent<ProfileEditor>() == null)
			{
				return t.font;
			}
		}
		return TMP_Settings.defaultFontAsset;
	}

	private void Show(bool requireName, Action onDone, Action onCancel)
	{
		if (m_canvas == null)
		{
			m_font = OnlineFonts.Modern(FindFont());
			Build();
		}
		m_requireName = requireName;
		m_onDone = onDone;
		m_onCancel = onCancel;
		m_editor.Load();
		m_notice.text = requireName ? "Pick an online name to play online. Others see it in rooms and chat." : "";
		m_notice.color = BattleUI.Gold;
		BattleUI.EnsureEventSystem(transform, allowActiveScene: true);
		m_previousSelected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
		m_canvas.gameObject.SetActive(true);
		Hold(true);
		if (requireName || m_editor.NameField.text.Length == 0)
		{
			m_editor.NameField.ActivateInputField();
		}
	}

	private void Close(bool saved)
	{
		m_canvas.gameObject.SetActive(false);
		Hold(false);
		if (EventSystem.current != null && m_previousSelected != null)
		{
			EventSystem.current.SetSelectedGameObject(m_previousSelected);
		}
		Action done = m_onDone;
		Action cancel = m_onCancel;
		m_onDone = null;
		m_onCancel = null;
		if (saved)
		{
			done?.Invoke();
		}
		else
		{
			cancel?.Invoke();
		}
	}

	private void Update()
	{
		if (!IsOpen)
		{
			return;
		}
		Keyboard kb = Keyboard.current;
		if (kb != null && kb.escapeKey.wasPressedThisFrame && !m_editor.NameField.isFocused)
		{
			Close(saved: false);
		}
	}

	private void OnDestroy()
	{
		Hold(false);
		if (s_instance == this)
		{
			s_instance = null;
		}
	}

	/// <summary>The game ignores its own controls while the panel is open (letters would move menus).</summary>
	private void Hold(bool on)
	{
		PersistentInputReader reader = PersistentInputReader.Instance;
		if (on && !m_suppressing && reader != null)
		{
			m_previousSuppress = reader.IsSupressing;
			reader.SetSupressAllEvents(shouldSupressEvents: true);
			m_suppressing = true;
		}
		else if (!on && m_suppressing)
		{
			m_suppressing = false;
			if (reader != null)
			{
				reader.SetSupressAllEvents(m_previousSuppress);
			}
		}
	}

	private void Save()
	{
		string error = m_editor.Save(m_requireName);
		if (error != null)
		{
			m_notice.text = error;
			m_notice.color = BattleUI.CpuRed;
			return;
		}
		Close(saved: true);
	}

	private void Build()
	{
		m_canvas = BattleUI.Canvas("SettingsCanvas", transform, 400, overlay: true);
		Transform root = m_canvas.transform;
		Image dim = BattleUI.Image("Dim", root, Vector2.zero, new Vector2(4000f, 3000f), null, new Color(0f, 0f, 0f, 0.7f));
		dim.raycastTarget = true;
		Vector2 box = new Vector2(1200f, 1000f);
		BattleUI.Image("Box", root, Vector2.zero, box, BattleUI.RoundedRect(), BattleUI.Navy, sliced: true);
		BattleUI.Image("Frame", root, Vector2.zero, box, BattleUI.RoundedRing(), BattleUI.Lilac, sliced: true);
		TextMeshProUGUI title = BattleUI.Text("Title", root, new Vector2(0f, 438f), new Vector2(800f, 70f), "PROFILE", 56f, BattleUI.Gold, m_font);
		title.richText = false;
		m_notice = BattleUI.Text("Notice", root, new Vector2(0f, 385f), new Vector2(1060f, 34f), "", 22f, BattleUI.Gold, m_font);
		m_notice.richText = false;
		m_editor = ProfileEditor.Build(root, m_font);
		m_editor.GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, 30f);
		TextMeshProUGUI hint = BattleUI.Text("Hint", root, new Vector2(0f, -352f), new Vector2(1060f, 30f), "Everyone sees your name, icon, record, block colors, and your background in rooms you host.", 19f, new Color(1f, 1f, 1f, 0.5f), m_font);
		hint.richText = false;
		Button save = BattleUI.PillButton("Save", root, new Vector2(-150f, -425f), new Vector2(260f, 70f), "SAVE", 32f, m_font, out Image saveBg, out TextMeshProUGUI _);
		saveBg.color = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.35f);
		save.onClick.AddListener(Save);
		Button cancel = BattleUI.PillButton("Cancel", root, new Vector2(150f, -425f), new Vector2(260f, 70f), "CANCEL", 32f, m_font, out Image _, out TextMeshProUGUI _);
		cancel.onClick.AddListener(() => Close(saved: false));
		m_editor.NameField.onSubmit.AddListener(_ => Save());
		m_canvas.gameObject.SetActive(false);
	}
}
