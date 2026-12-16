using System;
using System.Collections.Generic;
using Beastbound.Creatures;

namespace Beastbound.Core
{
    [Serializable]
    public sealed class OwnedCreature
    {
        public const int MaxFusions = 5;
        public string id, speciesId;
        public int attack = 5, defense = 5, health = 5, specialDefense = 5, specialAttack = 5;
        public int fusionCount;
        public int Total => attack + defense + health + specialDefense + specialAttack;

        public int NextFusionStat
        {
            get
            {
                if (fusionCount >= MaxFusions) return -1;
                int[] ratings = { attack, defense, health, specialDefense, specialAttack };
                int lowest = 10;
                int index = -1;
                for (int i = 0; i < ratings.Length; i++)
                    if (ratings[i] < lowest) { lowest = ratings[i]; index = i; }
                return index;
            }
        }

        internal void ApplyFusion(int stat)
        {
            switch (stat)
            {
                case 0: attack++; break;
                case 1: defense++; break;
                case 2: health++; break;
                case 3: specialDefense++; break;
                case 4: specialAttack++; break;
            }
            fusionCount++;
        }

        public void Roll(Random random)
        {
            attack = random.Next(1, 11);
            defense = random.Next(1, 11);
            health = random.Next(1, 11);
            specialDefense = random.Next(1, 11);
            specialAttack = random.Next(1, 11);
        }
    }

    [Serializable]
    public sealed class PlayerRoster
    {
        public List<string> owned = new List<string>();
        public List<string> party = new List<string>();
        public List<OwnedCreature> individuals = new List<OwnedCreature>();
        public int gold = 100;
        public int seals = 6;
        public int victories;
        public int unlockedRegion;
        public string guestId;
        public string starterId;
        public int battlesStarted, battlesEnded, defeats, interstitialViews, rewardedViews, purchases, captures, duelsPlayed, duelWins;
        [Serializable] public sealed class PlayEvent { public string type, value, utc; }
        public List<PlayEvent> events = new List<PlayEvent>();

        public void Record(string kind, string value = "")
        {
            if (events == null) events = new List<PlayEvent>();
            events.Add(new PlayEvent { type = kind, value = value, utc = DateTime.UtcNow.ToString("o") });
            switch (kind)
            {
                case "game_start": battlesStarted++; break;
                case "game_over": battlesEnded++; break;
                case "defeat": defeats++; break;
                case "ad_interstitial": interstitialViews++; break;
                case "ad_rewarded": rewardedViews++; break;
                case "purchase": purchases++; break;
                case "capture_success": captures++; break;
                case "duel_end": duelsPlayed++; if (value == "win") duelWins++; break;
            }
        }

        public bool GrantDummyProduct(string id)
        {
            switch (id)
            {
                case "seal_pack": seals += 5; break;
                case "gold_pack": gold += 300; break;
                default: return false;
            }
            Record("purchase", id);
            return true;
        }

        public static PlayerRoster NewGame()
        {
            return new PlayerRoster();
        }

        public bool NeedsStarter => string.IsNullOrEmpty(starterId) && (owned == null || owned.Count == 0);
        // Profiles created before the one-starter update are retained as legacy saves.
        public bool IsLegacyStarterProfile => string.IsNullOrEmpty(starterId) && owned != null && owned.Count > 0;
        public bool ChooseStarter(string id)
        {
            if (!NeedsStarter || !new List<string>(CreatureCatalog.StarterParty).Contains(id)) return false;
            var starter = CaptureCreature(id, new Random());
            party = new List<string> { starter.id }; starterId = id;
            Record("starter_selected", id); return true;
        }
        public bool Owns(string id) => owned != null && owned.Contains(id);
        public OwnedCreature FindIndividual(string id) => individuals?.Find(x => x != null && x.id == id);

        public void UpgradeLegacyCollection()
        {
            if (owned == null) owned = new List<string>();
            if (party == null) party = new List<string>();
            if (individuals == null) individuals = new List<OwnedCreature>();
            // An existing collection may have released its last individual of a discovered species.
            if (individuals.Count != 0) return;
            foreach (var speciesId in new HashSet<string>(owned))
                if (CreatureCatalog.TryGet(speciesId, out _))
                    individuals.Add(new OwnedCreature { id = speciesId, speciesId = speciesId });
        }

        public bool CanRelease(string id) => FindIndividual(id) != null && !party.Contains(id) && individuals.Count > 1;

        public bool ReleaseCreature(string id)
        {
            if (!CanRelease(id)) return false;
            return individuals.Remove(FindIndividual(id));
        }

        public bool CanFuse(string baseId, string materialId)
        {
            if (baseId == materialId || !CanRelease(materialId)) return false;
            var creature = FindIndividual(baseId);
            return creature != null && creature.NextFusionStat >= 0 && creature.speciesId == FindIndividual(materialId).speciesId;
        }

        public bool FuseCreatures(string baseId, string materialId)
        {
            if (!CanFuse(baseId, materialId)) return false;
            var creature = FindIndividual(baseId);
            int stat = creature.NextFusionStat;
            individuals.Remove(FindIndividual(materialId));
            creature.ApplyFusion(stat);
            return true;
        }

        public bool CanBattle => party != null && party.Count >= 1 && party.Count <= 3 && new HashSet<string>(party).Count == party.Count && party.TrueForAll(id => FindIndividual(id) is OwnedCreature creature && CreatureCatalog.TryGet(creature.speciesId, out _));
        public bool IsValidProfile => NeedsStarter ? (party == null || party.Count == 0) : CanBattle;

        public bool SetPartySlot(int slot, string speciesId)
        {
            if (slot < 0 || slot >= 3 || FindIndividual(speciesId) == null || party == null || slot > party.Count) return false;
            int old = party.IndexOf(speciesId);
            if (slot == party.Count) { if (old >= 0) return false; party.Add(speciesId); return true; }
            if (old >= 0) { (party[old], party[slot]) = (party[slot], party[old]); }
            else party[slot] = speciesId;
            return true;
        }

        public bool RemovePartySlot(int slot)
        {
            if (party == null || party.Count <= 1 || slot < 0 || slot >= party.Count) return false;
            party.RemoveAt(slot);
            return true;
        }

        public bool AddCreature(string id)
        {
            return CaptureCreature(id, new Random()) != null;
        }

        public OwnedCreature CaptureCreature(string speciesId, Random random)
        {
            if (!CreatureCatalog.TryGet(speciesId, out _)) return null;
            var creature = new OwnedCreature { id = Owns(speciesId) ? Guid.NewGuid().ToString("N") : speciesId, speciesId = speciesId };
            creature.Roll(random);
            if (!Owns(speciesId)) owned.Add(speciesId);
            individuals.Add(creature);
            return creature;
        }

        public bool BuySeal()
        {
            if (gold < 35) return false;
            gold -= 35; seals++; return true;
        }
    }
}
