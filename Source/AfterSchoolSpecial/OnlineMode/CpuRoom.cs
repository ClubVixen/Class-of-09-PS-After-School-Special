using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// TESTING ONLY (shown while <see cref="OnlineConfig.ShowTestTools"/> is true): a room on the
/// online room list where CPU players take the seats, to show the lobby system working without
/// a second person.
///
/// The host opens it from the room list (HOST CPU ROOM). The room is listed on the lobby server
/// like any other (tagged CPU, nobody else can join it), with its own room chat. CPU players join
/// with ADD CPU, chat a little, and play by the room's rules: best-of series, speed, and the next
/// game starting by itself. The host can take the left seat and play, or step out to watch two
/// CPUs while staying the host.
///
/// The matches run on Battle mode's match setup (BattleModeManager) on this PC, not over the
/// network: other people see the room in the list and its chat, but they can't watch the boards.
/// </summary>
public class CpuRoom : MonoBehaviour
{
	private const float GameOverDelay = 4.5f;

	private const float NextGameDelay = 6f;

	private static readonly string[] CpuNames = { "Mochi", "Pixel", "Static", "Juniper", "Echo", "Nova", "Pebble", "Rook", "Saffron", "Bramble", "Kiwi", "Domino" };

	private static readonly string[] HelloLines = { "hi!", "hey everyone", "ready when you are", "glhf", "hello hello" };

	private static readonly string[] WinLines = { "gg!", "that was close", "gg, fun one", "got lucky there", "gg wp" };

	private static readonly string[] LoseLines = { "gg", "nice chain", "rematch?", "next one's mine", "wp" };

	private class CpuPlayer
	{
		public string Name;

		public int Fighter;

		public int Skill;
	}

	private class SeatView
	{
		public Image Icon;

		public TextMeshProUGUI Name;

		public TextMeshProUGUI Fighter;

		public TextMeshProUGUI Skill;

		public GameObject FighterRow;

		public GameObject SkillRow;

		public GameObject AddButton;

		public GameObject RemoveButton;

		public TextMeshProUGUI Wins;
	}

	public static bool Active => s_instance != null;

	/// <summary>A match of the room is on screen.</summary>
	public static bool InMatch => s_instance != null && s_instance.m_inMatch;

	/// <summary>The host stepped out of the seats and is watching.</summary>
	public static bool HostWatching => s_instance != null && !s_instance.m_hostSeated;

	/// <summary>The room chat stays out of the way while a settings panel is open.</summary>
	public static bool ChatHidden => s_instance == null || GameSettingsPanel.IsOpen;

	/// <summary>Raised when the room closes (the room list reconnects to the lobby).</summary>
	public static event Action Closed;

	private static CpuRoom s_instance;

	private static FieldInfo s_startSpeedField;

	private OnlineLobbyClient m_lobby;

	private OnlineChatPanel m_chat;

	private TMP_FontAsset m_font;

	private string m_title;

	private LobbyRules m_rules;

	private List<BattleFighter> m_roster = new List<BattleFighter>();

	private CampaignAllDataSO m_campaign;

	/// <summary>Seat 0 is the left board (P1), seat 1 the right board.</summary>
	private readonly CpuPlayer[] m_seats = new CpuPlayer[2];

	private bool m_hostSeated = true;

	private int m_hostFighter;

	private readonly int[] m_seriesWins = new int[2];

	private int m_game;

	private bool m_inMatch;

	private bool m_matchStarted;

	private bool m_starting;

	private float m_lostAt = -1f;

	private bool m_resultShown;

	private float m_nextGameAt = -1f;

	private bool m_seriesOver;

	private bool m_listed;

	private bool m_leftMenus;

	private int m_savedDifficulty;

	private bool m_savedStyles;

	private bool m_savedCpuTheme;

	private bool m_holdingInput;

	private bool m_previousSuppress;

	private Canvas m_roomCanvas;

	private TextMeshProUGUI m_titleLabel;

	private TextMeshProUGUI m_rulesLabel;

	private TextMeshProUGUI m_status;

	private TextMeshProUGUI m_bestOfLabel;

	private TextMeshProUGUI m_speedLabel;

	private TextMeshProUGUI m_watchLabel;

	private TextMeshProUGUI m_seatButtonLabel;

	private GameObject m_startButton;

	private readonly SeatView[] m_views = new SeatView[2];

	private Canvas m_hudCanvas;

	private TextMeshProUGUI m_hud;

	private CanvasGroup m_hudGroup;

	private float m_hudShownAt;

	private GameObject m_resultPanel;

	private TextMeshProUGUI m_resultTitle;

	private TextMeshProUGUI m_resultSub;

	private TextMeshProUGUI m_resultCountdown;

	private GameObject m_nextButton;

	private int m_hidePressAnyKeyFrames;

	// ------------------------------------------------------------------ opening and closing

	/// <summary>Opens the room (from the room list). Rules come from the list's host panel.</summary>
	public static void Open(string title, LobbyRules rules, TMP_FontAsset font)
	{
		if (s_instance != null)
		{
			return;
		}
		List<BattleFighter> roster = StandardRoster();
		if (roster.Count == 0)
		{
			Debug.LogWarning("[Online] CPU room: no characters found.");
			return;
		}
		GameObject go = new GameObject("CpuRoom");
		DontDestroyOnLoad(go);
		CpuRoom room = go.AddComponent<CpuRoom>();
		s_instance = room;
		room.m_title = title;
		room.m_rules = rules != null ? rules.Copy() : new LobbyRules();
		room.m_font = font;
		room.m_roster = roster;
		foreach (CampaignAllDataSO c in Resources.FindObjectsOfTypeAll<CampaignAllDataSO>())
		{
			room.m_campaign = c;
			break;
		}
		room.m_hostFighter = UnityEngine.Random.Range(0, roster.Count);
		room.Begin();
	}

