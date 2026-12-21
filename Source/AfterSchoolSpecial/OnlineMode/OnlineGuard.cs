using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Safety checks for online 1v1 matches.
///
/// 1. Build fingerprint: a short hash of the game code plus the built-in roster and the
///    online protocol version. Both players must have the same one or the host refuses the
///    connection ("version mismatch"). Custom characters and mods change the game code or are
///    never offered online, so they can't be brought into a match.
/// 2. Connection approval: the host only lets in one opponent whose fingerprint matches.
/// 3. Move checks: every move the host receives from the other player is range-checked
///    before it is used. A player who sends impossible data is disconnected.
///
/// Called from RelayManager (approval, payload) and NetworkServerReciever (RPC checks).
/// </summary>
public static class OnlineGuard
{
	/// <summary>Bump this whenever the online messages or match rules change.</summary>
	public const int ProtocolVersion = 5;

	/// <summary>Payload prefix, so random data is rejected before any parsing.</summary>
	private const string PayloadTag = "C09";

	/// <summary>Largest connection payload the host will read.</summary>
	private const int MaxPayloadBytes = 128;

	/// <summary>Most people in one room, the host included (the room rule can lower it).</summary>
	public const int MaxPlayers = 6;

	/// <summary>How many people may watch a match besides the two players.</summary>
	public const int MaxSpectators = 7;

	/// <summary>Older fixed watching delay; watchers now follow the players' frame reports instead.</summary>
	public const int SpectatorDelayFrames = 150;

	/// <summary>Watchers stay this many frames (about 0.1 s) behind the last frame both players confirmed.</summary>
	public const int WatchBufferFrames = 6;

	/// <summary>Highest move type a player may send (Move, Swap, ForceTrue, LOST).</summary>
	public const int MaxMoveType = 3;

	/// <summary>How many moves one player may send for a single game frame.</summary>
	public const int MaxMovesPerFrame = 16;

	/// <summary>How far ahead of the host's clock a move may be stamped, in frames.</summary>
	public const uint MaxFramesAhead = 240u;

	/// <summary>Upper bound for a reported score.</summary>
	public const int MaxScore = 100000000;

	private static string s_fingerprint;

	/// <summary>Host only: the room's rules, set by the room browser when hosting (defaults otherwise).</summary>
	public static LobbyRules HostRules = new LobbyRules();

	/// <summary>Raised on players (not spectators) when an online match ends: "win", "loss" or "draw".</summary>
	public static event Action<string> LocalMatchEnded;

	/// <summary>
	/// The result of the match for the person at this PC ("win", "loss" or "draw"), for the end
	/// screen. Raised whenever this PC's left board is played by hand, including you vs a CPU on
	/// your own PC, which <see cref="LocalMatchEnded"/> leaves out (the lobby can't pair it).
	/// </summary>
	public static event Action<string> LocalOutcome;

	/// <summary>Called by GameLoop when the local player's board finishes an online match.</summary>
	public static void ReportLocalResult(bool isWinner, bool isDraw)
	{
		if (LocalWatching || LocalSeatIsCpu)
		{
			return;
		}
		string outcome = isDraw ? "draw" : (isWinner ? "win" : "loss");
		LocalOutcome?.Invoke(outcome);
		if (!LocalDrivesBoth)
		{
			LocalMatchEnded?.Invoke(outcome);
		}
	}

	/// <summary>
	/// The build fingerprint: 16 hex characters. In the Unity editor it is "EDITOR" plus the
	/// protocol version, because the editor compiles a different DLL than a built game.
	/// </summary>
	public static string Fingerprint
	{
		get
		{
			if (s_fingerprint == null)
			{
				s_fingerprint = ComputeFingerprint();
			}
			return s_fingerprint;
		}
	}

