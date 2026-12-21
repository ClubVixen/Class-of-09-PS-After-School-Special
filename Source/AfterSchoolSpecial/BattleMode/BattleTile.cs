using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>One portrait slot in the Battle Mode character grid (built by BattleSelectMenu).</summary>
public class BattleTile : MonoBehaviour, IPointerEnterHandler, IEventSystemHandler, IPointerClickHandler
{
	public int Index;

	public Image Frame;

	public Image Portrait;

	public Image CursorRing;

	public TextMeshProUGUI NameText;

	public GameObject P1Badge;

	public GameObject CpuBadge;

	public Action<int> Hovered;

	public Action<int> Clicked;

	private Color m_ringColor;

	private bool m_ringVisible;

	public void OnPointerEnter(PointerEventData eventData)
	{
		Hovered?.Invoke(Index);
	}

	public void OnPointerClick(PointerEventData eventData)
	{
		Clicked?.Invoke(Index);
	}

	public void SetState(bool p1Cursor, bool cpuCursor, bool p1Locked, bool cpuLocked)
	{
		m_ringVisible = p1Cursor || cpuCursor;
		m_ringColor = cpuCursor ? BattleUI.CpuRed : BattleUI.P1Blue;
		if (CursorRing != null)
		{
			CursorRing.enabled = m_ringVisible;
			CursorRing.color = m_ringColor;
		}
		if (P1Badge != null)
		{
			P1Badge.SetActive(p1Cursor || p1Locked);
		}
		if (CpuBadge != null)
		{
			CpuBadge.SetActive(cpuCursor || cpuLocked);
		}
		transform.localScale = m_ringVisible ? new Vector3(1.08f, 1.08f, 1f) : Vector3.one;
		if (m_ringVisible)
		{
			transform.SetAsLastSibling();
		}
	}

	private void Update()
	{
		if (m_ringVisible && CursorRing != null)
		{
			float pulse = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 8f);
			Color c = m_ringColor;
			c.a = pulse;
			CursorRing.color = c;
		}
	}
}
