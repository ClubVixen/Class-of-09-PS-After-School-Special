using UnityEngine;

/// <summary>
/// Window size and display mode, saved in PlayerPrefs and applied when the game starts.
/// The game's camera already letterboxes to 16:9 (CameraResolution), so any size works.
/// </summary>
public static class DisplaySettings
{
	public static readonly Vector2Int[] Sizes = new Vector2Int[]
	{
		new Vector2Int(1280, 720),
		new Vector2Int(1366, 768),
		new Vector2Int(1600, 900),
		new Vector2Int(1920, 1080),
		new Vector2Int(2560, 1440),
		new Vector2Int(3840, 2160)
	};

	public static readonly string[] ModeNames = new string[] { "WINDOWED", "BORDERLESS", "FULLSCREEN" };

	private const string WidthPref = "DisplayWidth";

	private const string HeightPref = "DisplayHeight";

	private const string ModePref = "DisplayMode";

	/// <summary>Index into <see cref="Sizes"/> of the saved size (or the closest one to the current window).</summary>
	public static int SavedSizeIndex
	{
		get
		{
			int w = PlayerPrefs.GetInt(WidthPref, Screen.width);
			int best = 0;
			for (int i = 0; i < Sizes.Length; i++)
			{
				if (Mathf.Abs(Sizes[i].x - w) < Mathf.Abs(Sizes[best].x - w))
				{
					best = i;
				}
			}
			return best;
		}
	}

	/// <summary>0 windowed, 1 borderless fullscreen, 2 exclusive fullscreen.</summary>
	public static int SavedMode
	{
		get
		{
			if (PlayerPrefs.HasKey(ModePref))
			{
				return Mathf.Clamp(PlayerPrefs.GetInt(ModePref), 0, 2);
			}
			return Screen.fullScreenMode == FullScreenMode.Windowed ? 0 : (Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen ? 2 : 1);
		}
	}

	/// <summary>Sizes that fit this monitor (always at least 1280x720).</summary>
	public static bool Fits(int index)
	{
		Resolution native = Screen.currentResolution;
		return index == 0 || (Sizes[index].x <= native.width && Sizes[index].y <= native.height);
	}

	public static void Apply(int sizeIndex, int mode)
	{
		sizeIndex = Mathf.Clamp(sizeIndex, 0, Sizes.Length - 1);
		mode = Mathf.Clamp(mode, 0, 2);
		Vector2Int size = Sizes[sizeIndex];
		FullScreenMode fsMode = mode == 0 ? FullScreenMode.Windowed : (mode == 1 ? FullScreenMode.FullScreenWindow : FullScreenMode.ExclusiveFullScreen);
		if (mode == 1)
		{
			// Borderless always covers the whole monitor; the size is what the game renders at.
			Resolution native = Screen.currentResolution;
			size = new Vector2Int(native.width, native.height);
		}
		Screen.SetResolution(size.x, size.y, fsMode);
		PlayerPrefs.SetInt(WidthPref, Sizes[sizeIndex].x);
		PlayerPrefs.SetInt(HeightPref, Sizes[sizeIndex].y);
		PlayerPrefs.SetInt(ModePref, mode);
		// Keep the game's own Fullscreen toggle (Options > Video) in step.
		PlayerPrefs.SetInt("Fullscreen", mode == 0 ? 0 : 1);
		PlayerPrefs.Save();
	}

	public static string SizeLabel(int index)
	{
		Vector2Int s = Sizes[Mathf.Clamp(index, 0, Sizes.Length - 1)];
		return s.x + " x " + s.y;
	}

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
	private static void ApplySavedOnStartup()
	{
		if (Application.isEditor || !PlayerPrefs.HasKey(ModePref))
		{
			return;
		}
		Apply(SavedSizeIndex, SavedMode);
	}
}