	private static string ComputeFingerprint()
	{
		if (Application.isEditor)
		{
			return "EDITOR-P" + ProtocolVersion;
		}
		try
		{
			using (SHA256 sha = SHA256.Create())
			{
				// Both packages derive their compatibility ID from the same sources.
				// The Steam preloader verifies its assembly before exposing this ID.
				byte[] code = RoomSourceId(sha);
				if (code == null) return "INVALID";
				sha.TransformBlock(code, 0, code.Length, null, 0);
				// Built-in roster and protocol version.
				byte[] roster = Encoding.UTF8.GetBytes(string.Join(",", Enum.GetNames(typeof(CharacterType))) + "|P" + ProtocolVersion);
				sha.TransformFinalBlock(roster, 0, roster.Length);
				StringBuilder sb = new StringBuilder(16);
				for (int i = 0; i < 8; i++)
				{
					sb.Append(sha.Hash[i].ToString("x2"));
				}
				return sb.ToString();
			}
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[OnlineGuard] Could not hash the game code: " + ex.Message);
			return "INVALID";
		}
	}

	private static byte[] RoomSourceId(SHA256 sha)
	{
		string path = Path.Combine(Application.dataPath, "RoomCompatibility.txt");
		if (!File.Exists(path)) return null;
		string[] fields = File.ReadAllLines(path);
		if (fields.Length != 2 || fields[0].Length != 64) return null;
		using (var dll = File.OpenRead(typeof(OnlineGuard).Assembly.Location))
		{
			string digest = BitConverter.ToString(sha.ComputeHash(dll)).Replace("-", "");
			if (!String.Equals(fields[1], digest, StringComparison.Ordinal)) return null;
		}
		return Encoding.ASCII.GetBytes(fields[0]);
	}

	// ---------------------------------------------------------------- roles

	/// <summary>Set before joining: join the next room as a spectator instead of a player.</summary>
	public static bool JoinAsSpectator;

	/// <summary>True on a PC that is watching (never sends moves; shows the host's view of both boards).</summary>
	public static bool LocalIsSpectator { get; private set; }

	/// <summary>
	/// True on a host who isn't in a seat: two others play and this PC only checks and relays
	/// their moves (and shows the match like a spectator does).
	/// </summary>
	public static bool LocalIsReferee
	{
		get
		{
			NetworkManager nm = NetworkManager.Singleton;
			return nm != null && nm.IsServer && nm.IsListening && !HostDrives(s_seat0) && !HostDrives(s_seat1);
		}
	}

	/// <summary>This PC watches the match instead of playing it: a spectator, or anyone in the room without a seat.</summary>
	public static bool LocalWatching => LocalIsSpectator || RawLocalSeat < 0;

	// ---------------------------------------------------------------- CPU seats (run on the host's PC)

	/// <summary>A CPU in the left seat. CPUs have their own ids, so any mix works: CPU vs CPU too.</summary>
	public const ulong CpuSeat0Id = ulong.MaxValue - 2;

	/// <summary>A CPU in the right seat.</summary>
	public const ulong CpuSeat1Id = ulong.MaxValue - 1;

	public static bool IsCpuId(ulong id)
	{
		return id == CpuSeat0Id || id == CpuSeat1Id;
	}

	private static readonly int[] s_cpuSkill = { 1, 1 };

	/// <summary>Host only: the skill (Battle mode difficulty index) of the CPU in a seat.</summary>
	public static int CpuSkill(int seat)
	{
		return s_cpuSkill[Mathf.Clamp(seat, 0, 1)];
	}

	/// <summary>Host only: is this seat id played on the host's PC (the host, or a CPU)?</summary>
	public static bool HostDrives(ulong id)
	{
		return id == NetworkManager.ServerClientId || IsCpuId(id);
	}

	private static bool IsServerPc
	{
		get
		{
			NetworkManager nm = NetworkManager.Singleton;
			return nm != null && nm.IsServer;
		}
	}

	/// <summary>Host only: both boards are run on this PC (you vs a CPU, or CPU vs CPU).</summary>
	public static bool LocalDrivesBoth => IsServerPc && HostDrives(s_seat0) && HostDrives(s_seat1);

	/// <summary>The id of this PC's own seat (seat 0's when watching).</summary>
	public static ulong LocalSeatId
	{
		get
		{
			int seat = LocalSeat;
			return seat == 1 ? Seat1 : Seat0;
		}
	}

	/// <summary>The host's own board (the left one) is played by a CPU, so the host's keys are held.</summary>
	public static bool LocalSeatIsCpu => IsServerPc && LocalSeat >= 0 && IsCpuId(LocalSeatId);

