using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>Where the lobby server lives. Set <see cref="DefaultLobbyUrl"/> after deploying it.</summary>
public static class OnlineConfig
{
	/// <summary>
	/// The deployed lobby server, for example "wss://class09-lobby.yourname.workers.dev/ws".
	/// Empty = no room list; the Online screen works with join codes only, as before.
	/// </summary>
	public const string DefaultLobbyUrl = "wss://class09-lobby.class09-lobby.workers.dev/ws";

	/// <summary>Testing tools on the room list (the CPU TEST button). Set to false to hide them for release.</summary>
	public const bool ShowTestTools = true;

	/// <summary>PlayerPrefs key that overrides the address (handy for testing a local server).</summary>
	public const string LobbyUrlPrefKey = "OnlineLobbyUrl";

	public static string LobbyUrl
	{
		get
		{
			string over = PlayerPrefs.GetString(LobbyUrlPrefKey, "");
			return string.IsNullOrWhiteSpace(over) ? DefaultLobbyUrl : over.Trim();
		}
	}
}

/// <summary>This install's online identity: a random key (never shown) and the chosen name.</summary>
public static class OnlineIdentity
{
	private const string KeyPref = "OnlinePlayerKey";

	private const string NamePref = "OnlinePlayerName";

	public static string Key
	{
		get
		{
			string key = PlayerPrefs.GetString(KeyPref, "");
			if (key.Length != 32)
			{
				key = Guid.NewGuid().ToString("N");
				PlayerPrefs.SetString(KeyPref, key);
				PlayerPrefs.Save();
			}
			return key;
		}
	}

	public static string Name
	{
		get
		{
			return PlayerPrefs.GetString(NamePref, "");
		}
		set
		{
			string old = PlayerPrefs.GetString(NamePref, "");
			PlayerPrefs.SetString(NamePref, value ?? "");
			PlayerPrefs.Save();
			if (old != (value ?? ""))
			{
				NameChanged?.Invoke(value ?? "");
			}
		}
	}

	/// <summary>Raised when the name is changed (in Settings), so a lobby connection can say hello again.</summary>
	public static event Action<string> NameChanged;

	private const string IconPref = "OnlineIcon";

	/// <summary>Profile icon id from the built-in list (see PlayerLooks). Empty = the default.</summary>
	public static string Icon
	{
		get
		{
			return PlayerPrefs.GetString(IconPref, "");
		}
		set
		{
			string old = PlayerPrefs.GetString(IconPref, "");
			PlayerPrefs.SetString(IconPref, value ?? "");
			PlayerPrefs.Save();
			if (old != (value ?? ""))
			{
				IconChanged?.Invoke(value ?? "");
			}
		}
	}

	/// <summary>Raised when the profile icon changes, so a lobby connection can tell the server.</summary>
	public static event Action<string> IconChanged;

	private const string RecordPref = "OnlineRecord";

	/// <summary>Last win/loss/draw record the server sent (kept on this PC for the Settings screen).</summary>
	public static void SetRecord(int wins, int losses, int draws)
	{
		PlayerPrefs.SetString(RecordPref, wins + "," + losses + "," + draws);
		PlayerPrefs.Save();
	}

	public static string RecordText
	{
		get
		{
			string[] parts = PlayerPrefs.GetString(RecordPref, "").Split(',');
			if (parts.Length != 3)
			{
				return "No online matches yet";
			}
			return FormatRecord(ParseInt(parts[0]), ParseInt(parts[1]), ParseInt(parts[2]));
		}
	}

	public static string FormatRecord(int wins, int losses, int draws)
	{
		int played = wins + losses + draws;
		string rate = played > 0 ? "  ·  " + Mathf.RoundToInt(100f * wins / played) + "%" : "";
		return wins + "W  " + losses + "L" + (draws > 0 ? "  " + draws + "D" : "") + rate;
	}

	private static int ParseInt(string s)
	{
		int.TryParse(s, out int v);
		return v;
	}

	/// <summary>Same rules as the server: 3 to 16 letters, digits, spaces, _ and -.</summary>
	public static bool IsValidName(string name, out string error)
	{
		error = null;
		name = (name ?? "").Trim();
		if (name.Length < 3 || name.Length > 16)
		{
			error = "Names must be 3 to 16 characters.";
			return false;
		}
		foreach (char c in name)
		{
			bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == ' ' || c == '_' || c == '-';
			if (!ok)
			{
				error = "Names can use letters, numbers, spaces, _ and - only.";
				return false;
			}
		}
		return true;
	}
}

