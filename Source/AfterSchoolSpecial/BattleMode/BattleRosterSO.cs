using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ---------------------------------------------------------------------------------------------
// Battle Mode roster.
//
// The Battle Mode character select is data driven. By default it shows every CharacterData in
// DataHolder (Assets/MonoBehaviour/DataHolder.asset), so adding a new character to the game the
// normal way (new CharacterType value + CharacterData asset + DataHolder entry) also adds them
// to Battle Mode, and the grid grows a new page by itself when the current one is full.
// ---------------------------------------------------------------------------------------------

[Serializable]
public class BattleRosterEntry
{
	public CharacterType Character;

	[Tooltip("Name shown on the select screen and used by the search box. Leave blank for the default name.")]
	public string DisplayName;

	[Tooltip("Extra words the search box should match, e.g. a nickname. Separate with spaces.")]
	public string SearchAliases;

	[Tooltip("Square icon for the grid tile. Leave empty to crop the character's portrait card.")]
	public Sprite GridIcon;

	[Tooltip("Big art for the side panels. Leave empty to use CharacterPortraitLeft/Right from CharacterData.")]
	public Sprite PanelArt;

	public bool OverrideTheme;

	public MusicTrackType Theme;

	[Tooltip("Hide this character from Battle Mode.")]
	public bool Hidden;
}

[CreateAssetMenu(fileName = "BattleRoster", menuName = "Battle Mode/Battle Roster", order = 20)]
public class BattleRosterSO : ScriptableObject
{
	[Tooltip("Also show every DataHolder character that is not listed below (after the listed ones).")]
	public bool IncludeEveryCharacterFromDataHolder = true;

	[Tooltip("Listed characters appear first, in this order.")]
	public List<BattleRosterEntry> Entries = new List<BattleRosterEntry>();

	public static BattleRosterSO LoadDefault()
	{
		return Resources.Load<BattleRosterSO>("BattleRoster");
	}
}

/// <summary>One selectable fighter, resolved from DataHolder plus optional roster overrides, or a custom character.</summary>
public class BattleFighter
{
	/// <summary>The game character (for a custom character: its preset).</summary>
	public CharacterType Type;

	/// <summary>Unique id: the CharacterType name, or "custom:&lt;folder&gt;".</summary>
	public string Key;

	public string Name;

	public string SearchText;

	public CharacterData Data;

	public Sprite GridIcon;

	public bool GridIconIsSquare;

	public Sprite PanelLeft;

	public Sprite PanelRight;

	public bool HasThemeOverride;

	public MusicTrackType ThemeOverride;

	public CharacterPlayStyle PlayStyle;

	/// <summary>Set for characters loaded from a CustomCharacters folder.</summary>
	public CustomCharacter Custom;

	public bool IsCustom => Custom != null;

	public List<string> SelectLines = new List<string>();

	public List<string> WinLines = new List<string>();

	public List<string> LoseLines = new List<string>();

	private VoiceBoxSO m_runtimeVoiceBox;

	public MusicTrackType GetTheme()
	{
		if (HasThemeOverride)
		{
			return ThemeOverride;
		}
		if (AudioManager.Instance != null)
		{
			return AudioManager.Instance.GetTrackForCharacter(Type);
		}
		return MusicTrackType.NicoleTheme;
	}

	/// <summary>The custom theme file, once it has loaded (null for game characters).</summary>
	public AudioClip ThemeClip => IsCustom ? CustomCharacterLibrary.GetClip(Custom.ThemePath) : null;

	/// <summary>Plays this fighter's theme (a custom file if there is one, otherwise the game track).</summary>
	public void PlayTheme(bool fromGameplay = false)
	{
		if (AudioManager.Instance == null)
		{
			return;
		}
		AudioClip clip = ThemeClip;
		if (clip != null)
		{
			AudioManager.Instance.PlayCustomSong(clip, fromGameplay);
		}
		else
		{
			AudioManager.Instance.ChangeSong(GetTheme(), isFromDialogue: false, isFromGameplay: fromGameplay);
		}
	}

