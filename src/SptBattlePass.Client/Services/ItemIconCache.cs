using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using UnityEngine;

namespace SptBattlePass.Client.Services;

internal static class BattlePassItemIcons
{
    private const int MaxAttempts = 8;
    private const float RetryDelay = 2f;
    private const int RenderScale = 1;
    private const float SharpMin = 320f;

    private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();
    private static readonly Dictionary<int, Rect> OpaqueRects = new Dictionary<int, Rect>();
    private static readonly Dictionary<string, string> Descriptions = new Dictionary<string, string>();
    private static readonly HashSet<string> Queued = new HashSet<string>();
    private static readonly Queue<IconRequest> Pending = new Queue<IconRequest>();
    private static readonly Dictionary<string, Miss> Misses = new Dictionary<string, Miss>();
    private static readonly List<SavedIcon> SavedIcons = new List<SavedIcon>();
    private static bool _pumping;
    private static bool _clearedLowResCache;

    internal static bool CaptureBuiltWeapon;
    internal static bool ClaimNextRender;
    internal static string ExpectedTemplateId;

    private struct IconRequest
    {
        public string TemplateId;
        public bool Preset;
        public bool Sharp;
    }

    private sealed class IconSlot
    {
        public Sprite Sprite;
    }

    private struct SavedIcon
    {
        public PreviewPivot.IconSettings Settings;
        public Sprite Sprite;
    }

    private struct Miss
    {
        public int Attempts;
        public float LastTry;
        public bool Permanent;
    }

    public static Sprite Get(string templateId, bool preset = false, bool sharp = false)
    {
        if (string.IsNullOrEmpty(templateId))
        {
            return null;
        }

        string key = CacheKey(templateId, preset, sharp);
        if (!Cache.TryGetValue(key, out Sprite sprite))
        {
            return null;
        }

        if (sprite != null)
        {
            return sprite;
        }

        Cache.Remove(key);
        return null;
    }

    public static string Description(string templateId)
    {
        if (string.IsNullOrEmpty(templateId))
        {
            return "";
        }

        return Descriptions.TryGetValue(templateId, out string text) && IsReadable(text) ? text : "";
    }

    public static bool IsLoading(string templateId, bool preset = false, bool sharp = false)
    {
        return !string.IsNullOrEmpty(templateId) && Queued.Contains(CacheKey(templateId, preset, sharp));
    }

    public static void Request(string templateId, bool preset = false, bool sharp = false)
    {
        string key = CacheKey(templateId, preset, sharp);
        if (string.IsNullOrEmpty(templateId) || Queued.Contains(key) || Get(templateId, preset, sharp) != null)
        {
            return;
        }

        if (Misses.TryGetValue(key, out Miss miss)
            && (miss.Permanent || miss.Attempts >= MaxAttempts || Time.unscaledTime - miss.LastTry < RetryDelay))
        {
            return;
        }

        if (Plugin.Instance == null)
        {
            return;
        }

        Queued.Add(key);
        Pending.Enqueue(new IconRequest { TemplateId = templateId, Preset = preset, Sharp = sharp });
        if (!_pumping)
        {
            Plugin.Instance.StartCoroutine(Pump());
        }
    }

    internal static async Task<GameObject> HideBakedIcon(Task<GameObject> task, Item item)
    {
        GameObject model = await task;
        if (!CaptureBuiltWeapon || model == null || item == null || item.TemplateId.ToString() != ExpectedTemplateId)
        {
            return model;
        }

        PreviewPivot pivot = model.GetComponent<PreviewPivot>();
        if (pivot?.Icon == null || pivot.Icon.overrideIcon == null)
        {
            return model;
        }

        SavedIcons.Add(new SavedIcon { Settings = pivot.Icon, Sprite = pivot.Icon.overrideIcon });
        pivot.Icon.overrideIcon = null;
        return model;
    }

    internal static async Task<Sprite> FinishBuiltIcon(Task<Sprite> task)
    {
        try
        {
            return await task;
        }
        finally
        {
            RestoreBakedIcons();
        }
    }

