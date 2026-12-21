using System.Collections;
using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Battle-mode look for the online room: waiting for an opponent, character select and loading.
///
/// It sits on top of the game's own online character select and only mirrors it: the original
/// CharacterSelectGrid still reads the keys and sends every move and ready-up over the network,
/// so the netcode is unchanged. Mouse clicks on a tile or READY go through the same grid methods.
/// Layout: your card on the left (with the chat box under it, bottom left), the fighter grid in
/// the middle, the opponent's card on the right, and room info plus buttons at the bottom right.
/// </summary>
public class OnlineSelectScreen : MonoBehaviour
{
	private const float TileSize = 150f;

	private const float TileGap = 16f;

	private RelayManager m_relay;

	private TMP_FontAsset m_font;

	private Canvas m_canvas;

	private Panel m_you;

	private Panel m_them;

	private TextMeshProUGUI m_title;

	private TextMeshProUGUI m_prompt;

	private TextMeshProUGUI m_roomInfo;

	private TextMeshProUGUI m_hints;

	private Button m_readyButton;

	private TextMeshProUGUI m_readyText;

	private RectTransform m_gridRoot;

	private GameObject m_waitingNotice;

	private readonly List<Tile> m_tiles = new List<Tile>();

	private int m_builtRows = -1;

	private int m_builtCols = -1;

	private CharacterType m_shownYou = CharacterType.None;

	private CharacterType m_shownThem = CharacterType.None;

	private class Panel
	{
		public RectTransform Root;

		public Image Art;

		public TextMeshProUGUI Question;

		public TextMeshProUGUI Header;

		public TextMeshProUGUI Name;

		public TextMeshProUGUI Status;

		public TextMeshProUGUI Ready;

		public Coroutine Anim;
	}

	private class Tile
	{
		public Vector2Int Cell;

		public Image Frame;

		public Image Portrait;

		public TextMeshProUGUI Name;

		public Image YouRing;

		public Image ThemRing;

		public GameObject YouBadge;

		public GameObject ThemBadge;

		public CharacterType Type = CharacterType.None;
	}

	public static void Attach(RelayManager relay, Transform parent, TMP_FontAsset font)
	{
		GameObject go = new GameObject("OnlineSelectScreen");
		go.transform.SetParent(parent, worldPositionStays: false);
		OnlineSelectScreen screen = go.AddComponent<OnlineSelectScreen>();
		screen.m_relay = relay;
		screen.m_font = font;
	}

	private void Start()
	{
		Build();
		m_canvas.gameObject.SetActive(false);
	}

	private void Update()
	{
		NetworkManager nm = NetworkManager.Singleton;
		bool netActive = nm != null && nm.IsListening;
		bool inMatch = m_relay != null && m_relay.MatchScene.IsValid() && m_relay.MatchScene.isLoaded;
		bool show = netActive && !inMatch && OnlineSession.ReopenRoomList && NetworkServerReciever.Instance != null;
		if (m_canvas.gameObject.activeSelf != show)
		{
			m_canvas.gameObject.SetActive(show);
			if (show)
			{
				OnlineMusic.Play();
			}
		}
		if (!show)
		{
			return;
		}
		CharacterSelectGrid grid = Grid;
		bool selecting = grid != null && grid.isActiveAndEnabled && grid.characters != null;
		if (grid != null && grid.characters != null && (grid.rows != m_builtRows || grid.cols != m_builtCols))
		{
			BuildGrid(grid);
		}
		m_title.text = string.IsNullOrEmpty(OnlineSession.RoomTitle) ? "ONLINE MATCH" : OnlineSession.RoomTitle.ToUpperInvariant();
		m_roomInfo.text = RulesLine();
		bool waiting = m_relay != null && m_relay.WaitingForMatchEnd;
		m_waitingNotice.SetActive(waiting);
		m_gridRoot.gameObject.SetActive(!waiting);
		if (waiting)
		{
			ShowSpectating();
			m_you.Name.text = m_them.Name.text = "IN MATCH";
			m_prompt.text = "IN THE LOBBY";
			m_hints.text = "Room chat is open. You will see the next match automatically.";
			return;
		}
		if (OnlineGuard.LocalIsSpectator || (OnlineGuard.LocalWatching && !nm.IsServer))
		{
			ShowSpectating();
			return;
		}
		if (OnlineGuard.LocalIsReferee)
		{
			ShowRefereeing(grid, selecting);
			return;
		}
		bool hasOpponent = nm.IsHost ? OnlineGuard.HostHasOpponent() : nm.IsConnectedClient && OnlineGuard.LocalHasOpponent;
		if (!hasOpponent)
		{
			ShowWaiting();
			return;
		}
		if (selecting)
		{
			ShowSelecting(grid);
		}
		else
		{
			ShowLoading(grid);
		}
	}

