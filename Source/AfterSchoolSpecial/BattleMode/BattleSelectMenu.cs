using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Battle Mode character select (scene "BattleMenu"). The whole screen is built from code:
///
///   [ PLAYER 1 panel ]   [ search box ]                     [ CPU panel ]
///                        [ portrait grid, pages slide ]
///                        [ < PAGE 1/2 > ]
///                        [ difficulty / music ]
///
/// Flow: pick your fighter, pick the CPU's fighter, pick a difficulty, fight.
/// The grid is data driven (see BattleRosterSO): slot 0 is always RANDOM, then every fighter.
/// When a page is full the next fighters go on a new page; moving past the edge of a page, the
/// page buttons, or Q/E / PageUp/PageDown / shoulder buttons slide to the next page.
/// Tab (or clicking the box) opens the search box; typing filters the grid by name.
/// </summary>
public class BattleSelectMenu : MonoBehaviour
{
	private enum Step
	{
		Player = 0,
		Cpu = 1,
		Settings = 2,
		Starting = 3
	}

	private class PanelView
	{
		public RectTransform Root;

		public Image Art;

		public RectTransform ArtRect;

		public TextMeshProUGUI Question;

		public TextMeshProUGUI Name;

		public TextMeshProUGUI Status;

		public TextMeshProUGUI ReadyStamp;

		public GameObject QuoteBubble;

		public TextMeshProUGUI Quote;

		public TextMeshProUGUI Header;

		public object Shown;

		public Coroutine Anim;
	}

	[Header("Data (assigned in the BattleMenu scene)")]
	[SerializeField]
	private DataHolder m_dataHolder;

	[SerializeField]
	private CampaignAllDataSO m_campaignData;

	[Tooltip("Optional. If empty, Resources/BattleRoster is used, and if that is missing every DataHolder character is shown.")]
	[SerializeField]
	private BattleRosterSO m_roster;

	[Header("Look and sound")]
	[SerializeField]
	private TMP_FontAsset m_font;

	[SerializeField]
	private AudioClip m_moveSfx;

	[SerializeField]
	private AudioClip m_confirmSfx;

	[SerializeField]
	private AudioClip m_backSfx;

	[Header("Grid")]
	[Tooltip("Portraits per row.")]
	[SerializeField]
	private int m_columns = 6;

	[Tooltip("Rows per page. Columns x Rows slots fit on a page (slot 1 of page 1 is RANDOM); the rest go to page 2, 3...")]
	[SerializeField]
	private int m_rows = 3;

	[SerializeField]
	private float m_tileSize = 128f;

	[SerializeField]
	private float m_tileGap = 14f;

	[SerializeField]
	private float m_pageSlideTime = 0.35f;

	[Tooltip("How far the portrait card is zoomed inside a grid tile.")]
	[SerializeField]
	private float m_portraitZoom = 1.55f;

	[Tooltip("Point of the portrait card (0..1) centred in the tile. 0.5, 0.55 frames the face on the story portrait cards.")]
	[SerializeField]
	private Vector2 m_portraitFocus = new Vector2(0.5f, 0.56f);

	private BattleModeManager m_session;

	private List<BattleFighter> m_allFighters = new List<BattleFighter>();

	private List<BattleFighter> m_filtered = new List<BattleFighter>();

	private readonly List<BattleTile> m_tiles = new List<BattleTile>();

	private Step m_step;

	private int m_cursor;

	private int m_page;

	private int m_settingsRow;

	private BattleFighter m_player;

	private BattleFighter m_cpu;

	private bool m_busy;

	private bool m_subscribed;

	private int m_lastConfirmFrame = -10;

	private int m_searchClosedFrame = -10;

	private Canvas m_canvas;

	private RectTransform m_gridContent;

	private RectTransform m_gridViewport;

	private float m_pageStride;

	private Coroutine m_slide;

	private TMP_InputField m_search;

	private GameObject m_searchClear;

	private TextMeshProUGUI m_noResults;

	private TextMeshProUGUI m_pageText;

	private GameObject m_pagePrev;

	private GameObject m_pageNext;

	private TextMeshProUGUI m_prompt;

	private TextMeshProUGUI m_hints;

	private readonly List<Image> m_diffPills = new List<Image>();

	private readonly List<Image> m_musicPills = new List<Image>();

	private readonly List<Image> m_stylePills = new List<Image>();

	private Image m_styleRowRing;

	private Button m_startButton;

	private Image m_startBg;

	private Image m_startRing;


	private const int RowDifficulty = 0;

	private const int RowMusic = 1;

	private const int RowStyles = 2;

	private const int RowStart = 3;

	private const int RowMode = 4;

	private const int RowLeftDiff = 5;

	private readonly List<Image> m_modePills = new List<Image>();

	private readonly List<Image> m_leftPills = new List<Image>();

	private Image m_modeRowRing;

	private Image m_leftRowRing;

	private TextMeshProUGUI m_diffLabel;

	private readonly Dictionary<int, RectTransform> m_rowRects = new Dictionary<int, RectTransform>();

	/// <summary>Settings rows top to bottom (LEFT CPU only in CPU vs CPU), START last.</summary>
	private List<int> RowOrder()
	{
		List<int> rows = new List<int> { RowMode };
		if (m_session != null && m_session.CpuVsCpu)
		{
			rows.Add(RowLeftDiff);
		}
		rows.Add(RowDifficulty);
		rows.Add(RowMusic);
		rows.Add(RowStyles);
		rows.Add(RowStart);
		return rows;
	}

	private Image m_diffRowRing;

	private Image m_musicRowRing;

	private CanvasGroup m_settingsGroup;

	private PanelView m_leftPanel;

	private PanelView m_rightPanel;

	private RectTransform m_ringA;

	private RectTransform m_ringB;

	private static readonly object RandomMarker = new object();

	private static readonly object WaitingMarker = new object();

	private int PerPage => Mathf.Max(1, m_columns * m_rows);

	private int SlotCount => m_filtered.Count + 1;

	private int PageCount => Mathf.Max(1, Mathf.CeilToInt(SlotCount / (float)PerPage));

	private bool SearchFocused => m_search != null && m_search.isFocused;

	private bool InputBlocked
	{
		get
		{
			if (m_busy || m_step == Step.Starting || SearchFocused || Time.frameCount <= m_searchClosedFrame + 1)
			{
				return true;
			}
			return SceneLoader.Instance != null && SceneLoader.Instance.IsLoading;
		}
	}

	// ----- Lifecycle ------------------------------------------------------------------------

	private void Start()
	{
		if (PersistentInputReader.Instance == null || SceneLoader.Instance == null || AudioManager.Instance == null)
		{
			Debug.LogWarning("[BattleMode] Persistent managers are missing. Start play mode from Startup.unity and pick Battle on the main menu.");
		}
		m_session = BattleModeManager.EnsureInstance();
		m_session.Font = m_font;
		m_session.ConfirmSfx = m_confirmSfx;
		m_session.MoveSfx = m_moveSfx;
		m_session.EnsureGameManager();
		if (m_roster == null)
		{
			m_roster = BattleRosterSO.LoadDefault();
		}
		m_allFighters = BattleRoster.Build(m_dataHolder, m_roster);
		m_filtered = new List<BattleFighter>(m_allFighters);
		BattleUI.EnsureEventSystem(transform, allowActiveScene: false);
		BuildScreen();
		// Coming back from a match ("Change Fighters"): start on the fighter you used last.
		m_step = Step.Player;
		m_cursor = 0;
		if (m_session.Player != null)
		{
			int slot = SlotOf(m_session.Player);
			if (slot >= 0)
			{
				m_cursor = slot;
			}
		}
		m_page = m_cursor / PerPage;
		RebuildGrid();
		SnapToPage(m_page);
		RefreshAll();
		if (AudioManager.Instance != null)
		{
			AudioManager.Instance.SetMusicSpeed(1f);
			AudioManager.Instance.ChangeSong(MusicTrackType.MainMenuTheme);
		}
		StartCoroutine(SubscribeWhenLoaded());
		// Custom characters' music and voice files load in the background (they play on lock-in).
		List<string> audio = new List<string>();
		foreach (BattleFighter f in m_allFighters)
		{
			if (f.IsCustom)
			{
				audio.AddRange(f.Custom.AllAudioPaths());
			}
		}
		if (audio.Count > 0)
		{
			m_session.StartCoroutine(CustomCharacterLibrary.LoadClips(audio));
		}
	}

