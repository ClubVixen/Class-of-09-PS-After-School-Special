using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Online room list, shown over the game's host / join-code menu (scene "Matchmake").
///
/// Layout (after Master Duel's room match screen, in this game's style): chat on the left, the
/// room list in the middle, and your profile plus the "host a room" panel with its rules on the
/// right. The name is set in Settings (GameSettingsPanel); online play doesn't open without one.
///
/// Under the hood it still uses the game's Relay join codes: hosting creates a code and lists it
/// with the lobby server; joining asks the lobby for the code, then joins with it. Nobody needs to
/// see the code. "Use a join code" switches back to the original menu.
///
/// The browser is a child of RelayManager (which survives into the match), so the host's room
/// stays listed as "in match" and disappears when the host leaves online play.
/// Everything is built in code; nothing needs to be added to the scene.
/// </summary>
public class OnlineRoomBrowser : MonoBehaviour
{
	private enum Mode
	{
		Browse,
		CodeMenu,
		Hosting,
		Joining
	}

	private const int RowsPerPage = 8;

	private RelayManager m_relay;

	private OnlineLobbyClient m_lobby;

	private OnlineChatPanel m_chat;

	private TMP_FontAsset m_font;

	private Mode m_mode = Mode.Browse;

	private float m_busyUntil;

	private LobbyRoom[] m_rooms = new LobbyRoom[0];

	private int m_page;

	private string m_pendingTitle;

	private string m_pendingPassword;

	private LobbyRoom m_passwordRoom;

	private bool m_passwordWatch;

	private bool m_hostedRoom;

	private bool m_listedInMatch;

	private Canvas m_canvas;

	private GameObject m_root;

	private GameObject m_backToRooms;

	private GameObject m_passwordPanel;

	private TextMeshProUGUI m_status;

	private TextMeshProUGUI m_empty;

	private TextMeshProUGUI m_pageLabel;

	private TextMeshProUGUI m_playerName;

	private TextMeshProUGUI m_playerRecord;

	private Image m_playerIcon;

	/// <summary>The lobby server knows profile icons (an older server would refuse "look").</summary>
	private bool m_serverLooks;

	private TextMeshProUGUI m_bestOfLabel;

	private TextMeshProUGUI m_speedLabel;

	private TextMeshProUGUI m_watchersLabel;

	private TextMeshProUGUI m_roomSizeLabel;

	private readonly LobbyRules m_rules = new LobbyRules();

	private LobbyRoom m_lastClicked;

	private TMP_InputField m_titleField;

	private TMP_InputField m_passwordField;

	private TMP_InputField m_joinPasswordField;

	private TextMeshProUGUI m_joinPasswordTitle;

	private readonly List<RowView> m_rows = new List<RowView>();

	private class RowView
	{
		public GameObject Root;

		public Button Button;

		public TextMeshProUGUI Title;

		public TextMeshProUGUI Host;

		public TextMeshProUGUI Players;

		public TextMeshProUGUI Tag;

		public TextMeshProUGUI Rules;

		public LobbyRoom Room;
	}

	/// <summary>Called from RelayManager.Awake. Does nothing when no lobby server is set.</summary>
	public static void Attach(RelayManager relay)
	{
		if (relay == null || string.IsNullOrEmpty(OnlineConfig.LobbyUrl))
		{
			return;
		}
		GameObject go = new GameObject("OnlineRoomBrowser");
		go.transform.SetParent(relay.transform, worldPositionStays: false);
		OnlineRoomBrowser browser = go.AddComponent<OnlineRoomBrowser>();
		browser.m_relay = relay;
	}

	private void Start()
	{
		m_font = OnlineFonts.Modern(m_relay.MenuFont);
		m_lobby = gameObject.AddComponent<OnlineLobbyClient>();
		m_lobby.MessageReceived += OnLobbyMessage;
		m_lobby.Disconnected += OnLobbyDisconnected;
		m_relay.HostedWithCode += OnHostedWithCode;
		OnlineIdentity.NameChanged += OnNameChanged;
		PlayerLooks.Changed += OnLooksChanged;
		CpuRoom.Closed += OnCpuRoomClosed;
		OnlineGuard.LocalMatchEnded += OnLocalMatchEnded;
		if (NetworkManager.Singleton != null)
		{
			NetworkManager.Singleton.OnClientConnectedCallback += OnNetClientConnected;
			NetworkManager.Singleton.OnClientDisconnectCallback += OnNetClientDisconnected;
		}
		if (FindAnyObjectByType<EventSystem>() == null)
		{
			BattleUI.EnsureEventSystem(transform, allowActiveScene: true);
		}
		BuildUI();
		if (ShowdownMenu.PrivateCode) UseJoinCode();
		GameObject chatGo = new GameObject("OnlineChat");
		chatGo.transform.SetParent(transform, worldPositionStays: false);
		m_chat = chatGo.AddComponent<OnlineChatPanel>();
		m_chat.Init(m_lobby, m_font);
		m_chat.HostActionSent += OnChatHostAction;
		// Battle-style room / character select, and the stay-in-the-room panel after matches.
		OnlineSelectScreen.Attach(m_relay, transform, m_font);
		OnlineMatchEndPanel.Attach(m_relay, transform, m_font);
		// Host: PLAYERS button and panel to choose who plays (people in the room or a CPU).
		OnlineSeatPanel.Attach(m_relay, transform, m_font);
		// The main menu already asks for a name; this covers any other way in.
		GameSettingsPanel.RequireName(ConnectLobby, () => m_relay.ReturnToMainMenu());
	}

