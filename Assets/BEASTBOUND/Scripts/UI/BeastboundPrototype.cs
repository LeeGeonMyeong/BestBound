using System;
using System.Collections.Generic;
using System.Linq;
using Beastbound.Combat;
using Beastbound.Core;
using Beastbound.Creatures;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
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
        private Font font;
        private PlayerRoster roster;
        private Expedition expedition;
        private int selectedSlot, selectedRegion;
        private string message = "Select a party slot or begin an expedition.";
        private BattleAction selectedAction = BattleAction.Attack;
        private float nextEnemyAction;
        private const float EffectDuration = .72f;
        private bool animating;
        private float effectStarted;
        private CombatFeedback[] effects = Array.Empty<CombatFeedback>();
        private readonly Dictionary<Combatant, Image> battlePortraits = new Dictionary<Combatant, Image>();
        private readonly Dictionary<Combatant, Vector2> restingPositions = new Dictionary<Combatant, Vector2>();
        private readonly Dictionary<Combatant, Vector2> portraitCenters = new Dictionary<Combatant, Vector2>();
        private readonly List<(Text label, Vector2 start, Color color)> floatingLabels = new List<(Text, Vector2, Color)>();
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
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var canvasObject = new GameObject("BEASTBOUND UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false); canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720); scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            root = Box(canvasObject.transform, "Viewport", 0, 0, 1280, 720, Ink).rectTransform;
            root.anchorMin = root.anchorMax = new Vector2(.5f, .5f); root.pivot = new Vector2(.5f, .5f); root.anchoredPosition = Vector2.zero;
            if (EventSystem.current == null)
            {
                var events = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                events.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
            }
            Draw();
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
                string value = fx.Kind == FeedbackKind.Heal ? $"+{fx.Amount} HP" : fx.Kind == FeedbackKind.Shield ? $"+{fx.Amount} SHIELD" : fx.Blocked > 0 && fx.Amount == 0 ? "BLOCKED" : $"-{fx.Amount}";
                var text = Label(root, center.x - 96, center.y - 45, 192, 50, value, fx.Skill ? 36 : 29, color, true, TextAnchor.MiddleCenter);
                text.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, .8f);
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
            if (!expedition.Start(selectedRegion)) return;
            page = Screen.Battle; selectedAction = BattleAction.Attack; nextEnemyAction = Time.unscaledTime + .6f; Draw();
        }

        private void Draw()
        {
            for (int i = root.childCount - 1; i >= 0; i--) { var child = root.GetChild(i); child.gameObject.SetActive(false); Destroy(child.gameObject); }
            battlePortraits.Clear(); restingPositions.Clear(); portraitCenters.Clear(); floatingLabels.Clear();
            Box(root, "Header", 0, 0, 1280, 76, new Color32(20, 32, 47, 255));
            Label(root, 28, 10, 520, 42, "BEASTBOUND", 34, Gold, true);
            Label(root, 30, 46, 570, 23, "THE WILD CONTRACT  /  PROTOTYPE", 13, Muted);
            Label(root, 820, 12, 430, 50, $"GOLD  {roster.gold}     SEALS  {roster.seals}     BOOK  {roster.owned.Count}/12", 20, Pale, true, TextAnchor.MiddleRight);
            if (page == Screen.Camp) DrawCamp(); else if (page == Screen.Battle) DrawBattle(); else DrawResult();
        }

        private void DrawCamp()
        {
            Label(root, 28, 86, 440, 36, "YOUR PARTY  /  SELECT SLOT", 22, Gold, true);
            for (int i = 0; i < 3; i++)
            {
                int slot = i; var creature = CreatureCatalog.Get(roster.party[i]);
                var card = Box(root, "Party", 28 + i * 210, 128, 198, 138, i == selectedSlot ? new Color32(55, 66, 79, 255) : Panel);
                Portrait(card.transform, creature, 8, 7, 80, 83);
                Label(card.transform, 92, 8, 102, 24, NameOf(creature), 17, Pale, true);
                Label(card.transform, 92, 35, 103, 45, $"{creature.Element}\n{creature.Role}", 14, Tint(creature.Element));
                Button(card.transform, 8, 99, 182, 30, i == selectedSlot ? "SELECTED" : $"SLOT {i + 1}", i == selectedSlot ? Gold : Muted, () => { selectedSlot = slot; Draw(); });
            }
            Label(root, 28, 277, 635, 33, "CREATURE COLLECTION", 22, Gold, true);
            for (int i = 0; i < CreatureCatalog.All.Count; i++)
            {
                var creature = CreatureCatalog.All[i]; bool owned = roster.Owns(creature.Id); int x = 28 + (i % 4) * 152, y = 316 + (i / 4) * 106;
                var card = Box(root, "Collection", x, y, 145, 99, owned ? Panel : new Color32(24, 32, 42, 255));
                Portrait(card.transform, creature, 5, 6, 59, 59, owned);
                Label(card.transform, 66, 6, 78, 22, NameOf(creature), 13, owned ? Pale : Muted, true);
                Label(card.transform, 66, 26, 78, 35, $"{creature.Rarity}\n{creature.Element}", 11, Tint(creature.Element));
                Button(card.transform, 5, 68, 135, 26, owned ? "EQUIP" : "LOCKED", owned ? Green : Muted,
                    () => { if (!roster.SetPartySlot(selectedSlot, creature.Id)) return; Save(); message = $"{NameOf(creature)} equipped in slot {selectedSlot + 1}."; Draw(); }, owned);
            }
            var region = Box(root, "Region", 675, 94, 577, 535, Panel);
            Label(region.transform, 20, 12, 520, 38, "EXPEDITION MAP", 25, Gold, true);
            for (int i = 0; i < Expedition.Encounters.Count; i++)
            {
                int index = i; var encounter = Expedition.Encounters[i]; bool unlocked = i <= roster.unlockedRegion;
                Button(region.transform, 20, 63 + i * 40, 330, 34, $"{i + 1:00}  {encounter.Name}{(unlocked ? "" : "  / LOCKED")}", i == selectedRegion ? Gold : unlocked ? Pale : Muted, () => { selectedRegion = index; Draw(); }, unlocked);
            }
            var target = CreatureCatalog.Get(Expedition.Encounters[selectedRegion].TargetId);
            Portrait(region.transform, target, 355, 64, 182, 182);
            Label(region.transform, 355, 249, 210, 45, NameOf(target), 23, Pale, true, TextAnchor.MiddleCenter);
            Label(region.transform, 355, 299, 210, 60, $"{target.Element} / {target.Rarity}\nReward: {Expedition.Encounters[selectedRegion].Reward} gold", 16, Muted, false, TextAnchor.MiddleCenter);
            Button(region.transform, 20, 439, 537, 38, "BEGIN EXPEDITION", Gold, BeginBattle);
            Button(region.transform, 20, 487, 537, 33, "BUY CAPTURE SEAL  /  35 GOLD", Green, () => { message = roster.BuySeal() ? "Capture seal purchased." : "Not enough gold."; Save(); Draw(); });
            Label(root, 28, 650, 1224, 40, message, 17, Muted);
            Label(root, 28, 693, 1224, 18, "LOCAL DEMO SAVE  /  SERVER LOGIN, ADS, DUMMY PAYMENT AND ANALYTICS PENDING", 12, Muted);
        }

        private void DrawBattle()
        {
            var battle = expedition.Battle;
            Label(root, 28, 84, 1224, 36, $"{Expedition.Encounters[expedition.Region].Name.ToUpperInvariant()}   /   ROUND {battle.Round}", 25, Gold, true, TextAnchor.MiddleCenter);
            Label(root, 35, 127, 590, 30, "YOUR CONTRACTS", 19, Green, true);
            Label(root, 656, 127, 590, 30, "WILD CREATURES", 19, Red, true, TextAnchor.MiddleRight);
            for (int i = 0; i < battle.Allies.Count; i++) CombatCard(battle.Allies[i], 28 + i * 194, 165);
            for (int i = 0; i < battle.Enemies.Count; i++) CombatCard(battle.Enemies[i], 1058 - i * 194, 165);
            Label(root, 28, 421, 1224, 40, animating || battle.Current == null ? "Resolving attack..." : $"{NameOf(battle.Current.Species)}'S TURN  /  {(battle.IsPlayerTurn ? "CHOOSE ACTION, THEN TARGET" : "ENEMY ACTING...")}", 22, Gold, true, TextAnchor.MiddleCenter);
            if (battle.IsPlayerTurn && !animating)
            {
                var actor = battle.Current;
                if (actor.Cooldown > 0) selectedAction = BattleAction.Attack;
                Button(root, 320, 465, 280, 46, selectedAction == BattleAction.Attack ? "ATTACK  [SELECTED]" : "ATTACK", Green, () => { selectedAction = BattleAction.Attack; Draw(); });
                Button(root, 620, 465, 340, 46, actor.Cooldown > 0 ? $"SKILL  /  CD {actor.Cooldown}" : $"SKILL  /  {actor.Species.SkillEffect}{(selectedAction == BattleAction.Skill ? "  [SELECTED]" : "")}", Gold,
                    () => { selectedAction = BattleAction.Skill; Draw(); }, actor.Cooldown == 0);
            }
            var logPanel = Box(root, "Combat log", 28, 530, 1224, 165, Panel);
            Label(logPanel.transform, 17, 7, 1185, 28, "BATTLE RECORD", 17, Gold, true);
            var lines = battle.Log.Skip(Math.Max(0, battle.Log.Count - 5)).Select(line => EnglishLog(line));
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
            Label(card.transform, 5, 181, 176, 28, $"HP {unit.Hp}/{unit.MaxHp}{(unit.Shield > 0 ? $" +{unit.Shield} S" : "")}", 13, Muted, false, TextAnchor.MiddleCenter);
            var actor = battle.Current;
            bool friendly = actor != null && selectedAction == BattleAction.Skill && battle.IsFriendlySkill(actor);
            bool targetable = !animating && battle.IsPlayerTurn && unit.Alive && (unit.IsAlly == friendly);
            Button(card.transform, 8, 213, 170, 27, targetable ? "TARGET" : unit.Alive ? (unit.BurnTurns > 0 ? "BURN" : unit.SlowTurns > 0 ? "SLOWED" : unit.WeakTurns > 0 ? "WEAKENED" : "READY") : "DEFEATED", targetable ? Gold : Muted,
                () => { if (!animating && battle.Act(selectedAction, unit)) { selectedAction = BattleAction.Attack; PlayTurnEffects(); } }, targetable);
        }

        private void DrawResult()
        {
            bool win = expedition.Battle.Result == BattleResult.Victory;
            var creature = CreatureCatalog.Get(expedition.CurrentEncounter.TargetId);
            Label(root, 28, 90, 1224, 70, win ? "VICTORY" : "DEFEAT", 44, win ? Gold : Red, true, TextAnchor.MiddleCenter);
            Label(root, 28, 159, 1224, 40, win ? $"+{expedition.CurrentEncounter.Reward} GOLD  /  NEXT REGION UNLOCKED" : "Return to camp and change your party strategy.", 20, Pale, true, TextAnchor.MiddleCenter);
            if (win)
            {
                Portrait(root, creature, 475, 205, 330, 260);
                Label(root, 28, 466, 1224, 35, $"{NameOf(creature)}  /  {creature.Rarity}", 26, Gold, true, TextAnchor.MiddleCenter);
                string status = roster.Owns(creature.Id) ? "ALREADY CONTRACTED" : $"CAPTURE CHANCE {expedition.CaptureChance}%  /  COST 1 SEAL";
                Label(root, 28, 503, 1224, 37, status, 18, Pale, false, TextAnchor.MiddleCenter);
                Button(root, 325, 548, 305, 48, "ATTEMPT CAPTURE", Gold, () => { var result = expedition.Capture(); Save(); message = result == CaptureResult.Captured ? "CONTRACT FORGED! Creature added to collection." : result == CaptureResult.Failed ? "Capture failed. Next attempt gets +10% chance." : result.ToString(); Draw(); }, !roster.Owns(creature.Id) && roster.seals > 0);
                Button(root, 650, 548, 305, 48, "BUY SEAL  /  35 GOLD", Green, () => { message = roster.BuySeal() ? "Seal purchased." : "Not enough gold."; Save(); Draw(); });
            }
            Label(root, 28, 610, 1224, 35, message, 19, Muted, false, TextAnchor.MiddleCenter);
            Button(root, 470, 657, 340, 42, "RETURN TO CAMP", Pale, () => { page = Screen.Camp; selectedRegion = Mathf.Min(roster.unlockedRegion, expedition.Region + (win ? 1 : 0)); message = "Prepare your next expedition."; Draw(); });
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
                Label(img.transform, 2, 4, w - 4, h - 9, visible ? creature.Element.ToString().ToUpperInvariant() + "\n" + creature.Rarity : "?", Mathf.Max(10, Mathf.RoundToInt(Mathf.Min(w, h) / 6)), visible ? Tint(creature.Element) : Muted, true, TextAnchor.MiddleCenter);
            }
            return img;
        }

        private static string NameOf(CreatureDefinition species) => char.ToUpperInvariant(species.Id[0]) + species.Id.Substring(1);
        private static string EnglishLog(string line) { foreach (var c in CreatureCatalog.All) line = line.Replace(c.Name, NameOf(c)); return line; }
        private static Color Tint(Element e) => e == Element.Fire ? new Color32(248, 134, 88, 255) : e == Element.Water ? new Color32(99, 184, 240, 255) : new Color32(132, 207, 128, 255);
        private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 1); r.anchoredPosition = new Vector2(x, -y); r.sizeDelta = new Vector2(w, h); return r;
        }
        private static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color)
        { var i = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Image>(); i.color = color; i.raycastTarget = false; return i; }
        private Text Label(Transform parent, float x, float y, float w, float h, string content, int size, Color color, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var t = Rect(parent, "Text", x, y, w, h).gameObject.AddComponent<Text>(); t.font = font; t.text = content; t.fontSize = size;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal; t.alignment = align; t.color = color; t.raycastTarget = false; t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate; return t;
        }
        private void Button(Transform parent, float x, float y, float w, float h, string content, Color color, Action action, bool enabled = true)
        {
            var i = Box(parent, "Button", x, y, w, h, enabled ? color : new Color32(42, 53, 66, 255)); i.raycastTarget = true;
            var b = i.gameObject.AddComponent<Button>(); b.targetGraphic = i; b.interactable = enabled; b.onClick.AddListener(() => action?.Invoke());
            var t = Label(i.transform, 4, 1, w - 8, h - 2, content, Mathf.Clamp(Mathf.RoundToInt(h * .43f), 12, 19), enabled ? Ink : Muted, true, TextAnchor.MiddleCenter); t.resizeTextForBestFit = true; t.resizeTextMinSize = 10; t.resizeTextMaxSize = t.fontSize;
        }
    }
}