	private IEnumerator SubscribeWhenLoaded()
	{
		// Wait until SceneLoader has finished swapping scenes, so nothing from the old scene
		// clears our input subscriptions.
		while (SceneLoader.Instance != null && SceneLoader.Instance.IsLoading)
		{
			yield return null;
		}
		yield return null;
		PersistentInputReader input = PersistentInputReader.Instance;
		if (input == null)
		{
			yield break;
		}
		input.SetSelfUpdate(selfUpdating: true);
		input.SetSupressAllEvents(shouldSupressEvents: false);
		input.AllowPausing = false;
		input.KeyboardMoveAction += OnMove;
		input.Controller1MoveAction += OnMove;
		input.Controller2MoveAction += OnMove;
		input.KeyboardSwapAction += OnConfirm;
		input.KeyboardSpecialEnterAction += OnConfirm;
		input.Controller1SwapAction += OnConfirm;
		input.Controller2SwapAction += OnConfirm;
		input.KeyboardAltSwapAction += OnBack;
		input.KeyboardStartAction += OnBack;
		input.Controller1AltSwapAction += OnBack;
		input.Controller2AltSwapAction += OnBack;
		input.Controller1StartAction += OnBack;
		input.Controller2StartAction += OnBack;
		input.KeyboardForceUpAction += OnRandomShortcut;
		input.Controller1ForceUpAction += OnRandomShortcut;
		input.Controller2ForceUpAction += OnRandomShortcut;
		m_subscribed = true;
		if (EventSystem.current != null)
		{
			EventSystem.current.enabled = true;
			EventSystem.current.SetSelectedGameObject(null);
		}
	}

	private void Unsubscribe()
	{
		if (!m_subscribed || PersistentInputReader.Instance == null)
		{
			return;
		}
		m_subscribed = false;
		PersistentInputReader input = PersistentInputReader.Instance;
		input.KeyboardMoveAction -= OnMove;
		input.Controller1MoveAction -= OnMove;
		input.Controller2MoveAction -= OnMove;
		input.KeyboardSwapAction -= OnConfirm;
		input.KeyboardSpecialEnterAction -= OnConfirm;
		input.Controller1SwapAction -= OnConfirm;
		input.Controller2SwapAction -= OnConfirm;
		input.KeyboardAltSwapAction -= OnBack;
		input.KeyboardStartAction -= OnBack;
		input.Controller1AltSwapAction -= OnBack;
		input.Controller2AltSwapAction -= OnBack;
		input.Controller1StartAction -= OnBack;
		input.Controller2StartAction -= OnBack;
		input.KeyboardForceUpAction -= OnRandomShortcut;
		input.Controller1ForceUpAction -= OnRandomShortcut;
		input.Controller2ForceUpAction -= OnRandomShortcut;
	}

	private void OnDestroy()
	{
		Unsubscribe();
	}

	private void Update()
	{
		if (m_ringA != null)
		{
			m_ringA.localEulerAngles = new Vector3(0f, 0f, Time.unscaledTime * 6f);
			m_ringB.localEulerAngles = new Vector3(0f, 0f, Time.unscaledTime * -4f);
		}
		Keyboard kb = Keyboard.current;
		if (SearchFocused)
		{
			if (kb != null && (kb.downArrowKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame))
			{
				CloseSearch();
			}
			return;
		}
		if (InputBlocked || (m_step != Step.Player && m_step != Step.Cpu))
		{
			return;
		}
		if (kb != null)
		{
			if (kb.tabKey.wasPressedThisFrame || kb.slashKey.wasPressedThisFrame)
			{
				OpenSearch();
				return;
			}
			if (kb.qKey.wasPressedThisFrame || kb.pageUpKey.wasPressedThisFrame)
			{
				ChangePage(-1);
			}
			else if (kb.eKey.wasPressedThisFrame || kb.pageDownKey.wasPressedThisFrame)
			{
				ChangePage(1);
			}
		}
		Gamepad pad = Gamepad.current;
		if (pad != null)
		{
			if (pad.leftShoulder.wasPressedThisFrame)
			{
				ChangePage(-1);
			}
			else if (pad.rightShoulder.wasPressedThisFrame)
			{
				ChangePage(1);
			}
		}
	}

	// ----- Input ----------------------------------------------------------------------------

	private void OnMove(InputAction.CallbackContext context)
	{
		if (!context.performed || InputBlocked)
		{
			return;
		}
		Vector2 v = context.ReadValue<Vector2>();
		int dx = (v.x > 0.5f) ? 1 : ((v.x < -0.5f) ? (-1) : 0);
		int dy = (v.y > 0.5f) ? 1 : ((v.y < -0.5f) ? (-1) : 0);
		if (dx == 0 && dy == 0)
		{
			return;
		}
		if (m_step == Step.Settings)
		{
			MoveSettings(dx, dy);
			return;
		}
		if (dx != 0)
		{
			MoveCursor(dx, 0);
		}
		else
		{
			MoveCursor(0, -dy);
		}
	}

	private void OnConfirm(InputAction.CallbackContext context)
	{
		if (!context.performed || InputBlocked || m_lastConfirmFrame == Time.frameCount)
		{
			return;
		}
		m_lastConfirmFrame = Time.frameCount;
		Confirm();
	}

	private void OnBack(InputAction.CallbackContext context)
	{
		if (!context.performed || InputBlocked || m_lastConfirmFrame == Time.frameCount)
		{
			return;
		}
		m_lastConfirmFrame = Time.frameCount;
		Back();
	}

	private void OnRandomShortcut(InputAction.CallbackContext context)
	{
		if (!context.performed || InputBlocked || (m_step != Step.Player && m_step != Step.Cpu))
		{
			return;
		}
		SetCursor(0, playSound: true);
	}

	// ----- Cursor and pages -----------------------------------------------------------------

	private void MoveCursor(int dx, int dRow)
	{
		if (m_step != Step.Player && m_step != Step.Cpu)
		{
			return;
		}
		int page = m_cursor / PerPage;
		int local = m_cursor % PerPage;
		int row = local / m_columns;
		int col = local % m_columns;
		int pageStart = page * PerPage;
		if (dx != 0)
		{
			int newCol = col + dx;
			int candidate = pageStart + row * m_columns + newCol;
			bool offEdge = newCol < 0 || newCol >= m_columns || candidate >= SlotCount;
			if (!offEdge)
			{
				SetCursor(candidate, playSound: true);
				return;
			}
			if (PageCount > 1)
			{
				// Past the edge of the page: slide to the next / previous page.
				int targetPage = (page + dx + PageCount) % PageCount;
				int targetCol = (dx > 0) ? 0 : (m_columns - 1);
				int target = Mathf.Min(targetPage * PerPage + row * m_columns + targetCol, SlotCount - 1);
				if (target < targetPage * PerPage)
				{
					target = targetPage * PerPage;
				}
				SetCursor(target, playSound: true);
				return;
			}
			// One page only: wrap inside the row.
			int rowStart = pageStart + row * m_columns;
			int rowEnd = Mathf.Min(rowStart + m_columns, SlotCount) - 1;
			SetCursor((dx > 0) ? rowStart : rowEnd, playSound: true);
			return;
		}
		int newRow = row + dRow;
		if (newRow < 0 || newRow >= m_rows)
		{
			return;
		}
		int rowFirst = pageStart + newRow * m_columns;
		if (rowFirst >= SlotCount)
		{
			return;
		}
		SetCursor(Mathf.Min(rowFirst + col, SlotCount - 1), playSound: true);
	}

	private void ChangePage(int dir)
	{
		if (PageCount <= 1 || (m_step != Step.Player && m_step != Step.Cpu))
		{
			return;
		}
		int page = m_cursor / PerPage;
		int local = m_cursor % PerPage;
		int targetPage = (page + dir + PageCount) % PageCount;
		SetCursor(Mathf.Min(targetPage * PerPage + local, SlotCount - 1), playSound: true);
	}

