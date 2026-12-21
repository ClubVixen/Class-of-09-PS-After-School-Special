using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Host only, in a listed room: the PLAYERS button (top right) and the panel to choose who plays.
/// Player 1 and Player 2 can each be the host, anyone who joined the room, a CPU (run on the
/// host's PC), or empty. Everyone else in the room watches. Applying sends everyone back to
/// character select with the new players. Available between matches (not during one).
/// The host still checks every move, whoever plays.
/// </summary>
public class OnlineSeatPanel : MonoBehaviour
{
	private const ulong Empty = OnlineGuard.NoSeat;

	private RelayManager m_relay;

	private TMP_FontAsset m_font;

	private Canvas m_canvas;

	private GameObject m_button;

	private GameObject m_panel;

	private TextMeshProUGUI m_error;

	private TextMeshProUGUI m_people;

	private readonly Row[] m_rows = new Row[2];

	private readonly int[] m_cpuSkill = { 1, 1 };

	private readonly TextMeshProUGUI[] m_cpuLabel = new TextMeshProUGUI[2];

	private readonly GameObject[] m_cpuRow = new GameObject[2];

	/// <summary>One choice in a seat: who it is and how it's shown.</summary>
	private struct Option
	{
		public ulong Id;

		public bool Cpu;

		public string Label;
	}

	private class Row
	{
		public TextMeshProUGUI Value;

		public int Index;
	}

	private readonly List<Option> m_options = new List<Option>();

	public static void Attach(RelayManager relay, Transform parent, TMP_FontAsset font)
	{
		GameObject go = new GameObject("OnlineSeatPanel");
		go.transform.SetParent(parent, worldPositionStays: false);
		OnlineSeatPanel panel = go.AddComponent<OnlineSeatPanel>();
		panel.m_relay = relay;
		panel.m_font = font;
	}

	private void Start()
	{
		Build();
		m_panel.SetActive(false);
		m_canvas.gameObject.SetActive(false);
	}

	private bool Available
	{
		get
		{
			NetworkManager nm = NetworkManager.Singleton;
			NetworkServerReciever rec = NetworkServerReciever.Instance;
			if (nm == null || !nm.IsListening || !nm.IsHost || rec == null || !OnlineSession.ReopenRoomList)
			{
				return false;
			}
			bool inMatch = m_relay != null && m_relay.MatchScene.IsValid() && m_relay.MatchScene.isLoaded;
			// During a match too, when you aren't playing by hand (watching, or CPUs play).
			return !inMatch || rec.HasEnded || OnlineGuard.LocalIsReferee || OnlineGuard.LocalSeatIsCpu;
		}
	}

	private void Update()
	{
		bool show = Available;
		if (m_canvas.gameObject.activeSelf != show)
		{
			m_canvas.gameObject.SetActive(show);
			if (!show)
			{
				m_panel.SetActive(false);
			}
			else
			{
				EnableClicks();
			}
		}
		if (!show)
		{
			return;
		}
		if (InMatch && (m_eventSystem == null || !m_eventSystem.isActiveAndEnabled))
		{
			// The match turns the event system off when it starts (after the button showed), so
			// keep it on while the button is up, or clicks only work once Esc opens the panel.
			EnableClicks();
		}
		Keyboard kb = Keyboard.current;
		bool esc = kb != null && kb.escapeKey.wasPressedThisFrame;
		if (!m_panel.activeSelf)
		{
			// Esc opens it while you watch or CPUs play (the game's own pause is off online).
			bool inMatch = m_relay != null && m_relay.MatchScene.IsValid() && m_relay.MatchScene.isLoaded;
			if (esc && inMatch && (OnlineGuard.LocalIsReferee || OnlineGuard.LocalSeatIsCpu))
			{
				Open();
			}
			return;
		}
		if (m_people.text != PeopleLine())
		{
			ulong a = SeatIdOf(m_options[m_rows[0].Index], 0);
			ulong b = SeatIdOf(m_options[m_rows[1].Index], 1);
			BuildOptions();
			m_rows[0].Index = IndexOf(a);
			m_rows[1].Index = IndexOf(b);
			Refresh();
		}
		if (esc)
		{
			m_panel.SetActive(false);
		}
	}

	// ------------------------------------------------------------------ choices

	public void ReturnToLobby(NetworkServerReciever rec)
	{
		// Keep the previous choices in the picker, but release both live seats until Apply.
		Open();
		OnlineGuard.SetSeats(Empty, Empty, m_cpuSkill[0], m_cpuSkill[1]);
		rec.HostBackToSelect();
	}

	private void Open()
	{
		m_canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		BuildOptions();
		m_rows[0].Index = IndexOf(OnlineGuard.HostSeat0);
		m_rows[1].Index = IndexOf(OnlineGuard.HostSeat1);
		m_cpuSkill[0] = OnlineGuard.CpuSkill(0);
		m_cpuSkill[1] = OnlineGuard.CpuSkill(1);
		m_error.text = "";
		Refresh();
		m_panel.SetActive(true);
		EnableClicks();
	}

