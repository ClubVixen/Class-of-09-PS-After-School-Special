using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Battle Mode session. Lives across scenes (DontDestroyOnLoad) from the Battle select screen
/// into the match and back. A match reuses the story-mode match scene (CampaignGame) with the
/// game mode set to Campaign, but skips every cutscene and dialogue: the pods get the picked
/// characters, the CPU gets the picked difficulty, and the countdown starts right away.
///
/// The three hooks into the original game code are guarded by <see cref="IsBattleMatch"/>:
///  - GameLoop.EndGameRoutineCampaign  -> OnMatchEnded (instead of CampaignManager)
///  - PodManager.HandleCountDown       -> MatchTheme   (instead of the story level's theme)
///  - AudioManager.GetTrackForCharacter (Kelly) no longer needs CampaignManager
/// </summary>
public class BattleModeManager : MonoBehaviour
{
	[Serializable]
	public struct BattleDifficulty
	{
		public string Name;

		[Tooltip("CPUAct.CPULevel. Story mode goes from 1 (first stage) to 51 (final stage).")]
		public int CpuLevel;

		[Tooltip("GameManager.SelectedSpeedLevel. Story mode goes from 1 to 15.")]
		public int Speed;

		public BattleDifficulty(string name, int cpuLevel, int speed)
		{
			Name = name;
			CpuLevel = cpuLevel;
			Speed = speed;
		}
	}

	public static readonly BattleDifficulty[] Difficulties = new BattleDifficulty[5]
	{
		new BattleDifficulty("Easy", 3, 1),
		new BattleDifficulty("Normal", 12, 4),
		new BattleDifficulty("Hard", 25, 7),
		new BattleDifficulty("Harder", 38, 11),
		new BattleDifficulty("Hardest", 51, 15)
	};

	public const string PREF_DIFFICULTY = "BATTLE_DIFFICULTY";

	public const string PREF_MUSIC = "BATTLE_MUSIC_CPU";

	public const string PREF_STYLES = "BATTLE_PLAY_STYLES";

	public const string PREF_CPU_VS_CPU = "BATTLE_CPU_VS_CPU";

	public const string PREF_LEFT_DIFFICULTY = "BATTLE_LEFT_DIFFICULTY";

	/// <summary>CPU vs CPU: the AI also plays the left pod (a demo; nobody needs to touch the controls).</summary>
	public bool CpuVsCpu;

	/// <summary>Difficulty of the left CPU in CPU vs CPU (index into Difficulties).</summary>
	public int LeftDifficultyIndex = 4;

	public BattleDifficulty LeftDifficulty => Difficulties[Mathf.Clamp(LeftDifficultyIndex, 0, Difficulties.Length - 1)];

	/// <summary>Left CPU's AI level in CPU vs CPU: its difficulty plus its character's skill when styles are on.</summary>
	public int LeftCpuLevel => Mathf.Clamp(LeftDifficulty.CpuLevel + ((UsePlayStyles && Player != null) ? Player.PlayStyle.CpuSkill : 0), 1, 51);

	/// <summary>Which pod reports the end of a battle match (GameLoop): always the left one.</summary>
	public static bool ReportsMatchEnd(PodManager pod)
	{
		return pod != null && pod.ISPLAYER1;
	}

	/// <summary>Apply each character's play style (pace, CPU skill, grace). See CharacterPresets.</summary>
	public bool UsePlayStyles = true;

	public static BattleModeManager Instance { get; private set; }

	/// <summary>True while a Battle Mode match (or its results screen) is running.</summary>
	public static bool IsBattleMatch => Instance != null && Instance.m_inMatch;

	public BattleFighter Player;

	public BattleFighter Cpu;

	public int LastPlayerIndex = -1;

	public int LastCpuIndex = -1;

	public int DifficultyIndex = 1;

	/// <summary>false: play the player's theme (default). true: play the CPU's theme, like story mode.</summary>
	public bool UseCpuTheme;

	public Sprite StageBackground;

	public TMP_FontAsset Font;

	public AudioClip ConfirmSfx;

	public AudioClip MoveSfx;

	private bool m_inMatch;

