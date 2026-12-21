using System.Reflection;
using UnityEngine;

/// <summary>
/// Applies a Battle fighter to a pod in the match scene, after PodManager.SetSelectedCharacter
/// has set it up as the preset character: custom pod art, pod colour and voice lines, then
/// (after PodManager.Setup) the play style. Uses reflection for the two private PodManager /
/// GameLoop fields it needs, so the game scripts stay unchanged.
/// </summary>
public static class CustomCharacterMatch
{
	private static readonly FieldInfo s_bannerField = typeof(PodManager).GetField("m_innerBannerRend", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo s_materialField = typeof(PodManager).GetField("ActualMaterial", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo s_startSpeedField = typeof(GameLoop).GetField("m_startingSpeedLv", BindingFlags.Instance | BindingFlags.NonPublic);

	public static void ApplyLook(PodManager pod, BattleFighter fighter, bool isPlayer1)
	{
		if (pod == null || fighter == null || !fighter.IsCustom)
		{
			return;
		}
		CustomCharacter c = fighter.Custom;
		Texture2D art = isPlayer1 ? c.PodLeft : c.PodRight;
		if (art != null && s_bannerField != null)
		{
			SpriteRenderer banner = s_bannerField.GetValue(pod) as SpriteRenderer;
			if (banner != null)
			{
				Sprite fitted = CustomCharacterLibrary.FitToReference(art, banner.sprite);
				if (fitted != null)
				{
					banner.sprite = fitted;
				}
			}
		}
		if (c.PodColor.HasValue && s_materialField != null)
		{
			Material mat = s_materialField.GetValue(pod) as Material;
			if (mat != null)
			{
				mat.SetColor("_TargetColor", c.PodColor.Value);
			}
		}
		if (pod.GameLoop != null)
		{
			pod.GameLoop.VoiceBox = fighter.GetMatchVoiceBox();
		}
	}

	/// <summary>
	/// Pace: the pod rises at least at the character's pace. Grace: frames a full column may hang
	/// at the top. Call after PodManager.Setup (GameLoop.Setup sets the speed from the difficulty).
	/// </summary>
	/// <summary>Sets a pod's rise speed after Setup (also the level it resets to).</summary>
	public static void SetStartingSpeed(PodManager pod, int speed)
	{
		if (pod == null || pod.GameLoop == null)
		{
			return;
		}
		speed = Mathf.Clamp(speed, 1, 50);
		pod.GameLoop.SpeedLv = speed;
		if (s_startSpeedField != null)
		{
			s_startSpeedField.SetValue(pod.GameLoop, speed);
		}
	}

	public static void ApplyPlayStyle(PodManager pod, BattleFighter fighter, int difficultySpeed)
	{
		if (pod == null || pod.GameLoop == null || fighter == null)
		{
			return;
		}
		CharacterPlayStyle style = fighter.PlayStyle;
		GameLoop loop = pod.GameLoop;
		if (style.Pace > 0)
		{
			int speed = Mathf.Clamp(Mathf.Max(difficultySpeed, style.Pace), 1, 50);
			loop.SpeedLv = speed;
			if (s_startSpeedField != null)
			{
				s_startSpeedField.SetValue(loop, speed);
			}
		}
		if (style.GraceFrames > 0)
		{
			loop.HangingFrames = style.GraceFrames;
		}
	}
}
