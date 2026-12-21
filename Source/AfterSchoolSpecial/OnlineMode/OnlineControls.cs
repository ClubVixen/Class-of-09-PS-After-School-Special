using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

/// <summary>Local to this installation. Only the human player's MP2P board uses this profile.</summary>
public sealed class OnlineControls : MonoBehaviour
{
	private const string Key = "OnlineMatchBindings.v1";
	private static readonly string[] Actions = { "Move Up", "Move Down", "Move Left", "Move Right", "SwapBlocks", "AltSwapBlocks", "ForceUp" };
	private static readonly string[] Labels = { "UP", "DOWN", "LEFT", "RIGHT", "SWAP", "ALT SWAP", "RAISE" };
	private static OnlineControls instance;
	public static bool IsOpen => instance != null && instance.isActiveAndEnabled;

	// PlayerInput can share an action asset or make its own copy for each controller.
	public sealed class MatchBindings
	{
		private readonly Dictionary<InputActionAsset, string> previous = new Dictionary<InputActionAsset, string>();

		public MatchBindings(PersistentInputReader reader)
		{
			foreach (PlayerInput input in new[] { reader.m_keyboardInput, reader.m_controllerInput1, reader.m_controllerInput2 })
			{
				if (input == null || input.actions == null || previous.ContainsKey(input.actions)) continue;
				previous.Add(input.actions, input.actions.SaveBindingOverridesAsJson());
				Load(input.actions);
			}
		}

		public void Restore()
		{
			foreach (var pair in previous)
				if (pair.Key != null) pair.Key.LoadBindingOverridesFromJson(pair.Value);
			previous.Clear();
		}
	}

	private static void Load(InputActionAsset asset)
	{
		asset.RemoveAllBindingOverrides();
		if (PlayerPrefs.HasKey(Key)) asset.LoadBindingOverridesFromJson(PlayerPrefs.GetString(Key));
	}

	private InputActionAsset draft;
	private readonly TextMeshProUGUI[,] cells = new TextMeshProUGUI[7, 2];
	private TextMeshProUGUI notice;
	private int row = -1;
	private int column;
	private int startFrame;

	public static void Open(Transform parent, TMP_FontAsset font)
	{
		if (IsOpen) return;
		var root = BattleUI.Stretch("OnlineControlEditor", parent);
		instance = root.gameObject.AddComponent<OnlineControls>();
		instance.Build(font);
	}