	private static List<BattleFighter> StandardRoster()
	{
		DataHolder holder = null;
		foreach (DataHolder h in Resources.FindObjectsOfTypeAll<DataHolder>())
		{
			holder = h;
			break;
		}
		return holder == null ? new List<BattleFighter>() : BattleRoster.Build(holder, null).FindAll(f => f != null && !f.IsCustom);
	}

	private void Begin()
	{
		BattleUI.EnsureEventSystem(transform, allowActiveScene: true);
		m_lobby = gameObject.AddComponent<OnlineLobbyClient>();
		m_lobby.MessageReceived += OnLobbyMessage;
		m_lobby.Disconnected += OnLobbyDisconnected;
		GameObject chatGo = new GameObject("CpuRoomChat");
		chatGo.transform.SetParent(transform, worldPositionStays: false);
		m_chat = chatGo.AddComponent<OnlineChatPanel>();
		m_chat.Init(m_lobby, m_font);
		m_chat.CpuRoomMode = true;
		m_chat.InRoom = true;
		m_chat.IsHost = true;
		BuildRoom();
		BuildHud();
		BuildResultPanel();
		ShowRoom(true);
		m_chat.AddNote("CPU room \"" + m_title + "\" is open. Add CPU players, then press START.");
		m_lobby.Connect(OnlineConfig.LobbyUrl);
		SceneManager.sceneLoaded += OnUnitySceneLoaded;
		PlayerLooks.Changed += OnLooksChanged;
	}

	private void OnLooksChanged()
	{
		if (m_lobby != null && m_lobby.Status == OnlineLobbyClient.State.Connected)
		{
			m_lobby.Send(new LobbyOut { t = "look", icon = OnlineIdentity.Icon, bg = PlayerLooks.BackgroundId, blocks = PlayerLooks.BlockSchemeIndex });
		}
		RefreshRoom();
	}

	private void CloseRoom()
	{
		if (SceneLoader.Instance != null && SceneLoader.Instance.IsLoading)
		{
			return;
		}
		bool leftMenus = m_leftMenus;
		RestorePrefs();
		if (m_lobby != null)
		{
			if (m_listed)
			{
				m_lobby.Send(new LobbyOut { t = "unhost" });
			}
			m_lobby.Disconnect();
		}
		ReleaseInput();
		Destroy(gameObject);
		if (leftMenus)
		{
			// Matches were played: back to the online room list the same way the netcode does.
			GameManager gm = GameManager.Instance != null ? GameManager.Instance : FindFirstObjectByType<GameManager>();
			if (gm != null)
			{
				gm.OutOfGamemodeDestroy();
			}
			Time.timeScale = 1f;
			if (PersistentInputReader.Instance != null)
			{
				PersistentInputReader.Instance.ClearAllSubscriptions();
				PersistentInputReader.Instance.SetSupressAllEvents(shouldSupressEvents: false);
			}
			OnlineSession.ReopenRoomList = true;
			SceneLoader.Instance.LoadSceneByEnumRegularFadeNoWater(AllGameScenes.MultiplayerMenu);
		}
	}

	private void OnDestroy()
	{
		SceneManager.sceneLoaded -= OnUnitySceneLoaded;
		PlayerLooks.Changed -= OnLooksChanged;
		if (SceneLoader.Instance != null)
		{
			SceneLoader.Instance.SceneLoadedEvent.RemoveListener(OnMatchSceneLoaded);
		}
		if (s_instance == this)
		{
			s_instance = null;
			Closed?.Invoke();
		}
	}

	/// <summary>If the game itself goes to the main menu (pause menu), the room closes with it.</summary>
	private void OnUnitySceneLoaded(Scene scene, LoadSceneMode mode)
	{
		if (m_leftMenus && scene.buildIndex == (int)AllGameScenes.MainMenu)
		{
			RestorePrefs();
			if (m_listed && m_lobby != null)
			{
				m_lobby.Send(new LobbyOut { t = "unhost" });
			}
			m_lobby?.Disconnect();
			ReleaseInput();
			Destroy(gameObject);
		}
	}

	private void RestorePrefs()
	{
		if (!m_leftMenus)
		{
			return;
		}
		PlayerPrefs.SetInt(BattleModeManager.PREF_DIFFICULTY, m_savedDifficulty);
		PlayerPrefs.SetInt(BattleModeManager.PREF_STYLES, m_savedStyles ? 1 : 0);
		PlayerPrefs.SetInt(BattleModeManager.PREF_MUSIC, m_savedCpuTheme ? 1 : 0);
		foreach (KeyValuePair<string, int> pref in m_extraPrefs)
		{
			if (pref.Value == int.MinValue)
			{
				PlayerPrefs.DeleteKey(pref.Key);
			}
			else
			{
				PlayerPrefs.SetInt(pref.Key, pref.Value);
			}
		}
		PlayerPrefs.Save();
	}

	// ------------------------------------------------------------------ lobby