	private string RulesLine()
	{
		LobbyRules r = NetworkManager.Singleton.IsHost ? OnlineGuard.HostRules : OnlineSession.RoomRules;
		if (r == null)
		{
			return "";
		}
		string series = r.bestOf > 1 ? "BEST OF " + r.bestOf : "SINGLE MATCH";
		string score = "";
		if (r.bestOf > 1 && TallyManager.Instance != null && (TallyManager.Instance.P1_SCORE > 0 || TallyManager.Instance.P2_SCORE > 0))
		{
			score = "  ·  " + TallyManager.Instance.P1_SCORE + " - " + TallyManager.Instance.P2_SCORE;
		}
		return series + score + "  ·  SPEED " + r.speed;
	}

	// ------------------------------------------------------------------ states

	private void ShowWaiting()
	{
		SetPanel(m_you, CharacterType.None, ref m_shownYou, true, "YOU", "Pick once an opponent joins");
		SetPanel(m_them, CharacterType.None, ref m_shownThem, false, "OPPONENT", "");
		m_them.Name.text = "WAITING...";
		m_you.Ready.gameObject.SetActive(false);
		m_them.Ready.gameObject.SetActive(false);
		m_prompt.text = NetworkManager.Singleton.IsHost || NetworkManager.Singleton.IsConnectedClient ? "WAITING FOR AN OPPONENT" : "CONNECTING...";
		m_hints.text = NetworkManager.Singleton.IsHost ? "Your room is on the room list. Press PLAYERS (top right) to choose who plays, or wait for someone to join." : "";
		m_readyButton.gameObject.SetActive(false);
		SetCursors(null);
	}

	/// <summary>A host who sits out: both seats' picks, read from the grid the seated players drive.</summary>
	private void ShowRefereeing(CharacterSelectGrid grid, bool selecting)
	{
		m_readyButton.gameObject.SetActive(false);
		if (!OnlineGuard.SeatsFull())
		{
			int seated = OnlineGuard.SeatedCount();
			SetPanel(m_you, CharacterType.None, ref m_shownYou, true, "PLAYER 1", "");
			SetPanel(m_them, CharacterType.None, ref m_shownThem, false, "PLAYER 2", "");
			m_you.Name.text = seated >= 1 ? "JOINED" : "WAITING...";
			m_them.Name.text = seated >= 2 ? "JOINED" : "WAITING...";
			m_you.Ready.gameObject.SetActive(false);
			m_them.Ready.gameObject.SetActive(false);
			m_prompt.text = "WAITING FOR PLAYERS (" + seated + "/2)";
			m_hints.text = "Press PLAYERS (top right) to choose who plays: you, anyone in the room, or a CPU.";
			SetCursors(null);
			return;
		}
		if (grid == null)
		{
			return;
		}
		bool loading = !selecting;
		SetPanel(m_you, grid.P1Character, ref m_shownYou, true, "PLAYER 1", loading || grid.P1_READY ? "Locked in" : "Choosing...");
		SetPanel(m_them, grid.P2Character, ref m_shownThem, false, "PLAYER 2", loading || grid.P2_READY ? "Locked in" : "Choosing...");
		m_you.Ready.gameObject.SetActive(loading || grid.P1_READY);
		m_them.Ready.gameObject.SetActive(loading || grid.P2_READY);
		m_prompt.text = loading ? "LOADING MATCH..." : "PLAYERS ARE PICKING";
		m_hints.text = "You're watching and checking this match. PLAYERS (top right) changes who plays.";
		SetCursors(loading ? null : grid);
	}

