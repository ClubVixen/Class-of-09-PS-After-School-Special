using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// Small helpers that build Battle Mode UI from code, so the screens need no hand-made prefabs.
/// All sprites here are generated at runtime.
/// </summary>
public static class BattleUI
{
	private static readonly Dictionary<string, Sprite> s_cache = new Dictionary<string, Sprite>();

	public static readonly Color Navy = new Color32(18, 16, 48, 255);
	public static readonly Color DeepPurple = new Color32(44, 26, 92, 255);
	public static readonly Color Lilac = new Color32(150, 136, 236, 255);
	public static readonly Color P1Blue = new Color32(64, 170, 255, 255);
	public static readonly Color CpuRed = new Color32(255, 78, 96, 255);
	public static readonly Color Gold = new Color32(255, 214, 72, 255);

	// ----- Sprites --------------------------------------------------------------------------

	/// <summary>White rounded rectangle, 9-sliced.</summary>
	public static Sprite RoundedRect(int radius = 18)
	{
		string key = "rr" + radius;
		if (s_cache.TryGetValue(key, out Sprite cached) && cached != null)
		{
			return cached;
		}
		int size = radius * 2 + 4;
		Texture2D tex = NewTexture(size, size);
		Color32[] px = new Color32[size * size];
		for (int y = 0; y < size; y++)
		{
			for (int x = 0; x < size; x++)
			{
				float a = RoundedRectAlpha(x + 0.5f, y + 0.5f, size, size, radius);
				px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
			}
		}
		tex.SetPixels32(px);
		tex.Apply();
		Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius + 1, radius + 1, radius + 1, radius + 1));
		s_cache[key] = sprite;
		return sprite;
	}

	/// <summary>White rounded rectangle outline (ring), 9-sliced.</summary>
	public static Sprite RoundedRing(int radius = 18, int thickness = 6)
	{
		string key = "ring" + radius + "_" + thickness;
		if (s_cache.TryGetValue(key, out Sprite cached) && cached != null)
		{
			return cached;
		}
		int size = radius * 2 + 4;
		Texture2D tex = NewTexture(size, size);
		Color32[] px = new Color32[size * size];
		int innerRadius = Mathf.Max(1, radius - thickness);
		for (int y = 0; y < size; y++)
		{
			for (int x = 0; x < size; x++)
			{
				float outer = RoundedRectAlpha(x + 0.5f, y + 0.5f, size, size, radius);
				float inner = RoundedRectAlpha(x + 0.5f - thickness, y + 0.5f - thickness, size - thickness * 2, size - thickness * 2, innerRadius);
				float a = Mathf.Clamp01(outer - inner);
				px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
			}
		}
		tex.SetPixels32(px);
		tex.Apply();
		Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius + 1, radius + 1, radius + 1, radius + 1));
		s_cache[key] = sprite;
		return sprite;
	}

	public static Sprite Circle(int size = 64)
	{
		string key = "circle" + size;
		if (s_cache.TryGetValue(key, out Sprite cached) && cached != null)
		{
			return cached;
		}
		Texture2D tex = NewTexture(size, size);
		Color32[] px = new Color32[size * size];
		float r = size * 0.5f;
		for (int y = 0; y < size; y++)
		{
			for (int x = 0; x < size; x++)
			{
				float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
				float a = Mathf.Clamp01(r - d);
				px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
			}
		}
		tex.SetPixels32(px);
		tex.Apply();
		Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
		s_cache[key] = sprite;
		return sprite;
	}

	/// <summary>Thin ring, used for the spinning background circles.</summary>
	public static Sprite Ring(int size = 512, float thickness = 6f)
	{
		string key = "bigring" + size + "_" + thickness;
		if (s_cache.TryGetValue(key, out Sprite cached) && cached != null)
		{
			return cached;
		}
		Texture2D tex = NewTexture(size, size);
		Color32[] px = new Color32[size * size];
		float r = size * 0.5f - 2f;
		Vector2 c = new Vector2(size * 0.5f, size * 0.5f);
		for (int y = 0; y < size; y++)
		{
			for (int x = 0; x < size; x++)
			{
				Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
				float d = Vector2.Distance(p, c);
				float a = Mathf.Clamp01(thickness * 0.5f - Mathf.Abs(d - (r - thickness * 0.5f)));
				// dashed segments so rotation is visible
				float angle = Mathf.Atan2(p.y - c.y, p.x - c.x) * Mathf.Rad2Deg + 180f;
				if (Mathf.Repeat(angle, 30f) > 22f)
				{
					a *= 0.25f;
				}
				px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
			}
		}
		tex.SetPixels32(px);
		tex.Apply();
		Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
		s_cache[key] = sprite;
		return sprite;
	}

	/// <summary>Right-pointing triangle.</summary>
	public static Sprite Triangle(int size = 64)
	{
		string key = "tri" + size;
		if (s_cache.TryGetValue(key, out Sprite cached) && cached != null)
		{
			return cached;
		}
		Texture2D tex = NewTexture(size, size);
		Color32[] px = new Color32[size * size];
		for (int y = 0; y < size; y++)
		{
			for (int x = 0; x < size; x++)
			{
				float fx = (x + 0.5f) / size;
				float fy = (y + 0.5f) / size;
				float halfHeight = 0.5f * (1f - fx);
				float edge = halfHeight - Mathf.Abs(fy - 0.5f);
				float a = Mathf.Clamp01(edge * size);
				px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
			}
		}
		tex.SetPixels32(px);
		tex.Apply();
		Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
		s_cache[key] = sprite;
		return sprite;
	}

	/// <summary>Vertical gradient (top colour to bottom colour).</summary>
	public static Sprite VerticalGradient(Color top, Color bottom, string key)
	{
		key = "grad" + key;
		if (s_cache.TryGetValue(key, out Sprite cached) && cached != null)
		{
			return cached;
		}
		const int h = 128;
		Texture2D tex = NewTexture(2, h);
		tex.wrapMode = TextureWrapMode.Clamp;
		for (int y = 0; y < h; y++)
		{
			Color c = Color.Lerp(bottom, top, y / (float)(h - 1));
			tex.SetPixel(0, y, c);
			tex.SetPixel(1, y, c);
		}
		tex.Apply();
		Sprite sprite = Sprite.Create(tex, new Rect(0, 0, 2, h), new Vector2(0.5f, 0.5f), 100f);
		s_cache[key] = sprite;
		return sprite;
	}

	/// <summary>Faint grid lines for the backdrop.</summary>
	public static Sprite GridLines(int cell = 64)
	{
		string key = "gridlines" + cell;
		if (s_cache.TryGetValue(key, out Sprite cached) && cached != null)
		{
			return cached;
		}
		Texture2D tex = NewTexture(cell, cell);
		tex.wrapMode = TextureWrapMode.Repeat;
		Color32[] px = new Color32[cell * cell];
		for (int y = 0; y < cell; y++)
		{
			for (int x = 0; x < cell; x++)
			{
				bool line = x < 2 || y < 2;
				px[y * cell + x] = new Color32(255, 255, 255, (byte)(line ? 255 : 0));
			}
		}
		tex.SetPixels32(px);
		tex.Apply();
		Sprite sprite = Sprite.Create(tex, new Rect(0, 0, cell, cell), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
		s_cache[key] = sprite;
		return sprite;
	}

	/// <summary>
	/// Placeholder Battle Mode icon. Loads Assets/BattleMode/Resources/BattleModeIcon.png if it is there,
	/// otherwise draws a simple "VS" badge.
	/// </summary>
	public static Sprite BattleModeIcon()
	{
		if (s_cache.TryGetValue("battleicon", out Sprite cached) && cached != null)
		{
			return cached;
		}
		Sprite sprite = Resources.Load<Sprite>("BattleModeIcon");
		if (sprite == null)
		{
			Texture2D loaded = Resources.Load<Texture2D>("BattleModeIcon");
			if (loaded != null)
			{
				sprite = Sprite.Create(loaded, new Rect(0, 0, loaded.width, loaded.height), new Vector2(0.5f, 0.5f), 100f);
			}
		}
		if (sprite == null)
		{
			sprite = Circle(256);
		}
		s_cache["battleicon"] = sprite;
		return sprite;
	}

	private static Texture2D NewTexture(int w, int h)
	{
		Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false);
		tex.filterMode = FilterMode.Bilinear;
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.hideFlags = HideFlags.DontSave;
		return tex;
	}

	private static float RoundedRectAlpha(float x, float y, float w, float h, float r)
	{
		float cx = Mathf.Clamp(x, r, w - r);
		float cy = Mathf.Clamp(y, r, h - r);
		float d = Vector2.Distance(new Vector2(x, y), new Vector2(cx, cy));
		if (x < 0f || y < 0f || x > w || y > h)
		{
			return 0f;
		}
		return Mathf.Clamp01(r - d + 0.5f);
	}

	// ----- Objects --------------------------------------------------------------------------

	public static RectTransform Rect(string name, Transform parent, Vector2 anchoredPos, Vector2 size)
	{
		GameObject go = new GameObject(name, typeof(RectTransform));
		go.layer = 5;
		RectTransform rt = (RectTransform)go.transform;
		rt.SetParent(parent, worldPositionStays: false);
		rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
		rt.pivot = new Vector2(0.5f, 0.5f);
		rt.anchoredPosition = anchoredPos;
		rt.sizeDelta = size;
		return rt;
	}

	public static RectTransform Stretch(string name, Transform parent, float inset = 0f)
	{
		RectTransform rt = Rect(name, parent, Vector2.zero, Vector2.zero);
		rt.anchorMin = Vector2.zero;
		rt.anchorMax = Vector2.one;
		rt.offsetMin = new Vector2(inset, inset);
		rt.offsetMax = new Vector2(0f - inset, 0f - inset);
		return rt;
	}

	public static Image Image(string name, Transform parent, Vector2 pos, Vector2 size, Sprite sprite, Color color, bool sliced = false)
	{
		RectTransform rt = Rect(name, parent, pos, size);
		Image img = rt.gameObject.AddComponent<Image>();
		img.sprite = sprite;
		img.color = color;
		img.type = sliced ? UnityEngine.UI.Image.Type.Sliced : UnityEngine.UI.Image.Type.Simple;
		img.raycastTarget = false;
		return img;
	}

	public static TextMeshProUGUI Text(string name, Transform parent, Vector2 pos, Vector2 size, string text, float fontSize, Color color, TMP_FontAsset font, TextAlignmentOptions align = TextAlignmentOptions.Center)
	{
		RectTransform rt = Rect(name, parent, pos, size);
		TextMeshProUGUI tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
		if (font != null)
		{
			tmp.font = font;
		}
		tmp.text = text;
		tmp.fontSize = fontSize;
		tmp.color = color;
		tmp.alignment = align;
		tmp.raycastTarget = false;
		tmp.textWrappingMode = TextWrappingModes.NoWrap;
		tmp.overflowMode = TextOverflowModes.Overflow;
		return tmp;
	}

	public static void Outline(TMP_Text text, float width, Color color)
	{
		text.outlineWidth = width;
		text.outlineColor = color;
	}

	public static Canvas Canvas(string name, Transform parent, int sortingOrder, bool overlay = false)
	{
		GameObject go = new GameObject(name, typeof(RectTransform));
		go.layer = 5;
		if (parent != null)
		{
			go.transform.SetParent(parent, worldPositionStays: false);
		}
		Canvas canvas = go.AddComponent<Canvas>();
		Camera cam = CameraResolution.CAM;
		if (cam != null && !overlay)
		{
			// Same setup CameraResolution.AssignToAllCanvases gives every menu canvas (keeps the 16:9 letterbox).
			canvas.renderMode = RenderMode.ScreenSpaceCamera;
			canvas.worldCamera = cam;
		}
		else
		{
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		}
		canvas.overrideSorting = true;
		canvas.sortingOrder = sortingOrder;
		CanvasScaler scaler = go.AddComponent<CanvasScaler>();
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
		scaler.referenceResolution = new Vector2(1920f, 1080f);
		scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
		scaler.matchWidthOrHeight = 0.5f;
		go.AddComponent<GraphicRaycaster>();
		return canvas;
	}

	/// <summary>
	/// Makes sure there is an EventSystem for the mouse and keyboard. It looks in the owner's scene
	/// (and, if allowed, the active scene); otherwise it creates one as a child of the owner, so it
	/// cannot end up in a scene that is being unloaded.
	/// </summary>
	public static EventSystem EnsureEventSystem(Transform owner, bool allowActiveScene)
	{
		UnityEngine.SceneManagement.Scene active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
		foreach (EventSystem candidate in Object.FindObjectsByType<EventSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
		{
			bool sameScene = owner != null && candidate.gameObject.scene == owner.gameObject.scene;
			bool activeScene = allowActiveScene && candidate.gameObject.scene == active;
			if (sameScene || activeScene)
			{
				candidate.gameObject.SetActive(true);
				candidate.enabled = true;
				return candidate;
			}
		}
		GameObject go = new GameObject("BattleEventSystem");
		if (owner != null)
		{
			go.transform.SetParent(owner, worldPositionStays: false);
		}
		EventSystem es = go.AddComponent<EventSystem>();
		InputSystemUIInputModule module = go.AddComponent<InputSystemUIInputModule>();
		AssignOwnActions(module);
		return es;
	}

	/// <summary>
	/// Gives a UI input module its own copy of the default UI actions (mouse, keyboard, gamepad).
	/// Do not use InputSystemUIInputModule.AssignDefaultActions here: it shares one static action
	/// set between all modules, and when the previous scene's module is destroyed it disposes that
	/// set, leaving the new scene's module with dead actions (no mouse, keyboard or gamepad).
	/// </summary>
	public static void AssignOwnActions(InputSystemUIInputModule module)
	{
		UnityEngine.InputSystem.DefaultInputActions actions = new UnityEngine.InputSystem.DefaultInputActions();
		module.actionsAsset = actions.asset;
		module.cancel = UnityEngine.InputSystem.InputActionReference.Create(actions.UI.Cancel);
		module.submit = UnityEngine.InputSystem.InputActionReference.Create(actions.UI.Submit);
		module.move = UnityEngine.InputSystem.InputActionReference.Create(actions.UI.Navigate);
		module.leftClick = UnityEngine.InputSystem.InputActionReference.Create(actions.UI.Click);
		module.rightClick = UnityEngine.InputSystem.InputActionReference.Create(actions.UI.RightClick);
		module.middleClick = UnityEngine.InputSystem.InputActionReference.Create(actions.UI.MiddleClick);
		module.point = UnityEngine.InputSystem.InputActionReference.Create(actions.UI.Point);
		module.scrollWheel = UnityEngine.InputSystem.InputActionReference.Create(actions.UI.ScrollWheel);
		module.trackedDeviceOrientation = UnityEngine.InputSystem.InputActionReference.Create(actions.UI.TrackedDeviceOrientation);
		module.trackedDevicePosition = UnityEngine.InputSystem.InputActionReference.Create(actions.UI.TrackedDevicePosition);
		module.gameObject.AddComponent<DisposeActionsOnDestroy>().Actions = actions;
	}

	/// <summary>A rounded pill button with a label.</summary>
	public static Button PillButton(string name, Transform parent, Vector2 pos, Vector2 size, string label, float fontSize, TMP_FontAsset font, out Image background, out TextMeshProUGUI text, bool deselectOnClick = true)
	{
		background = Image(name, parent, pos, size, RoundedRect(), new Color(1f, 1f, 1f, 0.12f), sliced: true);
		background.raycastTarget = true;
		Button button = background.gameObject.AddComponent<Button>();
		button.targetGraphic = background;
		ColorBlock colors = button.colors;
		colors.highlightedColor = new Color(1f, 1f, 1f, 1f);
		colors.selectedColor = new Color(1f, 1f, 1f, 1f);
		colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
		button.colors = colors;
		Navigation nav = button.navigation;
		nav.mode = Navigation.Mode.None;
		button.navigation = nav;
		if (deselectOnClick)
		{
			// Mouse-only buttons: drop the selection so a later Enter press does not click them again.
			button.onClick.AddListener(() =>
			{
				if (EventSystem.current != null)
				{
					EventSystem.current.SetSelectedGameObject(null);
				}
			});
		}
		text = Text("Label", background.transform, Vector2.zero, size, label, fontSize, Color.white, font);
		return button;
	}

	public static float EaseOutCubic(float t)
	{
		t = Mathf.Clamp01(t);
		return 1f - Mathf.Pow(1f - t, 3f);
	}

	public static float EaseOutBack(float t)
	{
		t = Mathf.Clamp01(t);
		const float c1 = 1.70158f;
		const float c3 = c1 + 1f;
		return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
	}
}

/// <summary>Frees a UI module's own action set (see BattleUI.AssignOwnActions) with its EventSystem.</summary>
public class DisposeActionsOnDestroy : MonoBehaviour
{
	public UnityEngine.InputSystem.DefaultInputActions Actions;

	private void OnDestroy()
	{
		if (Actions != null)
		{
			Actions.Disable();
			Actions.Dispose();
			Actions = null;
		}
	}
}
