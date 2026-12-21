using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>A custom character loaded from its folder, with its images decoded.</summary>
public class CustomCharacter
{
	public CustomCharacterDef Def;

	/// <summary>Absolute path of the character's folder.</summary>
	public string Folder;

	/// <summary>Folder name, used as the character's id ("custom:Loona").</summary>
	public string Id;

	public CharacterType Preset;

	public Sprite PortraitLeft;

	public Sprite PortraitRight;

	public Texture2D PodLeft;

	public Texture2D PodRight;

	public Sprite Icon;

	public Texture2D Stage;

	public Sprite Lose;

	public Sprite Splash;

	public Sprite Title;

	public Color? PodColor;

	/// <summary>Absolute path of the theme file, or null.</summary>
	public string ThemePath;

	/// <summary>Absolute voice file paths by event key (chain2..chain8, select, win, lose).</summary>
	public Dictionary<string, List<string>> VoicePaths = new Dictionary<string, List<string>>();

	/// <summary>Which image slots came from the folder (true) rather than the preset.</summary>
	public HashSet<string> FoundImages = new HashSet<string>();

	public IEnumerable<string> AllAudioPaths()
	{
		if (!string.IsNullOrEmpty(ThemePath))
		{
			yield return ThemePath;
		}
		foreach (List<string> list in VoicePaths.Values)
		{
			foreach (string p in list)
			{
				yield return p;
			}
		}
	}
}

/// <summary>
/// Finds, loads and saves custom characters. Folders are read from (first match wins):
///  1. &lt;game folder&gt;/CustomCharacters  (next to the .exe; in the editor, next to Assets) - the creator saves here
///  2. StreamingAssets/CustomCharacters   (shipped with a build)
///  3. Application.persistentDataPath/CustomCharacters
/// Each sub-folder with a character.json is one character.
/// </summary>
public static class CustomCharacterLibrary
{
	public const string JsonName = "character.json";

	public const string FolderName = "CustomCharacters";

	public static readonly string[] ImageExtensions = new string[3] { ".png", ".jpg", ".jpeg" };

	public static readonly string[] AudioExtensions = new string[3] { ".ogg", ".wav", ".mp3" };

	/// <summary>Image slots in the order the creator lists them, with a label and the game's size.</summary>
	public static readonly string[][] ImageSlots = new string[9][]
	{
		new string[3] { "portraitRight", "Portrait (CPU side)", "596x806, like Nicole_right.png" },
		new string[3] { "portraitLeft", "Portrait (Player side)", "596x806, like Nicole_left.png. Empty = same as the CPU side" },
		new string[3] { "podRight", "Pod art (CPU side)", "520x1014, like Nicole_right_pod.png" },
		new string[3] { "podLeft", "Pod art (Player side)", "520x1014, like Nicole_left_pod.png. Empty = mirrored CPU-side pod art" },
		new string[3] { "icon", "Grid icon", "square, 170x170, like mini_Nicole.png. Empty = cropped portrait" },
		new string[3] { "stage", "Stage background", "1920x1080, like Nicole_BG.png. Used when this character is the CPU" },
		new string[3] { "lose", "Lose screen", "1920x1080, like Lose_Nicole.png. Shown on the results when this character loses" },
		new string[3] { "splash", "Splash art", "like Splash_Nicole.png (creator preview only)" },
		new string[3] { "title", "Title art", "full body, like \"Title Nicole.png\" (creator preview only)" }
	};

	private static readonly Dictionary<string, (DateTime stamp, Texture2D tex)> s_textures = new Dictionary<string, (DateTime, Texture2D)>();

	private static readonly Dictionary<string, AudioClip> s_clips = new Dictionary<string, AudioClip>();

	private static readonly HashSet<string> s_failedClips = new HashSet<string>();

	// ----- Folders --------------------------------------------------------------------------

