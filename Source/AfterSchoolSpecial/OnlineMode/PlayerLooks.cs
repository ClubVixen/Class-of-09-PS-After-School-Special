using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Profile looks, picked on the PROFILE screen (Options > PROFILE, or EDIT PROFILE online):
///
/// - Icon: the character select icons (Resources/ProfileLooks), then any PNGs dropped into a
///   Resources/ProfileIcons folder. Ids are lower-case names ("nicole", "gold-ship").
/// - Play background: Default, or one of the game's stage pictures (Resources/ProfileLooks).
/// - Block colors: one of six color schemes. Block types (gameplay) never change; only the
///   pictures of a board's blocks are recolored copies, made once per scheme.
///
/// Everyone sees them: the lobby server passes each player's looks to the others in their room
/// ("looks" messages). Each board shows its owner's block colors, and a match is played on the
/// host's background. In the CPU room and Battle mode your board and background are yours and
/// the CPU boards are classic.
/// </summary>
public static class PlayerLooks
{
	public const string BackgroundPref = "LooksBackgroundId";

	public const string BlockSchemePref = "LooksBlockScheme";

	/// <summary>One player's looks, as the lobby passes them around.</summary>
	public class Look
	{
		public string Icon = "";

		public string Bg = "";

		public int Blocks;
	}

	public class Entry
	{
		public string Id;

		public string Label;

		public Sprite Sprite;
	}

	/// <summary>Raised when this player's looks are saved (so a lobby connection can pass them on).</summary>
	public static event Action Changed;

	public static Look Mine => new Look { Icon = OnlineIdentity.Icon, Bg = BackgroundId, Blocks = BlockSchemeIndex };

	/// <summary>Looks of the room's host and other player (from the lobby), for online matches.</summary>
	public static Look RoomHost;

	public static Look RoomPlayer;

	public static void Save(string icon, string bg, int blocks)
	{
		PlayerPrefs.SetString(BackgroundPref, bg ?? "");
		PlayerPrefs.SetInt(BlockSchemePref, Mathf.Clamp(blocks, 0, Schemes.Length - 1));
		PlayerPrefs.Save();
		OnlineIdentity.Icon = icon ?? "";
		s_podSchemes.Clear();
		Changed?.Invoke();
	}

	/// <summary>A "looks" message from the lobby: another player's looks in this room.</summary>
	public static void OnLooksMessage(LobbyIn msg)
	{
		Look look = new Look { Icon = msg.icon ?? "", Bg = msg.bg ?? "", Blocks = Mathf.Clamp(msg.blocks, 0, Schemes.Length - 1) };
		if (msg.role == "host")
		{
			RoomHost = look;
		}
		else if (msg.role == "player")
		{
			RoomPlayer = look;
		}
		s_podSchemes.Clear();
	}

	/// <summary>A new room (or none): forget the other players' looks.</summary>
	public static void ClearRoom()
	{
		RoomHost = null;
		RoomPlayer = null;
		s_podSchemes.Clear();
	}

	// ------------------------------------------------------------------ built-in lists

	private static List<Entry> s_icons;

	private static List<Entry> s_backgrounds;

	private static ProfileLooksSO LoadSet()
	{
		return Resources.Load<ProfileLooksSO>("ProfileLooks");
	}