	private bool InMatch => m_relay != null && m_relay.MatchScene.IsValid() && m_relay.MatchScene.isLoaded;

	private UnityEngine.EventSystems.EventSystem m_eventSystem;

	/// <summary>The match turns the UI event system off (keys drive the boards); the button and panel need it.</summary>
	private void EnableClicks()
	{
		if (m_eventSystem == null)
		{
			m_eventSystem = FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>(FindObjectsInactive.Include);
		}
		if (m_eventSystem != null)
		{
			m_eventSystem.enabled = true;
			m_eventSystem.gameObject.SetActive(true);
		}
	}

	private void BuildOptions()
	{
		m_options.Clear();
		m_options.Add(new Option { Id = Empty, Label = "EMPTY" });
		m_options.Add(new Option { Id = NetworkManager.ServerClientId, Label = "YOU (" + OnlineGuard.NameOf(NetworkManager.ServerClientId).ToUpperInvariant() + ")" });
		// CPUs run on your PC; each seat has its own, so CPU vs CPU works too.
		m_options.Add(new Option { Id = OnlineGuard.NoSeat, Cpu = true, Label = "CPU" });
		foreach (ulong id in OnlineGuard.Members)
		{
			m_options.Add(new Option { Id = id, Label = OnlineGuard.NameOf(id).ToUpperInvariant() });
		}
	}

	private int IndexOf(ulong id)
	{
		for (int i = 0; i < m_options.Count; i++)
		{
			if (OnlineGuard.IsCpuId(id) ? m_options[i].Cpu : !m_options[i].Cpu && m_options[i].Id == id)
			{
				return i;
			}
		}
		return 0;
	}

	/// <summary>The seat id an option stands for in a row (a CPU has one id per seat).</summary>
	private static ulong SeatIdOf(Option o, int row)
	{
		return o.Cpu ? (row == 0 ? OnlineGuard.CpuSeat0Id : OnlineGuard.CpuSeat1Id) : o.Id;
	}

	private void Step(int row, int delta)
	{
		if (m_options.Count == 0)
		{
			return;
		}
		Row r = m_rows[row];
		r.Index = (r.Index + delta + m_options.Count) % m_options.Count;
		m_error.text = "";
		Refresh();
	}

	private void StepCpu(int row, int delta)
	{
		m_cpuSkill[row] = Mathf.Clamp(m_cpuSkill[row] + delta, 0, BattleModeManager.Difficulties.Length - 1);
		Refresh();
	}

	private void Refresh()
	{
		for (int i = 0; i < 2; i++)
		{
			Option o = m_options[Mathf.Clamp(m_rows[i].Index, 0, m_options.Count - 1)];
			m_rows[i].Value.text = o.Label;
			m_cpuRow[i].SetActive(o.Cpu);
			m_cpuLabel[i].text = BattleModeManager.Difficulties[m_cpuSkill[i]].Name.ToUpperInvariant() + " CPU";
		}
		m_people.text = PeopleLine();
	}

	private string PeopleLine()
	{
		List<string> names = new List<string> { OnlineGuard.NameOf(NetworkManager.ServerClientId) + " (host)" };
		foreach (ulong id in OnlineGuard.Members)
		{
			names.Add(OnlineGuard.NameOf(id));
		}
		return "IN THE ROOM (" + OnlineGuard.PeopleCount + "): " + string.Join(", ", names);
	}

	private void Apply()
	{
		if (InMatch && OnlineGuard.BetweenPicks)
		{
			m_error.text = "Returning to the lobby...";
			return;
		}
		ulong a = SeatIdOf(m_options[m_rows[0].Index], 0);
		ulong b = SeatIdOf(m_options[m_rows[1].Index], 1);
		if (a == Empty || b == Empty)
		{
			m_error.text = "Pick someone for both seats (or a CPU).";
			return;
		}
		string error = OnlineGuard.SetSeats(a, b, m_cpuSkill[0], m_cpuSkill[1]);
		if (error != null)
		{
			m_error.text = error;
			return;
		}
		m_panel.SetActive(false);
		NetworkServerReciever.Instance?.HostBackToSelect();
	}

	// ------------------------------------------------------------------ layout

	private void Build()
	{
		m_canvas = BattleUI.Canvas("OnlineSeatCanvas", transform, 340, overlay: true);
		Transform root = m_canvas.transform;
		Button open = BattleUI.PillButton("PlayersButton", root, new Vector2(800f, 480f), new Vector2(240f, 56f), "PLAYERS", 26f, m_font, out Image openBg, out TextMeshProUGUI _);
		openBg.color = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.4f);
		open.onClick.AddListener(Open);
		m_button = open.gameObject;