	/// <summary>The folder the creator writes to. Created on first use.</summary>
	public static string UserFolder
	{
		get
		{
			string steam = Environment.GetEnvironmentVariable("SHOWDOWN_STEAM_ROOT");
			string path = !string.IsNullOrEmpty(steam) && Path.IsPathRooted(steam) && Directory.Exists(steam)
				? Path.Combine(steam, FolderName)
				: Path.GetFullPath(Path.Combine(Application.dataPath, "..", FolderName));
			try
			{
				Directory.CreateDirectory(path);
				return path;
			}
			catch (Exception)
			{
				string fallback = Path.Combine(Application.persistentDataPath, FolderName);
				Directory.CreateDirectory(fallback);
				return fallback;
			}
		}
	}

	public static List<string> SearchFolders()
	{
		List<string> result = new List<string>();
		foreach (string candidate in new string[]
		{
			UserFolder,
			Path.Combine(Application.dataPath, "..", FolderName),
			Path.Combine(Application.streamingAssetsPath, FolderName),
			Path.Combine(Application.persistentDataPath, FolderName)
		})
		{
			string full = Path.GetFullPath(candidate);
			if (Directory.Exists(full) && !result.Any(r => string.Equals(r, full, StringComparison.OrdinalIgnoreCase)))
			{
				result.Add(full);
			}
		}
		return result;
	}

