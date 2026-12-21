using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The Character Creator scene (Assets/Scenes/LaunchScenes/CharacterCreator.unity, build index
/// 18, opened from the Battle select screen). Builds its UI in code.
///
/// Left: your custom characters and the preset grid (every game character). Middle: tabs to
/// edit the character (identity, images, voice and music, dialogue, play style). Right: a live
/// preview, Save, Test in Battle, Open Folder and Delete.
///
/// Each character is saved as CustomCharacters/&lt;Name&gt;/character.json plus its files (see
/// CustomCharacterDef and CustomCharacterLibrary). Files picked from elsewhere are copied into
/// the folder on save.
/// </summary>
public class CharacterCreatorMenu : MonoBehaviour
{
	[SerializeField]
	private DataHolder m_dataHolder;

	[SerializeField]
	private TMP_FontAsset m_font;

	[SerializeField]
	private AudioClip m_moveSfx;

	[SerializeField]
	private AudioClip m_confirmSfx;

	private static readonly string[] TabNames = new string[5] { "IDENTITY", "IMAGES", "VOICE & MUSIC", "DIALOGUE", "PLAY STYLE" };

	private static readonly string[] DialogueKeys = new string[4] { "select", "win", "lose", "lines" };

	private static readonly string[] DialogueLabels = new string[4] { "When picked (one line per row)", "When winning", "When losing", "General lines (used when a list above is empty)" };

	private CustomCharacterDef m_def;

	/// <summary>Folder of the character being edited, or null for an unsaved new one.</summary>
	private string m_folder;

	private CharacterType m_preset = CharacterType.Nicole;

	private Canvas m_canvas;

	private readonly List<RectTransform> m_tabPages = new List<RectTransform>();

	private readonly List<Image> m_tabBgs = new List<Image>();

	private int m_tab;

	private TMP_InputField m_nameInput;

	private TMP_InputField m_aliasInput;

	private TMP_InputField m_colorInput;

	private Image m_colorSwatch;

	private TextMeshProUGUI m_presetText;

	private TextMeshProUGUI m_folderText;

	private Image m_hiddenBg;

	private readonly Dictionary<string, TMP_InputField> m_imageInputs = new Dictionary<string, TMP_InputField>();

	private readonly Dictionary<string, TextMeshProUGUI> m_imageStatus = new Dictionary<string, TextMeshProUGUI>();

	private TMP_InputField m_themeInput;

	private TextMeshProUGUI m_trackText;

	private Image m_presetVoicesBg;

	/// <summary>Which voice event the Voice tab is showing (chain2 ... chain8, select, win, lose).</summary>
	private string m_voiceKey = "chain2";

	private readonly Dictionary<string, Image> m_voiceChips = new Dictionary<string, Image>();

	private RectTransform m_voiceListContent;

	private TextMeshProUGUI m_voiceHeader;

	private static readonly string[] VoiceChipLabels = new string[10] { "x2", "x3", "x4", "x5", "x6", "x7", "x8+", "Picked", "Win", "Lose" };

	private static readonly string[] VoiceEventNames = new string[10] { "Chain x2", "Chain x3", "Chain x4", "Chain x5", "Chain x6", "Chain x7", "Chain x8 and up", "Picked on the select screen", "Winning", "Losing" };


	private readonly TMP_InputField[] m_dialogueInputs = new TMP_InputField[4];

	private Image m_usePresetStyleBg;

	private TextMeshProUGUI m_presetStyleText;

	private TextMeshProUGUI m_paceText;

	private TextMeshProUGUI m_skillText;

	private TextMeshProUGUI m_graceText;

	private RectTransform m_listContent;

	private readonly List<Image> m_presetTiles = new List<Image>();

	private readonly List<CharacterType> m_presetTypes = new List<CharacterType>();

	private Image m_previewArt;

	private Image m_previewPod;

	private Image m_previewIcon;

	private TextMeshProUGUI m_previewName;

	private TextMeshProUGUI m_previewStyle;

	private TextMeshProUGUI m_status;

	private TextMeshProUGUI m_deleteLabel;

	private float m_deleteArmedUntil;

	private bool m_leaving;

	private bool m_wasTyping;

	private static readonly string[] TrackChoices = BuildTrackChoices();

	private static string[] BuildTrackChoices()
	{
		List<string> list = new List<string> { "" };
		foreach (MusicTrackType t in Enum.GetValues(typeof(MusicTrackType)))
		{
			if (t != MusicTrackType.NoMusic && t != MusicTrackType.LossMusic)
			{
				list.Add(t.ToString());
			}
		}
		return list.ToArray();
	}

	// ----- Lifecycle ------------------------------------------------------------------------

	private void Start()
	{
		BattleUI.EnsureEventSystem(transform, allowActiveScene: false);
		if (PersistentInputReader.Instance != null)
		{
			PersistentInputReader.Instance.ClearAllSubscriptions();
			PersistentInputReader.Instance.SetSelfUpdate(selfUpdating: true);
			PersistentInputReader.Instance.SetSupressAllEvents(shouldSupressEvents: false);
			PersistentInputReader.Instance.AllowPausing = false;
		}
		BuildScreen();
		EnableNavigation();
		SetupActions();
		List<string> existing = CustomCharacterLibrary.CharacterFolders();
		if (existing.Count > 0)
		{
			LoadCharacter(existing[0]);
		}
		else
		{
			NewCharacter(CharacterType.Nicole);
		}
		ShowTab(0);
		FocusFirst();
		if (AudioManager.Instance != null)
		{
			AudioManager.Instance.SetMusicSpeed(1f);
			AudioManager.Instance.ChangeSong(MusicTrackType.MainMenuTheme);
		}
	}

	// Shortcuts are input actions (like the UI module's), so keyboard and gamepad both work and
	// presses are never missed between frames.
	private InputAction m_actBack;

	private InputAction m_actPrevTab;

	private InputAction m_actNextTab;

	private InputAction m_actFocusNext;

	private InputAction m_actShift;

	private InputAction m_actSave;

	private InputAction m_actUp;

	private InputAction m_actDown;

	private InputAction m_actNavigate;

	private readonly List<InputAction> m_actions = new List<InputAction>();

	/// <summary>Actions pressed since the last frame (set from the performed callbacks, so a press is never missed).</summary>
	private readonly HashSet<InputAction> m_pressed = new HashSet<InputAction>();

	private bool Pressed(InputAction a)
	{
		return a != null && m_pressed.Contains(a);
	}

	private InputAction NewAction(params string[] bindings)
	{
		InputAction a = new InputAction(type: InputActionType.Button);
		foreach (string b in bindings)
		{
			a.AddBinding(b);
		}
		Track(a);
		return a;
	}

	private void Track(InputAction a)
	{
		a.performed += ctx => m_pressed.Add(ctx.action);
		a.Enable();
		m_actions.Add(a);
	}

	private void SetupActions()
	{
		m_actBack = NewAction("<Keyboard>/escape", "<Gamepad>/buttonEast", "<Gamepad>/start");
		m_actPrevTab = NewAction("<Keyboard>/q", "<Gamepad>/leftShoulder");
		m_actNextTab = NewAction("<Keyboard>/e", "<Gamepad>/rightShoulder");
		m_actFocusNext = NewAction("<Keyboard>/tab");
		m_actShift = NewAction("<Keyboard>/shift");
		m_actSave = new InputAction(type: InputActionType.Button);
		m_actSave.AddCompositeBinding("OneModifier").With("Modifier", "<Keyboard>/ctrl").With("Binding", "<Keyboard>/s");
		Track(m_actSave);
		m_actUp = NewAction("<Keyboard>/upArrow");
		m_actDown = NewAction("<Keyboard>/downArrow");
		m_actNavigate = NewAction("<Keyboard>/upArrow", "<Keyboard>/downArrow", "<Keyboard>/leftArrow", "<Keyboard>/rightArrow", "<Gamepad>/dpad/up", "<Gamepad>/dpad/down", "<Gamepad>/dpad/left", "<Gamepad>/dpad/right", "<Gamepad>/leftStick/up", "<Gamepad>/leftStick/down", "<Gamepad>/leftStick/left", "<Gamepad>/leftStick/right");
	}

	private void OnDestroy()
	{
		foreach (InputAction a in m_actions)
		{
			a.Disable();
			a.Dispose();
		}
		m_actions.Clear();
	}

	private void Update()
	{
		if (m_leaving || m_actBack == null)
		{
			m_pressed.Clear();
			return;
		}
		try
		{
			HandleShortcuts();
		}
		finally
		{
			m_pressed.Clear();
		}
	}

	private void HandleShortcuts()
	{
		GameObject selected = (EventSystem.current != null) ? EventSystem.current.currentSelectedGameObject : null;
		TMP_InputField field = (selected != null) ? selected.GetComponent<TMP_InputField>() : null;
		bool typing = field != null && field.isFocused;
		bool wasTyping = m_wasTyping;
		m_wasTyping = typing;
		if (Pressed(m_actSave))
		{
			Save();
			return;
		}
		if (Pressed(m_actFocusNext))
		{
			// Tab / Shift+Tab: next / previous control, also out of a text box.
			if (field != null)
			{
				field.DeactivateInputField();
			}
			MoveFocus(m_actShift.IsPressed() ? -1 : 1);
			return;
		}
		if (typing && field.lineType == TMP_InputField.LineType.SingleLine && (Pressed(m_actUp) || Pressed(m_actDown)))
		{
			// Up / Down leave a one-line text box (the text is kept).
			Selectable next = Pressed(m_actUp) ? field.FindSelectableOnUp() : field.FindSelectableOnDown();
			if (next != null)
			{
				field.DeactivateInputField();
				next.Select();
				PlaySfx(m_moveSfx);
			}
			return;
		}
		if (typing || wasTyping)
		{
			// Escape in a text box only closes the box; letters are typed, not shortcuts.
			return;
		}
		if ((selected == null || !selected.activeInHierarchy) && Pressed(m_actNavigate))
		{
			// Nothing focused: the first arrow / stick press picks a control.
			FocusFirst();
		}
		if (Pressed(m_actBack))
		{
			Leave();
		}
		else if (Pressed(m_actPrevTab))
		{
			PlaySfx(m_moveSfx);
			ShowTab((m_tab + TabNames.Length - 1) % TabNames.Length);
		}
		else if (Pressed(m_actNextTab))
		{
			PlaySfx(m_moveSfx);
			ShowTab((m_tab + 1) % TabNames.Length);
		}
	}

	/// <summary>Active controls in reading order (top to bottom, left to right).</summary>
	private List<Selectable> FocusOrder()
	{
		List<Selectable> list = new List<Selectable>();
		foreach (Selectable sel in m_canvas.GetComponentsInChildren<Selectable>(includeInactive: false))
		{
			if (sel.IsInteractable() && sel.navigation.mode != Navigation.Mode.None)
			{
				list.Add(sel);
			}
		}
		// Column by column (left list, editor, preview), then top to bottom, then left to right.
		Camera cam = m_canvas.worldCamera;
		Func<Selectable, int> column = x =>
		{
			float sx = RectTransformUtility.WorldToScreenPoint(cam, x.transform.position).x / Mathf.Max(1, Screen.width);
			return (sx < 0.24f) ? 0 : ((sx < 0.71f) ? 1 : 2);
		};
		return list.OrderBy(column).ThenBy(x => -Mathf.Round(x.transform.position.y * 100f)).ThenBy(x => x.transform.position.x).ToList();
	}

	private void MoveFocus(int dir)
	{
		List<Selectable> order = FocusOrder();
		if (order.Count == 0 || EventSystem.current == null)
		{
			return;
		}
		GameObject cur = EventSystem.current.currentSelectedGameObject;
		int i = order.FindIndex(x => x.gameObject == cur);
		i = (i < 0) ? (dir > 0 ? 0 : order.Count - 1) : ((i + dir + order.Count) % order.Count);
		order[i].Select();
		PlaySfx(m_moveSfx);
	}

	private void FocusFirst()
	{
		if (m_tabBgs.Count > m_tab && EventSystem.current != null)
		{
			m_tabBgs[m_tab].GetComponent<Selectable>().Select();
		}
	}

	/// <summary>Arrow keys / d-pad / stick move between all controls; Enter / A presses or starts typing.</summary>
	private void EnableNavigation()
	{
		foreach (Selectable sel in m_canvas.GetComponentsInChildren<Selectable>(includeInactive: true))
		{
			if (sel is Scrollbar)
			{
				continue;
			}
			Navigation nav = sel.navigation;
			nav.mode = Navigation.Mode.Automatic;
			sel.navigation = nav;
			ColorBlock colors = sel.colors;
			colors.selectedColor = new Color(1f, 0.92f, 0.55f, 1f);
			colors.highlightedColor = new Color(1f, 1f, 1f, 1f);
			sel.colors = colors;
			if (sel.GetComponent<FocusRing>() == null)
			{
				sel.gameObject.AddComponent<FocusRing>();
			}
		}
	}

	// ----- Editing a character --------------------------------------------------------------

	private void NewCharacter(CharacterType preset)
	{
		m_folder = null;
		m_preset = preset;
		m_def = new CustomCharacterDef
		{
			name = "New " + BattleRoster.DefaultName(preset),
			preset = preset.ToString()
		};
		int seed = Environment.TickCount;
		m_def.dialogue.select = CharacterPresets.SampleLines(preset, 3, seed);
		m_def.dialogue.win = CharacterPresets.SampleLines(preset, 3, seed + 1);
		m_def.dialogue.lose = CharacterPresets.SampleLines(preset, 3, seed + 2);
		CharacterPlayStyle style = CharacterPresets.PlayStyle(preset);
		m_def.playStyle = new CustomPlayStyle { usePreset = true, pace = style.Pace, cpuSkill = style.CpuSkill, graceFrames = style.GraceFrames };
		PushToUi();
		SetStatus($"New character based on {BattleRoster.DefaultName(preset)}. Give it a name, add images, then Save.");
	}

	private void LoadCharacter(string folder)
	{
		try
		{
			m_def = CustomCharacterLibrary.ReadDef(folder);
		}
		catch (Exception e)
		{
			SetStatus("Could not read " + folder + ": " + e.Message);
			return;
		}
		m_folder = folder;
		if (!Enum.TryParse(m_def.preset, ignoreCase: true, out m_preset) || m_preset == CharacterType.None)
		{
			m_preset = CharacterType.Nicole;
		}
		PushToUi();
		SetStatus("Editing " + folder);
	}

	private void PushToUi()
	{
		m_nameInput.SetTextWithoutNotify(m_def.name);
		m_aliasInput.SetTextWithoutNotify(m_def.searchAliases);
		m_colorInput.SetTextWithoutNotify(m_def.podColor);
		foreach (string[] slot in CustomCharacterLibrary.ImageSlots)
		{
			m_imageInputs[slot[0]].SetTextWithoutNotify(GetImage(slot[0]));
		}
		m_themeInput.SetTextWithoutNotify(m_def.theme.file);
		for (int i = 0; i < DialogueKeys.Length; i++)
		{
			m_dialogueInputs[i].SetTextWithoutNotify(string.Join("\n", DialogueList(DialogueKeys[i])));
		}
		RefreshAll();
	}

	private void PullFromUi()
	{
		m_def.name = m_nameInput.text.Trim();
		m_def.searchAliases = m_aliasInput.text.Trim();
		m_def.podColor = m_colorInput.text.Trim();
		m_def.preset = m_preset.ToString();
		foreach (string[] slot in CustomCharacterLibrary.ImageSlots)
		{
			SetImage(slot[0], m_imageInputs[slot[0]].text.Trim().Trim('"'));
		}
		m_def.theme.file = m_themeInput.text.Trim().Trim('"');
		for (int i = 0; i < DialogueKeys.Length; i++)
		{
			List<string> list2 = DialogueList(DialogueKeys[i]);
			list2.Clear();
			list2.AddRange(m_dialogueInputs[i].text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
		}
	}

	private static IEnumerable<string> SplitList(string text)
	{
		return (text ?? "").Split(new char[3] { ';', '\n', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim().Trim('"')).Where(s => s.Length > 0);
	}

	private List<string> DialogueList(string key)
	{
		switch (key)
		{
		case "select": return m_def.dialogue.select;
		case "win": return m_def.dialogue.win;
		case "lose": return m_def.dialogue.lose;
		default: return m_def.dialogue.lines;
		}
	}

	private string GetImage(string slot)
	{
		CustomImages im = m_def.images;
		switch (slot)
		{
		case "portraitLeft": return im.portraitLeft;
		case "portraitRight": return im.portraitRight;
		case "podLeft": return im.podLeft;
		case "podRight": return im.podRight;
		case "icon": return im.icon;
		case "stage": return im.stage;
		case "lose": return im.lose;
		case "splash": return im.splash;
		case "title": return im.title;
		default: return "";
		}
	}

	private void SetImage(string slot, string value)
	{
		CustomImages im = m_def.images;
		switch (slot)
		{
		case "portraitLeft": im.portraitLeft = value; break;
		case "portraitRight": im.portraitRight = value; break;
		case "podLeft": im.podLeft = value; break;
		case "podRight": im.podRight = value; break;
		case "icon": im.icon = value; break;
		case "stage": im.stage = value; break;
		case "lose": im.lose = value; break;
		case "splash": im.splash = value; break;
		case "title": im.title = value; break;
		}
	}

	/// <summary>Where an image slot currently comes from: a named file, a file found by name, a mirror, or the preset.</summary>
	private string ResolveImage(string slot, out string source)
	{
		string folder = m_folder ?? "";
		string named = CustomCharacterLibrary.ResolveExisting(folder, GetImage(slot));
		if (named != null)
		{
			source = "file";
			return named;
		}
		string found = (m_folder != null) ? CustomCharacterLibrary.FindImage(m_folder, slot, m_def.name) : null;
		if (!string.IsNullOrEmpty(GetImage(slot)))
		{
			// The file set here is gone; the game falls back to one found by name, if any.
			source = (found != null) ? "auto" : "missing!";
			return found;
		}
		if (found != null)
		{
			source = "auto";
			return found;
		}
		string other = (slot == "portraitLeft") ? "portraitRight" : ((slot == "podLeft") ? "podRight" : null);
		if (other != null && ResolveImage(other, out string otherSource) != null && otherSource != "preset")
		{
			source = (slot == "podLeft") ? "mirrored" : "CPU side";
			return null;
		}
		source = (slot == "splash" || slot == "title") ? "none" : "preset";
		return null;
	}

	// ----- Actions --------------------------------------------------------------------------

	private void Save()
	{
		PullFromUi();
		foreach (string key in CustomVoices.Keys)
		{
			m_def.voice.GetList(key).RemoveAll(string.IsNullOrWhiteSpace);
		}
		if (string.IsNullOrWhiteSpace(m_def.name))
		{
			SetStatus("Give the character a name first.");
			ShowTab(0);
			return;
		}
		try
		{
			string folder = m_folder;
			if (folder == null)
			{
				string root = CustomCharacterLibrary.UserFolder;
				string baseName = CustomCharacterLibrary.SafeFolderName(m_def.name);
				folder = Path.Combine(root, baseName);
				int n = 2;
				while (Directory.Exists(folder))
				{
					folder = Path.Combine(root, baseName + " " + n++);
				}
			}
			CustomCharacterLibrary.Save(m_def, folder);
			m_folder = folder;
			foreach (string p in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
			{
				CustomCharacterLibrary.ForgetClip(p);
			}
			PushToUi();
			PlaySfx(m_confirmSfx);
			SetStatus("Saved to " + Path.Combine(folder, CustomCharacterLibrary.JsonName));
		}
		catch (Exception e)
		{
			SetStatus("Save failed: " + e.Message);
			Debug.LogError("[CustomCharacters] Save failed: " + e);
		}
	}

	private void Delete()
	{
		if (m_folder == null)
		{
			NewCharacter(m_preset);
			return;
		}
		if (Time.unscaledTime > m_deleteArmedUntil)
		{
			m_deleteArmedUntil = Time.unscaledTime + 3f;
			m_deleteLabel.text = "SURE? CLICK AGAIN";
			StartCoroutine(DisarmDelete());
			return;
		}
		try
		{
			string moved = CustomCharacterLibrary.MoveToTrash(m_folder);
			SetStatus("Moved to " + moved + " (move it back to restore).");
			List<string> rest = CustomCharacterLibrary.CharacterFolders();
			if (rest.Count > 0)
			{
				LoadCharacter(rest[0]);
			}
			else
			{
				NewCharacter(m_preset);
			}
		}
		catch (Exception e)
		{
			SetStatus("Delete failed: " + e.Message);
		}
	}

	private IEnumerator DisarmDelete()
	{
		yield return new WaitForSecondsRealtime(3.05f);
		if (Time.unscaledTime > m_deleteArmedUntil && m_deleteLabel != null)
		{
			m_deleteLabel.text = "DELETE";
		}
	}

	private void OpenFolder()
	{
		string folder = m_folder ?? CustomCharacterLibrary.UserFolder;
		Application.OpenURL(new Uri(folder + Path.DirectorySeparatorChar).AbsoluteUri);
	}

	private void Leave()
	{
		LeaveTo(AllGameScenes.MainMenu);
	}

	private void LeaveTo(AllGameScenes scene)
	{
		if (m_leaving || SceneLoader.Instance == null || SceneLoader.Instance.IsLoading)
		{
			return;
		}
		m_leaving = true;
		PlaySfx(m_confirmSfx);
		SceneLoader.Instance.LoadSceneByEnumRegularFadeNoWater(scene);
	}

	private void TestInBattle()
	{
		Save();
		if (m_folder != null)
		{
			LeaveTo(AllGameScenes.BattleMenu);
		}
	}

	private void Browse(TMP_InputField target, bool image, bool append)
	{
		string[] ext = image ? new string[3] { "png", "jpg", "jpeg" } : new string[3] { "ogg", "wav", "mp3" };
		string path = NativeFileDialog.OpenFile(image ? "Pick an image" : "Pick an audio file", m_folder ?? CustomCharacterLibrary.UserFolder, ext, image ? "Images" : "Audio");
		if (string.IsNullOrEmpty(path))
		{
			return;
		}
		if (append && !string.IsNullOrWhiteSpace(target.text))
		{
			target.text = target.text.TrimEnd() + "; " + path;
		}
		else
		{
			target.text = path;
		}
		PullFromUi();
		RefreshAll();
		SetStatus("Picked " + Path.GetFileName(path) + ". It is copied into the character's folder when you save.");
	}

	private void PlayAudioFrom(string spec, string voiceKey)
	{
		List<string> paths = SplitList(spec).Select(p => CustomCharacterLibrary.ResolveExisting(m_folder ?? "", p)).Where(p => p != null).ToList();
		if (m_folder != null && voiceKey != null)
		{
			CustomCharacter c = CustomCharacterLibrary.Load(m_folder);
			if (c != null && c.VoicePaths.TryGetValue(voiceKey, out List<string> more))
			{
				paths.AddRange(more.Where(p => !paths.Contains(p)));
			}
		}
		if (paths.Count == 0)
		{
			AudioClip presetClip = PresetVoice(voiceKey);
			if (presetClip != null)
			{
				BattleModeManager.PlayVoice(presetClip);
				SetStatus("No file of its own: playing the preset's " + (voiceKey ?? "voice") + " clip.");
			}
			else
			{
				SetStatus("Nothing to play yet.");
			}
			return;
		}
		string pick = paths[UnityEngine.Random.Range(0, paths.Count)];
		StartCoroutine(PlayWhenLoaded(pick, isMusic: voiceKey == null));
	}

	private IEnumerator PlayWhenLoaded(string path, bool isMusic)
	{
		yield return CustomCharacterLibrary.LoadClips(new string[1] { path });
		AudioClip clip = CustomCharacterLibrary.GetClip(path);
		if (clip == null)
		{
			SetStatus("Could not load " + Path.GetFileName(path) + " (use .ogg, .wav or .mp3).");
			yield break;
		}
		if (isMusic)
		{
			AudioManager.Instance?.PlayCustomSong(clip);
		}
		else
		{
			BattleModeManager.PlayVoice(clip);
		}
		SetStatus($"Playing {Path.GetFileName(path)} ({clip.length:0.0}s)");
	}

	private AudioClip PresetVoice(string key)
	{
		CharacterData data = BattleRoster.Find(m_dataHolder, m_preset);
		if (data == null)
		{
			return null;
		}
		BattleFighter f = new BattleFighter { Type = m_preset, Data = data };
		List<AudioClip> clips = f.GetVoiceClips(key ?? "select");
		return clips.Count > 0 ? clips[UnityEngine.Random.Range(0, clips.Count)] : null;
	}

	private void PlayPresetTheme()
	{
		if (AudioManager.Instance == null)
		{
			return;
		}
		string track = m_def.theme.gameTrack;
		if (!string.IsNullOrEmpty(track) && Enum.TryParse(track, out MusicTrackType t))
		{
			AudioManager.Instance.ChangeSong(t);
		}
		else
		{
			AudioManager.Instance.ChangeSong(AudioManager.Instance.GetTrackForCharacter(m_preset));
		}
	}

	private void SelectPreset(CharacterType type)
	{
		PullFromUi();
		m_preset = type;
		m_def.preset = type.ToString();
		if (m_def.playStyle.usePreset)
		{
			CharacterPlayStyle s = CharacterPresets.PlayStyle(type);
			m_def.playStyle.pace = s.Pace;
			m_def.playStyle.cpuSkill = s.CpuSkill;
			m_def.playStyle.graceFrames = s.GraceFrames;
		}
		PlaySfx(m_moveSfx);
		RefreshAll();
		SetStatus($"Preset: {BattleRoster.DefaultName(type)}. Empty images, voices, theme and dialogue now come from them. Use COPY PRESET LINES on the Dialogue tab to edit their lines.");
	}

	private void CopyPresetLines()
	{
		PullFromUi();
		int seed = Environment.TickCount;
		m_def.dialogue.select = CharacterPresets.SampleLines(m_preset, 3, seed);
		m_def.dialogue.win = CharacterPresets.SampleLines(m_preset, 3, seed + 1);
		m_def.dialogue.lose = CharacterPresets.SampleLines(m_preset, 3, seed + 2);
		m_def.dialogue.lines = new List<string>(CharacterPresets.Lines(m_preset));
		PushToUi();
		SetStatus($"Copied {m_def.dialogue.lines.Count} story lines from {BattleRoster.DefaultName(m_preset)}. Edit them freely.");
	}

	// ----- Refresh --------------------------------------------------------------------------

	private void RefreshAll()
	{
		RefreshList();
		RefreshPresetGrid();
		RefreshFields();
		RefreshPreview();
	}

	private void RefreshFields()
	{
		m_presetText.text = "Based on: <color=#FFD648>" + BattleRoster.DefaultName(m_preset) + "</color>   (pick another preset on the left)";
		m_folderText.text = (m_folder != null) ? ("Folder: " + m_folder) : ("Not saved yet. Save creates a folder in " + CustomCharacterLibrary.UserFolder);
		m_hiddenBg.color = m_def.hidden ? BattleUI.CpuRed : new Color(1f, 1f, 1f, 0.12f);
		m_hiddenBg.GetComponentInChildren<TextMeshProUGUI>().text = m_def.hidden ? "Hidden from Battle" : "Shown in Battle";
		if (ColorUtility.TryParseHtmlString(m_colorInput.text.Trim(), out Color color))
		{
			m_colorSwatch.color = color;
		}
		else
		{
			m_colorSwatch.color = new Color(1f, 1f, 1f, 0.1f);
		}
		foreach (string[] slot in CustomCharacterLibrary.ImageSlots)
		{
			string path = ResolveImage(slot[0], out string source);
			TextMeshProUGUI t = m_imageStatus[slot[0]];
			t.text = source;
			t.color = (source == "file" || source == "auto") ? new Color(0.5f, 1f, 0.6f) : ((source == "missing!") ? BattleUI.CpuRed : new Color(1f, 1f, 1f, 0.55f));
			SetPlaceholder(m_imageInputs[slot[0]], (source == "auto" && path != null) ? ("auto: " + Path.GetFileName(path)) : "file name or full path");
		}
		string autoTheme = (m_folder != null) ? CustomCharacterLibrary.FindTheme(m_folder) : null;
		SetPlaceholder(m_themeInput, (autoTheme != null) ? ("auto: " + Path.GetFileName(autoTheme)) : "theme.ogg (loops)");
		m_trackText.text = string.IsNullOrEmpty(m_def.theme.gameTrack) ? ("Preset's (" + AudioTrackName(m_preset) + ")") : m_def.theme.gameTrack;
		m_presetVoicesBg.color = m_def.voice.usePresetVoices ? BattleUI.P1Blue : new Color(1f, 1f, 1f, 0.12f);
		m_presetVoicesBg.GetComponentInChildren<TextMeshProUGUI>().text = m_def.voice.usePresetVoices ? "Empty events use the preset's voice" : "Empty events stay silent";
		CustomCharacter loaded = (m_folder != null) ? CustomCharacterLibrary.Load(m_folder) : null;
		for (int i = 0; i < CustomVoices.Keys.Length; i++)
		{
			string key = CustomVoices.Keys[i];
			int n = VoiceSlots(key, loaded).Count;
			Image chip = m_voiceChips[key];
			chip.color = (key == m_voiceKey) ? BattleUI.Gold : ((n > 0) ? new Color(0.3f, 0.75f, 0.45f, 0.55f) : new Color(1f, 1f, 1f, 0.12f));
			TextMeshProUGUI label = chip.GetComponentInChildren<TextMeshProUGUI>();
			label.text = (n > 0) ? (VoiceChipLabels[i] + " (" + n + ")") : VoiceChipLabels[i];
			label.color = (key == m_voiceKey) ? new Color(0.2f, 0.1f, 0f, 1f) : Color.white;
		}
		RebuildVoiceList(loaded);
		CharacterPlayStyle preset = CharacterPresets.PlayStyle(m_preset);
		m_usePresetStyleBg.color = m_def.playStyle.usePreset ? BattleUI.P1Blue : new Color(1f, 1f, 1f, 0.12f);
		m_usePresetStyleBg.GetComponentInChildren<TextMeshProUGUI>().text = m_def.playStyle.usePreset ? "Using the preset's play style" : "Using the numbers below";
		m_presetStyleText.text = $"{BattleRoster.DefaultName(m_preset)}'s style: pace {preset.Pace}, CPU skill {preset.CpuSkill:+0;-0;0}, grace {(preset.GraceFrames > 0 ? preset.GraceFrames.ToString() : "default")}";
		CustomPlayStyle st = m_def.playStyle;
		Color dim = st.usePreset ? new Color(1f, 1f, 1f, 0.4f) : Color.white;
		m_paceText.text = (st.pace <= 0) ? "off" : st.pace.ToString();
		m_skillText.text = st.cpuSkill.ToString("+0;-0;0");
		m_graceText.text = (st.graceFrames <= 0) ? "default" : st.graceFrames.ToString();
		m_paceText.color = dim;
		m_skillText.color = dim;
		m_graceText.color = dim;
	}

	private static string AudioTrackName(CharacterType type)
	{
		return (AudioManager.Instance != null) ? AudioManager.Instance.GetTrackForCharacter(type).ToString() : "theme";
	}

	private void RefreshPreview()
	{
		CharacterData data = BattleRoster.Find(m_dataHolder, m_preset);
		Sprite portrait = LoadSlotSprite("portraitRight") ?? LoadSlotSprite("portraitLeft") ?? data?.CharacterPortraitRight;
		m_previewArt.sprite = portrait;
		m_previewArt.enabled = portrait != null;
		Sprite pod = LoadSlotSprite("podRight") ?? MirrorOf("podLeft") ?? data?.CharacterInnerBannerP2;
		m_previewPod.sprite = pod;
		m_previewPod.enabled = pod != null;
		Sprite icon = LoadSlotSprite("icon");
		m_previewIcon.sprite = icon;
		m_previewIcon.enabled = icon != null;
		m_previewName.text = string.IsNullOrWhiteSpace(m_nameInput.text) ? "?" : m_nameInput.text.Trim().ToUpperInvariant();
		CharacterPlayStyle style = m_def.playStyle.usePreset ? CharacterPresets.PlayStyle(m_preset) : new CharacterPlayStyle(m_def.playStyle.pace, m_def.playStyle.cpuSkill, m_def.playStyle.graceFrames);
		m_previewStyle.text = "Based on " + BattleRoster.DefaultName(m_preset) + ": " + style.Describe();
	}

	private Sprite LoadSlotSprite(string slot)
	{
		string path = ResolveImage(slot, out string unused);
		return CustomCharacterLibrary.UiSprite(CustomCharacterLibrary.LoadTexture(path, flip: false));
	}

	private Sprite MirrorOf(string slot)
	{
		string path = ResolveImage(slot, out string unused);
		return CustomCharacterLibrary.UiSprite(CustomCharacterLibrary.LoadTexture(path, flip: true));
	}

	private void RefreshList()
	{
		foreach (Transform child in m_listContent)
		{
			Destroy(child.gameObject);
		}
		List<string> folders = CustomCharacterLibrary.CharacterFolders();
		float y = 0f;
		foreach (string folder in folders)
		{
			string f = folder;
			string label = Path.GetFileName(folder);
			try
			{
				label = CustomCharacterLibrary.ReadDef(folder).name;
			}
			catch (Exception)
			{
			}
			bool current = m_folder != null && string.Equals(Path.GetFullPath(folder), Path.GetFullPath(m_folder), StringComparison.OrdinalIgnoreCase);
			Button b = BattleUI.PillButton("Char_" + label, m_listContent, new Vector2(0f, y), new Vector2(380f, 50f), label, 26f, m_font, out Image bg, out TextMeshProUGUI t, deselectOnClick: false);
			Navigation charNav = b.navigation;
			charNav.mode = Navigation.Mode.Automatic;
			b.navigation = charNav;
			b.gameObject.AddComponent<FocusRing>();
			RectTransform rt = bg.rectTransform;
			rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
			rt.pivot = new Vector2(0.5f, 1f);
			rt.anchoredPosition = new Vector2(0f, y);
			bg.color = current ? BattleUI.P1Blue : new Color(1f, 1f, 1f, 0.12f);
			b.onClick.AddListener(() =>
			{
				PlaySfx(m_moveSfx);
				LoadCharacter(f);
			});
			y -= 58f;
		}
		if (folders.Count == 0)
		{
			TextMeshProUGUI none = BattleUI.Text("None", m_listContent, new Vector2(0f, -30f), new Vector2(380f, 60f), "No custom characters yet", 22f, new Color(1f, 1f, 1f, 0.5f), m_font);
			RectTransform rt2 = none.rectTransform;
			rt2.anchorMin = rt2.anchorMax = new Vector2(0.5f, 1f);
		}
		m_listContent.sizeDelta = new Vector2(m_listContent.sizeDelta.x, Mathf.Max(60f, -y));
	}

	private void RefreshPresetGrid()
	{
		for (int i = 0; i < m_presetTiles.Count; i++)
		{
			m_presetTiles[i].color = (m_presetTypes[i] == m_preset) ? BattleUI.Gold : new Color(0.2f, 0.16f, 0.42f, 1f);
		}
	}

	private void ShowTab(int index)
	{
		m_tab = index;
		for (int i = 0; i < m_tabPages.Count; i++)
		{
			m_tabPages[i].gameObject.SetActive(i == index);
			m_tabBgs[i].color = (i == index) ? BattleUI.Gold : new Color(1f, 1f, 1f, 0.12f);
			m_tabBgs[i].GetComponentInChildren<TextMeshProUGUI>().color = (i == index) ? new Color(0.2f, 0.1f, 0f, 1f) : Color.white;
		}
		// Tab buttons: Left / Right walk the tabs, Down enters the open tab's first control.
		Selectable first = m_tabPages[index].GetComponentsInChildren<Selectable>(includeInactive: false).Where(x => x.IsInteractable()).OrderBy(x => -Mathf.Round(x.transform.position.y * 100f)).ThenBy(x => x.transform.position.x).FirstOrDefault();
		for (int i = 0; i < m_tabBgs.Count; i++)
		{
			Selectable tab = m_tabBgs[i].GetComponent<Selectable>();
			Navigation nav = tab.navigation;
			nav.mode = Navigation.Mode.Explicit;
			nav.selectOnLeft = (i > 0) ? m_tabBgs[i - 1].GetComponent<Selectable>() : null;
			nav.selectOnRight = (i < m_tabBgs.Count - 1) ? m_tabBgs[i + 1].GetComponent<Selectable>() : null;
			nav.selectOnDown = first;
			nav.selectOnUp = null;
			tab.navigation = nav;
		}
		// Keep keyboard / gamepad focus on screen when the page it was on is hidden.
		GameObject sel = (EventSystem.current != null) ? EventSystem.current.currentSelectedGameObject : null;
		if (sel != null && !sel.activeInHierarchy)
		{
			m_tabBgs[index].GetComponent<Selectable>().Select();
		}
	}

	private static void SetPlaceholder(TMP_InputField input, string text)
	{
		if (input != null && input.placeholder is TextMeshProUGUI ph)
		{
			ph.text = text;
			ph.color = text.StartsWith("auto: ") ? new Color(0.5f, 1f, 0.6f, 0.75f) : new Color(1f, 1f, 1f, 0.38f);
		}
	}

	/// <summary>Looks through the character's folder again and says what each file is used for.</summary>
	private void Rescan()
	{
		if (m_folder == null)
		{
			SetStatus("Save the character first, then put its files in its folder.");
			return;
		}
		PullFromUi();
		RefreshFields();
		RefreshPreview();
		List<(string file, string use)> files = CustomCharacterLibrary.DescribeFolder(m_folder, m_def.name);
		int images = CustomCharacterLibrary.ImageSlots.Count(sl => CustomCharacterLibrary.FindImage(m_folder, sl[0], m_def.name) != null);
		int voices = files.Count(f => f.use.StartsWith("voice"));
		bool theme = files.Any(f => f.use == "Theme music");
		List<string> unused = files.Where(f => f.use.StartsWith("not used")).Select(f => f.file).ToList();
		foreach ((string file, string use) in files)
		{
			Debug.Log($"[CustomCharacters] {Path.GetFileName(m_folder)}/{file}: {use}");
		}
		SetStatus($"Found {images} of 9 images, {(theme ? "a theme" : "no theme")} and {voices} voice lines by name." + (unused.Count > 0 ? (" Not used: " + string.Join(", ", unused.Take(4)) + (unused.Count > 4 ? " ..." : "")) : ""));
		PlaySfx(m_confirmSfx);
	}

	private void SetStatus(string text)
	{
		if (m_status != null)
		{
			m_status.text = text;
		}
	}

	private void PlaySfx(AudioClip clip)
	{
		if (clip != null && AudioManager.Instance != null)
		{
			AudioManager.Instance.PlayMenuSfx(clip, 0.6f, antiOverlap: false);
		}
	}

	// ----- Building the screen --------------------------------------------------------------

	private void BuildScreen()
	{
		m_canvas = BattleUI.Canvas("CreatorCanvas", transform, 10);
		Transform root = m_canvas.transform;
		Image bg = BattleUI.Image("Backdrop", root, Vector2.zero, Vector2.zero, BattleUI.VerticalGradient(BattleUI.Navy, BattleUI.DeepPurple, "creatorbg"), Color.white);
		Stretch(bg.rectTransform);
		Image grid = BattleUI.Image("GridLines", root, Vector2.zero, Vector2.zero, BattleUI.GridLines(), new Color(0.6f, 0.55f, 1f, 0.07f));
		grid.type = Image.Type.Tiled;
		Stretch(grid.rectTransform);
		TextMeshProUGUI title = BattleUI.Text("Title", root, new Vector2(0f, 482f), new Vector2(1000f, 90f), "CHARACTER CREATOR", 64f, BattleUI.Gold, m_font);
		BattleUI.Outline(title, 0.25f, new Color(0.1f, 0.05f, 0.25f, 1f));
		MakeButton(root, new Vector2(-850f, 488f), new Vector2(160f, 56f), "BACK", 30f, Leave);
		BuildLeftColumn(root);
		BuildTabs(root);
		BuildRightColumn(root);
		m_status = BattleUI.Text("Status", root, new Vector2(0f, -508f), new Vector2(1820f, 40f), "", 22f, new Color(1f, 1f, 1f, 0.75f), m_font);
		m_status.enableAutoSizing = true;
		m_status.fontSizeMin = 12f;
		m_status.fontSizeMax = 22f;
	}

	private void BuildLeftColumn(Transform root)
	{
		Image panel = Panel(root, "LeftPanel", new Vector2(-730f, -20f), new Vector2(430f, 960f));
		Transform p = panel.transform;
		Header(p, new Vector2(0f, 445f), "MY CHARACTERS");
		RectTransform viewport = BattleUI.Rect("ListViewport", p, new Vector2(0f, 270f), new Vector2(400f, 300f));
		viewport.gameObject.AddComponent<RectMask2D>();
		Image hit = viewport.gameObject.AddComponent<Image>();
		hit.color = new Color(0f, 0f, 0f, 0f);
		m_listContent = BattleUI.Rect("ListContent", viewport, Vector2.zero, new Vector2(400f, 300f));
		m_listContent.anchorMin = new Vector2(0f, 1f);
		m_listContent.anchorMax = new Vector2(1f, 1f);
		m_listContent.pivot = new Vector2(0.5f, 1f);
		m_listContent.anchoredPosition = Vector2.zero;
		m_listContent.sizeDelta = new Vector2(0f, 300f);
		ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();
		scroll.content = m_listContent;
		scroll.horizontal = false;
		scroll.movementType = ScrollRect.MovementType.Clamped;
		scroll.scrollSensitivity = 30f;
		MakeButton(p, new Vector2(0f, 90f), new Vector2(380f, 56f), "+ NEW FROM PRESET", 26f, () =>
		{
			PlaySfx(m_confirmSfx);
			NewCharacter(m_preset);
		}).GetComponent<Image>().color = new Color(1f, 0.84f, 0.28f, 0.3f);
		Header(p, new Vector2(0f, 20f), "PRESET");
		BattleUI.Text("PresetHelp", p, new Vector2(0f, -15f), new Vector2(400f, 30f), "Copies their art, voice, theme, lines and style", 18f, new Color(1f, 1f, 1f, 0.6f), m_font);
		int columns = 5;
		float tile = 74f;
		float gap = 6f;
		int i = 0;
		foreach (CharacterType type in CharacterPresets.All())
		{
			CharacterData data = BattleRoster.Find(m_dataHolder, type);
			if (data == null)
			{
				continue;
			}
			int row = i / columns;
			int col = i % columns;
			Vector2 pos = new Vector2(-(columns - 1) * (tile + gap) / 2f + col * (tile + gap), -80f - row * (tile + gap));
			Image frame = BattleUI.Image("Preset_" + type, p, pos, new Vector2(tile, tile), BattleUI.RoundedRect(12), new Color(0.2f, 0.16f, 0.42f, 1f), sliced: true);
			frame.raycastTarget = true;
			RectTransform mask = BattleUI.Rect("Mask", frame.transform, Vector2.zero, new Vector2(tile - 8f, tile - 8f));
			mask.gameObject.AddComponent<RectMask2D>();
			Sprite art = data.CharacterPortraitRight ?? data.CharacterPortraitLeft ?? data.CharacterSplashSprite;
			if (art != null)
			{
				Image img = BattleUI.Image("Art", mask, Vector2.zero, Vector2.zero, art, Color.white);
				img.raycastTarget = false;
				float w = (tile - 8f) * 1.55f;
				float h = w * art.rect.height / Mathf.Max(1f, art.rect.width);
				img.rectTransform.sizeDelta = new Vector2(w, h);
				img.rectTransform.anchoredPosition = new Vector2(0f, -0.06f * h);
			}
			else
			{
				TextMeshProUGUI tag = BattleUI.Text("Name", frame.transform, Vector2.zero, new Vector2(tile - 8f, tile - 8f), BattleRoster.DefaultName(type), 15f, Color.white, m_font);
				tag.textWrappingMode = TextWrappingModes.Normal;
				tag.raycastTarget = false;
			}
			Button b = frame.gameObject.AddComponent<Button>();
			b.targetGraphic = frame;
			CharacterType t = type;
			b.onClick.AddListener(() => SelectPreset(t));
			m_presetTiles.Add(frame);
			m_presetTypes.Add(type);
			i++;
		}
	}

	private void BuildTabs(Transform root)
	{
		Vector2 center = new Vector2(-50f, -20f);
		Image panel = Panel(root, "EditPanel", center, new Vector2(860f, 960f));
		Transform p = panel.transform;
		for (int i = 0; i < TabNames.Length; i++)
		{
			int index = i;
			Button b = MakeButton(p, new Vector2(-344f + i * 172f, 440f), new Vector2(164f, 52f), TabNames[i], 20f, () =>
			{
				PlaySfx(m_moveSfx);
				ShowTab(index);
			});
			m_tabBgs.Add(b.GetComponent<Image>());
			RectTransform page = BattleUI.Rect("Tab_" + TabNames[i], p, new Vector2(0f, -30f), new Vector2(820f, 880f));
			m_tabPages.Add(page);
		}
		BuildIdentityTab(m_tabPages[0]);
		BuildImagesTab(m_tabPages[1]);
		BuildVoiceTab(m_tabPages[2]);
		BuildDialogueTab(m_tabPages[3]);
		BuildStyleTab(m_tabPages[4]);
		BattleUI.Text("TabHint", p, new Vector2(0f, -455f), new Vector2(820f, 30f), "Arrows / Tab: move    Enter: press or type    Q / E: switch tab    Ctrl+S: save    Esc: main menu", 18f, new Color(1f, 1f, 1f, 0.45f), m_font);
	}

	private void BuildIdentityTab(RectTransform t)
	{
		Label(t, new Vector2(-300f, 380f), "Name");
		m_nameInput = Input(t, new Vector2(110f, 380f), new Vector2(560f, 56f), "Fighter name", multiline: false, 30f);
		m_nameInput.onValueChanged.AddListener(arg => m_previewName.text = string.IsNullOrWhiteSpace(arg) ? "?" : arg.Trim().ToUpperInvariant());
		Label(t, new Vector2(-300f, 300f), "Search words");
		m_aliasInput = Input(t, new Vector2(110f, 300f), new Vector2(560f, 56f), "nicknames, separated by spaces", multiline: false, 26f);
		m_presetText = BattleUI.Text("Preset", t, new Vector2(0f, 220f), new Vector2(800f, 50f), "", 26f, Color.white, m_font, TextAlignmentOptions.Left);
		Label(t, new Vector2(-300f, 140f), "Pod colour");
		m_colorInput = Input(t, new Vector2(30f, 140f), new Vector2(400f, 56f), "#RRGGBB (empty = preset's)", multiline: false, 26f);
		m_colorInput.onEndEdit.AddListener(arg => RefreshFields());
		m_colorSwatch = BattleUI.Image("Swatch", t, new Vector2(290f, 140f), new Vector2(80f, 50f), BattleUI.RoundedRect(12), Color.white, sliced: true);
		Label(t, new Vector2(-300f, 60f), "Battle mode");
		m_hiddenBg = MakeButton(t, new Vector2(30f, 60f), new Vector2(400f, 52f), "Shown in Battle", 24f, () =>
		{
			PullFromUi();
			m_def.hidden = !m_def.hidden;
			RefreshFields();
		}).GetComponent<Image>();
		m_folderText = BattleUI.Text("Folder", t, new Vector2(0f, -30f), new Vector2(800f, 70f), "", 20f, new Color(1f, 1f, 1f, 0.7f), m_font, TextAlignmentOptions.Left);
		m_folderText.textWrappingMode = TextWrappingModes.Normal;
		m_folderText.enableAutoSizing = true;
		m_folderText.fontSizeMin = 12f;
		m_folderText.fontSizeMax = 20f;
		Help(t, new Vector2(0f, -250f), new Vector2(800f, 330f), "A custom character starts as a copy of a <color=#FFD648>preset</color> (any game character, picked on the left) and replaces what you give it.\n\nEverything is saved as plain files: <color=#FFD648>CustomCharacters/<Name>/character.json</color> plus the images and sounds, next to the game. You can also make one by hand: create a folder, drop in images named like the game's (Loona_right.png, Loona_right_pod.png, mini_Loona.png, Loona_BG.png, Lose_Loona.png) and a character.json with at least a name and a preset.");
	}

	private void BuildImagesTab(RectTransform t)
	{
		float y = 390f;
		foreach (string[] slot in CustomCharacterLibrary.ImageSlots)
		{
			string key = slot[0];
			TextMeshProUGUI label = BattleUI.Text("L_" + key, t, new Vector2(-300f, y + 8f), new Vector2(220f, 34f), slot[1], 22f, Color.white, m_font, TextAlignmentOptions.Left);
			label.enableAutoSizing = true;
			label.fontSizeMin = 14f;
			label.fontSizeMax = 22f;
			TextMeshProUGUI hint = BattleUI.Text("H_" + key, t, new Vector2(-300f, y - 22f), new Vector2(220f, 32f), slot[2], 13f, new Color(1f, 1f, 1f, 0.45f), m_font, TextAlignmentOptions.TopLeft);
			hint.textWrappingMode = TextWrappingModes.Normal;
			hint.enableAutoSizing = true;
			hint.fontSizeMin = 9f;
			hint.fontSizeMax = 13f;
			TMP_InputField input = Input(t, new Vector2(-10f, y), new Vector2(340f, 50f), "file name or full path", multiline: false, 20f);
			input.onEndEdit.AddListener(arg =>
			{
				PullFromUi();
				RefreshFields();
				RefreshPreview();
			});
			m_imageInputs[key] = input;
			MakeButton(t, new Vector2(225f, y), new Vector2(110f, 46f), "BROWSE", 20f, () => Browse(input, image: true, append: false));
			TextMeshProUGUI status = BattleUI.Text("S_" + key, t, new Vector2(345f, y), new Vector2(110f, 40f), "", 20f, Color.white, m_font);
			m_imageStatus[key] = status;
			y -= 72f;
		}
		MakeButton(t, new Vector2(0f, -262f), new Vector2(300f, 48f), "RESCAN FOLDER", 22f, Rescan);
		Help(t, new Vector2(0f, -355f), new Vector2(800f, 110f), "Leave a box empty and the file is picked by its name, like the game's own: <color=#FFD648>Name_right / _left</color>, <color=#FFD648>Name_right_pod / _left_pod</color>, <color=#FFD648>mini_Name</color>, <color=#FFD648>Name_BG</color>, <color=#FFD648>Lose_Name</color>, <color=#FFD648>Splash_Name</color>, <color=#FFD648>Title Name</color> (shown as <color=#7CFF95>auto: file</color>).\n<color=#7CFF95>file</color> = set here   mirrored / CPU side = from the CPU-side image   preset = the preset's. Any size works.");
	}

	private void BuildVoiceTab(RectTransform t)
	{
		Label(t, new Vector2(-300f, 390f), "Theme file");
		m_themeInput = Input(t, new Vector2(-10f, 390f), new Vector2(340f, 50f), "theme.ogg (loops)", multiline: false, 20f);
		m_themeInput.onEndEdit.AddListener(arg => PullFromUi());
		MakeButton(t, new Vector2(185f, 390f), new Vector2(110f, 46f), "BROWSE", 20f, () => Browse(m_themeInput, image: false, append: false));
		MakeButton(t, new Vector2(305f, 390f), new Vector2(110f, 46f), "PLAY", 20f, () =>
		{
			PullFromUi();
			if (string.IsNullOrWhiteSpace(m_themeInput.text) && (m_folder == null || CustomCharacterLibrary.Load(m_folder)?.ThemePath == null))
			{
				PlayPresetTheme();
				SetStatus("No theme file: playing the game track.");
			}
			else
			{
				PlayAudioFrom(string.IsNullOrWhiteSpace(m_themeInput.text) ? CustomCharacterLibrary.Load(m_folder).ThemePath : m_themeInput.text, null);
			}
		});
		Label(t, new Vector2(-300f, 325f), "Or game track");
		MakeButton(t, new Vector2(-130f, 325f), new Vector2(50f, 46f), "<", 26f, () => CycleTrack(-1));
		m_trackText = BattleUI.Text("Track", t, new Vector2(60f, 325f), new Vector2(320f, 46f), "", 22f, Color.white, m_font);
		m_trackText.enableAutoSizing = true;
		m_trackText.fontSizeMin = 12f;
		m_trackText.fontSizeMax = 22f;
		MakeButton(t, new Vector2(250f, 325f), new Vector2(50f, 46f), ">", 26f, () => CycleTrack(1));
		MakeButton(t, new Vector2(345f, 325f), new Vector2(90f, 46f), "STOP", 20f, () =>
		{
			AudioManager.Instance?.ChangeSong(MusicTrackType.MainMenuTheme);
		});
		m_presetVoicesBg = MakeButton(t, new Vector2(0f, 262f), new Vector2(700f, 48f), "", 22f, () =>
		{
			PullFromUi();
			m_def.voice.usePresetVoices = !m_def.voice.usePresetVoices;
			RefreshFields();
		}).GetComponent<Image>();
		// One chip per voice event; the list below shows that event's lines A, B, C ...
		float chipW = 80f;
		for (int i = 0; i < CustomVoices.Keys.Length; i++)
		{
			string key = CustomVoices.Keys[i];
			Button chip = MakeButton(t, new Vector2(-360f + i * chipW, 205f), new Vector2(chipW - 6f, 44f), VoiceChipLabels[i], 18f, () =>
			{
				m_voiceKey = key;
				PlaySfx(m_moveSfx);
				RefreshFields();
			});
			m_voiceChips[key] = chip.GetComponent<Image>();
		}
		m_voiceHeader = BattleUI.Text("VoiceHeader", t, new Vector2(0f, 155f), new Vector2(800f, 44f), "", 20f, new Color(1f, 1f, 1f, 0.8f), m_font, TextAlignmentOptions.Left);
		m_voiceHeader.textWrappingMode = TextWrappingModes.Normal;
		m_voiceHeader.enableAutoSizing = true;
		m_voiceHeader.fontSizeMin = 12f;
		m_voiceHeader.fontSizeMax = 20f;
		RectTransform viewport = BattleUI.Rect("VoiceViewport", t, new Vector2(0f, -110f), new Vector2(800f, 470f));
		viewport.gameObject.AddComponent<RectMask2D>();
		Image hit = viewport.gameObject.AddComponent<Image>();
		hit.color = new Color(0f, 0f, 0f, 0f);
		m_voiceListContent = BattleUI.Rect("VoiceList", viewport, Vector2.zero, new Vector2(800f, 470f));
		m_voiceListContent.anchorMin = new Vector2(0f, 1f);
		m_voiceListContent.anchorMax = new Vector2(1f, 1f);
		m_voiceListContent.pivot = new Vector2(0.5f, 1f);
		m_voiceListContent.anchoredPosition = Vector2.zero;
		m_voiceListContent.sizeDelta = new Vector2(0f, 470f);
		ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();
		scroll.content = m_voiceListContent;
		scroll.horizontal = false;
		scroll.movementType = ScrollRect.MovementType.Clamped;
		scroll.scrollSensitivity = 30f;
		Help(t, new Vector2(0f, -385f), new Vector2(800f, 60f), "Like the game: each time that combo happens one line is picked at random, never the same one twice in a row. Chains of 8 and up pick from the x5 to x8 lines. Files named like Loona_3x_A.ogg, or in voice/chain3/, are found automatically.");
	}

	/// <summary>Letter for slot i: A ... Z, then AA, AB ...</summary>
	private static string SlotLetter(int i)
	{
		string s = "";
		i++;
		while (i > 0)
		{
			i--;
			s = (char)('A' + i % 26) + s;
			i /= 26;
		}
		return s;
	}

	/// <summary>Lines a voice event has: the ones set here, then files found in the folder by name.</summary>
	private List<string> VoiceSlots(string key, CustomCharacter loaded)
	{
		List<string> all = m_def.voice.GetList(key).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
		if (loaded != null && loaded.VoicePaths.TryGetValue(key, out List<string> found))
		{
			HashSet<string> mine = new HashSet<string>(all.Select(x => CustomCharacterLibrary.ResolveExisting(m_folder ?? "", x)).Where(x => x != null).Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
			all.AddRange(found.Where(f => !mine.Contains(Path.GetFullPath(f))));
		}
		return all;
	}

	private void RebuildVoiceList(CustomCharacter loaded)
	{
		if (m_voiceListContent == null)
		{
			return;
		}
		foreach (Transform child in m_voiceListContent)
		{
			Destroy(child.gameObject);
		}
		string key = m_voiceKey;
		int index = Array.IndexOf(CustomVoices.Keys, key);
		List<string> own = m_def.voice.GetList(key);
		List<string> found = new List<string>();
		if (loaded != null && loaded.VoicePaths.TryGetValue(key, out List<string> lp))
		{
			HashSet<string> mine = new HashSet<string>(own.Select(x => CustomCharacterLibrary.ResolveExisting(m_folder ?? "", x)).Where(x => x != null).Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
			found = lp.Where(f => !mine.Contains(Path.GetFullPath(f))).ToList();
		}
		float y = 0f;
		int letter = 0;
		for (int i = 0; i < own.Count; i++)
		{
			int slot = i;
			RectTransform row = VoiceRow(ref y, SlotLetter(letter++));
			TMP_InputField input = Input(row, new Vector2(-95f, 0f), new Vector2(430f, 46f), "file name or full path", multiline: false, 18f);
			input.SetTextWithoutNotify(own[slot]);
			input.onEndEdit.AddListener(arg =>
			{
				if (slot < own.Count)
				{
					own[slot] = arg.Trim().Trim('"');
				}
			});
			Navigable(input);
			Navigable(MakeButton(row, new Vector2(185f, 0f), new Vector2(104f, 42f), "BROWSE", 18f, () =>
			{
				string path = PickAudioFile();
				if (!string.IsNullOrEmpty(path) && slot < own.Count)
				{
					own[slot] = path;
					SetStatus("Picked " + Path.GetFileName(path) + ". It is copied into the character's folder when you save.");
					RefreshFields();
				}
			}));
			Navigable(MakeButton(row, new Vector2(292f, 0f), new Vector2(96f, 42f), "PLAY", 18f, () =>
			{
				string p = (slot < own.Count) ? CustomCharacterLibrary.ResolveExisting(m_folder ?? "", own[slot]) : null;
				if (p == null)
				{
					SetStatus("Slot " + SlotLetter(slot) + " has no file yet.");
				}
				else
				{
					StartCoroutine(PlayWhenLoaded(p, isMusic: false));
				}
			}));
			Navigable(MakeButton(row, new Vector2(372f, 0f), new Vector2(52f, 42f), "X", 20f, () =>
			{
				if (slot < own.Count)
				{
					own.RemoveAt(slot);
					PlaySfx(m_moveSfx);
					RefreshFields();
				}
			})).GetComponent<Image>().color = new Color(1f, 0.3f, 0.38f, 0.45f);
		}
		foreach (string f in found)
		{
			string path = f;
			RectTransform row = VoiceRow(ref y, SlotLetter(letter++));
			TextMeshProUGUI name = BattleUI.Text("File", row, new Vector2(-40f, 0f), new Vector2(540f, 44f), Path.GetFileName(path) + "  <color=#9FE8B0>(found in the folder)</color>", 18f, Color.white, m_font, TextAlignmentOptions.Left);
			name.richText = true;
			Navigable(MakeButton(row, new Vector2(292f, 0f), new Vector2(96f, 42f), "PLAY", 18f, () => StartCoroutine(PlayWhenLoaded(path, isMusic: false))));
		}
		int mineCount = own.Count(x => !string.IsNullOrWhiteSpace(x)) + found.Count;
		string evName = VoiceEventNames[Mathf.Max(0, index)];
		if (mineCount == 0 && m_def.voice.usePresetVoices)
		{
			// Nothing of its own: show the preset's lines (they play until you add your own).
			List<AudioClip> preset = PresetVoiceClips(key);
			m_voiceHeader.text = $"<color=#FFD648>{evName}</color>: using {BattleRoster.DefaultName(m_preset)}'s {preset.Count} line{(preset.Count == 1 ? "" : "s")}. Press + to add your own; once you have one, they replace these.";
			for (int i = 0; i < preset.Count; i++)
			{
				AudioClip clip = preset[i];
				RectTransform row = VoiceRow(ref y, SlotLetter(i), dim: true);
				BattleUI.Text("Clip", row, new Vector2(-40f, 0f), new Vector2(540f, 44f), clip.name + "  (preset)", 18f, new Color(1f, 1f, 1f, 0.55f), m_font, TextAlignmentOptions.Left);
				Navigable(MakeButton(row, new Vector2(292f, 0f), new Vector2(96f, 42f), "PLAY", 18f, () =>
				{
					BattleModeManager.PlayVoice(clip);
					SetStatus("Playing " + clip.name);
				}));
			}
		}
		else
		{
			m_voiceHeader.text = $"<color=#FFD648>{evName}</color>: {mineCount} line{(mineCount == 1 ? "" : "s")}. A random one plays each time." + ((mineCount == 0) ? " (Empty: this event stays silent.)" : "");
		}
		m_voiceHeader.richText = true;
		Button add = MakeButton(m_voiceListContent, Vector2.zero, new Vector2(300f, 48f), "+  ADD LINE " + SlotLetter(own.Count + found.Count), 22f, () => AddVoiceSlot(key));
		RectTransform art = (RectTransform)add.transform;
		art.anchorMin = art.anchorMax = new Vector2(0.5f, 1f);
		art.pivot = new Vector2(0.5f, 1f);
		art.anchoredPosition = new Vector2(0f, y - 6f);
		add.GetComponent<Image>().color = new Color(1f, 0.84f, 0.28f, 0.35f);
		Navigable(add);
		y -= 62f;
		m_voiceListContent.sizeDelta = new Vector2(m_voiceListContent.sizeDelta.x, Mathf.Max(470f, -y));
	}

	private RectTransform VoiceRow(ref float y, string letter, bool dim = false)
	{
		RectTransform row = BattleUI.Rect("Slot" + letter, m_voiceListContent, Vector2.zero, new Vector2(800f, 50f));
		row.anchorMin = row.anchorMax = new Vector2(0.5f, 1f);
		row.pivot = new Vector2(0.5f, 1f);
		row.anchoredPosition = new Vector2(0f, y);
		Image badge = BattleUI.Image("Letter", row, new Vector2(-370f, 0f), new Vector2(52f, 42f), BattleUI.RoundedRect(12), dim ? new Color(1f, 1f, 1f, 0.12f) : BattleUI.P1Blue, sliced: true);
		BattleUI.Text("L", badge.transform, Vector2.zero, new Vector2(52f, 42f), letter, 24f, Color.white, m_font);
		y -= 54f;
		return row;
	}

	/// <summary>"+": pick a file for the next slot (A, B, C ...). Without a file picker it adds an empty slot to type into.</summary>
	private void AddVoiceSlot(string key)
	{
		List<string> own = m_def.voice.GetList(key);
		if (NativeFileDialog.IsSupported)
		{
			string path = PickAudioFile();
			if (string.IsNullOrEmpty(path))
			{
				return;
			}
			own.Add(path);
			SetStatus($"Added line {SlotLetter(own.Count - 1)}: {Path.GetFileName(path)}. It is copied into the folder when you save.");
		}
		else
		{
			own.Add("");
		}
		PlaySfx(m_confirmSfx);
		RefreshFields();
	}

	private string PickAudioFile()
	{
		return NativeFileDialog.OpenFile("Pick a voice line", m_folder ?? CustomCharacterLibrary.UserFolder, new string[3] { "ogg", "wav", "mp3" }, "Audio");
	}

	private T Navigable<T>(T sel) where T : Selectable
	{
		Navigation nav = sel.navigation;
		nav.mode = Navigation.Mode.Automatic;
		sel.navigation = nav;
		if (sel.GetComponent<FocusRing>() == null)
		{
			sel.gameObject.AddComponent<FocusRing>();
		}
		return sel;
	}

	private List<AudioClip> PresetVoiceClips(string key)
	{
		CharacterData data = BattleRoster.Find(m_dataHolder, m_preset);
		if (data == null)
		{
			return new List<AudioClip>();
		}
		BattleFighter f = new BattleFighter { Type = m_preset, Data = data };
		List<AudioClip> clips = f.GetVoiceClips(key);
		if (clips.Count == 0 && key == "chain8")
		{
			// The game has no x8 group: chains of 8+ pick from the x5 to x7 lines.
			clips = f.GetVoiceClips("chain5").Concat(f.GetVoiceClips("chain6")).Concat(f.GetVoiceClips("chain7")).ToList();
		}
		return clips;
	}

	private void CycleTrack(int dir)
	{
		PullFromUi();
		int i = Array.IndexOf(TrackChoices, m_def.theme.gameTrack ?? "");
		if (i < 0)
		{
			i = 0;
		}
		i = (i + dir + TrackChoices.Length) % TrackChoices.Length;
		m_def.theme.gameTrack = TrackChoices[i];
		PlaySfx(m_moveSfx);
		RefreshFields();
		PlayPresetTheme();
	}

	private void BuildDialogueTab(RectTransform t)
	{
		float y = 395f;
		for (int i = 0; i < DialogueKeys.Length; i++)
		{
			BattleUI.Text("DL" + i, t, new Vector2(0f, y), new Vector2(800f, 34f), DialogueLabels[i], 22f, BattleUI.Gold, m_font, TextAlignmentOptions.Left);
			m_dialogueInputs[i] = Input(t, new Vector2(0f, y - 90f), new Vector2(800f, 140f), "One line per row", multiline: true, 20f);
			m_dialogueInputs[i].onEndEdit.AddListener(arg => PullFromUi());
			y -= 190f;
		}
		MakeButton(t, new Vector2(-200f, -375f), new Vector2(380f, 52f), "COPY PRESET LINES", 22f, CopyPresetLines);
		Help(t, new Vector2(190f, -375f), new Vector2(400f, 60f), "Fills the boxes from the preset's story dialogue so you can edit it.");
	}

	private void BuildStyleTab(RectTransform t)
	{
		m_usePresetStyleBg = MakeButton(t, new Vector2(0f, 380f), new Vector2(600f, 54f), "", 24f, () =>
		{
			PullFromUi();
			m_def.playStyle.usePreset = !m_def.playStyle.usePreset;
			RefreshFields();
			RefreshPreview();
		}).GetComponent<Image>();
		m_presetStyleText = BattleUI.Text("PresetStyle", t, new Vector2(0f, 315f), new Vector2(800f, 40f), "", 22f, new Color(1f, 1f, 1f, 0.75f), m_font);
		m_paceText = Stepper(t, 230f, "Pace (rise speed)", () => m_def.playStyle.pace, v => m_def.playStyle.pace = Mathf.Clamp(v, 0, 50), 1, 5);
		m_skillText = Stepper(t, 150f, "CPU skill", () => m_def.playStyle.cpuSkill, v => m_def.playStyle.cpuSkill = Mathf.Clamp(v, -10, 10), 1, 1);
		m_graceText = Stepper(t, 70f, "Grace frames", () => m_def.playStyle.graceFrames, v => m_def.playStyle.graceFrames = Mathf.Clamp(v, 0, 30), 1, 1);
		Help(t, new Vector2(0f, -210f), new Vector2(800f, 420f), "<color=#FFD648>Pace</color>: your pod's stack rises at least this fast (1-50, off = the difficulty's speed). In the story every campaign has its own speed: Nicole 1, Jecka 7, Ari 13, Emily 14, Nicole & Jecka 15. Kelly's \"Weekend at Kelly's\" levels run at 15 to 50, which is her hyper speed. Her preset uses 20 so a versus match stays playable; push it up for the real thing.\n\n<color=#FFD648>CPU skill</color>: added to the CPU difficulty when this character is the opponent. The story CPU gets smarter stage by stage, so late opponents (The Puzzler, Dark Jeffrey) get a bonus and early ones (Crispin, Kylar) a penalty.\n\n<color=#FFD648>Grace frames</color>: how long a full column can touch the top before you lose (default 11 in Battle mode).\n\nCursor speed, swaps and garbage are the same for every character in the game's code. Battle select has a STYLES option to turn styles off.");
	}

	private TextMeshProUGUI Stepper(Transform parent, float y, string label, Func<int> get, Action<int> set, int step, int bigStep)
	{
		Label(parent, new Vector2(-260f, y), label);
		MakeButton(parent, new Vector2(-20f, y), new Vector2(60f, 52f), "<<", 22f, () => Step(get, set, -bigStep));
		MakeButton(parent, new Vector2(50f, y), new Vector2(60f, 52f), "<", 26f, () => Step(get, set, -step));
		TextMeshProUGUI value = BattleUI.Text("Value", parent, new Vector2(160f, y), new Vector2(140f, 52f), "", 34f, Color.white, m_font);
		MakeButton(parent, new Vector2(270f, y), new Vector2(60f, 52f), ">", 26f, () => Step(get, set, step));
		MakeButton(parent, new Vector2(340f, y), new Vector2(60f, 52f), ">>", 22f, () => Step(get, set, bigStep));
		return value;
	}

	private void Step(Func<int> get, Action<int> set, int delta)
	{
		PullFromUi();
		m_def.playStyle.usePreset = false;
		set(get() + delta);
		PlaySfx(m_moveSfx);
		RefreshFields();
		RefreshPreview();
	}

	private void BuildRightColumn(Transform root)
	{
		Image panel = Panel(root, "PreviewPanel", new Vector2(690f, -20f), new Vector2(500f, 960f));
		Transform p = panel.transform;
		Header(p, new Vector2(0f, 445f), "PREVIEW");
		RectTransform artArea = BattleUI.Rect("ArtArea", p, new Vector2(-70f, 200f), new Vector2(330f, 440f));
		artArea.gameObject.AddComponent<RectMask2D>();
		m_previewArt = BattleUI.Image("Art", artArea, Vector2.zero, new Vector2(330f, 440f), null, Color.white);
		m_previewArt.preserveAspect = true;
		RectTransform podArea = BattleUI.Rect("PodArea", p, new Vector2(170f, 250f), new Vector2(130f, 254f));
		podArea.gameObject.AddComponent<RectMask2D>();
		m_previewPod = BattleUI.Image("Pod", podArea, Vector2.zero, new Vector2(130f, 254f), null, Color.white);
		m_previewPod.preserveAspect = true;
		BattleUI.Text("PodLabel", p, new Vector2(170f, 105f), new Vector2(150f, 30f), "pod art", 18f, new Color(1f, 1f, 1f, 0.5f), m_font);
		m_previewIcon = BattleUI.Image("Icon", p, new Vector2(170f, 30f), new Vector2(100f, 100f), null, Color.white);
		m_previewIcon.preserveAspect = true;
		Image plate = BattleUI.Image("NamePlate", p, new Vector2(0f, -60f), new Vector2(460f, 80f), BattleUI.RoundedRect(20), new Color(0f, 0f, 0f, 0.65f), sliced: true);
		m_previewName = BattleUI.Text("Name", plate.transform, Vector2.zero, new Vector2(440f, 70f), "", 48f, Color.white, m_font);
		m_previewName.enableAutoSizing = true;
		m_previewName.fontSizeMin = 20f;
		m_previewName.fontSizeMax = 48f;
		BattleUI.Outline(m_previewName, 0.2f, Color.black);
		m_previewStyle = BattleUI.Text("Style", p, new Vector2(0f, -125f), new Vector2(460f, 40f), "", 20f, new Color(1f, 1f, 1f, 0.75f), m_font);
		m_previewStyle.enableAutoSizing = true;
		m_previewStyle.fontSizeMin = 12f;
		m_previewStyle.fontSizeMax = 20f;
		Button save = MakeButton(p, new Vector2(0f, -205f), new Vector2(440f, 72f), "SAVE", 40f, Save);
		save.GetComponent<Image>().color = BattleUI.Gold;
		save.GetComponentInChildren<TextMeshProUGUI>().color = new Color(0.25f, 0.12f, 0f, 1f);
		MakeButton(p, new Vector2(0f, -290f), new Vector2(440f, 62f), "SAVE + TEST IN BATTLE", 28f, TestInBattle).GetComponent<Image>().color = new Color(0.25f, 0.6f, 1f, 0.6f);
		MakeButton(p, new Vector2(-112f, -370f), new Vector2(216f, 56f), "OPEN FOLDER", 22f, OpenFolder);
		Button del = MakeButton(p, new Vector2(112f, -370f), new Vector2(216f, 56f), "DELETE", 22f, Delete);
		del.GetComponent<Image>().color = new Color(1f, 0.3f, 0.38f, 0.45f);
		m_deleteLabel = del.GetComponentInChildren<TextMeshProUGUI>();
	}

	// ----- UI helpers -----------------------------------------------------------------------

	private Image Panel(Transform root, string name, Vector2 pos, Vector2 size)
	{
		Image panel = BattleUI.Image(name, root, pos, size, BattleUI.RoundedRect(26), new Color(0.07f, 0.05f, 0.18f, 0.88f), sliced: true);
		BattleUI.Image("Ring", panel.transform, Vector2.zero, size, BattleUI.RoundedRing(26, 4), new Color(0.6f, 0.55f, 1f, 0.45f), sliced: true);
		return panel;
	}

	private void Header(Transform parent, Vector2 pos, string text)
	{
		TextMeshProUGUI h = BattleUI.Text("Header", parent, pos, new Vector2(400f, 44f), text, 32f, BattleUI.Gold, m_font);
		BattleUI.Outline(h, 0.2f, new Color(0.1f, 0.05f, 0.25f, 1f));
	}

	private void Label(Transform parent, Vector2 pos, string text)
	{
		TextMeshProUGUI l = BattleUI.Text("Label", parent, pos, new Vector2(220f, 44f), text, 24f, Color.white, m_font, TextAlignmentOptions.Left);
		l.enableAutoSizing = true;
		l.fontSizeMin = 14f;
		l.fontSizeMax = 24f;
	}

	private void Help(Transform parent, Vector2 pos, Vector2 size, string text)
	{
		TextMeshProUGUI h = BattleUI.Text("Help", parent, pos, size, text, 19f, new Color(1f, 1f, 1f, 0.65f), m_font, TextAlignmentOptions.TopLeft);
		h.enableAutoSizing = true;
		h.fontSizeMin = 11f;
		h.fontSizeMax = 19f;
		h.richText = true;
		h.textWrappingMode = TextWrappingModes.Normal;
	}

	private Button MakeButton(Transform parent, Vector2 pos, Vector2 size, string label, float fontSize, Action onClick)
	{
		Button b = BattleUI.PillButton("Btn_" + label, parent, pos, size, label, fontSize, m_font, out Image unused, out TextMeshProUGUI text, deselectOnClick: false);
		text.enableAutoSizing = true;
		text.fontSizeMin = 10f;
		text.fontSizeMax = fontSize;
		b.onClick.AddListener(() => onClick());
		return b;
	}

	private TMP_InputField Input(Transform parent, Vector2 pos, Vector2 size, string placeholderText, bool multiline, float fontSize)
	{
		RectTransform box = BattleUI.Rect("Input", parent, pos, size);
		box.gameObject.SetActive(false);
		Image bg = box.gameObject.AddComponent<Image>();
		bg.sprite = BattleUI.RoundedRect(14);
		bg.type = Image.Type.Sliced;
		bg.color = new Color(1f, 1f, 1f, 0.14f);
		RectTransform area = BattleUI.Stretch("TextArea", box, 0f);
		area.offsetMin = new Vector2(14f, 6f);
		area.offsetMax = new Vector2(-14f, -6f);
		area.gameObject.AddComponent<RectMask2D>();
		TextAlignmentOptions align = multiline ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.Left;
		TextMeshProUGUI placeholder = BattleUI.Text("Placeholder", area, Vector2.zero, Vector2.zero, placeholderText, fontSize, new Color(1f, 1f, 1f, 0.38f), m_font, align);
		Stretch(placeholder.rectTransform);
		placeholder.fontStyle = FontStyles.Italic;
		TextMeshProUGUI text = BattleUI.Text("Text", area, Vector2.zero, Vector2.zero, "", fontSize, Color.white, m_font, align);
		Stretch(text.rectTransform);
		text.richText = false;
		TMP_InputField input = box.gameObject.AddComponent<TMP_InputField>();
		input.textViewport = area;
		input.textComponent = text;
		input.placeholder = placeholder;
		if (m_font != null)
		{
			input.fontAsset = m_font;
		}
		input.pointSize = fontSize;
		input.richText = false;
		input.lineType = multiline ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
		input.targetGraphic = bg;
		box.gameObject.SetActive(true);
		return input;
	}

	private static void Stretch(RectTransform rt)
	{
		rt.anchorMin = Vector2.zero;
		rt.anchorMax = Vector2.one;
		rt.offsetMin = Vector2.zero;
		rt.offsetMax = Vector2.zero;
	}
}

/// <summary>Gold outline around the control that has keyboard / gamepad focus.</summary>
public class FocusRing : MonoBehaviour, ISelectHandler, IDeselectHandler
{
	private Image m_ring;

	public void OnSelect(BaseEventData eventData)
	{
		if (m_ring == null)
		{
			RectTransform rt = (RectTransform)transform;
			m_ring = BattleUI.Image("FocusRing", transform, Vector2.zero, rt.rect.size + new Vector2(10f, 10f), BattleUI.RoundedRing(18, 4), BattleUI.Gold, sliced: true);
			m_ring.raycastTarget = false;
		}
		m_ring.gameObject.SetActive(true);
	}

	public void OnDeselect(BaseEventData eventData)
	{
		if (m_ring != null)
		{
			m_ring.gameObject.SetActive(false);
		}
	}

	private void OnDisable()
	{
		if (m_ring != null)
		{
			m_ring.gameObject.SetActive(false);
		}
	}
}