/// <summary>Message to the lobby server. Unused fields are ignored by the server.</summary>
[Serializable]
public class LobbyOut
{
	public string t;

	public int v;

	public string fp;

	public string key;

	public string name;

	public string title;

	public string password;

	public string mode;

	public string code;

	public string room;

	public int players;

	public bool inMatch;

	/// <summary>"result": which match (its seed), so the lobby pairs the right two reports.</summary>
	public int match;

	public string text;

	public string pid;

	/// <summary>Chat channel: "global" or "room".</summary>
	public string ch;

	/// <summary>Match result: "win", "loss" or "draw".</summary>
	public string outcome;

	public LobbyRules rules;

	/// <summary>Profile icon id (hello and look).</summary>
	public string icon;

	/// <summary>Play background id and block color scheme (hello and look).</summary>
	public string bg;

	public int blocks;

	/// <summary>A CPU test room: listed for others to see, played on the host's PC.</summary>
	public bool demo;
}

/// <summary>Room rules picked by the host (the server checks every value).</summary>
[Serializable]
public class LobbyRules
{
	public int bestOf = 1;

	public int speed = 1;

	public bool watchers = true;

	public bool rematch = true;

	/// <summary>Most people in the room, the host included (2 to 6). The host picks who plays.</summary>
	public int maxPlayers = 6;

	public LobbyRules Copy()
	{
		return (LobbyRules)MemberwiseClone();
	}
}

/// <summary>One chat line from the lobby server.</summary>
[Serializable]
public class LobbyChatLine
{
	public string from;

	public string pid;

	public string role;

	public string text;

	public bool system;

	public string ch;

	public string icon;
}

/// <summary>One room in the lobby's list.</summary>
[Serializable]
public class LobbyRoom
{
	public string id;

	public string title;

	public string host;

	public string mode;

	public bool locked;

	public int players;

	public int max;

	public bool inMatch;

	public int watchers;

	public LobbyRules rules;

	public string hostIcon;

	public bool demo;
}

/// <summary>Message from the lobby server.</summary>
[Serializable]
public class LobbyIn
{
	public string t;

	public string id;

	public string name;

	public string room;

	public string code;

	public string msg;

	public LobbyRoom[] rooms;

	public string from;

	public string pid;

	public string role;

	public string text;

	public bool system;

	public LobbyChatLine[] lines;

	public bool spectate;

	public string ch;

	public int wins;

	public int losses;

	public int draws;

	public bool online;

	public string icon;

	public string bg;

	public int blocks;

	/// <summary>True when the server knows about profile icons (sent in welcome).</summary>
	public bool looks;
}

/// <summary>
/// WebSocket connection to the lobby server. Messages arrive on a background thread and are
/// handed to <see cref="MessageReceived"/> on the main thread in Update.
/// </summary>
public class OnlineLobbyClient : MonoBehaviour
{
	public enum State
	{
		Offline,
		Connecting,
		Connected
	}

	public const int ProtocolVersion = 2;

	private const int MaxIncomingBytes = 128 * 1024;

	private const float PingSeconds = 20f;

	public event Action<LobbyIn> MessageReceived;

	/// <summary>Raised on the main thread when the connection ends; the text says why.</summary>
	public event Action<string> Disconnected;

	public State Status { get; private set; }

	private ClientWebSocket m_socket;

	private CancellationTokenSource m_cts;

	private readonly ConcurrentQueue<string> m_inbox = new ConcurrentQueue<string>();

	private readonly ConcurrentQueue<string> m_closed = new ConcurrentQueue<string>();

	private readonly SemaphoreSlim m_sendLock = new SemaphoreSlim(1, 1);

	private float m_nextPing;

