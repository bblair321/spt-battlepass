using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SptBattlePass.Client.UI;

internal static class TarkovUi
{
    public static readonly Color Overlay = new Color(0f, 0f, 0f, 0.78f);
    public static readonly Color Panel = new Color(0.027f, 0.027f, 0.03f, 1f);
    public static readonly Color Amber = new Color(0.878f, 0.51f, 0.176f, 1f);
    public static readonly Color Text = new Color(0.93f, 0.93f, 0.935f, 1f);
    public static readonly Color Grey = new Color(0.55f, 0.55f, 0.56f, 1f);
    public static readonly Color Dim = new Color(0.40f, 0.40f, 0.415f, 1f);
    public static readonly Color Green = new Color(0.42f, 0.64f, 0.38f, 1f);
    public static readonly Color Red = new Color(0.78f, 0.29f, 0.235f, 1f);
    public static readonly Color Item = new Color(0.11f, 0.11f, 0.116f, 1f);
    public static readonly Color IconWell = new Color(0.152f, 0.152f, 0.16f, 1f);
    public static readonly Color Sep = new Color(0.195f, 0.195f, 0.205f, 1f);
    public static readonly Color BarBg = new Color(0.135f, 0.135f, 0.142f, 1f);
    public static readonly Color Btn = new Color(0.118f, 0.118f, 0.124f, 1f);
    public static readonly Color BtnHover = new Color(0.2f, 0.15f, 0.06f, 1f);
    public static readonly Color TabOn = new Color(0.145f, 0.125f, 0.085f, 1f);
    public static readonly Color CloseHover = new Color(0.35f, 0.16f, 0.12f, 1f);

    public static Font Font { get; private set; }
    public static Texture2D White { get; private set; }
    public static Texture2D AmberTex { get; private set; }
    public static Texture2D PanelTex { get; private set; }
    public static Texture2D OverlayTex { get; private set; }
    public static Texture2D ItemTex { get; private set; }
    public static Texture2D IconTex { get; private set; }
    public static Texture2D BarBgTex { get; private set; }
    public static Texture2D GreenTex { get; private set; }
    public static Texture2D SepTex { get; private set; }
    public static Texture2D IdleBarTex { get; private set; }

    private static readonly Dictionary<int, Texture2D> Cache = new Dictionary<int, Texture2D>();
    private static readonly Dictionary<int, Font> Faces = new Dictionary<int, Font>();
    private static bool _fontHooked;
    private static readonly string[] SeasonBanners =
    {
        "banner_woods.png",
        "banner_shoreline.png",
        "banner_bigmap.png",
        "banner_interchange.png",
        "banner_factory4.png",
        "banner_lighthouse.png",
        "banner_City_final.png",
        "banner_RezervBase.png",
        "banner_TarkovStreets.png",
        "banner_laboratory.png",
        "banner_Sandbox.png",
        "banner_tarkov.png"
    };

    private static Texture2D _scene;
    private static string _sceneSeason;
    private static bool _ready;

    public static Texture2D Scene(string seasonId)
    {
        string key = string.IsNullOrEmpty(seasonId) ? "current" : seasonId;
        if (_sceneSeason == key)
        {
            return _scene;
        }

        if (_scene != null)
        {
            UnityEngine.Object.Destroy(_scene);
            _scene = null;
        }

        _sceneSeason = key;
        _scene = LoadScene(BannerFor(seasonId));
        return _scene;
    }

    public static void Ensure()
    {
        if (!_ready)
        {
            White = Tex(Color.white);
            AmberTex = Tex(Amber);
            PanelTex = Tex(Panel);
            OverlayTex = Tex(Overlay);
            ItemTex = Tex(Item);
            IconTex = Tex(IconWell);
            BarBgTex = Tex(BarBg);
            GreenTex = Tex(Green);
            SepTex = Tex(Sep);
            IdleBarTex = Tex(new Color(0.22f, 0.22f, 0.23f, 1f));
            _ready = true;
        }

        if (!_fontHooked)
        {
            Font.textureRebuilt += Sharpen;
            _fontHooked = true;
        }

        if (Font == null)
        {
            Font = CreateFace(15, false);
        }
    }

    private static Font Face(int size, bool bold)
    {
        Ensure();
        int key = (Mathf.Max(8, size) << 1) | (bold ? 1 : 0);
        if (Faces.TryGetValue(key, out Font cached) && cached != null)
        {
            return cached;
        }

        Font created = CreateFace(size, bold);
        return created ?? Font;
    }

    private static Font CreateFace(int size, bool bold)
    {
        int pixels = Mathf.Max(8, size);
        string[] names = bold
            ? new[] { "Segoe UI Bold", "Arial Bold", "Segoe UI", "Arial" }
            : new[] { "Segoe UI", "Arial" };
        Font created = Font.CreateDynamicFontFromOSFont(names, pixels);
        if (created == null)
        {
            return null;
        }

        created.hideFlags = HideFlags.HideAndDontSave;
        const string sample = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,:;/+-%'()";
        created.RequestCharactersInTexture(sample, pixels, FontStyle.Normal);
        if (bold && !IsBoldFace(created))
        {
            created.RequestCharactersInTexture(sample, pixels, FontStyle.Bold);
        }

        Sharpen(created);
        Faces[(pixels << 1) | (bold ? 1 : 0)] = created;
        return created;
    }

