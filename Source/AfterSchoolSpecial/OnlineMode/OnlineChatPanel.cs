using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Online text chat with two channels: GLOBAL (everyone on the room list) and ROOM (the room
/// you hosted, joined or are watching). Click the tabs, or press Tab while typing, to switch.
/// Each channel keeps its last 100 messages, and the box scrolls through them.
///
/// Where it shows:
/// - Room list: a panel in the left column.
/// - Room / character select: a small box with a text field in the bottom-left corner.
/// - Match: players start with the box hidden; new messages float up as bubbles on the left
///   margin and fade away. H shows or hides the full box; T opens it to type. Spectators start
///   with the box shown.
/// Enter sends, Escape cancels. While typing, the game ignores your keys.
///
/// Click a name for that player's card: their win/loss record, plus Block and Report (and, for
/// the room's host, Mute and Remove). Every label has rich text off, so nobody can inject tags.
/// </summary>
public class OnlineChatPanel : MonoBehaviour
{
	public const string Global = "global";

	public const string RoomChannel = "room";

	private const int MaxLines = 100;

	private const int MaxChars = 200;

	private const int MaxBubbles = 6;

	private const float BubbleLife = 7f;

	private const string BlockedPref = "OnlineBlockedPlayers";

	private enum Place
	{
		Hidden,
		Lobby,
		Room,
		Match
	}

	private class Entry
	{
		public string From;

		public string Pid;

		public string Role;

		public string Text;

		public bool System;
	}

	private class Bubble
	{
		public RectTransform Rect;

		public CanvasGroup Group;

		public float Age;

		public float Offset;

		public float Height;
	}

	private OnlineLobbyClient m_lobby;

	private TMP_FontAsset m_font;

	private Canvas m_canvas;

	private RectTransform m_panel;

	private ScrollRect m_scroll;

	private RectTransform m_content;

	private TMP_InputField m_input;

	private TextMeshProUGUI m_hint;

	private TextMeshProUGUI m_banner;

	private Image m_globalTab;

	private Image m_roomTab;

	private TextMeshProUGUI m_globalTabText;

	private TextMeshProUGUI m_roomTabText;

	private RectTransform m_bubbleArea;

	private readonly List<Bubble> m_bubbles = new List<Bubble>();

	private readonly Dictionary<string, List<Entry>> m_channels = new Dictionary<string, List<Entry>>
	{
		{ Global, new List<Entry>() },
		{ RoomChannel, new List<Entry>() }
	};

	private readonly Dictionary<string, bool> m_unread = new Dictionary<string, bool>
	{
		{ Global, false },
		{ RoomChannel, false }
	};

	private readonly List<GameObject> m_lineObjects = new List<GameObject>();

	private string m_active = Global;

	private Place m_place = Place.Hidden;

	private bool m_matchOpen;

	private bool m_openedForTyping;

	private bool m_inRoom;

	private bool m_suppressingGameInput;

	private bool m_previousSuppress;

	// Player card.
	private GameObject m_card;

	private TextMeshProUGUI m_cardName;

	private Image m_cardIcon;

	private TextMeshProUGUI m_cardRecord;

	private TextMeshProUGUI m_cardStatus;

	private GameObject m_blockButton;

	private GameObject m_reportButton;

	private GameObject m_muteButton;

	private GameObject m_kickButton;

	private string m_cardPid;

	private string m_cardName_;

	private string m_cardChannel;

	/// <summary>True while this player is in a room (hosting, playing or watching).</summary>
	public bool InRoom
	{
		get
		{
			return m_inRoom;
		}
		set
		{
			bool was = m_inRoom;
			m_inRoom = value;
			if (value && !was)
			{
				SetActiveChannel(RoomChannel);
			}
			else if (!value && was)
			{
				SetActiveChannel(Global);
			}
		}
	}

	/// <summary>True when this player is the room's host (can mute and remove).</summary>
	public bool IsHost { get; set; }

	/// <summary>True after the lobby welcomed this player (chat can be used).</summary>
	public bool Online { get; set; }

	/// <summary>Set by the room browser while its room list is on screen.</summary>
	public bool LobbyScreenVisible { get; set; }

	/// <summary>Raised after the host mutes or removes someone ("mute" or "kick").</summary>
	public event Action<string> HostActionSent;

	/// <summary>Set for the chat of a CPU test room (see CpuRoom).</summary>
	public bool CpuRoomMode { get; set; }

	/// <summary>This player's public id, so their own card has no Block or Report.</summary>
	public string MyPid { get; set; }

	/// <summary>The chat of the current online session (null when not online).</summary>
	public static OnlineChatPanel Instance { get; private set; }

	/// <summary>A match just ended: players get the full chat box back (it hid itself during play).</summary>
	public void OpenAtMatchEnd()
	{
		if (m_place == Place.Match && !m_matchOpen)
		{
			m_openedForTyping = false;
			SetMatchOpen(true);
		}
	}

	private void OnDestroy()
	{
		if (Instance == this)
		{
			Instance = null;
		}
	}

	public void Init(OnlineLobbyClient lobby, TMP_FontAsset font)
	{
		Instance = this;
		m_lobby = lobby;
		m_font = font;
		Build();
		ApplyPlace(Place.Hidden);
	}

	// ------------------------------------------------------------------ blocks

	public static HashSet<string> LoadBlocked()
	{
		string raw = PlayerPrefs.GetString(BlockedPref, "");
		return new HashSet<string>(raw.Split(new char[1] { ',' }, StringSplitOptions.RemoveEmptyEntries));
	}

	private static List<string> LoadBlockedOrdered()
	{
		string raw = PlayerPrefs.GetString(BlockedPref, "");
		return new List<string>(raw.Split(new char[1] { ',' }, StringSplitOptions.RemoveEmptyEntries));
	}

	private static void SaveBlocked(List<string> list)
	{
		while (list.Count > 200)
		{
			list.RemoveAt(0);
		}
		PlayerPrefs.SetString(BlockedPref, string.Join(",", list));
		PlayerPrefs.Save();
	}

	/// <summary>After connecting: tell the server about the most recent blocks (it keeps up to 40).</summary>
	public void SendSavedBlocks()
	{
		List<string> list = LoadBlockedOrdered();
		for (int i = Mathf.Max(0, list.Count - 8); i < list.Count; i++)
		{
			m_lobby.Send(new LobbyOut { t = "block", pid = list[i] });
		}
	}

	// ------------------------------------------------------------------ messages

	private static string Channel(string ch)
	{
		return ch == Global ? Global : RoomChannel;
	}

	/// <summary>Forget the room channel (leaving a room).</summary>
	public void ClearRoom()
	{
		m_channels[RoomChannel].Clear();
		m_unread[RoomChannel] = false;
		if (m_active == RoomChannel)
		{
			Rebuild();
		}
	}

	public void AddHistory(string ch, LobbyChatLine[] lines)
	{
		ch = Channel(ch);
		m_channels[ch].Clear();
		if (lines != null)
		{
			foreach (LobbyChatLine line in lines)
			{
				Store(ch, line.from, line.pid, line.role, line.text, line.system);
			}
		}
		if (m_active == ch)
		{
			Rebuild();
		}
	}

	public void AddLine(string ch, string from, string pid, string role, string text, bool system)
	{
		ch = Channel(ch);
		Entry e = Store(ch, from, pid, role, text, system);
		if (e == null)
		{
			return;
		}
		if (m_active == ch)
		{
			AppendLabel(e);
		}
		else
		{
			m_unread[ch] = true;
			RefreshTabs();
		}
		if (m_place == Place.Match && !m_matchOpen && GameSettingsPanel.BubblesOn && (m_active == ch || ch == RoomChannel))
		{
			SpawnBubble(e);
		}
	}

	/// <summary>A note only this player sees (errors such as "blocked by the chat filter").</summary>
	public void AddNote(string text)
	{
		AddLine(m_active, "", "", "", text, system: true);
	}

	private Entry Store(string ch, string from, string pid, string role, string text, bool system)
	{
		if (string.IsNullOrEmpty(text))
		{
			return null;
		}
		if (!system && !string.IsNullOrEmpty(pid) && LoadBlocked().Contains(pid))
		{
			return null;
		}
		Entry e = new Entry { From = from, Pid = pid, Role = role, Text = text, System = system };
		List<Entry> list = m_channels[ch];
		list.Add(e);
		while (list.Count > MaxLines)
		{
			list.RemoveAt(0);
		}
		return e;
	}

	private static string Format(Entry e)
	{
		if (e.System)
		{
			return e.Text;
		}
		string prefix = e.Role == "host" ? "[HOST] " : (e.Role == "watching" ? "[WATCHING] " : (e.Role == "cpu" ? "[CPU] " : ""));
		return prefix + e.From + ": " + e.Text;
	}

	private void Rebuild()
	{
		foreach (GameObject go in m_lineObjects)
		{
			UnityEngine.Object.Destroy(go);
		}
		m_lineObjects.Clear();
		foreach (Entry e in m_channels[m_active])
		{
			AppendLabel(e, scroll: false);
		}
		ScrollToBottom();
	}

	private void AppendLabel(Entry e, bool scroll = true)
	{
		bool atBottom = m_scroll == null || m_scroll.verticalNormalizedPosition <= 0.02f || m_content.rect.height <= ((RectTransform)m_scroll.viewport).rect.height;
		TextMeshProUGUI label = BattleUI.Text("Line", m_content, Vector2.zero, new Vector2(0f, 28f), Format(e), 22f, e.System ? BattleUI.Lilac : Color.white, m_font, TextAlignmentOptions.TopLeft);
		label.richText = false;
		label.textWrappingMode = TextWrappingModes.Normal;
		label.overflowMode = TextOverflowModes.Overflow;
		if (e.System)
		{
			label.fontStyle = FontStyles.Italic;
		}
		ContentSizeFitter fitter = label.gameObject.AddComponent<ContentSizeFitter>();
		fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
		if (!e.System && !string.IsNullOrEmpty(e.Pid))
		{
			label.raycastTarget = true;
			Button button = label.gameObject.AddComponent<Button>();
			button.targetGraphic = label;
			Navigation nav = button.navigation;
			nav.mode = Navigation.Mode.None;
			button.navigation = nav;
			string pid = e.Pid;
			string name = e.From;
			string ch = m_active;
			button.onClick.AddListener(() => OpenCard(pid, name, ch));
		}
		m_lineObjects.Add(label.gameObject);
		while (m_lineObjects.Count > MaxLines)
		{
			UnityEngine.Object.Destroy(m_lineObjects[0]);
			m_lineObjects.RemoveAt(0);
		}
		if (scroll && atBottom)
		{
			ScrollToBottom();
		}
	}

	private void ScrollToBottom()
	{
		Canvas.ForceUpdateCanvases();
		if (m_scroll != null)
		{
			m_scroll.verticalNormalizedPosition = 0f;
		}
	}

	private void SetActiveChannel(string ch)
	{
		ch = Channel(ch);
		m_active = ch;
		m_unread[ch] = false;
		Rebuild();
		RefreshTabs();
	}

	private void ToggleChannel()
	{
		if (m_active == Global && m_inRoom)
		{
			SetActiveChannel(RoomChannel);
		}
		else if (m_active == RoomChannel)
		{
			SetActiveChannel(Global);
		}
	}

	private void RefreshTabs()
	{
		if (m_globalTab == null)
		{
			return;
		}
		Color on = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.4f);
		Color off = new Color(1f, 1f, 1f, 0.08f);
		m_globalTab.color = m_active == Global ? on : off;
		m_roomTab.color = m_active == RoomChannel ? on : off;
		m_globalTabText.text = "GLOBAL" + (m_unread[Global] ? " •" : "");
		m_roomTabText.text = "ROOM" + (m_unread[RoomChannel] ? " •" : "");
		m_roomTab.gameObject.SetActive(m_inRoom || m_active == RoomChannel);
	}

	// ------------------------------------------------------------------ bubbles

	private void SpawnBubble(Entry e)
	{
		const float width = 290f;
		string text = Format(e);
		RectTransform rt = BattleUI.Rect("Bubble", m_bubbleArea, Vector2.zero, new Vector2(width, 40f));
		rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
		rt.pivot = new Vector2(0.5f, 0f);
		Image bg = rt.gameObject.AddComponent<Image>();
		bg.sprite = BattleUI.RoundedRect();
		bg.type = Image.Type.Sliced;
		bg.color = new Color(BattleUI.Navy.r, BattleUI.Navy.g, BattleUI.Navy.b, 0.85f);
		bg.raycastTarget = false;
		TextMeshProUGUI label = BattleUI.Text("Text", rt, Vector2.zero, new Vector2(width - 24f, 40f), text, 20f, e.System ? BattleUI.Lilac : Color.white, m_font, TextAlignmentOptions.TopLeft);
		label.richText = false;
		label.textWrappingMode = TextWrappingModes.Normal;
		float height = Mathf.Min(label.GetPreferredValues(text, width - 24f, 0f).y, 140f) + 16f;
		label.rectTransform.sizeDelta = new Vector2(width - 24f, height - 16f);
		label.overflowMode = TextOverflowModes.Ellipsis;
		rt.sizeDelta = new Vector2(width, height);
		CanvasGroup group = rt.gameObject.AddComponent<CanvasGroup>();
		group.blocksRaycasts = false;
		foreach (Bubble b in m_bubbles)
		{
			b.Offset += height + 8f;
		}
		m_bubbles.Add(new Bubble { Rect = rt, Group = group, Height = height });
		while (m_bubbles.Count > MaxBubbles)
		{
			UnityEngine.Object.Destroy(m_bubbles[0].Rect.gameObject);
			m_bubbles.RemoveAt(0);
		}
	}

	private void UpdateBubbles()
	{
		for (int i = m_bubbles.Count - 1; i >= 0; i--)
		{
			Bubble b = m_bubbles[i];
			b.Age += Time.unscaledDeltaTime;
			float rise = Mathf.Min(b.Age, BubbleLife) * 28f;
			b.Rect.anchoredPosition = new Vector2(0f, b.Offset + rise);
			float fadeIn = Mathf.Clamp01(b.Age / 0.25f);
			float fadeOut = 1f - Mathf.Clamp01((b.Age - (BubbleLife - 2f)) / 2f);
			b.Group.alpha = fadeIn * fadeOut;
			if (b.Age >= BubbleLife || b.Offset + rise > m_bubbleArea.rect.height)
			{
				UnityEngine.Object.Destroy(b.Rect.gameObject);
				m_bubbles.RemoveAt(i);
			}
		}
	}

	private void ClearBubbles()
	{
		foreach (Bubble b in m_bubbles)
		{
			UnityEngine.Object.Destroy(b.Rect.gameObject);
		}
		m_bubbles.Clear();
	}

	// ------------------------------------------------------------------ frame

	private void Update()
	{
		RelayManager relay = RelayManager.Instance;
		bool netActive = Unity.Netcode.NetworkManager.Singleton != null && Unity.Netcode.NetworkManager.Singleton.IsListening;
		bool inMatch = netActive && relay != null && relay.MatchScene.IsValid() && relay.MatchScene.isLoaded;
		bool connected = Online && m_lobby != null && m_lobby.Status == OnlineLobbyClient.State.Connected;
		Place place = !connected ? Place.Hidden : (inMatch ? Place.Match : (netActive && m_inRoom ? Place.Room : (LobbyScreenVisible ? Place.Lobby : Place.Hidden)));
		if (CpuRoomMode)
		{
			// The CPU test room drives the chat itself (it also shows the CPU players' lines offline).
			inMatch = CpuRoom.InMatch;
			place = CpuRoom.ChatHidden ? Place.Hidden : (inMatch ? Place.Match : Place.Room);
		}
		if (place != m_place)
		{
			ApplyPlace(place);
		}
		UpdateBubbles();
		if (m_place == Place.Hidden || GameSettingsPanel.IsOpen)
		{
			ReleaseGameInput();
			return;
		}
		UpdateBanner(inMatch);
		Keyboard kb = Keyboard.current;
		if (kb != null && !m_input.isFocused)
		{
			if (kb.tKey.wasPressedThisFrame)
			{
				if (m_place == Place.Match && !m_matchOpen)
				{
					m_openedForTyping = true;
					SetMatchOpen(true);
				}
				m_input.ActivateInputField();
			}
			else if (kb.hKey.wasPressedThisFrame && m_place == Place.Match)
			{
				m_openedForTyping = false;
				SetMatchOpen(!m_matchOpen);
			}
		}
		if (m_input.isFocused && kb != null)
		{
			if (kb.escapeKey.wasPressedThisFrame)
			{
				m_input.text = "";
				m_input.DeactivateInputField();
				CloseIfOpenedForTyping();
			}
			else if (kb.tabKey.wasPressedThisFrame)
			{
				ToggleChannel();
			}
		}
		// While typing, the game must not react to letters (S swaps, D backs out, arrows move).
		if (m_input.isFocused)
		{
			HoldGameInput();
		}
		else
		{
			ReleaseGameInput();
		}
	}

	private void UpdateBanner(bool inMatch)
	{
		if (!OnlineGuard.LocalWatching || m_place == Place.Lobby || (OnlineGuard.LocalIsReferee && !inMatch))
		{
			m_banner.gameObject.SetActive(false);
			return;
		}
		m_banner.gameObject.SetActive(true);
		if (OnlineGuard.LocalIsReferee)
		{
			m_banner.text = "REFEREE  ·  you check every move; the match shows a couple of seconds behind live";
		}
		else if (RelayManager.Instance != null && RelayManager.Instance.WaitingForMatchEnd)
		{
			m_banner.text = "IN THE LOBBY  ·  waiting for the current match to end";
		}
		else if (!inMatch)
		{
			m_banner.text = "SPECTATING  ·  waiting for the players to pick characters";
		}
		else
		{
			m_banner.text = "SPECTATING";
		}
	}

	private void HoldGameInput()
	{
		PersistentInputReader reader = PersistentInputReader.Instance;
		if (m_suppressingGameInput || reader == null)
		{
			return;
		}
		m_previousSuppress = reader.IsSupressing;
		reader.SetSupressAllEvents(shouldSupressEvents: true);
		m_suppressingGameInput = true;
	}

	private void ReleaseGameInput()
	{
		PersistentInputReader reader = PersistentInputReader.Instance;
		if (!m_suppressingGameInput)
		{
			return;
		}
		m_suppressingGameInput = false;
		if (reader != null)
		{
			reader.SetSupressAllEvents(m_previousSuppress);
		}
	}

	private void OnDisable()
	{
		ReleaseGameInput();
	}

	private void Send()
	{
		string text = m_input.text.Trim();
		m_input.text = "";
		if (text.Length > 0 && m_lobby != null)
		{
			m_lobby.Send(new LobbyOut { t = "chat", ch = m_active, text = text });
		}
		if (m_place == Place.Match)
		{
			// Back to the game straight away.
			m_input.DeactivateInputField();
			CloseIfOpenedForTyping();
		}
		else
		{
			m_input.ActivateInputField();
		}
	}

	private void CloseIfOpenedForTyping()
	{
		if (m_openedForTyping && m_place == Place.Match)
		{
			m_openedForTyping = false;
			SetMatchOpen(false);
		}
	}

	// ------------------------------------------------------------------ layout

	private void ApplyPlace(Place place)
	{
		bool enteringMatch = place == Place.Match && m_place != Place.Match;
		m_place = place;
		m_canvas.gameObject.SetActive(place != Place.Hidden);
		if (m_input != null && m_input.isFocused)
		{
			m_input.DeactivateInputField();
		}
		switch (place)
		{
		case Place.Lobby:
			// Left column of the room list.
			SetPanel(new Vector2(-705f, -60f), new Vector2(460f, 800f), "Click a name for their card · Tab switches");
			m_panel.gameObject.SetActive(true);
			break;
		case Place.Room:
			// Bottom-left corner of the room / character select screen.
			SetPanel(new Vector2(-720f, -392f), new Vector2(450f, 280f), "T type · Tab switches");
			m_panel.gameObject.SetActive(true);
			break;
		case Place.Match:
			// Left margin, beside the boards. Players start hidden (bubbles only); spectators start open.
			SetPanel(new Vector2(-805f, -10f), new Vector2(300f, 900f), "T type · H hide");
			if (enteringMatch)
			{
				m_openedForTyping = false;
				SetMatchOpen(OnlineGuard.LocalWatching || OnlineGuard.LocalSeatIsCpu || (CpuRoomMode && CpuRoom.HostWatching));
			}
			break;
		}
		if (place != Place.Match)
		{
			ClearBubbles();
		}
		m_bubbleArea.gameObject.SetActive(place == Place.Match);
		RefreshTabs();
		ScrollToBottom();
	}

	private void SetMatchOpen(bool open)
	{
		m_matchOpen = open;
		m_panel.gameObject.SetActive(open);
		if (open)
		{
			ClearBubbles();
			ScrollToBottom();
		}
		else if (m_input.isFocused)
		{
			m_input.DeactivateInputField();
		}
	}

	private void SetPanel(Vector2 pos, Vector2 size, string hint)
	{
		m_panel.anchoredPosition = pos;
		m_panel.sizeDelta = size;
		m_hint.text = hint;
	}

	// ------------------------------------------------------------------ player card

	private void OpenCard(string pid, string name, string ch)
	{
		m_cardPid = pid;
		m_cardName_ = name;
		m_cardChannel = ch;
		m_cardName.text = name;
		SetCardIcon("");
		m_cardRecord.text = "";
		m_cardStatus.text = "Loading record...";
		bool me = pid == MyPid;
		m_blockButton.SetActive(!me);
		m_reportButton.SetActive(!me);
		m_muteButton.SetActive(!me && IsHost && ch == RoomChannel);
		m_kickButton.SetActive(!me && IsHost && ch == RoomChannel);
		m_card.SetActive(true);
		m_lobby.Send(new LobbyOut { t = "profile", pid = pid });
	}

	/// <summary>The server's answer to a profile request.</summary>
	public void ShowProfile(LobbyIn msg)
	{
		if (m_card == null || !m_card.activeSelf || msg.pid != m_cardPid)
		{
			return;
		}
		m_cardName.text = msg.name;
		SetCardIcon(msg.icon);
		m_cardRecord.text = OnlineIdentity.FormatRecord(msg.wins, msg.losses, msg.draws);
		m_cardStatus.text = msg.online ? "Online now" : "Offline";
	}

	/// <summary>A profile request failed (for example, no record yet).</summary>
	public void ProfileFailed(string text)
	{
		if (m_card != null && m_card.activeSelf)
		{
			m_cardStatus.text = text;
		}
	}

	private void Block()
	{
		List<string> list = LoadBlockedOrdered();
		if (!list.Contains(m_cardPid))
		{
			list.Add(m_cardPid);
		}
		SaveBlocked(list);
		m_lobby.Send(new LobbyOut { t = "block", pid = m_cardPid });
		AddNote("You blocked " + m_cardName_ + ". You won't see their messages, and they can't join rooms you host.");
		m_card.SetActive(false);
	}

	private void Report()
	{
		m_lobby.Send(new LobbyOut { t = "report", pid = m_cardPid, ch = m_cardChannel, text = "Reported from " + m_cardChannel + " chat" });
		m_card.SetActive(false);
	}

	private void HostAction(string action)
	{
		m_lobby.Send(new LobbyOut { t = action, pid = m_cardPid });
		m_card.SetActive(false);
		HostActionSent?.Invoke(action);
	}

	// ------------------------------------------------------------------ UI

	private void Build()
	{
		// Overlay, so the match scene's own UI can never cover it.
		m_canvas = BattleUI.Canvas("OnlineChatCanvas", transform, 320, overlay: true);

		m_bubbleArea = BattleUI.Rect("Bubbles", m_canvas.transform, new Vector2(-805f, -40f), new Vector2(300f, 820f));

		m_panel = BattleUI.Rect("ChatPanel", m_canvas.transform, Vector2.zero, new Vector2(460f, 720f));
		Image bg = m_panel.gameObject.AddComponent<Image>();
		bg.sprite = BattleUI.RoundedRect();
		bg.type = Image.Type.Sliced;
		bg.color = new Color(BattleUI.Navy.r, BattleUI.Navy.g, BattleUI.Navy.b, 0.9f);
		bg.raycastTarget = true;

		// Tabs.
		Button globalTab = BattleUI.PillButton("GlobalTab", m_panel, Vector2.zero, new Vector2(130f, 40f), "GLOBAL", 20f, m_font, out m_globalTab, out m_globalTabText);
		AnchorTopLeft((RectTransform)globalTab.transform, new Vector2(14f, -10f));
		globalTab.onClick.AddListener(() => SetActiveChannel(Global));
		Button roomTab = BattleUI.PillButton("RoomTab", m_panel, Vector2.zero, new Vector2(130f, 40f), "ROOM", 20f, m_font, out m_roomTab, out m_roomTabText);
		AnchorTopLeft((RectTransform)roomTab.transform, new Vector2(152f, -10f));
		roomTab.onClick.AddListener(() =>
		{
			if (m_inRoom)
			{
				SetActiveChannel(RoomChannel);
			}
		});
		m_globalTabText.richText = false;
		m_roomTabText.richText = false;

		m_hint = BattleUI.Text("Hint", m_panel, Vector2.zero, new Vector2(400f, 22f), "", 15f, new Color(1f, 1f, 1f, 0.5f), m_font, TextAlignmentOptions.Left);
		m_hint.richText = false;
		m_hint.overflowMode = TextOverflowModes.Ellipsis;
		RectTransform hrt = m_hint.rectTransform;
		hrt.anchorMin = new Vector2(0f, 1f);
		hrt.anchorMax = new Vector2(1f, 1f);
		hrt.pivot = new Vector2(0.5f, 1f);
		hrt.offsetMin = new Vector2(16f, -76f);
		hrt.offsetMax = new Vector2(-16f, -54f);

		// Scrolling message list.
		RectTransform viewport = BattleUI.Rect("Viewport", m_panel, Vector2.zero, Vector2.zero);
		viewport.anchorMin = Vector2.zero;
		viewport.anchorMax = Vector2.one;
		viewport.offsetMin = new Vector2(14f, 80f);
		viewport.offsetMax = new Vector2(-14f, -80f);
		viewport.gameObject.AddComponent<RectMask2D>();
		Image hit = viewport.gameObject.AddComponent<Image>();
		hit.color = new Color(0f, 0f, 0f, 0f);
		hit.raycastTarget = true;

		m_content = BattleUI.Rect("Content", viewport, Vector2.zero, Vector2.zero);
		m_content.anchorMin = new Vector2(0f, 1f);
		m_content.anchorMax = new Vector2(1f, 1f);
		m_content.pivot = new Vector2(0.5f, 1f);
		m_content.offsetMin = Vector2.zero;
		m_content.offsetMax = Vector2.zero;
		VerticalLayoutGroup layout = m_content.gameObject.AddComponent<VerticalLayoutGroup>();
		layout.childAlignment = TextAnchor.UpperLeft;
		layout.childControlHeight = true;
		layout.childControlWidth = true;
		layout.childForceExpandHeight = false;
		layout.childForceExpandWidth = true;
		layout.spacing = 4f;
		layout.padding = new RectOffset(0, 8, 0, 0);
		ContentSizeFitter contentFit = m_content.gameObject.AddComponent<ContentSizeFitter>();
		contentFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		m_scroll = m_panel.gameObject.AddComponent<ScrollRect>();
		m_scroll.viewport = viewport;
		m_scroll.content = m_content;
		m_scroll.horizontal = false;
		m_scroll.vertical = true;
		m_scroll.movementType = ScrollRect.MovementType.Clamped;
		m_scroll.scrollSensitivity = 30f;
		m_scroll.inertia = false;

		// Input row.
		Image fieldBg = BattleUI.Image("Input", m_panel, Vector2.zero, new Vector2(0f, 52f), BattleUI.RoundedRect(), new Color(1f, 1f, 1f, 0.12f), sliced: true);
		fieldBg.raycastTarget = true;
		RectTransform frt = fieldBg.rectTransform;
		frt.anchorMin = new Vector2(0f, 0f);
		frt.anchorMax = new Vector2(1f, 0f);
		frt.pivot = new Vector2(0.5f, 0f);
		frt.offsetMin = new Vector2(14f, 14f);
		frt.offsetMax = new Vector2(-104f, 66f);
		RectTransform area = BattleUI.Stretch("TextArea", fieldBg.transform);
		area.offsetMin = new Vector2(12f, 6f);
		area.offsetMax = new Vector2(-12f, -6f);
		area.gameObject.AddComponent<RectMask2D>();
		TextMeshProUGUI placeholder = BattleUI.Text("Placeholder", area, Vector2.zero, Vector2.zero, "Say something...", 22f, new Color(1f, 1f, 1f, 0.4f), m_font, TextAlignmentOptions.Left);
		Fill(placeholder.rectTransform);
		placeholder.richText = false;
		TextMeshProUGUI text = BattleUI.Text("Text", area, Vector2.zero, Vector2.zero, "", 22f, Color.white, m_font, TextAlignmentOptions.Left);
		Fill(text.rectTransform);
		text.richText = false;
		fieldBg.gameObject.SetActive(false);
		m_input = fieldBg.gameObject.AddComponent<TMP_InputField>();
		m_input.textViewport = area;
		m_input.textComponent = text;
		m_input.placeholder = placeholder;
		m_input.targetGraphic = fieldBg;
		m_input.characterLimit = MaxChars;
		m_input.richText = false;
		m_input.lineType = TMP_InputField.LineType.SingleLine;
		if (m_font != null)
		{
			m_input.fontAsset = m_font;
		}
		m_input.onSubmit.AddListener(_ => Send());
		fieldBg.gameObject.SetActive(true);

		Button send = BattleUI.PillButton("Send", m_panel, Vector2.zero, new Vector2(80f, 52f), "SEND", 20f, m_font, out Image _, out TextMeshProUGUI _);
		RectTransform srt = (RectTransform)send.transform;
		srt.anchorMin = srt.anchorMax = new Vector2(1f, 0f);
		srt.pivot = new Vector2(1f, 0f);
		srt.anchoredPosition = new Vector2(-14f, 14f);
		send.onClick.AddListener(Send);

		m_banner = BattleUI.Text("SpectatingBanner", m_canvas.transform, new Vector2(0f, 500f), new Vector2(1400f, 50f), "", 30f, BattleUI.Gold, m_font);
		m_banner.richText = false;
		BattleUI.Outline(m_banner, 0.2f, Color.black);
		m_banner.gameObject.SetActive(false);

		BuildCard();
		RefreshTabs();
	}

	private void BuildCard()
	{
		RectTransform box = BattleUI.Rect("PlayerCard", m_canvas.transform, Vector2.zero, new Vector2(460f, 560f));
		m_card = box.gameObject;
		Image bg = box.gameObject.AddComponent<Image>();
		bg.sprite = BattleUI.RoundedRect();
		bg.type = Image.Type.Sliced;
		bg.color = BattleUI.DeepPurple;
		bg.raycastTarget = true;
		Image frame = BattleUI.Image("Frame", box, Vector2.zero, new Vector2(460f, 560f), BattleUI.RoundedRing(), BattleUI.Lilac, sliced: true);
		frame.raycastTarget = false;
		TextMeshProUGUI header = BattleUI.Text("Header", box, new Vector2(0f, 240f), new Vector2(400f, 30f), "PLAYER", 20f, BattleUI.Lilac, m_font);
		header.richText = false;
		m_cardIcon = PlayerLooks.IconView("Icon", box, new Vector2(-160f, 196f), 76f);
		m_cardName = BattleUI.Text("Name", box, new Vector2(45f, 200f), new Vector2(320f, 50f), "", 36f, Color.white, m_font);
		m_cardName.richText = false;
		m_cardName.overflowMode = TextOverflowModes.Ellipsis;
		m_cardRecord = BattleUI.Text("Record", box, new Vector2(0f, 150f), new Vector2(420f, 40f), "", 28f, BattleUI.Gold, m_font);
		m_cardRecord.richText = false;
		m_cardStatus = BattleUI.Text("Status", box, new Vector2(0f, 112f), new Vector2(420f, 30f), "", 20f, new Color(1f, 1f, 1f, 0.6f), m_font);
		m_cardStatus.richText = false;
		Button block = BattleUI.PillButton("Block", box, new Vector2(0f, 50f), new Vector2(340f, 54f), "BLOCK", 24f, m_font, out Image _, out TextMeshProUGUI _);
		block.onClick.AddListener(Block);
		m_blockButton = block.gameObject;
		Button report = BattleUI.PillButton("Report", box, new Vector2(0f, -14f), new Vector2(340f, 54f), "REPORT", 24f, m_font, out Image _, out TextMeshProUGUI _);
		report.onClick.AddListener(Report);
		m_reportButton = report.gameObject;
		Button mute = BattleUI.PillButton("Mute", box, new Vector2(0f, -78f), new Vector2(340f, 54f), "MUTE IN THIS ROOM", 24f, m_font, out Image _, out TextMeshProUGUI _);
		mute.onClick.AddListener(() => HostAction("mute"));
		m_muteButton = mute.gameObject;
		Button kick = BattleUI.PillButton("Kick", box, new Vector2(0f, -142f), new Vector2(340f, 54f), "REMOVE FROM ROOM", 24f, m_font, out Image _, out TextMeshProUGUI _);
		kick.onClick.AddListener(() => HostAction("kick"));
		m_kickButton = kick.gameObject;
		Button close = BattleUI.PillButton("Close", box, new Vector2(0f, -222f), new Vector2(340f, 54f), "CLOSE", 24f, m_font, out Image _, out TextMeshProUGUI _);
		close.onClick.AddListener(() => m_card.SetActive(false));
		m_card.SetActive(false);
	}

	private void SetCardIcon(string icon)
	{
		if (m_cardIcon != null)
		{
			PlayerLooks.SetIcon(m_cardIcon, icon);
		}
	}

	private static void AnchorTopLeft(RectTransform rt, Vector2 offset)
	{
		rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
		rt.pivot = new Vector2(0f, 1f);
		rt.anchoredPosition = offset;
	}

	private static void Fill(RectTransform rt)
	{
		rt.anchorMin = Vector2.zero;
		rt.anchorMax = Vector2.one;
		rt.offsetMin = Vector2.zero;
		rt.offsetMax = Vector2.zero;
	}
}
