using TMPro;
using UnityEngine;

/// <summary>
/// A clean, modern font for the online screens, made at runtime from a font installed with
/// Windows (Segoe UI, falling back to Arial). No font file needs to be added to the project.
/// If none can be loaded (e.g. on another OS), the game's own menu font is used.
/// </summary>
public static class OnlineFonts
{
	private static TMP_FontAsset s_modern;

	private static bool s_tried;

	private static readonly string[][] Candidates = new string[][]
	{
		new string[] { "Segoe UI", "Bold" },
		new string[] { "Segoe UI Semibold", "Regular" },
		new string[] { "Segoe UI", "Regular" },
		new string[] { "Arial", "Bold" },
		new string[] { "Helvetica", "Bold" }
	};

	/// <summary>The modern font, or <paramref name="fallback"/> when none is available.</summary>
	public static TMP_FontAsset Modern(TMP_FontAsset fallback)
	{
		if (!s_tried)
		{
			s_tried = true;
			foreach (string[] c in Candidates)
			{
				try
				{
					s_modern = TMP_FontAsset.CreateFontAsset(c[0], c[1], 90);
				}
				catch (System.Exception ex)
				{
					Debug.Log("[Online] Font " + c[0] + " " + c[1] + " not available: " + ex.Message);
					s_modern = null;
				}
				if (s_modern != null)
				{
					s_modern.name = c[0] + " " + c[1] + " (runtime)";
					if (fallback != null)
					{
						// Characters the system font lacks come from the game's font.
						s_modern.fallbackFontAssetTable = new System.Collections.Generic.List<TMP_FontAsset> { fallback };
					}
					break;
				}
			}
		}
		return s_modern != null ? s_modern : fallback;
	}
}