	private void OnLobbyMessage(LobbyIn msg)
	{
		switch (msg.t)
		{
		case "welcome":
			m_chat.MyPid = msg.pid;
			m_chat.Online = true;
			m_chat.SendSavedBlocks();
			OnlineIdentity.SetRecord(msg.wins, msg.losses, msg.draws);
			m_lobby.Send(new LobbyOut { t = "host", title = m_title, mode = "casual", demo = true, rules = m_rules.Copy() });
			break;
		case "hosted":
			m_listed = true;
			m_chat.AddNote("Listed on the room list as a CPU room. People online can see it and chat here.");
			SendUpdate();
			break;
		case "history":
			m_chat.AddHistory(msg.ch, msg.lines);
			break;
		case "chat":
			m_chat.AddLine(msg.ch, msg.from, msg.pid, msg.role, msg.text, msg.system);
			break;
		case "profile":
			m_chat.ShowProfile(msg);
			break;
		case "reported":
			m_chat.AddNote(msg.msg);
			break;
		case "error":
			if (msg.code == "bad_player")
			{
				m_chat.ProfileFailed(msg.msg);
			}
			else if (msg.code == "bad_code")
			{
				m_chat.AddNote("The lobby server needs its update before it can list CPU rooms. The room still works here.");
			}
			else if (!string.IsNullOrEmpty(msg.msg))
			{
				m_chat.AddNote(msg.msg);
			}
			break;
		}
	}

	private void OnLobbyDisconnected(string reason)
	{
		m_listed = false;
		m_chat.Online = false;
		if (s_instance == this)
		{
			m_chat.AddNote("Not connected to the room list. The CPU room still works here.");
		}
	}

	private void SendUpdate()
	{
		if (m_listed && m_lobby != null && m_lobby.Status == OnlineLobbyClient.State.Connected)
		{
			m_lobby.Send(new LobbyOut { t = "update", players = SeatedCount(), inMatch = m_inMatch, rules = m_rules.Copy() });
		}
	}

	// ------------------------------------------------------------------ seats

	private int SeatedCount()
	{
		int n = 0;
		for (int i = 0; i < 2; i++)
		{
			if (SeatTaken(i))
			{
				n++;
			}
		}
		return n;
	}

	private bool SeatTaken(int seat)
	{
		return (seat == 0 && m_hostSeated) || m_seats[seat] != null;
	}

	private void AddCpu(int seat)
	{
		if (SeatTaken(seat) || m_inMatch)
		{
			return;
		}
		List<string> free = new List<string>(CpuNames);
		foreach (CpuPlayer p in m_seats)
		{
			if (p != null)
			{
				free.Remove(p.Name);
			}
		}
		CpuPlayer cpu = new CpuPlayer
		{
			Name = free[UnityEngine.Random.Range(0, free.Count)],
			Fighter = UnityEngine.Random.Range(0, m_roster.Count),
			Skill = UnityEngine.Random.Range(1, BattleModeManager.Difficulties.Length)
		};
		m_seats[seat] = cpu;
		m_seriesWins[0] = m_seriesWins[1] = 0;
		m_chat.AddLine(OnlineChatPanel.RoomChannel, "", "", "", "CPU " + cpu.Name + " joined.", true);
		StartCoroutine(SayLater(cpu, HelloLines, 1.2f));
		SendUpdate();
		RefreshRoom();
	}

	private void RemoveCpu(int seat)
	{
		CpuPlayer cpu = m_seats[seat];
		if (cpu == null || m_inMatch)
		{
			return;
		}
		m_seats[seat] = null;
		m_seriesWins[0] = m_seriesWins[1] = 0;
		m_chat.AddLine(OnlineChatPanel.RoomChannel, "", "", "", "CPU " + cpu.Name + " left.", true);
		SendUpdate();
		RefreshRoom();
	}

	/// <summary>The host steps out to watch, or takes the left seat to play.</summary>
	private void ToggleHostSeat()
	{
		if (m_inMatch)
		{
			return;
		}
		if (m_hostSeated)
		{
			m_hostSeated = false;
			m_chat.AddLine(OnlineChatPanel.RoomChannel, "", "", "", OnlineIdentity.Name + " (host) is watching.", true);
		}
		else
		{
			if (m_seats[0] != null)
			{
				if (m_seats[1] == null)
				{
					// Slide the left CPU over so the host plays the left board.
					m_seats[1] = m_seats[0];
				}
				else
				{
					m_chat.AddLine(OnlineChatPanel.RoomChannel, "", "", "", "CPU " + m_seats[0].Name + " gave up the seat.", true);
				}
				m_seats[0] = null;
			}
			m_hostSeated = true;
			m_chat.AddLine(OnlineChatPanel.RoomChannel, "", "", "", OnlineIdentity.Name + " (host) took a seat.", true);
		}
		m_seriesWins[0] = m_seriesWins[1] = 0;
		SendUpdate();
		RefreshRoom();
	}

	private void StepFighter(int seat, int delta)
	{
		if (m_inMatch || m_roster.Count == 0)
		{
			return;
		}
		if (seat == 0 && m_hostSeated)
		{
			m_hostFighter = (m_hostFighter + delta + m_roster.Count) % m_roster.Count;
		}
		else if (m_seats[seat] != null)
		{
			m_seats[seat].Fighter = (m_seats[seat].Fighter + delta + m_roster.Count) % m_roster.Count;
		}
		RefreshRoom();
	}

	private void StepSkill(int seat, int delta)
	{
		CpuPlayer cpu = m_seats[seat];
		if (cpu == null || m_inMatch)
		{
			return;
		}
		int n = BattleModeManager.Difficulties.Length;
		cpu.Skill = (cpu.Skill + delta + n) % n;
		RefreshRoom();
	}

	private void StepBestOf(int delta)
	{
		int[] options = { 1, 3, 5, 7 };
		int i = Array.IndexOf(options, m_rules.bestOf);
		m_rules.bestOf = options[(Mathf.Max(0, i) + delta + options.Length) % options.Length];
		m_seriesWins[0] = m_seriesWins[1] = 0;
		SendUpdate();
		RefreshRoom();
	}

