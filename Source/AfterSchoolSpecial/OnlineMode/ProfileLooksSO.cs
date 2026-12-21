using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The built-in profile looks (Resources/ProfileLooks): the character select icons and the
/// stage pictures offered as play backgrounds. Extra icons can be dropped in as PNGs under any
/// Resources/ProfileIcons folder (see PlayerLooks).
/// </summary>
[CreateAssetMenu(fileName = "ProfileLooks", menuName = "Class of 09/Profile Looks")]
public class ProfileLooksSO : ScriptableObject
{
	public List<Sprite> Icons = new List<Sprite>();

	public List<Sprite> Backgrounds = new List<Sprite>();
}