	/// <summary>
	/// Voice clips for one event. Events: "chain2".."chain8", "select", "win", "lose".
	/// Custom clips first; falls back to the preset's voice box.
	/// </summary>
	public List<AudioClip> GetVoiceClips(string key)
	{
		if (IsCustom)
		{
			List<AudioClip> own = CustomCharacterLibrary.GetClips(Custom.VoicePaths.TryGetValue(key, out List<string> paths) ? paths : null);
			if (own.Count > 0 || !Custom.Def.voice.usePresetVoices)
			{
				return own;
			}
			if (!key.StartsWith("chain"))
			{
				// No Picked / Win / Lose lines: use the character's own chain shouts before the preset's.
				int lo = (key == "select") ? 2 : 5;
				int hi = (key == "select") ? 4 : 8;
				for (int m = lo; m <= hi; m++)
				{
					if (Custom.VoicePaths.TryGetValue("chain" + m, out List<string> cp))
					{
						own.AddRange(CustomCharacterLibrary.GetClips(cp));
					}
				}
				if (own.Count > 0)
				{
					return own;
				}
			}
		}
		List<AudioClip> result = new List<AudioClip>();
		if (Data == null || Data.VoiceBoxSO == null || Data.VoiceBoxSO.groups == null)
		{
			return result;
		}
		if (key.StartsWith("chain") && int.TryParse(key.Substring(5), out int multiplier))
		{
			VoiceBoxSO.VoiceLineGroup group = Data.VoiceBoxSO.groups.Find(g => g != null && g.multiplier == multiplier);
			if (group?.clips != null)
			{
				result.AddRange(group.clips.FindAll(c => c != null));
			}
			return result;
		}
		// select / win / lose: the game has no such groups, so use the chain shouts.
		int min = (key == "select") ? 2 : 5;
		int max = (key == "select") ? 4 : 8;
		foreach (VoiceBoxSO.VoiceLineGroup g in Data.VoiceBoxSO.groups)
		{
			if (g?.clips != null && g.multiplier >= min && g.multiplier <= max)
			{
				result.AddRange(g.clips.FindAll(c => c != null));
			}
		}
		return result;
	}

	public AudioClip GetRandomVoiceLine()
	{
		return Pick(GetVoiceClips("select"));
	}

	/// <summary>Voice line for the results screen.</summary>
	public AudioClip GetBigVoiceLine(bool won = true)
	{
		return Pick(GetVoiceClips(won ? "win" : "lose")) ?? Pick(GetVoiceClips("chain8")) ?? GetRandomVoiceLine();
	}

	/// <summary>The voice box used in a match: the preset's, with custom clips swapped in per chain size.</summary>
	public VoiceBoxSO GetMatchVoiceBox()
	{
		if (!IsCustom)
		{
			return Data != null ? Data.VoiceBoxSO : null;
		}
		if (m_runtimeVoiceBox == null)
		{
			m_runtimeVoiceBox = ScriptableObject.CreateInstance<VoiceBoxSO>();
			m_runtimeVoiceBox.name = Name + " VoiceBox";
		}
		m_runtimeVoiceBox.groups.Clear();
		for (int m = 2; m <= 8; m++)
		{
			m_runtimeVoiceBox.groups.Add(new VoiceBoxSO.VoiceLineGroup { multiplier = m, clips = GetVoiceClips("chain" + m) });
		}
		return m_runtimeVoiceBox;
	}

	public string GetLine(string key)
	{
		List<string> list = (key == "win") ? WinLines : ((key == "lose") ? LoseLines : SelectLines);
		if (list == null || list.Count == 0)
		{
			return null;
		}
		return list[UnityEngine.Random.Range(0, list.Count)];
	}

