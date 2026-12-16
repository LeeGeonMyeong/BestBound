using System;
using System.Collections.Generic;
using System.Linq;
using Beastbound.Combat;
using Beastbound.Core;
using Beastbound.Creatures;
using Beastbound.Services;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace Beastbound.UI
{
    /// <summary>Playable runtime UI; replace placeholder portraits with approved art without changing combat.</summary>
    public sealed class BeastboundPrototype : MonoBehaviour
    {
        private const string SaveKey = "beastbound_local_profile_v1";
        private static readonly Color Ink = new Color32(14, 22, 34, 255), Panel = new Color32(29, 43, 60, 255),
            Gold = new Color32(244, 199, 113, 255), Pale = new Color32(229, 236, 241, 255), Muted = new Color32(145, 170, 191, 255),
            Green = new Color32(71, 185, 146, 255), Red = new Color32(215, 94, 90, 255);
        private Canvas canvas;
        private RectTransform root;
        private TMP_FontAsset font;
        private PlayerRoster roster;
        private Expedition expedition;
        private int selectedSlot, selectedRegion;
        private string message = "게스트로 로그인하여 모험을 시작하세요.";
        private Action pendingClick;
        private BattleAction selectedAction = BattleAction.Attack;
        private float nextEnemyAction;
        private float effectDuration = .72f;
        private float effectImpact = .24f;
        private readonly List<BattleSkillEffect> skillEffects = new List<BattleSkillEffect>();
        private bool animating;
        private float effectStarted;
        private CombatFeedback[] effects = Array.Empty<CombatFeedback>();
        private readonly Dictionary<Combatant, Image> battlePortraits = new Dictionary<Combatant, Image>();
        private readonly Dictionary<Combatant, Vector2> restingPositions = new Dictionary<Combatant, Vector2>();
        private readonly Dictionary<Combatant, Vector2> portraitCenters = new Dictionary<Combatant, Vector2>();
        private readonly List<(TMP_Text label, Vector2 start, Color color)> floatingLabels = new List<(TMP_Text, Vector2, Color)>();
        private enum Screen { Login, Starter, Main, Codex, Party, Expedition, Battle, Result, Duel }
        private Screen page;
        private Screen partyReturn = Screen.Main;
        private string modal;
        private bool rewardedThisBattle;
        private float adEnds;
        private Action adReward;
        private FirebaseGuest server;
        // Online friendly match (room code). While inDuel, the battle screen shows duel.Battle instead of the expedition.
        private DuelRoom duel;
        private bool inDuel;
        private string duelCode = "";
        private bool duelCodeDirty;
        private int duelRevisionShown = -1;
        private UnityEngine.InputSystem.Keyboard typingKeyboard;
        private BattleSession ActiveBattle => inDuel ? duel.Battle : expedition?.Battle;
        private int BattleRegion => inDuel ? duel.Arena : expedition.Region;
        private bool CanAct(BattleSession battle) => inDuel ? duel.IsMyTurn : battle.IsPlayerTurn;
        private bool loggingIn;
        private bool secondGuest;
        private string selectedStarter;
        private Texture2D mapShadeTexture, mapPlaqueTexture, mapGlowTexture;
        private RawImage mapSelectionGlow;
        private Texture2D battleShadowTexture, battleRingTexture, battleBurstTexture, battleGroundTexture;
        private Texture2D compactPanelTexture, compactTileTexture, compactSelectedTexture, compactAvatarTexture, compactLogTexture;
        private readonly List<(RawImage image, Vector2 baseSize, Color color)> battleBursts = new List<(RawImage, Vector2, Color)>();
        // Coordinates taken from the editable 1672 x 941 source SVG, in encounter order.
        private static readonly Vector2[] MapCenters = {
            new Vector2(235,282), new Vector2(630,282), new Vector2(1034,282), new Vector2(1436,282),
            new Vector2(1436,552), new Vector2(1034,552), new Vector2(630,552), new Vector2(235,552),
            new Vector2(235,874), new Vector2(630,874), new Vector2(1034,874), new Vector2(1436,874)
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindFirstObjectByType<BeastboundPrototype>() == null)
                new GameObject("BEASTBOUND Runtime").AddComponent<BeastboundPrototype>();
        }

        private void Start()
        {
            server = gameObject.AddComponent<FirebaseGuest>();
            duel = gameObject.AddComponent<DuelRoom>(); duel.Init(server);
            roster = Load(); BindExpedition();
            var sourceFont = Resources.Load<Font>("Fonts/NotoSansKR-Bold");
            if (sourceFont == null) sourceFont = Font.CreateDynamicFontFromOSFont(new[] { "맑은 고딕", "Malgun Gothic", "Noto Sans KR" }, 18);
            if (sourceFont != null) font = TMP_FontAsset.CreateFontAsset(sourceFont, 90, 9, GlyphRenderMode.SDFAA, 2048, 2048, AtlasPopulationMode.Dynamic, true);
            if (font == null) font = TMP_Settings.defaultFontAsset;
            var canvasObject = new GameObject("BEASTBOUND UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false); canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720); scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            // Cover the whole actual viewport, including letterbox areas on non-16:9 editor displays.
            var backdrop = Box(canvasObject.transform, "Screen backdrop", 0, 0, 1280, 720, Ink).rectTransform;
            backdrop.anchorMin = Vector2.zero; backdrop.anchorMax = Vector2.one; backdrop.offsetMin = backdrop.offsetMax = Vector2.zero;
            if (Camera.main != null) { Camera.main.clearFlags = CameraClearFlags.SolidColor; Camera.main.backgroundColor = Ink; }
            root = Box(canvasObject.transform, "Viewport", 0, 0, 1280, 720, Ink).rectTransform;
            root.anchorMin = root.anchorMax = new Vector2(.5f, .5f); root.pivot = new Vector2(.5f, .5f); root.anchoredPosition = Vector2.zero;
            EnsureInputSystem();
            Draw();
        }

        private static void EnsureInputSystem()
        {
            var events = EventSystem.current;
            if (events == null) events = new GameObject("BEASTBOUND EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();
            // Only one enabled input module on the active EventSystem. Legacy modules don't process the configured new input backend.
            foreach (var oldModule in events.GetComponents<BaseInputModule>()) oldModule.enabled = false;
            var module = events.GetComponent<InputSystemUIInputModule>();
            if (module == null) module = events.gameObject.AddComponent<InputSystemUIInputModule>();
            module.enabled = false;
            module.AssignDefaultActions();
            module.enabled = true;
            events.enabled = true;
            events.UpdateModules();
        }

        // Rebuild UI after the EventSystem finishes its press/release processing, rather than destroying the pressed button inside its callback.
        private void QueueClick(Action action) { if (pendingClick == null) pendingClick = action; }
        private void LateUpdate()
        {
            if (pendingClick == null) return;
            var action = pendingClick; pendingClick = null;
            action.Invoke();
        }

        [SerializeField, Range(0f, 1f)] private float musicVolume = .31f;
        private AudioSource music, outgoingMusic;
        private int musicIndex = -1;

        private AudioSource CreateMusicChannel()
        {
            var channel = gameObject.AddComponent<AudioSource>();
            channel.playOnAwake = false;
            channel.loop = true;
            channel.spatialBlend = 0f;
            channel.volume = 0f;
            return channel;
        }

        private void SelectMusic()
        {
            int index = page == Screen.Battle ? BattleRegion + 1 : 0;
            if (index == musicIndex) return;
            var clip = Resources.Load<AudioClip>($"Music/BGM_{index:00}");
            if (clip == null) return;
            if (music == null)
            {
                music = CreateMusicChannel();
                outgoingMusic = CreateMusicChannel();
            }
            (music, outgoingMusic) = (outgoingMusic, music);
            musicIndex = index;
            if (music.clip == clip && music.isPlaying) return;
            music.Stop();
            music.volume = 0f;
            music.clip = clip;
            music.Play();
        }

        private void UpdateMusic()
        {
            if (music == null) return;
            float step = Time.unscaledDeltaTime * .44f;
            float level = animating && page == Screen.Battle ? musicVolume * .68f : musicVolume;
            music.volume = Mathf.MoveTowards(music.volume, level, step);
            if (outgoingMusic.clip == null) return;
            outgoingMusic.volume = Mathf.MoveTowards(outgoingMusic.volume, 0f, step);
            if (outgoingMusic.volume <= 0f)
            {
                outgoingMusic.Stop();
                outgoingMusic.clip = null;
            }
        }

        private void Update()
        {
            UpdateMusic();
            if (page == Screen.Expedition && mapSelectionGlow != null)
            {
                float pulse = .68f + .22f * Mathf.Sin(Time.unscaledTime * 2.5f);
                mapSelectionGlow.color = new Color(1f, .76f, .23f, pulse);
            }
            if (modal == "ad" && Time.unscaledTime >= adEnds) { var reward = adReward; adReward = null; modal = null; reward?.Invoke(); Draw(); }
            UpdateDuelLobby();
            if (page != Screen.Battle || ActiveBattle == null) return;
            var battle = ActiveBattle;
            if (animating)
            {
                float progress = Mathf.Clamp01((Time.unscaledTime - effectStarted) / effectDuration);
                AnimateTurn(progress);
                if (progress >= 1f)
                {
                    animating = false; effects = Array.Empty<CombatFeedback>();
                    if (BattleOver(battle)) FinishBattle();
                    else { nextEnemyAction = Time.unscaledTime + .35f; Draw(); }
                }
                return;
            }
            AnimateIdle();
            if (BattleOver(battle)) { FinishBattle(); return; }
            if (inDuel)
            {
                var step = duel.TakeRemoteMove();
                if (step == DuelStep.Applied) { PlayTurnEffects(); return; }
                if (step == DuelStep.Ended) { FinishBattle(); return; }
                if (duel.Revision != duelRevisionShown && modal == null) { duelRevisionShown = duel.Revision; Draw(); }
            }
            if (CanAct(battle) && modal == null && UnityEngine.InputSystem.Keyboard.current != null)
            {
                var keyboard = UnityEngine.InputSystem.Keyboard.current;
                if (keyboard.digit1Key.wasPressedThisFrame || keyboard.numpad1Key.wasPressedThisFrame) QueueClick(() => SelectBattleAction(BattleAction.Attack));
                if (keyboard.digit2Key.wasPressedThisFrame || keyboard.numpad2Key.wasPressedThisFrame) QueueClick(() => SelectBattleAction(BattleAction.Skill));
            }
            if (!inDuel && !battle.IsPlayerTurn && Time.unscaledTime >= nextEnemyAction)
            {
                if (battle.EnemyAct()) PlayTurnEffects();
            }
        }

        // The clips include their own wind-up and impact. Play once per action, even for multiple targets.
        private AudioSource combatSound;

        private void PlayCombatSound()
        {
            var action = effects.FirstOrDefault(f => f.Actor != null && f.Kind != FeedbackKind.Burn);
            if (action.Actor == null) return;
            string folder = action.Skill ? "Skill" : "Attack";
            var clip = Resources.Load<AudioClip>($"CombatAudio/{folder}/{action.Actor.Species.Id}");
            if (clip == null) return;
            if (combatSound == null)
            {
                combatSound = gameObject.AddComponent<AudioSource>();
                combatSound.playOnAwake = false;
                combatSound.loop = false;
                combatSound.spatialBlend = 0f;
                combatSound.volume = .75f;
            }
            combatSound.clip = clip;
            combatSound.Play();
        }

        private void PlayTurnEffects()
        {
            effects = ActiveBattle.LastFeedback.ToArray();
            var skill = effects.FirstOrDefault(effect => effect.Skill);
            effectDuration = skill.Skill ? 1.47f : .72f;
            effectImpact = skill.Skill ? .43f : .24f;
            animating = true; effectStarted = Time.unscaledTime;
            PlayCombatSound();
            Draw();
            if (skill.Skill && skill.Actor != null)
            {
                var banner = Box(root, "Skill cast banner", 405, 142, 470, 47, new Color32(15, 25, 40, 235));
                Label(banner.transform, 12, 0, 446, 47, skill.Actor.Species.SkillName, 25, Gold, true, TextAnchor.MiddleCenter);
            }
            foreach (var fx in effects)
            {
                if (!portraitCenters.TryGetValue(fx.Target, out var center)) continue;
                var visual = Rect(root, "Skill effect", 0, 0, 1280, 720).gameObject.AddComponent<BattleSkillEffect>();
                Vector2 source = fx.Actor != null && portraitCenters.TryGetValue(fx.Actor, out var actorCenter) ? actorCenter : center;
                visual.Source = new Vector2(source.x, -source.y);
                visual.Target = new Vector2(center.x, -center.y);
                visual.Feedback = fx;
                visual.raycastTarget = false;
                skillEffects.Add(visual);
                Color color = fx.Kind == FeedbackKind.Heal ? Green : fx.Kind == FeedbackKind.Shield ? new Color32(93, 196, 246, 255) : fx.Kind == FeedbackKind.Burn ? new Color32(250, 151, 70, 255) : Gold;
                if (battleBurstTexture != null)
                {
                    float size = fx.Skill ? 250f : 148f;
                    var burst = MapImage(root, "Impact VFX", center.x - size / 2f, center.y - size / 2f, size, size, battleBurstTexture, new Color(color.r, color.g, color.b, 0));
                    burst.rectTransform.pivot = new Vector2(.5f, .5f); burst.rectTransform.anchoredPosition = new Vector2(center.x, -center.y);
                    battleBursts.Add((burst, new Vector2(size, size), color));
                }
                string value = fx.Kind == FeedbackKind.Heal ? $"+{fx.Amount} 회복" : fx.Kind == FeedbackKind.Shield ? $"+{fx.Amount} 보호막" : fx.Blocked > 0 && fx.Amount == 0 ? "방어" : $"-{fx.Amount}";
                var text = Label(root, center.x - 96, center.y - 45, 192, 50, value, fx.Skill ? 36 : 29, color, true, TextAnchor.MiddleCenter);
                text.outlineColor = new Color(0, 0, 0, .85f); text.outlineWidth = .15f;
                floatingLabels.Add((text, text.rectTransform.anchoredPosition, color));
            }
        }

        private void AnimateIdle()
        {
            int index = 0;
            foreach (var entry in battlePortraits)
            {
                if (!restingPositions.TryGetValue(entry.Key, out var position)) continue;
                entry.Value.rectTransform.anchoredPosition = position + (entry.Key.Alive ? new Vector2(0, Mathf.Sin(Time.unscaledTime * 2.2f + index++ * 1.1f) * 3.5f) : Vector2.zero);
            }
        }

        private void AnimateTurn(float progress)
        {
            foreach (var visual in skillEffects) visual.SetProgress(progress);
            float impactProgress = Mathf.InverseLerp(effectImpact, 1f, progress);
            foreach (var entry in battlePortraits)
            {
                var unit = entry.Key; var img = entry.Value; var rect = img.rectTransform;
                if (!restingPositions.TryGetValue(unit, out var basePosition)) continue;
                float direction = unit.IsAlly ? 1f : -1f;
                var dealt = effects.Where(f => f.Actor == unit && f.Target != unit && f.Kind == FeedbackKind.Damage).ToArray();
                var hits = effects.Where(f => f.Target == unit && (f.Kind == FeedbackKind.Damage || f.Kind == FeedbackKind.Burn)).ToArray();
                float lunge = dealt.Length > 0 ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(progress * 1.85f)) * (dealt.Any(d => d.Skill) ? 118f : 82f) * direction : 0;
                float hit = hits.Length > 0 ? Mathf.Sin(impactProgress * 26f) * (1f - impactProgress) * 9f : 0;
                rect.anchoredPosition = basePosition + new Vector2(lunge + hit, 0);
                if (hits.Length > 0 && impactProgress > 0f && impactProgress < .5f)
                    img.color = Color.Lerp(Color.white, new Color32(255, 126, 104, 255), Mathf.Sin(impactProgress * 2f * Mathf.PI));
                else img.color = Color.white;
                if (!unit.Alive) img.color = new Color(.7f, .7f, .75f, Mathf.Lerp(1f, .22f, progress));
                var heal = effects.Any(f => f.Target == unit && (f.Kind == FeedbackKind.Heal || f.Kind == FeedbackKind.Shield));
                if (heal) img.color = Color.Lerp(Color.white, Green, Mathf.Sin(progress * Mathf.PI) * .35f);
            }
            foreach (var entry in floatingLabels)
            {
                entry.label.rectTransform.anchoredPosition = entry.start + new Vector2(0, 45f * impactProgress);
                var c = entry.color; c.a = Mathf.Min(impactProgress * 12f, (1f - impactProgress) * 4f); entry.label.color = c;
            }
            foreach (var burst in battleBursts)
            {
                burst.image.rectTransform.sizeDelta = burst.baseSize * Mathf.Lerp(.45f, 1.25f, impactProgress);
                var color = burst.color; color.a = Mathf.Min(1f, impactProgress * 18f) * Mathf.Pow(1f - impactProgress, 2f); burst.image.color = color;
            }
        }

        private static PlayerRoster Load(bool alternate = false)
        {
            string key = alternate ? SaveKey + "_second" : SaveKey;
            try
            {
                if (PlayerPrefs.HasKey(key))
                {
                    var loaded = JsonUtility.FromJson<PlayerRoster>(PlayerPrefs.GetString(key));
                    loaded?.UpgradeLegacyCollection();
                    if (loaded != null && loaded.owned != null && loaded.party != null && loaded.IsValidProfile &&
                        loaded.owned.All(id => CreatureCatalog.TryGet(id, out _)) && loaded.gold >= 0 && loaded.seals >= 0)
                    { loaded.unlockedRegion = Mathf.Clamp(loaded.unlockedRegion, 0, Expedition.Encounters.Count - 1); return loaded; }
                }
            }
            catch (Exception e) { Debug.LogWarning("Local profile unavailable: " + e.Message); }
            return PlayerRoster.NewGame();
        }
        private void BindExpedition()
        {
            expedition = new Expedition(roster);
            expedition.EventRecorded += (kind, value) => { roster.Record(kind, value); if (kind == "game_over" && value == "Defeat") roster.Record("defeat", value); Debug.Log($"BEASTBOUND EVENT {kind}: {value}"); Save(); };
        }
        private void Save() { PlayerPrefs.SetString(secondGuest ? SaveKey + "_second" : SaveKey, JsonUtility.ToJson(roster)); PlayerPrefs.Save(); server?.Save(roster); }
        private bool BattleOver(BattleSession battle) => battle.Result != BattleResult.InProgress || (inDuel && duel.State != DuelState.Playing);

        private void FinishBattle()
        {
            if (inDuel)
            {
                // Friendly match: no rewards, ads or expedition progress. Damage only lasted for this match.
                roster.Record("duel_end", duel.State == DuelState.Failed ? "error" : duel.Won ? "win" : "lose"); Save();
                inDuel = false; modal = null; page = Screen.Duel; duelRevisionShown = duel.Revision; Draw();
                return;
            }
            expedition.Finish(); Save(); page = Screen.Result; message = "";
            if (roster.battlesEnded > 0 && roster.battlesEnded % 3 == 0) StartAd(false);
            Draw();
        }
        private void BeginBattle()
        {
            if (!expedition.Start(selectedRegion)) { message = "탐험할 수 없습니다. 파티와 지역 해금 상태를 확인하세요."; Draw(); return; }
            rewardedThisBattle = false; page = Screen.Battle; selectedAction = BattleAction.Attack; nextEnemyAction = Time.unscaledTime + .6f; Draw();
        }

        private void Draw()
        {
            SelectMusic();
            mapSelectionGlow = null;
            for (int i = root.childCount - 1; i >= 0; i--) { var child = root.GetChild(i); child.gameObject.SetActive(false); Destroy(child.gameObject); }
            battlePortraits.Clear(); restingPositions.Clear(); portraitCenters.Clear(); floatingLabels.Clear(); battleBursts.Clear(); skillEffects.Clear();
            if (page != Screen.Main && page != Screen.Party)
            {
                Box(root, "Header", 0, 0, 1280, 76, new Color32(20, 32, 47, 255));
                Label(root, 28, 5, 520, 46, "BEASTBOUND", 34, Gold, true);
                Label(root, 30, 48, 570, 23, "야수 계약자  /  개발 버전", 15, Muted);
                if (page != Screen.Login) Label(root, 790, 12, 460, 50, $"골드 {roster.gold}     포획 인장 {roster.seals}     도감 {roster.owned.Count}/12", 19, Pale, true, TextAnchor.MiddleRight);
            }
            if (page == Screen.Login) DrawLogin();
            else if (page == Screen.Starter) DrawStarter();
            else if (page == Screen.Main) DrawMain();
            else if (page == Screen.Codex) DrawCodex();
            else if (page == Screen.Party) DrawParty();
            else if (page == Screen.Expedition) DrawExpedition();
            else if (page == Screen.Battle) DrawBattle();
            else if (page == Screen.Duel) DrawDuel();
            else DrawResult();
            if (modal != null) DrawModal();
        }

        private void DrawLogin()
        {
            Label(root, 240, 132, 800, 100, "BEASTBOUND", 64, Gold, true, TextAnchor.MiddleCenter);
            Label(root, 240, 230, 800, 45, "야수 계약자", 28, Pale, true, TextAnchor.MiddleCenter);
            for (int i = 0; i < CreatureCatalog.StarterParty.Count; i++)
                Portrait(root, CreatureCatalog.Get(CreatureCatalog.StarterParty[i]), 300 + i * 230, 280, 220, 220);
            Label(root, 240, 502, 800, 30, "한 마리의 야수와 시작하는 모험", 18, Muted, false, TextAnchor.MiddleCenter);
            Button(root, 440, 540, 400, 60, loggingIn ? "서버 연결 중..." : "게스트 로그인", Gold, () => BeginLogin(UseCurrentGuest()), !loggingIn);
            Label(root, 240, 620, 800, 35, server.Configured ? message : "로컬 체험 계정 · 서버 연동 전", 16, Muted, false, TextAnchor.MiddleCenter);
        }

        private bool UseCurrentGuest()
        {
            // Prefer the post-update guest account if it has already been created.
            // Never overwrite or delete the old three-starter test account.
            return (server != null && server.HasSavedGuest(true)) || PlayerPrefs.HasKey(SaveKey + "_second") || Load().IsLegacyStarterProfile;
        }

        private void BeginLogin(bool alternate)
        {
            secondGuest = alternate;
            if (server.Configured) {
                loggingIn = true; Draw();
                StartCoroutine(server.Login(profile => {
                    // A user may have cleared local data but retained the original Firebase token.
                    // Route a pre-update profile to a separate account rather than migrating its inventory.
                    if (!alternate && profile.IsLegacyStarterProfile) { BeginLogin(true); return; }
                    roster = profile; BindExpedition(); loggingIn = false; AfterLogin();
                }, error => { loggingIn = false; message = error; Draw(); }, alternate));
            } else {
                var profile = Load(alternate);
                if (!alternate && profile.IsLegacyStarterProfile) { BeginLogin(true); return; }
                roster = profile; if (string.IsNullOrEmpty(roster.guestId)) roster.guestId = Guid.NewGuid().ToString("N"); BindExpedition(); AfterLogin();
            }
        }

        private void AfterLogin()
        {
            Save();
            if (roster.NeedsStarter) { selectedStarter = null; page = Screen.Starter; message = "함께 모험할 첫 계약 야수를 선택하세요."; Draw(); }
            else OpenMain();
        }

        private void DrawStarter()
        {
            Label(root, 28, 91, 1224, 48, "첫 번째 계약", 36, Gold, true, TextAnchor.MiddleCenter);
            Label(root, 28, 142, 1224, 34, "세 마리 중 단 한 마리를 선택하세요. 계약한 야수만 처음부터 함께합니다.", 20, Muted, false, TextAnchor.MiddleCenter);
            for (int i = 0; i < CreatureCatalog.StarterParty.Count; i++)
            {
                string id = CreatureCatalog.StarterParty[i]; var creature = CreatureCatalog.Get(id); bool selected = selectedStarter == id;
                var card = Box(root, "Starter choice", 28 + i * 414, 188, 396, 393, selected ? new Color32(55, 66, 79, 255) : Panel);
                ClickSurface(card, () => { selectedStarter = id; Draw(); });
                Box(card.transform, "Element", 0, 0, 396, selected ? 7 : 4, Tint(creature.Element));
                Portrait(card.transform, creature, 16, 12, 364, 244);
                Label(card.transform, 12, 254, 372, 40, NameOf(creature), 29, Pale, true, TextAnchor.MiddleCenter);
                Label(card.transform, 12, 294, 372, 30, $"{ElementName(creature.Element)} · {RoleName(creature.Role)}", 19, Tint(creature.Element), false, TextAnchor.MiddleCenter);
                Button(card.transform, 30, 340, 336, 42, selected ? "선택됨" : "이 야수 선택", selected ? Gold : Tint(creature.Element), () => { selectedStarter = id; Draw(); });
            }
            Button(root, 440, 607, 400, 64, "첫 계약 확정", Gold, () => { if (roster.ChooseStarter(selectedStarter)) { Save(); OpenMain(); } }, selectedStarter != null);
            Label(root, 28, 681, 1224, 26, "선택 후에는 다른 야수들을 탐험에서 포획할 수 있습니다.", 15, Muted, false, TextAnchor.MiddleCenter);
        }

        private void StartAd(bool rewarded)
        {
            modal = "ad"; adEnds = Time.unscaledTime + 3f;
            adReward = () => {
                if (rewarded) { rewardedThisBattle = true; roster.seals++; roster.Record("ad_rewarded"); message = "광고 보상: 포획 인장 1개 지급!"; }
                else roster.Record("ad_interstitial");
                Save();
            };
            Draw();
        }

        private void DrawModal()
        {
            var shade = Box(root, "Modal blocker", 0, 0, 1280, 720, new Color(0, 0, 0, .8f)); shade.raycastTarget = true;
            var panel = Box(shade.transform, "Modal", 290, 135, 700, 450, Panel).transform;
            if (modal == "release_creature" || modal == "fuse_creatures")
            {
                DrawCreatureConfirm(panel, modal == "fuse_creatures");
                return;
            }
            if (modal == "duel_code") { DrawCodePad(panel); return; }
            if (modal == "duel_forfeit")
            {
                Label(panel, 40, 70, 620, 70, "기권할까요?", 40, Gold, true, TextAnchor.MiddleCenter);
                Label(panel, 40, 160, 620, 80, "이 친선전은 패배로 끝나고, 상대에게는 기권으로 표시됩니다.\n모험 진행도와 야수에는 영향이 없습니다.", 21, Pale, false, TextAnchor.MiddleCenter);
                Button(panel, 140, 280, 420, 60, "기권하기", Red, () => { modal = null; duel.Forfeit(); FinishBattle(); });
                Button(panel, 200, 365, 300, 50, "계속 싸우기", Muted, () => { modal = null; Draw(); });
                return;
            }
            if (modal == "ad")
            {
                Label(panel, 40, 65, 620, 90, "더미 광고", 42, Gold, true, TextAnchor.MiddleCenter);
                Label(panel, 40, 180, 620, 75, "광고 재생 중 · 실제 광고가 아닙니다\n3초 후 자동 종료", 25, Pale, false, TextAnchor.MiddleCenter);
                Button(panel, 200, 325, 300, 50, "건너뛰기 (보상 없음)", Muted, () => { adReward = null; modal = null; Draw(); });
                return;
            }
            Label(panel, 30, 20, 640, 55, modal == "shop" ? "계약자 상점 · 더미 결제" : modal == "stats" ? "플레이 기록 · " + (server.Configured ? "계정 집계" : "로컬 집계") : "가상 구매 확인", 30, Gold, true, TextAnchor.MiddleCenter);
            if (modal == "shop")
            {
                Label(panel, 35, 90, 630, 45, "실제 금액이 청구되지 않는 수업용 상품입니다.", 18, Muted, false, TextAnchor.MiddleCenter);
                Button(panel, 45, 155, 610, 65, "포획 인장 5개  /  1,100원 (가상)", Green, () => { modal = "seal_pack"; Draw(); });
                Button(panel, 45, 240, 610, 65, "골드 300개  /  2,200원 (가상)", Gold, () => { modal = "gold_pack"; Draw(); });
            }
            else if (modal == "stats")
            {
                Label(panel, 45, 90, 610, 245, $"탐험 시작  {roster.battlesStarted}회      전투 종료  {roster.battlesEnded}회\n승리  {roster.victories}회      패배  {roster.defeats}회\n전면 광고  {roster.interstitialViews}회      보상형 광고  {roster.rewardedViews}회\n더미 구매  {roster.purchases}회      포획 성공  {roster.captures}회\n친선전  {roster.duelsPlayed}회      친선전 승리  {roster.duelWins}회", 25, Pale, false, TextAnchor.MiddleCenter);
            }
            else
            {
                string product = modal;
                Label(panel, 45, 95, 610, 100, product == "seal_pack" ? "포획 인장 5개 / 가상 1,100원" : "골드 300개 / 가상 2,200원", 26, Pale, true, TextAnchor.MiddleCenter);
                Button(panel, 140, 230, 420, 65, "가상 결제 확인", Gold, () => { if (roster.GrantDummyProduct(product)) { Save(); message = "더미 구매 완료! 상품이 지급되었습니다."; } modal = null; Draw(); });
            }
            Button(panel, 200, 365, 300, 50, "닫기 / 취소", Muted, () => { modal = null; Draw(); });
        }

        // ---------- Online friendly match (room code) ----------

        private void OpenDuel()
        {
            if (!server.SignedIn) { message = "친선전은 서버에 게스트 로그인한 상태에서만 열 수 있습니다."; Draw(); return; }
            if (duel.State == DuelState.Failed || (duel.State == DuelState.Finished && !duel.Busy)) duel.ResetRoom();
            page = Screen.Duel; message = ""; duelRevisionShown = duel.Revision; Draw();
        }

        private void EnterDuelBattle()
        {
            inDuel = true; animating = false; effects = Array.Empty<CombatFeedback>();
            selectedAction = BattleAction.Attack; modal = null; page = Screen.Battle;
            duelRevisionShown = duel.Revision;
            roster.Record("duel_start", duel.IsHost ? "host" : "guest"); Save();
            Draw();
        }

        private void LeaveDuel()
        {
            if (duel.State == DuelState.Waiting || duel.State == DuelState.Creating) duel.CancelWaiting();
            duelCode = ""; OpenMain();
        }

        private void JoinDuel()
        {
            if (duelCode.Length != DuelRoom.CodeLength) return;
            if (modal == "duel_code") modal = null;
            duel.Join(roster, duelCode);
            Draw();
        }

        // Called every frame: typing the room code, and moving into the battle once the room is ready.
        private void UpdateDuelLobby()
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != typingKeyboard)
            {
                if (typingKeyboard != null) typingKeyboard.onTextInput -= OnDuelCodeText;
                typingKeyboard = keyboard;
                if (typingKeyboard != null) typingKeyboard.onTextInput += OnDuelCodeText;
            }
            if (page != Screen.Duel) return;
            if (duel.State == DuelState.Playing && duel.Battle != null) { EnterDuelBattle(); return; }
            if (keyboard != null && (modal == null || modal == "duel_code") && duel.CanTypeCode)
            {
                if (keyboard.backspaceKey.wasPressedThisFrame && duelCode.Length > 0) { duelCode = duelCode.Substring(0, duelCode.Length - 1); duelCodeDirty = true; }
                if ((keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame) && duelCode.Length == DuelRoom.CodeLength) JoinDuel();
            }
            if (duelCodeDirty || duel.Revision != duelRevisionShown) { duelCodeDirty = false; duelRevisionShown = duel.Revision; Draw(); }
        }

        private void OpenCodePad() { if (duel.CanTypeCode) { modal = "duel_code"; Draw(); } }

        // On-screen keypad for phones and tablets. Same characters as the room codes (no I, O, 0, 1).
        private void DrawCodePad(Transform panel)
        {
            Label(panel, 30, 14, 640, 30, "방 코드 입력", 22, Gold, true, TextAnchor.MiddleCenter);
            for (int i = 0; i < DuelRoom.CodeLength; i++)
            {
                var cell = Box(panel, "Code cell", 175 + i * 72, 50, 62, 56, i == duelCode.Length ? new Color32(55, 73, 96, 255) : Ink);
                Label(cell.transform, 0, 0, 62, 56, i < duelCode.Length ? duelCode[i].ToString() : "", 32, Gold, true, TextAnchor.MiddleCenter);
            }
            string keys = DuelRoom.CodeAlphabet;
            for (int i = 0; i < keys.Length; i++)
            {
                char key = keys[i];
                float x = 34 + (i % 8) * 80, y = 120 + (i / 8) * 58;
                Button(panel, x, y, 72, 50, key.ToString(), Pale, () => { if (duelCode.Length < DuelRoom.CodeLength) { duelCode += key; Draw(); } }, duelCode.Length < DuelRoom.CodeLength);
            }
            Button(panel, 34, 370, 190, 56, "지우기", Muted, () => { if (duelCode.Length > 0) { duelCode = duelCode.Substring(0, duelCode.Length - 1); Draw(); } }, duelCode.Length > 0);
            Button(panel, 244, 370, 212, 56, "참가하기", Green, JoinDuel, duelCode.Length == DuelRoom.CodeLength);
            Button(panel, 476, 370, 190, 56, "닫기", Muted, () => { modal = null; Draw(); });
        }

        private void OnDuelCodeText(char c)
        {
            if (page != Screen.Duel || (modal != null && modal != "duel_code") || !duel.CanTypeCode) return;
            c = char.ToUpperInvariant(c);
            if (DuelRoom.CodeAlphabet.IndexOf(c) < 0 || duelCode.Length >= DuelRoom.CodeLength) return;
            duelCode += c; duelCodeDirty = true;
        }

        private void DrawDuel()
        {
            Label(root, 28, 86, 900, 40, "친선전  /  방 코드 대전", 28, Gold, true);
            Button(root, 1090, 87, 162, 36, "메인으로", Pale, LeaveDuel, duel.State != DuelState.Joining);

            // My party: the individuals (and their stats) that will fight.
            var mine = Box(root, "Duel party", 28, 140, 520, 470, Panel).transform;
            Label(mine, 22, 12, 476, 36, "출전 파티", 22, Gold, true);
            Label(mine, 22, 46, 476, 26, "모험에서 포획한 개체와 초월 능력치 그대로 출전합니다.", 15, Muted);
            for (int i = 0; i < 3; i++)
            {
                float y = 84 + i * 110;
                var slot = Box(mine, "Duel slot", 22, y, 476, 100, new Color32(22, 34, 49, 255)).transform;
                if (i < roster.party.Count && roster.FindIndividual(roster.party[i]) is OwnedCreature member && CreatureCatalog.TryGet(member.speciesId, out var species))
                {
                    Portrait(slot, species, 8, 5, 90, 90);
                    Label(slot, 114, 6, 350, 32, $"{NameOf(species)}  ·  {ElementName(species.Element)} {RoleName(species.Role)}", 19, Pale, true);
                    Label(slot, 114, 40, 350, 54, IndividualStats(member), 14, Muted, false, TextAnchor.UpperLeft);
                }
                else Label(slot, 10, 0, 456, 100, "빈 슬롯", 17, Muted, false, TextAnchor.MiddleCenter);
            }
            bool idle = duel.CanTypeCode;
            Button(mine, 22, 418, 476, 40, "파티 편성 변경", Green, OpenParty, idle);

            var room = Box(root, "Duel room", 572, 140, 680, 470, Panel).transform;
            if (duel.State == DuelState.Waiting || duel.State == DuelState.Creating)
            {
                Label(room, 20, 30, 640, 34, duel.IsHost ? "내 방 코드" : "", 22, Muted, true, TextAnchor.MiddleCenter);
                Label(room, 20, 80, 640, 120, string.IsNullOrEmpty(duel.Code) ? "..." : duel.Code, 96, Gold, true, TextAnchor.MiddleCenter);
                Label(room, 20, 220, 640, 60, duel.Status, 19, Pale, false, TextAnchor.MiddleCenter);
                Label(room, 20, 290, 640, 50, "친구가 '친선전 → 코드 입력'에 이 5자리를 넣으면 바로 시작됩니다.", 16, Muted, false, TextAnchor.MiddleCenter);
                Button(room, 190, 370, 300, 52, "방 닫기", Red, () => { duel.CancelWaiting(); Draw(); });
            }
            else if (duel.State == DuelState.Joining)
            {
                Label(room, 20, 150, 640, 120, duel.Status, 26, Pale, true, TextAnchor.MiddleCenter);
            }
            else
            {
                if (duel.State == DuelState.Finished)
                {
                    Label(room, 20, 14, 640, 60, duel.Won ? "친선전 승리!" : "친선전 패배", 38, duel.Won ? Gold : Red, true, TextAnchor.MiddleCenter);
                    Label(room, 20, 72, 640, 30, string.IsNullOrEmpty(duel.EndReason) ? $"방 {duel.Code}  ·  모험 진행도와 야수 체력에는 영향이 없습니다." : duel.EndReason, 16, Pale, false, TextAnchor.MiddleCenter);
                }
                else
                {
                    Label(room, 20, 14, 640, 40, "친구와 내 파티로 겨뤄 보세요", 24, Pale, true, TextAnchor.MiddleCenter);
                    Label(room, 20, 56, 640, 46, "한 명이 방을 만들고, 친구가 방 코드로 들어오면 번갈아 기술과 대상을 고릅니다.", 15, Muted, false, TextAnchor.MiddleCenter);
                }
                Button(room, 140, 118, 400, 58, "방 만들기", Gold, () => duel.Host(roster), roster.CanBattle);

                Label(room, 20, 204, 640, 30, "친구의 방 코드 입력 · 칸을 눌러 입력하세요", 16, Muted, false, TextAnchor.MiddleCenter);
                for (int i = 0; i < DuelRoom.CodeLength; i++)
                {
                    var cell = Box(room, "Code cell", 160 + i * 74, 242, 64, 72, i == duelCode.Length ? new Color32(55, 73, 96, 255) : new Color32(16, 26, 39, 255));
                    Label(cell.transform, 0, 0, 64, 72, i < duelCode.Length ? duelCode[i].ToString() : "", 40, Gold, true, TextAnchor.MiddleCenter);
                    ClickSurface(cell, OpenCodePad);
                }
                Button(room, 140, 334, 190, 46, "지우기", Muted, () => { duelCode = ""; Draw(); }, duelCode.Length > 0);
                Button(room, 350, 334, 190, 46, "참가하기", Green, JoinDuel, duelCode.Length == DuelRoom.CodeLength);
                string note = duel.State == DuelState.Failed ? duel.Status : duel.Busy ? "지난 대전 기록을 보내는 중..." : "";
                Label(room, 20, 396, 640, 56, note, 17, duel.State == DuelState.Failed ? Red : Muted, false, TextAnchor.MiddleCenter);
            }
            Label(root, 28, 628, 1224, 30, server.Configured ? server.Status : "로컬 체험 계정", 14, Green);
        }

        private void OpenMain()
        {
            page = Screen.Main; message = "야수 계약자님, 새로운 모험을 준비하세요."; Draw();
        }

        private void OpenCodex() { page = Screen.Codex; message = "계약한 몬스터와 아직 발견하지 못한 몬스터를 확인하세요."; Draw(); }
        private void OpenParty()
        {
            fusionBaseId = null;
            partyReturn = page == Screen.Result || page == Screen.Expedition || page == Screen.Codex || page == Screen.Duel ? page : Screen.Main;
            selectedSlot = roster.party.Count < 3 ? roster.party.Count : 0;
            selectedSlot = 0; inspectedId = roster.party.FirstOrDefault(); partyPage = Mathf.Max(0, roster.individuals.FindIndex(x => x.id == inspectedId)) / PartyPageSize; page = Screen.Party; message = "왼쪽 슬롯을 고른 뒤 아래에서 야수를 선택하세요."; Draw();
        }
        private void CloseParty()
        {
            fusionBaseId = null;
            page = partyReturn;
            message = "파티 편성 완료. 다음 탐험을 준비하세요."; Draw();
        }
        private void OpenExpedition() { page = Screen.Expedition; selectedRegion = Mathf.Clamp(selectedRegion, 0, Mathf.Min(roster.unlockedRegion, Beastbound.Core.Expedition.Encounters.Count - 1)); message = "지역을 선택하고 탐험을 시작하세요."; Draw(); }

        private Texture2D homePanel, homeButton, homeAccent, homePill, homeShade;
        private bool homeMotion = true;

        private void DrawMain()
        {
            var camp = Resources.Load<Texture2D>("Maps/TrioCamp");
            if (camp == null) camp = Resources.Load<Texture2D>("Maps/CampHome");
            var window = Rect(root, "Camp view", 0, 0, 1280, 720);
            window.gameObject.AddComponent<RectMask2D>();
            var scenery = Rect(window, "Moving camp scenery", 0, 0, 1280, 720);
            scenery.pivot = new Vector2(.5f, .5f);
            scenery.anchoredPosition = new Vector2(640f, -360f);
            MapImage(scenery, "Camp illustration", 0, 0, 1280, 720, camp, camp != null ? Color.white : Ink);
            var atmosphere = Rect(scenery, "Animated camp atmosphere", 0, 0, 1280, 720).gameObject.AddComponent<CampAtmosphere>();
            atmosphere.Scenery = scenery;
            atmosphere.Playing = homeMotion;
            atmosphere.raycastTarget = false;

            if (homePanel == null)
            {
                homePanel = RoundedHudTexture(336, 532, 24, new Color32(16, 27, 43, 237), Gold, 1.5f);
                homeButton = RoundedHudTexture(296, 56, 12, new Color32(32, 49, 71, 250), new Color32(64, 81, 104, 255), 1.5f);
                homeAccent = RoundedHudTexture(296, 70, 12, new Color32(244, 193, 110, 255), new Color32(255, 231, 176, 255), 2f);
                homePill = RoundedHudTexture(180, 42, 21, new Color32(16, 27, 43, 236), new Color32(145, 119, 84, 255), 1.5f);
                homeShade = MakeMapTexture(2, 128, (_, y) => new Color(.03f, .06f, .12f,
                    Mathf.SmoothStep(0f, .87f, Mathf.InverseLerp(.45f, 1f, Mathf.Abs(y)))));
            }

            MapImage(root, "Camp edge shading", 0, 0, 1280, 720, homeShade, Color.white);
            Label(root, 29, 12, 530, 47, "BEASTBOUND", 37, Gold, true);
            Label(root, 32, 58, 470, 23, "야수 계약자  /  개발 버전", 15, Pale);
            DrawHomeBalance(781, "골드", roster.gold.ToString(), Gold);
            DrawHomeBalance(940, "포획 인장", roster.seals.ToString(), Green);
            DrawHomeBalance(1099, "도감", $"{roster.owned.Count}/{CreatureCatalog.All.Count}", Pale);

            var menu = MapImage(root, "Camp menu", 912, 120, 336, 532, homePanel, Color.white).transform;
            int total = Expedition.Encounters.Count;
            int unlocked = Mathf.Clamp(roster.unlockedRegion + 1, 0, total);
            Label(menu, 29, 17, 278, 41, "계약자의 거점", 28, Pale, true);
            Label(menu, 29, 61, 140, 24, "탐험 해금", 16, Muted);
            Label(menu, 180, 61, 127, 24, $"{unlocked} / {total}", 17, Gold, true, TextAnchor.MiddleRight);
            float segment = 278f / total;
            for (int i = 0; i < total; i++)
                Box(menu, "Region progress", 29 + segment * i, 96, segment - 3f, 4, i < unlocked ? Gold : new Color32(71, 81, 100, 255));

            DrawHomeAction(menu, 122, "탐험 출발", "", OpenExpedition, true);
            DrawHomeAction(menu, 201, "파티 편성", $"{roster.party.Count}/3", OpenParty);
            DrawHomeAction(menu, 265, "몬스터 도감", "", OpenCodex);
            DrawHomeAction(menu, 329, "계약자 상점", "", () => { modal = "shop"; Draw(); });
            DrawHomeAction(menu, 393, "플레이 기록", "", () => { modal = "stats"; Draw(); });
            DrawHomeAction(menu, 457, "친선전", "온라인", OpenDuel);

            Label(root, 30, 582, 250, 22, "현재 파티", 15, Gold, true);
            for (int i = 0; i < 3; i++)
            {
                float x = 30 + i * 202;
                var slot = MapImage(root, "Camp party slot", x, 608, 190, 55, homePill, Color.white).transform;
                if (i < roster.party.Count)
                {
                    var creature = CreatureCatalog.Get(roster.FindIndividual(roster.party[i]).speciesId);
                    Portrait(slot, creature, 7, 4, 47, 47);
                    Label(slot, 57, 4, 124, 25, NameOf(creature), 17, Pale, true);
                    Label(slot, 57, 28, 124, 20, RoleName(creature.Role), 13, Tint(creature.Element));
                }
                else Label(slot, 9, 0, 172, 55, "+ 빈 계약 슬롯", 16, Pale, true, TextAnchor.MiddleCenter);
                ClickSurface(Box(slot, "Open party", 0, 0, 190, 55, Color.clear), OpenParty);
            }

            string status = server.Configured ? server.Status : "로컬 체험 계정";
            Label(root, 30, 675, 300, 28, status, 14, Green);
            Label(root, 332, 675, 560, 28, message, 14, Pale);
            Label(root, 906, 675, 342, 28, $"보유 야수 {roster.individuals.Count}마리  ·  승리 {roster.victories}회", 15, Pale, true, TextAnchor.MiddleRight);
            var motion = MapImage(root, "Camp motion toggle", 710, 618, 154, 42, homePill, Color.white).transform;
            var motionLabel = Label(motion, 4, 0, 146, 42, homeMotion ? "효과 끄기" : "효과 켜기", 15, Gold, true, TextAnchor.MiddleCenter);
            ClickSurface(Box(motion, "Toggle camp motion", 0, 0, 154, 42, Color.clear), () => {
                homeMotion = !homeMotion;
                atmosphere.Playing = homeMotion;
                motionLabel.text = homeMotion ? "효과 끄기" : "효과 켜기";
            });
        }

        private void DrawHomeBalance(float x, string title, string value, Color accent)
        {
            var pill = MapImage(root, "Camp balance", x, 21, 149, 42, homePill, Color.white).transform;
            Label(pill, 10, 0, 74, 42, title, 14, Pale, true);
            Label(pill, 80, 0, 57, 42, value, 17, accent, true, TextAnchor.MiddleRight);
        }

        private void DrawHomeAction(Transform menu, float y, string title, string detail, Action action, bool primary = false)
        {
            float height = primary ? 70f : 55f;
            var button = MapImage(menu, title, 20, y, 296, height, primary ? homeAccent : homeButton, Color.white).transform;
            Label(button, 20, 0, 196, height, title, primary ? 24 : 20, primary ? Ink : Pale, true);
            Label(button, 217, 0, 42, height, detail, 16, Green, true, TextAnchor.MiddleRight);
            Label(button, 267, 0, 19, height, "›", 24, primary ? Ink : Muted, true, TextAnchor.MiddleCenter);
            ClickSurface(Box(button, "Camp menu click", 0, 0, 296, height, Color.clear), action);
        }

        private void DrawCodex()
        {
            Label(root, 28, 86, 810, 36, $"몬스터 도감  /  수집 {roster.owned.Count}/{CreatureCatalog.All.Count}", 24, Gold, true);
            Button(root, 930, 87, 152, 36, "파티 편성", Green, OpenParty);
            Button(root, 1090, 87, 162, 36, "메인으로", Pale, OpenMain);
            for (int i = 0; i < CreatureCatalog.All.Count; i++)
            {
                var creature = CreatureCatalog.All[i]; bool owned = roster.Owns(creature.Id);
                var card = Box(root, "Codex monster", 28 + (i % 4) * 310, 139 + (i / 4) * 166, 294, 153, owned ? Panel : new Color32(24,32,42,255));
                Portrait(card.transform, creature, 7, 7, 125, 139, owned);
                Label(card.transform, 140, 15, 145, 30, NameOf(creature), 20, owned ? Pale : Muted, true);
                Label(card.transform, 140, 49, 145, 48, $"{RarityName(creature.Rarity)} · {ElementName(creature.Element)}\n{RoleName(creature.Role)}", 15, Tint(creature.Element));
                Label(card.transform, 140, 115, 145, 28, owned ? "계약 완료" : "미보유", 16, owned ? Green : Muted, true);
            }
            Label(root, 28, 655, 1224, 40, message, 17, Muted);
        }

        private int partyPage;
        private const int PartyPageSize = 10;
        private string fusionBaseId, pendingCreatureId;
        private static readonly string[] FusionStats = { "공격", "방어", "체력", "특수방어", "특수공격" };

        private string IndividualName(OwnedCreature creature) =>
            $"{CreatureCatalog.Get(creature.speciesId).Name} #{roster.individuals.IndexOf(creature) + 1}";

        private void DrawCreatureConfirm(Transform panel, bool fuse)
        {
            var material = roster.FindIndividual(pendingCreatureId);
            var recipient = roster.FindIndividual(fusionBaseId);
            bool valid = fuse ? roster.CanFuse(fusionBaseId, pendingCreatureId) : roster.CanRelease(pendingCreatureId);
            Label(panel, 30, 24, 640, 60, fuse ? "야수 초월" : "놓아주기 확인", 32, Gold, true, TextAnchor.MiddleCenter);
            string description = "처리할 개체를 다시 선택하세요.";
            if (valid)
            {
                if (fuse)
                {
                    DrawTranscendenceCreature(panel, 34, "초월 대상", recipient);
                    DrawTranscendenceCreature(panel, 252, "초월 재료", material);
                    var preview = Box(panel, "Transcendence preview", 470, 95, 196, 214, Ink).transform;
                    Label(preview, 12, 12, 172, 34, "다음 초월 효과", 19, Gold, true, TextAnchor.MiddleCenter);
                    Label(preview, 12, 60, 172, 42, $"{recipient.fusionCount} → {recipient.fusionCount + 1}단계", 24, Pale, true, TextAnchor.MiddleCenter);
                    Label(preview, 12, 111, 172, 32, $"{FusionStats[recipient.NextFusionStat]} +1", 22, Green, true, TextAnchor.MiddleCenter);
                    for (int stage = 0; stage < OwnedCreature.MaxFusions; stage++)
                        Box(preview, "Transcendence stage", 23 + stage * 31, 165, 26, 7, stage <= recipient.fusionCount ? Gold : Muted);
                    Label(panel, 34, 311, 632, 26, "확정하면 재료 야수 1마리가 소모됩니다.", 15, Muted, false, TextAnchor.MiddleCenter);
                }
                else description = $"{IndividualName(material)}을(를) 놓아줍니다.\n이 개체는 보유 목록에서 사라지며 되돌릴 수 없습니다.";
            }
            if (!fuse || !valid) Label(panel, 42, 100, 616, 192, description, 23, Pale, true, TextAnchor.MiddleCenter);
            Button(panel, 100, 342, 235, 55, "취소", Pale, () => { modal = null; Draw(); });
            Button(panel, 365, 342, 235, 55, fuse ? "초월하기" : "놓아주기", fuse ? Gold : Red, () => {
                bool done = fuse ? roster.FuseCreatures(fusionBaseId, pendingCreatureId) : roster.ReleaseCreature(pendingCreatureId);
                modal = null;
                pendingCreatureId = null;
                fusionBaseId = null;
                if (done) Save();
                message = done ? (fuse ? $"{recipient.fusionCount}단계 초월 완료. 개체 능력치가 올랐습니다." : "선택한 야수를 놓아줬습니다.") : "처리할 수 없는 개체입니다.";
                Draw();
            }, valid);
        }

        private void DrawTranscendenceCreature(Transform panel, float x, string title, OwnedCreature individual)
        {
            var card = Box(panel, title, x, 95, 196, 214, Ink).transform;
            Label(card, 8, 10, 180, 32, title, 19, Gold, true, TextAnchor.MiddleCenter);
            Portrait(card, CreatureCatalog.Get(individual.speciesId), 38, 45, 120, 115);
            Label(card, 8, 164, 180, 37, IndividualName(individual), 18, Pale, true, TextAnchor.MiddleCenter);
        }

        private static string IndividualStats(OwnedCreature creature) =>
            $"공격 {creature.attack}   방어 {creature.defense}   체력 {creature.health}\n특수공격 {creature.specialAttack}   특수방어 {creature.specialDefense}";

        private string inspectedId;

        private void DrawParty()
        {
            var night = new Color32(12, 17, 40, 228);
            var slate = new Color32(39, 46, 75, 239);
            var line = new Color32(105, 110, 148, 160);
            var ivory = new Color32(255, 227, 165, 255);
            var center = TextAnchor.MiddleCenter;
            var right = TextAnchor.MiddleRight;
            MapImage(root, "Sanctum", 0, 0, 1280, 720, Resources.Load<Texture2D>("PartySanctum"), Color.white);
            Box(root,"Party header",0,0,1280,67,night);
            Label(root,30,10,310,46,$"파티 편성    {roster.party.Count} / 3",28,ivory);
            Label(root,480,14,566,38,$"골드  {roster.gold}      포획 인장  {roster.seals}      도감  {roster.owned.Count}/12",18,Pale,true,right);
            Button(root,1080,12,172,43,"편성 완료",Gold,CloseParty);
            if (roster.individuals.Count == 0) { Label(root,360,235,560,62,"보유 야수가 없습니다.",28,Pale,true,center); return; }
            var focus = roster.FindIndividual(fusionBaseId ?? inspectedId) ?? roster.individuals[0];
            inspectedId = focus.id;
            var species = CreatureCatalog.Get(focus.speciesId);
            var accent = Tint(species.Element);
            bool fusion = fusionBaseId != null;
            int current = roster.party.IndexOf(focus.id);
            int pages = (roster.individuals.Count + PartyPageSize - 1) / PartyPageSize;
            partyPage = Mathf.Clamp(partyPage,0,pages-1);
            selectedSlot = Mathf.Clamp(selectedSlot,0,Mathf.Min(2,roster.party.Count));
            var slots = Box(root,"Formation",24,91,271,434,night).transform;
            Box(slots,"Gold edge",0,0,271,2,Gold);
            Label(slots,17,12,235,32,"출전 야수",21,ivory);
            for(int i=0;i<3;i++)
            {
                int slot=i;
                var member=i<roster.party.Count ? roster.FindIndividual(roster.party[i]) : null;
                bool active=selectedSlot==i;
                float y=54+82*i;
                Box(slots,"Rim",14,y,243,74,active?Gold:line);
                var row=Box(slots,"Slot "+i,16,y+2,239,70,active?slate:night);
                Label(row.transform,10,0,28,70,$"{i+1:00}",16,active?Gold:Muted);
                if(member!=null)
                {
                    var def=CreatureCatalog.Get(member.speciesId);
                    Portrait(row.transform,def,39,3,64,64);
                    Label(row.transform,110,7,126,28,NameOf(def),19,Pale);
                    Label(row.transform,110,35,128,26,$"{ElementName(def.Element)} · {RoleName(def.Role)}",15,Tint(def.Element));
                }
                else Label(row.transform,41,0,185,70,i==roster.party.Count?"＋  빈 계약 슬롯":"앞 슬롯부터 편성",17,active?ivory:Muted,true,center);
                if(!fusion && i<=roster.party.Count) ClickSurface(row,()=>{
                    selectedSlot=slot;
                    if(member!=null){inspectedId=member.id;partyPage=roster.individuals.IndexOf(member)/PartyPageSize;}
                    message="아래에서 야수를 선택한 뒤 편성하세요.";Draw();
                });
            }
            if(fusion) Button(slots,14,311,243,46,"재료 선택 취소",Gold,()=>{fusionBaseId=null;message="초월을 취소했습니다.";Draw();});
            else
            {
                bool remove=current==selectedSlot;
                bool available=remove?roster.party.Count>1:current<0||selectedSlot<roster.party.Count;
                string caption=remove?(available?"파티에서 빼기":"최소 1마리 필요"):current>=0?(available?"자리 교환":"이미 편성 중"):$"{selectedSlot+1}번 슬롯에 편성";
                Button(slots,14,311,243,46,caption,Gold,()=>{
                    bool changed = remove ? roster.RemovePartySlot(selectedSlot) : roster.SetPartySlot(selectedSlot,focus.id); if(!changed)return;
                    if(remove)selectedSlot=roster.party.Count;
                    message=remove?"파티에서 뺐습니다.":"파티 편성을 저장했습니다.";Save();Draw();
                },available);
                Button(slots,14,369,116,45,"초월",ivory,()=>{
                    if(!roster.individuals.Any(x=>roster.CanFuse(focus.id,x.id))){message="편성되지 않은 같은 종의 야수가 필요합니다.";Draw();return;}
                    fusionBaseId=focus.id;message="초월 재료로 사용할 야수를 선택하세요.";Draw();
                },focus.NextFusionStat>=0);
                Button(slots,138,369,119,45,"놓아주기",Red,()=>{pendingCreatureId=focus.id;modal="release_creature";Draw();},roster.CanRelease(focus.id));
            }
            var title=Label(root,315,78,586,55,NameOf(species),38,Pale,true,center);
            title.outlineColor=new Color32(19,15,44,255);title.outlineWidth=.17f;
            Box(root,"Species type",477,137,262,33,night);
            Label(root,477,137,262,33,$"{RarityName(species.Rarity)}   ·   {ElementName(species.Element)}   ·   {RoleName(species.Role)}",17,ivory,true,center);
            var aura = Rect(root, "Party aura", 302, 163, 612, 365).gameObject.AddComponent<PartyAura>();
            aura.raycastTarget = false;
            aura.Kind = species.Element;
            var hero = Portrait(root,species,444,163,328,328);
            hero.raycastTarget = false;
            if (hero.sprite != null) aura.Body = hero.gameObject.AddComponent<PartyBreath>();
            Box(root,"Stage label",479,484,258,35,night);
            Label(root,479,484,258,35,$"개체 #{roster.individuals.IndexOf(focus)+1}     초월  {focus.fusionCount} / 5",17,ivory,true,center);
            var info=Box(root,"Details",918,91,338,434,night).transform;
            Box(info,"Accent",0,0,338,2,accent);
            Label(info,20,12,190,34,"개체 능력치",21,ivory);
            Label(info,215,12,103,34,"1 ~ 10",15,Muted,true,right);
            string[] keys={"공격","방어","체력","특수공격","특수방어"};
            int[] values={focus.attack,focus.defense,focus.health,focus.specialAttack,focus.specialDefense};
            for(int i=0;i<5;i++){
                float y=53+38*i;
                Label(info,20,y,90,32,keys[i],17,Pale);
                for(int j=0;j<10;j++)Box(info,"Stat",119+j*15,y+12,12,8,j<values[i]?accent:slate);
                Label(info,273,y,44,32,values[i].ToString(),19,Pale,true,right);
            }
            Box(info,"Divider",19,250,300,1,line);
            Label(info,20,259,200,31,"전투 기술",20,ivory);
            for(int i=0;i<2;i++){
                int y=299+i*64;
                string key=(i==0?"BattleUI/Attacks/":"BattleUI/Skills/")+species.Id;
                var icon=Resources.Load<Texture2D>(key);
                if(icon!=null)MapImage(info,"Ability",20,y,53,53,icon,Color.white);
                Label(info,87,y,230,27,i==0?"일반 공격":species.SkillName,18,Pale);
                Label(info,87,y+26,237,25,i==0?$"{ElementName(species.Element)} 속성  ·  단일 공격":$"{SkillName(species.SkillEffect)}  ·  재사용 {species.SkillCooldown}턴",15,Muted);
            }
            Box(root,"Collection",0,542,1280,178,night);
            Label(root,28,549,245,36,$"보유 야수   {roster.individuals.Count}마리",20,ivory);
            Label(root,268,549,707,36,message,16,Pale,true,center);
            Button(root,995,549,82,34,"이전",Pale,()=>{partyPage--;Draw();},partyPage>0);
            Label(root,1077,549,91,34,$"{partyPage+1} / {pages}",16,Pale,true,center);
            Button(root,1168,549,84,34,"다음",Pale,()=>{partyPage++;Draw();},partyPage+1<pages);
            var list=roster.individuals.Skip(partyPage*PartyPageSize).Take(PartyPageSize).ToArray();
            for(int i=0;i<list.Length;i++){
                var item=list[i];var def=CreatureCatalog.Get(item.speciesId);
                int x=28+123*i;
                bool eligible=!fusion||roster.CanFuse(fusionBaseId,item.id);
                bool chosen=item.id==focus.id;
                Box(root,"Card rim",x,594,115,111,chosen?Gold:eligible?line:slate);
                var card=Box(root,"Owned "+i,x+2,596,111,107,chosen?slate:night);
                var img=Portrait(card.transform,def,17,0,77,77);
                if(!eligible&&!chosen)img.color=new Color(1,1,1,.35f);
                int equipped=roster.party.IndexOf(item.id);
                if(equipped>=0){Box(card.transform,"Equipped",0,0,25,23,Gold);Label(card.transform,0,0,25,23,(equipped+1).ToString(),15,Ink,true,center);}
                Label(card.transform,1,76,109,27,fusion&&eligible?"재료 선택":IndividualName(item),15,chosen?Gold:Pale,true,center);
                if(eligible)ClickSurface(card,()=>{
                    if(fusion){pendingCreatureId=item.id;modal="fuse_creatures";}
                    else{inspectedId=item.id;if(equipped>=0 && selectedSlot==roster.party.Count)selectedSlot=equipped;message="선택한 야수의 능력치와 기술을 확인하세요.";}
                    Draw();
                });
            }
        }



        private void DrawExpedition()
        {
            Label(root, 28, 86, 800, 36, "세계 지도  /  탐험 지역 선택", 24, Gold, true);
            Button(root, 1090, 87, 162, 36, "메인으로", Pale, OpenMain);
            const float mapWidth = 928f, mapHeight = mapWidth * 941f / 1672f;
            var map = Box(root, "World map", 28, 134, mapWidth, mapHeight, Panel).transform;
            var terrain = Resources.Load<Texture2D>("Maps/RegionTerrain");
            if (terrain == null)
            {
                var sprite = Resources.LoadAll<Sprite>("Maps/RegionTerrain").FirstOrDefault();
                if (sprite != null) terrain = sprite.texture;
            }
            if (terrain != null) MapImage(map, "Region terrain", 0, 0, mapWidth, mapHeight, terrain, Color.white);
            if (mapShadeTexture == null) BuildMapTextures();
            float s = mapWidth / 1672f;
            int count = Mathf.Min(Expedition.Encounters.Count, MapCenters.Length);
            // Darken only locked illustrations, with feathered edges rather than solid rectangular tiles.
            for (int i = 0; i < count; i++)
            {
                var p = MapCenters[i]; int row = i / 4;
                float top = row == 0 ? 24 : row == 1 ? 301 : 568;
                float bottom = row == 0 ? 310 : row == 1 ? 580 : 905;
                if (i > roster.unlockedRegion)
                    MapImage(map, "Locked region shadow", (p.x - 203) * s, top * s, 406 * s, (bottom - top) * s, mapShadeTexture, new Color(.025f, .03f, .05f, .79f));
            }
            for (int i = 0; i < count; i++)
            {
                int index = i; var p = MapCenters[i]; var encounter = Expedition.Encounters[i];
                bool unlocked = i <= roster.unlockedRegion, selected = unlocked && i == selectedRegion;
                float x = (p.x - 143) * s, y = (p.y - 24) * s, w = 286 * s, h = 48 * s;
                if (selected)
                    mapSelectionGlow = MapImage(map, "Selected gold glow", x - 14, y - 12, w + 28, h + 24, mapGlowTexture, new Color(1f, .76f, .23f, .9f));
                MapImage(map, "Editable region plaque", x, y, w, h, mapPlaqueTexture,
                    selected ? new Color(1f, .92f, .63f, 1f) : unlocked ? Color.white : new Color(.5f, .5f, .51f, 1f));
                Label(map, x + 5, y + 1, 27, h - 2, $"{i + 1:00}", 11, selected ? Gold : unlocked ? Gold : Muted, true, TextAnchor.MiddleCenter);
                Label(map, x + 34, y + 1, w - 44, h - 2, encounter.Name, 13, unlocked ? Pale : Muted, true, TextAnchor.MiddleCenter);
                if (!unlocked)
                {
                    var lockBadge = Box(map, "Locked badge", p.x * s - 30, y - 25, 60, 21, new Color32(20, 25, 34, 225));
                    Label(lockBadge.transform, 0, 0, 60, 21, "잠김", 12, Muted, true, TextAnchor.MiddleCenter);
                }
                // Click the art or the plaque; a locked region never changes the selected region.
                float top = i < 4 ? 24 : i < 8 ? 310 : 580;
                var hit = Box(map, "Region button " + (i + 1), (p.x - 186) * s, top * s, 372 * s, (p.y + 29 - top) * s, Color.clear);
                ClickSurface(hit, () => { if (unlocked) { selectedRegion = index; message = encounter.Name + " 선택됨"; } else message = "이전 지역에서 승리하면 해금됩니다."; Draw(); });
            }
            var region = Box(root, "Selected region details", 972, 134, 280, mapHeight, Panel).transform;
            var targets = Expedition.GetTargets(selectedRegion);
            Label(region, 12, 9, 256, 25, $"지역 {selectedRegion + 1:00}  /  선택됨", 15, Gold, true, TextAnchor.MiddleCenter);
            Label(region, 12, 36, 256, 37, Expedition.Encounters[selectedRegion].Name, 22, Pale, true, TextAnchor.MiddleCenter);
            var element = Expedition.GetRegionElement(selectedRegion);
            Label(region, 12, 76, 256, 34, $"{ElementName(element)} 속성 출현 후보", 17, Tint(element), true, TextAnchor.MiddleCenter);
            for (int i = 0; i < targets.Count; i++)
            {
                var candidate = CreatureCatalog.Get(targets[i]);
                float x = 12 + i % 2 * 130;
                float y = 114 + i / 2 * 104;
                Portrait(region, candidate, x + 25, y, 74, 74);
                Label(region, x, y + 74, 126, 24, NameOf(candidate), 15, Pale, true, TextAnchor.MiddleCenter);
            }
            Label(region, 12, 328, 256, 48, $"시작 시 후보 중 무작위 조우\n승리 보상: 골드 {Expedition.Encounters[selectedRegion].Reward}", 16, Muted, false, TextAnchor.MiddleCenter);
            Button(region, 12, 385, 256, 51, "탐험 시작", Gold, BeginBattle, selectedRegion <= roster.unlockedRegion);
            Button(region, 12, 446, 256, 36, "인장 구매 / 골드 35", Green, () => { message = roster.BuySeal() ? "포획 인장을 구매했습니다." : "골드가 부족합니다."; Save(); Draw(); });
            Label(region, 12, 489, 256, 25, $"해금 {Mathf.Min(roster.unlockedRegion + 1, count)}/{count}", 14, Muted, false, TextAnchor.MiddleCenter);
            Label(root, 28, 667, 1000, 38, message, 17, Muted);
            Button(root, 1050, 667, 202, 38, "파티 편성", Pale, OpenParty);
        }

        private static RawImage MapImage(Transform parent, string name, float x, float y, float w, float h, Texture texture, Color color)
        {
            var image = Rect(parent, name, x, y, w, h).gameObject.AddComponent<RawImage>();
            image.texture = texture; image.color = color; image.raycastTarget = false; return image;
        }

        private void BuildMapTextures()
        {
            mapShadeTexture = MakeMapTexture(128, 128, (x, y) => {
                float edge = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y));
                return new Color(1, 1, 1, 1f - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.64f, 1f, edge)));
            });
            // Hex-ended plaque follows the original SVG geometry. Text remains independent TMP labels.
            mapPlaqueTexture = MakeMapTexture(384, 64, (x, y) => {
                float dist = Mathf.Max(Mathf.Abs(y), (Mathf.Abs(x) + .115f * Mathf.Abs(y)) / 1.005f);
                if (dist > .995f) return Color.clear;
                if (dist > .91f) return new Color32(255, 219, 135, 255);
                return Color.Lerp(new Color32(18, 23, 36, 255), new Color32(45, 52, 66, 255), (y + 1) * .5f);
            });
            mapGlowTexture = MakeMapTexture(192, 72, (x, y) => {
                float edge = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y));
                float ring = Mathf.Exp(-Mathf.Pow((edge - .65f) / .22f, 2f));
                float fade = 1f - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.86f, 1f, edge));
                return new Color(1, 1, 1, ring * fade);
            });
        }

        private static Texture2D MakeMapTexture(int width, int height, Func<float, float, Color> pixel)
        {
            var t = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var colors = new Color[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) colors[y * width + x] = pixel(x * 2f / (width - 1) - 1f, y * 2f / (height - 1) - 1f);
            t.SetPixels(colors); t.Apply(false, true); return t;
        }

        private void DrawBattle()
        {
            var battle = ActiveBattle;
            if (battle.Current != null && battle.Current.Cooldown > 0) selectedAction = BattleAction.Attack;
            DrawBattleBackdrop(BattleRegion);
            var titleBar = Box(root, "Battle title", 28, 84, 1224, 43, new Color32(10,19,28,215));
            Label(titleBar.transform, 15, 0, 320, 43, inDuel ? "나의 파티" : "계약 야수", 17, Green, true);
            string title = inDuel ? $"친선전 · 방 {duel.Code}  ·  제 {battle.Round} 라운드" : $"{Expedition.Encounters[expedition.Region].Name}  ·  제 {battle.Round} 라운드";
            Label(titleBar.transform, 320, 0, 584, 43, title, 23, Gold, true, TextAnchor.MiddleCenter);
            Label(titleBar.transform, 904, 0, 305, 43, inDuel ? "상대 계약자" : "야생 몬스터", 17, Red, true, TextAnchor.MiddleRight);
            if (inDuel)
            {
                string turn = duel.Desynced ? duel.Status : battle.IsPlayerTurn ? (duel.IsMyTurn ? "내 차례입니다. 기술과 대상을 고르세요." : "내 수를 보내는 중...") : "상대가 기술을 고르는 중...";
                var bar = Box(root, "Duel turn", 340, 134, 600, 32, new Color32(10,19,28,200));
                Label(bar.transform, 10, 0, 580, 32, turn, 16, duel.Desynced ? Red : Pale, true, TextAnchor.MiddleCenter);
                Button(root, 306, 662, 130, 36, "기권", Red, () => { modal = "duel_forfeit"; Draw(); }, !animating);
            }
            // Rear fighters render before the foreground units so their art overlaps naturally.
            for (int n = 0; n < 3; n++)
            {
                if (n < battle.Allies.Count) DrawFieldCombatant(battle.Allies[n], n, battle.Allies.Count);
                if (n < battle.Enemies.Count) DrawFieldCombatant(battle.Enemies[n], n, battle.Enemies.Count);
            }
            DrawCompactBattleHud(battle);
        }

        private void SelectBattleAction(BattleAction action)
        {
            var battle = ActiveBattle;
            if (page != Screen.Battle || battle == null || animating || !CanAct(battle)) return;
            if (action == BattleAction.Skill && battle.Current.Cooldown > 0) return;
            selectedAction = action; Draw();
        }

        // Compact HUD from the supplied BEASTBOUND battle-demo/actions artwork.
        private void DrawCompactBattleHud(BattleSession battle)
        {
            if (compactPanelTexture == null)
            {
                compactPanelTexture = RoundedHudTexture(456,96,24,new Color32(9,21,35,240),new Color32(137,114,83,210),1.5f);
                compactLogTexture = RoundedHudTexture(270,64,13,new Color32(9,21,35,207),new Color32(9,21,35,0),0f);
                compactTileTexture = RoundedHudTexture(72,72,15,new Color32(23,52,84,255),new Color32(83,115,145,255),1.5f);
                compactSelectedTexture = RoundedHudTexture(72,72,15,new Color32(23,52,84,255),new Color32(255,205,102,255),3f);
                compactAvatarTexture = RoundedHudTexture(72,72,36,new Color32(25,46,62,255),new Color32(238,191,106,255),2.5f);
            }
            var logPanel = MapImage(root,"Compact combat log",23,636,268,63,compactLogTexture,Color.white).transform;
            Label(logPanel,17,5,234,21,"전투 기록",14,Gold,true);
            var last = battle.Log.LastOrDefault() ?? "전투 시작";
            var log = Label(logPanel,17,27,234,31,last,13,Pale,true);
            log.overflowMode = TextOverflowModes.Ellipsis;
            var panel = MapImage(root,"Compact action panel",803,603,455,96,compactPanelTexture,Color.white).transform;
            var actor = animating ? effects.FirstOrDefault().Actor ?? battle.Current : battle.Current;
            bool ready = actor != null && CanAct(battle) && !animating;
            MapImage(panel,"Actor portrait frame",12,13,69,69,compactAvatarTexture,Color.white);
            if (actor != null) Portrait(panel, actor.Species,15,16,63,63);
            Label(panel,93,13,185,28,animating ? "전투 연출 중" : actor == null ? "전투 종료" : NameOf(actor.Species)+"의 턴",16,Gold,true);
            var actionName = Label(panel,93,43,185,39,!ready ? "대기 중..." : selectedAction == BattleAction.Skill ? actor.Species.SkillName : "일반 공격",19,Pale,true);
            actionName.overflowMode = TextOverflowModes.Ellipsis;
            DrawActionTile(panel,286,14,BattleAction.Attack,ready,actor);
            DrawActionTile(panel,367,14,BattleAction.Skill,ready && actor.Cooldown == 0,actor);
        }

        private void DrawActionTile(Transform panel, float x, float y, BattleAction action, bool enabled, Combatant actor)
        {
            bool selected = enabled && selectedAction == action;
            var tile = MapImage(panel,"Skill tile " + action,x,y,69,69,selected ? compactSelectedTexture : compactTileTexture,
                new Color(1,1,1,enabled ? 1f : .5f)).transform;
            string iconKey = (action == BattleAction.Attack ? "BattleUI/Attacks/" : "BattleUI/Skills/") + actor?.Species.Id;
            var icon = Resources.Load<Texture2D>(iconKey);
            if (icon == null && action == BattleAction.Attack) icon = Resources.Load<Texture2D>("BattleUI/claw");
            if (icon == null) { var sprite = Resources.LoadAll<Sprite>(iconKey).FirstOrDefault(); if (sprite != null) icon = sprite.texture; }
            if (icon != null)
                MapImage(tile,"Action icon",6,6,57,57,icon,new Color(1,1,1,enabled ? 1f : .32f));
            else
                Label(tile,4,5,61,53,actor == null ? "스킬" : SkillName(actor.Species.SkillEffect),18,enabled ? Gold : Muted,true,TextAnchor.MiddleCenter);
            if (!enabled && action == BattleAction.Skill && actor != null && actor.Cooldown > 0)
                Label(tile,2,3,65,59,$"{actor.Cooldown}턴",19,Pale,true,TextAnchor.MiddleCenter);
            var badge=MapImage(tile,"Shortcut badge",49,49,21,21,compactPanelTexture,Color.white);
            Label(badge.transform,0,0,21,21,action == BattleAction.Attack ? "1" : "2",12,Pale,true,TextAnchor.MiddleCenter);
            if(selected) Label(tile,24,-15,21,18,"▼",16,Gold,true,TextAnchor.MiddleCenter);
            if(enabled)
            {
                var hit=Box(panel,"Select " + action,x,y,69,69,Color.clear);
                ClickSurface(hit,()=>SelectBattleAction(action));
            }
        }

        private static Texture2D RoundedHudTexture(int width,int height,float radius,Color fill,Color stroke,float border)
        {
            return MakeMapTexture(width,height,(nx,ny)=>{
                float px=Mathf.Abs(nx)*width*.5f, py=Mathf.Abs(ny)*height*.5f;
                float dx=px-(width*.5f-radius),dy=py-(height*.5f-radius);
                float dist=Mathf.Sqrt(Mathf.Max(dx,0)*Mathf.Max(dx,0)+Mathf.Max(dy,0)*Mathf.Max(dy,0))+Mathf.Min(Mathf.Max(dx,dy),0)-radius;
                if(dist>0.65f)return Color.clear;
                Color c=border>0 && dist>-border?stroke:fill;
                c.a*=1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.55f,.65f,dist));return c;
            });
        }

        private void DrawBattleBackdrop(int regionIndex)
        {
            if (battleShadowTexture == null)
            {
                battleShadowTexture = MakeMapTexture(128, 64, (x,y) => new Color(1,1,1, Mathf.Pow(Mathf.Clamp01(1f - x*x - y*y), 1.8f)));
                battleRingTexture = MakeMapTexture(128, 64, (x,y) => { float r = Mathf.Sqrt(x*x+y*y); return new Color(1,1,1, Mathf.Exp(-Mathf.Pow((r-.80f)/.065f,2f)) * Mathf.Clamp01((1-r)*7)); });
                battleBurstTexture = MakeMapTexture(128, 128, (x,y) => { float r = Mathf.Sqrt(x*x+y*y); float spoke = .6f+.4f*Mathf.Cos(Mathf.Atan2(y,x)*9f); return new Color(1,1,1, Mathf.Pow(Mathf.Clamp01(1-r),1.3f)*spoke); });
                battleGroundTexture = MakeMapTexture(128, 128, (x,y) => new Color(1,1,1, Mathf.SmoothStep(0,1, Mathf.Clamp01((1-y)*.7f))));
            }
            var target = CreatureCatalog.Get(Expedition.Encounters[regionIndex].TargetId);
            Color tint = Tint(target.Element);
            string backgroundKey = $"Battlefields/Region{regionIndex + 1:00}";
            var backdrop = Resources.Load<Texture2D>(backgroundKey);
            if (backdrop == null)
            {
                var sprite = Resources.LoadAll<Sprite>(backgroundKey).FirstOrDefault();
                if (sprite != null) backdrop = sprite.texture;
            }
            if (backdrop != null)
            {
                // The supplied art is 16:9. Fill the viewport without stretching the stage;
                // the existing HUD and command panel overlay the top/bottom intentionally.
                var background = MapImage(root, $"Region {regionIndex + 1:00} battlefield", 0, 0, 1280, 720, backdrop, Color.white);
                background.transform.SetAsFirstSibling();
            }
            else
            {
                Box(root, "Battle environment fallback", 0, 76, 1280, 470, new Color32(25,34,45,255));
                var terrain = Resources.Load<Texture2D>("Maps/RegionTerrain");
                if (terrain != null && regionIndex < MapCenters.Length)
                {
                    var p = MapCenters[regionIndex]; float top = regionIndex < 4 ? 22 : regionIndex < 8 ? 309 : 578;
                    float bottom = p.y + 4; float left = p.x-193; float width = 386; float height = bottom-top;
                    var image = MapImage(root, "Regional landscape", 0,76,1280,470,terrain,new Color(.84f,.86f,.89f,1));
                    image.uvRect = new Rect(left/1672f, 1-bottom/941f, width/1672f, height/941f);
                }
                Box(root, "Atmospheric shade", 0,76,1280,470,new Color(.055f,.075f,.12f,.28f));
                MapImage(root, "Perspective foreground",0,285,1280,261,battleGroundTexture,Color.Lerp(new Color(.08f,.13f,.18f,.98f), new Color(tint.r*.28f,tint.g*.28f,tint.b*.28f,.96f),.65f));
            }
            MapImage(root,"Ground shadow",70,400,1140,140,battleShadowTexture,new Color(.02f,.04f,.07f,.28f));
        }

        private void DrawFieldCombatant(Combatant unit, int index, int count)
        {
            var battle = ActiveBattle; bool ally = unit.IsAlly;
            float cx, foot, size;
            if (count == 1) { cx = ally ? 333 : 947; foot = 497; size = 319; }
            else if (count == 2) { cx = index == 0 ? (ally ? 185 : 1095) : (ally ? 405 : 875); foot = index == 0 ? 422 : 513; size = index == 0 ? 218 : 282; }
            else { cx = index == 0 ? (ally ? 195 : 1085) : index == 1 ? (ally ? 378 : 902) : (ally ? 197 : 1083); foot = index == 0 ? 387 : index == 1 ? 456 : 527; size = index == 0 ? 183 : index == 1 ? 226 : 244; }
            float top = foot - size;
            var actor = battle.Current;
            bool friendly = actor != null && selectedAction == BattleAction.Skill && battle.IsFriendlySkill(actor);
            bool targetable = !animating && CanAct(battle) && unit.Alive && unit.IsAlly == friendly;
            MapImage(root,"Creature ground shadow",cx-size*.37f,foot-22,size*.74f,42,battleShadowTexture,new Color(0,0,0,.72f));
            if ((targetable || battle.Current == unit) && unit.Alive) MapImage(root,"Target ground marker",cx-size*.42f,foot-30,size*.84f,50,battleRingTexture,targetable ? Gold : Green);
            var art = Portrait(root, unit.Species, cx-size*.5f, top, size, size, true, !ally);
            if (!unit.Alive && !animating) art.color = new Color(.6f,.6f,.65f,.24f);
            battlePortraits[unit] = art; restingPositions[unit] = art.rectTransform.anchoredPosition; portraitCenters[unit] = new Vector2(cx,top+size*.58f);
            // HUD floats over the world rather than surrounding the monster in a card.
            float barW = count == 1 ? 204 : 168; float hudY = Mathf.Max(131, top+size*.10f-33);
            var hud = Box(root,"Floating unit HUD",cx-barW*.5f,hudY,barW,42,new Color32(11,20,31,200));
            Label(hud.transform,5,0,barW-10,23,NameOf(unit.Species),16,Pale,true,TextAnchor.MiddleCenter);
            Box(hud.transform,"HP background",8,27,barW-16,9,Ink);
            if(unit.Hp>0) Box(hud.transform,"HP fill",8,27,(barW-16)*unit.Hp/unit.MaxHp,9,ally?Green:Red);
            Label(root,cx-barW*.5f,hudY+42,barW,21,$"{unit.Hp}/{unit.MaxHp}{(unit.Shield>0?$" · 보호막 {unit.Shield}":"")}",12,Pale,false,TextAnchor.MiddleCenter);
            if (targetable)
            {
                Action hit = () => { if (!animating && PlayerAct(battle, unit)) { selectedAction=BattleAction.Attack; PlayTurnEffects(); } };
                ClickSurface(art,hit); ClickSurface(hud,hit);
                Button(root,cx-66,Mathf.Min(514,foot+2),132,28,"대상 선택",Gold,hit);
            }
        }

        // In a duel the move is played locally and uploaded; otherwise it is a normal expedition turn.
        private bool PlayerAct(BattleSession battle, Combatant unit) => inDuel ? duel.Submit(selectedAction, unit) : battle.Act(selectedAction, unit);

        private void CombatCard(Combatant unit, int x, int y)
        {
            var battle = ActiveBattle;
            var card = Box(root, "Combatant", x, y, 186, 248, battle.Current == unit ? new Color32(53, 73, 81, 255) : Panel);
            var portrait = Portrait(card.transform, unit.Species, 7, 4, 172, 142, true, !unit.IsAlly);
            if (!unit.Alive && !animating) portrait.color = new Color(.6f, .6f, .65f, .26f);
            battlePortraits[unit] = portrait; restingPositions[unit] = portrait.rectTransform.anchoredPosition;
            portraitCenters[unit] = new Vector2(x + 93, y + 77);
            Label(card.transform, 5, 138, 176, 26, NameOf(unit.Species), 18, Pale, true, TextAnchor.MiddleCenter);
            Box(card.transform, "hp background", 10, 167, 166, 10, Ink);
            if (unit.Hp > 0) Box(card.transform, "hp", 10, 167, 166f * unit.Hp / unit.MaxHp, 10, unit.IsAlly ? Green : Red);
            Label(card.transform, 5, 181, 176, 28, $"체력 {unit.Hp}/{unit.MaxHp}{(unit.Shield > 0 ? $" 보호막 {unit.Shield}" : "")}", 13, Muted, false, TextAnchor.MiddleCenter);
            var actor = battle.Current;
            bool friendly = actor != null && selectedAction == BattleAction.Skill && battle.IsFriendlySkill(actor);
            bool targetable = !animating && CanAct(battle) && unit.Alive && (unit.IsAlly == friendly);
            Action target = () => { if (!animating && PlayerAct(battle, unit)) { selectedAction = BattleAction.Attack; PlayTurnEffects(); } };
            if (targetable) ClickSurface(card, target);
            Button(card.transform, 8, 213, 170, 27, targetable ? "대상 선택" : unit.Alive ? (unit.BurnTurns > 0 ? "화상" : unit.SlowTurns > 0 ? "감속" : unit.WeakTurns > 0 ? "약화" : "대기") : "전투 불능", targetable ? Gold : Muted, target, targetable);
        }

        private void DrawResult()
        {
            bool win = expedition.Battle.Result == BattleResult.Victory;
            var creature = CreatureCatalog.Get(expedition.CurrentEncounter.TargetId);
            Label(root, 28, 90, 1224, 70, win ? "승리" : "패배", 44, win ? Gold : Red, true, TextAnchor.MiddleCenter);
            Label(root, 28, 159, 1224, 40, win ? $"골드 +{expedition.CurrentEncounter.Reward}  /  다음 지역 해금" : "캠프로 돌아가 파티와 전투 전략을 변경하세요.", 20, Pale, true, TextAnchor.MiddleCenter);
            if (win)
            {
                Portrait(root, creature, 475, 205, 330, 260);
                Label(root, 28, 466, 1224, 35, $"{NameOf(creature)}  /  {RarityName(creature.Rarity)}", 26, Gold, true, TextAnchor.MiddleCenter);
                string status = expedition.LastCapture != null ? IndividualStats(expedition.LastCapture) : $"포획 확률 {expedition.CaptureChance}%  /  인장 1개 소모";
                Label(root, 28, 503, 1224, 37, status, 18, Pale, false, TextAnchor.MiddleCenter);
                Button(root, 325, 548, 305, 48, "포획 시도", Gold, () => { var result = expedition.Capture(); Save(); message = CaptureMessage(result); Draw(); }, !expedition.CaptureCompleted && roster.seals > 0);
                Button(root, 650, 548, 305, 48, "인장 구매  /  골드 35", Green, () => { message = roster.BuySeal() ? "포획 인장을 구매했습니다." : "골드가 부족합니다."; Save(); Draw(); });
            }
            Label(root, 28, 610, 1224, 35, message, 19, Muted, false, TextAnchor.MiddleCenter);
            Button(root, 28, 657, 300, 42, rewardedThisBattle ? "광고 보상 수령 완료" : "보상형 광고 / 인장 +1", Green, () => StartAd(true), !rewardedThisBattle);
            Button(root, 340, 657, 280, 42, "파티 편성", Gold, OpenParty);
            Button(root, 632, 657, 300, 42, "메인으로 돌아가기", Pale, () => { selectedRegion = Mathf.Min(roster.unlockedRegion, expedition.Region + (win ? 1 : 0)); OpenMain(); });
            Button(root, 944, 657, 308, 42, "더미 상점", Gold, () => { modal = "shop"; Draw(); });
        }

        private Image Portrait(Transform parent, CreatureDefinition creature, float x, float y, float w, float h, bool visible = true, bool flip = false)
        {
            var img = Box(parent, "Portrait", x, y, w, h, new Color32(19, 31, 44, 255));
            var sprite = Resources.Load<Sprite>(creature.ArtKey);
            if (sprite != null && visible)
            {
                img.sprite = sprite; img.color = Color.white; img.preserveAspect = true;
                if (flip) { img.rectTransform.pivot = new Vector2(.5f, .5f); img.rectTransform.anchoredPosition = new Vector2(x + w / 2, -y - h / 2); img.rectTransform.localScale = new Vector3(-1, 1, 1); }
            }
            else
            {
                Box(img.transform, "Element accent", 0, 0, w, 4, Tint(creature.Element));
                Label(img.transform, 2, 4, w - 4, h - 9, visible ? ElementName(creature.Element) + "\n" + RarityName(creature.Rarity) : "?", Mathf.Max(10, Mathf.RoundToInt(Mathf.Min(w, h) / 6)), visible ? Tint(creature.Element) : Muted, true, TextAnchor.MiddleCenter);
            }
            return img;
        }

        private static string NameOf(CreatureDefinition species) => species.Name;
        private static string ElementName(Element e) => e switch { Element.Fire => "불", Element.Water => "물", _ => "자연" };
        private static string RarityName(Rarity r) => r switch { Rarity.Common => "일반", Rarity.Rare => "희귀", Rarity.Heroic => "영웅", _ => "전설" };
        private static string RoleName(CombatRole r) => r switch { CombatRole.Striker => "공격형", CombatRole.Guardian => "방어형", CombatRole.Support => "지원형", _ => "제어형" };
        private static string SkillName(SkillEffect e) => e switch { SkillEffect.Burn => "화상", SkillEffect.Shield => "보호막", SkillEffect.Heal => "회복", SkillEffect.Slow => "감속", SkillEffect.Weaken => "약화", SkillEffect.GroupDamage => "광역 피해", _ => "피해" };
        private static string CaptureMessage(CaptureResult result) => result switch { CaptureResult.Captured => "계약 성공! 보유 목록에 새 개체가 추가되었습니다.", CaptureResult.Failed => "포획 실패. 다음 시도 확률이 10%p 상승합니다.", CaptureResult.NoSeals => "포획 인장이 부족합니다.", CaptureResult.AlreadyOwned => "이미 보유한 몬스터입니다.", _ => "현재 포획할 수 없습니다." };
        private static Color Tint(Element e) => e == Element.Fire ? new Color32(248, 134, 88, 255) : e == Element.Water ? new Color32(99, 184, 240, 255) : new Color32(132, 207, 128, 255);
        private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 1); r.anchoredPosition = new Vector2(x, -y); r.sizeDelta = new Vector2(w, h); return r;
        }
        private static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color)
        { var i = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Image>(); i.color = color; i.raycastTarget = false; return i; }
        private TMP_Text Label(Transform parent, float x, float y, float w, float h, string content, int size, Color color, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var t = Rect(parent, "Text", x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            t.font = font; t.text = content; t.fontSize = size; t.color = color; t.raycastTarget = false;
            // The source font is already bold. Avoid synthetic bolding that crowds Korean glyph strokes.
            t.fontStyle = FontStyles.Normal;
            t.alignment = align switch { TextAnchor.MiddleCenter => TextAlignmentOptions.Center, TextAnchor.MiddleRight => TextAlignmentOptions.Right, TextAnchor.UpperLeft => TextAlignmentOptions.TopLeft, _ => TextAlignmentOptions.Left };
            t.enableAutoSizing = true; t.fontSizeMin = Mathf.Max(10, size * .78f); t.fontSizeMax = size;
            t.overflowMode = TextOverflowModes.Overflow;
            return t;
        }
        private void Button(Transform parent, float x, float y, float w, float h, string content, Color color, Action action, bool enabled = true)
        {
            var i = Box(parent, "Button", x, y, w, h, enabled ? color : new Color32(42, 53, 66, 255)); i.raycastTarget = true;
            var b = i.gameObject.AddComponent<Button>(); b.targetGraphic = i; b.interactable = enabled; b.onClick.AddListener(() => QueueClick(action));
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            var t = Label(i.transform, 4, 1, w - 8, h - 2, content, Mathf.Clamp(Mathf.RoundToInt(h * .51f), 14, 21), enabled ? Ink : Muted, true, TextAnchor.MiddleCenter);
        }
        private void ClickSurface(Image i, Action action)
        {
            i.raycastTarget = true;
            var button = i.gameObject.AddComponent<Button>(); button.targetGraphic = i;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => QueueClick(action));
        }
    }
}