	private void StepSpeed(int delta)
	{
		m_rules.speed = Mathf.Clamp(m_rules.speed + delta, 1, 20);
		SendUpdate();
		RefreshRoom();
	}

	private IEnumerator SayLater(CpuPlayer cpu, string[] lines, float delay)
	{
		yield return new WaitForSecondsRealtime(delay);
		if (cpu != null && (cpu == m_seats[0] || cpu == m_seats[1]))
		{
			m_chat.AddLine(OnlineChatPanel.RoomChannel, "CPU " + cpu.Name, "", "cpu", lines[UnityEngine.Random.Range(0, lines.Length)], false);
		}
	}

	private string SeatName(int seat)
	{
		if (seat == 0 && m_hostSeated)
		{
			return OnlineIdentity.Name;
		}
		return m_seats[seat] != null ? "CPU " + m_seats[seat].Name : "";
	}

	private BattleFighter SeatFighter(int seat)
	{
		int index = seat == 0 && m_hostSeated ? m_hostFighter : (m_seats[seat] != null ? m_seats[seat].Fighter : 0);
		return m_roster[Mathf.Clamp(index, 0, m_roster.Count - 1)];
	}

	// ------------------------------------------------------------------ matches

	private void StartSeriesFromRoom()
	{
		if (SeatedCount() < 2 || m_inMatch)
		{
			SetStatus("Both seats need a player. Press ADD CPU.");
			return;
		}
		if (m_seriesOver || m_seriesWins[0] + m_seriesWins[1] == 0)
		{
			m_seriesWins[0] = m_seriesWins[1] = 0;
			m_game = 0;
		}
		m_seriesOver = false;
		StartGame();
	}

	private void StartGame()
	{
		if (SceneLoader.Instance == null || SceneLoader.Instance.IsLoading)
		{
			return;
		}
		BattleModeManager bm = BattleModeManager.EnsureInstance();
		bool first = !m_leftMenus;
		if (first)
		{
			m_savedDifficulty = PlayerPrefs.GetInt(BattleModeManager.PREF_DIFFICULTY, 1);
			m_savedStyles = PlayerPrefs.GetInt(BattleModeManager.PREF_STYLES, 1) == 1;
			m_savedCpuTheme = PlayerPrefs.GetInt(BattleModeManager.PREF_MUSIC, 0) == 1;
			SaveExtraPrefs();
			m_leftMenus = true;
			// Leaving the online menus for the match scene: the menus' own objects go.
			OnlineSession.ReopenRoomList = false;
			if (RelayManager.Instance != null)
			{
				Destroy(RelayManager.Instance.gameObject);
			}
		}
		// The room's rules decide the speed, so the characters' own pace is off here.
		bm.UsePlayStyles = false;
		bm.UseCpuTheme = false;
		bm.DifficultyIndex = 1;
		// Battle mode's own CPU vs CPU switch, where this build has it: the left board is a CPU
		// when the host watches.
		SetBattleField(bm, "CpuVsCpu", !m_hostSeated);
		BattleFighter left = SeatFighter(0);
		BattleFighter right = SeatFighter(1);
		m_game++;
		m_inMatch = true;
		m_matchStarted = false;
		m_starting = true;
		m_lostAt = -1f;
		m_resultShown = false;
		m_nextGameAt = -1f;
		ReleaseInput();
		ShowRoom(false);
		m_resultPanel.SetActive(false);
		SendUpdate();
		SceneLoader.Instance.SceneLoadedEvent.RemoveListener(OnMatchSceneLoaded);
		SceneLoader.Instance.SceneLoadedEvent.AddListener(OnMatchSceneLoaded);
		if (first)
		{
			bm.StartMatch(left, right, m_campaign);
		}
		else
		{
			bm.Player = left;
			bm.Cpu = right;
			bm.Rematch();
		}
	}

	private void OnMatchSceneLoaded()
	{
		SceneLoader.Instance.SceneLoadedEvent.RemoveListener(OnMatchSceneLoaded);
		// Mark the CPU boards now, before Battle mode's Setup() runs in this same event: a board
		// that isn't a CPU at Setup throws its move search away (CPUSearch.OnGameStarted).
		foreach (PodManager pod in FindObjectsByType<PodManager>(FindObjectsSortMode.None))
		{
			int seat = pod.ISPLAYER1 ? 0 : 1;
			if (m_seats[seat] != null)
			{
				pod.IsControlledByCPU = true;
			}
		}
		StartCoroutine(SetUpBoards());
	}

	private IEnumerator SetUpBoards()
	{
		// Battle mode sets the pods up in the same scene-loaded event; take over a frame later.
		yield return null;
		if (s_startSpeedField == null)
		{
			s_startSpeedField = typeof(GameLoop).GetField("m_startingSpeedLv", BindingFlags.Instance | BindingFlags.NonPublic);
		}
		GameManager.Instance.SelectedSpeedLevel = m_rules.speed;
		foreach (PodManager pod in FindObjectsByType<PodManager>(FindObjectsSortMode.None))
		{
			int seat = pod.ISPLAYER1 ? 0 : 1;
			if (m_seats[seat] != null)
			{
				pod.IsControlledByCPU = true;
				pod.SetAiDifficulty(BattleModeManager.Difficulties[m_seats[seat].Skill].CpuLevel);
			}
			if (pod.GameLoop != null)
			{
				pod.GameLoop.SpeedLv = m_rules.speed;
				s_startSpeedField?.SetValue(pod.GameLoop, m_rules.speed);
			}
		}
		if (ExtraElementsManager.Instance != null && ExtraElementsManager.Instance.STAGE_TEXT != null)
		{
			ExtraElementsManager.Instance.STAGE_TEXT.text = "game " + m_game + " \n speed " + m_rules.speed;
		}
		m_starting = false;
		m_matchStarted = true;
		ShowHud();
	}