	private void Build(TMP_FontAsset font)
	{
		draft = Instantiate(PersistentInputReader.Instance.m_keyboardInput.actions);
		draft.Disable();
		Load(draft);
		BattleUI.Image("Shade", transform, Vector2.zero, new Vector2(4000, 3000), null, new Color(0, 0, 0, 0.84f)).raycastTarget = true;
		BattleUI.Image("Box", transform, Vector2.zero, new Vector2(1060, 900), BattleUI.RoundedRect(), BattleUI.Navy, sliced: true);
		BattleUI.Image("Frame", transform, Vector2.zero, new Vector2(1060, 900), BattleUI.RoundedRing(), BattleUI.Lilac, sliced: true);
		BattleUI.Text("Title", transform, new Vector2(0, 380), new Vector2(980, 70), "ONLINE CONTROLS", 48, BattleUI.Gold, font);
		notice = BattleUI.Text("Notice", transform, new Vector2(0, 317), new Vector2(1000, 54), "", 23, Color.white, font);
		for (int col = 0; col < 2; col++)
		{
			float x = -25 + col * 337;
			BattleUI.Text("Device", transform, new Vector2(x, 250), new Vector2(320, 48), col == 0 ? "KEYBOARD" : "GAMEPAD", 26, BattleUI.Lilac, font);
			for (int i = 0; i < Actions.Length; i++)
			{
				int r = i, c = col;
				float y = 186 - i * 70;
				if (c == 0) BattleUI.Text("Action", transform, new Vector2(-340, y), new Vector2(270, 50), Labels[i], 25, Color.white, font, TextAlignmentOptions.Left);
				var button = BattleUI.PillButton(Actions[i] + col, transform, new Vector2(x, y), new Vector2(315, 55), "", 23, font, out Image _, out cells[i, col]);
				button.onClick.AddListener(() => Listen(r, c));
			}
		}
		Button reset = BattleUI.PillButton("Defaults", transform, new Vector2(-310, -362), new Vector2(270, 65), "DEFAULTS", 25, font, out Image _, out TextMeshProUGUI _);
		reset.onClick.AddListener(() => { draft.RemoveAllBindingOverrides(); Refresh(); });
		Button cancel = BattleUI.PillButton("Cancel", transform, new Vector2(0, -362), new Vector2(270, 65), "CANCEL", 25, font, out Image _, out TextMeshProUGUI _);
		cancel.onClick.AddListener(() => Destroy(gameObject));
		Button save = BattleUI.PillButton("Save", transform, new Vector2(310, -362), new Vector2(270, 65), "SAVE", 25, font, out Image bg, out TextMeshProUGUI _);
		bg.color = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.45f);
		save.onClick.AddListener(() => {
			PlayerPrefs.SetString(Key, draft.SaveBindingOverridesAsJson());
			PlayerPrefs.Save();
			Destroy(gameObject);
		});
		Refresh();
	}

	// Movement uses separate keyboard and gamepad D-pad composites, the other actions use buttons.
	private static int Index(int r, int c) => r < 4 ? 1 + 2 * c : c;

	private void Refresh()
	{
		row = -1;
		notice.text = "Choose a binding to change it. These controls apply only during online matches.";
		for (int r = 0; r < Actions.Length; r++)
			for (int c = 0; c < 2; c++)
				cells[r, c].text = draft[Actions[r]].GetBindingDisplayString(Index(r, c));
	}

	private void Listen(int r, int c)
	{
		Refresh();
		row = r;
		column = c;
		startFrame = Time.frameCount;
		cells[r, c].text = "...";
		notice.text = c == 0 ? "Press a key. Esc cancels. T and H are reserved for chat." : "Press a gamepad button or direction. Esc cancels.";
	}

	private void Update()
	{
		Keyboard kb = Keyboard.current;
		if (kb != null && kb.escapeKey.wasPressedThisFrame)
		{
			if (row >= 0) Refresh();
			else Destroy(gameObject);
			return;
		}
		if (row < 0 || Time.frameCount == startFrame) return;
		if (column == 0)
		{
			if (kb == null) return;
			foreach (KeyControl key in kb.allKeys)
			{
				if (!key.wasPressedThisFrame || key == kb.tKey || key == kb.hKey) continue;
				Bind("<Keyboard>/" + key.name);
				return;
			}
		}
		else if (Gamepad.current != null)
		{
			var pad = Gamepad.current;
			foreach (var control in pad.allControls)
			{
				if (!(control is ButtonControl button) || !button.wasPressedThisFrame || control == pad.dpad) continue;
				Bind("<Gamepad>" + control.path.Substring(pad.path.Length));
				return;
			}
		}
	}

	private void Bind(string path)
	{
		var action = draft[Actions[row]];
		int index = Index(row, column);
		string old = action.bindings[index].effectivePath;
		// Exchange occupied bindings so every action stays accessible, including extra raise triggers.
		foreach (string name in Actions)
		{
			var other = draft[name];
			for (int i = 0; i < other.bindings.Count; i++)
				if (string.Equals(other.bindings[i].effectivePath, path, System.StringComparison.OrdinalIgnoreCase))
					other.ApplyBindingOverride(i, old);
		}
		action.ApplyBindingOverride(index, path);
		Refresh();
	}

	private void OnDestroy()
	{
		if (draft != null) Destroy(draft);
	}
}