	private bool m_resultsOpen;

	private GameObject m_resultsCanvas;

	public MusicTrackType MatchTheme
	{
		get
		{
			BattleFighter source = UseCpuTheme ? Cpu : Player;
			if (source == null)
			{
				return MusicTrackType.NicoleTheme;
			}
			return source.GetTheme();
		}
	}

	/// <summary>Plays the match theme (called by PodManager when the countdown ends).</summary>
	public void PlayMatchTheme()
	{
		BattleFighter source = UseCpuTheme ? Cpu : Player;
		if (source == null)
		{
			AudioManager.Instance.ChangeSong(MusicTrackType.NicoleTheme, isFromDialogue: false, isFromGameplay: true);
			return;
		}
		source.PlayTheme(fromGameplay: true);
	}

	/// <summary>CPU level for the match: the difficulty's, plus the CPU character's skill when play styles are on.</summary>
	public int MatchCpuLevel => Mathf.Clamp(CurrentDifficulty.CpuLevel + ((UsePlayStyles && Cpu != null) ? Cpu.PlayStyle.CpuSkill : 0), 1, 51);

	public BattleDifficulty CurrentDifficulty => Difficulties[Mathf.Clamp(DifficultyIndex, 0, Difficulties.Length - 1)];

	public static BattleModeManager EnsureInstance()
	{
		if (Instance != null)
		{
			return Instance;
		}
		GameObject go = new GameObject("BattleModeManager");
		DontDestroyOnLoad(go);
		Instance = go.AddComponent<BattleModeManager>();
		Instance.DifficultyIndex = Mathf.Clamp(PlayerPrefs.GetInt(PREF_DIFFICULTY, 1), 0, Difficulties.Length - 1);
		Instance.UseCpuTheme = PlayerPrefs.GetInt(PREF_MUSIC, 0) == 1;
		Instance.UsePlayStyles = PlayerPrefs.GetInt(PREF_STYLES, 1) == 1;
		Instance.CpuVsCpu = PlayerPrefs.GetInt(PREF_CPU_VS_CPU, 0) == 1;
		Instance.LeftDifficultyIndex = Mathf.Clamp(PlayerPrefs.GetInt(PREF_LEFT_DIFFICULTY, 4), 0, Difficulties.Length - 1);
		return Instance;
	}

	private void OnDestroy()
	{
		if (Instance == this)
		{
			Instance = null;
		}
		if (SceneLoader.Instance != null)
		{
			SceneLoader.Instance.SceneLoadedEvent.RemoveListener(OnMatchSceneLoaded);
		}
	}

	/// <summary>
	/// Battle Mode runs with a GameManager in Campaign mode, the same way the story menu does,
	/// because the match scene and its pods read GameManager.Instance.
	/// </summary>
	public void EnsureGameManager()
	{
		GameManager gm = GameManager.Instance;
		if (gm == null)
		{
			gm = UnityEngine.Object.FindFirstObjectByType<GameManager>();
		}
		if (gm == null)
		{
			GameObject go = new GameObject("GameManager (Battle Mode)");
			gm = go.AddComponent<GameManager>();
			gm.MenuScreens = new List<GameMenuScreen>();
			gm.ObjsToDespawnWhenMenu = new List<GameObject>();
			// GameManager.Start() (next frame) makes itself GameManager.Instance. Do not set Instance
			// here: Start() destroys itself if Instance is already set. DontDestroyOnLoad right away
			// so the object can't be unloaded with the previous scene before Start runs.
			DontDestroyOnLoad(go);
		}
		gm.DefinedGameMode = GameModeType.Campaign;
		gm.SelectedDifficulty = DifficultyType.Easy;
		if (gm.ObjsToDespawnWhenMenu == null)
		{
			gm.ObjsToDespawnWhenMenu = new List<GameObject>();
		}
		if (!gm.ObjsToDespawnWhenMenu.Contains(gameObject))
		{
			gm.ObjsToDespawnWhenMenu.Add(gameObject);
		}
		SceneLoader.ActiveGameMode = GameModeType.Campaign;
	}

