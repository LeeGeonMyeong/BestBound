using System;

namespace Beastbound.Creatures
{
    public enum Element { Fire, Water, Nature }
    public enum Rarity { Common, Rare, Heroic, Legendary }
    public enum CombatRole { Striker, Guardian, Support, Controller }
    public enum SkillEffect { Damage, Burn, Shield, Heal, Slow, Weaken, GroupDamage }

    /// <summary>Immutable species data. Owned creatures refer to a stable species ID.</summary>
    public sealed class CreatureDefinition
    {
        public string Id { get; }
        public string Name { get; }
        public Element Element { get; }
        public Rarity Rarity { get; }
        public CombatRole Role { get; }
        public int MaxHp { get; }
        public int Attack { get; }
        public int Defense { get; }
        public int Speed { get; }
        public string SkillName { get; }
        public SkillEffect SkillEffect { get; }
        public int SkillPower { get; }
        public int SkillCooldown { get; }
        public int CaptureChance { get; }
        public string ArtKey => "Creatures/" + Id;

        public CreatureDefinition(string id, string name, Element element, Rarity rarity,
            CombatRole role, int hp, int attack, int defense, int speed, string skillName,
            SkillEffect effect, int power, int cooldown, int captureChance)
        {
            if (string.IsNullOrWhiteSpace(id) || hp <= 0 || attack <= 0 || defense <= 0 || speed <= 0 ||
                power <= 0 || cooldown <= 0 || captureChance < 1 || captureChance > 100)
                throw new ArgumentException("Invalid creature definition: " + id);

            Id = id; Name = name; Element = element; Rarity = rarity; Role = role;
            MaxHp = hp; Attack = attack; Defense = defense; Speed = speed;
            SkillName = skillName; SkillEffect = effect; SkillPower = power;
            SkillCooldown = cooldown; CaptureChance = captureChance;
        }
    }
}