	private void OnDestroy()
	{
		if (m_relay != null)
		{
			m_relay.HostedWithCode -= OnHostedWithCode;
		}
		OnlineIdentity.NameChanged -= OnNameChanged;
		PlayerLooks.Changed -= OnLooksChanged;
		CpuRoom.Closed -= OnCpuRoomClosed;
		OnlineGuard.LocalMatchEnded -= OnLocalMatchEnded;
		if (NetworkManager.Singleton != null)
		{
			NetworkManager.Singleton.OnClientConnectedCallback -= OnNetClientConnected;
			NetworkManager.Singleton.OnClientDisconnectCallback -= OnNetClientDisconnected;
		}
	}

	private void Update()
	{
		bool netActive = NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;
		bool atMenu = !netActive && m_relay != null && m_relay.IsAtStartMenu;
		if ((m_mode == Mode.Hosting || m_mode == Mode.Joining) && atMenu && Time.unscaledTime > m_busyUntil)
		{
			// Hosting or joining failed and the game went back to its menu: show the list again.
			LeaveRoomChat();
			m_mode = Mode.Browse;
			RequestList();
		}
		if (m_hostedRoom && netActive && m_relay != null && m_listedInMatch != (m_relay.MatchScene.IsValid() && m_relay.MatchScene.isLoaded))
		{
			SendRoomUpdate();
		}
		bool showList = atMenu && m_mode == Mode.Browse && !CpuRoom.Active;
		if (showList && !m_root.activeSelf)
		{
			OnlineMusic.Play();
		}
		m_root.SetActive(showList);
		m_backToRooms.SetActive(atMenu && m_mode == Mode.CodeMenu);
		m_chat.LobbyScreenVisible = m_root.activeSelf && !GameSettingsPanel.IsOpen && !OnlineControls.IsOpen && !CpuRoom.Active;
	}

	// ------------------------------------------------------------------ lobby

	private void ConnectLobby()
	{
		if (m_lobby.Status != OnlineLobbyClient.State.Offline)
		{
			return;
		}
		SetStatus("Connecting to the room list...");
		m_lobby.Connect(OnlineConfig.LobbyUrl);
	}

	private void RequestList()
	{
		if (m_lobby.Status == OnlineLobbyClient.State.Connected)
		{
			m_lobby.Send(new LobbyOut { t = "list" });
		}
		else
		{
			ConnectLobby();
		}
	}