	private void ShowSpectating()
	{
		SetPanel(m_you, CharacterType.None, ref m_shownYou, true, "PLAYER 1", "");
		SetPanel(m_them, CharacterType.None, ref m_shownThem, false, "PLAYER 2", "");
		m_you.Name.text = m_them.Name.text = OnlineGuard.BetweenPicks ? "WAITING..." : "PICKING...";
		m_you.Ready.gameObject.SetActive(false);
		m_them.Ready.gameObject.SetActive(false);
		m_prompt.text = OnlineGuard.LocalIsSpectator ? "SPECTATING" : "WAITING YOUR TURN";
		m_hints.text = OnlineGuard.LocalIsSpectator ? "The match shows here as soon as both players are ready." : "The host picks who plays. You watch until it's your turn.";
		m_readyButton.gameObject.SetActive(false);
		SetCursors(null);
	}

	private void ShowSelecting(CharacterSelectGrid grid)
	{
		SetPanel(m_you, grid.P1Character, ref m_shownYou, true, "YOU", grid.P1_READY ? "Locked in" : "Choose your fighter");
		SetPanel(m_them, grid.P2Character, ref m_shownThem, false, "OPPONENT", grid.P2_READY ? "Locked in" : "Choosing...");
		m_you.Ready.gameObject.SetActive(grid.P1_READY);
		m_them.Ready.gameObject.SetActive(grid.P2_READY);
		m_prompt.text = grid.P1_READY ? (grid.P2_READY ? "GET READY!" : "WAITING FOR OPPONENT") : "CHOOSE YOUR FIGHTER";
		m_hints.text = "Arrows: move   S / Enter: select   D: cancel   Click a fighter, then READY";
		m_readyButton.gameObject.SetActive(true);
		m_readyText.text = grid.P1_READY ? "CANCEL" : "READY";
		SetCursors(grid);
	}

	private void ShowLoading(CharacterSelectGrid grid)
	{
		if (grid != null)
		{
			SetPanel(m_you, grid.P1Character, ref m_shownYou, true, "YOU", "Locked in");
			SetPanel(m_them, grid.P2Character, ref m_shownThem, false, "OPPONENT", "Locked in");
		}
		m_you.Ready.gameObject.SetActive(true);
		m_them.Ready.gameObject.SetActive(true);
		m_prompt.text = "LOADING MATCH...";
		m_hints.text = "";
		m_readyButton.gameObject.SetActive(false);
		SetCursors(null);
	}

	private void SetCursors(CharacterSelectGrid grid)
	{
		foreach (Tile t in m_tiles)
		{
			bool you = grid != null && t.Cell == grid.Cursor1;
			bool them = grid != null && t.Cell == grid.Cursor2;
			t.YouRing.enabled = you;
			t.ThemRing.enabled = them && !you;
			t.YouBadge.SetActive(you);
			t.ThemBadge.SetActive(them);
		}
	}

	private void SetPanel(Panel panel, CharacterType type, ref CharacterType shown, bool isLeft, string header, string status)
	{
		panel.Header.text = header;
		panel.Status.text = status;
		if (type == shown)
		{
			return;
		}
		shown = type;
		CharacterData data = FindData(type);
		// The same splash art the game's own select screen shows; portraits if a character has none.
		Sprite art = data == null ? null : First(data.CharacterSplashSprite, isLeft ? data.CharacterPortraitLeft : data.CharacterPortraitRight, data.CharacterPortraitRight, data.CharacterPortraitLeft);
		panel.Art.sprite = art;
		panel.Art.enabled = art != null;
		panel.Question.gameObject.SetActive(art == null);
		panel.Name.text = type == CharacterType.None ? "?" : BattleRoster.DefaultName(type).ToUpperInvariant();
		if (art != null)
		{
			if (panel.Anim != null)
			{
				StopCoroutine(panel.Anim);
			}
			panel.Anim = StartCoroutine(SlideIn(panel, isLeft ? -60f : 60f));
		}
	}

