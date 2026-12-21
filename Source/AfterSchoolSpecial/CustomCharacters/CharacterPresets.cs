using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Play style numbers used in a Battle match (resolved from a preset or a custom character).</summary>
[Serializable]
public struct CharacterPlayStyle
{
	public int Pace;

	public int CpuSkill;

	public int GraceFrames;

	public CharacterPlayStyle(int pace, int cpuSkill, int graceFrames)
	{
		Pace = pace;
		CpuSkill = cpuSkill;
		GraceFrames = graceFrames;
	}

	public string Describe()
	{
		string pace = (Pace <= 1) ? "normal pace" : ((Pace >= 30) ? $"hyper pace ({Pace})" : $"fast pace ({Pace})");
		string skill = (CpuSkill == 0) ? "" : ((CpuSkill > 0) ? $", CPU +{CpuSkill}" : $", CPU {CpuSkill}");
		string grace = (GraceFrames > 0) ? $", grace {GraceFrames}" : "";
		return pace + skill + grace;
	}
}

/// <summary>
/// Per-character presets: play style and story dialogue lines, read from
/// Resources/CharacterPresets.json. That file is generated from the game's own data:
///  - pace: the starting rise speed (LevelDataSO.LevelSpeed) of the campaign the character
///    stars in. Nicole 1, Jecka 7, Ari 13, Emily 14, Nicole &amp; Jecka 15. 
///  - cpuSkill: how late in the campaigns the character shows up as an opponent (the CPU's
///    LevelDataSO.AiDifficultyLevel rises stage by stage), as an offset to the Battle CPU level.
///  - lines: what the character says in the story dialogue (AudioSegmentDataSO.WrittenDialogue).
/// The game code itself has no per-character abilities: cursor speed, swap and garbage rules
/// are the same for everyone.
/// </summary>
public static class CharacterPresets
{
	[Serializable]
	private class PresetFile
	{
		public List<PresetEntry> presets = new List<PresetEntry>();
	}

	[Serializable]
	public class PresetEntry
	{
		public string character;

		public int pace;

		public int cpuSkill;

		public int graceFrames;

		public List<string> lines = new List<string>();
	}

	private static Dictionary<CharacterType, PresetEntry> s_entries;

	private static void EnsureLoaded()
	{
		if (s_entries != null)
		{
			return;
		}
		s_entries = new Dictionary<CharacterType, PresetEntry>();
		TextAsset asset = Resources.Load<TextAsset>("CharacterPresets");
		if (asset == null)
		{
			Debug.LogWarning("[CustomCharacters] Resources/CharacterPresets.json is missing; presets have no dialogue or play style.");
			return;
		}
		try
		{
			PresetFile file = JsonUtility.FromJson<PresetFile>(asset.text);
			foreach (PresetEntry entry in file.presets)
			{
				if (entry != null && Enum.TryParse(entry.character, out CharacterType type))
				{
					s_entries[type] = entry;
				}
			}
		}
		catch (Exception e)
		{
			Debug.LogError("[CustomCharacters] Could not read CharacterPresets.json: " + e.Message);
		}
	}

	public static PresetEntry Get(CharacterType type)
	{
		EnsureLoaded();
		s_entries.TryGetValue(type, out PresetEntry entry);
		return entry;
	}

	public static CharacterPlayStyle PlayStyle(CharacterType type)
	{
		PresetEntry e = Get(type);
		return (e == null) ? new CharacterPlayStyle(0, 0, 0) : new CharacterPlayStyle(e.pace, e.cpuSkill, e.graceFrames);
	}

	public static List<string> Lines(CharacterType type)
	{
		PresetEntry e = Get(type);
		return (e?.lines != null) ? e.lines : new List<string>();
	}

	/// <summary>A few distinct random lines from the preset, used to pre-fill the creator.</summary>
	public static List<string> SampleLines(CharacterType type, int count, int seed)
	{
		List<string> pool = new List<string>(Lines(type));
		System.Random rng = new System.Random(seed);
		List<string> result = new List<string>();
		while (pool.Count > 0 && result.Count < count)
		{
			int i = rng.Next(pool.Count);
			result.Add(pool[i]);
			pool.RemoveAt(i);
		}
		return result;
	}

	/// <summary>Every game character a custom character can be based on.</summary>
	public static IEnumerable<CharacterType> All()
	{
		foreach (CharacterType type in Enum.GetValues(typeof(CharacterType)))
		{
			if (type != CharacterType.None)
			{
				yield return type;
			}
		}
	}
}