	/// <summary>The seat id a board stands for on this PC: the left board is this PC's seat.</summary>
	public static ulong PodSeatId(PodManager pod)
	{
		bool seat0 = pod.ISPLAYER1 == LeftIsSeat0;
		return seat0 ? Seat0 : Seat1;
	}

	/// <summary>Host only: this PC plays this board itself (as the host or as a CPU), rather than replaying received moves.</summary>
	public static bool HostDrivesPod(PodManager pod)
	{
		if (!IsServerPc || pod == null || LocalSeat < 0)
		{
			return false;
		}
		return pod.ISPLAYER1 || LocalDrivesBoth;
	}

	/// <summary>The player id to stamp on a board's moves: its seat's id on the host, this PC's id elsewhere.</summary>
	public static ulong SenderIdFor(PodManager pod)
	{
		if (HostDrivesPod(pod))
		{
			return PodSeatId(pod);
		}
		NetworkManager nm = NetworkManager.Singleton;
		return nm != null ? nm.LocalClientId : NoSeat;
	}

	/// <summary>Host only: how many boards this PC plays (counts its ready-ups).</summary>
	public static int HostDrivenCount => (HostDrives(s_seat0) ? 1 : 0) + (HostDrives(s_seat1) ? 1 : 0);

	/// <summary>Set while this PC held the game's keys for watching or a CPU (given back on leaving).</summary>
	public static bool InputWasHeld;

	private static readonly List<ulong> s_members = new List<ulong>();

	private static readonly Dictionary<ulong, string> s_names = new Dictionary<ulong, string>();

	/// <summary>Host only: everyone who joined to play (not spectators), in join order.</summary>
	public static IReadOnlyList<ulong> Members => s_members;

	/// <summary>Host only: a display name for a connection ("PLAYER 3" until they send theirs).</summary>
	public static string NameOf(ulong clientId)
	{
		if (clientId == NetworkManager.ServerClientId)
		{
			return OnlineIdentity.Name.Length > 0 ? OnlineIdentity.Name : "HOST";
		}
		if (IsCpuId(clientId))
		{
			return "CPU";
		}
		if (s_names.TryGetValue(clientId, out string name) && !string.IsNullOrEmpty(name))
		{
			return name;
		}
		return "PLAYER " + (clientId + 1);
	}

	/// <summary>Host only: a member told us their name.</summary>
	public static void SetName(ulong clientId, string name)
	{
		if (!s_members.Contains(clientId) || string.IsNullOrEmpty(name))
		{
			return;
		}
		name = name.Trim();
		if (name.Length > 16)
		{
			name = name.Substring(0, 16);
		}
		StringBuilder sb = new StringBuilder(name.Length);
		foreach (char c in name)
		{
			if (char.IsLetterOrDigit(c) || c == ' ' || c == '_' || c == '-')
			{
				sb.Append(c);
			}
		}
		if (sb.Length > 0)
		{
			s_names[clientId] = sb.ToString();
		}
	}

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
	private static void HookMatchScene()
	{
		SceneManager.sceneLoaded -= OnSceneLoaded;
		SceneManager.sceneLoaded += OnSceneLoaded;
	}

	/// <summary>
	/// Host with a CPU in its seat: mark its own board as CPU-controlled before the board sets
	/// itself up (PodManager.Start), so the CPU's search stays and its moves are sent.
	/// </summary>
	private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
	{
		if (scene.name != "MP2P" || !IsServerPc)
		{
			return;
		}
		foreach (GameObject root in scene.GetRootGameObjects())
		{
			foreach (PodManager pod in root.GetComponentsInChildren<PodManager>(includeInactive: true))
			{
				ulong id = PodSeatId(pod);
				if (HostDrivesPod(pod) && IsCpuId(id))
				{
					int skill = CpuSkill(id == CpuSeat0Id ? 0 : 1);
					pod.IsControlledByCPU = true;
					// MP2P disables P1's CPUInput. Its Start sets the dimensions used by the move search.
					pod.CPUInput.enabled = true;
					// MP2P's boards were never CPUs: they have no difficulty curves of their own.
					pod.CPUAct.EnsureDifficultyScaling(CpuScaling());
					pod.SetAiDifficulty(BattleModeManager.Difficulties[Mathf.Clamp(skill, 0, BattleModeManager.Difficulties.Length - 1)].CpuLevel);
				}
			}
		}
	}