	// ----- Starting a match -----------------------------------------------------------------

	public void StartMatch(BattleFighter player, BattleFighter cpu, CampaignAllDataSO campaignData)
	{
		Player = player;
		Cpu = cpu;
		StageBackground = PickStageBackground(campaignData, cpu.Type);
		PlayerPrefs.SetInt(PREF_DIFFICULTY, DifficultyIndex);
		PlayerPrefs.SetInt(PREF_MUSIC, UseCpuTheme ? 1 : 0);
		PlayerPrefs.SetInt(PREF_STYLES, UsePlayStyles ? 1 : 0);
		PlayerPrefs.SetInt(PREF_CPU_VS_CPU, CpuVsCpu ? 1 : 0);
		PlayerPrefs.SetInt(PREF_LEFT_DIFFICULTY, LeftDifficultyIndex);
		EnsureGameManager();
		GameManager.Instance.SelectedSpeedLevel = CurrentDifficulty.Speed;
		m_inMatch = true;
		StartCoroutine(LoadCustomAudioThen(LoadMatchScene));
	}

	/// <summary>Custom characters' music and voice files load asynchronously; wait for them (briefly).</summary>
	public IEnumerator LoadCustomAudioThen(Action next)
	{
		List<string> paths = new List<string>();
		foreach (BattleFighter f in new BattleFighter[2] { Player, Cpu })
		{
			if (f != null && f.IsCustom)
			{
				paths.AddRange(f.Custom.AllAudioPaths());
			}
		}
		if (paths.Count > 0)
		{
			float start = Time.realtimeSinceStartup;
			IEnumerator load = CustomCharacterLibrary.LoadClips(paths);
			while (load.MoveNext() && Time.realtimeSinceStartup - start < 8f)
			{
				yield return load.Current;
			}
		}
		next();
	}

	private void LoadMatchScene()
	{
		Time.timeScale = 1f;
		CloseResults();
		PersistentInputReader.Instance.ClearAllSubscriptions();
		SceneLoader.ActiveGameMode = GameModeType.Campaign;
		SceneLoader.Instance.SceneLoadedEvent.RemoveListener(OnMatchSceneLoaded);
		SceneLoader.Instance.SceneLoadedEvent.AddListener(OnMatchSceneLoaded);
		SceneLoader.Instance.LoadSceneByActiveGameModeRegularFade();
	}

