using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Lobby music: the song on the online room list and room screens. "Default" leaves the game's
/// own menu music; any other choice is one of the game's themes. Saved on this PC.
/// </summary>
public static class OnlineMusic
{
	private const string Pref = "OnlineLobbyMusic";

	private static List<MusicTrackType> s_tracks;

	/// <summary>Every theme except silence and the loss jingle.</summary>
	public static List<MusicTrackType> Tracks
	{
		get
		{
			if (s_tracks == null)
			{
				s_tracks = new List<MusicTrackType>();
				foreach (MusicTrackType t in System.Enum.GetValues(typeof(MusicTrackType)))
				{
					if (t != MusicTrackType.NoMusic && t != MusicTrackType.LossMusic)
					{
						s_tracks.Add(t);
					}
				}
			}
			return s_tracks;
		}
	}

	/// <summary>-1 = default, otherwise an index into <see cref="Tracks"/>.</summary>
	public static int Choice
	{
		get
		{
			return Mathf.Clamp(PlayerPrefs.GetInt(Pref, -1), -1, Tracks.Count - 1);
		}
		set
		{
			PlayerPrefs.SetInt(Pref, Mathf.Clamp(value, -1, Tracks.Count - 1));
			PlayerPrefs.Save();
		}
	}

	public static void Step(int delta)
	{
		int count = Tracks.Count + 1;
		Choice = ((Choice + 1 + delta) % count + count) % count - 1;
		Play(force: true);
	}

	/// <summary>Plays the chosen lobby song (does nothing on "Default" unless forced back to the menu theme).</summary>
	public static void Play(bool force = false)
	{
		AudioManager audio = AudioManager.Instance;
		if (audio == null)
		{
			return;
		}
		int c = Choice;
		if (c >= 0)
		{
			audio.ChangeSong(Tracks[c]);
		}
		else if (force)
		{
			audio.ChangeSong(MusicTrackType.MainMenuTheme);
		}
	}

	public static string Label
	{
		get
		{
			int c = Choice;
			return c < 0 ? "DEFAULT" : Name(Tracks[c]).ToUpperInvariant();
		}
	}

	private static string Name(MusicTrackType t)
	{
		switch (t)
		{
		case MusicTrackType.DarkJeffereyTheme:
			return "Dark Jeffrey";
		case MusicTrackType.GamerBrotherTheme:
			return "Gamer Bro";
		case MusicTrackType.JeckaDadTheme:
			return "Jecka's Dad";
		case MusicTrackType.PuzzlersTheme:
			return "The Puzzler";
		case MusicTrackType.OptionsMenuTheme:
			return "Options Menu";
		}
		string raw = t.ToString();
		if (raw.EndsWith("Theme"))
		{
			raw = raw.Substring(0, raw.Length - 5);
		}
		StringBuilder sb = new StringBuilder();
		for (int i = 0; i < raw.Length; i++)
		{
			if (i > 0 && char.IsUpper(raw[i]) && !char.IsUpper(raw[i - 1]))
			{
				sb.Append(' ');
			}
			sb.Append(raw[i]);
		}
		return sb.ToString();
	}
}
