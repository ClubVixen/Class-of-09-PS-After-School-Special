using UnityEngine;

/// <summary>
/// Resources/OnlineCpuSettings: what an online CPU seat needs that the online match scene
/// (MP2P) doesn't have, because its boards were never meant to be CPUs: the CPU difficulty
/// curves the campaign uses.
/// </summary>
[CreateAssetMenu(fileName = "OnlineCpuSettings", menuName = "Class of 09/Online CPU Settings")]
public class OnlineCpuSettingsSO : ScriptableObject
{
	public CampaignDifficultyScalingSO DifficultyScaling;
}