	private static CampaignDifficultyScalingSO s_cpuScaling;

	private static CampaignDifficultyScalingSO CpuScaling()
	{
		if (s_cpuScaling == null)
		{
			OnlineCpuSettingsSO settings = Resources.Load<OnlineCpuSettingsSO>("OnlineCpuSettings");
			s_cpuScaling = settings != null ? settings.DifficultyScaling : null;
		}
		if (s_cpuScaling == null)
		{
			CampaignDifficultyScalingSO[] loaded = Resources.FindObjectsOfTypeAll<CampaignDifficultyScalingSO>();
			s_cpuScaling = loaded.Length > 0 ? loaded[0] : null;
		}
		if (s_cpuScaling == null)
		{
			Debug.LogError("[Online] No CPU difficulty curves found (Resources/OnlineCpuSettings): CPU seats can't play.");
		}
		return s_cpuScaling;
	}

	/// <summary>Host only: people in the room, the host included (spectators not counted).</summary>
	public static int PeopleCount => 1 + s_members.Count;

	private static int RoomLimit => Mathf.Clamp(HostRules != null ? HostRules.maxPlayers : MaxPlayers, 2, MaxPlayers);

	/// <summary>
	/// Host only: choose who plays. Each seat is the host, a member, a CPU (CpuSeat0Id on the
	/// left, CpuSeat1Id on the right, run on the host's PC) or empty (NoSeat). Returns an error or null.
	/// </summary>
	public static string SetSeats(ulong seat0, ulong seat1, int cpuSkill0, int cpuSkill1)
	{
		ulong host = NetworkManager.ServerClientId;
		bool ok0 = seat0 == NoSeat || seat0 == host || seat0 == CpuSeat0Id || s_members.Contains(seat0);
		bool ok1 = seat1 == NoSeat || seat1 == host || seat1 == CpuSeat1Id || s_members.Contains(seat1);
		if (!ok0 || !ok1)
		{
			return "That player left the room.";
		}
		if (seat0 != NoSeat && seat0 == seat1)
		{
			return seat0 == host ? "You can only take one seat." : "One person can't take both seats.";
		}
		if (seat0 == CpuSeat0Id && seat1 == host)
		{
			// You vs a CPU: your keys drive the left board, so you take Player 1 and the CPU Player 2.
			seat0 = host;
			seat1 = CpuSeat1Id;
			int skill = cpuSkill0;
			cpuSkill0 = cpuSkill1;
			cpuSkill1 = skill;
		}
		s_seat0 = seat0;
		s_seat1 = seat1;
		s_cpuSkill[0] = Mathf.Clamp(cpuSkill0, 0, 4);
		s_cpuSkill[1] = Mathf.Clamp(cpuSkill1, 0, 4);
		return null;
	}

	/// <summary>No one in this seat.</summary>
	public const ulong NoSeat = ulong.MaxValue;

	private static ulong s_seat0 = NetworkManager.ServerClientId;

	private static ulong s_seat1 = NoSeat;

	/// <summary>Host only: who plays on the left (seat 0) and on the right (seat 1).</summary>
	public static ulong HostSeat0 => s_seat0;

	/// <summary>Both seats are reserved for the host to assign after returning to the room.</summary>
	public static bool BetweenPicks => Seat0 == NoSeat && Seat1 == NoSeat;

	public static ulong HostSeat1 => s_seat1;

	/// <summary>Host only: the right seat's player, if any (kept for older callers).</summary>
	public static ulong? PlayerClientId => s_seat1 != NoSeat ? s_seat1 : (ulong?)null;

	private static readonly HashSet<ulong> s_spectators = new HashSet<ulong>();

	/// <summary>Host only: is this connection a spectator?</summary>
	public static bool IsSpectator(ulong clientId)
	{
		return s_spectators.Contains(clientId);
	}

	/// <summary>Host only: does this connection have a seat (so it may send moves and ready-ups)?</summary>
	public static bool IsSeated(ulong clientId)
	{
		return clientId != NoSeat && (clientId == s_seat0 || clientId == s_seat1);
	}

