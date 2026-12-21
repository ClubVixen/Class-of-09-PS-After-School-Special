using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// The PROFILE screen's rows, built in code: online name, record, icon, play background, block
/// colors and chat bubbles. Labels sit in a left column and every control is centered in one
/// right column of the same width, so the rows line up.
///
/// Used in two places: the Options menu's PROFILE entry (OnlineBootstrap) and the overlay that
/// opens from the online room list or before online play (GameSettingsPanel).
/// Nothing is stored until <see cref="Save"/>.
/// </summary>
public class ProfileEditor : MonoBehaviour
{
	public const float LabelX = -350f;

	public const float LabelWidth = 340f;

	public const float ControlX = 190f;

	public const float ControlWidth = 640f;

	private TMP_FontAsset m_font;

	private TMP_InputField m_name;

	private TextMeshProUGUI m_record;

	private Carousel m_icons;

	private Carousel m_backgrounds;

	private Carousel m_blocks;

	private bool m_bubbles;

	private Image m_switchTrack;

	private RectTransform m_switchKnob;

	private TextMeshProUGUI m_switchLabel;

	private bool m_holding;

	private bool m_previousSuppress;

	public TMP_InputField NameField => m_name;

	/// <summary>Builds the rows into parent, centered on its middle (about 1120 x 640).</summary>
	public static ProfileEditor Build(Transform parent, TMP_FontAsset font)
	{
		RectTransform root = BattleUI.Rect("ProfileEditor", parent, Vector2.zero, new Vector2(1120f, 640f));
		ProfileEditor editor = root.gameObject.AddComponent<ProfileEditor>();
		editor.m_font = font;
		editor.BuildRows(root);
		editor.Load();
		return editor;
	}

	/// <summary>Shows the saved values.</summary>
	public void Load()
	{
		m_name.text = OnlineIdentity.Name;
		m_record.text = OnlineIdentity.RecordText;
		// Icon index 0 is "no icon".
		m_icons.Select(PlayerLooks.IndexOf(PlayerLooks.Icons, OnlineIdentity.Icon) + 1);
		m_backgrounds.Select(Mathf.Max(0, PlayerLooks.IndexOf(PlayerLooks.Backgrounds, PlayerLooks.BackgroundId)));
		m_blocks.Select(PlayerLooks.BlockSchemeIndex);
		m_bubbles = GameSettingsPanel.BubblesOn;
		RefreshSwitch();
	}

	/// <summary>Stores everything. Returns an error to show instead when the name isn't valid.</summary>
	public string Save(bool requireName)
	{
		string name = m_name.text.Trim();
		bool nameOk = OnlineIdentity.IsValidName(name, out string error);
		if (!nameOk && (requireName || name.Length > 0))
		{
			m_name.ActivateInputField();
			return error;
		}
		if (nameOk && name != OnlineIdentity.Name)
		{
			OnlineIdentity.Name = name;
		}
		PlayerPrefs.SetInt(GameSettingsPanel.BubblesPref, m_bubbles ? 1 : 0);
		List<PlayerLooks.Entry> icons = PlayerLooks.Icons;
		int icon = m_icons.Selected - 1;
		string iconId = icon >= 0 && icon < icons.Count ? icons[icon].Id : "";
		List<PlayerLooks.Entry> bgs = PlayerLooks.Backgrounds;
		string bgId = m_backgrounds.Selected >= 0 && m_backgrounds.Selected < bgs.Count ? bgs[m_backgrounds.Selected].Id : "";
		PlayerLooks.Save(iconId, bgId, m_blocks.Selected);
		return null;
	}

	private void Update()
	{
		// While the name is being typed, the game must not react to letters.
		bool typing = m_name != null && m_name.isFocused;
		PersistentInputReader reader = PersistentInputReader.Instance;
		if (typing && !m_holding && reader != null)
		{
			m_previousSuppress = reader.IsSupressing;
			reader.SetSupressAllEvents(shouldSupressEvents: true);
			m_holding = true;
		}
		else if (!typing && m_holding)
		{
			m_holding = false;
			if (reader != null)
			{
				reader.SetSupressAllEvents(m_previousSuppress);
			}
		}
	}