	/// <summary>Turns an asset name into an id the lobby accepts (a-z, 0-9 and -).</summary>
	public static string MakeId(string name)
	{
		System.Text.StringBuilder sb = new System.Text.StringBuilder();
		foreach (char raw in (name ?? "").Trim().ToLowerInvariant())
		{
			char c = raw == '_' || raw == ' ' ? '-' : raw;
			if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || (c == '-' && sb.Length > 0 && sb[sb.Length - 1] != '-'))
			{
				sb.Append(c);
			}
		}
		string id = sb.ToString().Trim('-');
		return id.Length > 32 ? id.Substring(0, 32) : id;
	}

	private static string Title(string id)
	{
		return id.Replace('-', ' ').ToUpperInvariant();
	}

	/// <summary>Character select icons first, then the PNGs in Resources/ProfileIcons.</summary>
	public static List<Entry> Icons
	{
		get
		{
			if (s_icons == null)
			{
				s_icons = new List<Entry>();
				HashSet<string> used = new HashSet<string>();
				ProfileLooksSO set = LoadSet();
				if (set != null)
				{
					foreach (Sprite sp in set.Icons)
					{
						if (sp == null)
						{
							continue;
						}
						string id = MakeId(sp.name.Replace("mini_", "").Replace("_0", ""));
						if (id.Length > 0 && used.Add(id))
						{
							s_icons.Add(new Entry { Id = id, Label = Title(id), Sprite = sp });
						}
					}
				}
				List<Texture2D> extra = new List<Texture2D>(Resources.LoadAll<Texture2D>("ProfileIcons"));
				extra.Sort((x, y) => string.CompareOrdinal(x.name, y.name));
				foreach (Texture2D tex in extra)
				{
					string id = MakeId(tex.name);
					if (id.Length == 0 || !used.Add(id))
					{
						continue;
					}
					tex.filterMode = FilterMode.Point;
					Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
					sp.name = tex.name;
					s_icons.Add(new Entry { Id = id, Label = Title(id), Sprite = sp });
				}
			}
			return s_icons;
		}
	}

	/// <summary>Index 0 is DEFAULT (no sprite: the game picks, as before).</summary>
	public static List<Entry> Backgrounds
	{
		get
		{
			if (s_backgrounds == null)
			{
				s_backgrounds = new List<Entry> { new Entry { Id = "", Label = "DEFAULT", Sprite = null } };
				ProfileLooksSO set = LoadSet();
				if (set != null)
				{
					foreach (Sprite sp in set.Backgrounds)
					{
						if (sp == null)
						{
							continue;
						}
						string id = MakeId(sp.name);
						string label = sp.name.Replace("_BG", "").Replace("_", " ");
						// "JefferyDark" -> "JEFFERY DARK"
						System.Text.StringBuilder sb = new System.Text.StringBuilder();
						for (int i = 0; i < label.Length; i++)
						{
							if (i > 0 && char.IsUpper(label[i]) && char.IsLower(label[i - 1]))
							{
								sb.Append(' ');
							}
							sb.Append(label[i]);
						}
						s_backgrounds.Add(new Entry { Id = id, Label = sb.ToString().ToUpperInvariant(), Sprite = sp });
					}
				}
			}
			return s_backgrounds;
		}
	}

	public static int IndexOf(List<Entry> list, string id)
	{
		for (int i = 0; i < list.Count; i++)
		{
			if (list[i].Id == (id ?? ""))
			{
				return i;
			}
		}
		return -1;
	}

	public static Entry FindIcon(string id)
	{
		int i = string.IsNullOrEmpty(id) ? -1 : IndexOf(Icons, id);
		return i >= 0 ? Icons[i] : null;
	}

	public static Entry FindBackground(string id)
	{
		int i = string.IsNullOrEmpty(id) ? -1 : IndexOf(Backgrounds, id);
		return i > 0 ? Backgrounds[i] : null;
	}

	public static string BackgroundId => PlayerPrefs.GetString(BackgroundPref, "");

	public static int BlockSchemeIndex => Mathf.Clamp(PlayerPrefs.GetInt(BlockSchemePref, 0), 0, Schemes.Length - 1);

	// ------------------------------------------------------------------ icon views

	/// <summary>A framed, rounded icon. Returns the picture inside; pass it to <see cref="SetIcon"/>.</summary>
	public static Image IconView(string name, Transform parent, Vector2 pos, float size)
	{
		Image frame = BattleUI.Image(name, parent, pos, new Vector2(size, size), BattleUI.RoundedRect(16), new Color(0.05f, 0.04f, 0.14f, 1f), sliced: true);
		frame.raycastTarget = false;
		RectTransform mask = BattleUI.Stretch("Mask", frame.transform, 3f);
		mask.gameObject.AddComponent<RectMask2D>();
		Image art = BattleUI.Image("Art", mask, Vector2.zero, new Vector2(size, size), null, Color.white);
		art.raycastTarget = false;
		art.preserveAspect = true;
		Image ring = BattleUI.Image("Ring", frame.transform, Vector2.zero, new Vector2(size, size), BattleUI.RoundedRing(16, 4), BattleUI.Lilac, sliced: true);
		ring.raycastTarget = false;
		SetIcon(art, "");
		return art;
	}

	/// <summary>Shows an icon by id (an unknown or empty id shows a plain placeholder).</summary>
	public static void SetIcon(Image art, string id)
	{
		Entry e = FindIcon(id);
		SetIconSprite(art, e != null ? e.Sprite : null);
	}

	/// <summary>Shows any picture in an icon view: tall pictures (portraits) show their top part.</summary>
	public static void SetIconSprite(Image art, Sprite sprite)
	{
		if (art == null)
		{
			return;
		}
		RectTransform rt = art.rectTransform;
		RectTransform box = (RectTransform)rt.parent;
		float size = Mathf.Max(8f, box.rect.width > 1f ? box.rect.width : ((RectTransform)box.parent).sizeDelta.x - 6f);
		if (sprite == null)
		{
			art.sprite = BattleUI.Circle();
			art.color = new Color(BattleUI.Lilac.r, BattleUI.Lilac.g, BattleUI.Lilac.b, 0.35f);
			rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
			rt.anchoredPosition = Vector2.zero;
			rt.sizeDelta = new Vector2(size * 0.6f, size * 0.6f);
			return;
		}
		art.sprite = sprite;
		art.color = Color.white;
		float aspect = sprite.rect.height / Mathf.Max(1f, sprite.rect.width);
		if (aspect > 1.25f)
		{
			rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
			rt.anchoredPosition = new Vector2(0f, size * 0.04f);
			rt.sizeDelta = new Vector2(size * 1.15f, size * 1.15f * aspect);
		}
		else
		{
			rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
			rt.anchoredPosition = Vector2.zero;
			rt.sizeDelta = new Vector2(size, size);
		}
	}

	// ------------------------------------------------------------------ block colors

	/// <summary>One color scheme: target hue (0-1) for Teal, Green, Purple, Orange, Yellow, plus saturation and brightness.</summary>
	public class BlockScheme
	{
		public string Name;

		public float[] Hues;

		public float Saturation = 1f;

		public float Brightness = 1f;

		/// <summary>Colors for the little swatches on the PROFILE screen.</summary>
		public Color[] Swatches;
	}

	public static readonly BlockScheme[] Schemes = new BlockScheme[]
	{
		Scheme("CLASSIC", null, 1f, 1f, 180, 120, 280, 30, 55),
		Scheme("CANDY", new float[] { 330, 150, 275, 18, 55 }, 0.7f, 1.08f),
		Scheme("NEON", new float[] { 185, 115, 290, 12, 58 }, 1.35f, 1.1f),
		Scheme("OCEAN", new float[] { 200, 165, 245, 345, 48 }, 1f, 1f),
		Scheme("SUNSET", new float[] { 275, 330, 0, 25, 52 }, 1.1f, 1f),
		Scheme("HIGH CONTRAST", new float[] { 215, 145, 300, 8, 56 }, 1.25f, 1f),
	};

	private static BlockScheme Scheme(string name, float[] degrees, float sat, float val, params float[] classicSwatchDegrees)
	{
		float[] shown = degrees ?? classicSwatchDegrees;
		BlockScheme s = new BlockScheme { Name = name, Saturation = sat, Brightness = val, Swatches = new Color[shown.Length] };
		if (degrees != null)
		{
			s.Hues = new float[degrees.Length];
			for (int i = 0; i < degrees.Length; i++)
			{
				s.Hues[i] = degrees[i] / 360f;
			}
		}
		for (int i = 0; i < shown.Length; i++)
		{
			s.Swatches[i] = Color.HSVToRGB(shown[i] / 360f, Mathf.Clamp01(0.75f * sat), Mathf.Clamp01(0.95f * val));
		}
		return s;
	}

	private static readonly Dictionary<PodManager, int> s_podSchemes = new Dictionary<PodManager, int>();

	private static readonly Dictionary<string, TypeSection> s_tables = new Dictionary<string, TypeSection>();

	private static readonly Dictionary<string, Sprite> s_recolored = new Dictionary<string, Sprite>();

	private static readonly Dictionary<Texture2D, Color32[]> s_pixels = new Dictionary<Texture2D, Color32[]>();

	private static bool s_failed;

	/// <summary>
	/// Called by SpriteDataSO.GetSprite for every block picture: the table for the block's color
	/// in its board owner's scheme (the original table for Classic, Ghost, or anything unexpected).
	/// </summary>
	public static TypeSection TableFor(SpriteDataSO data, SquareComponent sqr)
	{
		TypeSection original = data.GetSpriteTable(sqr.Type);
		int type = (int)sqr.Type;
		if (s_failed || type < 0 || type > 4 || sqr.MyPodManager == null)
		{
			return original;
		}
		int scheme = PodScheme(sqr.MyPodManager);
		if (scheme <= 0)
		{
			return original;
		}
		return Table(data, type, scheme) ?? original;
	}

	/// <summary>Whose colors a board shows.</summary>
	public static int PodScheme(PodManager pod)
	{
		if (pod == null)
		{
			return 0;
		}
		if (s_podSchemes.TryGetValue(pod, out int cached))
		{
			return cached;
		}
		int seatBlocks = SeatBlocksOf(pod);
		Look owner = seatBlocks >= 0 ? null : OwnerOf(pod);
		int scheme = seatBlocks >= 0 ? Mathf.Clamp(seatBlocks, 0, Schemes.Length - 1) : (owner != null ? Mathf.Clamp(owner.Blocks, 0, Schemes.Length - 1) : 0);
		s_podSchemes[pod] = scheme;
		return scheme;
	}

	/// <summary>
	/// Online matches: the block colors the board's seated player sent to the host (-1 = none
	/// yet, use the lobby's looks). Works the same for players, spectators and a referee host.
	/// </summary>
	private static int SeatBlocksOf(PodManager pod)
	{
		GameManager gm = GameManager.Instance;
		NetworkServerReciever net = NetworkServerReciever.Instance;
		if (gm == null || gm.DefinedGameMode != GameModeType.Online || BattleModeManager.IsBattleMatch || net == null || !net.IsSpawned)
		{
			return -1;
		}
		bool seat0 = pod.ISPLAYER1 == OnlineGuard.LeftIsSeat0;
		return seat0 ? net.Seat0Blocks.Value : net.Seat1Blocks.Value;
	}

	/// <summary>The looks of whoever a board belongs to (null = a CPU or unknown: classic).</summary>
	private static Look OwnerOf(PodManager pod)
	{
		GameManager gm = GameManager.Instance;
		if (gm != null && gm.DefinedGameMode == GameModeType.Online && !BattleModeManager.IsBattleMatch)
		{
			NetworkServerReciever net = NetworkServerReciever.Instance;
			if (OnlineGuard.LocalIsSpectator)
			{
				// A spectator's left board is the host's.
				return pod.ISPLAYER1 ? RoomHost : RoomPlayer;
			}
			if (pod.ISPLAYER1)
			{
				return Mine;
			}
			return net != null && net.IsHost ? RoomPlayer : RoomHost;
		}
		if (CpuRoom.Active)
		{
			return pod.ISPLAYER1 && !CpuRoom.HostWatching ? Mine : null;
		}
		if (pod.IsControlledByCPU || !pod.ISPLAYER1)
		{
			return null;
		}
		return Mine;
	}

	/// <summary>The match background: the host's in online matches, otherwise this player's.</summary>
	public static string MatchBackgroundId()
	{
		GameManager gm = GameManager.Instance;
		if (gm != null && gm.DefinedGameMode == GameModeType.Online && !BattleModeManager.IsBattleMatch)
		{
			NetworkServerReciever net = NetworkServerReciever.Instance;
			if (net != null && net.IsHost && !OnlineGuard.LocalIsSpectator)
			{
				return BackgroundId;
			}
			return RoomHost != null ? RoomHost.Bg : "";
		}
		return BackgroundId;
	}

	private static TypeSection Table(SpriteDataSO data, int type, int scheme)
	{
		string key = data.GetInstanceID() + ":" + type + ":" + scheme;
		if (s_tables.TryGetValue(key, out TypeSection done))
		{
			return done;
		}
		TypeSection result = null;
		try
		{
			TypeSection o = data.GetSpriteTable((BlockType)type);
			float mean = MeanHue(o.LandSprites);
			if (mean >= 0f)
			{
				BlockScheme s = Schemes[scheme];
				string k = scheme + ":" + type + ":";
				result = new TypeSection
				{
					LandSprites = RecolorAll(o.LandSprites, k, mean, s.Hues[type], s),
					DanceSprites = RecolorAll(o.DanceSprites, k, mean, s.Hues[type], s),
					DestroySprites = RecolorAll(o.DestroySprites, k, mean, s.Hues[type], s),
					FrozenSprite = Recolor(o.FrozenSprite, k, mean, s.Hues[type], s),
					DestroyedSprite = Recolor(o.DestroyedSprite, k, mean, s.Hues[type], s)
				};
			}
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[Looks] Block colors couldn't be made, using the classic ones: " + ex.Message);
			s_failed = true;
			result = null;
		}
		s_tables[key] = result;
		return result;
	}

	/// <summary>Makes the recolored pictures before the countdown ends, so play never stutters.</summary>
	private static void Prewarm()
	{
		HashSet<int> schemes = new HashSet<int>();
		foreach (PodManager pod in UnityEngine.Object.FindObjectsByType<PodManager>(FindObjectsSortMode.None))
		{
			int s = PodScheme(pod);
			if (s > 0)
			{
				schemes.Add(s);
			}
		}
		if (schemes.Count == 0)
		{
			return;
		}
		foreach (SpriteDataSO data in Resources.FindObjectsOfTypeAll<SpriteDataSO>())
		{
			foreach (int s in schemes)
			{
				for (int t = 0; t < 5; t++)
				{
					Table(data, t, s);
				}
			}
		}
	}

	private static Sprite[] RecolorAll(Sprite[] sprites, string key, float mean, float target, BlockScheme s)
	{
		if (sprites == null)
		{
			return null;
		}
		Sprite[] result = new Sprite[sprites.Length];
		for (int i = 0; i < sprites.Length; i++)
		{
			result[i] = Recolor(sprites[i], key, mean, target, s);
		}
		return result;
	}

	/// <summary>Average hue of the colored pixels of a block's resting picture (-1 if none).</summary>
	private static float MeanHue(Sprite[] land)
	{
		if (land == null || land.Length == 0)
		{
			return -1f;
		}
		Sprite sprite = land[Mathf.Min(3, land.Length - 1)];
		if (!TryGetPixels(sprite, out Color32[] px, out int _, out int _))
		{
			return -1f;
		}
		float x = 0f;
		float y = 0f;
		foreach (Color32 c in px)
		{
			if (c.a < 128)
			{
				continue;
			}
			Color.RGBToHSV(c, out float h, out float sat, out float v);
			if (sat < 0.35f || v < 0.3f)
			{
				continue;
			}
			x += Mathf.Cos(h * Mathf.PI * 2f) * sat;
			y += Mathf.Sin(h * Mathf.PI * 2f) * sat;
		}
		if (Mathf.Abs(x) + Mathf.Abs(y) < 0.001f)
		{
			return -1f;
		}
		float mean = Mathf.Atan2(y, x) / (Mathf.PI * 2f);
		return mean < 0f ? mean + 1f : mean;
	}

	private static Sprite Recolor(Sprite sprite, string key, float mean, float target, BlockScheme s)
	{
		if (sprite == null)
		{
			return null;
		}
		string id = key + sprite.GetInstanceID();
		if (s_recolored.TryGetValue(id, out Sprite done) && done != null)
		{
			return done;
		}
		if (!TryGetPixels(sprite, out Color32[] px, out int w, out int hgt))
		{
			return sprite;
		}
		Color32[] outPx = new Color32[px.Length];
		for (int i = 0; i < px.Length; i++)
		{
			Color32 c = px[i];
			if (c.a == 0)
			{
				outPx[i] = c;
				continue;
			}
			Color.RGBToHSV(c, out float h, out float sat, out float v);
			if (sat < 0.12f)
			{
				outPx[i] = c;
				continue;
			}
			float nh = target + (h - mean);
			nh -= Mathf.Floor(nh);
			Color n = Color.HSVToRGB(nh, Mathf.Clamp01(sat * s.Saturation), Mathf.Clamp01(v * s.Brightness));
			outPx[i] = new Color32((byte)Mathf.RoundToInt(n.r * 255f), (byte)Mathf.RoundToInt(n.g * 255f), (byte)Mathf.RoundToInt(n.b * 255f), c.a);
		}
		Texture2D tex = new Texture2D(w, hgt, TextureFormat.RGBA32, mipChain: false);
		tex.filterMode = sprite.texture.filterMode;
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.SetPixels32(outPx);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		Vector2 pivotPx = sprite.pivot - (sprite.packed ? sprite.textureRectOffset : Vector2.zero);
		Sprite made = Sprite.Create(tex, new Rect(0f, 0f, w, hgt), new Vector2(pivotPx.x / w, pivotPx.y / hgt), sprite.pixelsPerUnit, 0u, SpriteMeshType.FullRect, sprite.border);
		made.name = sprite.name + " (" + key + ")";
		s_recolored[id] = made;
		return made;
	}

	/// <summary>The pixels of one sprite (works for textures that aren't marked readable).</summary>
	private static bool TryGetPixels(Sprite sprite, out Color32[] pixels, out int w, out int h)
	{
		pixels = null;
		w = h = 0;
		if (sprite == null || sprite.texture == null)
		{
			return false;
		}
		if (sprite.packed && sprite.packingRotation != SpritePackingRotation.None)
		{
			return false;
		}
		Rect r = sprite.packed ? sprite.textureRect : sprite.rect;
		Texture2D src = sprite.texture;
		Color32[] all = TexturePixels(src);
		if (all == null)
		{
			return false;
		}
		int x0 = Mathf.RoundToInt(r.x);
		int y0 = Mathf.RoundToInt(r.y);
		w = Mathf.RoundToInt(r.width);
		h = Mathf.RoundToInt(r.height);
		if (w <= 0 || h <= 0 || x0 < 0 || y0 < 0 || x0 + w > src.width || y0 + h > src.height)
		{
			return false;
		}
		pixels = new Color32[w * h];
		for (int y = 0; y < h; y++)
		{
			Array.Copy(all, (y0 + y) * src.width + x0, pixels, y * w, w);
		}
		return true;
	}

	private static Color32[] TexturePixels(Texture2D src)
	{
		if (s_pixels.TryGetValue(src, out Color32[] cached))
		{
			return cached;
		}
		Color32[] px = null;
		if (src.isReadable)
		{
			px = src.GetPixels32();
		}
		else
		{
			RenderTexture rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
			RenderTexture previous = RenderTexture.active;
			Graphics.Blit(src, rt);
			RenderTexture.active = rt;
			Texture2D copy = new Texture2D(src.width, src.height, TextureFormat.RGBA32, mipChain: false);
			copy.ReadPixels(new Rect(0f, 0f, src.width, src.height), 0, 0);
			copy.Apply();
			RenderTexture.active = previous;
			RenderTexture.ReleaseTemporary(rt);
			px = copy.GetPixels32();
			UnityEngine.Object.Destroy(copy);
		}
		s_pixels[src] = px;
		return px;
	}

	// ------------------------------------------------------------------ scenes

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
	private static void Init()
	{
		SceneManager.sceneLoaded -= OnSceneLoaded;
		SceneManager.sceneLoaded += OnSceneLoaded;
	}

	private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
	{
		s_podSchemes.Clear();
		if (UnityEngine.Object.FindAnyObjectByType<PodManager>() == null)
		{
			return;
		}
		GameObject runner = new GameObject("PlayerLooksRunner");
		runner.AddComponent<Runner>().StartCoroutine(MatchStart(runner));
	}

	/// <summary>True for versus matches: online, local 2P, Battle mode and the CPU room (not the story).</summary>
	private static bool IsVersusMatch()
	{
		if (BattleModeManager.IsBattleMatch)
		{
			return true;
		}
		GameManager gm = GameManager.Instance;
		return gm != null && (gm.DefinedGameMode == GameModeType.Online || gm.DefinedGameMode == GameModeType.LocalMp);
	}

	private static IEnumerator MatchStart(GameObject runner)
	{
		// The pods are set up (CPU or player) during the first frame; who owns which board is known after it.
		yield return null;
		s_podSchemes.Clear();
		Prewarm();
		// The scene (BackgroundChanger) and Battle mode set their own picture in the first moments;
		// keep the chosen one on top of theirs for two seconds.
		GameObject bg = GameObject.Find("BG");
		SpriteRenderer sr = bg != null ? bg.GetComponent<SpriteRenderer>() : null;
		Entry chosen = IsVersusMatch() ? FindBackground(MatchBackgroundId()) : null;
		if (sr == null || chosen == null || chosen.Sprite == null)
		{
			UnityEngine.Object.Destroy(runner);
			yield break;
		}
		Vector3 baseScale = sr.transform.localScale;
		Vector2 baseSize = sr.sprite != null ? (Vector2)sr.sprite.bounds.size : Vector2.zero;
		float until = Time.unscaledTime + 2f;
		while (Time.unscaledTime < until && sr != null)
		{
			if (sr.sprite != chosen.Sprite)
			{
				if (sr.sprite != null)
				{
					baseSize = sr.sprite.bounds.size;
				}
				sr.sprite = chosen.Sprite;
				Vector2 size = chosen.Sprite.bounds.size;
				if (baseSize.x > 0f && size.x > 0f && size.y > 0f)
				{
					// Cover the same area as the picture it replaces.
					float f = Mathf.Max(baseSize.x / size.x, baseSize.y / size.y);
					sr.transform.localScale = new Vector3(baseScale.x * f, baseScale.y * f, baseScale.z);
				}
			}
			yield return null;
		}
		UnityEngine.Object.Destroy(runner);
	}

	private class Runner : MonoBehaviour
	{
	}
}