	private void SetCursor(int slot, bool playSound)
	{
		slot = Mathf.Clamp(slot, 0, SlotCount - 1);
		if (slot == m_cursor)
		{
			return;
		}
		m_cursor = slot;
		int page = slot / PerPage;
		if (page != m_page)
		{
			SlideToPage(page);
		}
		if (playSound)
		{
			PlaySfx(m_moveSfx);
		}
		RefreshAll();
	}

	private void SlideToPage(int page)
	{
		m_page = page;
		if (m_slide != null)
		{
			StopCoroutine(m_slide);
		}
		m_slide = StartCoroutine(SlideRoutine(-page * m_pageStride));
	}

	private void SnapToPage(int page)
	{
		m_page = page;
		if (m_slide != null)
		{
			StopCoroutine(m_slide);
			m_slide = null;
		}
		if (m_gridContent != null)
		{
			m_gridContent.anchoredPosition = new Vector2(-page * m_pageStride, 0f);
		}
	}

	private IEnumerator SlideRoutine(float targetX)
	{
		float startX = m_gridContent.anchoredPosition.x;
		float t = 0f;
		while (t < 1f)
		{
			t += Time.unscaledDeltaTime / Mathf.Max(0.01f, m_pageSlideTime);
			m_gridContent.anchoredPosition = new Vector2(Mathf.LerpUnclamped(startX, targetX, BattleUI.EaseOutCubic(t)), 0f);
			yield return null;
		}
		m_gridContent.anchoredPosition = new Vector2(targetX, 0f);
		m_slide = null;
	}

	private BattleFighter FighterAt(int slot)
	{
		if (slot <= 0 || slot > m_filtered.Count)
		{
			return null;
		}
		return m_filtered[slot - 1];
	}

	private int SlotOf(BattleFighter fighter)
	{
		if (fighter == null)
		{
			return -1;
		}
		for (int i = 0; i < m_filtered.Count; i++)
		{
			if (m_filtered[i] == fighter || m_filtered[i].Key == fighter.Key)
			{
				return i + 1;
			}
		}
		return -1;
	}

	// ----- Confirm / back -------------------------------------------------------------------

	private void Confirm()
	{
		switch (m_step)
		{
		case Step.Player:
		case Step.Cpu:
			StartCoroutine(LockInRoutine(m_step == Step.Player));
			break;
		case Step.Settings:
			if (m_settingsRow != RowStart)
			{
				// S / Enter on a settings row jumps to the START button; press again to fight.
				m_settingsRow = RowStart;
				PlaySfx(m_moveSfx);
				RefreshSettings();
			}
			else
			{
				StartCoroutine(StartMatchRoutine());
			}
			break;
		}
	}

	private IEnumerator LockInRoutine(bool isPlayer)
	{
		if (m_allFighters.Count == 0)
		{
			yield break;
		}
		m_busy = true;
		BattleFighter picked = FighterAt(m_cursor);
		PanelView panel = isPlayer ? m_leftPanel : m_rightPanel;
		PlaySfx(m_confirmSfx);
		if (picked == null)
		{
			// RANDOM: quick roulette through the roster, then reveal.
			picked = m_allFighters[Random.Range(0, m_allFighters.Count)];
			float elapsed = 0f;
			float step = 0.05f;
			while (elapsed < 0.75f)
			{
				BattleFighter flash = m_allFighters[Random.Range(0, m_allFighters.Count)];
				ShowFighterInPanel(panel, flash, isPlayer, animate: false);
				PlaySfx(m_moveSfx);
				yield return new WaitForSecondsRealtime(step);
				elapsed += step;
				step *= 1.18f;
			}
		}
		if (isPlayer)
		{
			m_player = picked;
			m_step = Step.Cpu;
			picked.PlayTheme();
		}
		else
		{
			m_cpu = picked;
			m_step = Step.Settings;
			m_settingsRow = RowStart;
			if (m_session.UseCpuTheme)
			{
				picked.PlayTheme();
			}
		}
		ShowQuote(panel, picked.GetLine("select"));
		BattleModeManager.PlayVoice(picked.GetRandomVoiceLine());
		panel.Shown = null;
		ClearSearchSilently();
		if (m_step == Step.Cpu)
		{
			int start = (m_session.Cpu != null) ? SlotOf(m_session.Cpu) : -1;
			if (start < 0)
			{
				start = SlotOf(picked);
			}
			m_cursor = Mathf.Max(0, start);
			if (m_cursor / PerPage != m_page)
			{
				SlideToPage(m_cursor / PerPage);
			}
		}
		RefreshAll();
		StartCoroutine(PunchScale(panel.Root, 1.06f));
		yield return new WaitForSecondsRealtime(0.15f);
		m_busy = false;
	}

	private void Back()
	{
		PlaySfx(m_backSfx != null ? m_backSfx : m_moveSfx);
		switch (m_step)
		{
		case Step.Settings:
			m_cpu = null;
			m_step = Step.Cpu;
			m_rightPanel.Shown = null;
			ShowQuote(m_rightPanel, null);
			if (m_player != null && m_session.UseCpuTheme)
			{
				m_player.PlayTheme();
			}
			RefreshAll();
			break;
		case Step.Cpu:
		{
			if (m_player != null)
			{
				int slot = SlotOf(m_player);
				if (slot >= 0)
				{
					m_cursor = slot;
					if (m_cursor / PerPage != m_page)
					{
						SlideToPage(m_cursor / PerPage);
					}
				}
			}
			m_player = null;
			m_step = Step.Player;
			m_leftPanel.Shown = null;
			m_rightPanel.Shown = null;
			ShowQuote(m_leftPanel, null);
			ShowQuote(m_rightPanel, null);
			if (AudioManager.Instance != null)
			{
				AudioManager.Instance.ChangeSong(MusicTrackType.MainMenuTheme);
			}
			RefreshAll();
			break;
		}
		case Step.Player:
			m_step = Step.Starting;
			Unsubscribe();
			BattleModeManager.ExitToMainMenu();
			break;
		}
	}

	private IEnumerator StartMatchRoutine()
	{
		if (m_player == null || m_cpu == null)
		{
			yield break;
		}
		m_step = Step.Starting;
		Unsubscribe();
		PlaySfx(m_confirmSfx);
		RefreshAll();
		TextMeshProUGUI fight = BattleUI.Text("Fight", m_canvas.transform, new Vector2(0f, 60f), new Vector2(1200f, 300f), "FIGHT!", 220f, BattleUI.Gold, m_font);
		BattleUI.Outline(fight, 0.3f, Color.black);
		float t = 0f;
		while (t < 1f)
		{
			t += Time.unscaledDeltaTime / 0.35f;
			float s = Mathf.LerpUnclamped(2.2f, 1f, BattleUI.EaseOutBack(t));
			fight.rectTransform.localScale = new Vector3(s, s, 1f);
			yield return null;
		}
		yield return new WaitForSecondsRealtime(0.6f);
		if (AudioManager.Instance != null)
		{
			AudioManager.Instance.ChangeSong(MusicTrackType.NoMusic);
		}
		m_session.StartMatch(m_player, m_cpu, m_campaignData);
	}

	// ----- Settings row ---------------------------------------------------------------------

	private void MoveSettings(int dx, int dy)
	{
		if (dy != 0)
		{
			// Rows top to bottom: see RowOrder. Up arrow gives dy = +1.
			List<int> order = RowOrder();
			int at = Mathf.Max(0, order.IndexOf(m_settingsRow));
			m_settingsRow = order[(at - dy + order.Count) % order.Count];
			PlaySfx(m_moveSfx);
			RefreshSettings();
			return;
		}
		switch (m_settingsRow)
		{
		case RowDifficulty:
			SetDifficulty(Mathf.Clamp(m_session.DifficultyIndex + dx, 0, BattleModeManager.Difficulties.Length - 1));
			break;
		case RowMusic:
			SetMusic(dx > 0);
			break;
		case RowStyles:
			SetStyles(dx < 0);
			break;
		case RowMode:
			SetCpuVsCpu(dx > 0);
			break;
		case RowLeftDiff:
			SetLeftDifficulty(Mathf.Clamp(m_session.LeftDifficultyIndex + dx, 0, BattleModeManager.Difficulties.Length - 1));
			break;
		}
	}