	/// <summary>Every character folder (one with a character.json), skipping duplicates by folder name.</summary>
	public static List<string> CharacterFolders()
	{
		List<string> result = new List<string>();
		HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string root in SearchFolders())
		{
			string[] dirs;
			try
			{
				dirs = Directory.GetDirectories(root);
			}
			catch (Exception)
			{
				continue;
			}
			Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
			foreach (string dir in dirs)
			{
				string id = Path.GetFileName(dir);
				if (id.StartsWith("_") || id.StartsWith(".") || !File.Exists(Path.Combine(dir, JsonName)) || !ids.Add(id))
				{
					continue;
				}
				result.Add(dir);
			}
		}
		return result;
	}

	// ----- Loading --------------------------------------------------------------------------

	public static List<CustomCharacter> LoadAll(bool includeHidden = false)
	{
		List<CustomCharacter> result = new List<CustomCharacter>();
		foreach (string folder in CharacterFolders())
		{
			CustomCharacter c = Load(folder);
			if (c != null && (includeHidden || !c.Def.hidden))
			{
				result.Add(c);
			}
		}
		return result;
	}

	public static CustomCharacterDef ReadDef(string folder)
	{
		string json = File.ReadAllText(Path.Combine(folder, JsonName));
		CustomCharacterDef def = new CustomCharacterDef();
		JsonUtility.FromJsonOverwrite(json, def);
		def.images = def.images ?? new CustomImages();
		def.theme = def.theme ?? new CustomTheme();
		def.voice = def.voice ?? new CustomVoices();
		def.dialogue = def.dialogue ?? new CustomDialogue();
		def.playStyle = def.playStyle ?? new CustomPlayStyle();
		return def;
	}

	public static CustomCharacter Load(string folder)
	{
		try
		{
			CustomCharacterDef def = ReadDef(folder);
			CustomCharacter c = new CustomCharacter
			{
				Def = def,
				Folder = folder,
				Id = Path.GetFileName(folder)
			};
			if (string.IsNullOrWhiteSpace(def.name))
			{
				def.name = c.Id;
			}
			if (!Enum.TryParse(def.preset, ignoreCase: true, out c.Preset) || c.Preset == CharacterType.None)
			{
				Debug.LogWarning($"[CustomCharacters] {c.Id}: unknown preset \"{def.preset}\", using Nicole.");
				c.Preset = CharacterType.Nicole;
			}
			LoadImages(c);
			if (!string.IsNullOrWhiteSpace(def.podColor) && ColorUtility.TryParseHtmlString(def.podColor.Trim(), out Color color))
			{
				c.PodColor = color;
			}
			c.ThemePath = ResolveExisting(folder, def.theme.file) ?? FindTheme(folder);
			foreach (string key in CustomVoices.Keys)
			{
				c.VoicePaths[key] = VoiceFiles(folder, def.voice, key);
			}
			return c;
		}
		catch (Exception e)
		{
			Debug.LogError($"[CustomCharacters] Could not load {folder}: {e.Message}");
			return null;
		}
	}

	private static void LoadImages(CustomCharacter c)
	{
		string f = c.Folder;
		CustomImages im = c.Def.images;
		string right = Img(c, "portraitRight", im.portraitRight);
		string left = Img(c, "portraitLeft", im.portraitLeft);
		// Portrait cards usually have the name painted on them, so a missing side reuses the other
		// side as it is (mirroring would flip the lettering). Pod art has no text and is mirrored.
		c.PortraitRight = UiSprite(LoadTexture(right ?? left, flip: false));
		c.PortraitLeft = UiSprite(LoadTexture(left ?? right, flip: false));
		string podR = Img(c, "podRight", im.podRight);
		string podL = Img(c, "podLeft", im.podLeft);
		c.PodRight = LoadTexture(podR ?? podL, flip: podR == null);
		c.PodLeft = LoadTexture(podL ?? podR, flip: podL == null);
		c.Icon = UiSprite(LoadTexture(Img(c, "icon", im.icon), flip: false));
		c.Stage = LoadTexture(Img(c, "stage", im.stage), flip: false);
		c.Lose = UiSprite(LoadTexture(Img(c, "lose", im.lose), flip: false));
		c.Splash = UiSprite(LoadTexture(Img(c, "splash", im.splash), flip: false));
		c.Title = UiSprite(LoadTexture(Img(c, "title", im.title), flip: false));
	}

	private static string Img(CustomCharacter c, string slot, string named)
	{
		string path = ResolveExisting(c.Folder, named) ?? FindImage(c.Folder, slot, c.Def.name);
		if (path != null)
		{
			c.FoundImages.Add(slot);
		}
		return path;
	}

	/// <summary>
	/// Finds an image for a slot by the game's own file naming, so a folder of files named like
	/// the game's textures (Loona_right.png, Loona_right_pod.png, mini_Loona.png, Loona_BG.png,
	/// Lose_Loona.png, Splash_Loona.png, Title Loona.png) works without listing them in the JSON.
	/// </summary>
	public static string FindImage(string folder, string slot, string characterName = null)
	{
		if (!Directory.Exists(folder))
		{
			return null;
		}
		string best = null;
		int bestScore = 0;
		foreach (string file in Directory.GetFiles(folder).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
		{
			if (!ImageExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
			{
				continue;
			}
			(string s, int score) = ScoreImageName(Path.GetFileNameWithoutExtension(file), characterName ?? Path.GetFileName(folder));
			if (s == slot && score > bestScore)
			{
				best = file;
				bestScore = score;
			}
		}
		return best;
	}

	public static string SlotOfName(string n)
	{
		return ScoreImageName(n, null).slot;
	}

	private static string Norm(string n)
	{
		return (n ?? "").ToLowerInvariant().Replace(' ', '_').Replace('-', '_').Replace('.', '_');
	}

	/// <summary>
	/// Which image slot a file name is for, and how sure (higher wins when several files fit).
	/// 3 = the game's own naming (Loona_right_pod, mini_Loona, Lose_Loona, Splash_Loona, "Title Loona", Loona_BG),
	/// 2 = plain words (portrait_left, icon, background ...), 1 = loose fits (thumbnail, a pod with no side, "Loona.png").
	/// </summary>
	public static (string slot, int score) ScoreImageName(string stem, string characterName)
	{
		string n = Norm(stem);
		string[] tok = n.Split(new char[1] { '_' }, StringSplitOptions.RemoveEmptyEntries);
		bool Has(params string[] words) => words.Any(w => tok.Contains(w));
		bool left = Has("left", "l", "player", "p1");
		bool right = Has("right", "r", "cpu", "p2");
		if (n.Contains("story") || tok.FirstOrDefault() == "level")
		{
			return (null, 0); // story mode art (NicoleStory.png, level_nicole.png): not used in Battle
		}
		if (n.Contains("pod"))
		{
			if (left) return ("podLeft", 3);
			if (right) return ("podRight", 3);
			return ("podRight", n.Contains("&") ? 0 : 1); // Kelly_pod.png; "Nicole&Jecka_pod" is a duo pod
		}
		if (Has("mini", "icon", "avatar")) return ("icon", 3);
		if (Has("thumbnail", "thumb", "grid")) return ("icon", 1);
		if (Has("lose", "loss", "defeat", "lost")) return ("lose", 3);
		if (Has("splash")) return ("splash", 3);
		if (Has("title", "fullbody", "body")) return ("title", 3);
		if (Has("bg", "background", "stage", "backdrop")) return ("stage", 3);
		if (left) return ("portraitLeft", Has("portrait", "card") ? 2 : 3);
		if (right) return ("portraitRight", Has("portrait", "card") ? 2 : 3);
		if (Has("portrait", "card")) return ("portraitRight", 2);
		if (!string.IsNullOrEmpty(characterName) && n == Norm(characterName)) return ("portraitRight", 1); // Kelly.png
		return (null, 0);
	}

	/// <summary>Theme music by name: theme.ogg, "PS Loona Theme.mp3", Loona_music.ogg, bgm.wav ...</summary>
	public static string FindTheme(string folder)
	{
		if (!Directory.Exists(folder))
		{
			return null;
		}
		string best = null;
		int bestScore = 0;
		foreach (string file in Directory.GetFiles(folder).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
		{
			if (!AudioExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
			{
				continue;
			}
			string n = Norm(Path.GetFileNameWithoutExtension(file));
			string[] tok = n.Split(new char[1] { '_' }, StringSplitOptions.RemoveEmptyEntries);
			int score = (n == "theme") ? 4 : (tok.Contains("theme") ? 3 : (tok.Any(t => t == "music" || t == "bgm" || t == "song" || t == "ost" || t == "track") ? 2 : 0));
			if (score > bestScore && VoiceKeyOfName(n) == null)
			{
				best = file;
				bestScore = score;
			}
		}
		return best;
	}

	/// <summary>Voice event a sound file is for by name (Loona_3x_A, chain3_b, Loona_select, Loona_win_2 ...), or null.</summary>
	public static string VoiceKeyOfName(string stem)
	{
		string n = Norm(stem);
		string[] tok = n.Split(new char[1] { '_' }, StringSplitOptions.RemoveEmptyEntries);
		foreach (string t in tok)
		{
			if (t.Length == 2 && t[1] == 'x' && t[0] >= '2' && t[0] <= '9')
			{
				return "chain" + (char)Math.Min(t[0], '8');
			}
			if (t.StartsWith("chain") && t.Length == 6 && t[5] >= '2' && t[5] <= '9')
			{
				return "chain" + (char)Math.Min(t[5], '8');
			}
		}
		if (tok.Contains("theme") || tok.Contains("music") || tok.Contains("bgm") || tok.Contains("ambience"))
		{
			return null;
		}
		if (tok.Any(t => t == "select" || t == "selected" || t == "pick" || t == "picked" || t == "intro")) return "select";
		if (tok.Any(t => t == "win" || t == "wins" || t == "won" || t == "victory")) return "win";
		if (tok.Any(t => t == "lose" || t == "loss" || t == "lost" || t == "defeat")) return "lose";
		return null;
	}

	/// <summary>Every file in the folder and what it is used for (for the creator and the README).</summary>
	public static List<(string file, string use)> DescribeFolder(string folder, string characterName)
	{
		List<(string, string)> list = new List<(string, string)>();
		if (!Directory.Exists(folder))
		{
			return list;
		}
		Dictionary<string, string> chosen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (string[] slot in ImageSlots)
		{
			string f = FindImage(folder, slot[0], characterName);
			if (f != null)
			{
				chosen[f] = slot[1];
			}
		}
		string theme = FindTheme(folder);
		if (theme != null)
		{
			chosen[theme] = "Theme music";
		}
		foreach (string file in Directory.GetFiles(folder).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
		{
			string ext = Path.GetExtension(file).ToLowerInvariant();
			string stem = Path.GetFileNameWithoutExtension(file);
			string use;
			if (chosen.TryGetValue(file, out string c)) use = c;
			else if (Path.GetFileName(file).Equals("character.json", StringComparison.OrdinalIgnoreCase)) use = "settings";
			else if (AudioExtensions.Contains(ext)) use = (VoiceKeyOfName(stem) is string k) ? ("voice: " + k) : "not used";
			else if (ImageExtensions.Contains(ext))
			{
				(string slot, int score) = ScoreImageName(stem, characterName);
				string n = Norm(stem);
				use = (n.Contains("story") || n.StartsWith("level")) ? "not used (story mode art)" : ((slot != null && score > 0) ? "not used (another file won that slot)" : (n.Contains("&") ? "not used (duo pod art)" : "not used"));
			}
			else use = "not used";
			list.Add((Path.GetFileName(file), use));
		}
		return list;
	}

	private static List<string> VoiceFiles(string folder, CustomVoices voice, string key)
	{
		List<string> result = new List<string>();
		List<string> named = voice.GetList(key);
		if (named != null)
		{
			foreach (string n in named)
			{
				string p = ResolveExisting(folder, n);
				if (p != null && !result.Contains(p))
				{
					result.Add(p);
				}
				else if (p == null && !string.IsNullOrWhiteSpace(n))
				{
					Debug.LogWarning($"[CustomCharacters] {Path.GetFileName(folder)}: voice file not found: {n}");
				}
			}
		}
		// voice/<key>/*.ogg and <key>_*.ogg in the folder are picked up as well.
		string sub = Path.Combine(folder, "voice", key);
		if (Directory.Exists(sub))
		{
			foreach (string file in Directory.GetFiles(sub).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
			{
				if (AudioExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()) && !result.Contains(file))
				{
					result.Add(file);
				}
			}
		}
		// The game's own naming works too: Loona_3x_A.ogg, Loona_3x_B.ogg ... are x3 lines.
		foreach (string file in Directory.GetFiles(folder).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
		{
			string stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
			bool byKey = stem == key || stem.StartsWith(key + "_") || stem.StartsWith(key + " ");
			bool byGameName = VoiceKeyOfName(stem) == key;
			if (AudioExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()) && (byKey || byGameName) && !result.Contains(file))
			{
				result.Add(file);
			}
		}
		// One entry per file, however its path was written.
		return result.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
	}

	public static string ResolveExisting(string folder, string relOrAbs)
	{
		if (string.IsNullOrWhiteSpace(relOrAbs))
		{
			return null;
		}
		string p = relOrAbs.Trim().Trim('"');
		string full = Path.IsPathRooted(p) ? p : Path.Combine(folder, p);
		if (File.Exists(full))
		{
			return Path.GetFullPath(full);
		}
		// "Loona_right.jpg" in the JSON but the file is Loona_right.png: use it.
		string ext = Path.GetExtension(full).ToLowerInvariant();
		string[] family = ImageExtensions.Contains(ext) ? ImageExtensions : (AudioExtensions.Contains(ext) ? AudioExtensions : null);
		if (family != null)
		{
			foreach (string e in family)
			{
				string alt = Path.ChangeExtension(full, e);
				if (File.Exists(alt))
				{
					return Path.GetFullPath(alt);
				}
			}
		}
		return null;
	}

	private static string FindByStem(string folder, string[] exts, string stem)
	{
		foreach (string ext in exts)
		{
			string p = Path.Combine(folder, stem + ext);
			if (File.Exists(p))
			{
				return p;
			}
		}
		return null;
	}

	// ----- Images ---------------------------------------------------------------------------

	public static Texture2D LoadTexture(string path, bool flip)
	{
		if (string.IsNullOrEmpty(path) || !File.Exists(path))
		{
			return null;
		}
		string key = path + (flip ? "|flip" : "");
		DateTime stamp = File.GetLastWriteTimeUtc(path);
		if (s_textures.TryGetValue(key, out var cached) && cached.tex != null && cached.stamp == stamp)
		{
			return cached.tex;
		}
		Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
		if (!tex.LoadImage(File.ReadAllBytes(path)))
		{
			Debug.LogWarning("[CustomCharacters] Not a readable PNG/JPG: " + path);
			UnityEngine.Object.Destroy(tex);
			return null;
		}
		if (flip)
		{
			Color32[] px = tex.GetPixels32();
			int w = tex.width;
			int h = tex.height;
			Color32[] outPx = new Color32[px.Length];
			for (int y = 0; y < h; y++)
			{
				int row = y * w;
				for (int x = 0; x < w; x++)
				{
					outPx[row + x] = px[row + (w - 1 - x)];
				}
			}
			tex.SetPixels32(outPx);
			tex.Apply();
		}
		tex.name = Path.GetFileNameWithoutExtension(path) + (flip ? " (mirrored)" : "");
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;
		if (cached.tex != null)
		{
			UnityEngine.Object.Destroy(cached.tex);
		}
		s_textures[key] = (stamp, tex);
		return tex;
	}

	public static Sprite UiSprite(Texture2D tex)
	{
		if (tex == null)
		{
			return null;
		}
		Sprite s = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
		s.name = tex.name;
		return s;
	}

	/// <summary>
	/// A sprite from <paramref name="tex"/> that covers exactly the same world area as
	/// <paramref name="reference"/> (same size and pivot), centre-cropped to its aspect ratio.
	/// Used to swap pod art and stage backgrounds without moving anything.
	/// </summary>
	public static Sprite FitToReference(Texture2D tex, Sprite reference)
	{
		if (tex == null)
		{
			return null;
		}
		if (reference == null)
		{
			return UiSprite(tex);
		}
		float refAspect = reference.rect.width / Mathf.Max(1f, reference.rect.height);
		float texAspect = tex.width / (float)Mathf.Max(1, tex.height);
		Rect crop;
		if (texAspect > refAspect)
		{
			float w = tex.height * refAspect;
			crop = new Rect((tex.width - w) / 2f, 0f, w, tex.height);
		}
		else
		{
			float h = tex.width / refAspect;
			crop = new Rect(0f, (tex.height - h) / 2f, tex.width, h);
		}
		Vector2 pivot = new Vector2(reference.pivot.x / reference.rect.width, reference.pivot.y / reference.rect.height);
		float ppu = crop.width / Mathf.Max(0.0001f, reference.bounds.size.x);
		Sprite s = Sprite.Create(tex, crop, pivot, ppu);
		s.name = tex.name;
		return s;
	}

	// ----- Audio ----------------------------------------------------------------------------

	public static AudioClip GetClip(string path)
	{
		if (path != null && s_clips.TryGetValue(path, out AudioClip clip))
		{
			return clip;
		}
		return null;
	}

	public static List<AudioClip> GetClips(IEnumerable<string> paths)
	{
		List<AudioClip> result = new List<AudioClip>();
		if (paths == null)
		{
			return result;
		}
		foreach (string p in paths)
		{
			AudioClip c = GetClip(p);
			if (c != null)
			{
				result.Add(c);
			}
		}
		return result;
	}

	public static bool IsLoaded(string path)
	{
		return path != null && (s_clips.ContainsKey(path) || s_failedClips.Contains(path));
	}

	/// <summary>Loads audio files into the clip cache (skips ones already loaded).</summary>
	public static IEnumerator LoadClips(IEnumerable<string> paths)
	{
		foreach (string path in paths.Distinct().ToList())
		{
			if (IsLoaded(path) || !File.Exists(path))
			{
				continue;
			}
			AudioType type = AudioTypeOf(path);
			using (UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type))
			{
				((DownloadHandlerAudioClip)req.downloadHandler).streamAudio = false;
				yield return req.SendWebRequest();
				if (req.result != UnityWebRequest.Result.Success)
				{
					Debug.LogWarning($"[CustomCharacters] Could not load audio {path}: {req.error}");
					s_failedClips.Add(path);
					continue;
				}
				AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
				if (clip == null)
				{
					s_failedClips.Add(path);
					continue;
				}
				clip.name = Path.GetFileNameWithoutExtension(path);
				s_clips[path] = clip;
			}
		}
	}

	public static void ForgetClip(string path)
	{
		if (path == null)
		{
			return;
		}
		s_failedClips.Remove(path);
		if (s_clips.TryGetValue(path, out AudioClip clip))
		{
			s_clips.Remove(path);
		}
	}

	private static AudioType AudioTypeOf(string path)
	{
		switch (Path.GetExtension(path).ToLowerInvariant())
		{
		case ".wav": return AudioType.WAV;
		case ".mp3": return AudioType.MPEG;
		default: return AudioType.OGGVORBIS;
		}
	}

	// ----- Saving ---------------------------------------------------------------------------

	/// <summary>A folder name made from a display name.</summary>
	public static string SafeFolderName(string name)
	{
		string s = new string((name ?? "").Where(ch => char.IsLetterOrDigit(ch) || ch == ' ' || ch == '_' || ch == '-' || ch == '&').ToArray()).Trim();
		return string.IsNullOrEmpty(s) ? "Fighter" : s;
	}

	/// <summary>
	/// Writes character.json into <paramref name="folder"/> (created if needed). Any file named in
	/// the definition by an absolute path outside the folder is copied in first, and the
	/// definition then refers to the copy, so the folder is self-contained.
	/// </summary>
	public static void Save(CustomCharacterDef def, string folder)
	{
		Directory.CreateDirectory(folder);
		CustomImages im = def.images;
		im.portraitLeft = Import(folder, im.portraitLeft, "portrait_left");
		im.portraitRight = Import(folder, im.portraitRight, "portrait_right");
		im.podLeft = Import(folder, im.podLeft, "pod_left");
		im.podRight = Import(folder, im.podRight, "pod_right");
		im.icon = Import(folder, im.icon, "icon");
		im.stage = Import(folder, im.stage, "stage");
		im.lose = Import(folder, im.lose, "lose");
		im.splash = Import(folder, im.splash, "splash");
		im.title = Import(folder, im.title, "title");
		def.theme.file = Import(folder, def.theme.file, "theme");
		foreach (string key in CustomVoices.Keys)
		{
			List<string> list = def.voice.GetList(key);
			for (int i = 0; i < list.Count; i++)
			{
				list[i] = Import(folder, list[i], Path.Combine("voice", key, Path.GetFileNameWithoutExtension(list[i] ?? "clip")));
			}
			list.RemoveAll(string.IsNullOrWhiteSpace);
		}
		File.WriteAllText(Path.Combine(folder, JsonName), JsonUtility.ToJson(def, prettyPrint: true));
	}

	private static string Import(string folder, string value, string stem)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return "";
		}
		string v = value.Trim().Trim('"');
		if (!Path.IsPathRooted(v))
		{
			return v.Replace('\\', '/');
		}
		string full = Path.GetFullPath(v);
		string folderFull = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
		if (full.StartsWith(folderFull, StringComparison.OrdinalIgnoreCase))
		{
			return full.Substring(folderFull.Length).Replace('\\', '/');
		}
		if (!File.Exists(full))
		{
			Debug.LogWarning("[CustomCharacters] File not found, not copied: " + full);
			return v;
		}
		string rel = stem + Path.GetExtension(full).ToLowerInvariant();
		string dest = Path.Combine(folder, rel);
		Directory.CreateDirectory(Path.GetDirectoryName(dest));
		File.Copy(full, dest, overwrite: true);
		return rel.Replace('\\', '/');
	}

	/// <summary>
	/// "Deletes" a character by moving its folder into CustomCharacters/_deleted (with a time
	/// stamp), so it can be restored by moving it back.
	/// </summary>
	public static string MoveToTrash(string folder)
	{
		string trash = Path.Combine(Path.GetDirectoryName(folder), "_deleted");
		Directory.CreateDirectory(trash);
		string dest = Path.Combine(trash, Path.GetFileName(folder) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
		Directory.Move(folder, dest);
		return dest;
	}
}