    private static bool IsBoldFace(Font font)
    {
        string chosen = font != null && font.fontNames != null && font.fontNames.Length > 0
            ? font.fontNames[0]
            : font?.name ?? "";
        return chosen.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void Sharpen(Font font)
    {
        if (font == null || font.material == null || font.material.mainTexture == null)
        {
            return;
        }

        Texture texture = font.material.mainTexture;
        texture.filterMode = FilterMode.Point;
        texture.anisoLevel = 0;
        texture.mipMapBias = -1f;
    }

    private static string BannerFor(string seasonId)
    {
        int month = DateTime.UtcNow.Month;
        if (!string.IsNullOrEmpty(seasonId))
        {
            int dash = seasonId.LastIndexOf('-');
            if (dash >= 0
                && int.TryParse(seasonId.Substring(dash + 1), out int parsed)
                && parsed >= 1
                && parsed <= 12)
            {
                month = parsed;
            }
        }

        return SeasonBanners[month - 1];
    }

    private static Texture2D LoadScene(string preferred)
    {
        try
        {
            string game = Path.GetDirectoryName(Application.dataPath);
            if (string.IsNullOrEmpty(game))
            {
                return null;
            }

            string[] names = { preferred, "banner_tarkov.png", "banner_default.png" };
            string[] roots =
            {
                Path.Combine(game, "SPT_Runtime", "SPT_Data", "images", "banners"),
                Path.Combine(game, "SPT", "SPT_Data", "images", "banners")
            };
            foreach (string root in roots)
            {
                foreach (string name in names)
                {
                    string path = Path.Combine(root, name);
                    if (!File.Exists(path))
                    {
                        continue;
                    }

                    byte[] bytes = File.ReadAllBytes(path);
                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                    {
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    if (!ImageConversion.LoadImage(texture, bytes, true))
                    {
                        UnityEngine.Object.Destroy(texture);
                        continue;
                    }

                    return texture;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    public static Texture2D Tex(Color color)
    {
        var raw = (Color32)color;
        int key = raw.r | (raw.g << 8) | (raw.b << 16) | (raw.a << 24);
        if (Cache.TryGetValue(key, out Texture2D existing) && existing != null)
        {
            return existing;
        }

        var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Point,
            hideFlags = HideFlags.HideAndDontSave
        };
        texture.SetPixel(0, 0, color);
        texture.Apply();
        Cache[key] = texture;
        return texture;
    }

    public static void Outline(Rect rect, Color color, float thickness = 1f)
    {
        Texture2D tex = Tex(color);
        GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, thickness), tex);
        GUI.DrawTexture(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), tex);
        GUI.DrawTexture(new Rect(rect.x, rect.y, thickness, rect.height), tex);
        GUI.DrawTexture(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), tex);
    }

    public static void Frame(Rect window)
    {
        GUI.DrawTexture(window, PanelTex);
        GUI.DrawTexture(new Rect(window.x, window.y, window.width, 3f), AmberTex);
        Outline(window, new Color(Amber.r, Amber.g, Amber.b, 0.8f), 1f);
    }

    public static GUIStyle Label(int size, Color color, FontStyle style = FontStyle.Normal, TextAnchor align = TextAnchor.UpperLeft, bool wrap = false)
    {
        bool bold = style == FontStyle.Bold;
        Font face = Face(size, bold);
        var gui = new GUIStyle(GUI.skin.label)
        {
            fontSize = size,
            fontStyle = bold && !IsBoldFace(face) ? FontStyle.Bold : FontStyle.Normal,
            alignment = align,
            wordWrap = wrap,
            clipping = TextClipping.Clip,
            font = face,
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0)
        };
        gui.normal.textColor = color;
        return gui;
    }

    public static GUIStyle Button(int size, Color text, Color bg, Color hoverText, Color hoverBg)
    {
        Font face = Face(size, true);
        var gui = new GUIStyle(GUI.skin.button)
        {
            fontSize = size,
            fontStyle = IsBoldFace(face) ? FontStyle.Normal : FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            font = face,
            border = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(10, 10, 6, 6)
        };
        gui.normal.textColor = text;
        gui.normal.background = Tex(bg);
        gui.hover.textColor = hoverText;
        gui.hover.background = Tex(hoverBg);
        gui.active.textColor = Color.white;
        gui.active.background = Tex(hoverBg);
        gui.focused.textColor = text;
        gui.focused.background = Tex(bg);
        gui.onNormal = gui.normal;
        gui.onHover = gui.hover;
        gui.onActive = gui.active;
        return gui;
    }