	/// <summary>Host only: 0 or 1 for a seated connection, -1 otherwise.</summary>
	public static int SeatOf(ulong clientId)
	{
		if (clientId == NoSeat)
		{
			return -1;
		}
		if (clientId == s_seat0)
		{
			return 0;
		}
		return clientId == s_seat1 ? 1 : -1;
	}

	/// <summary>Host only: the player in the other seat (NoSeat if empty or not seated).</summary>
	public static ulong OtherSeatOf(ulong clientId)
	{
		int seat = SeatOf(clientId);
		return seat == 0 ? s_seat1 : (seat == 1 ? s_seat0 : NoSeat);
	}

	private static bool SeatConnected(NetworkManager nm, ulong id)
	{
		return id != NoSeat && (HostDrives(id) || nm.ConnectedClientsIds.Contains(id));
	}

	/// <summary>Host only: both seats are filled by connected players, so a match can start.</summary>
	public static bool SeatsFull()
	{
		NetworkManager nm = NetworkManager.Singleton;
		return nm != null && nm.IsServer && SeatConnected(nm, s_seat0) && SeatConnected(nm, s_seat1);
	}

	/// <summary>Host only: how many seats are filled (the room list shows it as players).</summary>
	public static int SeatedCount()
	{
		return (s_seat0 != NoSeat ? 1 : 0) + (s_seat1 != NoSeat ? 1 : 0);
	}

	/// <summary>Host only: is the match ready to be played (both seats filled)?</summary>
	public static bool HostHasOpponent()
	{
		return SeatsFull();
	}

	/// <summary>Host only: copy the seats into the networked values every PC reads.</summary>
	public static void SyncSeats(NetworkServerReciever net)
	{
		if (net.Seat0Client.Value != s_seat0)
		{
			net.Seat0Client.Value = s_seat0;
		}
		if (net.Seat1Client.Value != s_seat1)
		{
			net.Seat1Client.Value = s_seat1;
		}

	}

	// ---------------------------------------------------------------- seats, as every PC sees them

	/// <summary>Who plays on the left (seat 0). The host's own record on the host, the synced value elsewhere.</summary>
	public static ulong Seat0
	{
		get
		{
			NetworkManager nm = NetworkManager.Singleton;
			if (nm != null && nm.IsServer)
			{
				return s_seat0;
			}
			NetworkServerReciever net = NetworkServerReciever.Instance;
			return net != null ? net.Seat0Client.Value : NetworkManager.ServerClientId;
		}
	}

	/// <summary>Who plays on the right (seat 1).</summary>
	public static ulong Seat1
	{
		get
		{
			NetworkManager nm = NetworkManager.Singleton;
			if (nm != null && nm.IsServer)
			{
				return s_seat1;
			}
			NetworkServerReciever net = NetworkServerReciever.Instance;
			return net != null ? net.Seat1Client.Value : NoSeat;
		}
	}

	/// <summary>This PC's seat: 0, 1, or -1 when watching.</summary>
	public static int LocalSeat => LocalIsSpectator ? -1 : RawLocalSeat;

	private static int RawLocalSeat
	{
		get
		{
			NetworkManager nm = NetworkManager.Singleton;
			if (nm == null)
			{
				return -1;
			}
			if (nm.IsServer)
			{
				// The host's own seat is the first one it plays (as itself or as a CPU).
				if (HostDrives(s_seat0))
				{
					return 0;
				}
				return HostDrives(s_seat1) ? 1 : -1;
			}
			ulong me = nm.LocalClientId;
			if (me == Seat0)
			{
				return 0;
			}
			return me == Seat1 ? 1 : -1;
		}
	}

	/// <summary>
	/// The left board shows seat 0's view. True for the seat 0 player, spectators and the referee;
	/// false only for the seat 1 player (whose own board is on the left). In a room whose host
	/// plays this is the old "host or spectator" test.
	/// </summary>
	public static bool LeftIsSeat0 => LocalSeat != 1;

	/// <summary>The local player's opponent (NoSeat when watching or no one has the other seat).</summary>
	public static ulong LocalOpponentId
	{
		get
		{
			int seat = LocalSeat;
			return seat == 0 ? Seat1 : (seat == 1 ? Seat0 : NoSeat);
		}
	}

