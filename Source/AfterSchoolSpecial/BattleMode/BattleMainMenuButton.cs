using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Adds the Battle Mode entry to the main menu map at runtime, so MainMenu.unity itself does not
/// need editing. It copies the Marathon button (same font, hover animation and sounds), renames
/// it "Battle", points it at MainMenuManager.PressBattle, and puts a placeholder icon under it.
</summary>
public static class BattleMainMenuButton
{
	/// <summary>Label position on the 1920x1080 menu canvas (an empty patch of the map, bottom left).</summary>
	public static Vector2 LabelPosition = new Vector2(-640f, -250f);

	/// <summary>Icon position relative to the label (the buildings sit under their labels).</summary>
	public static Vector2 IconOffset = new Vector2(0f, -150f);

	public static Vector2 IconSize = new Vector2(210f, 210f);

	public const string Label = "Battle";

	public const string Explainer = "PICK ANY FIGHTER AND TAKE ON THE CPU";

	public static void Inject(MainMenuManager menu)
	{
		if (menu == null)
		{
			return;
		}
		Button battle = AddMapButton("Battle", Label, LabelPosition, IconOffset, IconSize, BattleUI.BattleModeIcon(), menu.PressBattle, Explainer);
		if (battle != null)
		{
			WireNavigation(battle);
		}
		// The Character Creator gets its own building too (Assets/CustomCharacters).
		CharacterCreatorMapButton.Inject(menu);
	}

	/// <summary>
	/// Copies the Marathon label into a new map entry: same font, hover animation and sounds, a
	/// placeholder icon under it, and an explainer line. Returns null if it already exists or the
	/// template is missing.
	/// </summary>
	public static Button AddMapButton(string name, string label, Vector2 position, Vector2 iconOffset, Vector2 iconSize, Sprite icon, UnityAction onClick, string explainer)
	{
		Button template = FindButtonByMethod("PressMarathon");
		if (template == null)
		{
			Debug.LogWarning("[BattleMode] Could not find the Marathon button to copy, so the " + label + " button was not added.");
			return null;
		}
		if (template.transform.parent != null && template.transform.parent.Find(name) != null)
		{
			return null;
		}
		GameObject clone = Object.Instantiate(template.gameObject, template.transform.parent);
		clone.name = name;
		RectTransform rt = (RectTransform)clone.transform;
		rt.anchoredPosition = position;
		// The copied particle handler would light up the Marathon stadium; the new spot has none.
		MenuButtonParticleHandler particles = clone.GetComponent<MenuButtonParticleHandler>();
		if (particles != null)
		{
			Object.Destroy(particles);
		}
		Button button = clone.GetComponent<Button>();
		for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
		{
			if (button.onClick.GetPersistentMethodName(i) == "PressMarathon")
			{
				button.onClick.SetPersistentListenerState(i, UnityEventCallState.Off);
			}
		}
		button.onClick.AddListener(onClick);
		foreach (TMP_Text text in clone.GetComponentsInChildren<TMP_Text>(includeInactive: true))
		{
			text.text = label;
		}
		AddIcon(rt, name + "Icon", icon, iconOffset, iconSize);
		MainMenuExplainer explainerUi = Object.FindFirstObjectByType<MainMenuExplainer>();
		if (explainerUi != null && !string.IsNullOrEmpty(explainer))
		{
			explainerUi.AddEntry(button, explainer);
		}
		return button;
	}

	private static void AddIcon(RectTransform label, string name, Sprite icon, Vector2 offset, Vector2 size)
	{
		GameObject go = new GameObject(name, typeof(RectTransform));
		go.layer = label.gameObject.layer;
		RectTransform rt = (RectTransform)go.transform;
		rt.SetParent(label, worldPositionStays: false);
		rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
		rt.anchoredPosition = offset;
		rt.sizeDelta = size;
		// Undo any scale on the label so the icon keeps its size.
		Vector3 s = label.localScale;
		rt.localScale = new Vector3(s.x != 0f ? 1f / s.x : 1f, s.y != 0f ? 1f / s.y : 1f, 1f);
		rt.SetAsFirstSibling();
		Image img = go.AddComponent<Image>();
		img.sprite = icon;
		img.preserveAspect = true;
		// Clicking or hovering the icon counts as the button (events bubble up to it).
		img.raycastTarget = true;
	}

	private static void WireNavigation(Button battle)
	{
		Button options = FindButtonByMethod("PressOptions");
		Button about = FindButtonByMethod("PressAbout");
		Navigation nav = battle.navigation;
		nav.mode = Navigation.Mode.Explicit;
		nav.selectOnUp = about;
		nav.selectOnRight = options;
		nav.selectOnDown = null;
		nav.selectOnLeft = null;
		battle.navigation = nav;
		if (options != null)
		{
			Navigation o = options.navigation;
			if (o.mode == Navigation.Mode.Explicit)
			{
				o.selectOnLeft = battle;
				options.navigation = o;
			}
		}
		if (about != null)
		{
			Navigation a = about.navigation;
			if (a.mode == Navigation.Mode.Explicit)
			{
				a.selectOnDown = battle;
				about.navigation = a;
			}
		}
	}

	public static Button FindButtonByMethod(string method)
	{
		foreach (Button b in Object.FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
		{
			for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
			{
				if (b.onClick.GetPersistentMethodName(i) == method)
				{
					return b;
				}
			}
		}
		return null;
	}
}
