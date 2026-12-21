using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// After an online match in a listed room: you stay in the room. A panel at the bottom shows the
/// result (and the series score for best-of rooms). The host gets NEXT GAME / REMATCH and LEAVE
/// ROOM; the other player and spectators wait for the host or leave. In a best-of series the next
/// game starts by itself after a few seconds until someone has won the series.
///
/// The match scene's own "Menu" button is hidden here, because pressing it ended the whole online
/// session (it's easy to hit while mashing keys at the end of a match).
/// </summary>
public class OnlineMatchEndPanel : MonoBehaviour
{
	private const float ShowDelay = 4.6f;

	private const float AutoNextSeconds = 6f;

	private RelayManager m_relay;

	private TMP_FontAsset m_font;

	private Canvas m_canvas;

	private TextMeshProUGUI m_title;

	private TextMeshProUGUI m_detail;

	private Button m_primary;

	private Button m_lobby;

	private TextMeshProUGUI m_primaryText;

	private string m_lastOutcome;

	private float m_endedAt = -1f;

	private int m_endedSceneHandle = -1;

	private int m_lastSceneHandle = -1;

	private bool m_resetTallyOnNextMatch;

	private bool m_seriesOver;

	private bool m_sentNext;

	private string m_score = "";

	public static void Attach(RelayManager relay, Transform parent, TMP_FontAsset font)
	{
		GameObject go = new GameObject("OnlineMatchEndPanel");
		go.transform.SetParent(parent, worldPositionStays: false);
		OnlineMatchEndPanel panel = go.AddComponent<OnlineMatchEndPanel>();
		panel.m_relay = relay;
		panel.m_font = font;
	}

	private void Start()
	{
		OnlineGuard.LocalOutcome += OnLocalMatchEnded;
		Build();
		m_canvas.gameObject.SetActive(false);
	}

	private void OnDestroy()
	{
		OnlineGuard.LocalOutcome -= OnLocalMatchEnded;
	}

	private void OnLocalMatchEnded(string outcome)
	{
		m_lastOutcome = outcome;
	}

	private LobbyRules Rules
	{
		get
		{
			LobbyRules r = NetworkManager.Singleton != null && NetworkManager.Singleton.IsHost ? OnlineGuard.HostRules : OnlineSession.RoomRules;
			return r ?? new LobbyRules();
		}
	}

	private void Update()
	{
		NetworkServerReciever rec = NetworkServerReciever.Instance;
		bool inMatch = m_relay != null && m_relay.MatchScene.IsValid() && m_relay.MatchScene.isLoaded;
		if (!inMatch || rec == null || !OnlineSession.ReopenRoomList)
		{
			Hide();
			return;
		}
		int handle = m_relay.MatchScene.handle;
		if (handle != m_lastSceneHandle)
		{
			// A new match scene: a fresh game (rematch or next game of the series).
			m_lastSceneHandle = handle;
			m_endedAt = -1f;
			m_sentNext = false;
			m_lastOutcome = null;
			if (m_resetTallyOnNextMatch && TallyManager.Instance != null)
			{
				TallyManager.Instance.ResetTally();
			}
			m_resetTallyOnNextMatch = false;
			Hide();
		}
		if (m_sentNext || !rec.HasEnded)
		{
			return;
		}
		if (m_endedAt < 0f || m_endedSceneHandle != handle)
		{
			m_endedAt = Time.unscaledTime;
			m_endedSceneHandle = handle;
		}
		if (Time.unscaledTime - m_endedAt < ShowDelay)
		{
			return;
		}
		if (!m_canvas.gameObject.activeSelf)
		{
			Show();
		}
		Refresh();
	}

	private void Show()
	{
		HideSceneMenuButtons();
		if (OnlineChatPanel.Instance != null)
		{
			OnlineChatPanel.Instance.OpenAtMatchEnd();
		}
		LobbyRules rules = Rules;
		int need = rules.bestOf / 2 + 1;
		int you = TallyManager.Instance != null ? TallyManager.Instance.P1_SCORE : 0;
		int them = TallyManager.Instance != null ? TallyManager.Instance.P2_SCORE : 0;
		m_seriesOver = rules.bestOf <= 1 || you >= need || them >= need;
		if (m_seriesOver)
		{
			m_resetTallyOnNextMatch = rules.bestOf > 1;
		}
		// Watching, or your seat is a CPU (CPU vs CPU): name the seats, not "you".
		bool spectator = OnlineGuard.LocalWatching || OnlineGuard.LocalSeatIsCpu;
		if (spectator && !OnlineGuard.LeftIsSeat0)
		{
			// The scores are left/right; here the left board is Player 2 (a CPU in seat 1).
			int left = you;
			you = them;
			them = left;
		}
		string youName = spectator ? "PLAYER 1" : "YOU";
		if (rules.bestOf > 1 && m_seriesOver)
		{
			m_title.text = you > them ? (spectator ? "PLAYER 1 WINS THE SERIES" : "YOU WIN THE SERIES!") : (spectator ? "PLAYER 2 WINS THE SERIES" : "OPPONENT WINS THE SERIES");
		}
		else if (spectator)
		{
			m_title.text = "MATCH OVER";
		}
		else
		{
			m_title.text = m_lastOutcome == "win" ? "YOU WIN!" : (m_lastOutcome == "draw" ? "DRAW" : "YOU LOSE");
		}
		string score = rules.bestOf > 1 ? youName + " " + you + " - " + them + (spectator ? " PLAYER 2" : " OPPONENT") + "  ·  BEST OF " + rules.bestOf : "";
		m_score = score;
		// CameraResolution moves even hidden canvases onto the scene camera during loading.
		m_canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		m_canvas.gameObject.SetActive(true);
	}