	private void SetCpuVsCpu(bool on)
	{
		if (on == m_session.CpuVsCpu)
		{
			return;
		}
		m_session.CpuVsCpu = on;
		PlayerPrefs.SetInt(BattleModeManager.PREF_CPU_VS_CPU, on ? 1 : 0);
		PlaySfx(m_moveSfx);
		RefreshAll();
	}

	private void SetLeftDifficulty(int index)
	{
		if (index == m_session.LeftDifficultyIndex)
		{
			return;
		}
		m_session.LeftDifficultyIndex = index;
		PlayerPrefs.SetInt(BattleModeManager.PREF_LEFT_DIFFICULTY, index);
		PlaySfx(m_moveSfx);
		RefreshAll();
	}

	private void SetStyles(bool on)
	{
		if (on == m_session.UsePlayStyles)
		{
			return;
		}
		m_session.UsePlayStyles = on;
		PlayerPrefs.SetInt(BattleModeManager.PREF_STYLES, on ? 1 : 0);
		PlaySfx(m_moveSfx);
		RefreshAll();
	}

	private void SetDifficulty(int index)
	{
		if (index == m_session.DifficultyIndex)
		{
			return;
		}
		m_session.DifficultyIndex = index;
		PlayerPrefs.SetInt(BattleModeManager.PREF_DIFFICULTY, index);
		PlaySfx(m_moveSfx);
		RefreshAll();
	}

	private void SetMusic(bool useCpuTheme)
	{
		if (useCpuTheme == m_session.UseCpuTheme)
		{
			return;
		}
		m_session.UseCpuTheme = useCpuTheme;
		PlayerPrefs.SetInt(BattleModeManager.PREF_MUSIC, useCpuTheme ? 1 : 0);
		PlaySfx(m_moveSfx);
		if (m_player != null && m_step == Step.Settings)
		{
			((useCpuTheme && m_cpu != null) ? m_cpu : m_player).PlayTheme();
		}
		RefreshSettings();
	}

	// ----- Search ---------------------------------------------------------------------------

	private void OpenSearch()
	{
		if (m_search == null)
		{
			return;
		}
		if (EventSystem.current != null)
		{
			EventSystem.current.SetSelectedGameObject(m_search.gameObject);
		}
		m_search.ActivateInputField();
	}

