using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Beastbound.Creatures
{
    public static class CreatureCatalog
    {
        private static readonly CreatureDefinition[] Species =
        {
            // Fire: aggressive burst, burn, one durable frontline.
            new("emberfang", "엠버팽", Element.Fire, Rarity.Common, CombatRole.Striker, 110, 28, 12, 20, "잿불 송곳니", SkillEffect.Burn, 135, 2, 75),
            new("cinderback", "신더백", Element.Fire, Rarity.Rare, CombatRole.Guardian, 180, 25, 27, 11, "용암 갑주", SkillEffect.Shield, 32, 3, 48),
            new("ashreaver", "애시리버", Element.Fire, Rarity.Heroic, CombatRole.Striker, 150, 43, 18, 27, "흑염 참격", SkillEffect.Burn, 175, 3, 27),
            new("solvyr", "솔비르", Element.Fire, Rarity.Legendary, CombatRole.Striker, 220, 53, 24, 25, "태양 붕괴", SkillEffect.GroupDamage, 145, 4, 12),

            // Water: recovery, speed control, sustained damage.
            new("tidefin", "타이드핀", Element.Water, Rarity.Common, CombatRole.Controller, 120, 23, 15, 22, "급류 꼬리치기", SkillEffect.Slow, 125, 2, 75),
            new("pearlwarden", "펄워든", Element.Water, Rarity.Rare, CombatRole.Guardian, 190, 22, 30, 9, "진주 방벽", SkillEffect.Shield, 38, 3, 48),
            new("mistveil", "미스트베일", Element.Water, Rarity.Heroic, CombatRole.Support, 158, 30, 20, 24, "달빛 치유", SkillEffect.Heal, 35, 3, 27),
            new("thaloryx", "탈로릭스", Element.Water, Rarity.Legendary, CombatRole.Controller, 230, 45, 29, 20, "심연의 파도", SkillEffect.Slow, 190, 4, 12),

            // Nature: resilience, weakening and healing.
            new("thornhorn", "쏜혼", Element.Nature, Rarity.Common, CombatRole.Guardian, 148, 21, 21, 13, "가시 방패", SkillEffect.Shield, 25, 2, 75),
            new("mossclaw", "모스클로", Element.Nature, Rarity.Rare, CombatRole.Striker, 142, 35, 18, 25, "맹독 발톱", SkillEffect.Weaken, 145, 3, 48),
            new("bloomseer", "블룸시어", Element.Nature, Rarity.Heroic, CombatRole.Support, 172, 25, 24, 19, "고대의 생명력", SkillEffect.Heal, 40, 3, 27),
            new("verdrax", "베르드락스", Element.Nature, Rarity.Legendary, CombatRole.Guardian, 270, 40, 36, 12, "세계수의 수호", SkillEffect.Shield, 55, 4, 12)
        };

        private static readonly ReadOnlyCollection<CreatureDefinition> ReadOnlySpecies = Array.AsReadOnly(Species);
        private static readonly Dictionary<string, CreatureDefinition> ById = BuildIndex();

        public static IReadOnlyList<CreatureDefinition> All => ReadOnlySpecies;
        public static IReadOnlyList<string> StarterParty { get; } = Array.AsReadOnly(new[] { "emberfang", "tidefin", "thornhorn" });

        public static bool TryGet(string id, out CreatureDefinition creature)
        {
            creature = null;
            return id != null && ById.TryGetValue(id, out creature);
        }

        public static CreatureDefinition Get(string id) => TryGet(id, out var creature)
            ? creature : throw new KeyNotFoundException("Unknown creature: " + id);

        // Fire > Nature > Water > Fire. Same element is neutral.
        public static float ElementMultiplier(Element attacker, Element defender)
        {
            if (attacker == defender) return 1f;
            bool advantage = (attacker == Element.Fire && defender == Element.Nature) ||
                (attacker == Element.Nature && defender == Element.Water) ||
                (attacker == Element.Water && defender == Element.Fire);
            return advantage ? 1.25f : 0.8f;
        }

        private static Dictionary<string, CreatureDefinition> BuildIndex()
        {
            var index = new Dictionary<string, CreatureDefinition>(StringComparer.Ordinal);
            foreach (var species in Species) index.Add(species.Id, species);
            return index;
        }
    }
}