	private void OnMatchSceneLoaded()
	{
		SceneLoader.Instance.SceneLoadedEvent.RemoveListener(OnMatchSceneLoaded);
		if (!m_inMatch)
		{
			return;
		}
		// Story mode shows the level CG behind the pods. Use one of the CPU's story stages.
		GameObject bg = GameObject.Find("BG");
		if (bg != null && StageBackground != null)
		{
			SpriteRenderer sr = bg.GetComponent<SpriteRenderer>();
			if (sr != null)
			{
				sr.sprite = StageBackground;
				if (Cpu != null && Cpu.IsCustom && Cpu.Custom.Stage != null)
				{
					sr.sprite = CustomCharacterLibrary.FitToReference(Cpu.Custom.Stage, StageBackground);
				}
			}
		}
		if (ExtraElementsManager.Instance != null && ExtraElementsManager.Instance.STAGE_TEXT != null)
		{
			ExtraElementsManager.Instance.STAGE_TEXT.text = "battle \n " + CurrentDifficulty.Name.ToLowerInvariant();
		}
		// The campaign's chapter badge ("STORY FINALE" etc.) means nothing in a battle.
		if (ExtraElementsManager.Instance != null && ExtraElementsManager.Instance.DIFFICULTY_ICON != null)
		{
			ExtraElementsManager.Instance.DIFFICULTY_ICON.enabled = false;
		}
		GameObject storyLabel = GameObject.Find("Difficult Label");
		if (storyLabel != null)
		{
			storyLabel.SetActive(false);
		}
		GameManager.Instance.SelectedSpeedLevel = CurrentDifficulty.Speed;
		PodManager[] pods = UnityEngine.Object.FindObjectsByType<PodManager>(FindObjectsSortMode.InstanceID);
		if (CpuVsCpu)
		{
			PrepareLeftCpu(pods);
		}
		for (int i = 0; i < pods.Length; i++)
		{
			if (pods[i].ISPLAYER1)
			{
				// CPU vs CPU: the AI plays the left pod too (must be set before Setup).
				pods[i].IsControlledByCPU = CpuVsCpu;
				if (CpuVsCpu)
				{
					pods[i].SetAiDifficulty(LeftCpuLevel);
				}
				pods[i].SetSelectedCharacter(Player.Type);
				CustomCharacterMatch.ApplyLook(pods[i], Player, isPlayer1: true);
			}
			else
			{
				pods[i].SetAiDifficulty(MatchCpuLevel);
				pods[i].SetSelectedCharacter(Cpu.Type);
				CustomCharacterMatch.ApplyLook(pods[i], Cpu, isPlayer1: false);
			}
		}
		for (int j = 0; j < pods.Length; j++)
		{
			pods[j].Setup();
			int sideSpeed = CurrentDifficulty.Speed;
			if (CpuVsCpu && pods[j].ISPLAYER1)
			{
				// The left CPU rises at its own difficulty's speed, and takes no keyboard / pad input.
				sideSpeed = LeftDifficulty.Speed;
				CustomCharacterMatch.SetStartingSpeed(pods[j], sideSpeed);
				DetachPlayerInput(pods[j]);
			}
			if (UsePlayStyles)
			{
				CustomCharacterMatch.ApplyPlayStyle(pods[j], pods[j].ISPLAYER1 ? Player : Cpu, sideSpeed);
			}
			pods[j].StartGame();
		}
		if (EventSystem.current != null)
		{
			PauseManager pause = EventSystem.current.transform.GetComponent<PauseManager>();
			if (pause != null)
			{
				EventSystem.current.firstSelectedGameObject = pause.UnpauseButton;
			}
		}
	}

	private static Sprite PickStageBackground(CampaignAllDataSO data, CharacterType cpu)
	{
		if (data == null)
		{
			return null;
		}
		List<LevelDataSO> all = new List<LevelDataSO>();
		AddLevels(all, data.NicoleLevels);
		AddLevels(all, data.JeckaLevels);
		AddLevels(all, data.AriLevels);
		AddLevels(all, data.EmilyLevels);
		AddLevels(all, data.NicoleJeckaLevels);
		List<Sprite> matching = new List<Sprite>();
		List<Sprite> any = new List<Sprite>();
		foreach (LevelDataSO level in all)
		{
			if (level == null || level.LevelCG == null)
			{
				continue;
			}
			any.Add(level.LevelCG);
			if (level.EnemyChar == cpu)
			{
				matching.Add(level.LevelCG);
			}
		}
		if (matching.Count > 0)
		{
			return matching[UnityEngine.Random.Range(0, matching.Count)];
		}
		if (any.Count > 0)
		{
			return any[UnityEngine.Random.Range(0, any.Count)];
		}
		return null;
	}