    internal static void RestoreBakedIcons()
    {
        for (int i = 0; i < SavedIcons.Count; i++)
        {
            SavedIcon saved = SavedIcons[i];
            if (saved.Settings != null && saved.Settings.overrideIcon == null)
            {
                saved.Settings.overrideIcon = saved.Sprite;
            }
        }

        SavedIcons.Clear();
        ClaimNextRender = false;
    }

    public static void Draw(Rect area, Sprite sprite, Color tint)
    {
        Draw(area, sprite, tint, false);
    }

    public static void Draw(Rect area, Sprite sprite, Color tint, bool tight)
    {
        if (sprite == null || sprite.texture == null)
        {
            return;
        }

        Texture2D texture = sprite.texture;
        Rect textureRect = tight ? OpaqueRect(sprite) : sprite.textureRect;
        if (textureRect.width < 1f || textureRect.height < 1f)
        {
            textureRect = sprite.textureRect;
        }

        var uv = new Rect(
            textureRect.x / texture.width,
            textureRect.y / texture.height,
            textureRect.width / texture.width,
            textureRect.height / texture.height);
        float aspect = textureRect.height > 0f ? textureRect.width / textureRect.height : 1f;
        float width = area.width;
        float height = area.height;
        if (width / height > aspect)
        {
            width = height * aspect;
        }
        else
        {
            height = width / aspect;
        }

        var dest = new Rect(
            area.x + (area.width - width) * 0.5f,
            area.y + (area.height - height) * 0.5f,
            width,
            height);
        Color previous = GUI.color;
        float bias = texture.mipMapBias;
        FilterMode filter = texture.filterMode;
        texture.mipMapBias = -16f;
        texture.filterMode = FilterMode.Bilinear;
        GUI.color = tint;
        GUI.DrawTextureWithTexCoords(dest, texture, uv);
        GUI.color = previous;
        texture.mipMapBias = bias;
        texture.filterMode = filter;
    }

    public static Rect OpaqueRect(Sprite sprite)
    {
        Rect fallback = sprite != null ? sprite.textureRect : new Rect(0f, 0f, 1f, 1f);
        if (sprite == null || sprite.texture == null)
        {
            return fallback;
        }

        int key = sprite.GetInstanceID();
        if (OpaqueRects.TryGetValue(key, out Rect cached))
        {
            return cached;
        }

        Rect bounds = fallback;
        try
        {
            int x = Mathf.Clamp(Mathf.FloorToInt(fallback.x), 0, sprite.texture.width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt(fallback.y), 0, sprite.texture.height - 1);
            int width = Mathf.Clamp(Mathf.FloorToInt(fallback.width), 1, sprite.texture.width - x);
            int height = Mathf.Clamp(Mathf.FloorToInt(fallback.height), 1, sprite.texture.height - y);
            Color32[] pixels = sprite.texture.GetPixels32();
            int texWidth = sprite.texture.width;
            int minX = width;
            int minY = height;
            int maxX = -1;
            int maxY = -1;
            for (int row = 0; row < height; row++)
            {
                int texRow = (y + row) * texWidth;
                for (int col = 0; col < width; col++)
                {
                    if (pixels[texRow + x + col].a < 16)
                    {
                        continue;
                    }

                    if (col < minX)
                    {
                        minX = col;
                    }

                    if (row < minY)
                    {
                        minY = row;
                    }

                    if (col > maxX)
                    {
                        maxX = col;
                    }

                    if (row > maxY)
                    {
                        maxY = row;
                    }
                }
            }

            if (maxX >= minX && maxY >= minY)
            {
                bounds = new Rect(x + minX, y + minY, maxX - minX + 1, maxY - minY + 1);
            }
        }
        catch
        {
            bounds = fallback;
        }

        OpaqueRects[key] = bounds;
        return bounds;
    }

    private static IEnumerator Pump()
    {
        _pumping = true;
        ClearLowResCache();
        while (Pending.Count > 0)
        {
            IconRequest request = Pending.Dequeue();
            yield return Load(request);
            Queued.Remove(CacheKey(request.TemplateId, request.Preset, request.Sharp));
        }

        _pumping = false;
    }