    private static GUIStyle _barH;
    private static GUIStyle _barV;
    private static GUIStyle _barThumb;
    private static GUIStyle _barNone;
    private static GUIStyle _barHidden;
    private static bool _barsReady;
    private static bool _barsApplied;
    private static GUIStyle _savedHThumb;
    private static GUIStyle _savedVThumb;
    private static GUIStyle _savedLeft;
    private static GUIStyle _savedRight;
    private static GUIStyle _savedUp;
    private static GUIStyle _savedDown;

    public static Vector2 Scroll(Vector2 position, bool horizontal, bool vertical, params GUILayoutOption[] options)
    {
        UseScrollBars();
        return GUILayout.BeginScrollView(position, horizontal, vertical, _barH, _barV, GUIStyle.none, options);
    }

    public static Vector2 BeginHiddenScroll(Rect view, Vector2 position, Rect content)
    {
        UseScrollBars();
        GUISkin skin = GUI.skin;
        GUIStyle horizontalThumb = skin.horizontalScrollbarThumb;
        GUIStyle verticalThumb = skin.verticalScrollbarThumb;
        skin.horizontalScrollbarThumb = _barNone;
        skin.verticalScrollbarThumb = _barNone;
        Vector2 next = GUI.BeginScrollView(view, position, content, false, false, _barHidden, _barHidden);
        skin.horizontalScrollbarThumb = horizontalThumb;
        skin.verticalScrollbarThumb = verticalThumb;
        return next;
    }

    public static void UseScrollBars()
    {
        EnsureScrollBars();
        if (_barsApplied)
        {
            return;
        }

        GUISkin skin = GUI.skin;
        _savedHThumb = skin.horizontalScrollbarThumb;
        _savedVThumb = skin.verticalScrollbarThumb;
        _savedLeft = skin.horizontalScrollbarLeftButton;
        _savedRight = skin.horizontalScrollbarRightButton;
        _savedUp = skin.verticalScrollbarUpButton;
        _savedDown = skin.verticalScrollbarDownButton;
        skin.horizontalScrollbarThumb = _barThumb;
        skin.verticalScrollbarThumb = _barThumb;
        skin.horizontalScrollbarLeftButton = _barNone;
        skin.horizontalScrollbarRightButton = _barNone;
        skin.verticalScrollbarUpButton = _barNone;
        skin.verticalScrollbarDownButton = _barNone;
        _barsApplied = true;
    }

    public static void RestoreScrollBars()
    {
        if (!_barsApplied)
        {
            return;
        }

        GUISkin skin = GUI.skin;
        skin.horizontalScrollbarThumb = _savedHThumb;
        skin.verticalScrollbarThumb = _savedVThumb;
        skin.horizontalScrollbarLeftButton = _savedLeft;
        skin.horizontalScrollbarRightButton = _savedRight;
        skin.verticalScrollbarUpButton = _savedUp;
        skin.verticalScrollbarDownButton = _savedDown;
        _barsApplied = false;
    }

    private static void EnsureScrollBars()
    {
        if (_barsReady)
        {
            return;
        }

        Ensure();
        const float thickness = 5f;
        Texture2D track = Tex(new Color(1f, 1f, 1f, 0.05f));
        Texture2D thumb = Tex(new Color(0.86f, 0.86f, 0.88f, 0.55f));
        Texture2D hot = Tex(new Color(0.96f, 0.91f, 0.8f, 0.95f));
        _barH = new GUIStyle(GUIStyle.none)
        {
            fixedHeight = thickness,
            stretchWidth = true,
            border = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 8, 0),
            padding = new RectOffset(0, 0, 0, 0)
        };
        _barH.normal.background = track;
        _barV = new GUIStyle(GUIStyle.none)
        {
            fixedWidth = thickness,
            stretchHeight = true,
            border = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(8, 0, 0, 0),
            padding = new RectOffset(0, 0, 0, 0)
        };
        _barV.normal.background = track;
        _barThumb = new GUIStyle(GUIStyle.none)
        {
            stretchWidth = true,
            stretchHeight = true,
            border = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(0, 0, 0, 0)
        };
        _barThumb.normal.background = thumb;
        _barThumb.hover.background = hot;
        _barThumb.active.background = hot;
        _barThumb.onNormal = _barThumb.normal;
        _barThumb.onHover = _barThumb.hover;
        _barThumb.onActive = _barThumb.active;
        _barNone = new GUIStyle(GUIStyle.none)
        {
            fixedWidth = 1f,
            fixedHeight = 1f,
            stretchWidth = false,
            stretchHeight = false,
            border = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(0, 0, 0, 0)
        };
        _barHidden = new GUIStyle(GUIStyle.none)
        {
            fixedWidth = 1f,
            fixedHeight = 1f,
            stretchWidth = false,
            stretchHeight = false,
            border = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(0, 0, 0, 0)
        };
        _barHidden.normal.background = Tex(new Color(0f, 0f, 0f, 0f));
        _barsReady = true;
    }
}