	private void OnDisable()
	{
		if (m_holding)
		{
			m_holding = false;
			PersistentInputReader.Instance?.SetSupressAllEvents(m_previousSuppress);
		}
	}

	// ------------------------------------------------------------------ rows

	private void BuildRows(Transform root)
	{
		Row(root, 270f, "ONLINE NAME");
		m_name = InputField(root, new Vector2(ControlX, 270f), new Vector2(ControlWidth, 64f), "3 to 16 letters or numbers", 16);

		Row(root, 195f, "ONLINE RECORD");
		m_record = Label(root, new Vector2(ControlX, 195f), new Vector2(ControlWidth, 44f), "", 28f, Color.white, TextAlignmentOptions.Center);

		Row(root, 100f, "ICON");
		m_icons = new Carousel(this, root, new Vector2(ControlX, 100f), 5, new Vector2(112f, 112f), new Vector2(82f, 82f), 120f,
			() => PlayerLooks.Icons.Count + 1, MakeIconSlot, FillIconSlot);

		Row(root, -60f, "PLAY BACKGROUND");
		m_backgrounds = new Carousel(this, root, new Vector2(ControlX, -60f), 3, new Vector2(208f, 117f), new Vector2(136f, 77f), 190f,
			() => PlayerLooks.Backgrounds.Count, MakeBackgroundSlot, FillBackgroundSlot);

		Row(root, -200f, "BLOCK COLORS");
		m_blocks = new Carousel(this, root, new Vector2(ControlX, -200f), 3, new Vector2(210f, 64f), new Vector2(130f, 44f), 210f,
			() => PlayerLooks.Schemes.Length, MakeBlocksSlot, FillBlocksSlot);

		Row(root, -310f, "CHAT BUBBLES");
		BuildSwitch(root, new Vector2(ControlX, -310f));
	}

	private void Row(Transform root, float y, string label)
	{
		Label(root, new Vector2(LabelX, y), new Vector2(LabelWidth, 50f), label, 28f, BattleUI.Lilac, TextAlignmentOptions.Left);
	}

	// Icon slots: the picture in a rounded frame.
	private static void MakeIconSlot(Carousel.Slot slot)
	{
		slot.Art = PlayerLooks.IconView("Icon", slot.Root, Vector2.zero, slot.Root.sizeDelta.x);
	}

	private static string FillIconSlot(Carousel.Slot slot, int index)
	{
		List<PlayerLooks.Entry> icons = PlayerLooks.Icons;
		PlayerLooks.Entry e = index >= 1 && index - 1 < icons.Count ? icons[index - 1] : null;
		PlayerLooks.SetIconSprite(slot.Art, e != null ? e.Sprite : null);
		return e != null ? e.Label : "NO ICON";
	}

	// Background slots: a 16:9 thumbnail.
	private void MakeBackgroundSlot(Carousel.Slot slot)
	{
		Vector2 size = slot.Root.sizeDelta;
		Image frame = BattleUI.Image("Frame", slot.Root, Vector2.zero, size, BattleUI.RoundedRect(10), new Color(0.05f, 0.04f, 0.14f, 1f), sliced: true);
		frame.raycastTarget = false;
		RectTransform mask = BattleUI.Stretch("Mask", frame.transform, 3f);
		mask.gameObject.AddComponent<RectMask2D>();
		slot.Art = BattleUI.Image("Art", mask, Vector2.zero, size, null, Color.white);
		slot.Art.raycastTarget = false;
		RectTransform rt = slot.Art.rectTransform;
		rt.anchorMin = Vector2.zero;
		rt.anchorMax = Vector2.one;
		rt.sizeDelta = Vector2.zero;
		slot.Text = BattleUI.Text("Default", frame.transform, Vector2.zero, size, "", 20f, new Color(1f, 1f, 1f, 0.7f), m_font);
		slot.Text.richText = false;
		BattleUI.Image("Ring", frame.transform, Vector2.zero, size, BattleUI.RoundedRing(10, 3), BattleUI.Lilac, sliced: true).raycastTarget = false;
	}

