using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SptBattlePass.Client.Models;
using SptBattlePass.Client.Services;
using UnityEngine;

namespace SptBattlePass.Client.UI;

public sealed class BattlePassPanel
{
    private enum View
    {
        Home,
        Challenges,
        Track,
        Exchange,
        Season,
        Settings
    }

    private enum KeyCapture
    {
        None,
        Widget,
        Open
    }

    private bool _visible;
    private View _view;
    private readonly Vector2[] _viewScroll = new Vector2[6];
    private Vector2 _trackScroll;
    private Vector2 _homeTaskScroll;
    private Vector2 _homeRewardScroll;
    private int _rewardScrollPinned = int.MinValue;
    private bool _rewardDrag;
    private Vector2 _rewardDragOrigin;
    private float _rewardDragScroll;
    private float _openedAt;
    private string _drawError;
    private float _layoutWidth = 900f;
    private int _lastTickets = -1;
    private float _ticketFlashUntil;
    private BattlePassStatusDto _status;
    private string _error;
    private bool _loading = true;
    private bool _buying;
    private string _shopNotice;
    private bool _spinning;
    private bool _spinRevealed;
    private float _spinFrom;
    private float _spinTravel;
    private float _spinStarted;
    private float _wheelAngle;
    private SpinResultDto _spinResult;
    private Texture2D _wheelDisc;
    private Texture2D _wheelHub;
    private Texture2D _wheelPointer;
    private Texture2D _wheelStand;
    private string _wheelKey;
    private bool _wheelTextBaked;
    private string _hoverTpl;
    private bool _hoverPreset;
    private string _hoverCaption;
    private Vector2 _hoverMouse;
    private KeyCapture _capture;
    private GUIStyle _title;
    private GUIStyle _header;
    private GUIStyle _body;
    private GUIStyle _small;
    private GUIStyle _smallWrap;
    private GUIStyle _button;
    private GUIStyle _tabOn;
    private GUIStyle _tabOff;
    private GUIStyle _sheetTabOn;
    private GUIStyle _sheetTabOff;
    private GUIStyle _hint;
    private GUIStyle _levelNum;
    private GUIStyle _levelMark;
    private GUIStyle _levelMarkOn;
    private GUIStyle _heroName;
    private GUIStyle _link;
    private GUIStyle _btnBuy;
    private GUIStyle _btnClose;
    private GUIStyle _stateComplete;
    private GUIStyle _stateProgress;
    private GUIStyle _stateIdle;
    private GUIStyle _cardStyle;
    private GUIStyle _missionStyle;
    private GUIStyle _missionName;
    private GUIStyle _missionCount;
    private GUIStyle _need;
    private GUIStyle _notice;
    private GUIStyle _wedgeLabel;
    private GUIStyle _ticket;
    private GUIStyle _ticketUnit;
    private GUIStyle _centerHeader;
    private GUIStyle _centerSmall;
    private GUIStyle _plateLabel;
    private GUIStyle _centerClaimed;
    private GUIStyle _centerReady;
    private GUIStyle _centerLocked;
    private GUIStyle _account;
    private GUIStyle _accentComplete;
    private GUIStyle _accentProgress;
    private GUIStyle _accentIdle;
    private Texture2D _panelBg;
    private Texture2D _cardBg;
    private Texture2D _accent;
    private Texture2D _premiumPlate;
    private Texture2D _freePlate;
    private Texture2D _rowBg;
    private Texture2D _iconBg;
    private Texture2D _barBg;
    private Texture2D _barFill;
    private Texture2D _barComplete;
    private Texture2D _barIdle;

    public bool IsVisible => _visible;

    public void Toggle()
    {
        if (_visible)
        {
            Hide();
        }
        else
        {
            Show();
        }
    }

    public void Show()
    {
        _visible = true;
        _openedAt = Time.unscaledTime;
        _shopNotice = null;
        SoundUtil.Play("ButtonClick", "TabButton");
        Plugin.Instance.RefreshStatus();
    }

    public void Hide()
    {
        if (_visible && Time.unscaledTime - _openedAt <= 0.5f)
        {
            return;
        }

        _visible = false;
        _capture = KeyCapture.None;
        SoundUtil.Play("MenuEscape", "ButtonClick");
    }

    public void HandleEscape()
    {
        if (!_visible || Time.unscaledTime - _openedAt <= 0.5f)
        {
            return;
        }

        if (_view != View.Home)
        {
            _view = View.Home;
            SoundUtil.Play("MenuEscape", "ButtonClick");
            return;
        }

        Hide();
    }

    private bool OpeningClick => Time.unscaledTime - _openedAt <= 0.4f;

    public void SetStatus(BattlePassStatusDto status)
    {
        _status = status;
        _loading = false;
        _error = null;
        PrefetchTrackIcons();
        PrefetchHeroIcon();
        PrefetchShopIcons();
        PrefetchCratePreviewIcons();
    }

    public void SetError(string message)
    {
        _error = message;
        _loading = false;
    }

    public void SetLoading()
    {
        _loading = true;
        _error = null;
    }

    public void SetBuying(bool buying)
    {
        _buying = buying;
    }

    public void SetShopNotice(string message)
    {
        _shopNotice = message;
    }

    public void Draw()
    {
        if (!_visible)
        {
            return;
        }

        EnsureStyles();
        AdvanceWheel();
        _hoverTpl = null;
        _hoverPreset = false;
        _hoverCaption = null;
        const float margin = 28f;
        const float bottom = 84f;
        var window = new Rect(
            Mathf.Round(margin),
            Mathf.Round(margin),
            Mathf.Floor(Screen.width - margin * 2f),
            Mathf.Floor(Screen.height - margin - bottom));
        _layoutWidth = window.width - 56f;

        Event ev = Event.current;
        if (_capture != KeyCapture.None && ev != null && ev.type == EventType.KeyDown)
        {
            if (ev.keyCode != KeyCode.None && ev.keyCode != KeyCode.Escape)
            {
                var entry = _capture == KeyCapture.Widget
                    ? BattlePassSettings.WidgetKey
                    : BattlePassSettings.OpenKey;
                if (entry != null)
                {
                    entry.Value = ev.keyCode;
                    SoundUtil.Play("ButtonClick", "TabButton");
                }
            }

            _capture = KeyCapture.None;
            ev.Use();
        }

        if (ev != null
            && (ev.type == EventType.MouseDown
                || ev.type == EventType.MouseUp
                || ev.type == EventType.ScrollWheel))
        {
            // The character tab sits under this full-screen sheet. The click that
            // opens the panel is still in the IMGUI queue and would hit X CLOSE.
            if (OpeningClick)
            {
                GUIUtility.hotControl = 0;
                ev.Use();
            }
            else if (!window.Contains(ev.mousePosition))
            {
                if (ev.type == EventType.MouseDown && ev.button == 0)
                {
                    Hide();
                }

                ev.Use();
                if (!_visible)
                {
                    return;
                }
            }
        }

        Matrix4x4 previousMatrix = GUI.matrix;
        Color previousGui = GUI.color;
        int previousDepth = GUI.depth;
        bool areaOpen = false;
        bool scrollOpen = false;
        try
        {
        GUI.matrix = Matrix4x4.identity;
        GUI.color = Color.white;
        GUI.depth = -2000;
        TarkovUi.UseScrollBars();
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), TarkovUi.Tex(new Color(0f, 0f, 0f, 0.94f)));
        Texture2D scene = TarkovUi.Scene(_status?.SeasonId);
        if (scene != null)
        {
            GUI.DrawTexture(window, scene, ScaleMode.ScaleAndCrop);
            GUI.DrawTexture(window, TarkovUi.Tex(new Color(0.012f, 0.014f, 0.018f, 0.72f)));
        }
        else
        {
            GUI.DrawTexture(window, TarkovUi.Tex(new Color(0.027f, 0.027f, 0.03f, 1f)));
        }

        WinCelebration.Draw(window);
        TarkovUi.Outline(window, new Color(1f, 1f, 1f, 0.07f), 1f);

        float footer = 26f;
        GUILayout.BeginArea(new Rect(window.x + 28f, window.y + 16f, window.width - 56f, window.height - 16f - footer));
        areaOpen = true;
        DrawArenaHeader();
        if (!string.IsNullOrEmpty(_shopNotice))
        {
            GUILayout.Space(4f);
            GUILayout.Label(_shopNotice, _notice);
        }

