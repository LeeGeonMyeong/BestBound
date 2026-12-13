using System;
using System.Collections.Generic;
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
            new Encounter("Ember Hollow", "cinderback", .75f, 65),
            new Encounter("Pearl Lagoon", "pearlwarden", .75f, 80, "tidefin"),
            new Encounter("Moss Thicket", "mossclaw", .85f, 95, "thornhorn"),
            new Encounter("Ash Ridge", "ashreaver", .85f, 110, "emberfang"),
            new Encounter("Mist Sanctuary", "mistveil", .9f, 125, "tidefin"),
            new Encounter("Bloom Glade", "bloomseer", .9f, 140, "thornhorn"),
            new Encounter("Solar Crown", "solvyr", 1f, 180, "ashreaver"),
            new Encounter("Abyssal Gate", "thaloryx", 1f, 200, "mistveil"),
            new Encounter("Worldroot", "verdrax", 1f, 220, "bloomseer")
        });
        public PlayerRoster Roster { get; }
        public BattleSession Battle { get; private set; }
        public int Region { get; private set; }
        public bool RewardClaimed { get; private set; }
        public int CaptureAttempts { get; private set; }
        public bool CaptureCompleted { get; private set; }
        public Encounter CurrentEncounter => Encounters[Region];
        public int CaptureChance => Math.Min(90, CreatureCatalog.Get(CurrentEncounter.TargetId).CaptureChance + CaptureAttempts * 10);
        // Analytics integration point; later send events to the authenticated server.
        public event Action<string, string> EventRecorded;
        private readonly Random random;

        public Expedition(PlayerRoster roster, int? seed = null)
        { Roster = roster ?? throw new ArgumentNullException(nameof(roster)); random = seed.HasValue ? new Random(seed.Value) : new Random(); }

        public bool Start(int region)
        {
            if (!Roster.CanBattle || region < 0 || region >= Encounters.Count || region > Roster.unlockedRegion || Battle?.Result == BattleResult.InProgress) return false;
            Region = region; RewardClaimed = false; CaptureAttempts = 0; CaptureCompleted = false;
            Battle = new BattleSession(Roster.party, CurrentEncounter.Enemies, CurrentEncounter.Scale, random.Next());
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
            if (Roster.Owns(CurrentEncounter.TargetId)) return CaptureResult.AlreadyOwned;
            if (Roster.seals <= 0) return CaptureResult.NoSeals;
            int chance = CaptureChance;
            Roster.seals--; CaptureAttempts++;
            if (random.Next(100) >= chance) { EventRecorded?.Invoke("capture_failed", CurrentEncounter.TargetId); return CaptureResult.Failed; }
            Roster.AddCreature(CurrentEncounter.TargetId); CaptureCompleted = true;
            EventRecorded?.Invoke("capture_success", CurrentEncounter.TargetId); return CaptureResult.Captured;
        }
    }
}