	private void Update()
	{
		UpdateHud();
		if (!m_inMatch)
		{
			if (m_roomCanvas != null && m_roomCanvas.gameObject.activeSelf)
			{
				HoldInput();
			}
			return;
		}
		HideBattleResults();
		Keyboard kb = Keyboard.current;
		if (!m_hostSeated)
		{
			// Watching: keys must not move the left board's cursor (the CPU plays it).
			PersistentInputReader reader = PersistentInputReader.Instance;
			if (reader != null && !reader.IsSupressing && !GameSettingsPanel.IsOpen)
			{
				reader.SetSupressAllEvents(shouldSupressEvents: true);
			}
			if (kb != null && kb.escapeKey.wasPressedThisFrame && m_matchStarted && !m_resultShown)
			{
				// Back to the room; this game doesn't count.
				m_game = Mathf.Max(0, m_game - 1);
				BackToRoom();
				return;
			}
		}
		if (m_starting || !m_matchStarted || SceneLoader.Instance == null || SceneLoader.Instance.IsLoading)
		{
			return;
		}
		if (m_resultShown)
		{
			if (m_nextGameAt > 0f)
			{
				int left = Mathf.CeilToInt(m_nextGameAt - Time.unscaledTime);
				m_resultCountdown.text = left > 0 ? "Next game in " + left + "..." : "";
				if (Time.unscaledTime >= m_nextGameAt)
				{
					m_nextGameAt = -1f;
					StartGame();
				}
			}
			else if (m_seriesOver && kb != null && (kb.enterKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame))
			{
				BackToRoom();
			}
			return;
		}
		bool leftLost = false;
		bool rightLost = false;
		foreach (PodManager pod in FindObjectsByType<PodManager>(FindObjectsSortMode.None))
		{
			if (pod.GameLoop != null && pod.GameLoop.Lost)
			{
				if (pod.ISPLAYER1)
				{
					leftLost = true;
				}
				else
				{
					rightLost = true;
				}
			}
		}
		if (!leftLost && !rightLost)
		{
			return;
		}
		if (m_lostAt < 0f)
		{
			m_lostAt = Time.unscaledTime;
		}
		if (Time.unscaledTime - m_lostAt >= GameOverDelay)
		{
			EndGame(leftLost && rightLost ? -1 : (leftLost ? 1 : 0));
		}
	}