    private static IEnumerator Load(IconRequest request)
    {
        string templateId = request.TemplateId;
        string key = CacheKey(templateId, request.Preset, request.Sharp);
        if (request.Sharp)
        {
            Sprite filed = LoadSharp(key);
            if (filed != null)
            {
                Keep(key, filed);
                yield break;
            }
        }

        Item item = null;
        try
        {
            ItemFactory factory = Singleton<ItemFactory>.Instance;
            if (factory == null)
            {
                yield break;
            }

            item = request.Preset ? factory.GetPresetItem(templateId) : factory.CreateItem(MongoID.Generate(false), templateId, null);
            if (item == null)
            {
                NoteMiss(key, false);
                yield break;
            }

            if (request.Preset && !HasAttachedMods(item))
            {
                Plugin.Log.LogWarning($"[BattlePass] Default build missing for {templateId}; showing the receiver.");
            }

            RememberDescription(templateId, item);
        }
        catch (Exception exception)
        {
            bool missing = exception.Message != null
                           && exception.Message.IndexOf("Cannot find template", StringComparison.OrdinalIgnoreCase) >= 0;
            Plugin.Log.LogWarning($"[BattlePass] Icon load failed for {templateId}: {exception.Message}");
            NoteMiss(key, missing);
            yield break;
        }

        bool capture = request.Preset && HasAttachedMods(item);
        var slot = new IconSlot();
        if (request.Sharp)
        {
            int scale = SharpScale(item);
            yield return RenderSprite(item, templateId, false, scale, slot);
            if (slot.Sprite == null || LongSide(slot.Sprite) < SharpMin)
            {
                slot.Sprite = null;
                yield return RenderSprite(item, templateId, true, scale, slot);
            }
        }
        else if (capture)
        {
            yield return RenderSprite(item, templateId, true, RenderScale, slot);
        }
        else
        {
            yield return RequestGameIcon(item, templateId, false, false, slot);
            if (IsBlank(slot.Sprite))
            {
                slot.Sprite = null;
                yield return RenderSprite(item, templateId, false, 2, slot);
            }
        }

        if (IsBlank(slot.Sprite))
        {
            slot.Sprite = PlateBadge(item);
        }

        Sprite sprite = slot.Sprite;
        if (sprite != null && sprite.texture != null)
        {
            if (sprite.texture.filterMode == FilterMode.Point)
            {
                sprite.texture.filterMode = FilterMode.Bilinear;
            }

            Keep(key, sprite);
            if (request.Sharp && LongSide(sprite) >= SharpMin * 0.85f)
            {
                SaveSharp(key, sprite);
            }

            yield break;
        }

        Plugin.Log.LogWarning($"[BattlePass] Icon empty for {templateId}");
        NoteMiss(key, false);
    }

    private static IEnumerator RequestGameIcon(Item item, string templateId, bool capture, bool forced, IconSlot slot)
    {
        ItemIcon icon = null;
        try
        {
            if (capture)
            {
                CaptureBuiltWeapon = true;
                ExpectedTemplateId = templateId;
                ClaimNextRender = true;
            }

            icon = ItemViewFactory.LoadItemIcon(item, RenderScale, forced);
        }
        catch (Exception exception)
        {
            Plugin.Log.LogWarning($"[BattlePass] Icon request failed for {templateId}: {exception.Message}");
        }

        float deadline = Time.unscaledTime + 25f;
        while (icon != null && Time.unscaledTime < deadline)
        {
            Sprite sprite = icon.Sprite;
            if (sprite != null && sprite.texture != null)
            {
                slot.Sprite = sprite;
                break;
            }

            yield return null;
        }

        CaptureBuiltWeapon = false;
        ExpectedTemplateId = null;
        ClaimNextRender = false;
        RestoreBakedIcons();
    }

    private static bool IsBlank(Sprite sprite)
    {
        return sprite == null || sprite.texture == null || IsBlank(sprite.texture, sprite.textureRect);
    }

    private static bool IsBlank(Texture2D texture)
    {
        return texture == null || IsBlank(texture, new Rect(0f, 0f, texture.width, texture.height));
    }