	public async void Connect(string url)
	{
		if (Status != State.Offline)
		{
			return;
		}
		if (string.IsNullOrEmpty(url) || !url.StartsWith("ws"))
		{
			m_closed.Enqueue("The lobby address isn't set.");
			return;
		}
		Status = State.Connecting;
		m_cts = new CancellationTokenSource();
		m_socket = new ClientWebSocket();
		try
		{
			using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(m_cts.Token))
			{
				timeout.CancelAfter(10000);
				await m_socket.ConnectAsync(new Uri(url), timeout.Token);
			}
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[Online] Lobby connection failed: " + ex.Message);
			Shutdown("Couldn't reach the room list. Check your connection.");
			return;
		}
		Status = State.Connected;
		m_nextPing = Time.unscaledTime + PingSeconds;
		Send(new LobbyOut
		{
			t = "hello",
			v = ProtocolVersion,
			fp = OnlineGuard.Fingerprint,
			key = OnlineIdentity.Key,
			name = OnlineIdentity.Name,
			icon = OnlineIdentity.Icon,
			bg = PlayerLooks.BackgroundId,
			blocks = PlayerLooks.BlockSchemeIndex
		});
		_ = ReceiveLoop(m_socket, m_cts.Token);
	}

	private async Task ReceiveLoop(ClientWebSocket socket, CancellationToken token)
	{
		byte[] buffer = new byte[8192];
		string reason = "Lost connection to the room list.";
		try
		{
			while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
			{
				using (MemoryStream message = new MemoryStream())
				{
					WebSocketReceiveResult result;
					do
					{
						result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
						if (result.MessageType == WebSocketMessageType.Close)
						{
							if (!string.IsNullOrEmpty(socket.CloseStatusDescription))
							{
								reason = "Disconnected from the room list (" + socket.CloseStatusDescription + ").";
							}
							m_closed.Enqueue(reason);
							return;
						}
						message.Write(buffer, 0, result.Count);
						if (message.Length > MaxIncomingBytes)
						{
							m_closed.Enqueue("The room list sent too much data.");
							return;
						}
					}
					while (!result.EndOfMessage);
					if (result.MessageType == WebSocketMessageType.Text)
					{
						m_inbox.Enqueue(Encoding.UTF8.GetString(message.ToArray()));
					}
				}
			}
		}
		catch (Exception ex)
		{
			if (!token.IsCancellationRequested)
			{
				Debug.LogWarning("[Online] Lobby receive failed: " + ex.Message);
			}
		}
		m_closed.Enqueue(reason);
	}

	public void Send(LobbyOut message)
	{
		SendRaw(JsonUtility.ToJson(message));
	}

	private async void SendRaw(string json)
	{
		ClientWebSocket socket = m_socket;
		if (socket == null || Status != State.Connected)
		{
			return;
		}
		byte[] bytes = Encoding.UTF8.GetBytes(json);
		await m_sendLock.WaitAsync();
		try
		{
			if (socket.State == WebSocketState.Open)
			{
				await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, endOfMessage: true, m_cts.Token);
			}
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[Online] Lobby send failed: " + ex.Message);
		}
		finally
		{
			m_sendLock.Release();
		}
	}

	private void Update()
	{
		while (m_inbox.TryDequeue(out string json))
		{
			LobbyIn message = null;
			try
			{
				message = JsonUtility.FromJson<LobbyIn>(json);
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[Online] Unreadable lobby message: " + ex.Message);
			}
			if (message != null && !string.IsNullOrEmpty(message.t))
			{
				MessageReceived?.Invoke(message);
			}
		}
		if (m_closed.TryDequeue(out string reason))
		{
			while (m_closed.TryDequeue(out string _))
			{
			}
			Shutdown(reason);
		}
		if (Status == State.Connected && Time.unscaledTime >= m_nextPing)
		{
			m_nextPing = Time.unscaledTime + PingSeconds;
			// Exactly this text: the server answers it without waking up.
			SendRaw("{\"t\":\"ping\"}");
		}
	}

	private void Shutdown(string reason)
	{
		bool wasOnline = Status != State.Offline;
		Status = State.Offline;
		try
		{
			m_cts?.Cancel();
		}
		catch (ObjectDisposedException)
		{
		}
		ClientWebSocket socket = m_socket;
		m_socket = null;
		if (socket != null)
		{
			try
			{
				if (socket.State == WebSocketState.Open)
				{
					_ = socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
				}
			}
			catch (Exception)
			{
			}
		}
		if (wasOnline || reason != null)
		{
			Disconnected?.Invoke(reason);
		}
	}

	public void Disconnect()
	{
		Shutdown(null);
	}

	/// <summary>On quit, drop the socket at once so a pending receive can't hold the process open.</summary>
	private void OnApplicationQuit()
	{
		try
		{
			m_cts?.Cancel();
			m_socket?.Abort();
			m_socket?.Dispose();
		}
		catch (Exception)
		{
		}
		m_socket = null;
		Status = State.Offline;
	}

	private void OnDestroy()
	{
		MessageReceived = null;
		Disconnected = null;
		Shutdown(null);
	}
}
