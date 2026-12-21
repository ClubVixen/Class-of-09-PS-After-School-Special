using System;
using System.Collections.Generic;

// ---------------------------------------------------------------------------------------------
// Custom character file format (character.json), one folder per character:
//
//   CustomCharacters/<Folder>/character.json
//   CustomCharacters/<Folder>/*.png|*.jpg       images (named in "images", or found by name)
//   CustomCharacters/<Folder>/*.ogg|*.wav|*.mp3 theme and voice clips
//
// Every field is optional except "name" and "preset". Anything left empty falls back to the
// preset character (an existing game character), so a folder with just a JSON file and one
// portrait is already a playable fighter. Written and read with UnityEngine.JsonUtility.
// ---------------------------------------------------------------------------------------------

[Serializable]
public class CustomCharacterDef
{
	public int formatVersion = 1;

	/// <summary>Display name (select screen, search, results).</summary>
	public string name = "New Fighter";

	/// <summary>
	/// The game character this one is built on (a CharacterType name such as "Nicole". Anything not set below is copied from it: portraits, pod art, voice lines,
	/// theme, dialogue and play style.
	/// </summary>
	public string preset = "Nicole";

	/// <summary>Extra words the Battle search box should match, separated by spaces.</summary>
	public string searchAliases = "";

	public CustomImages images = new CustomImages();

	/// <summary>Pod frame tint as "#RRGGBB". Empty = the preset's colour.</summary>
	public string podColor = "";

	public CustomTheme theme = new CustomTheme();

	public CustomVoices voice = new CustomVoices();

	public CustomDialogue dialogue = new CustomDialogue();

	public CustomPlayStyle playStyle = new CustomPlayStyle();

	/// <summary>Leave the folder in place but keep the character out of Battle mode.</summary>
	public bool hidden;
}

/// <summary>
/// Image file names (relative to the character folder, or absolute paths). Empty slots are
/// searched for by name in the folder (see CustomCharacterLibrary.ImageSlots), then fall back
/// to the mirrored other side, then to the preset character.
/// </summary>
[Serializable]
public class CustomImages
{
	/// <summary>Big portrait card facing right, shown when on the left (Player 1). Game size 596x806 (like Nicole_left.png).</summary>
	public string portraitLeft = "";

	/// <summary>Big portrait card facing left, shown on the right (CPU). Game size 596x806 (like Nicole_right.png).</summary>
	public string portraitRight = "";

	/// <summary>Art inside Player 1's pod during a match. Game size 520x1014 (like Nicole_left_pod.png).</summary>
	public string podLeft = "";

	/// <summary>Art inside the CPU's pod during a match. Game size 520x1014 (like Nicole_right_pod.png).</summary>
	public string podRight = "";

	/// <summary>Square grid icon on the select screen. Game size 170x170 (like mini_Nicole.png).</summary>
	public string icon = "";

	/// <summary>Stage background when this character is the CPU. 1920x1080 (like Nicole_BG.png).</summary>
	public string stage = "";

	/// <summary>Shown on the results screen when this character loses. 1920x1080 (like Lose_Nicole.png).</summary>
	public string lose = "";

	/// <summary>Splash art (like Splash_Nicole.png). Shown in the character creator.</summary>
	public string splash = "";

	/// <summary>Full-body title art (like "Title Nicole.png"). Shown in the character creator.</summary>
	public string title = "";
}

[Serializable]
public class CustomTheme
{
	/// <summary>Music file in the folder (.ogg, .wav or .mp3). Played looping during matches.</summary>
	public string file = "";

	/// <summary>
	/// Or a game track by name (a MusicTrackType, e.g. "KylarTheme"). Empty = the preset's theme.
	/// Ignored when "file" is set and loads.
	/// </summary>
	public string gameTrack = "";
}

/// <summary>
/// Voice clips by event. Each list holds file names in the folder. The game plays a voice line
/// for each chain: chain2 for a x2 chain up to chain8 (x8 and longer chains pick from 5-8).
/// "select" plays when the character is picked, "win" / "lose" on the results screen.
/// Files in voice/chain2/, voice/select/ ... sub-folders are picked up too.
/// </summary>
[Serializable]
public class CustomVoices
{
	/// <summary>Use the preset's clips for any event that has no clips of its own.</summary>
	public bool usePresetVoices = true;

	public List<string> chain2 = new List<string>();

	public List<string> chain3 = new List<string>();

	public List<string> chain4 = new List<string>();

	public List<string> chain5 = new List<string>();

	public List<string> chain6 = new List<string>();

	public List<string> chain7 = new List<string>();

	public List<string> chain8 = new List<string>();

	public List<string> select = new List<string>();

	public List<string> win = new List<string>();

	public List<string> lose = new List<string>();

	public List<string> GetList(string key)
	{
		switch (key)
		{
		case "chain2": return chain2;
		case "chain3": return chain3;
		case "chain4": return chain4;
		case "chain5": return chain5;
		case "chain6": return chain6;
		case "chain7": return chain7;
		case "chain8": return chain8;
		case "select": return select;
		case "win": return win;
		case "lose": return lose;
		default: return null;
		}
	}

	public static readonly string[] Keys = new string[10] { "chain2", "chain3", "chain4", "chain5", "chain6", "chain7", "chain8", "select", "win", "lose" };
}

/// <summary>
/// Text lines. Battle mode shows a "select" line when the fighter is locked in and a "win" or
/// "lose" line on the results screen. Empty lists use "lines", then the preset's story lines.
/// </summary>
[Serializable]
public class CustomDialogue
{
	public List<string> select = new List<string>();

	public List<string> win = new List<string>();

	public List<string> lose = new List<string>();

	/// <summary>General lines, used when a list above is empty.</summary>
	public List<string> lines = new List<string>();
}

/// <summary>
/// How the character plays in Battle mode. See CharacterPresets for where the presets' values
/// come from (the story campaigns' level data).
/// </summary>
[Serializable]
public class CustomPlayStyle
{
	/// <summary>Copy the preset's play style and ignore the numbers below.</summary>
	public bool usePreset = true;

	/// <summary>
	/// Minimum stack rise speed for this character's own pod (1-50, 0 = just the difficulty's
	/// speed). Story values: Nicole 1, Jecka 7, Ari 13, Emily 14, Nicole &amp; Jecka 15, Kelly 37.
	/// </summary>
	public int pace;

	/// <summary>Added to the CPU difficulty level when this character is the CPU (-10 to +10).</summary>
	public int cpuSkill;

	/// <summary>
	/// Frames a full column can hang at the top before you lose (0 = difficulty default,
	/// Easy 11, Normal 8, Hard+ 5). Higher is more forgiving.
	/// </summary>
	public int graceFrames;
}