	/// <summary>Client side: is someone in the other seat (so character select can start)?</summary>
	public static bool LocalHasOpponent => LocalOpponentId != NoSeat;

	/// <summary>Host only: a connection closed.</summary>
	public static void ForgetClient(ulong clientId)
	{
		s_spectators.Remove(clientId);
		s_members.Remove(clientId);
		s_names.Remove(clientId);
		if (s_seat1 == clientId)
		{
			s_seat1 = NoSeat;
		}
		if (s_seat0 == clientId)
		{
			s_seat0 = NoSeat;
		}
	}

	/// <summary>Bytes the joining player sends to the host when connecting.</summary>
	public static byte[] BuildConnectionPayload(bool spectator)
	{
		return Encoding.UTF8.GetBytes(PayloadTag + "|" + ProtocolVersion + "|" + Fingerprint + "|" + (spectator ? "s" : "p"));
	}

	/// <summary>Turns on connection approval for the next StartHost / StartClient.</summary>
	public static void Configure(NetworkManager nm, bool asHost)
	{
		LocalIsSpectator = !asHost && JoinAsSpectator;
		JoinAsSpectator = false;
		// The host starts in the left seat; the first player who joins takes the right one.
		s_seat0 = NetworkManager.ServerClientId;
		s_seat1 = NoSeat;
		s_members.Clear();
		s_names.Clear();
		InputWasHeld = false;
		s_spectators.Clear();
		nm.NetworkConfig.ConnectionApproval = true;
		nm.NetworkConfig.ConnectionData = BuildConnectionPayload(LocalIsSpectator);
		nm.ConnectionApprovalCallback = ApprovalCheck;
	}

