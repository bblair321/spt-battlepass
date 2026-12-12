using System.Collections.Generic;
using SptBattlePass.Client.Services;
using UnityEngine;

namespace SptBattlePass.Client.UI;

internal static class WinCelebration
{
    private const int SampleRate = 44100;

    private static readonly List<Spark> Sparks = new List<Spark>();
    private static readonly List<Burst> Bursts = new List<Burst>();
    private static Texture2D _dot;
    private static AudioClip _fanfare;
    private static AudioSource _source;

    private sealed class Spark
    {
        public Vector2 Pos;
        public Vector2 Vel;
        public float Life;
        public float Max;
        public float Size;
        public Color Color;
    }

    private struct Burst
    {
        public float At;
        public Vector2 Pos;
        public Color Color;
    }

    public static void Tick()
    {
        float now = Time.unscaledTime;
        float dt = Time.unscaledDeltaTime;
        if (dt <= 0f || dt > 0.1f)
        {
            dt = 0.016f;
        }

        for (int i = Bursts.Count - 1; i >= 0; i--)
        {
            if (now < Bursts[i].At)
            {
                continue;
            }

            Spawn(Bursts[i].Pos, Bursts[i].Color);
            Bursts.RemoveAt(i);
        }

        for (int i = Sparks.Count - 1; i >= 0; i--)
        {
            Spark spark = Sparks[i];
            spark.Life -= dt;
            if (spark.Life <= 0f)
            {
                Sparks.RemoveAt(i);
                continue;
            }

            spark.Vel.y += 280f * dt;
            spark.Pos += spark.Vel * dt;
        }
    }

    public static void Play()
    {
        float margin = 28f;
        float bottom = 84f;
        var window = new Rect(
            margin,
            margin,
            Mathf.Max(200f, Screen.width - margin * 2f),
            Mathf.Max(200f, Screen.height - margin - bottom));
        float now = Time.unscaledTime;
        Bursts.Add(new Burst { At = now, Pos = new Vector2(window.x + window.width * 0.22f, window.y + window.height * 0.28f), Color = Gold });
        Bursts.Add(new Burst { At = now + 0.16f, Pos = new Vector2(window.x + window.width * 0.78f, window.y + window.height * 0.24f), Color = Cream });
        Bursts.Add(new Burst { At = now + 0.34f, Pos = new Vector2(window.x + window.width * 0.5f, window.y + window.height * 0.16f), Color = Red });
        Bursts.Add(new Burst { At = now + 0.52f, Pos = new Vector2(window.x + window.width * 0.32f, window.y + window.height * 0.42f), Color = Cream });
        Bursts.Add(new Burst { At = now + 0.74f, Pos = new Vector2(window.x + window.width * 0.68f, window.y + window.height * 0.36f), Color = Gold });
        PlayFanfare();
    }

    public static void Draw(Rect window)
    {
        if (Sparks.Count == 0 || Event.current == null || Event.current.type != EventType.Repaint)
        {
            return;
        }

        Texture2D dot = Dot();
        Color previous = GUI.color;
        for (int i = 0; i < Sparks.Count; i++)
        {
            Spark spark = Sparks[i];
            if (!window.Contains(spark.Pos))
            {
                continue;
            }

            float fade = Mathf.Clamp01(spark.Life / spark.Max);
            Color color = spark.Color;
            color.a *= fade;
            GUI.color = color;
            float size = spark.Size * Mathf.Lerp(0.45f, 1f, fade);
            GUI.DrawTexture(new Rect(spark.Pos.x - size * 0.5f, spark.Pos.y - size * 0.5f, size, size), dot);
        }

        GUI.color = previous;
    }

    private static void Spawn(Vector2 origin, Color color)
    {
        for (int i = 0; i < 34; i++)
        {
            float turn = (i / 34f) * Mathf.PI * 2f + Random.Range(-0.08f, 0.08f);
            float speed = Random.Range(140f, 460f);
            float life = Random.Range(0.75f, 1.45f);
            Sparks.Add(new Spark
            {
                Pos = origin,
                Vel = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn)) * speed + new Vector2(0f, -80f),
                Life = life,
                Max = life,
                Size = Random.Range(4f, 9f),
                Color = i % 5 == 0 ? Color.white : color
            });
        }
    }

    private static void PlayFanfare()
    {
        if (!BattlePassSettings.Sounds || Plugin.Instance == null)
        {
            return;
        }

        if (_source == null)
        {
            _source = Plugin.Instance.gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;
            _source.volume = 1f;
        }

        if (_fanfare == null)
        {
            _fanfare = BuildFanfare();
        }

        _source.PlayOneShot(_fanfare, 0.72f);
    }

    private static AudioClip BuildFanfare()
    {
        int length = (int)(SampleRate * 1.7f);
        var samples = new float[length];
        AddNote(samples, 0.00f, 0.42f, 523.25f, 0.34f);
        AddNote(samples, 0.13f, 0.42f, 659.25f, 0.34f);
        AddNote(samples, 0.26f, 0.48f, 783.99f, 0.36f);
        AddNote(samples, 0.40f, 0.7f, 1046.5f, 0.42f);
        AddNote(samples, 0.40f, 0.7f, 1318.5f, 0.12f);
        AddNote(samples, 0.62f, 0.55f, 783.99f, 0.22f);
        AddNote(samples, 0.78f, 0.75f, 1046.5f, 0.38f);
        float peak = 0.001f;
        for (int i = 0; i < samples.Length; i++)
        {
            peak = Mathf.Max(peak, Mathf.Abs(samples[i]));
        }

        float scale = 0.82f / peak;
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] *= scale;
        }

        var clip = AudioClip.Create("battlepass-win", length, 1, SampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    private static void AddNote(float[] samples, float start, float duration, float freq, float gain)
    {
        int from = Mathf.Clamp((int)(start * SampleRate), 0, samples.Length);
        int count = Mathf.Min((int)(duration * SampleRate), samples.Length - from);
        for (int i = 0; i < count; i++)
        {
            float u = i / (float)count;
            float env = (1f - Mathf.Exp(-u * 50f)) * Mathf.Exp(-3.4f * u);
            float phase = (i / (float)SampleRate) * freq * Mathf.PI * 2f;
            samples[from + i] += (Mathf.Sin(phase) + Mathf.Sin(phase * 2f) * 0.16f) * env * gain;
        }
    }

    private static Texture2D Dot()
    {
        if (_dot != null)
        {
            return _dot;
        }

        const int size = 16;
        _dot = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(1f - dist);
                alpha *= alpha;
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        _dot.SetPixels(pixels);
        _dot.Apply(false, true);
        return _dot;
    }

    private static Color Gold => new Color(0.96f, 0.78f, 0.32f, 1f);

    private static Color Cream => new Color(0.98f, 0.94f, 0.86f, 1f);

    private static Color Red => new Color(0.86f, 0.18f, 0.12f, 1f);
}