	private void Refresh()
	{
		bool host = NetworkManager.Singleton != null && NetworkManager.Singleton.IsHost;
		m_lobby.gameObject.SetActive(host);
		bool opponentHere = host ? OnlineGuard.HostHasOpponent() : NetworkManager.Singleton != null && NetworkManager.Singleton.IsConnectedClient;
		string line;
		if (host)
		{
			m_primary.gameObject.SetActive(opponentHere && (!m_seriesOver || Rules.rematch));
			if (!m_seriesOver)
			{
				int left = Mathf.CeilToInt(AutoNextSeconds - (Time.unscaledTime - m_endedAt - ShowDelay));
				m_primaryText.text = "NEXT GAME (" + Mathf.Max(0, left) + ")";
				line = "Next game starts automatically.";
				if (left <= 0)
				{
					StartNext();
				}
			}
			else
			{
				m_primaryText.text = "REMATCH";
				line = opponentHere ? "Press REMATCH (or Enter) to play again." : "Your opponent left.";
			}
			Keyboard kb = Keyboard.current;
			if (kb != null && kb.enterKey.wasPressedThisFrame && m_primary.gameObject.activeSelf)
			{
				StartNext();
			}
		}
		else
		{
			m_primary.gameObject.SetActive(false);
			line = m_seriesOver ? "Waiting for the host to start a rematch..." : "Next game starts in a moment...";
		}
		m_detail.text = (m_score.Length > 0 ? m_score + "\n" : "") + line;
	}

	private void StartNext()
	{
		if (m_sentNext)
		{
			return;
		}
		NetworkServerReciever rec = NetworkServerReciever.Instance;
		if (rec == null || rec.LocalPlayerPodManager == null || !OnlineGuard.HostHasOpponent())
		{
			return;
		}
		m_sentNext = true;
		rec.LocalPlayerPodManager.HostRematch();
	}

	private void BackToLobby()
	{
		NetworkServerReciever rec = NetworkServerReciever.Instance;
		if (m_sentNext || rec == null || !rec.IsHost || !rec.HasEnded)
		{
			return;
		}
		OnlineSeatPanel seats = transform.parent.GetComponentInChildren<OnlineSeatPanel>(true);
		if (seats == null) return;
		m_sentNext = true;
		Hide();
		seats.ReturnToLobby(rec);
	}

	private void Leave()
	{
		Hide();
		OnlineSession.LeavingOnPurpose = true;
		m_relay.ReturnToMainMenu();
	}

	private void Hide()
	{
		if (m_canvas != null && m_canvas.gameObject.activeSelf)
		{
			m_canvas.gameObject.SetActive(false);
		}
	}

	/// <summary>The match scene's "Menu" (ends the session) and its own Rematch button; ours replace them.</summary>
	private void HideSceneMenuButtons()
	{
		Scene scene = m_relay.MatchScene;
		foreach (Button b in FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
		{
			if (b.gameObject.scene != scene)
			{
				continue;
			}
			for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
			{
				string method = b.onClick.GetPersistentMethodName(i);
				if (method == "GoToMenu" || method == "HostRematch")
				{
					b.gameObject.SetActive(false);
					break;
				}
			}
		}
	}

	private void Build()
	{
		// Overlay with a high order: the match scene's score screens were drawing over it.
		m_canvas = BattleUI.Canvas("OnlineMatchEndCanvas", transform, 330, overlay: true);
		Transform root = m_canvas.transform;
		Image box = BattleUI.Image("Box", root, new Vector2(0f, -390f), new Vector2(980f, 250f), BattleUI.RoundedRect(26), new Color(0.08f, 0.06f, 0.2f, 0.94f), sliced: true);
		box.raycastTarget = true;
		BattleUI.Image("Ring", box.transform, Vector2.zero, new Vector2(980f, 250f), BattleUI.RoundedRing(26, 5), BattleUI.Lilac, sliced: true);
		m_title = BattleUI.Text("Title", box.transform, new Vector2(-130f, 70f), new Vector2(680f, 80f), "", 56f, BattleUI.Gold, m_font);
		m_title.richText = false;
		m_title.enableAutoSizing = true;
		m_title.fontSizeMin = 28f;
		m_title.fontSizeMax = 56f;
		BattleUI.Outline(m_title, 0.2f, Color.black);
		m_detail = BattleUI.Text("Detail", box.transform, new Vector2(-130f, -30f), new Vector2(680f, 100f), "", 24f, Color.white, m_font);
		m_detail.richText = false;
		m_detail.textWrappingMode = TextWrappingModes.Normal;
		m_primary = BattleUI.PillButton("Primary", box.transform, new Vector2(340f, 73f), new Vector2(260f, 60f), "REMATCH", 30f, m_font, out Image primaryBg, out m_primaryText);
		primaryBg.color = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.4f);
		m_primary.onClick.AddListener(StartNext);
		m_lobby = BattleUI.PillButton("Lobby", box.transform, new Vector2(340f, 0f), new Vector2(260f, 60f), "BACK TO LOBBY", 24f, m_font, out Image _, out TextMeshProUGUI _);
		m_lobby.onClick.AddListener(BackToLobby);
		Button leave = BattleUI.PillButton("Leave", box.transform, new Vector2(340f, -73f), new Vector2(260f, 60f), "LEAVE ROOM", 26f, m_font, out Image _, out TextMeshProUGUI _);
		leave.onClick.AddListener(Leave);
	}
}