        GUILayout.Space(16f);
        if (_loading)
        {
            GUILayout.Label("Fetching battle pass...", _body);
        }
        else if (!string.IsNullOrEmpty(_error))
        {
            GUILayout.Label(_error, _body);
        }
        else if (_status == null)
        {
            GUILayout.Label("No battle pass data.", _body);
        }
        else if (_view == View.Home)
        {
            GUILayout.Space(8f);
            DrawArenaHome(_status, window.height - 16f - footer);
        }
        else
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("BACK", _button, GUILayout.Width(90f), GUILayout.Height(30f)))
            {
                _view = View.Home;
                SoundUtil.Play("ButtonClick", "TabButton");
            }

            GUILayout.Space(12f);
            GUILayout.Label(PageTitle(), _header, GUILayout.Height(30f));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Space(10f);

            if (_view == View.Track)
            {
                DrawTrack(_status);
            }
            else
            {
                int scrollIndex = (int)_view;
                _viewScroll[scrollIndex] = TarkovUi.Scroll(_viewScroll[scrollIndex], false, false);
                scrollOpen = true;
                if (_view == View.Challenges)
                {
                    DrawChallengeBoard(_status);
                }
                else if (_view == View.Exchange)
                {
                    DrawWheel();
                }
                else if (_view == View.Season)
                {
                    DrawSeason(_status);
                }
                else
                {
                    DrawSettings();
                }

                GUILayout.EndScrollView();
                scrollOpen = false;
            }
        }

        GUILayout.EndArea();
        areaOpen = false;
        GUI.Label(new Rect(window.x + 28f, window.yMax - footer, window.width - 56f, 18f), "[ESC]  CLOSE", _hint);
        DrawItemInspect();
        }
        catch (Exception exception)
        {
            try
            {
                if (scrollOpen)
                {
                    GUILayout.EndScrollView();
                }

                if (areaOpen)
                {
                    GUILayout.EndArea();
                }
            }
            catch
            {
            }

            if (_drawError != exception.Message)
            {
                _drawError = exception.Message;
                Plugin.Log.LogError("[BattlePass] Panel draw failed: " + exception);
            }
        }
        finally
        {
            TarkovUi.RestoreScrollBars();
            GUI.matrix = previousMatrix;
            GUI.color = previousGui;
            GUI.depth = previousDepth;
        }
    }

    private static void DrawTracked(string text, GUIStyle style, float gap)
    {
        var tight = new GUIStyle(style)
        {
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0)
        };
        GUILayout.BeginHorizontal();
        for (int i = 0; i < text.Length; i++)
        {
            char character = text[i];
            if (character == ' ')
            {
                GUILayout.Space(10f);
                continue;
            }

            string letter = character.ToString();
            float width = tight.CalcSize(new GUIContent(letter)).x;
            GUILayout.Label(letter, tight, GUILayout.Width(Mathf.Max(8f, width)), GUILayout.Height(36f));
            if (i < text.Length - 1 && text[i + 1] != ' ')
            {
                GUILayout.Space(gap);
            }
        }

        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    private void DrawArenaHeader()
    {
        string season = _status?.SeasonName ?? "Loading season...";
        if (!string.IsNullOrEmpty(_status?.SeasonThemeName))
        {
            season += "   ·   " + _status.SeasonThemeName;
        }

        GUILayout.BeginHorizontal();
        if (_view != View.Home)
        {
            if (GUILayout.Button("BACK", _btnBuy, GUILayout.Width(120f), GUILayout.Height(40f)))
            {
                _view = View.Home;
                SoundUtil.Play("ButtonClick", "TabButton");
            }

            GUILayout.Space(16f);
        }

        GUILayout.BeginVertical(GUILayout.Width(520f));
        DrawTracked("BATTLE PASS", _title, 3f);
        if (GUILayout.Button(season.ToUpperInvariant(), _link, GUILayout.Height(20f)))
        {
            _view = View.Season;
        }

        GUILayout.EndVertical();
        GUILayout.FlexibleSpace();
        if (_status != null)
        {
            GUILayout.Label(_status.Tickets.ToString("N0"), _levelNum, GUILayout.Height(48f));
            GUILayout.Space(8f);
            GUILayout.Label("TICKETS", _small, GUILayout.Height(48f));
            GUILayout.Space(18f);
        }

        if (ShowDebugTools)
        {
            DrawDebugButtons(120f);
        }

        if (GUILayout.Button("SETTINGS", _button, GUILayout.Width(120f), GUILayout.Height(34f)))
        {
            _view = View.Settings;
            SoundUtil.Play("ButtonClick", "TabButton");
        }

        GUILayout.Space(8f);
        if (GUILayout.Button("WHEEL", _btnBuy, GUILayout.Width(160f), GUILayout.Height(34f)))
        {
            _view = View.Exchange;
            SoundUtil.Play("ButtonClick", "TabButton");
        }

        GUILayout.EndHorizontal();
    }

    private void DrawArenaHome(BattlePassStatusDto status, float bodyHeight)
    {
        GUILayout.BeginHorizontal();
        DrawArenaProgress(status);
        GUILayout.FlexibleSpace();
        DrawArenaHero(status);
        GUILayout.FlexibleSpace();
        DrawArenaSummary(status);
        GUILayout.EndHorizontal();
        GUILayout.Space(12f);
        float taskHeight = Mathf.Clamp(bodyHeight - 658f, 260f, 470f);
        _homeTaskScroll = TarkovUi.Scroll(
            _homeTaskScroll,
            false,
            false,
            GUILayout.Height(taskHeight));
        try
        {
            DrawChallengeBoard(status);
        }
        finally
        {
            GUILayout.EndScrollView();
        }

        GUILayout.Space(8f);
        DrawArenaCarousel(status);
    }

    private void DrawArenaProgress(BattlePassStatusDto status)
    {
        int level = Math.Max(0, status.TrackLevel);
        int max = Math.Max(0, status.TrackMaxLevel);
        bool cache = max > 0 && level >= max && status.TrackXpForLevel > 0;
        int into = Math.Max(0, status.TrackXpIntoLevel);
        int need = Math.Max(1, status.TrackXpForLevel);
        NextReward(status, out string nextName, out _, out _, out _);

        GUILayout.BeginVertical(GUILayout.Width(420f));
        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical(_cardStyle, GUILayout.Width(92f), GUILayout.Height(78f));
        GUILayout.Label(level.ToString(), _levelNum);
        GUILayout.EndVertical();
        if (Event.current != null && Event.current.type == EventType.Repaint)
        {
            Rect badge = GUILayoutUtility.GetLastRect();
            GUI.DrawTexture(new Rect(badge.x, badge.y, 3f, badge.height), _accent);
        }
        GUILayout.Space(14f);
        GUILayout.BeginVertical();
        GUILayout.Label(cache ? "NEXT CACHE" : "NEXT LEVEL", _small);
        GUILayout.Label($"{into:N0}   /   {need:N0}    EXP", _body);
        GUILayout.Space(6f);
        float fraction = status.TrackXpForLevel > 0 ? Mathf.Clamp01(into / (float)need) : level > 0 ? 1f : 0f;
        Rect bar = GUILayoutUtility.GetRect(1f, 6f, GUILayout.ExpandWidth(true));
        if (Event.current != null && Event.current.type == EventType.Repaint)
        {
            GUI.DrawTexture(bar, _barBg);
            if (fraction > 0f)
            {
                GUI.DrawTexture(new Rect(bar.x, bar.y, Mathf.Max(2f, bar.width * fraction), bar.height), _barFill);
            }
        }

        GUILayout.Space(4f);
        GUILayout.Label(string.IsNullOrEmpty(nextName) ? "Season complete" : nextName, _notice);
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
        DrawUpNext(status);
        GUILayout.EndVertical();
    }

    private void DrawArenaHero(BattlePassStatusDto status)
    {
        NextReward(status, out string name, out string tpl, out bool locked, out bool preset);
        if (string.IsNullOrEmpty(name))
        {
            name = "Season cache";
        }

        const float maxSide = 150f;
        float drawWidth = maxSide;
        float drawHeight = maxSide;
        Sprite portraitSprite = null;
        if (!string.IsNullOrEmpty(tpl))
        {
            BattlePassItemIcons.Request(tpl, preset, true);
            portraitSprite = BattlePassItemIcons.Get(tpl, preset, true);
            if (portraitSprite != null)
            {
                Rect pixels = BattlePassItemIcons.OpaqueRect(portraitSprite);
                float aspect = pixels.height > 1f ? pixels.width / pixels.height : 1f;
                if (aspect >= 1f)
                {
                    drawHeight = maxSide / Mathf.Max(0.2f, aspect);
                }
                else
                {
                    drawWidth = maxSide * aspect;
                }
            }
        }

        GUILayout.BeginVertical(GUILayout.Width(maxSide), GUILayout.ExpandWidth(false));
        GUILayout.Label("NEXT LEVEL REWARD", _centerSmall, GUILayout.Width(maxSide));
        GUILayout.Space(6f);
        Rect portrait = GUILayoutUtility.GetRect(
            drawWidth,
            drawHeight,
            GUILayout.Width(drawWidth),
            GUILayout.Height(drawHeight),
            GUILayout.ExpandWidth(false),
            GUILayout.ExpandHeight(false));
        Color tint = locked ? new Color(1f, 1f, 1f, 0.85f) : Color.white;
        if (portraitSprite != null)
        {
            BattlePassItemIcons.Draw(portrait, portraitSprite, tint, true);
            if (Event.current != null && portrait.Contains(Event.current.mousePosition))
            {
                _hoverTpl = tpl;
                _hoverPreset = preset;
                _hoverCaption = name;
                _hoverMouse = Event.current.mousePosition;
            }
        }
        else if (!string.IsNullOrEmpty(tpl) && _accent != null && BattlePassItemIcons.IsLoading(tpl, preset, true) && Event.current != null && Event.current.type == EventType.Repaint)
        {
            float pulse = 0.22f + 0.28f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f));
            Color previous = GUI.color;
            GUI.color = new Color(0.85f, 0.65f, 0.15f, pulse);
            GUI.DrawTexture(new Rect(portrait.x + 8f, portrait.y + 8f, portrait.width - 16f, portrait.height - 16f), _accent);
            GUI.color = previous;
        }
        else
        {
            TicketArt.Draw(portrait);
        }

        GUILayout.Space(4f);
        GUILayout.Label(name, _heroName, GUILayout.Width(maxSide));
        GUILayout.EndVertical();
    }

    private void DrawArenaSummary(BattlePassStatusDto status)
    {
        int level = Math.Max(0, status.TrackLevel);
        int max = Math.Max(1, status.TrackMaxLevel);
        int earned = CountTrackRewards(status, claimedOnly: true);
        int rewards = Math.Max(1, CountTrackRewards(status, claimedOnly: false));

        GUILayout.BeginVertical(GUILayout.Width(280f));
        DrawStatRow("Pass level", max > 0 ? $"{level} / {max}" : level.ToString());
        DrawStatRow("Premium", status.Premium ? "Unlocked" : "Locked");
        DrawStatRow("Claimed", $"{earned} / {rewards}");
        DrawStatRow("Days left", Math.Max(0, status.DaysRemaining).ToString());
        GUILayout.Space(16f);
        if (!status.Premium)
        {
            GUI.enabled = !_buying;
            string caption = status.PremiumCost > 0 ? $"UNLOCK   {status.PremiumCost:N0} RUB" : "UNLOCK PREMIUM";
            if (ShowDebugTools)
            {
                if (GUILayout.Button("UNLOCK (DEBUG)", _btnBuy, GUILayout.Height(36f)))
                {
                    Plugin.Instance.UnlockPremium(true);
                }
            }
            else if (GUILayout.Button(caption, _btnBuy, GUILayout.Height(36f)))
            {
                Plugin.Instance.UnlockPremium(false);
            }

            GUI.enabled = true;
        }

        GUILayout.EndVertical();
    }

    private void DrawArenaCarousel(BattlePassStatusDto status)
    {
        List<TrackTierStatusDto> tiers = status.Track;
        int extra = status.TrackMaxLevel > 0 ? 1 : 0;
        int count = (tiers?.Count ?? 0) + extra;
        if (count == 0)
        {
            GUILayout.Label("No track rewards this season.", _body);
            return;
        }

        const float gap = 8f;
        const float gutter = 84f;
        const float cardWidth = 132f;
        const float rowHeight = 228f;
        float contentWidth = count * (cardWidth + gap);
        float viewWidth = Mathf.Max(cardWidth, _layoutWidth - gutter);
        int focus = status.TrackMaxLevel > 0 && status.TrackLevel >= status.TrackMaxLevel
            ? count - 1
            : Mathf.Clamp(status.TrackLevel, 0, count - 1);
        if (_rewardScrollPinned != status.TrackLevel)
        {
            _homeRewardScroll.x = Mathf.Max(0f, focus * (cardWidth + gap) - (cardWidth + gap) * 2f);
            _rewardScrollPinned = status.TrackLevel;
        }

        GUILayout.BeginHorizontal();
        DrawLaneGutter();
        Rect rewardView = GUILayoutUtility.GetRect(viewWidth, rowHeight, GUILayout.Width(viewWidth), GUILayout.Height(rowHeight));
        float rewardMax = Mathf.Max(0f, contentWidth - (rewardView.width > 1f ? rewardView.width : viewWidth));
        PanRewardRow(rewardView, rewardMax);
        _homeRewardScroll = TarkovUi.BeginHiddenScroll(rewardView, _homeRewardScroll, new Rect(0f, 0f, contentWidth, rowHeight));
        GUILayout.BeginArea(new Rect(0f, 0f, contentWidth, rowHeight));
        GUILayout.BeginHorizontal(GUILayout.Width(contentWidth), GUILayout.MinWidth(contentWidth), GUILayout.ExpandWidth(false));
        for (int index = 0; index < count; index++)
        {
            GUILayout.Space(gap);

            if (tiers != null && index < tiers.Count)
            {
                bool current = status.TrackLevel < status.TrackMaxLevel && tiers[index].Level == status.TrackLevel + 1;
                DrawArenaCard(tiers[index], current, cardWidth);
            }
            else
            {
                DrawArenaCacheCard(status, status.TrackLevel >= status.TrackMaxLevel, cardWidth);
            }
        }

        GUILayout.EndHorizontal();
        GUILayout.EndArea();
        GUI.EndScrollView();
        GUILayout.EndHorizontal();
    }

    private void PanRewardRow(Rect view, float maxScroll)
    {
        Event e = Event.current;
        if (e == null)
        {
            return;
        }

        if (e.type == EventType.ScrollWheel && view.Contains(e.mousePosition))
        {
            float delta = Mathf.Abs(e.delta.x) > Mathf.Abs(e.delta.y) ? e.delta.x : e.delta.y;
            _homeRewardScroll.x = Mathf.Clamp(_homeRewardScroll.x + delta * 42f, 0f, maxScroll);
            e.Use();
            return;
        }

        if (e.type == EventType.MouseDown && e.button == 0 && view.Contains(e.mousePosition))
        {
            _rewardDrag = true;
            _rewardDragOrigin = e.mousePosition;
            _rewardDragScroll = _homeRewardScroll.x;
            return;
        }

        if (e.type == EventType.MouseDrag && e.button == 0 && _rewardDrag)
        {
            _homeRewardScroll.x = Mathf.Clamp(_rewardDragScroll + (_rewardDragOrigin.x - e.mousePosition.x), 0f, maxScroll);
            e.Use();
            return;
        }

        if (e.type == EventType.MouseUp && e.button == 0)
        {
            _rewardDrag = false;
        }
    }

    private void DrawArenaCard(TrackTierStatusDto tier, bool current, float width)
    {
        GUILayout.BeginVertical(GUILayout.Width(width), GUILayout.MinWidth(width), GUILayout.MaxWidth(width), GUILayout.ExpandWidth(false));
        GUILayout.Label(tier.Level.ToString(), current ? _levelMarkOn : _levelMark);
        GUILayout.BeginVertical(_cardStyle, GUILayout.Width(width));
        DrawRewardSlot(tier.Premium, tier.Reached && tier.Premium != null && !tier.Premium.Locked, true, false);
        GUILayout.Space(8f);
        DrawRewardSlot(tier.Free, tier.Reached, false, false);
        GUILayout.EndVertical();
        if (current && Event.current != null && Event.current.type == EventType.Repaint)
        {
            TarkovUi.Outline(GUILayoutUtility.GetLastRect(), TarkovUi.Amber, 2f);
        }

        GUILayout.EndVertical();
    }

    private void DrawLaneGutter()
    {
        const float iconRow = 52f;
        GUILayout.BeginVertical(GUILayout.Width(84f));
        GUILayout.Label(" ", _levelMark);
        GUILayout.Space(10f);
        DrawLaneMarker(true, iconRow);
        GUILayout.Label(" ", _centerClaimed);
        GUILayout.Space(8f);
        DrawLaneMarker(false, iconRow);
        GUILayout.Label(" ", _centerClaimed);
        GUILayout.EndVertical();
    }

    private void DrawLaneMarker(bool premium, float rowHeight)
    {
        GUILayout.BeginVertical(GUILayout.Width(84f), GUILayout.Height(rowHeight));
        GUILayout.FlexibleSpace();
        DrawLanePlate(premium);
        GUILayout.FlexibleSpace();
        GUILayout.EndVertical();
    }

    private void DrawRewardSlot(TrackRewardStatusDto reward, bool unlocked, bool premium, bool showPlate)
    {
        bool claimed = reward != null && reward.Claimed;
        bool locked = reward == null || !unlocked || reward.Locked;
        string state = reward == null
            ? "—"
            : claimed
                ? "CLAIMED"
                : locked
                    ? "LOCK"
                    : "READY";
        GUIStyle stateStyle = claimed ? _centerClaimed : locked ? _centerLocked : _centerReady;

        if (showPlate)
        {
            DrawLanePlate(premium);
        }

        Color previous = GUI.color;
        if (claimed)
        {
            GUI.color = new Color(1f, 1f, 1f, 0.55f);
        }
        else if (locked)
        {
            GUI.color = new Color(1f, 1f, 1f, 0.4f);
        }

        const float iconSize = 52f;
        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        Rect icon = GUILayoutUtility.GetRect(iconSize, iconSize, GUILayout.Width(iconSize), GUILayout.Height(iconSize));
        DrawLaneWell(icon, premium);
        if (reward != null && !string.IsNullOrEmpty(reward.Tpl))
        {
            DrawItemIconAt(icon, reward.Tpl, Color.white, reward.Name, true, false, reward.Preset);
        }
        else if (reward != null && reward.Tickets > 0)
        {
            TicketArt.Draw(new Rect(icon.x + 6f, icon.y + 14f, icon.width - 12f, icon.height - 28f));
        }

        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUI.color = previous;
        if (Event.current != null && Event.current.type == EventType.Repaint)
        {
            TarkovUi.Outline(icon, premium ? TarkovUi.Amber : new Color(0.62f, 0.74f, 0.82f, 1f), 1.5f);
        }

        GUILayout.Label(state, stateStyle);
    }

    private void DrawLanePlate(bool premium)
    {
        Rect bar = GUILayoutUtility.GetRect(10f, 16f, GUILayout.ExpandWidth(true));
        Texture2D plate = premium ? _premiumPlate : _freePlate;
        Color previous = GUI.color;
        GUI.color = Color.white;
        if (plate != null && Event.current != null && Event.current.type == EventType.Repaint)
        {
            GUI.DrawTexture(bar, plate);
        }

        GUI.Label(bar, premium ? "PREMIUM" : "FREE", _plateLabel);
        GUI.color = previous;
    }

    private void DrawLaneWell(Rect icon, bool premium)
    {
        Texture2D plate = premium ? _premiumPlate : _freePlate;
        if (plate == null)
        {
            return;
        }

        Color previous = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, premium ? 0.42f : 0.28f);
        GUI.DrawTexture(icon, plate);
        GUI.color = previous;
    }

    private void DrawArenaCacheCard(BattlePassStatusDto status, bool current, float width)
    {
        GUILayout.BeginVertical(GUILayout.Width(width), GUILayout.MinWidth(width), GUILayout.MaxWidth(width), GUILayout.ExpandWidth(false));
        GUILayout.Label("CACHE", current ? _levelMarkOn : _levelMark);
        GUILayout.BeginVertical(_cardStyle, GUILayout.Width(width));
        Color previous = GUI.color;
        if (!current)
        {
            GUI.color = new Color(1f, 1f, 1f, 0.4f);
        }

        DrawCacheIcons(status?.Cache, width);
        GUI.color = previous;
        GUILayout.Label(current ? "NOW" : "LOCK", current ? _centerReady : _centerLocked);
        GUILayout.EndVertical();
        if (current && Event.current != null && Event.current.type == EventType.Repaint)
        {
            TarkovUi.Outline(GUILayoutUtility.GetLastRect(), TarkovUi.Amber, 2f);
        }

        GUILayout.EndVertical();
    }

    private void DrawUpNext(BattlePassStatusDto status)
    {
        BattlePassChallengeDto challenge = NextChallenge(status);
        if (challenge == null)
        {
            return;
        }

        GUILayout.Space(8f);
        string bucket = string.Equals(challenge.Category, "weekly", StringComparison.OrdinalIgnoreCase) ? "WEEKLY" : "DAILY";
        int progress = Math.Max(0, challenge.Progress);
        int target = Math.Max(1, challenge.Target);
        if (GUILayout.Button($"UP NEXT   {bucket}   {challenge.Name}   {progress} / {target}", _link, GUILayout.Height(22f)))
        {
            _view = View.Challenges;
            SoundUtil.Play("ButtonClick", "TabButton");
        }
    }

    private static BattlePassChallengeDto NextChallenge(BattlePassStatusDto status)
    {
        return ClosestOpen(status?.Challenges?.Daily) ?? ClosestOpen(status?.Challenges?.Weekly);
    }

    private static BattlePassChallengeDto ClosestOpen(List<BattlePassChallengeDto> challenges)
    {
        BattlePassChallengeDto best = null;
        float bestFraction = -1f;
        int bestRemaining = int.MaxValue;
        if (challenges == null)
        {
            return null;
        }

        foreach (BattlePassChallengeDto challenge in challenges)
        {
            if (challenge == null || challenge.Completed)
            {
                continue;
            }

            int target = Math.Max(1, challenge.Target);
            int progress = Math.Max(0, Math.Min(challenge.Progress, target));
            int remaining = target - progress;
            float fraction = progress / (float)target;
            if (best == null
                || fraction > bestFraction
                || (Mathf.Approximately(fraction, bestFraction) && remaining < bestRemaining))
            {
                best = challenge;
                bestFraction = fraction;
                bestRemaining = remaining;
            }
        }

        return best;
    }

    private void DrawCacheIcons(List<CratePreviewItemDto> items, float width)
    {
        if (items == null || items.Count == 0)
        {
            return;
        }

        float icon = Mathf.Clamp(Mathf.Floor((width - 28f) * 0.5f), 36f, 56f);
        for (int index = 0; index < items.Count; index += 2)
        {
            if (index > 0)
            {
                GUILayout.Space(4f);
            }

            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            DrawCacheIcon(items[index], icon);
            if (index + 1 < items.Count)
            {
                GUILayout.Space(4f);
                DrawCacheIcon(items[index + 1], icon);
            }

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }
    }

    private void DrawCacheIcon(CratePreviewItemDto item, float size)
    {
        if (item == null || string.IsNullOrEmpty(item.Tpl))
        {
            return;
        }

        string caption = item.Count > 1 ? $"{item.Name} x{item.Count}" : item.Name;
        Rect icon = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));
        DrawItemIconAt(icon, item.Tpl, Color.white, caption, true, true, item.Preset);
    }

    private void DrawStatLink(string label, string value, View view)
    {
        GUILayout.BeginHorizontal(GUILayout.Width(400f));
        if (GUILayout.Button(label, _link, GUILayout.Width(180f), GUILayout.Height(24f)))
        {
            _view = view;
            SoundUtil.Play("ButtonClick", "TabButton");
        }

        GUILayout.FlexibleSpace();
        GUILayout.Label(value, _body, GUILayout.Height(24f));
        GUILayout.EndHorizontal();
    }

    private static string TaskLine(List<BattlePassChallengeDto> challenges)
    {
        int total = challenges?.Count ?? 0;
        if (total == 0)
        {
            return "—";
        }

        return $"{CountCompleted(challenges)} / {total}";
    }

    private static int CountTrackRewards(BattlePassStatusDto status, bool claimedOnly)
    {
        if (status?.Track == null)
        {
            return 0;
        }

        int count = 0;
        foreach (TrackTierStatusDto tier in status.Track)
        {
            if (tier == null)
            {
                continue;
            }

            if (CountsReward(tier.Free, claimedOnly))
            {
                count++;
            }

            if (CountsReward(tier.Premium, claimedOnly))
            {
                count++;
            }
        }

        return count;
    }

    private static bool CountsReward(TrackRewardStatusDto reward, bool claimedOnly)
    {
        if (reward == null)
        {
            return false;
        }

        if (string.IsNullOrEmpty(reward.Name) && string.IsNullOrEmpty(reward.Tpl) && reward.Tickets <= 0)
        {
            return false;
        }

        return !claimedOnly || reward.Claimed;
    }

    private static TrackRewardStatusDto CardReward(TrackTierStatusDto tier)
    {
        if (!string.IsNullOrEmpty(tier?.Premium?.Tpl))
        {
            return tier.Premium;
        }

        if (!string.IsNullOrEmpty(tier?.Free?.Tpl))
        {
            return tier.Free;
        }

        if (tier?.Free != null && tier.Free.Tickets > 0)
        {
            return tier.Free;
        }

        return tier?.Premium ?? tier?.Free;
    }

    private static void NextReward(BattlePassStatusDto status, out string name, out string tpl, out bool locked, out bool preset)
    {
        name = null;
        tpl = null;
        locked = false;
        preset = false;
        if (status?.Track == null)
        {
            return;
        }

        foreach (TrackTierStatusDto tier in status.Track)
        {
            if (tier == null || tier.Level <= status.TrackLevel)
            {
                continue;
            }

            TrackRewardStatusDto reward = CardReward(tier);
            if (reward == null)
            {
                continue;
            }

            name = reward.Name;
            tpl = reward.Tpl;
            locked = !tier.Reached || reward.Locked;
            preset = reward.Preset;
            return;
        }

        if (status.TrackMaxLevel > 0 && status.TrackLevel >= status.TrackMaxLevel)
        {
            name = "Season cache";
            locked = false;
        }
    }

    private string PageTitle()
    {
        switch (_view)
        {
            case View.Challenges:
                return "TASKS";
            case View.Track:
                return "TRACK";
            case View.Exchange:
                return "WHEEL";
            case View.Season:
                return "SEASON";
            case View.Settings:
                return "SETTINGS";
            default:
                return "BATTLE PASS";
        }
    }

    private void DrawHeader()
    {
        string season = _status?.SeasonName ?? "Loading season...";
        if (!string.IsNullOrEmpty(_status?.SeasonThemeName))
        {
            season += "  ·  " + _status.SeasonThemeName;
        }

        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical();
        GUILayout.Label("BATTLE PASS", _title);
        GUILayout.Label(season, _small);
        GUILayout.EndVertical();
        GUILayout.FlexibleSpace();
        if (_status != null)
        {
            DrawTicketChip(_status.Tickets);
            GUILayout.Space(16f);
        }

        if (ShowDebugTools)
        {
            DrawDebugButtons(130f);
        }

        if (GUILayout.Button("X  CLOSE", _btnClose, GUILayout.Width(110f), GUILayout.Height(32f)) && !OpeningClick)
        {
            Hide();
        }

        GUILayout.EndHorizontal();
    }

    private void DrawTicketChip(int tickets)
    {
        if (_lastTickets < 0)
        {
            _lastTickets = tickets;
        }
        else if (tickets != _lastTickets)
        {
            if (tickets > _lastTickets)
            {
                _ticketFlashUntil = Time.unscaledTime + 0.7f;
            }

            _lastTickets = tickets;
        }

        float flash = Mathf.Clamp01((_ticketFlashUntil - Time.unscaledTime) / 0.7f);
        Color previousContent = GUI.contentColor;
        GUI.contentColor = Color.Lerp(new Color(0.92f, 0.86f, 0.62f), Color.white, flash);
        TicketArt.DrawLayout(28f);
        GUILayout.Space(8f);
        GUILayout.Label(tickets.ToString("N0"), _ticket, GUILayout.Height(28f));
        GUI.contentColor = previousContent;
        GUILayout.Space(6f);
        GUILayout.Label("TICKETS", _ticketUnit, GUILayout.Height(28f));
    }

    private void DrawViewButton(string label, View view)
    {
        GUIStyle style = _view == view ? _sheetTabOn : _sheetTabOff;
        GUILayout.Space(2f);
        if (GUILayout.Button(label, style, GUILayout.Height(30f), GUILayout.MinWidth(118f)))
        {
            if (_view != view)
            {
                SoundUtil.Play("ButtonClick", "TabButton");
            }

            _view = view;
        }

        if (_view == view && Event.current.type == EventType.Repaint)
        {
            Rect rect = GUILayoutUtility.GetLastRect();
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - 2f, rect.width, 2f), TarkovUi.AmberTex);
        }
    }

    private void DrawSeasonStrip(BattlePassStatusDto status)
    {
        int monthlyDone = CountCompleted(status.Challenges?.Monthly);
        int monthlyTotal = Math.Max(1, status.Challenges?.Monthly?.Count ?? 0);
        DrawProgress(monthlyDone, monthlyTotal, monthlyDone >= monthlyTotal ? "complete" : monthlyDone > 0 ? "in_progress" : "not_started");
        GUILayout.Label(
            $"{status.DaysRemaining} days left  ·  {status.ChallengesCompletedSeason} challenges  ·  {status.TicketsEarnedSeason} earned  ·  {status.TicketsSpentSeason} spent",
            _small);
    }

    private void DrawPremiumBanner(BattlePassStatusDto status)
    {
        GUILayout.Space(8f);
        GUILayout.BeginVertical(_cardStyle);
        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical();
        if (status.Premium)
        {
            GUILayout.Label("PREMIUM UNLOCKED", _header);
            GUILayout.Label("Extra TRACK rewards are live this month.", _small);
        }
        else
        {
            GUILayout.Label("PREMIUM TRACK", _header);
            string cost = status.PremiumCost > 0 ? status.PremiumCost.ToString("N0") : "0";
            GUILayout.Label($"Unlock the paid lane on TRACK. {cost} RUB from stash, once this month.", _small);
        }

        GUILayout.EndVertical();
        GUILayout.FlexibleSpace();
        if (status.Premium)
        {
            GUILayout.Label("ACTIVE", _stateComplete, GUILayout.Height(36f));
        }
        else
        {
            GUI.enabled = !_buying;
            string cost = status.PremiumCost.ToString("N0");
            if (GUILayout.Button($"BUY PREMIUM  {cost} RUB", _btnBuy, GUILayout.Width(280f), GUILayout.Height(36f)))
            {
                Plugin.Instance.UnlockPremium(false);
            }

            GUI.enabled = true;
            if (ShowDebugTools)
            {
                GUILayout.Space(8f);
                GUI.enabled = !_buying;
                if (GUILayout.Button("UNLOCK (DEBUG)", _button, GUILayout.Width(170f), GUILayout.Height(36f)))
                {
                    Plugin.Instance.UnlockPremium(true);
                }

                GUI.enabled = true;
            }
        }

        GUILayout.EndHorizontal();
        GUILayout.EndVertical();
    }

    private void DrawTrack(BattlePassStatusDto status)
    {
        DrawPremiumBanner(status);
        GUILayout.Space(10f);
        int max = Math.Max(0, status.TrackMaxLevel);
        int level = Math.Max(0, status.TrackLevel);
        GUILayout.BeginVertical(_cardStyle);
        GUILayout.Label(max > 0 ? $"LEVEL {level} / {max}" : "LEVEL 0", _header);
        if (max > 0 && level >= max && status.TrackXpForLevel > 0)
        {
            GUILayout.Label($"Next cache  {status.TrackXpIntoLevel} / {status.TrackXpForLevel}  ·  {status.TrackXp} pass XP", _small);
        }
        else if (status.TrackXpForLevel > 0)
        {
            GUILayout.Label($"{status.TrackXpIntoLevel} / {status.TrackXpForLevel} pass XP  ·  {status.TrackXp} total", _small);
        }
        else if (max > 0 && level >= max)
        {
            GUILayout.Label($"Track complete  ·  {status.TrackXp} pass XP", _small);
        }
        else
        {
            GUILayout.Label($"{status.TrackXp} pass XP", _small);
        }

        GUILayout.Space(8f);
        int barCurrent = status.TrackXpForLevel > 0 ? status.TrackXpIntoLevel : 1;
        int barMax = status.TrackXpForLevel > 0 ? status.TrackXpForLevel : 1;
        string barState = status.TrackXpForLevel <= 0 && level >= max && max > 0
            ? "complete"
            : status.TrackXpIntoLevel > 0 || level > 0
                ? "in_progress"
                : "not_started";
        DrawProgress(barCurrent, barMax, barState);
        GUILayout.EndVertical();
        GUILayout.Space(10f);

        List<TrackTierStatusDto> tiers = status.Track;
        if (tiers == null || tiers.Count == 0)
        {
            GUILayout.Label("No track rewards this season.", _body);
            return;
        }

        const float nodeWidth = 168f;
        const float nodeHeight = 340f;
        int nodes = tiers.Count + (max > 0 ? 1 : 0);
        float contentWidth = nodes * nodeWidth + Math.Max(0, nodes - 1) * 8f;
        bool cacheCurrent = max > 0 && level >= max;
        _trackScroll = TarkovUi.Scroll(_trackScroll, false, false, GUILayout.Height(nodeHeight + 22f));
        GUILayout.BeginHorizontal(GUILayout.Width(Mathf.Max(contentWidth, _layoutWidth)), GUILayout.Height(nodeHeight));
        for (int i = 0; i < tiers.Count; i++)
        {
            if (i > 0)
            {
                GUILayout.Space(8f);
            }

            DrawTrackNode(tiers[i], current: !cacheCurrent && tiers[i].Level == level + 1, nodeWidth, nodeHeight);
        }

        if (max > 0)
        {
            GUILayout.Space(8f);
            DrawCacheNode(status, cacheCurrent, nodeWidth, nodeHeight);
        }

        GUILayout.EndHorizontal();
        GUILayout.EndScrollView();
        GUILayout.Space(8f);
        GUILayout.Label("The outlined level is next. Premium sits above the free reward. Item rewards mail to SYSTEM.", _small);
    }

    private void DrawTrackNode(TrackTierStatusDto tier, bool current, float width, float height)
    {
        Color previous = GUI.color;
        if (!current && tier.Reached)
        {
            GUI.color = new Color(1f, 1f, 1f, 0.62f);
        }

        GUILayout.BeginVertical(_cardStyle, GUILayout.Width(width), GUILayout.Height(height));
        GUILayout.Label(tier.Level.ToString(), _centerHeader);
        GUILayout.Label(current ? "NOW" : tier.Reached ? "REACHED" : $"{Math.Max(1, tier.Xp)} XP", _centerSmall);
        GUILayout.Space(6f);
        DrawTrackLane(tier.Premium, true);
        GUILayout.Space(8f);
        DrawTrackLane(tier.Free, false);
        GUILayout.EndVertical();
        GUI.color = previous;
        if (current && Event.current != null && Event.current.type == EventType.Repaint)
        {
            TarkovUi.Outline(GUILayoutUtility.GetLastRect(), TarkovUi.Amber, 2f);
        }
    }

    private void DrawCacheNode(BattlePassStatusDto status, bool current, float width, float height)
    {
        Color previous = GUI.color;
        if (!current)
        {
            GUI.color = new Color(1f, 1f, 1f, 0.55f);
        }

        GUILayout.BeginVertical(_cardStyle, GUILayout.Width(width), GUILayout.Height(height));
        GUILayout.Label("CACHE", _centerHeader);
        int max = Math.Max(0, status?.TrackMaxLevel ?? 0);
        GUILayout.Label(current ? "NOW" : max > 0 ? $"AFTER {max}" : "LATER", _centerSmall);
        GUILayout.Space(8f);
        if (current && status.TrackXpForLevel > 0)
        {
            GUILayout.Label($"{status.TrackXpIntoLevel} / {status.TrackXpForLevel}", _centerSmall);
            GUILayout.Space(6f);
            string barState = status.TrackXpIntoLevel > 0 ? "in_progress" : "not_started";
            DrawProgress(status.TrackXpIntoLevel, status.TrackXpForLevel, barState);
        }
        else
        {
            GUILayout.Label(max > 0 ? $"Opens after level {max}." : "Opens after the last level.", _smallWrap);
        }

        GUILayout.Space(8f);
        GUILayout.Label("Extra pass XP mails this season's cache.", _smallWrap);
        GUILayout.Space(8f);
        DrawCacheIcons(status?.Cache, width);
        GUILayout.EndVertical();
        GUI.color = previous;
        if (current && Event.current != null && Event.current.type == EventType.Repaint)
        {
            TarkovUi.Outline(GUILayoutUtility.GetLastRect(), TarkovUi.Amber, 2f);
        }
    }

    private void DrawTrackLane(TrackRewardStatusDto reward, bool premium)
    {
        DrawLanePlate(premium);
        if (reward == null)
        {
            GUILayout.Label("—", _centerSmall);
            return;
        }

        Color tint = reward.Locked
            ? new Color(1f, 1f, 1f, 0.28f)
            : reward.Claimed
                ? new Color(1f, 1f, 1f, 0.55f)
                : Color.white;
        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        Rect area = GUILayoutUtility.GetRect(44f, 44f, GUILayout.Width(44f), GUILayout.Height(44f));
        DrawLaneWell(area, premium);
        if (!string.IsNullOrEmpty(reward.Tpl))
        {
            DrawItemIconAt(area, reward.Tpl, tint, reward.Name, true, false, reward.Preset);
        }
        else if (reward.Tickets > 0)
        {
            Color previous = GUI.color;
            GUI.color = tint;
            TicketArt.Draw(new Rect(area.x + 4f, area.y + 10f, area.width - 8f, area.height - 20f));
            GUI.color = previous;
        }

        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (Event.current != null && Event.current.type == EventType.Repaint)
        {
            TarkovUi.Outline(area, premium ? TarkovUi.Amber : new Color(0.62f, 0.74f, 0.82f, 1f), 1.5f);
        }

        GUILayout.Label(reward.Name ?? "Reward", _smallWrap, GUILayout.Height(32f));
        string meta = reward.Locked
            ? "Locked"
            : reward.Claimed
                ? "Claimed"
                : reward.Tickets > 0 && string.IsNullOrEmpty(reward.Tpl)
                    ? "Tickets"
                    : reward.Preset
                        ? "Default build"
                        : reward.Count > 1
                            ? $"{reward.Count}x"
                            : "Ready";
        GUILayout.Label(meta, reward.Locked ? _need : _centerSmall);
    }

    private void DrawSeason(BattlePassStatusDto status)
    {
        DrawSeasonStrip(status);
        if (status.LastCrateTickets > 0)
        {
            string grade = string.IsNullOrEmpty(status.LastCrateGrade) ? "crate" : status.LastCrateGrade;
            GUILayout.Label($"Unspent tickets from {status.LastCrateSeasonId} were mailed as a {grade}.", _small);
            GUILayout.Space(6f);
        }

        GUILayout.Space(8f);
        GUILayout.BeginVertical(_cardStyle);
        GUILayout.Label("THIS MONTH", _header);
        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        DrawMetric("EARNED", status.TicketsEarnedSeason.ToString());
        GUILayout.Space(8f);
        DrawMetric("SPENT", status.TicketsSpentSeason.ToString());
        GUILayout.Space(8f);
        DrawMetric("ON HAND", status.Tickets.ToString());
        GUILayout.EndHorizontal();
        GUILayout.Space(6f);
        GUILayout.Label("Unspent tickets convert at month end. More leftover tickets mail a better crate.", _small);
        DrawCratePreview(status.CratePreview, status.Tickets);
        GUILayout.Space(8f);
        DrawStatRow("Challenges completed", status.ChallengesCompletedSeason.ToString());
        DrawStatRow("Daily", status.DailyCompletedSeason.ToString());
        DrawStatRow("Weekly", status.WeeklyCompletedSeason.ToString());
        DrawStatRow("Monthly", status.MonthlyCompletedSeason.ToString());
        if (status.XpEarnedSeason > 0)
        {
            DrawStatRow("XP from challenges", status.XpEarnedSeason.ToString("N0"));
        }

        if (status.TrackMaxLevel > 0)
        {
            DrawStatRow("Track level", $"{status.TrackLevel} / {status.TrackMaxLevel}");
            DrawStatRow("Pass XP", status.TrackXp.ToString());
            DrawStatRow("Premium", status.Premium ? "Unlocked" : "Locked");
        }

        GUILayout.EndVertical();
        GUILayout.Space(10f);

        if (!string.IsNullOrEmpty(status.LastSeasonId) || status.LastSeasonChallengesCompleted > 0 || status.LastCrateTickets > 0)
        {
            GUILayout.BeginVertical(_cardStyle);
            string lastName = string.IsNullOrEmpty(status.LastSeasonName) ? status.LastSeasonId : status.LastSeasonName;
            GUILayout.Label("LAST SEASON", _header);
            if (!string.IsNullOrEmpty(lastName))
            {
                GUILayout.Label(lastName, _body);
            }

            DrawStatRow("Challenges completed", status.LastSeasonChallengesCompleted.ToString());
            DrawStatRow("Tickets earned", status.LastSeasonTicketsEarned.ToString());
            if (status.LastCrateTickets > 0)
            {
                string grade = string.IsNullOrEmpty(status.LastCrateGrade) ? "crate" : status.LastCrateGrade;
                DrawStatRow("Leftover crate", $"{status.LastCrateTickets} tickets → {grade}");
            }

            GUILayout.EndVertical();
            GUILayout.Space(10f);
        }

        GUILayout.BeginVertical(_cardStyle);
        GUILayout.Label("LIFETIME", _header);
        DrawStatRow("Challenges completed", status.LifetimeChallengesCompleted.ToString());
        DrawStatRow("Tickets earned", status.LifetimeTicketsEarned.ToString());
        DrawStatRow("Tickets spent", status.LifetimeTicketsSpent.ToString());
        if (status.LifetimeXpEarned > 0)
        {
            DrawStatRow("XP from challenges", status.LifetimeXpEarned.ToString("N0"));
        }

        GUILayout.EndVertical();
    }

    private bool ShowDebugTools => BattlePassSettings.Debug || (_status != null && _status.Debug);

    private void DrawDebugButtons(float width)
    {
        GUI.enabled = !_buying;
        if (GUILayout.Button("TEST TASK", _button, GUILayout.Width(width), GUILayout.Height(34f)))
        {
            Plugin.Instance.DebugCompleteNext();
        }

        GUILayout.Space(8f);
        int grant = _status != null && _status.GrantAmount > 0 ? _status.GrantAmount : 10;
        if (GUILayout.Button($"GRANT {grant}", _button, GUILayout.Width(width), GUILayout.Height(34f)))
        {
            Plugin.Instance.GrantTickets();
        }

        GUI.enabled = true;
        GUILayout.Space(8f);
    }

    private void DrawSettings()
    {
        GUILayout.BeginVertical(_cardStyle);
        GUILayout.Label("DEBUG", _header);
        DrawToggle(
            "Debug mode",
            "Same switch as the BepInEx config menu. Shows test tools and logs each raid update.",
            BattlePassSettings.DebugMode);
        if (BattlePassSettings.Debug)
        {
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            DrawDebugButtons(160f);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Label("TEST TASK finishes the closest open raid task through the real raid report.", _small);
        }

        GUILayout.EndVertical();
        GUILayout.Space(10f);

        GUILayout.BeginVertical(_cardStyle);
        GUILayout.Label("IN RAID", _header);
        DrawToggle(
            "Challenge widget",
            "Top-right live progress during a raid.",
            BattlePassSettings.WidgetEnabled);
        GUI.enabled = BattlePassSettings.Widget;
        DrawToggle(
            "Auto-show widget",
            "Slide in at raid start and when a challenge moves.",
            BattlePassSettings.WidgetAutoShow);
        GUI.enabled = true;
        DrawKeyBind(
            "Widget key",
            "Show or hide the in-raid challenge widget.",
            BattlePassSettings.WidgetKey,
            KeyCapture.Widget);
        DrawKeyBind(
            "Open key",
            "Open this panel from the hideout or menus. Does nothing in a raid.",
            BattlePassSettings.OpenKey,
            KeyCapture.Open);
        DrawToggle(
            "Complete toasts",
            "Bottom-right popup when a challenge hits its target.",
            BattlePassSettings.ToastsEnabled);
        GUILayout.EndVertical();
        GUILayout.Space(10f);

        GUILayout.BeginVertical(_cardStyle);
        GUILayout.Label("MENU", _header);
        DrawToggle(
            "Raid results card",
            "Battle pass summary on the left of the results screen.",
            BattlePassSettings.RaidSummaryEnabled);
        DrawToggle(
            "UI sounds",
            "Vanilla Tarkov clicks, quest complete, and buy sounds.",
            BattlePassSettings.SoundsEnabled);
        GUILayout.EndVertical();
        GUILayout.Space(10f);

        GUILayout.BeginVertical(_cardStyle);
        GUILayout.Label("COOP", _header);
        GUILayout.Label(FikaCompat.StatusLine, _body);
        GUILayout.Space(4f);
        GUILayout.Label("Each player has their own challenges and tickets. Only your kills count. Teammates are not PMC / scav challenge kills.", _small);
        GUILayout.EndVertical();
        GUILayout.Space(8f);
        GUILayout.Label("These settings save in the BepInEx config and persist between sessions.", _small);
    }

    private void DrawKeyBind(string label, string hint, BepInEx.Configuration.ConfigEntry<KeyCode> entry, KeyCapture capture)
    {
        if (entry == null)
        {
            return;
        }

        bool capturing = _capture == capture;
        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical();
        GUILayout.Label(label, _body);
        GUILayout.Label(capturing ? "Press a key. Esc cancels." : hint, _small);
        GUILayout.EndVertical();
        GUILayout.FlexibleSpace();
        string caption = capturing ? "PRESS A KEY" : entry.Value.ToString();
        if (GUILayout.Button(caption, capturing ? _tabOn : _button, GUILayout.Width(140f), GUILayout.Height(36f)))
        {
            _capture = capturing ? KeyCapture.None : capture;
            SoundUtil.Play("ButtonClick", "TabButton");
        }

        GUILayout.EndHorizontal();
        GUILayout.Space(8f);
    }

    private void DrawToggle(string label, string hint, BepInEx.Configuration.ConfigEntry<bool> entry)
    {
        if (entry == null)
        {
            return;
        }

        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical();
        GUILayout.Label(label, _body);
        GUILayout.Label(hint, _small);
        GUILayout.EndVertical();
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(entry.Value ? "ON" : "OFF", entry.Value ? _btnBuy : _button, GUILayout.Width(80f), GUILayout.Height(36f)))
        {
            entry.Value = !entry.Value;
            SoundUtil.Play("ButtonClick", "TabButton");
            Plugin.Instance.ApplyHudSettings();
        }

        GUILayout.EndHorizontal();
        GUILayout.Space(8f);
    }

    private void DrawMetric(string label, string value)
    {
        GUILayout.BeginVertical(_cardStyle, GUILayout.ExpandWidth(true));
        GUILayout.Label(label, _small);
        GUILayout.Label(value, _ticket);
        GUILayout.EndVertical();
    }

    private void DrawStatRow(string label, string value)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, _small);
        GUILayout.FlexibleSpace();
        GUILayout.Label(value, _body);
        GUILayout.EndHorizontal();
    }

    private static int CountCompleted(List<BattlePassChallengeDto> challenges)
    {
        if (challenges == null)
        {
            return 0;
        }

        int count = 0;
        foreach (BattlePassChallengeDto challenge in challenges)
        {
            if (challenge != null && challenge.Completed)
            {
                count++;
            }
        }

        return count;
    }

    private void DrawChallengeBoard(BattlePassStatusDto status)
    {
        const float gap = 16f;
        float width = Mathf.Floor((_layoutWidth - gap * 2f) / 3f);
        GUILayout.BeginHorizontal();
        DrawChallengeGroup("DAILY", status.Challenges?.Daily, "daily", status.XpDaily, width);
        GUILayout.Space(gap);
        DrawChallengeGroup("WEEKLY", status.Challenges?.Weekly, "weekly", status.XpWeekly, width);
        GUILayout.Space(gap);
        DrawChallengeGroup("MONTHLY", status.Challenges?.Monthly, null, status.XpMonthly, width);
        GUILayout.EndHorizontal();
    }

    private void DrawChallengeGroup(string title, List<BattlePassChallengeDto> challenges, string rerollBucket, int xp, float width)
    {
        int done = CountCompleted(challenges);
        int total = challenges?.Count ?? 0;
        string expiry = FormatExpiry(challenges);
        GUILayout.BeginVertical(GUILayout.Width(width));
        GUILayout.BeginHorizontal(GUILayout.Width(width));
        GUILayout.Label(total > 0 ? $"{title}   {done} / {total}" : title, _header);
        GUILayout.FlexibleSpace();
        if (!string.IsNullOrEmpty(expiry))
        {
            GUILayout.Label(expiry, _small, GUILayout.Height(22f));
        }

        GUILayout.EndHorizontal();
        GUILayout.Space(8f);
        DrawRerollButton(rerollBucket, challenges);
        if (challenges == null || challenges.Count == 0)
        {
            GUILayout.Label("No challenges in this set.", _small);
            GUILayout.EndVertical();
            return;
        }

        bool first = true;
        foreach (BattlePassChallengeDto challenge in challenges
                     .OrderBy(item => BattlePassSettings.IsPinned(item) ? 0 : 1)
                     .ThenBy(item => StateRank(ResolveState(item)))
                     .ThenBy(item => item.Name ?? ""))
        {
            if (!first)
            {
                GUILayout.Space(12f);
            }

            first = false;
            string state = ResolveState(challenge);
            Color previousColor = GUI.color;
            if (state == "complete")
            {
                GUI.color = new Color(1f, 1f, 1f, 0.55f);
            }

            GUILayout.BeginVertical(_missionStyle, GUILayout.Width(width));
            float nameWidth = Mathf.Max(80f, width - (state == "complete" ? 150f : 120f));
            GUILayout.BeginHorizontal();
            GUILayout.Label(challenge.Name ?? "Challenge", _missionName, GUILayout.Width(nameWidth));
            GUILayout.FlexibleSpace();
            if (state == "complete")
            {
                GUILayout.Label("COMPLETE", _stateComplete, GUILayout.Width(96f));
            }
            else
            {
                GUILayout.Label($"{challenge.Progress} / {challenge.Target}", _missionCount, GUILayout.Width(72f));
            }

            GUILayout.EndHorizontal();
            if (RaidProgress.IsAccountChallenge(challenge))
            {
                GUILayout.Space(4f);
                GUILayout.Label("ACCOUNT", _account);
            }

            if (!string.IsNullOrEmpty(challenge.Description))
            {
                GUILayout.Space(6f);
                GUILayout.Label(challenge.Description, _smallWrap);
            }

            if (state != "complete")
            {
                GUILayout.Space(12f);
                DrawProgress(challenge.Progress, challenge.Target, state, 8f);
                GUILayout.Space(12f);
                GUILayout.BeginHorizontal();
                bool pinned = BattlePassSettings.IsPinned(challenge);
                if (GUILayout.Button(pinned ? "PINNED" : "PIN", pinned ? _tabOn : _button, GUILayout.Width(84f), GUILayout.Height(28f)))
                {
                    BattlePassSettings.TogglePin(challenge);
                    SoundUtil.Play("ButtonClick", "TabButton");
                }

                if (challenge.Type == "HandOver")
                {
                    GUILayout.Space(8f);
                    GUI.enabled = !_buying;
                    if (GUILayout.Button("TURN IN", _btnBuy, GUILayout.Width(96f), GUILayout.Height(28f)))
                    {
                        Plugin.Instance.Handover(challenge.InstanceId);
                    }

                    GUI.enabled = true;
                }

                GUILayout.FlexibleSpace();
                DrawChallengeReward(challenge, xp);
                GUILayout.EndHorizontal();
            }
            else if (challenge.TicketReward > 0 || xp > 0)
            {
                GUILayout.Space(8f);
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                DrawChallengeReward(challenge, xp);
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
            PaintCardAccent(state);
            GUI.color = previousColor;
        }

        GUILayout.EndVertical();
    }

    private void DrawChallengeReward(BattlePassChallengeDto challenge, int xp)
    {
        if (challenge.TicketReward > 0)
        {
            TicketArt.DrawLayout(16f);
            GUILayout.Space(6f);
            GUILayout.Label($"+{challenge.TicketReward}", _small, GUILayout.Height(28f));
        }

        if (xp > 0)
        {
            if (challenge.TicketReward > 0)
            {
                GUILayout.Space(8f);
            }

            GUILayout.Label($"+{xp} XP", _small, GUILayout.Height(28f));
        }
    }

    private void DrawRerollButton(string bucket, List<BattlePassChallengeDto> challenges)
    {
        if (string.IsNullOrEmpty(bucket) || _status == null)
        {
            return;
        }

        int cost = bucket == "weekly" ? _status.WeeklyRerollCost : _status.DailyRerollCost;
        int left = bucket == "weekly" ? _status.WeeklyRerollsLeft : _status.DailyRerollsLeft;
        if (cost <= 0 || left <= 0)
        {
            return;
        }

        bool anyComplete = challenges != null && challenges.Any(challenge => challenge.Completed);
        bool canAfford = _status.Tickets >= cost;
        bool canReroll = !_buying && !anyComplete && canAfford;
        GUI.enabled = canReroll;
        if (GUILayout.Button($"REROLL {cost}  ·  {left} LEFT", _button, GUILayout.Height(28f)))
        {
            Plugin.Instance.Reroll(bucket);
        }

        GUI.enabled = true;
        GUILayout.Space(8f);
    }

    private static string ResolveState(BattlePassChallengeDto challenge)
    {
        if (!string.IsNullOrEmpty(challenge.State))
        {
            return challenge.State;
        }

        if (challenge.Completed || (challenge.Target > 0 && challenge.Progress >= challenge.Target))
        {
            return "complete";
        }

        return challenge.Progress > 0 ? "in_progress" : "not_started";
    }

    private static int StateRank(string state)
    {
        return state switch
        {
            "in_progress" => 0,
            "complete" => 2,
            _ => 1
        };
    }

    private static string StateLabel(string state)
    {
        return state switch
        {
            "complete" => "COMPLETE",
            "in_progress" => "IN PROGRESS",
            _ => "NOT STARTED"
        };
    }

    private GUIStyle StateStyle(string state)
    {
        return state switch
        {
            "complete" => _stateComplete,
            "in_progress" => _stateProgress,
            _ => _stateIdle
        };
    }

    private void PaintCardAccent(string state)
    {
        if (Event.current == null || Event.current.type != EventType.Repaint)
        {
            return;
        }

        Rect card = GUILayoutUtility.GetLastRect();
        Texture2D fill = state == "complete" ? _barComplete : state == "in_progress" ? _barFill : _barIdle;
        if (fill != null && card.height > 1f)
        {
            GUI.DrawTexture(new Rect(card.x, card.y, 3f, card.height), fill);
        }
    }

    private GUIStyle AccentBox(string state)
    {
        return state switch
        {
            "complete" => _accentComplete,
            "in_progress" => _accentProgress,
            _ => _accentIdle
        };
    }

    private static string FormatExpiry(List<BattlePassChallengeDto> challenges)
    {
        string expiresAt = challenges?.FirstOrDefault(challenge => !string.IsNullOrEmpty(challenge.ExpiresAt))?.ExpiresAt;
        if (string.IsNullOrEmpty(expiresAt)
            || !DateTime.TryParse(
                expiresAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTime when))
        {
            return null;
        }

        TimeSpan left = when - DateTime.UtcNow;
        if (left.TotalSeconds <= 0)
        {
            return "expired";
        }

        if (left.TotalDays >= 2)
        {
            return $"{Math.Floor(left.TotalDays)}d left";
        }

        if (left.TotalHours >= 1)
        {
            return $"{Math.Floor(left.TotalHours)}h left";
        }

        return $"{Math.Max(1, Math.Floor(left.TotalMinutes))}m left";
    }

    private void DrawProgress(int progress, int target, string state, float height = 6f)
    {
        float fraction = target <= 0 ? 0f : Mathf.Clamp01(progress / (float)target);
        Texture2D fill = state switch
        {
            "complete" => _barComplete,
            "in_progress" => _barFill,
            _ => _barIdle
        };
        Rect bar = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true), GUILayout.Height(height));
        GUI.DrawTexture(bar, _barBg);
        if (fraction > 0f)
        {
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * fraction, bar.height), fill);
        }
    }

    public void BeginSpin(SpinResultDto result)
    {
        _spinResult = result;
        _spinRevealed = false;
        _spinning = true;
        _spinStarted = Time.unscaledTime;
        _spinFrom = _wheelAngle;
        int count = Math.Max(1, _status?.Wheel?.Count ?? 1);
        int index = Mathf.Clamp(result?.WedgeIndex ?? 0, 0, count - 1);
        float slice = 360f / count;
        float desired = -((index + 0.5f) * slice);
        float delta = Mathf.Repeat(desired - Mathf.Repeat(_wheelAngle, 360f), 360f);
        _spinTravel = delta + 360f * 5f;
        if (!string.IsNullOrEmpty(result?.Tpl))
        {
            BattlePassItemIcons.Request(result.Tpl, result.Preset, true);
        }
    }

    private void AdvanceWheel()
    {
        if (!_spinning)
        {
            return;
        }

        float t = Mathf.Clamp01((Time.unscaledTime - _spinStarted) / 3.4f);
        float eased = 1f - Mathf.Pow(1f - t, 3f);
        _wheelAngle = _spinFrom + _spinTravel * eased;
        if (t < 1f)
        {
            return;
        }

        _spinning = false;
        _spinRevealed = true;
        _wheelAngle = _spinFrom + _spinTravel;
        string name = string.IsNullOrEmpty(_spinResult?.Name) ? "Prize" : _spinResult.Name;
        _shopNotice = name + " sent to Messages. Collect it from the SYSTEM chat.";
        WinCelebration.Play();
    }

    private void DrawWheel()
    {
        List<WheelWedgeDto> wedges = _status?.Wheel;
        if (!string.IsNullOrEmpty(_shopNotice))
        {
            GUILayout.Label(_shopNotice, _notice);
            GUILayout.Space(8f);
        }

        if (wedges == null || wedges.Count == 0)
        {
            GUILayout.Label("The wheel is empty until the server finishes loading items.", _body);
            return;
        }

        int cost = _status.SpinCost > 0 ? _status.SpinCost : 5;
        int tickets = _status.Tickets;
        EnsureWheelDisc(wedges);

        const float diameter = 460f;
        const float standHeight = 72f;
        float block = 16f + diameter + standHeight;
        Rect area = GUILayoutUtility.GetRect(10f, block, GUILayout.ExpandWidth(true), GUILayout.Height(block));
        Vector2 center = new Vector2(area.x + area.width * 0.5f, area.y + 16f + diameter * 0.5f);
        var wheelRect = new Rect(center.x - diameter * 0.5f, center.y - diameter * 0.5f, diameter, diameter);
        int count = wedges.Count;
        float slice = 360f / count;
        float standWidth = diameter * 0.46f;
        var stand = new Rect(center.x - standWidth * 0.5f, center.y + diameter * 0.5f - 28f, standWidth, standHeight);
        if (_wheelStand != null)
        {
            GUI.DrawTexture(stand, _wheelStand);
        }

        Matrix4x4 saved = GUI.matrix;
        GUIUtility.RotateAroundPivot(_wheelAngle, center);
        if (_wheelDisc != null)
        {
            GUI.DrawTexture(wheelRect, _wheelDisc);
        }

        GUI.matrix = saved;
        float labelRadius = diameter * 0.36f;
        for (int i = 0; i < count; i++)
        {
            float deg = _wheelAngle + (i + 0.5f) * slice - 90f;
            float rad = deg * Mathf.Deg2Rad;
            Vector2 pos = center + new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * labelRadius;
            string label = string.IsNullOrEmpty(wedges[i].Label) ? wedges[i].Id : wedges[i].Label;
            bool light = i % 2 == 0;
            var text = new Rect(pos.x - 52f, pos.y - 11f, 104f, 22f);
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, light ? 0.28f : 0.45f);
            GUI.Label(new Rect(text.x + 1f, text.y + 1f, text.width, text.height), label, _wedgeLabel);
            GUI.color = light
                ? new Color(0.32f, 0.08f, 0.06f, 1f)
                : new Color(0.98f, 0.95f, 0.88f, 1f);
            GUI.Label(text, label, _wedgeLabel);
            GUI.color = previous;
        }

        float hubSize = diameter * 0.16f;
        if (_wheelHub != null)
        {
            GUI.DrawTexture(new Rect(center.x - hubSize * 0.5f, center.y - hubSize * 0.5f, hubSize, hubSize), _wheelHub);
        }

        if (_wheelPointer != null)
        {
            const float pointerWidth = 34f;
            const float pointerHeight = 28f;
            GUI.DrawTexture(
                new Rect(center.x - pointerWidth * 0.5f, center.y - diameter * 0.5f - pointerHeight * 0.42f, pointerWidth, pointerHeight),
                _wheelPointer);
        }

        if (_spinRevealed && _spinResult != null && !string.IsNullOrEmpty(_spinResult.Name))
        {
            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (!string.IsNullOrEmpty(_spinResult.Tpl))
            {
                DrawItemIcon(_spinResult.Tpl, 56f, Color.white, _spinResult.Name, true, _spinResult.Preset);
                GUILayout.Space(12f);
            }

            GUILayout.BeginVertical(GUILayout.Width(340f));
            GUILayout.Space(6f);
            string qty = _spinResult.Count > 1 ? _spinResult.Count + "x " : "";
            GUILayout.Label(qty + _spinResult.Name, _header);
            GUILayout.Label("Sent to Messages", _small);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(12f);
        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        bool canSpin = !_spinning && !_buying && tickets >= cost;
        GUI.enabled = canSpin;
        string caption = _spinning || _buying ? "SPINNING" : "SPIN   " + cost + " TICKETS";
        if (GUILayout.Button(caption, _btnBuy, GUILayout.Width(240f), GUILayout.Height(40f)))
        {
            SoundUtil.Play("ButtonClick", "TabButton");
            Plugin.Instance.SpinWheel();
        }

        GUI.enabled = true;
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (!_spinning && tickets < cost)
        {
            GUILayout.Space(6f);
            GUILayout.Label("Need " + cost + " tickets.", _centerSmall);
        }
    }

    private void EnsureWheelDisc(List<WheelWedgeDto> wedges)
    {
        string key = wedges.Count.ToString();
        for (int i = 0; i < wedges.Count; i++)
        {
            key += "|" + wedges[i].Id;
        }

        if (_wheelDisc != null && key == _wheelKey)
        {
            return;
        }

        if (_wheelDisc != null)
        {
            UnityEngine.Object.Destroy(_wheelDisc);
        }

        var labels = new string[wedges.Count];
        for (int i = 0; i < wedges.Count; i++)
        {
            labels[i] = string.IsNullOrEmpty(wedges[i].Label) ? wedges[i].Id : wedges[i].Label;
        }

        _wheelDisc = BuildWheelDisc(wedges.Count, labels, _wedgeLabel != null ? _wedgeLabel.font : null, out _wheelTextBaked);
        _wheelKey = key;
        if (_wheelHub == null)
        {
            _wheelHub = HubTex();
        }

        if (_wheelPointer == null)
        {
            _wheelPointer = PointerTex();
        }

        if (_wheelStand == null)
        {
            _wheelStand = StandTex();
        }
    }

    private static Texture2D BuildWheelDisc(int count, string[] labels, Font font, out bool labeled)
    {
        const int size = 640;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color[size * size];
        float cx = (size - 1) * 0.5f;
        float outer = cx - 1.5f;
        const float rim = 28f;
        const float gold = 4f;
        float hub = size * 0.075f;
        float slice = 360f / Math.Max(1, count);
        Color cream = new Color(0.95f, 0.89f, 0.76f, 1f);
        Color red = new Color(0.73f, 0.13f, 0.12f, 1f);
        Color goldColor = new Color(0.86f, 0.68f, 0.28f, 1f);
        Color navy = new Color(0.07f, 0.13f, 0.22f, 1f);
        Color stud = new Color(0.96f, 0.86f, 0.52f, 1f);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float tx = x - cx;
                float ty = y - cx;
                float dist = Mathf.Sqrt(tx * tx + ty * ty);
                if (dist > outer + 0.75f || dist < hub)
                {
                    continue;
                }

                float screenDeg = Mathf.Atan2(-ty, tx) * Mathf.Rad2Deg;
                float rel = Mathf.Repeat(screenDeg + 90f, 360f);
                int index = Mathf.Clamp(Mathf.FloorToInt(rel / slice), 0, count - 1);
                float into = rel - index * slice;
                float spoke = Mathf.Min(into, slice - into) * Mathf.Deg2Rad * dist;
                Color color;
                if (dist >= outer - gold)
                {
                    color = goldColor;
                }
                else if (dist >= outer - rim)
                {
                    color = navy;
                    float mid = outer - rim * 0.55f;
                    if (Mathf.Abs(dist - mid) <= 4.5f && spoke <= 5.5f)
                    {
                        color = stud;
                    }
                }
                else if (dist >= outer - rim - gold)
                {
                    color = goldColor;
                }
                else
                {
                    bool light = index % 2 == 0;
                    color = light ? cream : red;
                    if (spoke < 1.6f)
                    {
                        color = Color.Lerp(color, new Color(0.12f, 0.05f, 0.04f, 1f), 0.55f);
                    }

                    float face = Mathf.InverseLerp(hub, outer - rim - gold, dist);
                    color = Color.Lerp(color * 0.86f, color, face);
                    color.a = 1f;
                }

                float edge = Mathf.Clamp01(outer + 0.75f - dist);
                color.a *= edge;
                pixels[y * size + x] = color;
            }
        }

        labeled = false;
        tex.SetPixels(pixels);
        tex.Apply(false);
        return tex;
    }

    private static Texture2D HubTex()
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color[size * size];
        float cx = (size - 1) * 0.5f;
        float radius = cx - 1f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x, y), new Vector2(cx, cx));
                if (dist > radius)
                {
                    continue;
                }

                float t = dist / radius;
                Color color = Color.Lerp(new Color(1f, 0.95f, 0.72f, 1f), new Color(0.78f, 0.55f, 0.16f, 1f), t);
                if (t > 0.78f)
                {
                    color = new Color(0.55f, 0.36f, 0.1f, 1f);
                }

                color.a = Mathf.Clamp01(radius - dist);
                pixels[y * size + x] = color;
            }
        }

        tex.SetPixels(pixels);
        tex.Apply(false);
        return tex;
    }

    private static Texture2D PointerTex()
    {
        const int width = 48;
        const int height = 40;
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color[width * height];
        Color gold = new Color(0.96f, 0.84f, 0.42f, 1f);
        float mid = (width - 1) * 0.5f;
        for (int y = 0; y < height; y++)
        {
            float t = y / (float)(height - 1);
            float half = Mathf.Lerp(1.2f, width * 0.42f, t);
            for (int x = 0; x < width; x++)
            {
                if (Mathf.Abs(x - mid) <= half)
                {
                    pixels[y * width + x] = gold;
                }
            }
        }

        tex.SetPixels(pixels);
        tex.Apply(false);
        return tex;
    }

    private static Texture2D StandTex()
    {
        const int width = 256;
        const int height = 112;
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color[width * height];
        Color body = new Color(0.07f, 0.12f, 0.2f, 1f);
        Color edge = new Color(0.86f, 0.68f, 0.28f, 1f);
        float mid = (width - 1) * 0.5f;
        int foot = 28;
        for (int y = 0; y < height; y++)
        {
            float half;
            if (y < foot)
            {
                half = width * 0.48f;
            }
            else
            {
                float t = (y - foot) / (float)(height - foot - 1);
                half = Mathf.Lerp(width * 0.34f, width * 0.13f, t);
            }

            for (int x = 0; x < width; x++)
            {
                float d = Mathf.Abs(x - mid);
                if (d > half)
                {
                    continue;
                }

                Color color = d > half - 2.5f || y < 3 || (y >= foot && y < foot + 3) ? edge : body;
                pixels[y * width + x] = color;
            }
        }

        tex.SetPixels(pixels);
        tex.Apply(false);
        return tex;
    }


    private void DrawCratePreview(CratePreviewDto preview, int tickets)
    {
        if (tickets <= 0)
        {
            GUILayout.Label("Spend or save tickets. Leftover tickets at month end become a crate.", _small);
            return;
        }

        if (preview == null || preview.Items == null || preview.Items.Count == 0)
        {
            GUILayout.Label($"If the month ended now, {tickets} leftover tickets would become a {preview?.Grade ?? "crate"}.", _small);
            return;
        }

        GUILayout.Space(8f);
        GUILayout.BeginVertical(_cardStyle);
        GUILayout.Label("IF THE MONTH ENDED NOW", _header);
        GUILayout.Label($"{tickets} tickets → {preview.Grade}", _body);
        GUILayout.Space(6f);
        foreach (CratePreviewItemDto item in preview.Items)
        {
            GUILayout.BeginHorizontal();
            if (!string.IsNullOrEmpty(item.Tpl))
            {
                DrawItemIcon(item.Tpl, 36f, Color.white, item.Name, true, item.Preset);
                GUILayout.Space(8f);
            }

            string label = item.Count > 1 ? $"{item.Count}x {item.Name}" : item.Name;
            if (item.Preset)
            {
                label += " (default build)";
            }

            GUILayout.Label(label, _small);
            GUILayout.EndHorizontal();
            GUILayout.Space(2f);
        }

        GUILayout.EndVertical();
    }

    private void DrawItemInspect()
    {
        if (string.IsNullOrEmpty(_hoverTpl) || Event.current == null || Event.current.type != EventType.Repaint)
        {
            return;
        }

        string description = BattlePassItemIcons.Description(_hoverTpl);
        string caption = string.IsNullOrEmpty(_hoverCaption) ? "Item" : _hoverCaption;
        float width = 300f;
        float height = string.IsNullOrEmpty(description) ? 68f : 112f;
        Vector2 mouse = Event.current.mousePosition;
        float x = Mathf.Min(mouse.x + 16f, Screen.width - width - 8f);
        float y = Mathf.Min(mouse.y + 16f, Screen.height - height - 8f);
        var box = new Rect(x, y, width, height);
        GUI.DrawTexture(box, TarkovUi.Tex(new Color(0.1f, 0.1f, 0.11f, 1f)));
        TarkovUi.Outline(box, TarkovUi.Amber, 1f);

        var icon = new Rect(box.x + 8f, box.y + 10f, 84f, 44f);
        Sprite sprite = BattlePassItemIcons.Get(_hoverTpl, _hoverPreset);
        if (sprite != null)
        {
            BattlePassItemIcons.Draw(icon, sprite, Color.white, true);
        }

        GUI.Label(new Rect(box.x + 100f, box.y + 8f, width - 108f, 22f), caption, _body);
        if (!string.IsNullOrEmpty(description))
        {
            GUI.Label(new Rect(box.x + 100f, box.y + 32f, width - 108f, height - 40f), description, _smallWrap);
        }
    }

    private void DrawItemIcon(string tpl, float size, Color tint, string caption = null, bool trackHover = true, bool preset = false)
    {
        Rect area = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));
        DrawItemIconAt(area, tpl, tint, caption, trackHover, true, preset);
    }

    private void DrawItemIconAt(Rect area, string tpl, Color tint, string caption = null, bool trackHover = true, bool backdrop = true, bool preset = false)
    {
        if (backdrop && _iconBg != null)
        {
            GUI.DrawTexture(area, _iconBg);
        }
        BattlePassItemIcons.Request(tpl, preset);
        Sprite sprite = BattlePassItemIcons.Get(tpl, preset);
        if (trackHover && Event.current != null && area.Contains(Event.current.mousePosition) && !string.IsNullOrEmpty(tpl))
        {
            _hoverTpl = tpl;
            _hoverPreset = preset;
            _hoverCaption = caption;
            _hoverMouse = Event.current.mousePosition;
        }

        if (sprite != null)
        {
            BattlePassItemIcons.Draw(area, sprite, tint);
            return;
        }

        if (!BattlePassItemIcons.IsLoading(tpl, preset) || Event.current.type != EventType.Repaint)
        {
            return;
        }

        float pulse = 0.22f + 0.28f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f));
        Color previous = GUI.color;
        GUI.color = new Color(0.85f, 0.65f, 0.15f, pulse);
        GUI.DrawTexture(new Rect(area.x + 4f, area.y + 4f, area.width - 8f, area.height - 8f), _accent);
        GUI.color = previous;
    }

    private void PrefetchShopIcons()
    {
        if (_status?.Shop == null)
        {
            return;
        }

        foreach (BattlePassShopOfferDto offer in _status.Shop)
        {
            BattlePassItemIcons.Request(offer.Tpl, offer.Preset);
        }
    }

    private void PrefetchCratePreviewIcons()
    {
        if (_status?.CratePreview?.Items == null)
        {
            return;
        }

        foreach (CratePreviewItemDto item in _status.CratePreview.Items)
        {
            if (!string.IsNullOrEmpty(item.Tpl))
            {
                BattlePassItemIcons.Request(item.Tpl, item.Preset);
            }
        }
    }

    private void PrefetchHeroIcon()
    {
        NextReward(_status, out _, out string tpl, out _, out bool preset);
        if (!string.IsNullOrEmpty(tpl))
        {
            BattlePassItemIcons.Request(tpl, preset, true);
        }
    }

    private void PrefetchTrackIcons()
    {
        if (_status?.Track == null)
        {
            return;
        }

        foreach (TrackTierStatusDto tier in _status.Track)
        {
            if (!string.IsNullOrEmpty(tier.Free?.Tpl))
            {
                BattlePassItemIcons.Request(tier.Free.Tpl, tier.Free.Preset);
            }

            if (!string.IsNullOrEmpty(tier.Premium?.Tpl))
            {
                BattlePassItemIcons.Request(tier.Premium.Tpl, tier.Premium.Preset);
            }
        }
    }

    private void EnsureStyles()
    {
        TarkovUi.Ensure();
        if (_title != null)
        {
            return;
        }

        _panelBg = TarkovUi.OverlayTex;
        _cardBg = TarkovUi.PanelTex;
        _accent = TarkovUi.AmberTex;
        _rowBg = TarkovUi.Tex(new Color(0.075f, 0.075f, 0.08f, 1f));
        _iconBg = TarkovUi.Tex(new Color(0.04f, 0.04f, 0.045f, 1f));
        _barBg = TarkovUi.Tex(new Color(0.09f, 0.09f, 0.095f, 1f));
        _barFill = TarkovUi.AmberTex;
        _barComplete = TarkovUi.GreenTex;
        _barIdle = TarkovUi.IdleBarTex;

        _cardStyle = new GUIStyle(GUI.skin.box)
        {
            normal = { background = _rowBg },
            border = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(12, 12, 10, 10),
            margin = new RectOffset(0, 0, 0, 0)
        };
        _missionStyle = new GUIStyle(GUI.skin.box)
        {
            normal = { background = TarkovUi.Tex(new Color(0.1f, 0.1f, 0.108f, 1f)) },
            border = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(16, 16, 14, 14),
            margin = new RectOffset(0, 0, 0, 0)
        };
        _accentComplete = new GUIStyle(GUIStyle.none) { normal = { background = _barComplete } };
        _accentProgress = new GUIStyle(GUIStyle.none) { normal = { background = _barFill } };
        _accentIdle = new GUIStyle(GUIStyle.none) { normal = { background = _barIdle } };

        _title = TarkovUi.Label(28, TarkovUi.Amber, FontStyle.Normal);
        _header = TarkovUi.Label(16, Color.white, FontStyle.Normal);
        _body = TarkovUi.Label(15, TarkovUi.Text, FontStyle.Normal, TextAnchor.UpperLeft, true);
        _small = TarkovUi.Label(13, TarkovUi.Grey);
        _smallWrap = TarkovUi.Label(13, TarkovUi.Grey, wrap: true);
        _missionName = TarkovUi.Label(15, Color.white, FontStyle.Normal, TextAnchor.UpperLeft, true);
        _missionCount = new GUIStyle(_small) { alignment = TextAnchor.UpperRight };
        _button = TarkovUi.Button(13, TarkovUi.Grey, TarkovUi.Btn, TarkovUi.Amber, TarkovUi.BtnHover);
        _tabOn = TarkovUi.Button(13, TarkovUi.Amber, TarkovUi.TabOn, TarkovUi.Amber, TarkovUi.BtnHover);
        _tabOff = TarkovUi.Button(13, TarkovUi.Grey, TarkovUi.Btn, TarkovUi.Amber, TarkovUi.BtnHover);
        _sheetTabOn = TarkovUi.Button(12, TarkovUi.Text, new Color(0.16f, 0.16f, 0.17f, 1f), Color.white, new Color(0.2f, 0.18f, 0.14f, 1f));
        _sheetTabOff = TarkovUi.Button(12, TarkovUi.Grey, new Color(0.1f, 0.1f, 0.105f, 1f), TarkovUi.Text, new Color(0.14f, 0.14f, 0.15f, 1f));
        _hint = TarkovUi.Label(12, TarkovUi.Dim, FontStyle.Normal, TextAnchor.MiddleRight);
        _levelNum = TarkovUi.Label(34, Color.white, FontStyle.Normal, TextAnchor.MiddleCenter);
        _levelMark = TarkovUi.Label(16, Color.white, FontStyle.Normal, TextAnchor.MiddleCenter);
        _levelMarkOn = TarkovUi.Label(16, TarkovUi.Amber, FontStyle.Normal, TextAnchor.MiddleCenter);
        _heroName = TarkovUi.Label(15, TarkovUi.Amber, FontStyle.Normal, TextAnchor.MiddleCenter, true);
        _link = new GUIStyle(_small);
        _link.alignment = TextAnchor.MiddleLeft;
        _link.hover.textColor = TarkovUi.Amber;
        _btnBuy = TarkovUi.Button(13, TarkovUi.Amber, TarkovUi.TabOn, Color.white, TarkovUi.BtnHover);
        _btnClose = TarkovUi.Button(13, TarkovUi.Grey, TarkovUi.Btn, Color.white, TarkovUi.CloseHover);
        _stateComplete = TarkovUi.Label(13, TarkovUi.Green, FontStyle.Bold);
        _stateProgress = TarkovUi.Label(13, TarkovUi.Amber, FontStyle.Bold);
        _stateIdle = TarkovUi.Label(13, TarkovUi.Dim, FontStyle.Bold);
        _need = TarkovUi.Label(13, TarkovUi.Red, FontStyle.Bold);
        _notice = TarkovUi.Label(15, TarkovUi.Text, FontStyle.Normal, TextAnchor.UpperLeft, true);
        _ticket = TarkovUi.Label(26, TarkovUi.Amber, FontStyle.Normal, TextAnchor.MiddleRight);
        _ticketUnit = TarkovUi.Label(12, TarkovUi.Dim, FontStyle.Normal, TextAnchor.MiddleLeft);
        _centerHeader = TarkovUi.Label(16, Color.white, FontStyle.Normal, TextAnchor.UpperCenter);
        _centerSmall = TarkovUi.Label(12, TarkovUi.Grey, FontStyle.Normal, TextAnchor.UpperCenter);
        _premiumPlate = TarkovUi.Tex(TarkovUi.Amber);
        _freePlate = TarkovUi.Tex(new Color(0.86f, 0.91f, 0.95f, 1f));
        _plateLabel = TarkovUi.Label(11, new Color(0.09f, 0.07f, 0.05f, 1f), FontStyle.Bold, TextAnchor.MiddleCenter);
        _centerClaimed = TarkovUi.Label(12, TarkovUi.Green, FontStyle.Bold, TextAnchor.UpperCenter);
        _centerReady = TarkovUi.Label(12, TarkovUi.Amber, FontStyle.Bold, TextAnchor.UpperCenter);
        _centerLocked = TarkovUi.Label(12, TarkovUi.Red, FontStyle.Bold, TextAnchor.UpperCenter);
        _account = TarkovUi.Label(11, TarkovUi.Amber, FontStyle.Bold);
        _wedgeLabel = TarkovUi.Label(12, Color.white, FontStyle.Bold, TextAnchor.MiddleCenter);
    }
}
