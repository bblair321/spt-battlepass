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
    private readonly Vector2[] _viewScroll = new Vector2[5];
    private Vector2 _trackScroll;
    private float _layoutWidth = 900f;
    private int _lastTickets = -1;
    private float _ticketFlashUntil;
    private BattlePassStatusDto _status;
    private string _error;
    private bool _loading = true;
    private bool _buying;
    private string _shopNotice;
    private string _shopQuery = "";
    private string _shopCategory = "";
    private bool _shopAffordableOnly;
    private readonly Dictionary<string, int> _buyQty = new Dictionary<string, int>(StringComparer.Ordinal);
    private string _hoverTpl;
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
    private GUIStyle _chipOn;
    private GUIStyle _chipOff;
    private GUIStyle _btnBuy;
    private GUIStyle _btnClose;
    private GUIStyle _stateComplete;
    private GUIStyle _stateProgress;
    private GUIStyle _stateIdle;
    private GUIStyle _cardStyle;
    private GUIStyle _need;
    private GUIStyle _notice;
    private GUIStyle _field;
    private GUIStyle _ticket;
    private GUIStyle _ticketUnit;
    private GUIStyle _centerHeader;
    private GUIStyle _centerSmall;
    private GUIStyle _account;
    private GUIStyle _accentComplete;
    private GUIStyle _accentProgress;
    private GUIStyle _accentIdle;
    private Texture2D _panelBg;
    private Texture2D _cardBg;
    private Texture2D _accent;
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
        _shopNotice = null;
        SoundUtil.Play("ButtonClick", "TabButton");
        Plugin.Instance.RefreshStatus();
    }

    public void Hide()
    {
        _visible = false;
        _capture = KeyCapture.None;
        SoundUtil.Play("MenuEscape", "ButtonClick");
    }

    public void SetStatus(BattlePassStatusDto status)
    {
        _status = status;
        _loading = false;
        _error = null;
        PrefetchShopIcons();
        PrefetchTrackIcons();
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
        _hoverTpl = null;
        _hoverCaption = null;
        float scale = Mathf.Max(0.75f, Screen.height / 1080f);
        float width = Mathf.Min(Screen.width - 80f, 1240f * scale);
        float height = Mathf.Min(Screen.height - 80f, 900f * scale);
        var window = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
        _layoutWidth = window.width - 48f;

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
            if (!window.Contains(ev.mousePosition))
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

        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), TarkovUi.OverlayTex);
        TarkovUi.Frame(window);

        GUILayout.BeginArea(new Rect(window.x + 24f, window.y + 18f, window.width - 48f, window.height - 36f));
        DrawHeader();

        string season = _status?.SeasonName ?? "Loading season...";
        GUILayout.Label(season, _header);
        if (!string.IsNullOrEmpty(_status?.SeasonThemeName))
        {
            string blurb = string.IsNullOrEmpty(_status.SeasonThemeBlurb)
                ? _status.SeasonThemeName
                : $"{_status.SeasonThemeName} — {_status.SeasonThemeBlurb}";
            GUILayout.Label(blurb, _small);
        }
        if (!string.IsNullOrEmpty(_shopNotice))
        {
            GUILayout.Label(_shopNotice, _notice);
        }
        GUILayout.Space(10f);

        GUILayout.BeginHorizontal();
        int challengeDone = CountCompleted(_status?.Challenges?.Daily)
                            + CountCompleted(_status?.Challenges?.Weekly)
                            + CountCompleted(_status?.Challenges?.Monthly);
        int challengeTotal = (_status?.Challenges?.Daily?.Count ?? 0)
                             + (_status?.Challenges?.Weekly?.Count ?? 0)
                             + (_status?.Challenges?.Monthly?.Count ?? 0);
        DrawViewButton(challengeTotal > 0 ? $"CHALLENGES  {challengeDone}/{challengeTotal}" : "CHALLENGES", View.Challenges);
        GUILayout.Space(6f);
        string trackLabel = _status != null && _status.TrackMaxLevel > 0
            ? $"TRACK  {_status.TrackLevel}/{_status.TrackMaxLevel}"
            : "TRACK";
        DrawViewButton(trackLabel, View.Track);
        GUILayout.Space(6f);
        DrawViewButton("EXCHANGE", View.Exchange);
        GUILayout.Space(6f);
        DrawViewButton("SEASON", View.Season);
        GUILayout.Space(6f);
        DrawViewButton("SETTINGS", View.Settings);
        GUILayout.EndHorizontal();
        GUILayout.Space(12f);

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
        else
        {
            if (_view == View.Exchange && _status.Shop != null && _status.Shop.Count > 0)
            {
                DrawShopFilters(_status.Shop);
            }

            int scrollIndex = (int)_view;
            _viewScroll[scrollIndex] = GUILayout.BeginScrollView(_viewScroll[scrollIndex]);
            if (_view == View.Challenges)
            {
                DrawChallengeBoard(_status);
            }
            else if (_view == View.Track)
            {
                DrawTrack(_status);
            }
            else if (_view == View.Exchange)
            {
                DrawShop(_status.Shop);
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
        }

        GUILayout.EndArea();
        DrawItemInspect();
    }

    private void DrawHeader()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("BATTLE PASS", _title);
        GUILayout.FlexibleSpace();
        if (_status != null)
        {
            DrawTicketChip(_status.Tickets);
            GUILayout.Space(12f);
        }

        if (_status != null && _status.Debug)
        {
            GUI.enabled = !_buying;
            int grant = _status.GrantAmount > 0 ? _status.GrantAmount : 10;
            if (GUILayout.Button($"GRANT {grant}", _button, GUILayout.Width(130f), GUILayout.Height(34f)))
            {
                Plugin.Instance.GrantTickets();
            }

            GUI.enabled = true;
            GUILayout.Space(8f);
        }

        if (GUILayout.Button("CLOSE", _btnClose, GUILayout.Width(100f), GUILayout.Height(34f)))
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
        GUIStyle style = _view == view ? _tabOn : _tabOff;
        if (GUILayout.Button(label, style, GUILayout.Height(36f), GUILayout.ExpandWidth(true)))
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
            if (status.Debug)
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
        _trackScroll = GUILayout.BeginScrollView(_trackScroll, false, false, GUILayout.Height(nodeHeight + 22f));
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
        GUILayout.Label("The outlined level is next. Free rewards sit above premium. Item rewards mail to SYSTEM.", _small);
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
        DrawTrackLane("FREE", tier.Free);
        GUILayout.Space(8f);
        DrawTrackLane("PREMIUM", tier.Premium);
        GUILayout.FlexibleSpace();
        GUILayout.EndVertical();
        Rect node = GUILayoutUtility.GetLastRect();
        GUI.color = previous;
        if (current)
        {
            TarkovUi.Outline(node, TarkovUi.Amber, 2f);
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
        GUILayout.Label(current ? "NOW" : "AFTER 10", _centerSmall);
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
            GUILayout.Label("Opens after level 10.", _smallWrap);
        }

        GUILayout.Space(8f);
        GUILayout.Label("Extra pass XP mails this season's cache.", _smallWrap);
        GUILayout.FlexibleSpace();
        GUILayout.EndVertical();
        Rect node = GUILayoutUtility.GetLastRect();
        GUI.color = previous;
        if (current)
        {
            TarkovUi.Outline(node, TarkovUi.Amber, 2f);
        }
    }

    private void DrawTrackLane(string lane, TrackRewardStatusDto reward)
    {
        GUILayout.Label(lane, _centerSmall);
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
        if (!string.IsNullOrEmpty(reward.Tpl))
        {
            DrawItemIcon(reward.Tpl, 44f, tint, reward.Name);
        }
        else
        {
            Rect area = GUILayoutUtility.GetRect(44f, 44f, GUILayout.Width(44f), GUILayout.Height(44f));
            GUI.DrawTexture(area, _iconBg);
            if (reward.Tickets > 0)
            {
                Color previous = GUI.color;
                GUI.color = tint;
                TicketArt.Draw(new Rect(area.x + 4f, area.y + 10f, area.width - 8f, area.height - 20f));
                GUI.color = previous;
            }
        }

        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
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

    private void DrawSettings()
    {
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
        const float gap = 8f;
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
        GUILayout.BeginVertical(GUILayout.Width(width));
        GUILayout.Label(total > 0 ? $"{title}  {done} / {total}" : title, _header);
        string expiry = FormatExpiry(challenges);
        if (!string.IsNullOrEmpty(expiry))
        {
            GUILayout.Label(expiry, _small);
        }

        DrawRerollButton(rerollBucket, challenges);
        GUILayout.Space(6f);
        if (challenges == null || challenges.Count == 0)
        {
            GUILayout.Label("No challenges in this set.", _small);
            GUILayout.EndVertical();
            return;
        }

        foreach (BattlePassChallengeDto challenge in challenges
                     .OrderBy(item => BattlePassSettings.IsPinned(item) ? 0 : 1)
                     .ThenBy(item => StateRank(ResolveState(item)))
                     .ThenBy(item => item.Name ?? ""))
        {
            string state = ResolveState(challenge);
            Color previousColor = GUI.color;
            if (state == "complete")
            {
                GUI.color = new Color(1f, 1f, 1f, 0.55f);
                GUILayout.BeginHorizontal(_cardStyle);
                GUILayout.Box(GUIContent.none, AccentBox(state), GUILayout.Width(3f), GUILayout.Height(22f));
                GUILayout.Space(8f);
                GUILayout.Label(challenge.Name, _header, GUILayout.Height(22f), GUILayout.MaxWidth(Mathf.Max(80f, width - 130f)));
                GUILayout.FlexibleSpace();
                GUILayout.Label(StateLabel(state), StateStyle(state), GUILayout.Height(22f));
                GUILayout.EndHorizontal();
                GUI.color = previousColor;
                GUILayout.Space(4f);
                continue;
            }

            GUILayout.BeginHorizontal(_cardStyle);
            GUILayout.Box(GUIContent.none, AccentBox(state), GUILayout.Width(3f), GUILayout.ExpandHeight(true));
            GUILayout.Space(8f);
            GUILayout.BeginVertical();
            GUILayout.Label(challenge.Name, _body);
            if (RaidProgress.IsAccountChallenge(challenge))
            {
                GUILayout.Label("ACCOUNT", _account);
            }

            if (!string.IsNullOrEmpty(challenge.Description))
            {
                GUILayout.Label(challenge.Description, _smallWrap);
            }

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{challenge.Progress} / {challenge.Target}", _small);
            GUILayout.FlexibleSpace();
            GUILayout.Label(StateLabel(state), StateStyle(state));
            GUILayout.EndHorizontal();
            DrawProgress(challenge.Progress, challenge.Target, state);
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            bool pinned = BattlePassSettings.IsPinned(challenge);
            if (GUILayout.Button(pinned ? "PINNED" : "PIN", pinned ? _tabOn : _button, GUILayout.Width(76f), GUILayout.Height(26f)))
            {
                BattlePassSettings.TogglePin(challenge);
                SoundUtil.Play("ButtonClick", "TabButton");
            }

            GUILayout.FlexibleSpace();
            if (challenge.Type == "HandOver")
            {
                GUI.enabled = !_buying;
                if (GUILayout.Button("TURN IN", _btnBuy, GUILayout.Width(84f), GUILayout.Height(26f)))
                {
                    Plugin.Instance.Handover(challenge.InstanceId);
                }

                GUI.enabled = true;
                GUILayout.Space(6f);
            }

            if (challenge.TicketReward > 0)
            {
                TicketArt.DrawLayout(16f);
                GUILayout.Space(4f);
            }

            string reward = challenge.TicketReward > 0 ? $"+{challenge.TicketReward}" : "";
            if (xp > 0)
            {
                reward = string.IsNullOrEmpty(reward) ? $"+{xp} XP" : reward + $"  ·  +{xp} XP";
            }

            if (!string.IsNullOrEmpty(reward))
            {
                GUILayout.Label(reward, _small, GUILayout.Height(26f));
            }

            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUI.color = previousColor;
            GUILayout.Space(6f);
        }

        GUILayout.EndVertical();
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

    private void DrawProgress(int progress, int target, string state)
    {
        float fraction = target <= 0 ? 0f : Mathf.Clamp01(progress / (float)target);
        Texture2D fill = state switch
        {
            "complete" => _barComplete,
            "in_progress" => _barFill,
            _ => _barIdle
        };
        Rect bar = GUILayoutUtility.GetRect(1f, 6f, GUILayout.ExpandWidth(true));
        GUI.DrawTexture(bar, _barBg);
        if (fraction > 0f)
        {
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * fraction, bar.height), fill);
        }
    }

    private void DrawShop(List<BattlePassShopOfferDto> shop)
    {
        if (shop == null || shop.Count == 0)
        {
            GUILayout.Label("The exchange is empty.", _body);
            return;
        }

        int tickets = _status?.Tickets ?? 0;
        List<BattlePassShopOfferDto> filtered = shop.Where(offer => OfferMatches(offer, tickets)).ToList();
        if (filtered.Count == 0)
        {
            GUILayout.Label("No offers match that search.", _body);
            GUILayout.Space(8f);
            if (GUILayout.Button("CLEAR FILTERS", _button, GUILayout.Width(160f), GUILayout.Height(32f)))
            {
                ClearShopFilters();
                SoundUtil.Play("ButtonClick", "TabButton");
            }

            return;
        }

        if (filtered.Count != shop.Count)
        {
            GUILayout.Label($"{filtered.Count} of {shop.Count} offers", _small);
            GUILayout.Space(6f);
        }

        foreach (var group in filtered
                     .GroupBy(offer => string.IsNullOrEmpty(offer.Category) ? "other" : offer.Category)
                     .OrderBy(group => CategoryOrder(group.Key)))
        {
            GUILayout.Label(CategoryLabel(group.Key), _header);
            GUILayout.Space(4f);
            List<BattlePassShopOfferDto> offers = group.OrderBy(item => item.Price).ThenBy(item => item.Name).ToList();
            float column = Mathf.Max(260f, Mathf.Floor((_layoutWidth - 24f) * 0.5f));
            for (int i = 0; i < offers.Count; i += 2)
            {
                GUILayout.BeginHorizontal();
                DrawShopOffer(offers[i], tickets, column);
                GUILayout.Space(8f);
                if (i + 1 < offers.Count)
                {
                    DrawShopOffer(offers[i + 1], tickets, column);
                }
                else
                {
                    GUILayout.Space(column);
                }

                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
            }

            GUILayout.Space(8f);
        }

        GUILayout.Space(8f);
        GUILayout.Label("Purchases are sent to Messages (SYSTEM). Collect them into stash from there.", _small);
    }

    private void DrawShopOffer(BattlePassShopOfferDto offer, int tickets, float width)
    {
        bool soldOut = offer.StockRemaining != null && offer.StockRemaining <= 0;
        bool canAfford = tickets >= offer.Price;
        bool canBuy = !_buying && !soldOut && canAfford;
        string stock = offer.StockRemaining == null ? "unlimited" : $"{offer.StockRemaining} left";
        Color iconTint = soldOut ? new Color(1f, 1f, 1f, 0.35f) : Color.white;

        GUILayout.BeginVertical(_cardStyle, GUILayout.Width(width));
        GUILayout.BeginHorizontal();
        DrawItemIcon(offer.Tpl, 52f, iconTint, offer.Name);
        GUILayout.Space(8f);
        GUILayout.BeginVertical();
        GUILayout.Label(offer.Name, _body);
        string meta = offer.Preset
            ? "Default build  ·  assembled"
            : $"{offer.Count}x  ·  {stock}";
        GUILayout.Label(meta, _small);
        if (soldOut)
        {
            GUILayout.Label("Sold out this season.", _need);
        }
        else if (!canAfford)
        {
            GUILayout.Label($"{offer.Price - tickets} short", _need);
        }

        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        TicketArt.DrawLayout(20f);
        GUILayout.Space(6f);
        GUILayout.Label(offer.Price.ToString("N0"), _header, GUILayout.Height(20f));
        GUILayout.FlexibleSpace();
        int qty = BuyQuantity(offer, tickets);
        int maxQty = MaxBuyQuantity(offer, tickets);
        GUI.enabled = canBuy && maxQty > 1;
        if (GUILayout.Button("−", _button, GUILayout.Width(28f), GUILayout.Height(32f)))
        {
            _buyQty[offer.Id ?? ""] = Math.Max(1, qty - 1);
            SoundUtil.Play("ButtonClick", "TabButton");
        }

        GUI.enabled = true;
        GUILayout.Label(qty.ToString(), _body, GUILayout.Width(22f), GUILayout.Height(32f));
        GUI.enabled = canBuy && qty < maxQty;
        if (GUILayout.Button("+", _button, GUILayout.Width(28f), GUILayout.Height(32f)))
        {
            _buyQty[offer.Id ?? ""] = Math.Min(maxQty, qty + 1);
            SoundUtil.Play("ButtonClick", "TabButton");
        }

        GUI.enabled = canBuy;
        string buyLabel = soldOut ? "SOLD OUT" : qty > 1 ? $"BUY {qty}" : "BUY";
        if (GUILayout.Button(buyLabel, soldOut ? _button : _btnBuy, GUILayout.Width(90f), GUILayout.Height(32f)))
        {
            Plugin.Instance.BuyOffer(offer.Id, qty);
        }

        GUI.enabled = true;
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();
    }

    private void DrawShopFilters(List<BattlePassShopOfferDto> shop)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Search", _small, GUILayout.Width(64f));
        string nextQuery = GUILayout.TextField(_shopQuery ?? "", _field, GUILayout.Height(30f), GUILayout.ExpandWidth(true));
        if (nextQuery != _shopQuery)
        {
            _shopQuery = nextQuery;
            _viewScroll[(int)View.Exchange] = Vector2.zero;
        }

        bool filtering = ShopFiltersActive();
        GUI.enabled = filtering;
        if (GUILayout.Button("CLEAR", _button, GUILayout.Width(80f), GUILayout.Height(30f)))
        {
            ClearShopFilters();
            SoundUtil.Play("ButtonClick", "TabButton");
        }

        GUI.enabled = true;
        DrawShopChip("CAN AFFORD", _shopAffordableOnly, () =>
        {
            _shopAffordableOnly = !_shopAffordableOnly;
            _viewScroll[(int)View.Exchange] = Vector2.zero;
        });
        GUILayout.EndHorizontal();
        GUILayout.Space(6f);

        DrawWrappedCategoryChips(shop);
        GUILayout.Space(10f);
    }

    private void DrawWrappedCategoryChips(List<BattlePassShopOfferDto> shop)
    {
        var chips = new List<(string Id, string Label)> { ("", "ALL") };
        foreach (string category in shop
                     .Select(offer => string.IsNullOrEmpty(offer.Category) ? "other" : offer.Category)
                     .Distinct()
                     .OrderBy(CategoryOrder))
        {
            chips.Add((category, CategoryLabel(category)));
        }

        GUILayout.BeginHorizontal();
        float used = 0f;
        foreach ((string id, string label) in chips)
        {
            float width = Mathf.Clamp(_chipOff.CalcSize(new GUIContent(label)).x + 28f, 64f, 180f);
            if (used > 0f && used + width > _layoutWidth)
            {
                GUILayout.EndHorizontal();
                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                used = 0f;
            }

            bool selected = string.IsNullOrEmpty(id)
                ? string.IsNullOrEmpty(_shopCategory)
                : string.Equals(_shopCategory, id, StringComparison.OrdinalIgnoreCase);
            DrawShopChip(label, selected, () =>
            {
                _shopCategory = string.IsNullOrEmpty(id)
                    ? ""
                    : string.Equals(_shopCategory, id, StringComparison.OrdinalIgnoreCase) ? "" : id;
                _viewScroll[(int)View.Exchange] = Vector2.zero;
            }, width);
            used += width + 4f;
        }

        GUILayout.EndHorizontal();
    }

    private void DrawShopChip(string label, bool selected, Action onClick, float width = 0f)
    {
        GUIStyle style = selected ? _chipOn : _chipOff;
        bool clicked = width > 0f
            ? GUILayout.Button(label, style, GUILayout.Height(28f), GUILayout.Width(width))
            : GUILayout.Button(label, style, GUILayout.Height(28f));
        if (clicked)
        {
            onClick();
            SoundUtil.Play("ButtonClick", "TabButton");
        }

        GUILayout.Space(4f);
    }

    private bool OfferMatches(BattlePassShopOfferDto offer, int tickets)
    {
        if (offer == null)
        {
            return false;
        }

        string category = string.IsNullOrEmpty(offer.Category) ? "other" : offer.Category;
        if (!string.IsNullOrEmpty(_shopCategory) && !string.Equals(category, _shopCategory, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool soldOut = offer.StockRemaining != null && offer.StockRemaining <= 0;
        if (_shopAffordableOnly && (soldOut || tickets < offer.Price))
        {
            return false;
        }

        string query = (_shopQuery ?? "").Trim();
        if (query.Length == 0)
        {
            return true;
        }

        return (offer.Name ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
               || CategoryLabel(category).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
               || (offer.Id ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
               || (offer.Preset && "preset".IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private bool ShopFiltersActive()
    {
        return !string.IsNullOrWhiteSpace(_shopQuery)
               || !string.IsNullOrEmpty(_shopCategory)
               || _shopAffordableOnly;
    }

    private void ClearShopFilters()
    {
        _shopQuery = "";
        _shopCategory = "";
        _shopAffordableOnly = false;
        _viewScroll[(int)View.Exchange] = Vector2.zero;
        GUI.FocusControl(null);
    }

    private int BuyQuantity(BattlePassShopOfferDto offer, int tickets)
    {
        int max = MaxBuyQuantity(offer, tickets);
        if (max < 1)
        {
            return 1;
        }

        string id = offer.Id ?? "";
        if (!_buyQty.TryGetValue(id, out int qty))
        {
            qty = 1;
        }

        return Math.Max(1, Math.Min(max, qty));
    }

    private static int MaxBuyQuantity(BattlePassShopOfferDto offer, int tickets)
    {
        if (offer == null || offer.Price < 0)
        {
            return 1;
        }

        int max = 10;
        if (offer.StockRemaining != null)
        {
            max = Math.Min(max, Math.Max(0, offer.StockRemaining.Value));
        }

        if (offer.Price > 0)
        {
            max = Math.Min(max, tickets / offer.Price);
        }

        return Math.Max(0, max);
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
                DrawItemIcon(item.Tpl, 36f, Color.white, item.Name);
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
        if (string.IsNullOrEmpty(_hoverTpl) || Event.current == null)
        {
            return;
        }

        string description = BattlePassItemIcons.Description(_hoverTpl);
        Vector2 mouse = Event.current.mousePosition;
        float width = 280f;
        float height = string.IsNullOrEmpty(description) ? 78f : 132f;
        float x = Mathf.Min(mouse.x + 18f, Screen.width - width - 12f);
        float y = Mathf.Min(mouse.y + 18f, Screen.height - height - 12f);
        var box = new Rect(x, y, width, height);
        GUI.DrawTexture(box, _cardBg != null ? _cardBg : TarkovUi.PanelTex);
        TarkovUi.Frame(box);
        GUILayout.BeginArea(new Rect(box.x + 10f, box.y + 10f, box.width - 20f, box.height - 20f));
        GUILayout.BeginHorizontal();
        DrawItemIcon(_hoverTpl, 52f, Color.white, trackHover: false);
        GUILayout.Space(8f);
        GUILayout.BeginVertical();
        GUILayout.Label(string.IsNullOrEmpty(_hoverCaption) ? "Item" : _hoverCaption, _body);
        if (!string.IsNullOrEmpty(description))
        {
            GUILayout.Label(description, _smallWrap);
        }

        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private void DrawItemIcon(string tpl, float size, Color tint, string caption = null, bool trackHover = true)
    {
        Rect area = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));
        GUI.DrawTexture(area, _iconBg);
        BattlePassItemIcons.Request(tpl);
        Sprite sprite = BattlePassItemIcons.Get(tpl);
        if (trackHover && Event.current != null && area.Contains(Event.current.mousePosition) && !string.IsNullOrEmpty(tpl))
        {
            _hoverTpl = tpl;
            _hoverCaption = caption;
            _hoverMouse = Event.current.mousePosition;
        }

        if (sprite != null)
        {
            BattlePassItemIcons.Draw(area, sprite, tint);
            return;
        }

        if (!BattlePassItemIcons.IsLoading(tpl) || Event.current.type != EventType.Repaint)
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
            BattlePassItemIcons.Request(offer.Tpl);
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
                BattlePassItemIcons.Request(item.Tpl);
            }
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
                BattlePassItemIcons.Request(tier.Free.Tpl);
            }

            if (!string.IsNullOrEmpty(tier.Premium?.Tpl))
            {
                BattlePassItemIcons.Request(tier.Premium.Tpl);
            }
        }
    }

    private static string CategoryLabel(string category)
    {
        return category switch
        {
            "ammo" => "AMMO",
            "medical" => "MEDICAL",
            "provisions" => "PROVISIONS",
            "hideout" => "HIDEOUT",
            "barter" => "BARTER",
            "cases" => "CASES",
            "weapons" => "WEAPONS",
            "armor" => "ARMOR",
            "keys" => "KEYS",
            "rare" => "RARE",
            _ => category.ToUpperInvariant()
        };
    }

    private static int CategoryOrder(string category)
    {
        return category switch
        {
            "ammo" => 0,
            "medical" => 1,
            "provisions" => 2,
            "hideout" => 3,
            "barter" => 4,
            "cases" => 5,
            "weapons" => 6,
            "armor" => 7,
            "keys" => 8,
            "rare" => 9,
            _ => 10
        };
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
        _rowBg = TarkovUi.ItemTex;
        _iconBg = TarkovUi.IconTex;
        _barBg = TarkovUi.BarBgTex;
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
        _accentComplete = new GUIStyle(GUIStyle.none) { normal = { background = _barComplete } };
        _accentProgress = new GUIStyle(GUIStyle.none) { normal = { background = _barFill } };
        _accentIdle = new GUIStyle(GUIStyle.none) { normal = { background = _barIdle } };

        _title = TarkovUi.Label(26, TarkovUi.Amber, FontStyle.Bold);
        _header = TarkovUi.Label(16, Color.white, FontStyle.Bold);
        _body = TarkovUi.Label(16, TarkovUi.Text, FontStyle.Normal, TextAnchor.UpperLeft, true);
        _small = TarkovUi.Label(13, TarkovUi.Grey);
        _smallWrap = TarkovUi.Label(13, TarkovUi.Grey, wrap: true);
        _button = TarkovUi.Button(13, TarkovUi.Grey, TarkovUi.Btn, TarkovUi.Amber, TarkovUi.BtnHover);
        _tabOn = TarkovUi.Button(13, TarkovUi.Amber, TarkovUi.TabOn, TarkovUi.Amber, TarkovUi.BtnHover);
        _tabOff = TarkovUi.Button(13, TarkovUi.Grey, TarkovUi.Btn, TarkovUi.Amber, TarkovUi.BtnHover);
        _chipOn = TarkovUi.Button(12, TarkovUi.Amber, TarkovUi.TabOn, Color.white, TarkovUi.BtnHover);
        _chipOff = TarkovUi.Button(12, TarkovUi.Grey, TarkovUi.Btn, TarkovUi.Amber, TarkovUi.BtnHover);
        _btnBuy = TarkovUi.Button(13, TarkovUi.Amber, TarkovUi.TabOn, Color.white, TarkovUi.BtnHover);
        _btnClose = TarkovUi.Button(13, TarkovUi.Grey, TarkovUi.Btn, Color.white, TarkovUi.CloseHover);
        _stateComplete = TarkovUi.Label(13, TarkovUi.Green, FontStyle.Bold);
        _stateProgress = TarkovUi.Label(13, TarkovUi.Amber, FontStyle.Bold);
        _stateIdle = TarkovUi.Label(13, TarkovUi.Dim, FontStyle.Bold);
        _need = TarkovUi.Label(13, TarkovUi.Red, FontStyle.Bold);
        _notice = TarkovUi.Label(16, TarkovUi.Amber, FontStyle.Bold, TextAnchor.UpperLeft, true);
        _ticket = TarkovUi.Label(26, TarkovUi.Amber, FontStyle.Bold, TextAnchor.MiddleRight);
        _ticketUnit = TarkovUi.Label(13, TarkovUi.Dim, FontStyle.Bold, TextAnchor.MiddleLeft);
        _centerHeader = TarkovUi.Label(18, Color.white, FontStyle.Bold, TextAnchor.UpperCenter);
        _centerSmall = TarkovUi.Label(12, TarkovUi.Grey, FontStyle.Bold, TextAnchor.UpperCenter);
        _account = TarkovUi.Label(11, TarkovUi.Amber, FontStyle.Bold);
        _field = new GUIStyle(GUI.skin.textField)
        {
            fontSize = 15,
            alignment = TextAnchor.MiddleLeft,
            font = TarkovUi.Font,
            border = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(10, 10, 6, 6)
        };
        _field.normal.textColor = TarkovUi.Text;
        _field.normal.background = TarkovUi.Tex(new Color(0.09f, 0.09f, 0.095f, 1f));
        _field.focused.textColor = Color.white;
        _field.focused.background = TarkovUi.Tex(new Color(0.12f, 0.11f, 0.08f, 1f));
    }
}