	private static AudioClip Pick(List<AudioClip> clips)
	{
		if (clips == null || clips.Count == 0)
		{
			return null;
		}
		return clips[UnityEngine.Random.Range(0, clips.Count)];
	}
}

public static class BattleRoster
{
	private static readonly Dictionary<CharacterType, string> s_defaultNames = new Dictionary<CharacterType, string>
	{
		{ CharacterType.CoachColby, "Coach Colby" },
		{ CharacterType.Dad, "Jecka's Dad" },
		{ CharacterType.GamerBrother, "Gamer Bro" },
		{ CharacterType.Jeffery, "Jeffrey" },
		{ CharacterType.Principal, "Principal Lynn" },
		{ CharacterType.Puzzler, "The Puzzler" },
		{ CharacterType.DarkJefferey, "Dark Jeffrey" },
		{ CharacterType.NicoleAndJecka, "Nicole & Jecka" }
	};

	public static List<BattleFighter> Build(DataHolder holder, BattleRosterSO roster)
	{
		List<BattleFighter> result = new List<BattleFighter>();
		HashSet<CharacterType> used = new HashSet<CharacterType>();
		if (holder == null)
		{
			Debug.LogError("[BattleMode] No DataHolder assigned, the roster is empty.");
			return result;
		}
		if (roster != null && roster.Entries != null)
		{
			foreach (BattleRosterEntry entry in roster.Entries)
			{
				if (entry == null || used.Contains(entry.Character))
				{
					continue;
				}
				used.Add(entry.Character);
				if (entry.Hidden || entry.Character == CharacterType.None)
				{
					continue;
				}
				CharacterData data = Find(holder, entry.Character);
				if (data == null)
				{
					Debug.LogWarning($"[BattleMode] Roster lists {entry.Character} but DataHolder has no CharacterData for it, skipping.");
					continue;
				}
				result.Add(Create(data, entry));
			}
		}
		if (roster == null || roster.IncludeEveryCharacterFromDataHolder)
		{
			foreach (CharacterData data in holder.AllCharacterData)
			{
				if (data == null || data.Type == CharacterType.None || used.Contains(data.Type))
				{
					continue;
				}
				used.Add(data.Type);
				result.Add(Create(data, null));
			}
		}
		// Custom characters (CustomCharacters/<folder>/character.json) come after the game's cast.
		foreach (CustomCharacter custom in CustomCharacterLibrary.LoadAll())
		{
			BattleFighter fighter = CreateCustom(holder, custom);
			if (fighter != null)
			{
				result.Add(fighter);
			}
		}
		return result;
	}

	private static BattleFighter CreateCustom(DataHolder holder, CustomCharacter custom)
	{
		CharacterData data = Find(holder, custom.Preset);
		if (data == null)
		{
			Debug.LogWarning($"[CustomCharacters] {custom.Id}: preset {custom.Preset} is not in DataHolder, skipping.");
			return null;
		}
		BattleFighter fighter = Create(data, null);
		CustomCharacterDef def = custom.Def;
		fighter.Custom = custom;
		fighter.Key = "custom:" + custom.Id;
		fighter.Name = def.name.Trim();
		fighter.PanelLeft = custom.PortraitLeft ?? fighter.PanelLeft;
		fighter.PanelRight = custom.PortraitRight ?? fighter.PanelRight;
		if (custom.Icon != null)
		{
			fighter.GridIcon = custom.Icon;
			fighter.GridIconIsSquare = true;
		}
		else if (custom.PortraitRight != null)
		{
			fighter.GridIcon = custom.PortraitRight;
			fighter.GridIconIsSquare = false;
		}
		if (!string.IsNullOrWhiteSpace(def.theme.gameTrack) && Enum.TryParse(def.theme.gameTrack.Trim(), ignoreCase: true, out MusicTrackType track))
		{
			fighter.HasThemeOverride = true;
			fighter.ThemeOverride = track;
		}
		if (!def.playStyle.usePreset)
		{
			fighter.PlayStyle = new CharacterPlayStyle(Mathf.Clamp(def.playStyle.pace, 0, 50), Mathf.Clamp(def.playStyle.cpuSkill, -10, 10), Mathf.Clamp(def.playStyle.graceFrames, 0, 30));
		}
		CustomDialogue d = def.dialogue;
		List<string> general = (d.lines != null && d.lines.Count > 0) ? d.lines : fighter.SelectLines;
		fighter.SelectLines = NonEmpty(d.select) ?? general;
		fighter.WinLines = NonEmpty(d.win) ?? general;
		fighter.LoseLines = NonEmpty(d.lose) ?? general;
		fighter.SearchText = (fighter.Name + " " + custom.Id + " custom " + (def.searchAliases ?? "")).ToLowerInvariant();
		return fighter;
	}

