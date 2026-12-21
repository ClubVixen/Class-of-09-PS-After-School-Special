using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Window size and display mode rows added to the Options screen's VIDEO tab.</summary>
public class VideoSettingsRows : MonoBehaviour
{
	private TextMeshProUGUI m_sizeValue;

	private TextMeshProUGUI m_modeValue;

	private TextMeshProUGUI m_lightsValue;

	private Toggle m_fsToggle;

	private int m_size;

	private int m_mode;

	private float m_followAfter;

	public static void Inject(Scene scene)
	{
		Transform panel = FindInScene(scene, "Graphics Panel");
		if (panel == null || panel.Find("WindowRows") != null)
		{
			return;
		}
		// Copy the look of the existing "Fullscreen" label.
		Transform fs = FindChild(panel, "Fs Toggle");
		TMP_Text template = fs != null ? fs.GetComponentInChildren<TMP_Text>(includeInactive: true) : null;
		RectTransform rows = BattleUI.Rect("WindowRows", panel, new Vector2(0f, -180f), new Vector2(800f, 200f));
		VideoSettingsRows view = rows.gameObject.AddComponent<VideoSettingsRows>();
		view.m_fsToggle = fs != null ? fs.GetComponentInChildren<Toggle>(includeInactive: true) : null;
		view.Build(rows, template);
	}

	private void Build(RectTransform root, TMP_Text template)
	{
		TMP_FontAsset font = template != null ? template.font : GameSettingsPanel.FindFont();
		float size = template != null ? Mathf.Min(template.fontSize, 46f) : 40f;
		Color color = template != null ? template.color : Color.white;
		m_sizeValue = Row(root, new Vector2(0f, 45f), "Window size", font, size, color, StepSize);
		m_modeValue = Row(root, new Vector2(0f, -55f), "Display", font, size, color, StepMode);
		m_lightsValue = Row(root, new Vector2(0f, -155f), "Chain lights", font, size, color, _ =>
		{
			PlayerPrefs.SetInt("LIGHTS", PlayerPrefs.GetInt("LIGHTS", 1) > 0 ? 0 : 1);
			PlayerPrefs.Save();
			Refresh();
		});
		m_size = DisplaySettings.SavedSizeIndex;
		m_mode = DisplaySettings.SavedMode;
		Refresh();
	}

	private TextMeshProUGUI Row(RectTransform root, Vector2 pos, string label, TMP_FontAsset font, float fontSize, Color color, System.Action<int> step)
	{
		TextMeshProUGUI name = BattleUI.Text("Label", root, pos + new Vector2(-200f, 0f), new Vector2(380f, 80f), label, fontSize, color, font, TextAlignmentOptions.Left);
		name.richText = false;
		Button left = BattleUI.PillButton("Prev", root, pos + new Vector2(80f, 0f), new Vector2(60f, 60f), "<", fontSize * 0.8f, font, out Image _, out TextMeshProUGUI _);
		left.onClick.AddListener(() => step(-1));
		Button right = BattleUI.PillButton("Next", root, pos + new Vector2(380f, 0f), new Vector2(60f, 60f), ">", fontSize * 0.8f, font, out Image _, out TextMeshProUGUI _);
		right.onClick.AddListener(() => step(1));
		TextMeshProUGUI value = BattleUI.Text("Value", root, pos + new Vector2(230f, 0f), new Vector2(240f, 70f), "", fontSize * 0.7f, color, font);
		value.richText = false;
		value.enableAutoSizing = true;
		value.fontSizeMin = 14f;
		value.fontSizeMax = fontSize * 0.7f;
		return value;
	}

	private void StepSize(int delta)
	{
		int next = m_size;
		for (int i = 0; i < DisplaySettings.Sizes.Length; i++)
		{
			next = (next + delta + DisplaySettings.Sizes.Length) % DisplaySettings.Sizes.Length;
			if (DisplaySettings.Fits(next))
			{
				break;
			}
		}
		m_size = next;
		if (m_mode == 1)
		{
			// Borderless always fills the screen; picking a size means a window.
			m_mode = 0;
		}
		Apply();
	}

	private void StepMode(int delta)
	{
		m_mode = (m_mode + delta + 3) % 3;
		Apply();
	}

	private void Apply()
	{
		DisplaySettings.Apply(m_size, m_mode);
		// The window changes over the next frames; don't read it back until then.
		m_followAfter = Time.unscaledTime + 1.5f;
		Refresh();
	}

	private void Update()
	{
		// The Fullscreen toggle above changes the mode too; follow it.
		int actual = Screen.fullScreenMode == FullScreenMode.Windowed ? 0 : (Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen ? 2 : 1);
		if (actual != m_mode && Time.unscaledTime > m_followAfter && Time.frameCount % 15 == 0)
		{
			m_mode = actual;
			Refresh();
		}
	}

	private void Refresh()
	{
		m_sizeValue.text = m_mode == 1 ? "FITS SCREEN" : DisplaySettings.SizeLabel(m_size);
		m_modeValue.text = DisplaySettings.ModeNames[m_mode];
		m_lightsValue.text = PlayerPrefs.GetInt("LIGHTS", 1) > 0 ? "ON" : "OFF";
		if (m_fsToggle != null)
		{
			m_fsToggle.SetIsOnWithoutNotify(m_mode != 0);
		}
	}

	private static Transform FindInScene(Scene scene, string name)
	{
		foreach (GameObject root in scene.GetRootGameObjects())
		{
			Transform t = FindChild(root.transform, name);
			if (t != null)
			{
				return t;
			}
		}
		return null;
	}

	private static Transform FindChild(Transform parent, string name)
	{
		if (parent.name == name)
		{
			return parent;
		}
		foreach (Transform child in parent)
		{
			Transform t = FindChild(child, name);
			if (t != null)
			{
				return t;
			}
		}
		return null;
	}
}
