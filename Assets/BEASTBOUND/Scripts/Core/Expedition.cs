using System;
using System.Collections.Generic;
using System.Linq;
using Beastbound.Combat;
using Beastbound.Creatures;

namespace Beastbound.Core
{
    public sealed class Encounter
    {
        public string Name { get; }
        public string TargetId { get; }
        public string[] Enemies { get; }
        public float Scale { get; }
        public int Reward { get; }
        public Encounter(string name, string target, float scale, int reward, params string[] allies)
        { Name = name; TargetId = target; Scale = scale; Reward = reward; Enemies = new string[allies.Length + 1]; Enemies[0] = target; Array.Copy(allies, 0, Enemies, 1, allies.Length); }
    }

    public enum CaptureResult { NotAvailable, NoSeals, AlreadyOwned, Failed, Captured }

    public sealed class Expedition
    {
        public static readonly IReadOnlyList<Encounter> Encounters = Array.AsReadOnly(new[] {
            new Encounter("잿불 골짜기", "cinderback", .75f, 65),
            new Encounter("진주 석호", "pearlwarden", .75f, 80, "tidefin"),
            new Encounter("이끼 숲", "mossclaw", .85f, 95, "thornhorn"),
            new Encounter("잿빛 산등성이", "ashreaver", .85f, 110, "emberfang"),
            new Encounter("안개의 성역", "mistveil", .9f, 125, "tidefin"),
            new Encounter("꽃이 피어난 숲", "bloomseer", .9f, 140, "thornhorn"),
            new Encounter("태양의 왕관", "solvyr", 1f, 180, "ashreaver"),
            new Encounter("심연의 문", "thaloryx", 1f, 200, "mistveil"),
            new Encounter("세계수의 뿌리", "verdrax", 1f, 220, "bloomseer"),
            new Encounter("불꽃의 둥지", "emberfang", 1f, 100),
            new Encounter("물결의 샘", "tidefin", 1f, 100),
            new Encounter("가시의 정원", "thornhorn", 1f, 100)
        });
        public static Element GetRegionElement(int region) => CreatureCatalog.Get(Encounters[region].TargetId).Element;

        public static IReadOnlyList<string> GetTargets(int region)
        {
            Element element = GetRegionElement(region);
            if (region >= 6 && region < 9)
                return CreatureCatalog.All.Where(species => species.Element == element && species.Rarity >= Rarity.Heroic).Select(species => species.Id).ToArray();

            Rarity maximum = region < 3 ? Rarity.Rare : region < 6 ? Rarity.Heroic : Rarity.Legendary;
            return CreatureCatalog.All.Where(species => species.Element == element && species.Rarity <= maximum).Select(species => species.Id).ToArray();
        }
        public PlayerRoster Roster { get; }
        public BattleSession Battle { get; private set; }
        public int Region { get; private set; }
        public bool RewardClaimed { get; private set; }
        public int CaptureAttempts { get; private set; }
        public bool CaptureCompleted { get; private set; }
        public OwnedCreature LastCapture { get; private set; }
        private Encounter activeEncounter;
        public Encounter CurrentEncounter => activeEncounter ?? Encounters[Region];
        public int CaptureChance => Math.Min(90, CreatureCatalog.Get(CurrentEncounter.TargetId).CaptureChance + CaptureAttempts * 10);
        // Analytics integration point; later send events to the authenticated server.
        public event Action<string, string> EventRecorded;
        private readonly Random random;

        public Expedition(PlayerRoster roster, int? seed = null)
        { Roster = roster ?? throw new ArgumentNullException(nameof(roster)); random = seed.HasValue ? new Random(seed.Value) : new Random(); }

        public bool Start(int region)
        {
            if (!Roster.CanBattle || region < 0 || region >= Encounters.Count || region > Roster.unlockedRegion || Battle?.Result == BattleResult.InProgress) return false;
            var encounter = Encounters[region];
            var targets = GetTargets(region);
            string targetId = targets[random.Next(targets.Count)];
            activeEncounter = new Encounter(encounter.Name, targetId, encounter.Scale, encounter.Reward,
                encounter.Enemies.Skip(1).Where(id => id != targetId && CreatureCatalog.Get(id).Element == GetRegionElement(region)).ToArray());
            Region = region; RewardClaimed = false; CaptureAttempts = 0; CaptureCompleted = false; LastCapture = null;
            var target = CreatureCatalog.Get(targetId);
            float scale = CurrentEncounter.Scale * (target.Rarity switch
            {
                Rarity.Heroic => 1.20f,
                Rarity.Legendary => 1.40f,
                _ => 1f
            });
            if (region == 0 && Roster.party.Count == 1) scale = .38f;
            Battle = new BattleSession(Roster.party.Select(Roster.FindIndividual), CurrentEncounter.Enemies, scale, random.Next());
            EventRecorded?.Invoke("game_start", CurrentEncounter.TargetId); return true;
        }

        public bool Finish()
        {
            if (Battle == null || Battle.Result == BattleResult.InProgress || RewardClaimed) return false;
            RewardClaimed = true;
            if (Battle.Result == BattleResult.Victory)
            {
                Roster.gold += CurrentEncounter.Reward; Roster.victories++;
                Roster.unlockedRegion = Math.Max(Roster.unlockedRegion, Math.Min(Region + 1, Encounters.Count - 1));
            }
            EventRecorded?.Invoke("game_over", Battle.Result.ToString()); return true;
        }

        public CaptureResult Capture()
        {
            if (Battle?.Result != BattleResult.Victory || !RewardClaimed || CaptureCompleted) return CaptureResult.NotAvailable;
            if (Roster.seals <= 0) return CaptureResult.NoSeals;
            int chance = CaptureChance;
            Roster.seals--; CaptureAttempts++;
            if (random.Next(100) >= chance) { EventRecorded?.Invoke("capture_failed", CurrentEncounter.TargetId); return CaptureResult.Failed; }
            LastCapture = Roster.CaptureCreature(CurrentEncounter.TargetId, random); CaptureCompleted = true;
            EventRecorded?.Invoke("capture_success", CurrentEncounter.TargetId); return CaptureResult.Captured;
        }
    }
}