	/// <summary>
	/// The left pod was never meant to be a CPU, so the scene leaves its AI without its difficulty
	/// curves (CPUAct.m_difficultyScalingObj). Copy the right pod's data assets over.
	/// </summary>
	private static void PrepareLeftCpu(PodManager[] pods)
	{
		PodManager left = Array.Find(pods, p => p.ISPLAYER1);
		PodManager right = Array.Find(pods, p => !p.ISPLAYER1);
		if (left == null || right == null || left.CPUAct == null || right.CPUAct == null)
		{
			return;
		}
		foreach (System.Reflection.FieldInfo field in typeof(CPUAct).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
		{
			if (typeof(ScriptableObject).IsAssignableFrom(field.FieldType) && (field.GetValue(left.CPUAct) as UnityEngine.Object) == null)
			{
				field.SetValue(left.CPUAct, field.GetValue(right.CPUAct));
			}
		}
		// Its AI objects may be switched off, so CPUInput.Start (which sets the board size) never runs.
		foreach (Component c in new Component[3] { left.CPUAct, left.CPUInput, left.CPUSearch })
		{
			if (c != null && !c.gameObject.activeSelf)
			{
				c.gameObject.SetActive(true);
			}
		}
		if (left.CPUInput != null)
		{
			left.CPUInput.width = 6;
			SetPrivateInt(left.CPUInput, "m_height", 11);
			SetPrivateInt(left.CPUInput, "m_height_with_garbage", 163);
		}
	}

	private static void SetPrivateInt(object target, string name, int value)
	{
		System.Reflection.FieldInfo f = target.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
		if (f != null)
		{
			f.SetValue(target, value);
		}
	}

	/// <summary>Removes the left pod's cursor from the keyboard / gamepad actions (pausing still works).</summary>
	private static void DetachPlayerInput(PodManager pod)
	{
		PersistentInputReader r = PersistentInputReader.Instance;
		CursorController c = pod.CursorController;
		if (r == null || c == null)
		{
			return;
		}
		Action<UnityEngine.InputSystem.InputAction.CallbackContext> move = c.TryMove;
		Action<UnityEngine.InputSystem.InputAction.CallbackContext> swap = c.SwapButton;
		Action<UnityEngine.InputSystem.InputAction.CallbackContext> up = c.TryForceSpeedup;
		r.KeyboardMoveAction -= move;
		r.KeyboardSwapAction -= swap;
		r.KeyboardAltSwapAction -= swap;
		r.KeyboardForceUpAction -= up;
		r.Controller1MoveAction -= move;
		r.Controller1SwapAction -= swap;
		r.Controller1AltSwapAction -= swap;
		r.Controller1ForceUpAction -= up;
		r.Controller2MoveAction -= move;
		r.Controller2SwapAction -= swap;
		r.Controller2AltSwapAction -= swap;
		r.Controller2ForceUpAction -= up;
	}

	private static void AddLevels(List<LevelDataSO> into, List<LevelDataSO> levels)
	{
		if (levels != null)
		{
			into.AddRange(levels);
		}
	}

	// ----- End of a match -------------------------------------------------------------------

	/// <summary>Called by GameLoop when the human player's pod has won or lost.</summary>
	public void OnMatchEnded(bool playerWon)
	{
		if (m_resultsOpen)
		{
			return;
		}
		PersistentInputReader.Instance.SetSelfUpdate(selfUpdating: true);
		PersistentInputReader.Instance.SetSupressAllEvents(shouldSupressEvents: false);
		PersistentInputReader.Instance.AllowPausing = false;
		PersistentInputReader.Instance.ClearAllSubscriptions();
		if (playerWon || CpuVsCpu)
		{
			// A human loss gets the loss music; in CPU vs CPU the winner's theme plays either way.
			BattleFighter champ = playerWon ? Player : Cpu;
			AudioManager.Instance.SetMusicSpeed(1f);
			AudioManager.Instance.ChangeSong(MusicTrackType.NoMusic);
			champ.PlayTheme();
			PlayVoice(champ.GetBigVoiceLine(won: true));
		}
		else
		{
			AudioManager.Instance.SetMusicSpeed(0.2f);
			AudioManager.Instance.ChangeSong(MusicTrackType.LossMusic);
			AudioManager.Instance.FadeMusicSpeed(1f, 0.5f);
			PlayVoice(Cpu.GetBigVoiceLine(won: true));
		}
		StartCoroutine(ShowResultsRoutine(playerWon));
	}

	private IEnumerator ShowResultsRoutine(bool playerWon)
	{
		m_resultsOpen = true;
		yield return new WaitForSecondsRealtime(0.6f);
		BuildResults(playerWon);
	}

	private void BuildResults(bool playerWon)
	{
		CloseResults();
		m_resultsOpen = true;
		Canvas canvas = BattleUI.Canvas("BattleResultsCanvas", transform, 200, overlay: true);
		m_resultsCanvas = canvas.gameObject;
		Transform root = canvas.transform;
		Image dim = BattleUI.Image("Dim", root, Vector2.zero, Vector2.zero, null, new Color(0f, 0f, 0f, 0.55f));
		RectTransform dimRt = dim.rectTransform;
		dimRt.anchorMin = Vector2.zero;
		dimRt.anchorMax = Vector2.one;
		dimRt.sizeDelta = Vector2.zero;
		dim.raycastTarget = true;
		BattleFighter winner = playerWon ? Player : Cpu;
		BattleFighter loser = playerWon ? Cpu : Player;
		// A custom character's "lose" image fills the screen behind the card when they lose.
		if (loser.IsCustom && loser.Custom.Lose != null)
		{
			Image loseArt = BattleUI.Image("LoserScreen", root, Vector2.zero, Vector2.zero, loser.Custom.Lose, new Color(1f, 1f, 1f, 0.9f));
			RectTransform lr = loseArt.rectTransform;
			lr.anchorMin = Vector2.zero;
			lr.anchorMax = Vector2.one;
			lr.sizeDelta = Vector2.zero;
			loseArt.preserveAspect = true;
			loseArt.transform.SetSiblingIndex(1);
		}
		Vector2 cardSize = new Vector2(1320f, 640f);
		Image card = BattleUI.Image("Card", root, new Vector2(0f, -10f), cardSize, BattleUI.RoundedRect(28), new Color(0.09f, 0.07f, 0.22f, 0.95f), sliced: true);
		BattleUI.Image("CardRing", card.transform, Vector2.zero, cardSize, BattleUI.RoundedRing(28, 6), (playerWon || CpuVsCpu) ? BattleUI.Gold : BattleUI.CpuRed, sliced: true);
		// Both fighters' portraits sit inside the card: the player on the left, the CPU on the right.
		AddResultPortrait(card.transform, new Vector2(-440f, -10f), Player.PanelLeft, playerWon, BattleUI.P1Blue, CpuVsCpu ? "CPU 1" : "PLAYER 1");
		AddResultPortrait(card.transform, new Vector2(440f, -10f), Cpu.PanelRight, !playerWon, BattleUI.CpuRed, CpuVsCpu ? "CPU 2" : "CPU");
		string titleText = CpuVsCpu ? (winner.Name.ToUpperInvariant() + " WINS!") : (playerWon ? "YOU WIN!" : "YOU LOSE");
		TextMeshProUGUI title = BattleUI.Text("Title", card.transform, new Vector2(0f, 230f), new Vector2(480f, 120f), titleText, 96f, (playerWon || CpuVsCpu) ? BattleUI.Gold : BattleUI.CpuRed, Font);
		title.enableAutoSizing = true;
		title.fontSizeMin = 40f;
		title.fontSizeMax = 96f;
		BattleUI.Outline(title, 0.25f, Color.black);
		string sub = CpuVsCpu ? $"{winner.Name} beat {loser.Name} ({(playerWon ? LeftDifficulty : CurrentDifficulty).Name} vs {(playerWon ? CurrentDifficulty : LeftDifficulty).Name} CPU)" : $"{winner.Name} beat {loser.Name} on {CurrentDifficulty.Name}";
		TextMeshProUGUI subText = BattleUI.Text("Subtitle", card.transform, new Vector2(0f, 155f), new Vector2(480f, 44f), sub, 30f, Color.white, Font);
		subText.enableAutoSizing = true;
		subText.fontSizeMin = 16f;
		subText.fontSizeMax = 30f;
		string quote = winner.GetLine("win");
		if (!string.IsNullOrWhiteSpace(quote))
		{
			TextMeshProUGUI q = BattleUI.Text("Quote", card.transform, new Vector2(0f, 95f), new Vector2(480f, 70f), $"{winner.Name}: \u201C{quote}\u201D", 24f, new Color(1f, 0.92f, 0.6f, 1f), Font);
			q.textWrappingMode = TextWrappingModes.Normal;
			q.enableAutoSizing = true;
			q.fontSizeMin = 14f;
			q.fontSizeMax = 24f;
			q.fontStyle = FontStyles.Italic;
		}
		StartCoroutine(HidePressAnyKeyRoutine());
		Button rematch = MakeResultButton(card.transform, new Vector2(0f, -10f), "Rematch");
		Button change = MakeResultButton(card.transform, new Vector2(0f, -110f), "Change Fighters");
		Button menu = MakeResultButton(card.transform, new Vector2(0f, -210f), "Main Menu");
		rematch.onClick.AddListener(Rematch);
		change.onClick.AddListener(BackToSelect);
		menu.onClick.AddListener(BackToMainMenu);
		LinkVertical(rematch, change, menu);
		EventSystem es = BattleUI.EnsureEventSystem(transform, allowActiveScene: true);
		StartCoroutine(SelectNextFrame(es, rematch.gameObject));
	}

	private void AddResultPortrait(Transform card, Vector2 pos, Sprite art, bool isWinner, Color accent, string label)
	{
		Vector2 size = new Vector2(360f, 520f);
		Image frame = BattleUI.Image(label + "Portrait", card, pos, size, BattleUI.RoundedRect(22), new Color(0.05f, 0.04f, 0.14f, 1f), sliced: true);
		RectTransform area = BattleUI.Stretch("Mask", frame.transform, 8f);
		area.gameObject.AddComponent<RectMask2D>();
		if (art != null)
		{
			Image img = BattleUI.Image("Art", area, Vector2.zero, Vector2.zero, art, isWinner ? Color.white : new Color(0.45f, 0.45f, 0.5f, 1f));
			RectTransform rt = img.rectTransform;
			rt.anchorMin = Vector2.zero;
			rt.anchorMax = Vector2.one;
			rt.sizeDelta = Vector2.zero;
			img.preserveAspect = true;
		}
		BattleUI.Image("Ring", frame.transform, Vector2.zero, size, BattleUI.RoundedRing(22, isWinner ? 7 : 4), isWinner ? BattleUI.Gold : new Color(accent.r, accent.g, accent.b, 0.6f), sliced: true);
		Image tag = BattleUI.Image("Tag", frame.transform, new Vector2(0f, -size.y / 2f + 30f), new Vector2(220f, 48f), BattleUI.RoundedRect(16), isWinner ? BattleUI.Gold : accent, sliced: true);
		TextMeshProUGUI t = BattleUI.Text("Text", tag.transform, Vector2.zero, new Vector2(220f, 48f), isWinner ? "WINNER" : label, 28f, isWinner ? new Color(0.2f, 0.1f, 0f, 1f) : Color.white, Font);
		if (!isWinner)
		{
			BattleUI.Outline(t, 0.2f, new Color(0f, 0f, 0f, 0.6f));
		}
	}

	/// <summary>The story mode's "press any key to continue" text has no job in Battle mode (the results card has buttons).</summary>
	private IEnumerator HidePressAnyKeyRoutine()
	{
		while (m_resultsOpen)
		{
			foreach (TMP_Text text in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
			{
				if (text != null && text.gameObject.activeSelf && text.text != null && text.text.IndexOf("any key", StringComparison.OrdinalIgnoreCase) >= 0)
				{
					text.gameObject.SetActive(false);
				}
			}
			yield return new WaitForSecondsRealtime(0.2f);
		}
	}

	private Button MakeResultButton(Transform parent, Vector2 pos, string label)
	{
		Button button = BattleUI.PillButton(label, parent, pos, new Vector2(480f, 80f), label, 40f, Font, out Image bg, out TextMeshProUGUI unused1, deselectOnClick: false);
		bg.color = new Color(1f, 1f, 1f, 0.9f);
		ColorBlock colors = button.colors;
		colors.normalColor = new Color(0.35f, 0.3f, 0.7f, 1f);
		colors.highlightedColor = BattleUI.P1Blue;
		colors.selectedColor = BattleUI.P1Blue;
		colors.pressedColor = BattleUI.Gold;
		button.colors = colors;
		AddSelectSound(button.gameObject);
		return button;
	}

	private void AddSelectSound(GameObject go)
	{
		EventTrigger trigger = go.AddComponent<EventTrigger>();
		EventTrigger.Entry select = new EventTrigger.Entry { eventID = EventTriggerType.Select };
		select.callback.AddListener(arg => PlaySfx(MoveSfx));
		trigger.triggers.Add(select);
		EventTrigger.Entry enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
		enter.callback.AddListener(arg =>
		{
			if (EventSystem.current != null)
			{
				EventSystem.current.SetSelectedGameObject(go);
			}
		});
		trigger.triggers.Add(enter);
	}

	private static void LinkVertical(params Button[] buttons)
	{
		for (int i = 0; i < buttons.Length; i++)
		{
			Navigation nav = buttons[i].navigation;
			nav.mode = Navigation.Mode.Explicit;
			nav.selectOnUp = buttons[(i + buttons.Length - 1) % buttons.Length];
			nav.selectOnDown = buttons[(i + 1) % buttons.Length];
			nav.selectOnLeft = null;
			nav.selectOnRight = null;
			buttons[i].navigation = nav;
		}
	}

	private IEnumerator SelectNextFrame(EventSystem es, GameObject go)
	{
		yield return null;
		if (es != null)
		{
			es.enabled = true;
			es.SetSelectedGameObject(null);
			es.SetSelectedGameObject(go);
		}
	}

	private void CloseResults()
	{
		m_resultsOpen = false;
		if (m_resultsCanvas != null)
		{
			Destroy(m_resultsCanvas);
			m_resultsCanvas = null;
		}
	}

	public void Rematch()
	{
		if (SceneLoader.Instance.IsLoading)
		{
			return;
		}
		PlaySfx(ConfirmSfx);
		AudioManager.Instance.ChangeSong(MusicTrackType.NoMusic);
		m_inMatch = true;
		StartCoroutine(LoadCustomAudioThen(LoadMatchScene));
	}

	public void BackToSelect()
	{
		if (SceneLoader.Instance.IsLoading)
		{
			return;
		}
		PlaySfx(ConfirmSfx);
		CloseResults();
		m_inMatch = false;
		Time.timeScale = 1f;
		PersistentInputReader.Instance.ClearAllSubscriptions();
		AudioManager.Instance.SetMusicSpeed(1f);
		AudioManager.Instance.ChangeSong(MusicTrackType.MainMenuTheme);
		SceneLoader.Instance.LoadSceneByEnumRegularFadeNoWater(AllGameScenes.BattleMenu);
	}

	public void BackToMainMenu()
	{
		if (SceneLoader.Instance.IsLoading)
		{
			return;
		}
		PlaySfx(ConfirmSfx);
		CloseResults();
		m_inMatch = false;
		AudioManager.Instance.SetMusicSpeed(1f);
		ExitToMainMenu();
	}

	/// <summary>Leaves Battle Mode for the main menu, destroying the Battle GameManager and this session.</summary>
	public static void ExitToMainMenu()
	{
		GameManager gm = GameManager.Instance;
		if (gm == null)
		{
			gm = UnityEngine.Object.FindFirstObjectByType<GameManager>();
		}
		if (gm != null)
		{
			if (Instance != null && gm.ObjsToDespawnWhenMenu != null && !gm.ObjsToDespawnWhenMenu.Contains(Instance.gameObject))
			{
				gm.ObjsToDespawnWhenMenu.Add(Instance.gameObject);
			}
			// LoadMenuNoWater -> OutOfGamemodeDestroy destroys GameManager and everything in ObjsToDespawnWhenMenu.
			gm.LoadMenuNoWater();
			return;
		}
		Time.timeScale = 1f;
		PersistentInputReader.Instance.ClearAllSubscriptions();
		SceneLoader.Instance.LoadSceneByEnumRegularFadeNoWater(AllGameScenes.MainMenu);
		if (Instance != null)
		{
			UnityEngine.Object.Destroy(Instance.gameObject);
		}
	}

	// ----- Audio helpers --------------------------------------------------------------------

	public void PlaySfx(AudioClip clip)
	{
		if (clip != null && AudioManager.Instance != null)
		{
			AudioManager.Instance.PlayMenuSfx(clip, 0.6f, antiOverlap: false);
		}
	}

	public static void PlayVoice(AudioClip clip)
	{
		if (clip != null && AudioManager.Instance != null)
		{
			AudioManager.Instance.PlayVoiceSfx(clip);
		}
	}
}