	private static string FillBackgroundSlot(Carousel.Slot slot, int index)
	{
		List<PlayerLooks.Entry> bgs = PlayerLooks.Backgrounds;
		PlayerLooks.Entry e = index >= 0 && index < bgs.Count ? bgs[index] : null;
		Sprite sprite = e != null ? e.Sprite : null;
		slot.Art.sprite = sprite;
		slot.Art.color = sprite != null ? Color.white : new Color(0.25f, 0.22f, 0.45f, 1f);
		slot.Text.text = sprite != null ? "" : "GAME'S OWN";
		return e != null ? e.Label : "";
	}

	// Block color slots: five swatches in a chip.
	private static void MakeBlocksSlot(Carousel.Slot slot)
	{
		Vector2 size = slot.Root.sizeDelta;
		Image chip = BattleUI.Image("Chip", slot.Root, Vector2.zero, size, BattleUI.RoundedRect(12), new Color(0.05f, 0.04f, 0.14f, 1f), sliced: true);
		chip.raycastTarget = false;
		slot.Swatches = new Image[5];
		float cell = (size.x - 16f) / 5f;
		for (int i = 0; i < 5; i++)
		{
			slot.Swatches[i] = BattleUI.Image("Swatch" + i, chip.transform, new Vector2(-size.x / 2f + 8f + cell * (i + 0.5f), 0f), new Vector2(cell - 6f, size.y - 16f), BattleUI.RoundedRect(8), Color.white, sliced: true);
			slot.Swatches[i].raycastTarget = false;
		}
		BattleUI.Image("Ring", chip.transform, Vector2.zero, size, BattleUI.RoundedRing(12, 3), BattleUI.Lilac, sliced: true).raycastTarget = false;
	}

	private static string FillBlocksSlot(Carousel.Slot slot, int index)
	{
		PlayerLooks.BlockScheme scheme = PlayerLooks.Schemes[Mathf.Clamp(index, 0, PlayerLooks.Schemes.Length - 1)];
		for (int i = 0; i < slot.Swatches.Length; i++)
		{
			slot.Swatches[i].color = scheme.Swatches[i];
		}
		return scheme.Name;
	}

	// Chat bubbles: an on/off switch.
	private void BuildSwitch(Transform root, Vector2 pos)
	{
		Vector2 size = new Vector2(120f, 56f);
		m_switchTrack = BattleUI.Image("Switch", root, pos + new Vector2(-50f, 0f), size, BattleUI.RoundedRect(28), Color.white, sliced: true);
		m_switchTrack.raycastTarget = true;
		Button button = m_switchTrack.gameObject.AddComponent<Button>();
		button.targetGraphic = m_switchTrack;
		Navigation nav = button.navigation;
		nav.mode = Navigation.Mode.None;
		button.navigation = nav;
		button.onClick.AddListener(() =>
		{
			m_bubbles = !m_bubbles;
			RefreshSwitch();
		});
		m_switchKnob = BattleUI.Image("Knob", m_switchTrack.transform, Vector2.zero, new Vector2(44f, 44f), BattleUI.Circle(), Color.white).rectTransform;
		m_switchLabel = Label(root, pos + new Vector2(60f, 0f), new Vector2(100f, 50f), "", 28f, Color.white, TextAlignmentOptions.Left);
	}