	private static List<string> NonEmpty(List<string> list)
	{
		if (list == null)
		{
			return null;
		}
		List<string> clean = list.FindAll(s => !string.IsNullOrWhiteSpace(s));
		return clean.Count > 0 ? clean : null;
	}

	public static CharacterData Find(DataHolder holder, CharacterType type)
	{
		if (holder == null)
		{
			return null;
		}
		foreach (CharacterData data in holder.AllCharacterData)
		{
			if (data != null && data.Type == type)
			{
				return data;
			}
		}
		return null;
	}

	private static BattleFighter Create(CharacterData data, BattleRosterEntry entry)
	{
		BattleFighter fighter = new BattleFighter();
		fighter.Type = data.Type;
		fighter.Data = data;
		fighter.Name = (entry != null && !string.IsNullOrWhiteSpace(entry.DisplayName)) ? entry.DisplayName.Trim() : DefaultName(data.Type);
		Sprite fallback = FirstNonNull(data.CharacterPortraitRight, data.CharacterPortraitLeft, data.CharacterSplashSprite);
		fighter.PanelLeft = FirstNonNull(entry?.PanelArt, data.CharacterPortraitLeft, fallback);
		fighter.PanelRight = FirstNonNull(entry?.PanelArt, data.CharacterPortraitRight, fallback);
		if (entry != null && entry.GridIcon != null)
		{
			fighter.GridIcon = entry.GridIcon;
			fighter.GridIconIsSquare = true;
		}
		else
		{
			fighter.GridIcon = fallback;
			fighter.GridIconIsSquare = false;
		}
		if (entry != null && entry.OverrideTheme)
		{
			fighter.HasThemeOverride = true;
			fighter.ThemeOverride = entry.Theme;
		}
		fighter.Key = data.Type.ToString();
		fighter.PlayStyle = CharacterPresets.PlayStyle(data.Type);
		List<string> lines = CharacterPresets.Lines(data.Type);
		fighter.SelectLines = lines;
		fighter.WinLines = lines;
		fighter.LoseLines = lines;
		fighter.SearchText = (fighter.Name + " " + data.Type.ToString() + " " + SplitCamelCase(data.Type.ToString()) + " " + (entry?.SearchAliases ?? string.Empty)).ToLowerInvariant();
		return fighter;
	}

	private static Sprite FirstNonNull(params Sprite[] sprites)
	{
		foreach (Sprite sprite in sprites)
		{
			if (sprite != null)
			{
				return sprite;
			}
		}
		return null;
	}

	public static string DefaultName(CharacterType type)
	{
		if (s_defaultNames.TryGetValue(type, out string name))
		{
			return name;
		}
		return SplitCamelCase(type.ToString());
	}

	private static string SplitCamelCase(string value)
	{
		StringBuilder sb = new StringBuilder();
		for (int i = 0; i < value.Length; i++)
		{
			if (i > 0 && char.IsUpper(value[i]) && !char.IsUpper(value[i - 1]))
			{
				sb.Append(' ');
			}
			sb.Append(value[i]);
		}
		return sb.ToString();
	}
}