	/// <summary>Host side: decides whether a connecting player may join.</summary>
	public static void ApprovalCheck(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
	{
		NetworkManager nm = NetworkManager.Singleton;
		response.CreatePlayerObject = nm.NetworkConfig.PlayerPrefab != null;
		response.Pending = false;
		if (request.ClientNetworkId == NetworkManager.ServerClientId)
		{
			response.Approved = true;
			return;
		}
		byte[] payload = request.Payload;
		if (payload == null || payload.Length == 0 || payload.Length > MaxPayloadBytes)
		{
			Reject(response, "Your game version doesn't match the host's.");
			return;
		}
		string text;
		try
		{
			text = Encoding.UTF8.GetString(payload);
		}
		catch
		{
			Reject(response, "Your game version doesn't match the host's.");
			return;
		}
		string[] parts = text.Split('|');
		if (parts.Length != 4 || parts[0] != PayloadTag || parts[1] != ProtocolVersion.ToString() || (parts[3] != "p" && parts[3] != "s"))
		{
			Reject(response, "Your game version doesn't match the host's. Please update.");
			return;
		}
		if (!FingerprintsMatch(parts[2], Fingerprint))
		{
			Reject(response, "Your game files don't match the host's. Install matching Showdown Plus releases.");
			return;
		}
		if (parts[3] == "s")
		{
			if (HostRules != null && !HostRules.watchers)
			{
				Reject(response, "This room doesn't allow spectators.");
				return;
			}
			if (s_spectators.Count >= MaxSpectators)
			{
				Reject(response, "That room has as many spectators as it can take.");
				return;
			}
			s_spectators.Add(request.ClientNetworkId);
		}
		else
		{
			if (PeopleCount >= RoomLimit)
			{
				Reject(response, "That room is full. You can watch instead.");
				return;
			}
			s_members.Add(request.ClientNetworkId);
			// Fill an empty seat between matches; otherwise the host picks who plays next.
			RelayManager relay = RelayManager.Instance;
			bool matchRunning = relay != null && relay.MatchScene.IsValid() && relay.MatchScene.isLoaded;
			if (!matchRunning && !BetweenPicks && (NetworkServerReciever.Instance == null || !NetworkServerReciever.Instance.HostHasLaunchedScene.Value))
			{
				if (s_seat0 == NoSeat)
				{
					s_seat0 = request.ClientNetworkId;
				}
				else if (s_seat1 == NoSeat)
				{
					s_seat1 = request.ClientNetworkId;
				}
			}
			// Synced now, so the joining PC knows its seat as soon as it connects.
			if (NetworkServerReciever.Instance != null)
			{
				SyncSeats(NetworkServerReciever.Instance);
			}
		}
		response.Approved = true;
	}

	private static bool FingerprintsMatch(string theirs, string ours)
	{
		if (ours == "INVALID" || theirs == "INVALID") return false;
		if (theirs == ours)
		{
			return true;
		}
#if UNITY_EDITOR || DEVELOPMENT_BUILD
		// Testing: let the editor play against a development build of the same version.
		if (theirs.StartsWith("EDITOR-") || ours.StartsWith("EDITOR-"))
		{
			Debug.LogWarning("[OnlineGuard] Allowing an editor connection (development only).");
			return true;
		}
#endif
		return false;
	}

	private static void Reject(NetworkManager.ConnectionApprovalResponse response, string reason)
	{
		Debug.LogWarning("[OnlineGuard] Rejected a connection: " + reason);
		response.Approved = false;
		response.Reason = reason;
	}

	// ---------------------------------------------------------------- move checks

	private static readonly Dictionary<ulong, uint> s_lastFrame = new Dictionary<ulong, uint>();

	private static readonly Dictionary<ulong, int> s_movesThisFrame = new Dictionary<ulong, int>();

	/// <summary>Forget per-player counters (new match or disconnect).</summary>
	public static void ResetMoveCounters()
	{
		s_lastFrame.Clear();
		s_movesThisFrame.Clear();
	}

	/// <summary>
	/// Host side: is this move from <paramref name="sender"/> possible? Returns false with a
	/// reason for impossible values or flooding.
	/// </summary>
	public static bool IsValidMove(ulong sender, uint ts, uint hostTs, int moveType, int moveOrder, Vector2 dir, int score, out string reason)
	{
		reason = null;
		if (moveType < 0 || moveType > MaxMoveType)
		{
			reason = "unknown move type " + moveType;
			return false;
		}
		if (!IsValidDirection(dir))
		{
			reason = "bad direction " + dir;
			return false;
		}
		if (moveOrder < 0 || moveOrder > 100000)
		{
			reason = "bad move order " + moveOrder;
			return false;
		}
		if (score < -1 || score > MaxScore)
		{
			reason = "bad score " + score;
			return false;
		}
		// A referee host runs as far behind as a spectator, so allow for that too.
		uint ahead = MaxFramesAhead + (LocalIsReferee ? (uint)SpectatorDelayFrames : 0u);
		// (A referee runs only a few frames behind now, so this is generous.)
		if (ts > hostTs + ahead)
		{
			reason = $"move stamped {ts - hostTs} frames in the future";
			return false;
		}
		if (s_lastFrame.TryGetValue(sender, out uint last) && last == ts)
		{
			int count = s_movesThisFrame[sender] + 1;
			s_movesThisFrame[sender] = count;
			if (count > MaxMovesPerFrame)
			{
				reason = "too many moves in one frame";
				return false;
			}
		}
		else
		{
			s_lastFrame[sender] = ts;
			s_movesThisFrame[sender] = 1;
		}
		return true;
	}

	/// <summary>A cursor direction: finite and no longer than one step on each axis.</summary>
	public static bool IsValidDirection(Vector2 dir)
	{
		return !float.IsNaN(dir.x) && !float.IsNaN(dir.y) && !float.IsInfinity(dir.x) && !float.IsInfinity(dir.y) && Mathf.Abs(dir.x) <= 1.0001f && Mathf.Abs(dir.y) <= 1.0001f;
	}

	/// <summary>Host side: drop a player who sent impossible data.</summary>
	public static void Kick(ulong clientId, string reason)
	{
		NetworkManager nm = NetworkManager.Singleton;
		Debug.LogWarning($"[OnlineGuard] Disconnecting player {clientId}: {reason}");
		if (nm == null || !nm.IsServer || clientId == NetworkManager.ServerClientId)
		{
			return;
		}
		nm.DisconnectClient(clientId, "Disconnected: your game sent invalid match data.");
	}
}
