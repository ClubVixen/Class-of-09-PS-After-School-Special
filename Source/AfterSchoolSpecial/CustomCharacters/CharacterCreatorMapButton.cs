using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Puts the Character Creator on the main menu map as its own building (top right, above
/// Multiplayer). Added at runtime by BattleMainMenuButton.Inject, so MainMenu.unity is not edited.
///
/// The icon is a placeholder: replace Assets/CustomCharacters/Resources/CharacterCreatorIcon.png
/// (keep the name) to change it, or move the label with LabelPosition.
/// </summary>
public static class CharacterCreatorMapButton
{
	/// <summary>Label position on the 1920x1080 menu canvas (empty fields right of the Main Campaign arena).</summary>
	public static Vector2 LabelPosition = new Vector2(690f, 455f);

	public static Vector2 IconOffset = new Vector2(0f, -125f);

	public static Vector2 IconSize = new Vector2(150f, 150f);

	public const string Label = "Creator";

	public const string Explainer = "MAKE YOUR OWN FIGHTERS FOR BATTLE MODE";

	public static void Inject(MainMenuManager menu)
	{
		Button creator = BattleMainMenuButton.AddMapButton("Creator", Label, LabelPosition, IconOffset, IconSize, Icon(), Open, Explainer);
		if (creator == null)
		{
			return;
		}
		Button multiplayer = BattleMainMenuButton.FindButtonByMethod("PressMultiplayer");
		Button campaign = BattleMainMenuButton.FindButtonByMethod("PressCampaign");
		Navigation nav = creator.navigation;
		nav.mode = Navigation.Mode.Explicit;
		nav.selectOnDown = multiplayer;
		nav.selectOnLeft = campaign;
		nav.selectOnUp = null;
		nav.selectOnRight = null;
		creator.navigation = nav;
		if (multiplayer != null && multiplayer.navigation.mode == Navigation.Mode.Explicit)
		{
			Navigation m = multiplayer.navigation;
			m.selectOnUp = creator;
			multiplayer.navigation = m;
		}
	}

	public static void Open()
	{
		if (SceneLoader.Instance != null && !SceneLoader.Instance.IsLoading)
		{
			SceneLoader.Instance.LoadSceneByEnumRegularFadeNoWater(AllGameScenes.CharacterCreator);
		}
	}

	private static Sprite s_icon;

	public static Sprite Icon()
	{
		if (s_icon == null)
		{
			s_icon = Resources.Load<Sprite>("CharacterCreatorIcon");
			if (s_icon == null)
			{
				Texture2D tex = Resources.Load<Texture2D>("CharacterCreatorIcon");
				s_icon = (tex != null) ? Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f) : BattleUI.BattleModeIcon();
			}
		}
		return s_icon;
	}
}
