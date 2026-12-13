using System;
using System.Collections.Generic;
using Beastbound.Creatures;

namespace Beastbound.Core
{
    [Serializable]
    public sealed class PlayerRoster
    {
        public List<string> owned = new List<string>();
        public List<string> party = new List<string>();
        public int gold = 100;
        public int seals = 6;
        public int victories;
        public int unlockedRegion;

        public static PlayerRoster NewGame()
        {
            var roster = new PlayerRoster();
            roster.owned.AddRange(CreatureCatalog.StarterParty);
            roster.party.AddRange(CreatureCatalog.StarterParty);
            return roster;
        }

        public bool Owns(string id) => owned.Contains(id);
        public bool CanBattle => party.Count == 3 && new HashSet<string>(party).Count == 3 && party.TrueForAll(Owns);

        public bool SetPartySlot(int slot, string speciesId)
        {
            if (slot < 0 || slot >= 3 || !Owns(speciesId) || party.Count != 3) return false;
            int old = party.IndexOf(speciesId);
            if (old >= 0) { (party[old], party[slot]) = (party[slot], party[old]); }
            else party[slot] = speciesId;
            return true;
        }

        public bool AddCreature(string id)
        {
            if (!CreatureCatalog.TryGet(id, out _) || Owns(id)) return false;
            owned.Add(id);
            return true;
        }

        public bool BuySeal()
        {
            if (gold < 35) return false;
            gold -= 35; seals++; return true;
        }
    }
}
