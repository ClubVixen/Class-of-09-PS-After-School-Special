using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Sits on the music AudioSource (AudioManager.MusicAS) and processes the music only:
/// the Options "Music Volume", a gentle duck while character voice lines play, and a small
/// presence dip (EQ around 2.5 kHz) while ducked so voices sit on top of the music.
/// Runs on the audio thread, so it works no matter how the game fades or tweens the source.
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class MusicMixer : MonoBehaviour
{
	public const string PREF_MUSIC = "Vol_Music";

	public const string PREF_DUCK_DB = "Duck_Db";

	public static MusicMixer Instance { get; private set; }

	/// <summary>How far the music drops under a voice line, in dB (0 = off).</summary>
	public static float DuckDb = -4f;

	/// <summary>Extra cut around the voice range while ducked, in dB.</summary>
	public static float PresenceCutDb = -3f;

	public static float PresenceHz = 2500f;

	public static float AttackSeconds = 0.1f;

	public static float ReleaseSeconds = 0.4f;

	private static readonly List<AudioSource> s_voices = new List<AudioSource>();

	private static float s_musicVolume = 1f;

	private int m_rate = 48000;

	// Written on the main thread, read on the audio thread.
	private volatile float m_targetGain = 1f;

	private volatile float m_targetDuck;

	// Audio thread state.
	private float m_gain = 1f;

	private float m_duck;

	private readonly float[] m_x1 = new float[8];

	private readonly float[] m_x2 = new float[8];

	private readonly float[] m_y1 = new float[8];

	private readonly float[] m_y2 = new float[8];

	public static float MusicVolume => s_musicVolume;

	/// <summary>Level of the music going in and coming out of the last audio block (RMS), for checking.</summary>
	public static float LastInputRms;

	public static float LastOutputRms;

	public static int BlocksProcessed;

	/// <summary>True while a voice line is holding the music down (for tests).</summary>
	public static bool IsDucking { get; private set; }

	/// <summary>Current duck amount 0..1 as the audio thread sees it.</summary>
	public float DuckAmount => m_duck;

	public static void Attach(AudioSource music)
	{
		if (music != null && music.GetComponent<MusicMixer>() == null)
		{
			music.gameObject.AddComponent<MusicMixer>();
		}
	}

	public static void SetMusicVolume(float linear)
	{
		s_musicVolume = Mathf.Clamp01(linear);
		PlayerPrefs.SetFloat(PREF_MUSIC, s_musicVolume);
	}

	/// <summary>Music ducks while this source is playing. Also gives voices a light high-pass (cuts rumble below 100 Hz).</summary>
	public static void RegisterVoice(AudioSource voice)
	{
		if (voice == null)
		{
			return;
		}
		if (!s_voices.Contains(voice))
		{
			s_voices.Add(voice);
		}
		AudioHighPassFilter hp = voice.GetComponent<AudioHighPassFilter>();
		if (hp == null)
		{
			hp = voice.gameObject.AddComponent<AudioHighPassFilter>();
		}
		hp.cutoffFrequency = 100f;
		hp.highpassResonanceQ = 1f;
	}

	private void Awake()
	{
		Instance = this;
		m_rate = AudioSettings.outputSampleRate;
		s_musicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PREF_MUSIC, 1f));
		DuckDb = Mathf.Clamp(PlayerPrefs.GetFloat(PREF_DUCK_DB, DuckDb), -24f, 0f);
		AudioSettings.OnAudioConfigurationChanged += _ => m_rate = AudioSettings.outputSampleRate;
	}

	private void Update()
	{
		bool voice = false;
		for (int i = s_voices.Count - 1; i >= 0; i--)
		{
			AudioSource s = s_voices[i];
			if (s == null)
			{
				s_voices.RemoveAt(i);
			}
			else if (s.isPlaying && s.volume > 0.01f)
			{
				voice = true;
			}
		}
		IsDucking = voice && DuckDb < 0f;
		m_targetDuck = IsDucking ? 1f : 0f;
		m_targetGain = s_musicVolume;
	}

	private void OnAudioFilterRead(float[] data, int channels)
	{
		if (channels > 8 || channels < 1)
		{
			return;
		}
		int frames = data.Length / channels;
		float targetDuck = m_targetDuck;
		float targetGain = m_targetGain;
		// Per-sample smoothing: attack when ducking, release when coming back.
		float duckStep = 1f / (Mathf.Max(0.01f, (targetDuck > m_duck) ? AttackSeconds : ReleaseSeconds) * m_rate);
		float gainCoef = 1f - Mathf.Exp(-1f / (0.05f * m_rate));
		// Presence dip: RBJ peaking EQ, depth follows the duck amount (block-rate is fine for this).
		float midDuck = Mathf.Clamp01(m_duck + (targetDuck - m_duck) * 0.5f);
		float a = Mathf.Pow(10f, PresenceCutDb * midDuck / 40f);
		float w0 = 2f * Mathf.PI * PresenceHz / m_rate;
		float alpha = Mathf.Sin(w0) / (2f * 0.9f);
		float cos = Mathf.Cos(w0);
		float a0 = 1f + alpha / a;
		float b0 = (1f + alpha * a) / a0, b1 = -2f * cos / a0, b2 = (1f - alpha * a) / a0;
		float a1 = -2f * cos / a0, a2 = (1f - alpha / a) / a0;
		bool eq = midDuck > 0.001f;
		double inSum = 0.0, outSum = 0.0;
		for (int f = 0; f < frames; f++)
		{
			m_duck = Mathf.MoveTowards(m_duck, targetDuck, duckStep);
			m_gain += (targetGain - m_gain) * gainCoef;
			float g = m_gain * Mathf.Pow(10f, DuckDb * m_duck / 20f);
			int o = f * channels;
			for (int c = 0; c < channels; c++)
			{
				float x = data[o + c];
				inSum += x * x;
				float y = x;
				if (eq)
				{
					y = b0 * x + b1 * m_x1[c] + b2 * m_x2[c] - a1 * m_y1[c] - a2 * m_y2[c];
				}
				m_x2[c] = m_x1[c];
				m_x1[c] = x;
				m_y2[c] = m_y1[c];
				m_y1[c] = y;
				data[o + c] = y * g;
				outSum += (double)(y * g) * (y * g);
			}
		}
		LastInputRms = (float)System.Math.Sqrt(inSum / Mathf.Max(1, data.Length));
		LastOutputRms = (float)System.Math.Sqrt(outSum / Mathf.Max(1, data.Length));
		BlocksProcessed++;
	}

	/// <summary>Adds a "Music Volume" slider to the Options sound panel, copied from the Game Volume one.</summary>
	public static void AddOptionsSlider(Slider master, Slider game, Slider story, Slider menu, Toggle cheers)
	{
		if (game == null || game.transform.parent.Find("MusicVolSlider") != null)
		{
			return;
		}
		Slider music = Object.Instantiate(game, game.transform.parent);
		music.name = "MusicVolSlider";
		music.transform.SetSiblingIndex(master.transform.GetSiblingIndex() + 1);
		music.onValueChanged = new Slider.SliderEvent();
		SliderPointerUp pu = music.GetComponent<SliderPointerUp>();
		if (pu != null)
		{
			pu.OnRelease = new UnityEngine.Events.UnityEvent();
		}
		TMPro.TMP_Text label = music.GetComponentInChildren<TMPro.TMP_Text>(true);
		if (label != null)
		{
			label.text = "Music Volume";
		}
		music.SetValueWithoutNotify(s_musicVolume);
		music.onValueChanged.AddListener(SetMusicVolume);
		// Five sliders and the toggle in the space four used: re-space them.
		Slider[] order = new Slider[5] { master, music, game, story, menu };
		float top = ((RectTransform)master.transform).anchoredPosition.y;
		for (int i = 0; i < order.Length; i++)
		{
			if (order[i] != null)
			{
				RectTransform rt = (RectTransform)order[i].transform;
				rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, top - 150f * i);
			}
		}
		if (cheers != null)
		{
			RectTransform ct = (RectTransform)cheers.transform;
			ct.anchoredPosition = new Vector2(ct.anchoredPosition.x, top - 150f * 4 - 185f);
			ct.localScale = Vector3.one * 0.85f;
		}
	}
}
