using System;
using System.Collections.Generic;
using System.Linq;
using Beastbound.Combat;
using Beastbound.Core;
using Beastbound.Creatures;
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
        private string message = "파티 슬롯을 선택하거나 탐험을 시작하세요.";
        private Action pendingClick;
        private BattleAction selectedAction = BattleAction.Attack;
        private float nextEnemyAction;
        private const float EffectDuration = .72f;
        private bool animating;
        private float effectStarted;
        private CombatFeedback[] effects = Array.Empty<CombatFeedback>();
        private readonly Dictionary<Combatant, Image> battlePortraits = new Dictionary<Combatant, Image>();
        private readonly Dictionary<Combatant, Vector2> restingPositions = new Dictionary<Combatant, Vector2>();
        private readonly Dictionary<Combatant, Vector2> portraitCenters = new Dictionary<Combatant, Vector2>();
        private readonly List<(TMP_Text label, Vector2 start, Color color)> floatingLabels = new List<(TMP_Text, Vector2, Color)>();
        private enum Screen { Camp, Battle, Result }
        private Screen page;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindFirstObjectByType<BeastboundPrototype>() == null)
                new GameObject("BEASTBOUND Runtime").AddComponent<BeastboundPrototype>();
        }

        private void Start()
        {
            roster = Load(); expedition = new Expedition(roster);
            expedition.EventRecorded += (kind, value) => Debug.Log($"BEASTBOUND EVENT {kind}: {value}");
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

        private void Update()
        {
            if (page != Screen.Battle || expedition.Battle == null) return;
            var battle = expedition.Battle;
            if (animating)
            {
                float progress = Mathf.Clamp01((Time.unscaledTime - effectStarted) / EffectDuration);
                AnimateTurn(progress);
                if (progress >= 1f)
                {
                    animating = false; effects = Array.Empty<CombatFeedback>();
                    if (battle.Result != BattleResult.InProgress) FinishBattle();
                    else { nextEnemyAction = Time.unscaledTime + .35f; Draw(); }
                }
                return;
            }
            AnimateIdle();
            if (battle.Result != BattleResult.InProgress) { FinishBattle(); return; }
            if (!battle.IsPlayerTurn && Time.unscaledTime >= nextEnemyAction)
            {
                if (battle.EnemyAct()) PlayTurnEffects();
            }
        }

        private void PlayTurnEffects()
        {
            effects = expedition.Battle.LastFeedback.ToArray();
            animating = true; effectStarted = Time.unscaledTime;
            Draw();
            foreach (var fx in effects)
            {
                if (!portraitCenters.TryGetValue(fx.Target, out var center)) continue;
                Color color = fx.Kind == FeedbackKind.Heal ? Green : fx.Kind == FeedbackKind.Shield ? new Color32(93, 196, 246, 255) : fx.Kind == FeedbackKind.Burn ? new Color32(250, 151, 70, 255) : Gold;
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
            foreach (var entry in battlePortraits)
            {
                var unit = entry.Key; var img = entry.Value; var rect = img.rectTransform;
                if (!restingPositions.TryGetValue(unit, out var basePosition)) continue;
                float direction = unit.IsAlly ? 1f : -1f;
                var dealt = effects.Where(f => f.Actor == unit && f.Target != unit && f.Kind == FeedbackKind.Damage).ToArray();
                var hits = effects.Where(f => f.Target == unit && (f.Kind == FeedbackKind.Damage || f.Kind == FeedbackKind.Burn)).ToArray();
                float lunge = dealt.Length > 0 ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(progress * 1.85f)) * 36f * direction : 0;
                float hit = hits.Length > 0 && progress > .2f ? Mathf.Sin((progress - .2f) * 43f) * Mathf.Max(0, 1f - progress) * 9f : 0;
                rect.anchoredPosition = basePosition + new Vector2(lunge + hit, 0);
                if (hits.Length > 0 && progress > .2f && progress < .55f)
                    img.color = Color.Lerp(Color.white, new Color32(255, 126, 104, 255), Mathf.Sin((progress - .2f) / .35f * Mathf.PI));
                else img.color = Color.white;
                if (!unit.Alive) img.color = new Color(.7f, .7f, .75f, Mathf.Lerp(1f, .22f, progress));
                var heal = effects.Any(f => f.Target == unit && (f.Kind == FeedbackKind.Heal || f.Kind == FeedbackKind.Shield));
                if (heal) img.color = Color.Lerp(Color.white, Green, Mathf.Sin(progress * Mathf.PI) * .35f);
            }
            foreach (var entry in floatingLabels)
            {
                entry.label.rectTransform.anchoredPosition = entry.start + new Vector2(0, 45f * progress);
                var c = entry.color; c.a = progress < .15f ? progress / .15f : Mathf.Clamp01((1f - progress) / .3f); entry.label.color = c;
            }
        }

        private static PlayerRoster Load()
        {
            try
            {
                if (PlayerPrefs.HasKey(SaveKey))
                {
                    var loaded = JsonUtility.FromJson<PlayerRoster>(PlayerPrefs.GetString(SaveKey));
                    if (loaded != null && loaded.owned != null && loaded.party != null && loaded.CanBattle &&
                        loaded.owned.All(id => CreatureCatalog.TryGet(id, out _)) && loaded.gold >= 0 && loaded.seals >= 0)
                    { loaded.unlockedRegion = Mathf.Clamp(loaded.unlockedRegion, 0, Expedition.Encounters.Count - 1); return loaded; }
                }
            }
            catch (Exception e) { Debug.LogWarning("Local profile unavailable: " + e.Message); }
            return PlayerRoster.NewGame();
        }
        private void Save() { PlayerPrefs.SetString(SaveKey, JsonUtility.ToJson(roster)); PlayerPrefs.Save(); }
        private void FinishBattle()
        {
            expedition.Finish(); Save(); page = Screen.Result; message = ""; Draw();
        }
        private void BeginBattle()
        {
            if (!expedition.Start(selectedRegion)) { message = "탐험할 수 없습니다. 파티와 지역 해금 상태를 확인하세요."; Draw(); return; }
            page = Screen.Battle; selectedAction = BattleAction.Attack; nextEnemyAction = Time.unscaledTime + .6f; Draw();
        }

        private void Draw()
        {
            for (int i = root.childCount - 1; i >= 0; i--) { var child = root.GetChild(i); child.gameObject.SetActive(false); Destroy(child.gameObject); }
            battlePortraits.Clear(); restingPositions.Clear(); portraitCenters.Clear(); floatingLabels.Clear();
            Box(root, "Header", 0, 0, 1280, 76, new Color32(20, 32, 47, 255));
            Label(root, 28, 5, 520, 46, "BEASTBOUND", 34, Gold, true);
            Label(root, 30, 48, 570, 23, "야수 계약자  /  개발 버전", 15, Muted);
            Label(root, 790, 12, 460, 50, $"골드 {roster.gold}     포획 인장 {roster.seals}     도감 {roster.owned.Count}/12", 19, Pale, true, TextAnchor.MiddleRight);
            if (page == Screen.Camp) DrawCamp(); else if (page == Screen.Battle) DrawBattle(); else DrawResult();
        }

        private void DrawCamp()
        {
            Label(root, 28, 86, 630, 36, "내 파티  /  슬롯 선택", 22, Gold, true);
            for (int i = 0; i < 3; i++)
            {
                int slot = i; var creature = CreatureCatalog.Get(roster.party[i]);
                var card = Box(root, "Party", 28 + i * 210, 128, 198, 138, i == selectedSlot ? new Color32(55, 66, 79, 255) : Panel);
                ClickSurface(card, () => { selectedSlot = slot; Draw(); });
                Portrait(card.transform, creature, 8, 7, 80, 83);
                Label(card.transform, 92, 8, 102, 24, NameOf(creature), 17, Pale, true);
                Label(card.transform, 92, 35, 103, 45, $"{ElementName(creature.Element)}\n{RoleName(creature.Role)}", 14, Tint(creature.Element));
                Button(card.transform, 8, 99, 182, 30, i == selectedSlot ? "선택됨" : $"슬롯 {i + 1}", i == selectedSlot ? Gold : Muted, () => { selectedSlot = slot; Draw(); });
            }
            Label(root, 28, 277, 635, 33, "몬스터 도감  /  보유 몬스터를 눌러 편성", 18, Gold, true);
            for (int i = 0; i < CreatureCatalog.All.Count; i++)
            {
                var creature = CreatureCatalog.All[i]; bool owned = roster.Owns(creature.Id); int x = 28 + (i % 4) * 152, y = 316 + (i / 4) * 106;
                var card = Box(root, "Collection", x, y, 145, 99, owned ? Panel : new Color32(24, 32, 42, 255));
                Action equip = () => { if (!owned) { message = "아직 포획하지 않은 몬스터입니다."; Draw(); return; } if (!roster.SetPartySlot(selectedSlot, creature.Id)) { message = "편성할 수 없습니다."; Draw(); return; } Save(); message = $"{NameOf(creature)}을(를) 슬롯 {selectedSlot + 1}에 편성했습니다."; Draw(); };
                ClickSurface(card, equip);
                Portrait(card.transform, creature, 5, 6, 59, 59, owned);
                Label(card.transform, 66, 5, 78, 23, NameOf(creature), 15, owned ? Pale : Muted, true);
                Label(card.transform, 66, 28, 78, 36, $"{RarityName(creature.Rarity)}\n{ElementName(creature.Element)}", 14, Tint(creature.Element));
                Button(card.transform, 5, 68, 135, 26, owned ? "편성하기" : "미보유", owned ? Green : Muted, equip);
            }
            var region = Box(root, "Region", 675, 94, 577, 535, Panel);
            Label(region.transform, 20, 12, 520, 38, "탐험 지역", 25, Gold, true);
            for (int i = 0; i < Expedition.Encounters.Count; i++)
            {
                int index = i; var encounter = Expedition.Encounters[i]; bool unlocked = i <= roster.unlockedRegion;
                Button(region.transform, 20, 63 + i * 40, 330, 34, $"{i + 1:00}  {encounter.Name}{(unlocked ? "" : "  / 잠김")}", i == selectedRegion ? Gold : unlocked ? Pale : Muted, () => { if (unlocked) selectedRegion = index; else message = "이전 지역에서 승리하면 해금됩니다."; Draw(); });
            }
            var target = CreatureCatalog.Get(Expedition.Encounters[selectedRegion].TargetId);
            Portrait(region.transform, target, 355, 64, 182, 182);
            Label(region.transform, 355, 249, 210, 45, NameOf(target), 23, Pale, true, TextAnchor.MiddleCenter);
            Label(region.transform, 355, 299, 210, 60, $"{ElementName(target.Element)} / {RarityName(target.Rarity)}\n보상: 골드 {Expedition.Encounters[selectedRegion].Reward}", 16, Muted, false, TextAnchor.MiddleCenter);
            Button(region.transform, 20, 439, 537, 38, "탐험 시작", Gold, BeginBattle);
            Button(region.transform, 20, 487, 537, 33, "포획 인장 구매  /  골드 35", Green, () => { message = roster.BuySeal() ? "포획 인장을 구매했습니다." : "골드가 부족합니다."; Save(); Draw(); });
            Label(root, 28, 650, 1224, 40, message, 17, Muted);
            Label(root, 28, 693, 1224, 18, "로컬 저장 개발 버전  /  서버 로그인·광고·더미 결제·데이터 추적 연동 예정", 12, Muted);
        }

        private void DrawBattle()
        {
            var battle = expedition.Battle;
            Label(root, 28, 84, 1224, 36, $"{Expedition.Encounters[expedition.Region].Name}   /   제 {battle.Round} 라운드", 25, Gold, true, TextAnchor.MiddleCenter);
            Label(root, 35, 127, 590, 30, "아군 몬스터", 19, Green, true);
            Label(root, 656, 127, 590, 30, "야생 몬스터", 19, Red, true, TextAnchor.MiddleRight);
            for (int i = 0; i < battle.Allies.Count; i++) CombatCard(battle.Allies[i], 28 + i * 194, 165);
            for (int i = 0; i < battle.Enemies.Count; i++) CombatCard(battle.Enemies[i], 1058 - i * 194, 165);
            Label(root, 28, 421, 1224, 40, animating || battle.Current == null ? "전투 연출 진행 중..." : $"{NameOf(battle.Current.Species)}의 턴  /  {(battle.IsPlayerTurn ? "공격 또는 스킬 선택 후 몬스터를 클릭하세요" : "적이 행동하고 있습니다...")}", 22, Gold, true, TextAnchor.MiddleCenter);
            if (battle.IsPlayerTurn && !animating)
            {
                var actor = battle.Current;
                if (actor.Cooldown > 0) selectedAction = BattleAction.Attack;
                Button(root, 320, 465, 280, 46, selectedAction == BattleAction.Attack ? "일반 공격  [선택됨]" : "일반 공격", Green, () => { selectedAction = BattleAction.Attack; Draw(); });
                Button(root, 620, 465, 340, 46, actor.Cooldown > 0 ? $"스킬  /  대기 {actor.Cooldown}턴" : $"{actor.Species.SkillName}  /  {SkillName(actor.Species.SkillEffect)}{(selectedAction == BattleAction.Skill ? "  [선택됨]" : "")}", Gold,
                    () => { selectedAction = BattleAction.Skill; Draw(); }, actor.Cooldown == 0);
            }
            var logPanel = Box(root, "Combat log", 28, 530, 1224, 165, Panel);
            Label(logPanel.transform, 17, 7, 1185, 28, "전투 기록", 17, Gold, true);
            var lines = battle.Log.Skip(Math.Max(0, battle.Log.Count - 5));
            Label(logPanel.transform, 17, 38, 1185, 115, string.Join("\n", lines), 17, Pale, false, TextAnchor.UpperLeft);
        }

        private void CombatCard(Combatant unit, int x, int y)
        {
            var battle = expedition.Battle;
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
            bool targetable = !animating && battle.IsPlayerTurn && unit.Alive && (unit.IsAlly == friendly);
            Action target = () => { if (!animating && battle.Act(selectedAction, unit)) { selectedAction = BattleAction.Attack; PlayTurnEffects(); } };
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
                string status = roster.Owns(creature.Id) ? "이미 계약한 몬스터입니다" : $"포획 확률 {expedition.CaptureChance}%  /  인장 1개 소모";
                Label(root, 28, 503, 1224, 37, status, 18, Pale, false, TextAnchor.MiddleCenter);
                Button(root, 325, 548, 305, 48, "포획 시도", Gold, () => { var result = expedition.Capture(); Save(); message = CaptureMessage(result); Draw(); }, !roster.Owns(creature.Id) && roster.seals > 0);
                Button(root, 650, 548, 305, 48, "인장 구매  /  골드 35", Green, () => { message = roster.BuySeal() ? "포획 인장을 구매했습니다." : "골드가 부족합니다."; Save(); Draw(); });
            }
            Label(root, 28, 610, 1224, 35, message, 19, Muted, false, TextAnchor.MiddleCenter);
            Button(root, 470, 657, 340, 42, "캠프로 돌아가기", Pale, () => { page = Screen.Camp; selectedRegion = Mathf.Min(roster.unlockedRegion, expedition.Region + (win ? 1 : 0)); message = "다음 탐험을 준비하세요."; Draw(); });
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
        private static string CaptureMessage(CaptureResult result) => result switch { CaptureResult.Captured => "계약 성공! 도감에 새 몬스터가 추가되었습니다.", CaptureResult.Failed => "포획 실패. 다음 시도 확률이 10%p 상승합니다.", CaptureResult.NoSeals => "포획 인장이 부족합니다.", CaptureResult.AlreadyOwned => "이미 보유한 몬스터입니다.", _ => "현재 포획할 수 없습니다." };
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