	private IEnumerator SlideIn(Panel panel, float fromX)
	{
		float t = 0f;
		while (t < 1f)
		{
			t += Time.unscaledDeltaTime / 0.18f;
			float e = BattleUI.EaseOutCubic(t);
			panel.Art.rectTransform.anchoredPosition = new Vector2(Mathf.Lerp(fromX, 0f, e), 0f);
			panel.Art.color = new Color(1f, 1f, 1f, e);
			yield return null;
		}
		panel.Art.rectTransform.anchoredPosition = Vector2.zero;
		panel.Art.color = Color.white;
		panel.Anim = null;
	}

	/// <summary>The game's online character grid (RelayManager.CharGrid, or found in the scene).</summary>
	private CharacterSelectGrid Grid
	{
		get
		{
			if (m_relay != null && m_relay.CharGrid != null)
			{
				return m_relay.CharGrid;
			}
			if (m_foundGrid == null && m_relay != null)
			{
				foreach (CharacterSelectGrid g in FindObjectsByType<CharacterSelectGrid>(FindObjectsInactive.Include, FindObjectsSortMode.None))
				{
					if (g.gameObject.scene == m_relay.gameObject.scene && !g.ISMARATHON)
					{
						m_foundGrid = g;
						break;
					}
				}
			}
			return m_foundGrid;
		}
	}

	private CharacterSelectGrid m_foundGrid;

	private static Sprite First(params Sprite[] sprites)
	{
		foreach (Sprite s in sprites)
		{
			if (s != null)
			{
				return s;
			}
		}
		return null;
	}

	private CharacterData FindData(CharacterType type)
	{
		CharacterSelectGrid grid = Grid;
		if (type == CharacterType.None || grid == null)
		{
			return null;
		}
		return grid.GetDataByType(type);
	}

	// ------------------------------------------------------------------ input

	private void ClickTile(Tile tile)
	{
		CharacterSelectGrid grid = Grid;
		if (grid == null || !grid.isActiveAndEnabled || OnlineGuard.LocalWatching)
		{
			return;
		}
		if (grid.Cursor1 == tile.Cell && !grid.P1_READY)
		{
			// Clicking the fighter you're already on locks them in.
			grid.SetReadyP1(true);
			return;
		}
		grid.SetCursorP1(tile.Cell);
	}

	private void ClickReady()
	{
		CharacterSelectGrid grid = Grid;
		if (grid != null && grid.isActiveAndEnabled && !OnlineGuard.LocalWatching)
		{
			grid.SetReadyP1(!grid.P1_READY);
		}
	}

	private void Leave()
	{
		OnlineSession.LeavingOnPurpose = true;
		m_relay.ReturnToMainMenu();
	}

	// ------------------------------------------------------------------ UI