	/// <summary>Battle mode's own results card ("YOU WIN", Rematch...) isn't used in the room.</summary>
	private void HideBattleResults()
	{
		BattleModeManager bm = BattleModeManager.Instance;
		if (bm == null)
		{
			return;
		}
		Transform card = bm.transform.Find("BattleResultsCanvas");
		if (card != null && card.gameObject.activeSelf)
		{
			card.gameObject.SetActive(false);
		}
		if (m_resultShown && m_hidePressAnyKeyFrames++ % 10 == 0)
		{
			foreach (TMP_Text text in FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
			{
				if (text != null && text.gameObject.activeSelf && text.text != null && text.text.IndexOf("any key", StringComparison.OrdinalIgnoreCase) >= 0)
				{
					text.gameObject.SetActive(false);
				}
			}
		}
	}

	private void EndGame(int winnerSeat)
	{
		m_resultShown = true;
		if (winnerSeat >= 0)
		{
			m_seriesWins[winnerSeat]++;
		}
		int need = m_rules.bestOf / 2 + 1;
		m_seriesOver = m_seriesWins[0] >= need || m_seriesWins[1] >= need;
		string score = m_seriesWins[0] + " - " + m_seriesWins[1];
		if (winnerSeat < 0)
		{
			m_resultTitle.text = "DRAW";
			m_resultTitle.color = Color.white;
		}
		else
		{
			m_resultTitle.text = SeatName(winnerSeat).ToUpperInvariant() + (m_seriesOver ? " WINS THE SERIES" : " WINS");
			m_resultTitle.color = winnerSeat == 0 ? BattleUI.P1Blue : BattleUI.CpuRed;
		}
		string series = m_rules.bestOf == 1 ? "Single match" : "Best of " + m_rules.bestOf + "  ·  " + SeatName(0) + " " + score + " " + SeatName(1);
		m_resultSub.text = "Game " + m_game + "  ·  " + series;
		m_resultCountdown.text = "";
		bool autoNext = !m_seriesOver && m_rules.rematch;
		m_nextGameAt = autoNext ? Time.unscaledTime + NextGameDelay : -1f;
		m_nextButton.SetActive(!m_seriesOver && !autoNext);
		if (m_seriesOver)
		{
			m_resultCountdown.text = "Enter: back to the room";
		}
		m_resultPanel.SetActive(true);
		ReleaseInput();
		for (int seat = 0; seat < 2; seat++)
		{
			CpuPlayer cpu = m_seats[seat];
			if (cpu != null)
			{
				StartCoroutine(SayLater(cpu, seat == winnerSeat ? WinLines : LoseLines, 0.8f + seat * 0.9f));
			}
		}
		if (m_chat != null)
		{
			m_chat.OpenAtMatchEnd();
		}
	}

	private void BackToRoom()
	{
		m_inMatch = false;
		m_matchStarted = false;
		m_resultShown = false;
		m_nextGameAt = -1f;
		m_resultPanel.SetActive(false);
		if (PersistentInputReader.Instance != null)
		{
			PersistentInputReader.Instance.SetSupressAllEvents(shouldSupressEvents: false);
		}
		if (m_seriesOver)
		{
			m_seriesWins[0] = m_seriesWins[1] = 0;
			m_game = 0;
			m_seriesOver = false;
		}
		ShowRoom(true);
		SendUpdate();
	}

	private readonly Dictionary<string, int> m_extraPrefs = new Dictionary<string, int>();

	/// <summary>Battle mode settings that some builds have (CPU vs CPU), saved so the room can put them back.</summary>
	private void SaveExtraPrefs()
	{
		foreach (string name in new[] { "PREF_CPU_VS_CPU", "PREF_LEFT_DIFFICULTY" })
		{
			FieldInfo f = typeof(BattleModeManager).GetField(name, BindingFlags.Public | BindingFlags.Static);
			string key = f != null ? f.GetValue(null) as string : null;
			if (!string.IsNullOrEmpty(key))
			{
				// int.MinValue = the key didn't exist: delete it again afterwards.
				m_extraPrefs[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetInt(key) : int.MinValue;
			}
		}
	}

	private static void SetBattleField(BattleModeManager bm, string name, object value)
	{
		FieldInfo f = typeof(BattleModeManager).GetField(name, BindingFlags.Public | BindingFlags.Instance);
		if (f != null && f.FieldType == value.GetType())
		{
			f.SetValue(bm, value);
		}
	}

	// ------------------------------------------------------------------ input

	/// <summary>While the room screen is up, the menu behind it must not react to keys.</summary>
	private void HoldInput()
	{
		PersistentInputReader reader = PersistentInputReader.Instance;
		if (m_holdingInput || reader == null || GameSettingsPanel.IsOpen)
		{
			return;
		}
		m_previousSuppress = reader.IsSupressing;
		reader.SetSupressAllEvents(shouldSupressEvents: true);
		m_holdingInput = true;
	}

	private void ReleaseInput()
	{
		if (!m_holdingInput)
		{
			return;
		}
		m_holdingInput = false;
		PersistentInputReader reader = PersistentInputReader.Instance;
		if (reader != null)
		{
			reader.SetSupressAllEvents(m_previousSuppress);
		}
	}

	// ------------------------------------------------------------------ UI: room

	private void ShowRoom(bool show)
	{
		m_roomCanvas.gameObject.SetActive(show);
		if (show)
		{
			RefreshRoom();
			OnlineMusic.Play();
		}
		else
		{
			ReleaseInput();
		}
	}

	private void SetStatus(string text)
	{
		m_status.text = text;
	}

	private void RefreshRoom()
	{
		if (m_roomCanvas == null)
		{
			return;
		}
		m_titleLabel.text = m_title + "  ·  CPU ROOM";
		m_bestOfLabel.text = m_rules.bestOf == 1 ? "SINGLE MATCH" : "BEST OF " + m_rules.bestOf;
		m_speedLabel.text = "SPEED " + m_rules.speed;
		m_rulesLabel.text = (m_rules.rematch ? "Next game starts by itself" : "Host starts each game") + "  ·  " + (m_rules.watchers ? "watchers on" : "no watchers");
		for (int seat = 0; seat < 2; seat++)
		{
			SeatView v = m_views[seat];
			bool host = seat == 0 && m_hostSeated;
			CpuPlayer cpu = m_seats[seat];
			bool taken = host || cpu != null;
			BattleFighter f = taken ? SeatFighter(seat) : null;
			v.Name.text = taken ? SeatName(seat) + (host ? "  (HOST)" : "") : "EMPTY SEAT";
			v.Name.color = taken ? Color.white : new Color(1f, 1f, 1f, 0.45f);
			v.Fighter.text = f != null ? f.Name.ToUpperInvariant() : "";
			v.FighterRow.SetActive(taken);
			v.SkillRow.SetActive(cpu != null);
			v.Skill.text = cpu != null ? "SKILL: " + BattleModeManager.Difficulties[cpu.Skill].Name.ToUpperInvariant() : "";
			v.AddButton.SetActive(!taken);
			v.RemoveButton.SetActive(cpu != null);
			v.Wins.text = taken && m_seriesWins[0] + m_seriesWins[1] > 0 ? "Series wins: " + m_seriesWins[seat] : "";
			if (host)
			{
				PlayerLooks.SetIcon(v.Icon, OnlineIdentity.Icon);
			}
			else
			{
				PlayerLooks.SetIconSprite(v.Icon, f != null ? f.GridIcon : null);
			}
		}
		m_watchLabel.text = m_hostSeated ? "WATCHING: nobody yet" : "WATCHING: " + OnlineIdentity.Name + " (host)";
		m_seatButtonLabel.text = m_hostSeated ? "STEP OUT AND WATCH" : "TAKE A SEAT";
		bool ready = SeatedCount() == 2;
		m_startButton.GetComponent<Button>().interactable = ready;
		SetStatus(ready ? (m_hostSeated ? "You play the left board against the CPU. Press START." : "Two CPUs will play while you watch. Press START.") : "Waiting for players. Press ADD CPU to fill a seat.");
	}

	private void BuildRoom()
	{
		m_roomCanvas = BattleUI.Canvas("CpuRoomCanvas", transform, 310, overlay: true);
		Transform root = m_roomCanvas.transform;
		Image backdrop = BattleUI.Image("Backdrop", root, Vector2.zero, new Vector2(1920f, 1080f), BattleUI.VerticalGradient(BattleUI.Navy, BattleUI.DeepPurple, "battlebg"), Color.white);
		backdrop.raycastTarget = true;
		Image grid = BattleUI.Image("GridLines", root, Vector2.zero, new Vector2(1920f, 1080f), BattleUI.GridLines(), new Color(0.6f, 0.55f, 1f, 0.07f));
		grid.type = Image.Type.Tiled;
		BattleUI.Image("RingA", root, new Vector2(0f, 60f), new Vector2(1150f, 1150f), BattleUI.Ring(512, 5f), new Color(0.55f, 0.5f, 1f, 0.14f));

		m_titleLabel = Label(root, new Vector2(0f, 478f), new Vector2(1300f, 80f), "", 56f, BattleUI.Gold, TextAlignmentOptions.Center);
		m_titleLabel.overflowMode = TextOverflowModes.Ellipsis;
		m_status = Label(root, new Vector2(0f, 420f), new Vector2(1200f, 36f), "", 24f, new Color(1f, 1f, 1f, 0.85f), TextAlignmentOptions.Center);

		// Rules (the host can change them in the room).
		m_bestOfLabel = Stepper(root, new Vector2(-260f, 350f), StepBestOf);
		m_speedLabel = Stepper(root, new Vector2(260f, 350f), StepSpeed);
		m_rulesLabel = Label(root, new Vector2(0f, 300f), new Vector2(1000f, 30f), "", 20f, BattleUI.Lilac, TextAlignmentOptions.Center);

		for (int seat = 0; seat < 2; seat++)
		{
			m_views[seat] = BuildSeat(root, seat, new Vector2(seat == 0 ? -330f : 330f, 70f));
		}
		Label(root, new Vector2(0f, 90f), new Vector2(120f, 80f), "VS", 64f, BattleUI.Gold, TextAlignmentOptions.Center);

		m_watchLabel = Label(root, new Vector2(150f, -200f), new Vector2(900f, 36f), "", 24f, new Color(1f, 1f, 1f, 0.75f), TextAlignmentOptions.Center);
		Button seatButton = BattleUI.PillButton("SeatButton", root, new Vector2(-30f, -280f), new Vector2(360f, 64f), "", 26f, m_font, out Image _, out m_seatButtonLabel);
		seatButton.onClick.AddListener(ToggleHostSeat);
		Button start = BattleUI.PillButton("StartButton", root, new Vector2(370f, -280f), new Vector2(360f, 64f), "START", 32f, m_font, out Image startBg, out TextMeshProUGUI _);
		startBg.color = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.4f);
		start.onClick.AddListener(StartSeriesFromRoom);
		m_startButton = start.gameObject;
		Button profile = BattleUI.PillButton("ProfileButton", root, new Vector2(-30f, -365f), new Vector2(360f, 54f), "EDIT PROFILE", 24f, m_font, out Image _, out TextMeshProUGUI _);
		profile.onClick.AddListener(() =>
		{
			ReleaseInput();
			GameSettingsPanel.Open(onDone: RefreshRoom);
		});
		Button close = BattleUI.PillButton("CloseButton", root, new Vector2(370f, -365f), new Vector2(360f, 54f), "CLOSE ROOM", 24f, m_font, out Image closeBg, out TextMeshProUGUI _);
		closeBg.color = new Color(BattleUI.CpuRed.r, BattleUI.CpuRed.g, BattleUI.CpuRed.b, 0.35f);
		close.onClick.AddListener(CloseRoom);
		Label(root, new Vector2(170f, -440f), new Vector2(900f, 30f), "Test room: the CPUs play on this PC. Others see it on the room list and can chat, but can't join.", 18f, new Color(1f, 1f, 1f, 0.45f), TextAlignmentOptions.Center);
		// (Room chat sits in the bottom-left corner; OnlineChatPanel places itself there.)
	}

	private SeatView BuildSeat(Transform root, int seat, Vector2 pos)
	{
		SeatView v = new SeatView();
		Color accent = seat == 0 ? BattleUI.P1Blue : BattleUI.CpuRed;
		Vector2 size = new Vector2(520f, 400f);
		Image card = BattleUI.Image("Seat" + seat, root, pos, size, BattleUI.RoundedRect(), new Color(accent.r, accent.g, accent.b, 0.18f), sliced: true);
		card.raycastTarget = false;
		BattleUI.Image("Ring", card.transform, Vector2.zero, size, BattleUI.RoundedRing(), new Color(accent.r, accent.g, accent.b, 0.7f), sliced: true).raycastTarget = false;
		Transform t = card.transform;
		Label(t, new Vector2(0f, 170f), new Vector2(480f, 30f), seat == 0 ? "LEFT BOARD" : "RIGHT BOARD", 20f, accent, TextAlignmentOptions.Center);
		v.Icon = PlayerLooks.IconView("Icon", t, new Vector2(-170f, 80f), 120f);
		v.Name = Label(t, new Vector2(70f, 100f), new Vector2(340f, 50f), "", 32f, Color.white, TextAlignmentOptions.Left);
		v.Name.overflowMode = TextOverflowModes.Ellipsis;
		v.Wins = Label(t, new Vector2(70f, 55f), new Vector2(340f, 30f), "", 20f, BattleUI.Gold, TextAlignmentOptions.Left);

		RectTransform fighterRow = BattleUI.Rect("FighterRow", t, new Vector2(0f, -30f), new Vector2(480f, 56f));
		v.FighterRow = fighterRow.gameObject;
		v.Fighter = Stepper(fighterRow, Vector2.zero, d => StepFighter(seat, d));
		RectTransform skillRow = BattleUI.Rect("SkillRow", t, new Vector2(0f, -95f), new Vector2(480f, 56f));
		v.SkillRow = skillRow.gameObject;
		v.Skill = Stepper(skillRow, Vector2.zero, d => StepSkill(seat, d));

		Button add = BattleUI.PillButton("AddCpu", t, new Vector2(0f, -40f), new Vector2(300f, 70f), "ADD CPU", 30f, m_font, out Image addBg, out TextMeshProUGUI _);
		addBg.color = new Color(accent.r, accent.g, accent.b, 0.45f);
		add.onClick.AddListener(() => AddCpu(seat));
		v.AddButton = add.gameObject;
		Button remove = BattleUI.PillButton("RemoveCpu", t, new Vector2(0f, -160f), new Vector2(220f, 46f), "REMOVE", 22f, m_font, out Image _, out TextMeshProUGUI _);
		remove.onClick.AddListener(() => RemoveCpu(seat));
		v.RemoveButton = remove.gameObject;
		return v;
	}

	// ------------------------------------------------------------------ UI: in the match

	private void BuildHud()
	{
		m_hudCanvas = BattleUI.Canvas("CpuRoomHud", transform, 305, overlay: true);
		m_hud = Label(m_hudCanvas.transform, new Vector2(0f, 505f), new Vector2(1400f, 44f), "", 26f, BattleUI.Gold, TextAlignmentOptions.Center);
		BattleUI.Outline(m_hud, 0.2f, Color.black);
		m_hudGroup = m_hud.gameObject.AddComponent<CanvasGroup>();
		m_hudGroup.alpha = 0f;
		m_hudGroup.blocksRaycasts = false;
	}

	/// <summary>A short line at the top when a game starts; it fades after a few seconds.</summary>
	private void ShowHud()
	{
		string series = m_rules.bestOf == 1 ? "" : "  ·  BEST OF " + m_rules.bestOf + "  ·  " + m_seriesWins[0] + "-" + m_seriesWins[1];
		string watch = m_hostSeated ? "" : "  ·  Esc: back to the room";
		m_hud.text = "GAME " + m_game + series + watch;
		m_hudShownAt = Time.unscaledTime;
	}

	private void UpdateHud()
	{
		if (m_hudGroup == null)
		{
			return;
		}
		float age = Time.unscaledTime - m_hudShownAt;
		m_hudGroup.alpha = !m_inMatch || m_resultShown || m_hudShownAt <= 0f ? 0f : Mathf.Clamp01(1f - (age - 4f) / 1f);
	}

	private void BuildResultPanel()
	{
		Canvas canvas = BattleUI.Canvas("CpuRoomResults", transform, 306, overlay: true);
		RectTransform panel = BattleUI.Rect("Result", canvas.transform, new Vector2(0f, 330f), new Vector2(1000f, 250f));
		m_resultPanel = panel.gameObject;
		Image bg = panel.gameObject.AddComponent<Image>();
		bg.sprite = BattleUI.RoundedRect();
		bg.type = Image.Type.Sliced;
		bg.color = new Color(BattleUI.Navy.r, BattleUI.Navy.g, BattleUI.Navy.b, 0.92f);
		BattleUI.Image("Ring", panel, Vector2.zero, new Vector2(1000f, 250f), BattleUI.RoundedRing(), BattleUI.Gold, sliced: true).raycastTarget = false;
		m_resultTitle = Label(panel, new Vector2(0f, 70f), new Vector2(940f, 70f), "", 48f, Color.white, TextAlignmentOptions.Center);
		m_resultTitle.enableAutoSizing = true;
		m_resultTitle.fontSizeMin = 24f;
		m_resultTitle.fontSizeMax = 48f;
		BattleUI.Outline(m_resultTitle, 0.2f, Color.black);
		m_resultSub = Label(panel, new Vector2(0f, 15f), new Vector2(940f, 36f), "", 24f, Color.white, TextAlignmentOptions.Center);
		m_resultCountdown = Label(panel, new Vector2(0f, -25f), new Vector2(940f, 30f), "", 20f, BattleUI.Lilac, TextAlignmentOptions.Center);
		Button next = BattleUI.PillButton("NextGame", panel, new Vector2(-180f, -80f), new Vector2(300f, 56f), "NEXT GAME", 26f, m_font, out Image nextBg, out TextMeshProUGUI _);
		nextBg.color = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.4f);
		next.onClick.AddListener(() =>
		{
			m_nextGameAt = -1f;
			StartGame();
		});
		m_nextButton = next.gameObject;
		Button room = BattleUI.PillButton("BackToRoom", panel, new Vector2(180f, -80f), new Vector2(300f, 56f), "BACK TO ROOM", 26f, m_font, out Image _, out TextMeshProUGUI _);
		room.onClick.AddListener(BackToRoom);
		m_resultPanel.SetActive(false);
	}

	// ------------------------------------------------------------------ helpers

	private TextMeshProUGUI Stepper(Transform root, Vector2 pos, Action<int> step)
	{
		Button left = BattleUI.PillButton("Prev", root, pos + new Vector2(-190f, 0f), new Vector2(64f, 52f), "<", 30f, m_font, out Image _, out TextMeshProUGUI _);
		left.onClick.AddListener(() => step(-1));
		Button right = BattleUI.PillButton("Next", root, pos + new Vector2(190f, 0f), new Vector2(64f, 52f), ">", 30f, m_font, out Image _, out TextMeshProUGUI _);
		right.onClick.AddListener(() => step(1));
		return Label(root, pos, new Vector2(300f, 52f), "", 24f, Color.white, TextAlignmentOptions.Center);
	}

	private TextMeshProUGUI Label(Transform parent, Vector2 pos, Vector2 size, string text, float fontSize, Color color, TextAlignmentOptions align)
	{
		TextMeshProUGUI label = BattleUI.Text("Label", parent, pos, size, text, fontSize, color, m_font, align);
		label.richText = false;
		return label;
	}
}