	private void CloseSearch()
	{
		if (m_search == null)
		{
			return;
		}
		m_search.DeactivateInputField();
		if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == m_search.gameObject)
		{
			EventSystem.current.SetSelectedGameObject(null);
		}
		m_searchClosedFrame = Time.frameCount;
	}

	private void OnSearchChanged(string query)
	{
		BattleFighter hovered = FighterAt(m_cursor);
		ApplyFilter(query);
		int slot = (hovered != null) ? SlotOf(hovered) : -1;
		if (!string.IsNullOrWhiteSpace(query) || slot < 0)
		{
			slot = (m_filtered.Count > 0) ? 1 : 0;
		}
		m_cursor = slot;
		RebuildGrid();
		SnapToPage(m_cursor / PerPage);
		RefreshAll();
	}

	private void ApplyFilter(string query)
	{
		m_filtered.Clear();
		string q = (query ?? string.Empty).Trim().ToLowerInvariant();
		foreach (BattleFighter fighter in m_allFighters)
		{
			if (q.Length == 0 || fighter.SearchText.Contains(q))
			{
				m_filtered.Add(fighter);
			}
		}
		if (m_searchClear != null)
		{
			m_searchClear.SetActive(q.Length > 0);
		}
	}

	private void ClearSearchSilently()
	{
		if (m_search != null && !string.IsNullOrEmpty(m_search.text))
		{
			m_search.SetTextWithoutNotify(string.Empty);
			ApplyFilter(string.Empty);
			RebuildGrid();
			SnapToPage(m_cursor / PerPage);
		}
	}

	// ----- Building the screen --------------------------------------------------------------

	private void BuildScreen()
	{
		m_canvas = BattleUI.Canvas("BattleSelectCanvas", transform, 10);
		Transform root = m_canvas.transform;
		BuildBackground(root);
		m_leftPanel = BuildPanel(root, isLeft: true);
		m_rightPanel = BuildPanel(root, isLeft: false);
		TextMeshProUGUI title = BattleUI.Text("Title", root, new Vector2(0f, 478f), new Vector2(900f, 100f), "BATTLE MODE", 76f, BattleUI.Gold, m_font);
		BattleUI.Outline(title, 0.25f, new Color(0.1f, 0.05f, 0.25f, 1f));
		BuildSearch(root, new Vector2(0f, 392f));
		BuildGrid(root, new Vector2(0f, 110f));
		BuildSettings(root);
		BuildPromptAndHints(root);
		Button back = BattleUI.PillButton("BackButton", root, new Vector2(-850f, 488f), new Vector2(160f, 56f), "BACK", 30f, m_font, out Image unused1, out TextMeshProUGUI unused2);
		back.onClick.AddListener(() =>
		{
			if (!InputBlocked)
			{
				Back();
			}
		});
	}

	private void ShowQuote(PanelView panel, string line)
	{
		if (panel.QuoteBubble == null)
		{
			return;
		}
		bool show = !string.IsNullOrWhiteSpace(line);
		panel.QuoteBubble.SetActive(show);
		if (show)
		{
			panel.Quote.text = "\u201C" + line.Trim() + "\u201D";
			StartCoroutine(PunchScale(panel.QuoteBubble.transform, 1.08f));
		}
	}

	private void BuildBackground(Transform root)
	{
		Image bg = BattleUI.Image("Backdrop", root, Vector2.zero, Vector2.zero, BattleUI.VerticalGradient(BattleUI.Navy, BattleUI.DeepPurple, "battlebg"), Color.white);
		StretchFull(bg.rectTransform, 0f);
		Image grid = BattleUI.Image("GridLines", root, Vector2.zero, Vector2.zero, BattleUI.GridLines(), new Color(0.6f, 0.55f, 1f, 0.07f));
		grid.type = Image.Type.Tiled;
		StretchFull(grid.rectTransform, 0f);
		m_ringA = BattleUI.Image("RingA", root, new Vector2(0f, 60f), new Vector2(1150f, 1150f), BattleUI.Ring(512, 5f), new Color(0.55f, 0.5f, 1f, 0.14f)).rectTransform;
		m_ringB = BattleUI.Image("RingB", root, new Vector2(0f, 60f), new Vector2(1600f, 1600f), BattleUI.Ring(512, 3f), new Color(0.55f, 0.5f, 1f, 0.08f)).rectTransform;
		Image floor = BattleUI.Image("Glow", root, new Vector2(0f, -470f), new Vector2(1400f, 260f), BattleUI.Circle(128), new Color(0.45f, 0.35f, 1f, 0.18f));
		floor.rectTransform.localScale = new Vector3(1f, 0.35f, 1f);
	}

	private PanelView BuildPanel(Transform root, bool isLeft)
	{
		PanelView view = new PanelView();
		float x = isLeft ? -690f : 690f;
		Color accent = isLeft ? BattleUI.P1Blue : BattleUI.CpuRed;
		Image body = BattleUI.Image(isLeft ? "PlayerPanel" : "CpuPanel", root, new Vector2(x, -10f), new Vector2(450f, 820f), BattleUI.RoundedRect(26), new Color(0.08f, 0.06f, 0.2f, 0.92f), sliced: true);
		view.Root = body.rectTransform;
		view.Root.localEulerAngles = new Vector3(0f, 0f, isLeft ? 1.5f : -1.5f);
		RectTransform artArea = BattleUI.Rect("ArtArea", view.Root, new Vector2(0f, 20f), new Vector2(420f, 640f));
		artArea.gameObject.AddComponent<RectMask2D>();
		view.Art = BattleUI.Image("Art", artArea, Vector2.zero, new Vector2(420f, 640f), null, Color.white);
		view.Art.preserveAspect = true;
		view.ArtRect = view.Art.rectTransform;
		view.Question = BattleUI.Text("Question", artArea, new Vector2(0f, 20f), new Vector2(400f, 400f), "?", 320f, new Color(1f, 1f, 1f, 0.85f), m_font);
		BattleUI.Outline(view.Question, 0.2f, accent);
		BattleUI.Image("Ring", view.Root, Vector2.zero, new Vector2(450f, 820f), BattleUI.RoundedRing(26, 7), accent, sliced: true);
		Image header = BattleUI.Image("Header", view.Root, new Vector2(0f, 382f), new Vector2(300f, 70f), BattleUI.RoundedRect(20), accent, sliced: true);
		TextMeshProUGUI headerText = BattleUI.Text("HeaderText", header.transform, Vector2.zero, new Vector2(300f, 70f), isLeft ? "PLAYER 1" : "CPU", 44f, Color.white, m_font);
		view.Header = headerText;
		BattleUI.Outline(headerText, 0.2f, new Color(0f, 0f, 0f, 0.6f));
		Image plate = BattleUI.Image("NamePlate", view.Root, new Vector2(0f, -330f), new Vector2(420f, 100f), BattleUI.RoundedRect(20), new Color(0f, 0f, 0f, 0.65f), sliced: true);
		view.Name = BattleUI.Text("Name", plate.transform, new Vector2(0f, 10f), new Vector2(400f, 70f), "", 54f, Color.white, m_font);
		view.Name.enableAutoSizing = true;
		view.Name.fontSizeMin = 24f;
		view.Name.fontSizeMax = 54f;
		BattleUI.Outline(view.Name, 0.2f, Color.black);
		view.Status = BattleUI.Text("Status", plate.transform, new Vector2(0f, -32f), new Vector2(400f, 30f), "", 22f, new Color(1f, 1f, 1f, 0.75f), m_font);
		view.ReadyStamp = BattleUI.Text("Ready", view.Root, new Vector2(0f, -90f), new Vector2(420f, 120f), "READY!", 96f, BattleUI.Gold, m_font);
		view.ReadyStamp.rectTransform.localEulerAngles = new Vector3(0f, 0f, isLeft ? 10f : -10f);
		BattleUI.Outline(view.ReadyStamp, 0.3f, Color.black);
		view.ReadyStamp.gameObject.SetActive(false);
		Image bubble = BattleUI.Image("QuoteBubble", view.Root, new Vector2(0f, -228f), new Vector2(410f, 88f), BattleUI.RoundedRect(20), new Color(1f, 1f, 1f, 0.94f), sliced: true);
		view.Quote = BattleUI.Text("Quote", bubble.transform, Vector2.zero, new Vector2(384f, 78f), "", 22f, new Color(0.12f, 0.08f, 0.3f, 1f), m_font);
		view.Quote.textWrappingMode = TextWrappingModes.Normal;
		view.Quote.enableAutoSizing = true;
		view.Quote.fontSizeMin = 12f;
		view.Quote.fontSizeMax = 22f;
		view.Quote.fontStyle = FontStyles.Italic;
		view.QuoteBubble = bubble.gameObject;
		view.QuoteBubble.SetActive(false);
		return view;
	}

	private void BuildSearch(Transform root, Vector2 pos)
	{
		Vector2 size = new Vector2(620f, 64f);
		RectTransform box = BattleUI.Rect("SearchBox", root, pos, size);
		box.gameObject.SetActive(false);
		Image boxBg = box.gameObject.AddComponent<Image>();
		boxBg.sprite = BattleUI.RoundedRect(22);
		boxBg.type = Image.Type.Sliced;
		boxBg.color = new Color(1f, 1f, 1f, 0.16f);
		BattleUI.Image("Ring", box, Vector2.zero, size, BattleUI.RoundedRing(22, 3), new Color(0.75f, 0.7f, 1f, 0.6f), sliced: true);
		TextMeshProUGUI findLabel = BattleUI.Text("FindLabel", box, new Vector2(-size.x / 2f + 52f, 0f), new Vector2(90f, 50f), "FIND", 26f, BattleUI.Gold, m_font);
		findLabel.raycastTarget = false;
		RectTransform area = BattleUI.Stretch("TextArea", box, 0f);
		area.offsetMin = new Vector2(104f, 6f);
		area.offsetMax = new Vector2(-64f, -6f);
		area.gameObject.AddComponent<RectMask2D>();
		TextMeshProUGUI placeholder = BattleUI.Text("Placeholder", area, Vector2.zero, Vector2.zero, "Search fighters...  (Tab)", 30f, new Color(1f, 1f, 1f, 0.45f), m_font, TextAlignmentOptions.Left);
		StretchFull(placeholder.rectTransform, 0f);
		placeholder.fontStyle = FontStyles.Italic;
		TextMeshProUGUI text = BattleUI.Text("Text", area, Vector2.zero, Vector2.zero, "", 30f, Color.white, m_font, TextAlignmentOptions.Left);
		StretchFull(text.rectTransform, 0f);
		m_search = box.gameObject.AddComponent<TMP_InputField>();
		m_search.textViewport = area;
		m_search.textComponent = text;
		m_search.placeholder = placeholder;
		if (m_font != null)
		{
			m_search.fontAsset = m_font;
		}
		m_search.pointSize = 30f;
		m_search.characterLimit = 24;
		m_search.lineType = TMP_InputField.LineType.SingleLine;
		m_search.targetGraphic = boxBg;
		Navigation nav = m_search.navigation;
		nav.mode = Navigation.Mode.None;
		m_search.navigation = nav;
		box.gameObject.SetActive(true);
		m_search.onValueChanged.AddListener(OnSearchChanged);
		m_search.onSubmit.AddListener(arg => CloseSearch());
		m_search.onEndEdit.AddListener(arg => m_searchClosedFrame = Time.frameCount);
		Button clear = BattleUI.PillButton("Clear", box, new Vector2(size.x / 2f - 34f, 0f), new Vector2(48f, 48f), "X", 28f, m_font, out Image unused3, out TextMeshProUGUI unused4);
		clear.onClick.AddListener(() =>
		{
			m_search.text = string.Empty;
			CloseSearch();
		});
		m_searchClear = clear.gameObject;
		m_searchClear.SetActive(false);
	}

	private void BuildGrid(Transform root, Vector2 center)
	{
		float gridW = m_columns * m_tileSize + (m_columns - 1) * m_tileGap;
		float gridH = m_rows * m_tileSize + (m_rows - 1) * m_tileGap;
		float pad = 22f;
		Image frame = BattleUI.Image("GridFrame", root, center, new Vector2(gridW + pad * 2f + 16f, gridH + pad * 2f + 16f), BattleUI.RoundedRect(26), new Color(0.05f, 0.04f, 0.14f, 0.7f), sliced: true);
		BattleUI.Image("GridFrameRing", frame.transform, Vector2.zero, frame.rectTransform.sizeDelta, BattleUI.RoundedRing(26, 4), new Color(0.6f, 0.55f, 1f, 0.5f), sliced: true);
		m_gridViewport = BattleUI.Rect("GridViewport", root, center, new Vector2(gridW + pad * 2f, gridH + pad * 2f));
		m_gridViewport.gameObject.AddComponent<RectMask2D>();
		// Invisible graphic so the scroll wheel / clicks between tiles land on the grid.
		Image hit = m_gridViewport.gameObject.AddComponent<Image>();
		hit.color = new Color(0f, 0f, 0f, 0f);
		m_gridContent = BattleUI.Rect("GridPages", m_gridViewport, Vector2.zero, m_gridViewport.sizeDelta);
		m_pageStride = m_gridViewport.sizeDelta.x + 80f;
		m_noResults = BattleUI.Text("NoResults", m_gridViewport, Vector2.zero, new Vector2(gridW, 80f), "No fighters match that search", 38f, new Color(1f, 1f, 1f, 0.7f), m_font);
		float pagerY = center.y - gridH / 2f - pad - 46f;
		m_pageText = BattleUI.Text("PageText", root, new Vector2(0f, pagerY), new Vector2(300f, 50f), "PAGE 1 / 1", 32f, Color.white, m_font);
		m_pagePrev = MakeArrow(root, new Vector2(-190f, pagerY), pointRight: false, () =>
		{
			if (!InputBlocked)
			{
				ChangePage(-1);
			}
		});
		m_pageNext = MakeArrow(root, new Vector2(190f, pagerY), pointRight: true, () =>
		{
			if (!InputBlocked)
			{
				ChangePage(1);
			}
		});
	}

	private GameObject MakeArrow(Transform root, Vector2 pos, bool pointRight, UnityEngine.Events.UnityAction onClick)
	{
		Image img = BattleUI.Image(pointRight ? "PageNext" : "PagePrev", root, pos, new Vector2(44f, 44f), BattleUI.Triangle(), BattleUI.Gold);
		img.raycastTarget = true;
		if (!pointRight)
		{
			img.rectTransform.localEulerAngles = new Vector3(0f, 0f, 180f);
		}
		Button button = img.gameObject.AddComponent<Button>();
		button.targetGraphic = img;
		Navigation nav = button.navigation;
		nav.mode = Navigation.Mode.None;
		button.navigation = nav;
		button.onClick.AddListener(onClick);
		return img.gameObject;
	}

	private void BuildSettings(Transform root)
	{
		GameObject group = BattleUI.Rect("Settings", root, new Vector2(0f, 0f), new Vector2(900f, 10f)).gameObject;
		m_settingsGroup = group.AddComponent<CanvasGroup>();
		Transform g = group.transform;
		// Each row is its own object so LayoutSettingsRows can stack the visible ones.
		RectTransform modeRow = SettingsRow(g, RowMode, "MODE", out m_modeRowRing, out TextMeshProUGUI unused1);
		RectTransform leftRow = SettingsRow(g, RowLeftDiff, "LEFT CPU", out m_leftRowRing, out TextMeshProUGUI unused2);
		RectTransform diffRow = SettingsRow(g, RowDifficulty, "CPU", out m_diffRowRing, out m_diffLabel);
		RectTransform musicRow = SettingsRow(g, RowMusic, "MUSIC", out m_musicRowRing, out TextMeshProUGUI unused3);
		RectTransform styleRow = SettingsRow(g, RowStyles, "STYLES", out m_styleRowRing, out TextMeshProUGUI unused4);
		string[] modeLabels = new string[2] { "You vs CPU", "CPU vs CPU" };
		for (int m = 0; m < 2; m++)
		{
			bool cvc = m == 1;
			Button bm = BattleUI.PillButton("Mode" + m, modeRow, new Vector2(-130f + m * 300f, 0f), new Vector2(280f, 42f), modeLabels[m], 24f, m_font, out Image bgm, out TextMeshProUGUI unused9);
			bm.onClick.AddListener(() =>
			{
				if (m_step == Step.Settings && !InputBlocked)
				{
					m_settingsRow = RowMode;
					SetCpuVsCpu(cvc);
					RefreshSettings();
				}
			});
			m_modePills.Add(bgm);
		}
		for (int l = 0; l < BattleModeManager.Difficulties.Length; l++)
		{
			int index = l;
			Button bl = BattleUI.PillButton("LeftDiff" + l, leftRow, new Vector2(-195f + l * 132f, 0f), new Vector2(124f, 42f), BattleModeManager.Difficulties[l].Name, 24f, m_font, out Image bgl, out TextMeshProUGUI unused10);
			bl.onClick.AddListener(() =>
			{
				if (m_step == Step.Settings && !InputBlocked)
				{
					m_settingsRow = RowLeftDiff;
					SetLeftDifficulty(index);
					RefreshSettings();
				}
			});
			m_leftPills.Add(bgl);
		}
		for (int i = 0; i < BattleModeManager.Difficulties.Length; i++)
		{
			int index = i;
			Button b = BattleUI.PillButton("Diff" + i, diffRow, new Vector2(-195f + i * 132f, 0f), new Vector2(124f, 42f), BattleModeManager.Difficulties[i].Name, 24f, m_font, out Image bg, out TextMeshProUGUI unused5);
			b.onClick.AddListener(() =>
			{
				if (m_step == Step.Settings && !InputBlocked)
				{
					m_settingsRow = RowDifficulty;
					SetDifficulty(index);
					RefreshSettings();
				}
			});
			m_diffPills.Add(bg);
		}
		string[] musicLabels = new string[2] { "Your theme", "CPU's theme" };
		for (int j = 0; j < 2; j++)
		{
			bool useCpu = j == 1;
			Button b2 = BattleUI.PillButton("Music" + j, musicRow, new Vector2(-130f + j * 300f, 0f), new Vector2(280f, 42f), musicLabels[j], 24f, m_font, out Image bg2, out TextMeshProUGUI unused6);
			b2.onClick.AddListener(() =>
			{
				if (m_step == Step.Settings && !InputBlocked)
				{
					m_settingsRow = RowMusic;
					SetMusic(useCpu);
					RefreshSettings();
				}
			});
			m_musicPills.Add(bg2);
		}
		string[] styleLabels = new string[2] { "Character styles", "Same for all" };
		for (int k = 0; k < 2; k++)
		{
			bool on = k == 0;
			Button b3 = BattleUI.PillButton("Style" + k, styleRow, new Vector2(-130f + k * 300f, 0f), new Vector2(280f, 42f), styleLabels[k], 24f, m_font, out Image bg3, out TextMeshProUGUI unused8);
			b3.onClick.AddListener(() =>
			{
				if (m_step == Step.Settings && !InputBlocked)
				{
					m_settingsRow = RowStyles;
					SetStyles(on);
					RefreshSettings();
				}
			});
			m_stylePills.Add(bg3);
		}
	}

	private RectTransform SettingsRow(Transform group, int row, string label, out Image ring, out TextMeshProUGUI labelText)
	{
		RectTransform rt = BattleUI.Rect("Row" + row, group, Vector2.zero, new Vector2(900f, 48f));
		ring = BattleUI.Image("RowRing", rt, Vector2.zero, new Vector2(900f, 52f), BattleUI.RoundedRing(20, 3), BattleUI.Gold, sliced: true);
		labelText = BattleUI.Text("Label", rt, new Vector2(-370f, 0f), new Vector2(170f, 46f), label, 26f, BattleUI.Gold, m_font);
		labelText.enableAutoSizing = true;
		labelText.fontSizeMin = 14f;
		labelText.fontSizeMax = 26f;
		m_rowRects[row] = rt;
		return rt;
	}

	/// <summary>Stacks the visible settings rows above the START button.</summary>
	private void LayoutSettingsRows()
	{
		List<int> order = RowOrder();
		order.Remove(RowStart);
		const float spacing = 50f;
		const float bottom = -372f;
		foreach (KeyValuePair<int, RectTransform> kv in m_rowRects)
		{
			int index = order.IndexOf(kv.Key);
			kv.Value.gameObject.SetActive(index >= 0);
			if (index >= 0)
			{
				kv.Value.anchoredPosition = new Vector2(0f, bottom + (order.Count - 1 - index) * spacing);
			}
		}
	}

	private void BuildPromptAndHints(Transform root)
	{
		m_prompt = BattleUI.Text("Prompt", root, new Vector2(0f, -432f), new Vector2(900f, 80f), "", 54f, BattleUI.Gold, m_font);
		BattleUI.Outline(m_prompt, 0.25f, new Color(0.1f, 0.05f, 0.25f, 1f));
		m_prompt.raycastTarget = false;
		// START button: shown once both fighters are locked in. Keyboard / gamepad reach it as the
		// bottom settings row (it is focused right after the CPU is picked); the mouse clicks it.
		m_startButton = BattleUI.PillButton("StartButton", root, new Vector2(0f, -446f), new Vector2(380f, 72f), "START", 48f, m_font, out m_startBg, out TextMeshProUGUI startText);
		startText.color = new Color(0.25f, 0.1f, 0f, 1f);
		m_startRing = BattleUI.Image("StartRing", m_startButton.transform, Vector2.zero, new Vector2(400f, 92f), BattleUI.RoundedRing(24, 6), Color.white, sliced: true);
		m_startButton.onClick.AddListener(() =>
		{
			if (m_step == Step.Settings && !InputBlocked)
			{
				m_settingsRow = RowStart;
				Confirm();
			}
		});
		m_startButton.gameObject.SetActive(false);
		m_hints = BattleUI.Text("Hints", root, new Vector2(0f, -505f), new Vector2(1800f, 40f), "", 24f, new Color(1f, 1f, 1f, 0.65f), m_font);
	}

	private void RebuildGrid()
	{
		foreach (Transform child in m_gridContent)
		{
			Destroy(child.gameObject);
		}
		m_tiles.Clear();
		float gridW = m_columns * m_tileSize + (m_columns - 1) * m_tileGap;
		float gridH = m_rows * m_tileSize + (m_rows - 1) * m_tileGap;
		for (int p = 0; p < PageCount; p++)
		{
			RectTransform page = BattleUI.Rect("Page" + (p + 1), m_gridContent, new Vector2(p * m_pageStride, 0f), new Vector2(gridW, gridH));
			for (int local = 0; local < PerPage; local++)
			{
				int slot = p * PerPage + local;
				if (slot >= SlotCount)
				{
					break;
				}
				int row = local / m_columns;
				int col = local % m_columns;
				Vector2 pos = new Vector2(-gridW / 2f + m_tileSize / 2f + col * (m_tileSize + m_tileGap), gridH / 2f - m_tileSize / 2f - row * (m_tileSize + m_tileGap));
				m_tiles.Add(BuildTile(page, slot, pos));
			}
		}
		m_noResults.gameObject.SetActive(m_filtered.Count == 0);
		m_noResults.transform.SetAsLastSibling();
	}

	private BattleTile BuildTile(Transform page, int slot, Vector2 pos)
	{
		BattleFighter fighter = FighterAt(slot);
		Vector2 size = new Vector2(m_tileSize, m_tileSize);
		Image frame = BattleUI.Image("Tile" + slot, page, pos, size, BattleUI.RoundedRect(16), new Color(0.2f, 0.16f, 0.42f, 1f), sliced: true);
		frame.raycastTarget = true;
		BattleTile tile = frame.gameObject.AddComponent<BattleTile>();
		tile.Index = slot;
		tile.Frame = frame;
		RectTransform mask = BattleUI.Stretch("Mask", frame.transform, 6f);
		mask.gameObject.AddComponent<RectMask2D>();
		float inner = m_tileSize - 12f;
		if (fighter == null)
		{
			Image randomBg = BattleUI.Image("RandomBg", mask, Vector2.zero, new Vector2(inner, inner), BattleUI.VerticalGradient(BattleUI.Gold, new Color32(255, 120, 40, 255), "random"), Color.white);
			StretchFull(randomBg.rectTransform, 0f);
			TextMeshProUGUI q = BattleUI.Text("Q", mask, new Vector2(0f, 10f), new Vector2(inner, inner), "?", m_tileSize * 0.7f, Color.white, m_font);
			BattleUI.Outline(q, 0.25f, new Color(0.4f, 0.15f, 0f, 1f));
		}
		else if (fighter.GridIcon != null)
		{
			Image portrait = BattleUI.Image("Portrait", mask, Vector2.zero, new Vector2(inner, inner), fighter.GridIcon, Color.white);
			if (fighter.GridIconIsSquare)
			{
				StretchFull(portrait.rectTransform, 0f);
				portrait.preserveAspect = true;
			}
			else
			{
				Rect r = fighter.GridIcon.rect;
				float w = inner * m_portraitZoom;
				float h = w * (r.height / Mathf.Max(1f, r.width));
				portrait.rectTransform.sizeDelta = new Vector2(w, h);
				portrait.rectTransform.anchoredPosition = new Vector2((0.5f - m_portraitFocus.x) * w, (0.5f - m_portraitFocus.y) * h);
			}
			tile.Portrait = portrait;
		}
		Image strip = BattleUI.Image("NameStrip", mask, Vector2.zero, Vector2.zero, null, new Color(0f, 0f, 0f, 0.62f));
		RectTransform stripRt = strip.rectTransform;
		stripRt.anchorMin = new Vector2(0f, 0f);
		stripRt.anchorMax = new Vector2(1f, 0f);
		stripRt.pivot = new Vector2(0.5f, 0f);
		stripRt.anchoredPosition = Vector2.zero;
		stripRt.sizeDelta = new Vector2(0f, 28f);
		TextMeshProUGUI name = BattleUI.Text("Name", strip.transform, Vector2.zero, new Vector2(inner - 6f, 28f), (fighter != null) ? fighter.Name : "RANDOM", 18f, Color.white, m_font);
		name.enableAutoSizing = true;
		name.fontSizeMin = 10f;
		name.fontSizeMax = 18f;
		tile.NameText = name;
		Image ring = BattleUI.Image("CursorRing", frame.transform, Vector2.zero, size + new Vector2(14f, 14f), BattleUI.RoundedRing(20, 7), BattleUI.P1Blue, sliced: true);
		ring.enabled = false;
		tile.CursorRing = ring;
		tile.P1Badge = MakeBadge(frame.transform, new Vector2(-m_tileSize / 2f + 22f, m_tileSize / 2f - 4f), "P1", BattleUI.P1Blue);
		tile.CpuBadge = MakeBadge(frame.transform, new Vector2(m_tileSize / 2f - 26f, m_tileSize / 2f - 4f), "CPU", BattleUI.CpuRed);
		tile.Hovered = OnTileHovered;
		tile.Clicked = OnTileClicked;
		return tile;
	}

	private GameObject MakeBadge(Transform parent, Vector2 pos, string label, Color color)
	{
		Image badge = BattleUI.Image("Badge" + label, parent, pos, new Vector2(label.Length > 2 ? 58f : 46f, 28f), BattleUI.RoundedRect(12), color, sliced: true);
		TextMeshProUGUI t = BattleUI.Text("Text", badge.transform, Vector2.zero, badge.rectTransform.sizeDelta, label, 20f, Color.white, m_font);
		BattleUI.Outline(t, 0.2f, new Color(0f, 0f, 0f, 0.6f));
		badge.gameObject.SetActive(false);
		return badge.gameObject;
	}

	private void OnTileHovered(int slot)
	{
		if (InputBlocked || (m_step != Step.Player && m_step != Step.Cpu) || slot / PerPage != m_page)
		{
			return;
		}
		SetCursor(slot, playSound: true);
	}

	private void OnTileClicked(int slot)
	{
		if (InputBlocked || (m_step != Step.Player && m_step != Step.Cpu) || slot / PerPage != m_page)
		{
			return;
		}
		SetCursor(slot, playSound: false);
		Confirm();
	}

	// ----- Refreshing -----------------------------------------------------------------------

	private void RefreshAll()
	{
		RefreshTiles();
		RefreshPanels();
		RefreshSettings();
		RefreshPager();
		RefreshPrompt();
	}

	private void RefreshTiles()
	{
		foreach (BattleTile tile in m_tiles)
		{
			BattleFighter f = FighterAt(tile.Index);
			bool p1Cursor = m_step == Step.Player && tile.Index == m_cursor;
			bool cpuCursor = m_step == Step.Cpu && tile.Index == m_cursor;
			bool p1Locked = m_step != Step.Player && m_player != null && f == m_player;
			bool cpuLocked = (m_step == Step.Settings || m_step == Step.Starting) && m_cpu != null && f == m_cpu;
			tile.SetState(p1Cursor, cpuCursor, p1Locked, cpuLocked);
		}
	}

	private void RefreshPanels()
	{
		// Left panel: hovered fighter while choosing, then the locked-in fighter.
		if (m_step == Step.Player)
		{
			BattleFighter hovered = FighterAt(m_cursor);
			ShowInPanel(m_leftPanel, (object)hovered ?? RandomMarker, isLeft: true);
			m_leftPanel.ReadyStamp.gameObject.SetActive(false);
			m_leftPanel.Status.text = (hovered == null) ? "Surprise me!" : StatusFor(hovered, "Choose your fighter");
		}
		else
		{
			ShowInPanel(m_leftPanel, m_player, isLeft: true);
			m_leftPanel.ReadyStamp.gameObject.SetActive(true);
			m_leftPanel.Status.text = m_session.CpuVsCpu ? (m_session.LeftDifficulty.Name + " CPU") : "Locked in";
		}
		// Right panel: waiting, then hovered, then the locked-in CPU.
		if (m_step == Step.Player)
		{
			ShowInPanel(m_rightPanel, WaitingMarker, isLeft: false);
			m_rightPanel.ReadyStamp.gameObject.SetActive(false);
			m_rightPanel.Status.text = "Pick your fighter first";
		}
		else if (m_step == Step.Cpu)
		{
			BattleFighter hovered2 = FighterAt(m_cursor);
			ShowInPanel(m_rightPanel, (object)hovered2 ?? RandomMarker, isLeft: false);
			m_rightPanel.ReadyStamp.gameObject.SetActive(false);
			m_rightPanel.Status.text = (hovered2 == null) ? "Surprise me!" : StatusFor(hovered2, "Choose your opponent");
		}
		else
		{
			ShowInPanel(m_rightPanel, m_cpu, isLeft: false);
			m_rightPanel.ReadyStamp.gameObject.SetActive(true);
			m_rightPanel.Status.text = BattleModeManager.Difficulties[m_session.DifficultyIndex].Name + " CPU";
		}
	}

	private string StatusFor(BattleFighter f, string fallback)
	{
		string custom = f.IsCustom ? "Custom: " : "";
		if (!m_session.UsePlayStyles)
		{
			return custom + fallback;
		}
		return custom + f.PlayStyle.Describe();
	}

	private void ShowInPanel(PanelView panel, object what, bool isLeft)
	{
		if (panel.Shown == what && what != null)
		{
			return;
		}
		panel.Shown = what;
		if (what is BattleFighter fighter)
		{
			ShowFighterInPanel(panel, fighter, isLeft, animate: true);
			return;
		}
		panel.Art.enabled = false;
		panel.Question.gameObject.SetActive(true);
		bool waiting = what == WaitingMarker;
		panel.Question.text = "?";
		panel.Question.color = waiting ? new Color(1f, 1f, 1f, 0.25f) : new Color(1f, 1f, 1f, 0.9f);
		panel.Name.text = waiting ? "CPU" : "RANDOM";
	}

	private void ShowFighterInPanel(PanelView panel, BattleFighter fighter, bool isLeft, bool animate)
	{
		Sprite art = isLeft ? fighter.PanelLeft : fighter.PanelRight;
		panel.Art.sprite = art;
		panel.Art.enabled = art != null;
		panel.Question.gameObject.SetActive(art == null);
		panel.Name.text = fighter.Name.ToUpperInvariant();
		if (animate)
		{
			if (panel.Anim != null)
			{
				StopCoroutine(panel.Anim);
			}
			panel.Anim = StartCoroutine(SlideArtIn(panel, isLeft ? -60f : 60f));
		}
		else
		{
			panel.ArtRect.anchoredPosition = Vector2.zero;
			panel.Art.color = Color.white;
		}
	}

	private IEnumerator SlideArtIn(PanelView panel, float fromX)
	{
		float t = 0f;
		while (t < 1f)
		{
			t += Time.unscaledDeltaTime / 0.18f;
			float e = BattleUI.EaseOutCubic(t);
			panel.ArtRect.anchoredPosition = new Vector2(Mathf.Lerp(fromX, 0f, e), 0f);
			panel.Art.color = new Color(1f, 1f, 1f, e);
			yield return null;
		}
		panel.ArtRect.anchoredPosition = Vector2.zero;
		panel.Art.color = Color.white;
		panel.Anim = null;
	}

	private IEnumerator PunchScale(Transform target, float amount)
	{
		float t = 0f;
		while (t < 1f)
		{
			t += Time.unscaledDeltaTime / 0.25f;
			float s = 1f + (amount - 1f) * Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI);
			target.localScale = new Vector3(s, s, 1f);
			yield return null;
		}
		target.localScale = Vector3.one;
	}

	private void RefreshSettings()
	{
		bool active = m_step == Step.Settings;
		// The settings appear once both fighters are picked (the page arrows make room for them).
		m_settingsGroup.alpha = active ? 1f : 0f;
		m_settingsGroup.blocksRaycasts = active;
		LayoutSettingsRows();
		bool cvc = m_session.CpuVsCpu;
		m_diffLabel.text = cvc ? "RIGHT CPU" : "CPU";
		for (int m = 0; m < m_modePills.Count; m++)
		{
			m_modePills[m].color = ((m == 1) == cvc) ? BattleUI.Gold : new Color(1f, 1f, 1f, 0.12f);
		}
		for (int l = 0; l < m_leftPills.Count; l++)
		{
			m_leftPills[l].color = (l == m_session.LeftDifficultyIndex) ? BattleUI.P1Blue : new Color(1f, 1f, 1f, 0.12f);
		}
		m_modeRowRing.enabled = active && m_settingsRow == RowMode;
		m_leftRowRing.enabled = active && m_settingsRow == RowLeftDiff;
		if (m_settingsRow == RowLeftDiff && !cvc)
		{
			m_settingsRow = RowMode;
			m_modeRowRing.enabled = active;
		}
		m_leftPanel.Header.text = cvc ? "CPU 1" : "PLAYER 1";
		m_rightPanel.Header.text = cvc ? "CPU 2" : "CPU";
		for (int i = 0; i < m_diffPills.Count; i++)
		{
			bool on = i == m_session.DifficultyIndex;
			m_diffPills[i].color = on ? BattleUI.CpuRed : new Color(1f, 1f, 1f, 0.12f);
		}
		for (int j = 0; j < m_musicPills.Count; j++)
		{
			bool on2 = (j == 1) == m_session.UseCpuTheme;
			m_musicPills[j].color = on2 ? BattleUI.P1Blue : new Color(1f, 1f, 1f, 0.12f);
		}
		for (int k = 0; k < m_stylePills.Count; k++)
		{
			bool on3 = (k == 0) == m_session.UsePlayStyles;
			m_stylePills[k].color = on3 ? BattleUI.Gold : new Color(1f, 1f, 1f, 0.12f);
		}
		m_diffRowRing.enabled = active && m_settingsRow == RowDifficulty;
		m_musicRowRing.enabled = active && m_settingsRow == RowMusic;
		m_styleRowRing.enabled = active && m_settingsRow == RowStyles;
		if (m_startButton != null)
		{
			m_startButton.gameObject.SetActive(active);
			bool focused = active && m_settingsRow == RowStart;
			m_startBg.color = focused ? BattleUI.Gold : new Color(1f, 0.84f, 0.28f, 0.55f);
			m_startRing.enabled = focused;
			m_startButton.transform.localScale = focused ? new Vector3(1.06f, 1.06f, 1f) : Vector3.one;
		}
	}

	private void RefreshPager()
	{
		int pages = PageCount;
		m_pageText.text = $"PAGE {m_page + 1} / {pages}";
		m_pageText.color = (pages > 1) ? Color.white : new Color(1f, 1f, 1f, 0.4f);
		bool show = m_step != Step.Settings;
		m_pageText.gameObject.SetActive(show);
		m_pagePrev.SetActive(show && pages > 1);
		m_pageNext.SetActive(show && pages > 1);
	}

	private void RefreshPrompt()
	{
		switch (m_step)
		{
		case Step.Player:
			m_prompt.text = m_session.CpuVsCpu ? "CHOOSE CPU 1" : "CHOOSE YOUR FIGHTER";
			m_hints.text = "Arrows: move    S / Enter: select    D / Esc: back    Tab: search    Q / E: page    F: random";
			break;
		case Step.Cpu:
			m_prompt.text = m_session.CpuVsCpu ? "CHOOSE CPU 2" : "CHOOSE YOUR OPPONENT";
			m_hints.text = "Arrows: move    S / Enter: select    D / Esc: back    Tab: search    Q / E: page    F: random";
			break;
		case Step.Settings:
			m_prompt.text = string.Empty;
			m_hints.text = "Up / Down: switch row    Left / Right: change    S / Enter: START    D / Esc: back";
			break;
		default:
			m_prompt.text = string.Empty;
			m_hints.text = string.Empty;
			break;
		}
	}

	// ----- Helpers --------------------------------------------------------------------------

	private static void StretchFull(RectTransform rt, float inset)
	{
		rt.anchorMin = Vector2.zero;
		rt.anchorMax = Vector2.one;
		rt.offsetMin = new Vector2(inset, inset);
		rt.offsetMax = new Vector2(0f - inset, 0f - inset);
	}

	private void PlaySfx(AudioClip clip)
	{
		if (clip != null && AudioManager.Instance != null)
		{
			AudioManager.Instance.PlayMenuSfx(clip, 0.6f, antiOverlap: false);
		}
	}
}