    private static bool IsBlank(Texture2D texture, Rect rect)
    {
        if (texture == null)
        {
            return true;
        }

        int x = Mathf.Clamp(Mathf.FloorToInt(rect.x), 0, texture.width - 1);
        int y = Mathf.Clamp(Mathf.FloorToInt(rect.y), 0, texture.height - 1);
        int width = Mathf.Clamp(Mathf.FloorToInt(rect.width), 1, texture.width - x);
        int height = Mathf.Clamp(Mathf.FloorToInt(rect.height), 1, texture.height - y);
        Color[] pixels;
        try
        {
            pixels = texture.GetPixels(x, y, width, height);
        }
        catch
        {
            return false;
        }

        int visible = 0;
        int step = Mathf.Max(1, pixels.Length / 4000);
        int sampled = 0;
        for (int i = 0; i < pixels.Length; i += step)
        {
            Color pixel = pixels[i];
            sampled++;
            if (pixel.a > 0.08f && pixel.r + pixel.g + pixel.b > 0.12f)
            {
                visible++;
            }
        }

        return sampled == 0 || visible * 100 < sampled;
    }

    private static Sprite PlateBadge(Item item)
    {
        if (!TryArmor(item, out int armorClass, out _))
        {
            return null;
        }

        const int width = 96;
        const int height = 128;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color[width * height];
        Color plate = PlateColor(armorClass);
        Color edge = Color.Lerp(plate, Color.black, 0.45f);
        Color ink = armorClass >= 5 ? new Color(0.98f, 0.95f, 0.9f, 1f) : new Color(0.1f, 0.08f, 0.06f, 1f);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (!InsidePlate(x, y, width, height))
                {
                    continue;
                }

                bool border = !InsidePlate(x, y, width, height, 5);
                pixels[y * width + x] = border ? edge : plate;
            }
        }

        StampDigit(pixels, width, height, Mathf.Clamp(armorClass, 0, 9), ink);
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f);
    }

    private static bool TryArmor(Item item, out int armorClass, out string material)
    {
        armorClass = 0;
        material = "";
        object template = item == null ? null : item.Template;
        if (template == null)
        {
            return false;
        }

        Type type = template.GetType();
        PropertyInfo classProperty = type.GetProperty("armorClass") ?? type.GetProperty("ArmorClass");
        if (classProperty == null)
        {
            return false;
        }

        try
        {
            object value = classProperty.GetValue(template);
            if (value == null)
            {
                return false;
            }

            armorClass = Convert.ToInt32(value);
            PropertyInfo materialProperty = type.GetProperty("ArmorMaterial");
            material = materialProperty?.GetValue(template)?.ToString() ?? "";
            return armorClass > 0;
        }
        catch
        {
            return false;
        }
    }

    private static Color PlateColor(int armorClass)
    {
        switch (armorClass)
        {
            case 2:
                return new Color(0.75f, 0.62f, 0.28f, 1f);
            case 3:
                return new Color(0.36f, 0.62f, 0.34f, 1f);
            case 4:
                return new Color(0.3f, 0.5f, 0.78f, 1f);
            case 5:
                return new Color(0.58f, 0.34f, 0.72f, 1f);
            case 6:
                return new Color(0.75f, 0.28f, 0.24f, 1f);
            default:
                return new Color(0.62f, 0.58f, 0.5f, 1f);
        }
    }

    private static bool InsidePlate(int x, int y, int width, int height, int inset = 0)
    {
        int left = 8 + inset;
        int right = width - 9 - inset;
        int bottom = 6 + inset;
        int top = height - 7 - inset;
        if (x < left || x > right || y < bottom || y > top)
        {
            return false;
        }

        int corner = 14 - inset / 2;
        if (x < left + corner && y > top - corner && (x - left) + (top - y) < corner)
        {
            return false;
        }

        if (x > right - corner && y > top - corner && (right - x) + (top - y) < corner)
        {
            return false;
        }

        return true;
    }

    private static void StampDigit(Color[] pixels, int width, int height, int digit, Color ink)
    {
        string[] rows = DigitRows(digit);
        const int scale = 6;
        int glyphWidth = 5 * scale;
        int glyphHeight = 7 * scale;
        int originX = (width - glyphWidth) / 2;
        int originY = (height - glyphHeight) / 2 - 4;
        for (int row = 0; row < rows.Length; row++)
        {
            string line = rows[row];
            for (int col = 0; col < line.Length; col++)
            {
                if (line[col] != '#')
                {
                    continue;
                }

                for (int dy = 0; dy < scale; dy++)
                {
                    for (int dx = 0; dx < scale; dx++)
                    {
                        int x = originX + col * scale + dx;
                        int y = originY + (rows.Length - 1 - row) * scale + dy;
                        if (x < 0 || y < 0 || x >= width || y >= height)
                        {
                            continue;
                        }

                        pixels[y * width + x] = ink;
                    }
                }
            }
        }
    }

    private static string[] DigitRows(int digit)
    {
        switch (digit)
        {
            case 1:
                return new[] { ".#...", "##...", ".#...", ".#...", ".#...", ".#...", "###.." };
            case 2:
                return new[] { "###..", "#.#..", "..#..", ".#...", "#....", "#....", "###.." };
            case 3:
                return new[] { "###..", "#.#..", "..#..", ".##..", "..#..", "#.#..", "###.." };
            case 4:
                return new[] { "#.#..", "#.#..", "#.#..", "###..", "..#..", "..#..", "..#.." };
            case 5:
                return new[] { "###..", "#....", "#....", "###..", "..#..", "..#..", "###.." };
            case 6:
                return new[] { ".##..", "#....", "#....", "###..", "#.#..", "#.#..", "###.." };
            default:
                return new[] { "###..", "#.#..", "#.#..", "#.#..", "#.#..", "#.#..", "###.." };
        }
    }

    private static float LongSide(Sprite sprite)
    {
        if (sprite == null || sprite.texture == null)
        {
            return 0f;
        }

        return Mathf.Max(sprite.texture.width, sprite.texture.height);
    }

    private static void ClearLowResCache()
    {
        if (_clearedLowResCache)
        {
            return;
        }

        _clearedLowResCache = true;
        try
        {
            string folder = Path.GetDirectoryName(typeof(BattlePassItemIcons).Assembly.Location);
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            string cache = Path.Combine(folder, "icon-cache");
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, true);
            }
        }
        catch (Exception exception)
        {
            Plugin.Log.LogWarning($"[BattlePass] Could not remove the old icon cache: {exception.Message}");
        }
    }

    private static string CacheKey(string templateId, bool preset, bool sharp = false)
    {
        string key = preset ? templateId + "|preset" : templateId;
        return sharp ? key + "|sharp" : key;
    }

    private static int SharpScale(Item item)
    {
        try
        {
            IntVec2 pixels = ItemViewFactory.GetCellPixelSize(item.CalculateCellSize());
            float cell = Mathf.Max(1f, Mathf.Max(pixels.X, pixels.Y));
            return Mathf.Clamp(Mathf.CeilToInt(SharpMin / cell), 2, 8);
        }
        catch
        {
            return 6;
        }
    }

    private static IEnumerator RenderSprite(Item item, string templateId, bool stripBaked, int scale, IconSlot slot)
    {
        Task<Sprite> attempt = null;
        try
        {
            if (stripBaked)
            {
                CaptureBuiltWeapon = true;
                ExpectedTemplateId = templateId;
                ClaimNextRender = true;
            }

            attempt = ItemViewFactory.GetItemSpriteAsync(item, scale);
        }
        catch (Exception exception)
        {
            Plugin.Log.LogWarning($"[BattlePass] Sharp icon failed for {templateId}: {exception.Message}");
        }

        while (attempt != null && !attempt.IsCompleted)
        {
            yield return null;
        }

        try
        {
            if (attempt != null && attempt.Status == TaskStatus.RanToCompletion)
            {
                slot.Sprite = attempt.Result;
            }
        }
        catch (Exception exception)
        {
            Plugin.Log.LogWarning($"[BattlePass] Sharp icon result failed for {templateId}: {exception.Message}");
        }

        CaptureBuiltWeapon = false;
        ExpectedTemplateId = null;
        ClaimNextRender = false;
        RestoreBakedIcons();
    }

    private static string SharpPath(string key)
    {
        string folder = Path.GetDirectoryName(typeof(BattlePassItemIcons).Assembly.Location);
        if (string.IsNullOrEmpty(folder))
        {
            return null;
        }

        string name = key.Replace("|", ".") + ".png";
        return Path.Combine(folder, "sharp-icons", name);
    }

    private static Sprite LoadSharp(string key)
    {
        try
        {
            string path = SharpPath(key);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(path);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (!ImageConversion.LoadImage(texture, bytes, false)
                || Mathf.Max(texture.width, texture.height) < SharpMin * 0.85f
                || IsBlank(texture))
            {
                UnityEngine.Object.Destroy(texture);
                return null;
            }

            return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
        }
        catch (Exception exception)
        {
            Plugin.Log.LogWarning($"[BattlePass] Sharp icon read failed for {key}: {exception.Message}");
            return null;
        }
    }

    private static void SaveSharp(string key, Sprite sprite)
    {
        try
        {
            string path = SharpPath(key);
            if (string.IsNullOrEmpty(path) || sprite == null || sprite.texture == null)
            {
                return;
            }

            Rect rect = sprite.textureRect;
            bool dedicated = rect.width >= sprite.texture.width * 0.9f && rect.height >= sprite.texture.height * 0.9f;
            if (!dedicated)
            {
                return;
            }

            byte[] png = ImageConversion.EncodeToPNG(sprite.texture);
            if (png == null || png.Length == 0)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, png);
        }
        catch (Exception exception)
        {
            Plugin.Log.LogWarning($"[BattlePass] Sharp icon save failed for {key}: {exception.Message}");
        }
    }

    private static void Keep(string key, Sprite sprite)
    {
        Cache[key] = sprite;
        Misses.Remove(key);
    }

    private static bool HasAttachedMods(Item item)
    {
        if (item == null)
        {
            return false;
        }

        bool root = true;
        foreach (Item part in item.GetAllItems())
        {
            if (root)
            {
                root = false;
                continue;
            }

            return part != null;
        }

        return false;
    }

    private static void RememberDescription(string templateId, Item item)
    {
        string text = ReadText(item, "LocalizedDescription", "Description");
        if (text.Length > 220)
        {
            text = text.Substring(0, 217).TrimEnd() + "...";
        }

        Descriptions[templateId] = text;
    }

    private static string ReadText(Item item, params string[] names)
    {
        foreach (string name in names)
        {
            try
            {
                MethodInfo method = item.GetType().GetMethod(
                    name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null);
                if (method != null && method.ReturnType == typeof(string))
                {
                    string value = method.Invoke(item, null) as string;
                    if (IsReadable(value))
                    {
                        return value.Trim();
                    }
                }

                PropertyInfo property = item.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (property != null && property.PropertyType == typeof(string))
                {
                    string value = property.GetValue(item) as string;
                    if (IsReadable(value))
                    {
                        return value.Trim();
                    }
                }
            }
            catch
            {
            }
        }

        return "";
    }

    private static bool IsReadable(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 12)
        {
            return false;
        }

        string trimmed = value.Trim();
        int space = trimmed.IndexOf(' ');
        if (space == 24 && IsHexId(trimmed.Substring(0, 24)))
        {
            return false;
        }

        return trimmed.IndexOf(' ') >= 0 && trimmed.IndexOf("Description", StringComparison.OrdinalIgnoreCase) != 0;
    }

    private static bool IsHexId(string value)
    {
        if (value == null || value.Length != 24)
        {
            return false;
        }

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!hex)
            {
                return false;
            }
        }

        return true;
    }

    private static void NoteMiss(string templateId, bool permanent)
    {
        Misses.TryGetValue(templateId, out Miss miss);
        miss.Attempts++;
        miss.LastTry = Time.unscaledTime;
        miss.Permanent = permanent || miss.Permanent;
        Misses[templateId] = miss;
    }
}