	private void Build()
	{
		m_canvas = BattleUI.Canvas("OnlineSelectCanvas", transform, 300, overlay: true);
		Transform root = m_canvas.transform;
		Image bg = BattleUI.Image("Backdrop", root, Vector2.zero, new Vector2(1920f, 1080f), BattleUI.VerticalGradient(BattleUI.Navy, BattleUI.DeepPurple, "battlebg"), Color.white);
		bg.raycastTarget = true;
		Image grid = BattleUI.Image("GridLines", root, Vector2.zero, new Vector2(1920f, 1080f), BattleUI.GridLines(), new Color(0.6f, 0.55f, 1f, 0.07f));
		grid.type = Image.Type.Tiled;
		BattleUI.Image("RingA", root, new Vector2(0f, 60f), new Vector2(1150f, 1150f), BattleUI.Ring(512, 5f), new Color(0.55f, 0.5f, 1f, 0.14f));
		BattleUI.Image("RingB", root, new Vector2(0f, 60f), new Vector2(1600f, 1600f), BattleUI.Ring(512, 3f), new Color(0.55f, 0.5f, 1f, 0.08f));

		m_title = Label(root, new Vector2(0f, 478f), new Vector2(1000f, 100f), "ONLINE MATCH", 70f, BattleUI.Gold);
		m_title.enableAutoSizing = true;
		m_title.fontSizeMin = 36f;
		m_title.fontSizeMax = 70f;
		m_roomInfo = Label(root, new Vector2(0f, 418f), new Vector2(1000f, 36f), "", 24f, BattleUI.Lilac);

		m_you = BuildPanel(root, isLeft: true);
		m_them = BuildPanel(root, isLeft: false);

		m_gridRoot = BattleUI.Rect("Grid", root, new Vector2(0f, 150f), new Vector2(700f, 360f));
		Image gridFrame = BattleUI.Image("GridFrame", root, new Vector2(0f, 150f), new Vector2(740f, 380f), BattleUI.RoundedRect(22), new Color(0.08f, 0.06f, 0.2f, 0.75f), sliced: true);
		gridFrame.transform.SetSiblingIndex(m_gridRoot.GetSiblingIndex());
		m_waitingNotice = Label(gridFrame.transform, Vector2.zero, new Vector2(700f, 200f), "WAITING FOR THE\nMATCH TO END", 48f, BattleUI.Gold).gameObject;
		BattleUI.Image("GridRing", gridFrame.transform, Vector2.zero, new Vector2(740f, 380f), BattleUI.RoundedRing(22, 3), new Color(0.6f, 0.55f, 1f, 0.6f), sliced: true);

		m_prompt = Label(root, new Vector2(0f, -110f), new Vector2(900f, 80f), "", 56f, BattleUI.Gold);
		BattleUI.Outline(m_prompt, 0.2f, Color.black);
		m_hints = Label(root, new Vector2(0f, -175f), new Vector2(900f, 34f), "", 20f, new Color(1f, 1f, 1f, 0.6f));
		m_hints.textWrappingMode = TextWrappingModes.Normal;

		m_readyButton = BattleUI.PillButton("Ready", root, new Vector2(0f, -260f), new Vector2(320f, 78f), "READY", 38f, m_font, out Image readyBg, out m_readyText);
		readyBg.color = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.4f);
		m_readyButton.onClick.AddListener(ClickReady);