	private void RefreshSwitch()
	{
		m_switchTrack.color = m_bubbles ? new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.85f) : new Color(1f, 1f, 1f, 0.18f);
		m_switchKnob.anchoredPosition = new Vector2(m_bubbles ? 32f : -32f, 0f);
		m_switchLabel.text = m_bubbles ? "ON" : "OFF";
	}

	// ------------------------------------------------------------------ helpers

	private TextMeshProUGUI Label(Transform parent, Vector2 pos, Vector2 size, string text, float fontSize, Color color, TextAlignmentOptions align)
	{
		TextMeshProUGUI label = BattleUI.Text("Label", parent, pos, size, text, fontSize, color, m_font, align);
		label.richText = false;
		return label;
	}

	private TMP_InputField InputField(Transform parent, Vector2 pos, Vector2 size, string placeholder, int charLimit)
	{
		Image bg = BattleUI.Image("NameField", parent, pos, size, BattleUI.RoundedRect(), new Color(1f, 1f, 1f, 0.12f), sliced: true);
		bg.raycastTarget = true;
		RectTransform area = BattleUI.Stretch("TextArea", bg.transform);
		area.offsetMin = new Vector2(22f, 6f);
		area.offsetMax = new Vector2(-22f, -6f);
		area.gameObject.AddComponent<RectMask2D>();
		TextMeshProUGUI hint = Label(area, Vector2.zero, Vector2.zero, placeholder, 26f, new Color(1f, 1f, 1f, 0.4f), TextAlignmentOptions.Left);
		Fill(hint.rectTransform);
		hint.fontStyle = FontStyles.Italic;
		TextMeshProUGUI text = Label(area, Vector2.zero, Vector2.zero, "", 30f, Color.white, TextAlignmentOptions.Left);
		Fill(text.rectTransform);
		bg.gameObject.SetActive(false);
		TMP_InputField field = bg.gameObject.AddComponent<TMP_InputField>();
		field.textViewport = area;
		field.textComponent = text;
		field.placeholder = hint;
		field.targetGraphic = bg;
		field.characterLimit = charLimit;
		field.richText = false;
		field.lineType = TMP_InputField.LineType.SingleLine;
		if (m_font != null)
		{
			field.fontAsset = m_font;
		}
		bg.gameObject.SetActive(true);
		return field;
	}

	private static void Fill(RectTransform rt)
	{
		rt.anchorMin = Vector2.zero;
		rt.anchorMax = Vector2.one;
		rt.offsetMin = Vector2.zero;
		rt.offsetMax = Vector2.zero;
	}

	/// <summary>
	/// A row of choices with the picked one large in the middle, its neighbours smaller and dimmer
	/// on both sides, round arrow buttons at the ends and the picked one's name underneath.
	/// Click a neighbour, an arrow, or scroll the mouse wheel over it to move. Wraps around.
	/// </summary>
	public class Carousel
	{
		public class Slot
		{
			public RectTransform Root;

			public Image Art;

			public TextMeshProUGUI Text;

			public Image[] Swatches;

			public CanvasGroup Group;

			public int Offset;
		}

		private readonly Func<int> m_count;

		private readonly Func<Slot, int, string> m_fill;

		private readonly List<Slot> m_slots = new List<Slot>();

		private readonly TextMeshProUGUI m_caption;

		public int Selected { get; private set; }

		public Carousel(ProfileEditor owner, Transform parent, Vector2 center, int visible, Vector2 bigSize, Vector2 smallSize, float spacing, Func<int> count, Action<Slot> make, Func<Slot, int, string> fill)
		{
			m_count = count;
			m_fill = fill;
			// The slots are centered on the row; the caption hangs below.
			RectTransform area = BattleUI.Rect("Carousel", parent, center, new Vector2(ControlWidth, bigSize.y + 20f));
			// Mouse wheel anywhere over the row.
			Image hit = area.gameObject.AddComponent<Image>();
			hit.color = new Color(0f, 0f, 0f, 0f);
			hit.raycastTarget = true;
			EventTrigger trigger = area.gameObject.AddComponent<EventTrigger>();
			EventTrigger.Entry scroll = new EventTrigger.Entry { eventID = EventTriggerType.Scroll };
			scroll.callback.AddListener(data =>
			{
				PointerEventData p = data as PointerEventData;
				if (p != null && Mathf.Abs(p.scrollDelta.y) > 0.01f)
				{
					Step(p.scrollDelta.y > 0f ? -1 : 1);
				}
			});
			trigger.triggers.Add(scroll);
			int half = visible / 2;
			// Outer slots first so the middle one draws on top.
			for (int d = half; d >= 0; d--)
			{
				foreach (int offset in d == 0 ? new[] { 0 } : new[] { -d, d })
				{
					float t = half == 0 ? 0f : (float)Mathf.Abs(offset) / half;
					Vector2 size = Vector2.Lerp(bigSize, smallSize, Mathf.Pow(t, 0.6f));
					if (Mathf.Abs(offset) > 1)
					{
						size *= 0.8f;
					}
					float x = offset == 0 ? 0f : Mathf.Sign(offset) * (spacing * 0.5f + (Mathf.Abs(offset) - 0.5f) * spacing * 0.78f);
					RectTransform root = BattleUI.Rect("Slot" + offset, area, new Vector2(x, 0f), size);
					Slot slot = new Slot { Root = root, Offset = offset };
					slot.Group = root.gameObject.AddComponent<CanvasGroup>();
					slot.Group.alpha = offset == 0 ? 1f : (Mathf.Abs(offset) == 1 ? 0.6f : 0.35f);
					make(slot);
					if (offset == 0)
					{
						Image glow = BattleUI.Image("Selected", root, Vector2.zero, size + new Vector2(12f, 12f), BattleUI.RoundedRing(18, 5), BattleUI.Gold, sliced: true);
						glow.raycastTarget = false;
					}
					else
					{
						Image click = root.gameObject.AddComponent<Image>();
						click.color = new Color(0f, 0f, 0f, 0f);
						Button b = root.gameObject.AddComponent<Button>();
						b.targetGraphic = click;
						Navigation nav = b.navigation;
						nav.mode = Navigation.Mode.None;
						b.navigation = nav;
						int step = offset;
						b.onClick.AddListener(() => Step(step));
					}
					m_slots.Add(slot);
				}
			}
			Arrow(area, new Vector2(-ControlWidth / 2f + 28f, 0f), -1);
			Arrow(area, new Vector2(ControlWidth / 2f - 28f, 0f), 1);
			m_caption = BattleUI.Text("Caption", area, new Vector2(0f, -bigSize.y / 2f - 22f), new Vector2(ControlWidth - 140f, 30f), "", 20f, Color.white, owner.m_font);
			m_caption.richText = false;
			m_caption.overflowMode = TextOverflowModes.Ellipsis;
		}

		private void Arrow(Transform area, Vector2 pos, int dir)
		{
			Image circle = BattleUI.Image(dir < 0 ? "Prev" : "Next", area, pos, new Vector2(52f, 52f), BattleUI.Circle(), new Color(1f, 1f, 1f, 0.14f));
			circle.raycastTarget = true;
			Button b = circle.gameObject.AddComponent<Button>();
			b.targetGraphic = circle;
			ColorBlock colors = b.colors;
			colors.highlightedColor = BattleUI.Gold;
			colors.selectedColor = new Color(1f, 1f, 1f, 1f);
			colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
			b.colors = colors;
			Navigation nav = b.navigation;
			nav.mode = Navigation.Mode.None;
			b.navigation = nav;
			b.onClick.AddListener(() => Step(dir));
			Image chevron = BattleUI.Image("Chevron", circle.transform, new Vector2(dir * 2f, 0f), new Vector2(20f, 22f), BattleUI.Triangle(), Color.white);
			chevron.raycastTarget = false;
			if (dir < 0)
			{
				chevron.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 180f);
			}
		}

		public void Step(int delta)
		{
			int n = Mathf.Max(1, m_count());
			Select(((Selected + delta) % n + n) % n);
		}

		public void Select(int index)
		{
			int n = Mathf.Max(1, m_count());
			Selected = Mathf.Clamp(index, 0, n - 1);
			int half = 0;
			foreach (Slot s in m_slots)
			{
				half = Mathf.Max(half, Mathf.Abs(s.Offset));
			}
			foreach (Slot s in m_slots)
			{
				// With fewer choices than slots, don't show the same one twice.
				bool show = n > 1 ? Mathf.Abs(s.Offset) <= (n - 1) / 2 + ((n - 1) % 2 == 1 && s.Offset > 0 ? 1 : 0) : s.Offset == 0;
				s.Root.gameObject.SetActive(show);
				if (!show)
				{
					continue;
				}
				string label = m_fill(s, ((Selected + s.Offset) % n + n) % n);
				if (s.Offset == 0)
				{
					m_caption.text = label;
				}
			}
		}
	}
}