	private void OnLobbyMessage(LobbyIn msg)
	{
		switch (msg.t)
		{
		case "welcome":
			SetStatus("Online as " + msg.name + ". Click a room to join, or a full one to watch.");
			m_chat.MyPid = msg.pid;
			m_chat.Online = true;
			m_chat.SendSavedBlocks();
			OnlineIdentity.SetRecord(msg.wins, msg.losses, msg.draws);
			m_serverLooks = msg.looks;
			RefreshPlayer();
			if (!string.IsNullOrEmpty(OnlineSession.PendingNotice))
			{
				SetStatus(OnlineSession.PendingNotice);
				OnlineSession.PendingNotice = null;
			}
			if (OnlineSession.AutoRehost && m_mode == Mode.Browse)
			{
				// The opponent left: list the same room again.
				OnlineSession.AutoRehost = false;
				OnlineSession.NoteAutoRehost();
				m_titleField.text = OnlineSession.HostTitle;
				m_passwordField.text = OnlineSession.HostPassword ?? "";
				CopyRules(OnlineSession.HostRules, m_rules);
				RefreshRules();
				HostRoom();
			}
			break;
		case "stats":
			OnlineIdentity.SetRecord(msg.wins, msg.losses, msg.draws);
			RefreshPlayer();
			break;
		case "profile":
			m_chat.ShowProfile(msg);
			break;
		case "history":
			m_chat.AddHistory(msg.ch, msg.lines);
			break;
		case "chat":
			m_chat.AddLine(msg.ch, msg.from, msg.pid, msg.role, msg.text, msg.system);
			break;
		case "reported":
			m_chat.AddNote(msg.msg);
			break;
		case "kicked":
		case "roomClosed":
			m_chat.ClearRoom();
			m_chat.InRoom = false;
			m_chat.IsHost = false;
			if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && !NetworkManager.Singleton.IsHost)
			{
				// Removed by the host (or the room closed): leave the match too.
				m_relay.ReturnToMainMenu();
			}
			break;
		case "rooms":
			m_rooms = msg.rooms ?? new LobbyRoom[0];
			RefreshRows();
			break;
		case "looks":
			PlayerLooks.OnLooksMessage(msg);
			break;
		case "joinInfo":
			PlayerLooks.ClearRoom();
			if (m_passwordPanel != null)
			{
				m_passwordPanel.SetActive(false);
			}
			m_mode = Mode.Joining;
			m_busyUntil = Time.unscaledTime + 2f;
			OnlineSession.ReopenRoomList = true;
			OnlineSession.NoteNewRoom();
			OnlineSession.RoomTitle = m_lastClicked != null ? m_lastClicked.title : "";
			OnlineSession.RoomRules = m_lastClicked != null && m_lastClicked.rules != null ? m_lastClicked.rules.Copy() : new LobbyRules();
			m_chat.ClearRoom();
			m_chat.InRoom = true;
			m_chat.IsHost = false;
			m_relay.JoinWithCode(msg.code, msg.spectate);
			break;
		case "hosted":
			PlayerLooks.ClearRoom();
			m_hostedRoom = true;
			m_chat.ClearRoom();
			m_chat.InRoom = true;
			m_chat.IsHost = true;
			m_chat.AddNote("Room created and listed. Room chat is here while you wait.");
			break;
		case "error":
			OnLobbyError(msg);
			break;
		}
	}

	private void OnLobbyError(LobbyIn msg)
	{
		string text = string.IsNullOrEmpty(msg.msg) ? "Something went wrong." : msg.msg;
		if (msg.code == "bad_player")
		{
			m_chat.ProfileFailed(text);
		}
		if (msg.code == "wrong_password" && m_passwordPanel != null && m_passwordPanel.activeSelf)
		{
			m_joinPasswordTitle.text = "Wrong password. Try again.";
			return;
		}
		if (m_chat != null && m_chat.InRoom && IsChatError(msg.code))
		{
			m_chat.AddNote(text);
			return;
		}
		if (m_mode == Mode.Hosting)
		{
			// The match is already hosted with a join code; only the listing failed.
			m_relay.ShowError("Room not listed: " + text + " You can still share the join code.");
			return;
		}
		SetStatus(text);
	}

	private static bool IsChatError(string code)
	{
		return code == "bad_player" || code == "muted" || code == "filtered" || code == "too_long" || code == "no_room" || code == "not_host" || code == "bad_player" || code == "slow_down";
	}

	/// <summary>The host removed someone: in a 1v1 room that's the other player, so drop their connection too.</summary>
	private void OnChatHostAction(string action)
	{
		NetworkManager nm = NetworkManager.Singleton;
		if (action != "kick" || nm == null || !nm.IsHost)
		{
			return;
		}
		foreach (ulong id in new List<ulong>(nm.ConnectedClientsIds))
		{
			if (id != nm.LocalClientId)
			{
				nm.DisconnectClient(id, "The host removed you from the room.");
			}
		}
	}

	private void LeaveRoomChat()
	{
		if (m_chat != null && m_chat.InRoom && !m_chat.IsHost && m_lobby.Status == OnlineLobbyClient.State.Connected)
		{
			m_lobby.Send(new LobbyOut { t = "leave" });
		}
		if (m_chat != null)
		{
			m_chat.ClearRoom();
			m_chat.InRoom = false;
		}
	}

	private void OnLobbyDisconnected(string reason)
	{
		if (m_chat != null)
		{
			m_chat.InRoom = false;
			m_chat.Online = false;
		}
		m_rooms = new LobbyRoom[0];
		RefreshRows();
		SetStatus((reason ?? "Disconnected from the room list.") + " Press REFRESH to try again.");
	}

	private void OnHostedWithCode(string code)
	{
		if (m_mode != Mode.Hosting || m_lobby.Status != OnlineLobbyClient.State.Connected)
		{
			return;
		}
		m_lobby.Send(new LobbyOut
		{
			t = "host",
			title = m_pendingTitle,
			password = m_pendingPassword,
			mode = "casual",
			code = code,
			rules = m_rules.Copy()
		});
	}

	private void OnNetClientConnected(ulong clientId)
	{
		NetworkManager nm = NetworkManager.Singleton;
		if (nm != null && nm.IsHost && clientId != nm.LocalClientId && !OnlineGuard.IsSpectator(clientId))
		{
			SendRoomUpdate();
		}
	}

	/// <summary>Host: tell the room list how many people are in the room (spectators not counted).</summary>
	private void SendRoomUpdate()
	{
		NetworkManager nm = NetworkManager.Singleton;
		if (m_hostedRoom && nm != null && nm.IsHost && m_lobby.Status == OnlineLobbyClient.State.Connected)
		{
			m_listedInMatch = m_relay != null && m_relay.MatchScene.IsValid() && m_relay.MatchScene.isLoaded;
			m_lobby.Send(new LobbyOut { t = "update", players = OnlineGuard.PeopleCount, inMatch = m_listedInMatch, rules = m_rules.Copy() });
		}
	}

	private void OnNetClientDisconnected(ulong clientId)
	{
		NetworkManager nm = NetworkManager.Singleton;
		if (nm != null && nm.IsHost && clientId != nm.LocalClientId)
		{
			SendRoomUpdate();
		}
	}

	// ------------------------------------------------------------------ actions

	/// <summary>The name was changed in Settings: say hello again so the lobby uses it.</summary>
	private void OnNameChanged(string name)
	{
		RefreshPlayer();
		if (m_lobby.Status == OnlineLobbyClient.State.Connected)
		{
			m_lobby.Send(new LobbyOut
			{
				t = "hello",
				v = OnlineLobbyClient.ProtocolVersion,
				fp = OnlineGuard.Fingerprint,
				key = OnlineIdentity.Key,
				name = name,
				icon = OnlineIdentity.Icon,
				bg = PlayerLooks.BackgroundId,
				blocks = PlayerLooks.BlockSchemeIndex
			});
		}
		else
		{
			ConnectLobby();
		}
	}

	/// <summary>New looks were saved: tell the lobby (only a server that knows them).</summary>
	private void OnLooksChanged()
	{
		RefreshPlayer();
		if (m_serverLooks && m_lobby.Status == OnlineLobbyClient.State.Connected)
		{
			m_lobby.Send(new LobbyOut { t = "look", icon = OnlineIdentity.Icon, bg = PlayerLooks.BackgroundId, blocks = PlayerLooks.BlockSchemeIndex });
		}
	}

	/// <summary>Testing: open a room that CPU players fill (see CpuRoom).</summary>
	private void OpenCpuRoom()
	{
		string title = m_titleField.text.Trim();
		if (title.Length < 1 || title.Length > 32 || title.IndexOf('<') >= 0 || title.IndexOf('>') >= 0)
		{
			SetStatus("Room titles must be 1 to 32 characters, without < or >.");
			return;
		}
		// The CPU room has its own lobby connection (it lasts through its matches).
		m_lobby.Disconnect();
		m_chat.Online = false;
		CpuRoom.Open(title, m_rules.Copy(), m_font);
	}

	private void OnCpuRoomClosed()
	{
		if (this == null)
		{
			return;
		}
		SetStatus("CPU room closed.");
		OnlineMusic.Play();
		ConnectLobby();
	}

	/// <summary>A match in a listed room ended: report it so both players' records update.</summary>
	private void OnLocalMatchEnded(string outcome)
	{
		if (m_chat != null && m_chat.InRoom && m_lobby.Status == OnlineLobbyClient.State.Connected)
		{
			// The match id (its random seed) pairs the two players' reports of the same match.
			NetworkServerReciever net = NetworkServerReciever.Instance;
			m_lobby.Send(new LobbyOut { t = "result", outcome = outcome, match = net != null ? net.NetworkedRandomSeed.Value : 0 });
		}
	}

	private void OpenSettings()
	{
		GameSettingsPanel.Open();
	}

	private void RefreshPlayer()
	{
		if (m_playerName != null)
		{
			m_playerName.text = OnlineIdentity.Name;
			m_playerRecord.text = OnlineIdentity.RecordText;
		}
		if (m_playerIcon != null)
		{
			PlayerLooks.SetIcon(m_playerIcon, OnlineIdentity.Icon);
		}
	}

	private void StepBestOf(int delta)
	{
		int[] options = { 1, 3, 5, 7 };
		int i = System.Array.IndexOf(options, m_rules.bestOf);
		m_rules.bestOf = options[(Mathf.Max(0, i) + delta + options.Length) % options.Length];
		RefreshRules();
	}

	private void StepSpeed(int delta)
	{
		m_rules.speed = Mathf.Clamp(m_rules.speed + delta, 1, 20);
		RefreshRules();
	}

	private void RefreshRules()
	{
		m_bestOfLabel.text = m_rules.bestOf == 1 ? "SINGLE MATCH" : "BEST OF " + m_rules.bestOf;
		m_speedLabel.text = "SPEED " + m_rules.speed;
		m_watchersLabel.text = m_rules.watchers ? "WATCHERS ON" : "NO WATCHERS";
		m_roomSizeLabel.text = "UP TO " + m_rules.maxPlayers + " PEOPLE";
	}

	private static void CopyRules(LobbyRules from, LobbyRules to)
	{
		if (from == null)
		{
			return;
		}
		to.bestOf = from.bestOf;
		to.speed = from.speed;
		to.watchers = from.watchers;
		to.rematch = from.rematch;
		to.maxPlayers = from.maxPlayers;
	}

	private static string RulesText(LobbyRules rules)
	{
		if (rules == null)
		{
			return "";
		}
		string bo = rules.bestOf > 1 ? "BO" + rules.bestOf : "SINGLE";
		return bo + "  ·  SPD " + rules.speed + (rules.watchers ? "" : "  ·  NO WATCHERS") ;
	}

	private void HostRoom()
	{
		if (m_lobby.Status != OnlineLobbyClient.State.Connected)
		{
			SetStatus("Not connected to the room list. Press REFRESH, or use a join code.");
			return;
		}
		string title = m_titleField.text.Trim();
		if (title.Length < 1 || title.Length > 32 || title.IndexOf('<') >= 0 || title.IndexOf('>') >= 0)
		{
			SetStatus("Room titles must be 1 to 32 characters, without < or >.");
			return;
		}
		if (Application.isEditor)
		{
			// The netcode DLLs in Assets/Plugins are player builds; inside the editor their transport
			// fails Unity's collections safety checks, so online play only works in a built .exe.
			Debug.LogWarning("[Online] Hosting from the Unity editor doesn't work in this project. Use a built .exe (Tools > Online > Build Windows Test Build).");
			SetStatus("Online play only works in the built game, not in the Unity editor. Use the .exe.");
			return;
		}
		m_pendingTitle = title;
		m_pendingPassword = m_passwordField.text;
		OnlineGuard.HostRules = m_rules.Copy();
		m_relay.HideJoinCode = true;
		OnlineSession.RememberHost(title, m_pendingPassword, m_rules);
		OnlineSession.ReopenRoomList = true;
		OnlineSession.NoteNewRoom();
		m_mode = Mode.Hosting;
		m_busyUntil = Time.unscaledTime + 3f;
		m_relay.StartRelay();
	}

	private void ClickRoom(LobbyRoom room)
	{
		if (room == null)
		{
			return;
		}
		m_lastClicked = room;
		if (room.demo)
		{
			SetStatus("\"" + room.title + "\" is a CPU test room. It plays on the host's PC, so there's no seat to join or watch.");
			return;
		}
		// A full room (or one already playing) is watched instead of joined.
		// Rooms take people while a match is on: they wait their turn. Only a full room is watched.
		bool watch = room.players >= room.max;
		if (watch && room.rules != null && !room.rules.watchers)
		{
			SetStatus("\"" + room.title + "\" is full and doesn't allow spectators.");
			return;
		}
		if (room.locked)
		{
			m_passwordRoom = room;
			m_passwordWatch = watch;
			m_joinPasswordField.text = "";
			m_joinPasswordTitle.text = "Password for \"" + room.title + "\"";
			m_passwordPanel.SetActive(true);
			m_joinPasswordField.ActivateInputField();
			return;
		}
		if (Application.isEditor)
		{
			SetStatus("Online play only works in the built game, not in the Unity editor. Use the .exe.");
			return;
		}
		m_lobby.Send(new LobbyOut { t = watch ? "watch" : "join", room = room.id });
	}

	private void SubmitPassword()
	{
		if (m_passwordRoom != null)
		{
			m_lobby.Send(new LobbyOut { t = m_passwordWatch ? "watch" : "join", room = m_passwordRoom.id, password = m_joinPasswordField.text });
		}
	}

	private void UseJoinCode()
	{
		// Code rooms aren't listed: default rules, and the code stays on screen to share.
		OnlineGuard.HostRules = new LobbyRules();
		m_relay.HideJoinCode = false;
		OnlineSession.ReopenRoomList = false;
		m_mode = Mode.CodeMenu;
	}

	private void BackToRooms()
	{
		m_mode = Mode.Browse;
		RequestList();
	}

	private void ChangePage(int delta)
	{
		int pages = Mathf.Max(1, (m_rooms.Length + RowsPerPage - 1) / RowsPerPage);
		m_page = Mathf.Clamp(m_page + delta, 0, pages - 1);
		RefreshRows();
	}

	// ------------------------------------------------------------------ UI

	private void SetStatus(string text)
	{
		if (m_status != null)
		{
			m_status.text = text;
		}
	}

	private void RefreshRows()
	{
		if (m_rows.Count == 0)
		{
			return;
		}
		int pages = Mathf.Max(1, (m_rooms.Length + RowsPerPage - 1) / RowsPerPage);
		m_page = Mathf.Clamp(m_page, 0, pages - 1);
		for (int i = 0; i < m_rows.Count; i++)
		{
			int index = m_page * RowsPerPage + i;
			RowView row = m_rows[i];
			LobbyRoom room = index < m_rooms.Length ? m_rooms[index] : null;
			row.Room = room;
			row.Root.SetActive(room != null);
			if (room == null)
			{
				continue;
			}
			bool full = room.players >= room.max;
			row.Title.text = room.title;
			row.Host.text = room.host;
			row.Players.text = room.players + "/" + room.max + (room.watchers > 0 ? "  +" + room.watchers : "");
			bool canWatch = room.rules == null || room.rules.watchers;
			string tag = room.demo ? "CPU ROOM" : (full ? (canWatch ? "CLICK TO WATCH" : "FULL") : "OPEN");
			if (room.locked)
			{
				tag = tag.Length > 0 ? "PASSWORD  ·  " + tag : "PASSWORD";
			}
			row.Tag.text = tag;
			row.Rules.text = RulesText(room.rules);
			row.Button.interactable = true;
			row.Title.color = full ? new Color(1f, 1f, 1f, 0.7f) : Color.white;
		}
		m_empty.gameObject.SetActive(m_rooms.Length == 0);
		m_pageLabel.text = "Page " + (m_page + 1) + " / " + pages;
	}

	private void BuildUI()
	{
		m_canvas = BattleUI.Canvas("OnlineRoomCanvas", transform, 60);
		Transform canvas = m_canvas.transform;

		// Small button that returns from the join-code menu to the room list.
		Button roomsButton = BattleUI.PillButton("RoomListButton", canvas, new Vector2(800f, 488f), new Vector2(240f, 56f), "ROOM LIST", 28f, m_font, out Image _, out TextMeshProUGUI _);
		roomsButton.onClick.AddListener(BackToRooms);
		m_backToRooms = roomsButton.gameObject;

		RectTransform root = BattleUI.Stretch("Rooms", canvas);
		m_root = root.gameObject;
		// Same backdrop as Battle mode's select screen.
		Image backdrop = BattleUI.Image("Backdrop", root, Vector2.zero, new Vector2(1920f, 1080f), BattleUI.VerticalGradient(BattleUI.Navy, BattleUI.DeepPurple, "battlebg"), Color.white);
		backdrop.raycastTarget = true;
		Image grid = BattleUI.Image("GridLines", root, Vector2.zero, new Vector2(1920f, 1080f), BattleUI.GridLines(), new Color(0.6f, 0.55f, 1f, 0.07f));
		grid.type = Image.Type.Tiled;
		BattleUI.Image("RingA", root, new Vector2(-60f, 60f), new Vector2(1150f, 1150f), BattleUI.Ring(512, 5f), new Color(0.55f, 0.5f, 1f, 0.14f));
		BattleUI.Image("RingB", root, new Vector2(-60f, 60f), new Vector2(1600f, 1600f), BattleUI.Ring(512, 3f), new Color(0.55f, 0.5f, 1f, 0.08f));

		// Top bar.
		Label(root, new Vector2(-60f, 478f), new Vector2(900f, 90f), "ONLINE ROOMS", 68f, BattleUI.Gold, TextAlignmentOptions.Center);
		m_status = Label(root, new Vector2(-60f, 418f), new Vector2(1000f, 36f), "", 22f, new Color(1f, 1f, 1f, 0.8f), TextAlignmentOptions.Center);
		m_status.textWrappingMode = TextWrappingModes.Normal;
		Button controls = BattleUI.PillButton("OnlineControls", root, new Vector2(-620f, 488f), new Vector2(260f, 56f), "CONTROLS", 27f, m_font, out Image _, out TextMeshProUGUI _);
		controls.onClick.AddListener(() => OnlineControls.Open(root, m_font));
		Button back = BattleUI.PillButton("BackButton", root, new Vector2(-850f, 488f), new Vector2(160f, 56f), "BACK", 30f, m_font, out Image _, out TextMeshProUGUI _);
		back.onClick.AddListener(() =>
		{
			OnlineSession.ReopenRoomList = false;
			OnlineSession.AutoRehost = false;
			m_relay.ReturnToMainMenu();
		});
		// (The chat panel fills the left column; OnlineChatPanel places itself there.)

		// Middle: the room list.
		const float listX = -40f;
		const float rowWidth = 800f;
		Image listBg = BattleUI.Image("ListFrame", root, new Vector2(listX, -10f), new Vector2(rowWidth + 40f, 820f), BattleUI.RoundedRect(), new Color(0f, 0f, 0f, 0.25f), sliced: true);
		listBg.raycastTarget = false;
		Label(root, new Vector2(listX - 230f, 360f), new Vector2(300f, 36f), "ROOM", 22f, BattleUI.Lilac, TextAlignmentOptions.Left);
		Label(root, new Vector2(listX + 160f, 360f), new Vector2(200f, 36f), "HOST", 22f, BattleUI.Lilac, TextAlignmentOptions.Left);
		Label(root, new Vector2(listX + 330f, 360f), new Vector2(120f, 36f), "PLAYERS", 22f, BattleUI.Lilac, TextAlignmentOptions.Center);
		for (int i = 0; i < RowsPerPage; i++)
		{
			RowView row = new RowView();
			Button button = BattleUI.PillButton("Room" + i, root, new Vector2(listX, 300f - i * 82f), new Vector2(rowWidth, 74f), "", 26f, m_font, out Image _, out TextMeshProUGUI _);
			Transform t = button.transform;
			row.Root = button.gameObject;
			row.Button = button;
			row.Title = Label(t, new Vector2(-180f, 10f), new Vector2(400f, 40f), "", 28f, Color.white, TextAlignmentOptions.Left);
			row.Rules = Label(t, new Vector2(-180f, -22f), new Vector2(400f, 24f), "", 17f, BattleUI.Lilac, TextAlignmentOptions.Left);
			row.Host = Label(t, new Vector2(160f, 10f), new Vector2(200f, 40f), "", 22f, new Color(1f, 1f, 1f, 0.8f), TextAlignmentOptions.Left);
			row.Tag = Label(t, new Vector2(160f, -22f), new Vector2(200f, 24f), "", 16f, BattleUI.Gold, TextAlignmentOptions.Left);
			row.Players = Label(t, new Vector2(330f, 0f), new Vector2(120f, 60f), "", 26f, Color.white, TextAlignmentOptions.Center);
			row.Title.overflowMode = TextOverflowModes.Ellipsis;
			row.Host.overflowMode = TextOverflowModes.Ellipsis;
			button.onClick.AddListener(() => ClickRoom(row.Room));
			m_rows.Add(row);
		}
		m_empty = Label(root, new Vector2(listX, 100f), new Vector2(rowWidth, 60f), "No open rooms yet. Host one!", 30f, new Color(1f, 1f, 1f, 0.6f), TextAlignmentOptions.Center);

		Button prev = BattleUI.PillButton("PrevPage", root, new Vector2(listX - 260f, -400f), new Vector2(160f, 54f), "< PREV", 24f, m_font, out Image _, out TextMeshProUGUI _);
		prev.onClick.AddListener(() => ChangePage(-1));
		m_pageLabel = Label(root, new Vector2(listX, -400f), new Vector2(260f, 54f), "Page 1 / 1", 24f, Color.white, TextAlignmentOptions.Center);
		Button next = BattleUI.PillButton("NextPage", root, new Vector2(listX + 260f, -400f), new Vector2(160f, 54f), "NEXT >", 24f, m_font, out Image _, out TextMeshProUGUI _);
		next.onClick.AddListener(() => ChangePage(1));
		Button refresh = BattleUI.PillButton("Refresh", root, new Vector2(listX, -470f), new Vector2(240f, 54f), "REFRESH", 26f, m_font, out Image _, out TextMeshProUGUI _);
		refresh.onClick.AddListener(RequestList);

		// Right column: your profile, then hosting with rules.
		const float rightX = 690f;
		Image card = BattleUI.Image("PlayerCard", root, new Vector2(rightX, 330f), new Vector2(460f, 150f), BattleUI.RoundedRect(), new Color(BattleUI.P1Blue.r, BattleUI.P1Blue.g, BattleUI.P1Blue.b, 0.25f), sliced: true);
		card.raycastTarget = false;
		m_playerIcon = PlayerLooks.IconView("PlayerIcon", root, new Vector2(rightX - 165f, 340f), 104f);
		m_playerName = Label(root, new Vector2(rightX + 55f, 365f), new Vector2(320f, 50f), OnlineIdentity.Name, 34f, Color.white, TextAlignmentOptions.Left);
		m_playerName.overflowMode = TextOverflowModes.Ellipsis;
		m_playerRecord = Label(root, new Vector2(rightX + 55f, 318f), new Vector2(320f, 36f), OnlineIdentity.RecordText, 22f, BattleUI.Gold, TextAlignmentOptions.Left);
		Button settings = BattleUI.PillButton("Settings", root, new Vector2(rightX + 55f, 278f), new Vector2(220f, 40f), "EDIT PROFILE", 20f, m_font, out Image _, out TextMeshProUGUI _);
		settings.onClick.AddListener(OpenSettings);

		// Lobby music: any of the game's themes.
		Label(root, new Vector2(rightX - 160f, 218f), new Vector2(140f, 40f), "MUSIC", 20f, BattleUI.Lilac, TextAlignmentOptions.Left);
		TextMeshProUGUI musicLabel = Label(root, new Vector2(rightX + 40f, 218f), new Vector2(220f, 40f), OnlineMusic.Label, 20f, Color.white, TextAlignmentOptions.Center);
		musicLabel.overflowMode = TextOverflowModes.Ellipsis;
		Button musicPrev = BattleUI.PillButton("MusicPrev", root, new Vector2(rightX - 90f, 218f), new Vector2(44f, 40f), "<", 22f, m_font, out Image _, out TextMeshProUGUI _);
		musicPrev.onClick.AddListener(() =>
		{
			OnlineMusic.Step(-1);
			musicLabel.text = OnlineMusic.Label;
		});
		Button musicNext = BattleUI.PillButton("MusicNext", root, new Vector2(rightX + 170f, 218f), new Vector2(44f, 40f), ">", 22f, m_font, out Image _, out TextMeshProUGUI _);
		musicNext.onClick.AddListener(() =>
		{
			OnlineMusic.Step(1);
			musicLabel.text = OnlineMusic.Label;
		});

		Image hostBox = BattleUI.Image("HostPanel", root, new Vector2(rightX, -175f), new Vector2(460f, 710f), BattleUI.RoundedRect(), new Color(0f, 0f, 0f, 0.25f), sliced: true);
		hostBox.raycastTarget = false;
		Label(root, new Vector2(rightX, 140f), new Vector2(420f, 40f), "HOST A ROOM", 30f, BattleUI.Gold, TextAlignmentOptions.Center);
		m_titleField = InputField("TitleField", root, new Vector2(rightX, 80f), new Vector2(420f, 58f), "Room title", 32, password: false);
		m_titleField.text = OnlineIdentity.Name.Length > 0 ? OnlineIdentity.Name + "'s room" : "";
		m_passwordField = InputField("PasswordField", root, new Vector2(rightX, 10f), new Vector2(420f, 58f), "Password (optional)", 32, password: true);
		m_bestOfLabel = Stepper(root, new Vector2(rightX, -65f), StepBestOf);
		m_speedLabel = Stepper(root, new Vector2(rightX, -135f), StepSpeed);
		m_watchersLabel = Stepper(root, new Vector2(rightX, -205f), _ =>
		{
			m_rules.watchers = !m_rules.watchers;
			RefreshRules();
		});
		// Room size: everyone who joins can be picked to play by the host (PLAYERS button).
		m_roomSizeLabel = Stepper(root, new Vector2(rightX, -275f), d =>
		{
			m_rules.maxPlayers = Mathf.Clamp(m_rules.maxPlayers + d, 2, OnlineGuard.MaxPlayers);
			RefreshRules();
		});
		Button host = BattleUI.PillButton("HostButton", root, new Vector2(rightX, -355f), new Vector2(420f, 70f), "HOST ROOM", 32f, m_font, out Image hostBg, out TextMeshProUGUI _);
		hostBg.color = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.35f);
		host.onClick.AddListener(HostRoom);
		Button code = BattleUI.PillButton("JoinCodeButton", root, new Vector2(rightX, -440f), new Vector2(420f, 52f), "USE A JOIN CODE", 24f, m_font, out Image _, out TextMeshProUGUI _);
		code.onClick.AddListener(UseJoinCode);
		Label(root, new Vector2(rightX, -508f), new Vector2(460f, 26f), "Version id: " + OnlineGuard.Fingerprint, 16f, new Color(1f, 1f, 1f, 0.4f), TextAlignmentOptions.Center);

		BuildPasswordPanel(canvas);
		RefreshPlayer();
		RefreshRules();
		RefreshRows();
	}

	private TextMeshProUGUI Stepper(Transform root, Vector2 pos, System.Action<int> step)
	{
		Button left = BattleUI.PillButton("Prev", root, pos + new Vector2(-175f, 0f), new Vector2(64f, 54f), "<", 30f, m_font, out Image _, out TextMeshProUGUI _);
		left.onClick.AddListener(() => step(-1));
		Button right = BattleUI.PillButton("Next", root, pos + new Vector2(175f, 0f), new Vector2(64f, 54f), ">", 30f, m_font, out Image _, out TextMeshProUGUI _);
		right.onClick.AddListener(() => step(1));
		return Label(root, pos, new Vector2(270f, 54f), "", 24f, Color.white, TextAlignmentOptions.Center);
	}

	private void BuildPasswordPanel(Transform canvas)
	{
		RectTransform panel = BattleUI.Stretch("PasswordPanel", m_root.transform);
		m_passwordPanel = panel.gameObject;
		Image dim = BattleUI.Image("Dim", panel, Vector2.zero, new Vector2(1920f, 1080f), null, new Color(0f, 0f, 0f, 0.6f));
		dim.raycastTarget = true;
		BattleUI.Image("Box", panel, Vector2.zero, new Vector2(760f, 360f), BattleUI.RoundedRect(), BattleUI.DeepPurple, sliced: true);
		m_joinPasswordTitle = Label(panel, new Vector2(0f, 110f), new Vector2(700f, 50f), "", 30f, Color.white, TextAlignmentOptions.Center);
		m_joinPasswordTitle.overflowMode = TextOverflowModes.Ellipsis;
		m_joinPasswordField = InputField("JoinPassword", panel, new Vector2(0f, 20f), new Vector2(600f, 64f), "Password", 32, password: true);
		m_joinPasswordField.onSubmit.AddListener(_ => SubmitPassword());
		Button join = BattleUI.PillButton("JoinButton", panel, new Vector2(-150f, -100f), new Vector2(260f, 64f), "JOIN", 30f, m_font, out Image _, out TextMeshProUGUI _);
		join.onClick.AddListener(SubmitPassword);
		Button cancel = BattleUI.PillButton("CancelButton", panel, new Vector2(150f, -100f), new Vector2(260f, 64f), "CANCEL", 30f, m_font, out Image _, out TextMeshProUGUI _);
		cancel.onClick.AddListener(() => m_passwordPanel.SetActive(false));
		m_passwordPanel.SetActive(false);
	}

	/// <summary>A label that never interprets rich-text tags (room titles and names come from other players).</summary>
	private TextMeshProUGUI Label(Transform parent, Vector2 pos, Vector2 size, string text, float fontSize, Color color, TextAlignmentOptions align)
	{
		TextMeshProUGUI label = BattleUI.Text("Label", parent, pos, size, text, fontSize, color, m_font, align);
		label.richText = false;
		return label;
	}

	private TMP_InputField InputField(string name, Transform parent, Vector2 pos, Vector2 size, string placeholder, int charLimit, bool password)
	{
		Image bg = BattleUI.Image(name, parent, pos, size, BattleUI.RoundedRect(), new Color(1f, 1f, 1f, 0.12f), sliced: true);
		bg.raycastTarget = true;
		RectTransform area = BattleUI.Stretch("TextArea", bg.transform);
		area.offsetMin = new Vector2(18f, 6f);
		area.offsetMax = new Vector2(-18f, -6f);
		area.gameObject.AddComponent<RectMask2D>();
		TextMeshProUGUI hint = Label(area, Vector2.zero, Vector2.zero, placeholder, 28f, new Color(1f, 1f, 1f, 0.4f), TextAlignmentOptions.Left);
		StretchRect(hint.rectTransform);
		hint.fontStyle = FontStyles.Italic;
		TextMeshProUGUI text = Label(area, Vector2.zero, Vector2.zero, "", 30f, Color.white, TextAlignmentOptions.Left);
		StretchRect(text.rectTransform);
		// Add the field while inactive so it starts up with its text parts already assigned.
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
		if (password)
		{
			field.contentType = TMP_InputField.ContentType.Password;
		}
		bg.gameObject.SetActive(true);
		return field;
	}

	private static void StretchRect(RectTransform rt)
	{
		rt.anchorMin = Vector2.zero;
		rt.anchorMax = Vector2.one;
		rt.offsetMin = Vector2.zero;
		rt.offsetMax = Vector2.zero;
	}
}