		Button leave = BattleUI.PillButton("Leave", root, new Vector2(690f, -470f), new Vector2(300f, 60f), "LEAVE ROOM", 28f, m_font, out Image _, out TextMeshProUGUI _);
		leave.onClick.AddListener(Leave);
	}

	private Panel BuildPanel(Transform root, bool isLeft)
	{
		Panel view = new Panel();
		float x = isLeft ? -690f : 690f;
		Color accent = isLeft ? BattleUI.P1Blue : BattleUI.CpuRed;
		Image body = BattleUI.Image(isLeft ? "YouPanel" : "ThemPanel", root, new Vector2(x, 105f), new Vector2(450f, 620f), BattleUI.RoundedRect(26), new Color(0.08f, 0.06f, 0.2f, 0.92f), sliced: true);
		view.Root = body.rectTransform;
		// (Not tilted like Battle mode's cards: a RectMask2D can hide its contents when rotated.)
		RectTransform artArea = BattleUI.Rect("ArtArea", view.Root, new Vector2(0f, 20f), new Vector2(420f, 470f));
		artArea.gameObject.AddComponent<RectMask2D>();
		view.Art = BattleUI.Image("Art", artArea, Vector2.zero, new Vector2(420f, 470f), null, Color.white);
		view.Art.preserveAspect = true;
		view.Art.enabled = false;
		view.Question = BattleUI.Text("Question", artArea, new Vector2(0f, 10f), new Vector2(400f, 400f), "?", 300f, new Color(1f, 1f, 1f, 0.3f), m_font);
		BattleUI.Outline(view.Question, 0.2f, accent);
		BattleUI.Image("Ring", view.Root, Vector2.zero, new Vector2(450f, 620f), BattleUI.RoundedRing(26, 7), accent, sliced: true);
		Image header = BattleUI.Image("Header", view.Root, new Vector2(0f, 290f), new Vector2(300f, 64f), BattleUI.RoundedRect(20), accent, sliced: true);
		view.Header = BattleUI.Text("HeaderText", header.transform, Vector2.zero, new Vector2(290f, 64f), "", 40f, Color.white, m_font);
		view.Header.enableAutoSizing = true;
		view.Header.fontSizeMin = 20f;
		view.Header.fontSizeMax = 40f;
		view.Header.richText = false;
		BattleUI.Outline(view.Header, 0.2f, new Color(0f, 0f, 0f, 0.6f));
		Image plate = BattleUI.Image("NamePlate", view.Root, new Vector2(0f, -250f), new Vector2(420f, 96f), BattleUI.RoundedRect(20), new Color(0f, 0f, 0f, 0.65f), sliced: true);
		view.Name = BattleUI.Text("Name", plate.transform, new Vector2(0f, 10f), new Vector2(400f, 64f), "?", 50f, Color.white, m_font);
		view.Name.enableAutoSizing = true;
		view.Name.fontSizeMin = 22f;
		view.Name.fontSizeMax = 50f;
		BattleUI.Outline(view.Name, 0.2f, Color.black);
		view.Status = BattleUI.Text("Status", plate.transform, new Vector2(0f, -30f), new Vector2(400f, 28f), "", 20f, new Color(1f, 1f, 1f, 0.75f), m_font);
		view.Ready = BattleUI.Text("Ready", view.Root, new Vector2(0f, -60f), new Vector2(420f, 120f), "READY!", 92f, BattleUI.Gold, m_font);
		view.Ready.rectTransform.localEulerAngles = new Vector3(0f, 0f, isLeft ? 10f : -10f);
		BattleUI.Outline(view.Ready, 0.3f, Color.black);
		view.Ready.gameObject.SetActive(false);
		return view;
	}

	private void BuildGrid(CharacterSelectGrid grid)
	{
		foreach (Transform child in m_gridRoot)
		{
			Destroy(child.gameObject);
		}
		m_tiles.Clear();
		m_builtRows = grid.rows;
		m_builtCols = grid.cols;
		float size = Mathf.Min(TileSize, (700f - (grid.cols - 1) * TileGap) / Mathf.Max(1, grid.cols), (360f - (grid.rows - 1) * TileGap) / Mathf.Max(1, grid.rows));
		float w = grid.cols * size + (grid.cols - 1) * TileGap;
		float h = grid.rows * size + (grid.rows - 1) * TileGap;
		for (int r = 0; r < grid.rows; r++)
		{
			for (int c = 0; c < grid.cols; c++)
			{
				Vector2 pos = new Vector2(-w / 2f + size / 2f + c * (size + TileGap), h / 2f - size / 2f - r * (size + TileGap));
				m_tiles.Add(BuildTile(new Vector2Int(r, c), grid.CharacterAt(r, c), pos, size));
			}
		}
	}

	private Tile BuildTile(Vector2Int cell, CharacterType type, Vector2 pos, float size)
	{
		Tile tile = new Tile { Cell = cell, Type = type };
		tile.Frame = BattleUI.Image("Tile" + cell.x + "_" + cell.y, m_gridRoot, pos, new Vector2(size, size), BattleUI.RoundedRect(16), new Color(0.2f, 0.16f, 0.42f, 1f), sliced: true);
		tile.Frame.raycastTarget = true;
		Button button = tile.Frame.gameObject.AddComponent<Button>();
		button.targetGraphic = tile.Frame;
		Navigation nav = button.navigation;
		nav.mode = Navigation.Mode.None;
		button.navigation = nav;
		button.onClick.AddListener(() => ClickTile(tile));
		RectTransform mask = BattleUI.Stretch("Mask", tile.Frame.transform, 6f);
		mask.gameObject.AddComponent<RectMask2D>();
		float inner = size - 12f;
		CharacterData data = FindData(type);
		Sprite icon = data == null ? null : First(data.CharacterPortraitRight, data.CharacterPortraitLeft, data.CharacterSplashSprite);
		if (icon != null)
		{
			Image portrait = BattleUI.Image("Portrait", mask, Vector2.zero, new Vector2(inner, inner), icon, Color.white);
			Rect r = icon.rect;
			float pw = inner * 1.55f;
			float ph = pw * (r.height / Mathf.Max(1f, r.width));
			portrait.rectTransform.sizeDelta = new Vector2(pw, ph);
			portrait.rectTransform.anchoredPosition = new Vector2(0f, (0.5f - 0.56f) * ph);
			tile.Portrait = portrait;
		}
		Image strip = BattleUI.Image("NameStrip", mask, Vector2.zero, Vector2.zero, null, new Color(0f, 0f, 0f, 0.62f));
		RectTransform srt = strip.rectTransform;
		srt.anchorMin = new Vector2(0f, 0f);
		srt.anchorMax = new Vector2(1f, 0f);
		srt.pivot = new Vector2(0.5f, 0f);
		srt.anchoredPosition = Vector2.zero;
		srt.sizeDelta = new Vector2(0f, 30f);
		tile.Name = BattleUI.Text("Name", strip.transform, Vector2.zero, new Vector2(inner - 6f, 30f), type == CharacterType.None ? "" : BattleRoster.DefaultName(type), 20f, Color.white, m_font);
		tile.Name.enableAutoSizing = true;
		tile.Name.fontSizeMin = 10f;
		tile.Name.fontSizeMax = 20f;
		tile.ThemRing = BattleUI.Image("ThemRing", tile.Frame.transform, Vector2.zero, new Vector2(size + 14f, size + 14f), BattleUI.RoundedRing(20, 7), BattleUI.CpuRed, sliced: true);
		tile.ThemRing.enabled = false;
		tile.YouRing = BattleUI.Image("YouRing", tile.Frame.transform, Vector2.zero, new Vector2(size + 14f, size + 14f), BattleUI.RoundedRing(20, 7), BattleUI.P1Blue, sliced: true);
		tile.YouRing.enabled = false;
		tile.YouBadge = Badge(tile.Frame.transform, new Vector2(-size / 2f + 30f, size / 2f - 4f), "YOU", BattleUI.P1Blue);
		tile.ThemBadge = Badge(tile.Frame.transform, new Vector2(size / 2f - 30f, size / 2f - 4f), "P2", BattleUI.CpuRed);
		return tile;
	}

	private GameObject Badge(Transform parent, Vector2 pos, string label, Color color)
	{
		Image badge = BattleUI.Image("Badge" + label, parent, pos, new Vector2(label.Length > 2 ? 58f : 46f, 28f), BattleUI.RoundedRect(12), color, sliced: true);
		TextMeshProUGUI t = BattleUI.Text("Text", badge.transform, Vector2.zero, badge.rectTransform.sizeDelta, label, 20f, Color.white, m_font);
		BattleUI.Outline(t, 0.2f, new Color(0f, 0f, 0f, 0.6f));
		badge.gameObject.SetActive(false);
		return badge.gameObject;
	}

	private TextMeshProUGUI Label(Transform parent, Vector2 pos, Vector2 size, string text, float fontSize, Color color)
	{
		TextMeshProUGUI label = BattleUI.Text("Label", parent, pos, size, text, fontSize, color, m_font);
		label.richText = false;
		return label;
	}
}
