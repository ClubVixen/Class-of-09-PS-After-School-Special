using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// What carries over when online play goes back through the menus. The game's netcode always
/// ends a session by loading the Multiplayer menu; for rooms from the room list we go straight
/// back to the room list instead, and a host whose opponent left gets the same room listed again.
/// </summary>
public static class OnlineSession
{
	/// <summary>True while in a room from the room list: leaving returns to the list, not the menu.</summary>
	public static bool ReopenRoomList;

	/// <summary>Set when a host's opponent leaves: the room list hosts the same room again.</summary>
	public static bool AutoRehost;

	/// <summary>A line for the room list's status bar after coming back (e.g. "Your opponent left.").</summary>
	public static string PendingNotice;

	/// <summary>Set when this player pressed LEAVE ROOM (so it isn't reported as the room closing).</summary>
	public static bool LeavingOnPurpose;

	private static bool s_transportFailed;

	private static float s_lastAutoRehost = -100f;

	public static string HostTitle;

	public static string HostPassword;

	public static LobbyRules HostRules = new LobbyRules();

	/// <summary>Rules of the room this player is in (from the room list), for the best-of display.</summary>
	public static LobbyRules RoomRules = new LobbyRules();

	public static string RoomTitle = "";

	public static void RememberHost(string title, string password, LobbyRules rules)
	{
		HostTitle = title;
		HostPassword = password;
		HostRules = rules.Copy();
		RoomRules = rules.Copy();
		RoomTitle = title;
	}

	/// <summary>The other player left a listed room (host side): list the room again after the bounce.</summary>
	public static void OpponentLeft()
	{
		if (!ReopenRoomList || LeavingOnPurpose || s_transportFailed)
		{
			return;
		}
		// Never loop: if the room was relisted moments ago and dies again, stop and say so.
		if (Time.unscaledTime - s_lastAutoRehost < 30f)
		{
			AutoRehost = false;
			PendingNotice = "Your room closed again right away, so it wasn't relisted. Check your connection and host again.";
			return;
		}
		AutoRehost = !string.IsNullOrEmpty(HostTitle);
		PendingNotice = "Your opponent left. Your room is open again.";
	}

	/// <summary>The network itself failed (not the opponent leaving): don't relist the room.</summary>
	public static void TransportFailed()
	{
		s_transportFailed = true;
		AutoRehost = false;
		PendingNotice = "The connection failed, so you're back on the room list.";
	}

	/// <summary>Called when the room list relists a room by itself.</summary>
	public static void NoteAutoRehost()
	{
		s_lastAutoRehost = Time.unscaledTime;
	}

	/// <summary>Called when this player hosts or joins a room.</summary>
	public static void NoteNewRoom()
	{
		s_transportFailed = false;
		LeavingOnPurpose = false;
	}

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
	private static void Init()
	{
		SceneManager.sceneLoaded -= OnSceneLoaded;
		SceneManager.sceneLoaded += OnSceneLoaded;
	}

	private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
	{
		if (scene.buildIndex != (int)AllGameScenes.MultiplayerMenu || !ReopenRoomList)
		{
			return;
		}
		ReopenRoomList = false;
		LeavingOnPurpose = false;
		GameObject runner = new GameObject("ReopenRoomList");
		Object.DontDestroyOnLoad(runner);
		runner.AddComponent<Runner>().StartCoroutine(Reopen(runner));
	}

	private static IEnumerator Reopen(GameObject runner)
	{
		// Wait for the menu's own scene change to finish, then press Online for the player.
		float giveUp = Time.unscaledTime + 10f;
		while (Time.unscaledTime < giveUp && (SceneLoader.Instance == null || SceneLoader.Instance.IsLoading || GameManager.Instance == null))
		{
			yield return null;
		}
		yield return new WaitForSecondsRealtime(0.2f);
		if (GameManager.Instance != null && SceneLoader.Instance != null && !SceneLoader.Instance.IsLoading)
		{
			GameManager.Instance.PressOnlinePlay();
		}
		Object.Destroy(runner);
	}

	private class Runner : MonoBehaviour
	{
	}
}