		m_panel = new GameObject("Panel", typeof(RectTransform));
		m_panel.transform.SetParent(root, worldPositionStays: false);
		RectTransform prt = (RectTransform)m_panel.transform;
		prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0.5f);
		prt.sizeDelta = new Vector2(1920f, 1080f);
		Image dim = BattleUI.Image("Dim", m_panel.transform, Vector2.zero, new Vector2(3000f, 2000f), null, new Color(0f, 0f, 0f, 0.6f));
		dim.raycastTarget = true;
		Image box = BattleUI.Image("Box", m_panel.transform, Vector2.zero, new Vector2(1000f, 680f), BattleUI.RoundedRect(26), new Color(0.08f, 0.06f, 0.2f, 0.97f), sliced: true);
		box.raycastTarget = true;
		BattleUI.Image("Ring", box.transform, Vector2.zero, new Vector2(1000f, 680f), BattleUI.RoundedRing(26, 5), BattleUI.Lilac, sliced: true);
		TextMeshProUGUI title = BattleUI.Text("Title", box.transform, new Vector2(0f, 270f), new Vector2(900f, 70f), "WHO PLAYS NEXT", 48f, BattleUI.Gold, m_font);
		BattleUI.Outline(title, 0.2f, Color.black);
		BattleUI.Text("Sub", box.transform, new Vector2(0f, 215f), new Vector2(900f, 40f), "Choose yourself, a room member or a CPU. Applying ends any active match.", 22f, new Color(1f, 1f, 1f, 0.75f), m_font);

		for (int i = 0; i < 2; i++)
		{
			int row = i;
			float y = 140f - i * 130f;
			BattleUI.Text("Label" + i, box.transform, new Vector2(-300f, y), new Vector2(300f, 60f), "PLAYER " + (i + 1), 32f, Color.white, m_font, TextAlignmentOptions.Left);
			Button prev = BattleUI.PillButton("Prev" + i, box.transform, new Vector2(-60f, y), new Vector2(64f, 58f), "<", 30f, m_font, out Image _, out TextMeshProUGUI _);
			prev.onClick.AddListener(() => Step(row, -1));
			Button next = BattleUI.PillButton("Next" + i, box.transform, new Vector2(380f, y), new Vector2(64f, 58f), ">", 30f, m_font, out Image _, out TextMeshProUGUI _);
			next.onClick.AddListener(() => Step(row, 1));
			TextMeshProUGUI value = BattleUI.Text("Value" + i, box.transform, new Vector2(160f, y), new Vector2(360f, 58f), "", 28f, BattleUI.Gold, m_font);
			value.richText = false;
			value.enableAutoSizing = true;
			value.fontSizeMin = 16f;
			value.fontSizeMax = 28f;
			m_rows[i] = new Row { Value = value };
		}

		for (int i = 0; i < 2; i++)
		{
			int row = i;
			float cy = 140f - i * 130f - 58f;
			GameObject cpuRow = new GameObject("CpuRow" + i, typeof(RectTransform));
			cpuRow.transform.SetParent(box.transform, worldPositionStays: false);
			BattleUI.Text("CpuLabel", cpuRow.transform, new Vector2(-300f, cy), new Vector2(300f, 44f), "CPU SKILL", 22f, BattleUI.CpuRed, m_font, TextAlignmentOptions.Left);
			Button cprev = BattleUI.PillButton("CpuPrev", cpuRow.transform, new Vector2(-60f, cy), new Vector2(54f, 42f), "<", 22f, m_font, out Image _, out TextMeshProUGUI _);
			cprev.onClick.AddListener(() => StepCpu(row, -1));
			Button cnext = BattleUI.PillButton("CpuNext", cpuRow.transform, new Vector2(380f, cy), new Vector2(54f, 42f), ">", 22f, m_font, out Image _, out TextMeshProUGUI _);
			cnext.onClick.AddListener(() => StepCpu(row, 1));
			m_cpuLabel[i] = BattleUI.Text("CpuValue", cpuRow.transform, new Vector2(160f, cy), new Vector2(360f, 44f), "", 22f, Color.white, m_font);
			m_cpuRow[i] = cpuRow;
		}

		m_people = BattleUI.Text("People", box.transform, new Vector2(0f, -155f), new Vector2(900f, 60f), "", 20f, new Color(1f, 1f, 1f, 0.8f), m_font);
		m_people.richText = false;
		m_people.textWrappingMode = TextWrappingModes.Normal;
		m_error = BattleUI.Text("Error", box.transform, new Vector2(0f, -205f), new Vector2(900f, 36f), "", 22f, BattleUI.CpuRed, m_font);
		m_error.richText = false;

		Button apply = BattleUI.PillButton("Apply", box.transform, new Vector2(-150f, -270f), new Vector2(340f, 66f), "START PICKING", 28f, m_font, out Image applyBg, out TextMeshProUGUI _);
		applyBg.color = new Color(BattleUI.Gold.r, BattleUI.Gold.g, BattleUI.Gold.b, 0.4f);
		apply.onClick.AddListener(Apply);
		Button close = BattleUI.PillButton("Close", box.transform, new Vector2(210f, -270f), new Vector2(240f, 66f), "CLOSE", 26f, m_font, out Image _, out TextMeshProUGUI _);
		close.onClick.AddListener(() => m_panel.SetActive(false));
	}
}
