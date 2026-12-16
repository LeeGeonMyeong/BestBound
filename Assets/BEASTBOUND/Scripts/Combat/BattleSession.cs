using System;
using System.Collections.Generic;
using System.Linq;
using Beastbound.Creatures;
using Beastbound.Core;

namespace Beastbound.Combat
{
    public enum BattleResult { InProgress, Victory, Defeat }
    public enum BattleAction { Attack, Skill }
    public enum FeedbackKind { Damage, Heal, Shield, Burn }

    public readonly struct CombatFeedback
    {
        public Combatant Actor { get; }
        public Combatant Target { get; }
        public FeedbackKind Kind { get; }
        public int Amount { get; }
        public int Blocked { get; }
        public bool Skill { get; }
        public CombatFeedback(Combatant actor, Combatant target, FeedbackKind kind, int amount, int blocked = 0, bool skill = false)
        { Actor = actor; Target = target; Kind = kind; Amount = amount; Blocked = blocked; Skill = skill; }
    }

    public sealed class Combatant
    {
        public CreatureDefinition Species { get; }
        public bool IsAlly { get; }
        public int MaxHp { get; }
        public int Attack { get; }
        public int Defense { get; }
        public int SpecialAttack { get; }
        public int SpecialDefense { get; }
        public int Hp { get; internal set; }
        public int Shield { get; internal set; }
        public int Cooldown { get; internal set; }
        public int BurnTurns { get; internal set; }
        public int SlowTurns { get; internal set; }
        public int WeakTurns { get; internal set; }
        public bool Alive => Hp > 0;
        // Fixed tie-break for equal speed. Both duel clients use the same order, whichever side they view from.
        internal int Order { get; set; }
        public int Speed => SlowTurns > 0 ? Math.Max(1, Species.Speed * 2 / 3) : Species.Speed;

        internal Combatant(CreatureDefinition species, bool ally, float scale, OwnedCreature individual = null)
        {
            Species = species; IsAlly = ally;
            MaxHp = Adjust(species.MaxHp, scale, individual?.health ?? 5);
            Attack = Adjust(species.Attack, scale, individual?.attack ?? 5);
            Defense = Adjust(species.Defense, scale, individual?.defense ?? 5);
            SpecialAttack = Adjust(species.Attack, scale, individual?.specialAttack ?? 5);
            SpecialDefense = Adjust(species.Defense, scale, individual?.specialDefense ?? 5);
            Hp = MaxHp;
        }

        private static int Adjust(int basis, float scale, int rating) =>
            Math.Max(1, (int)Math.Round(basis * scale * (1f + (Math.Min(10, Math.Max(1, rating)) - 5) * .025f)));
    }

    /// <summary>Deterministic turn engine; UI and persistence are independent of combat logic.</summary>
    public sealed class BattleSession
    {
        private readonly List<Combatant> allies, enemies;
        private readonly List<Combatant> queue = new List<Combatant>();
        private readonly Random random;
        private readonly List<string> log = new List<string>();
        private readonly List<CombatFeedback> feedback = new List<CombatFeedback>();
        public IReadOnlyList<Combatant> Allies => allies;
        public IReadOnlyList<Combatant> Enemies => enemies;
        public IReadOnlyList<string> Log => log;
        public IReadOnlyList<CombatFeedback> LastFeedback => feedback;
        public BattleResult Result { get; private set; }
        public int Round { get; private set; }
        public Combatant Current { get; private set; }
        public bool IsPlayerTurn => Result == BattleResult.InProgress && Current != null && Current.IsAlly;

        public BattleSession(IEnumerable<string> party, IEnumerable<string> opponents, float enemyScale = 1f, int? seed = null)
            : this(party.Select(id => new OwnedCreature { id = id, speciesId = id }), opponents, enemyScale, seed) { }

        public BattleSession(IEnumerable<OwnedCreature> party, IEnumerable<string> opponents, float enemyScale = 1f, int? seed = null)
        {
            if (enemyScale <= 0) throw new ArgumentOutOfRangeException(nameof(enemyScale));
            random = seed.HasValue ? new Random(seed.Value) : new Random();
            var members = party.ToList();
            allies = members.Select(member => new Combatant(CreatureCatalog.Get(member.speciesId), true, 1f, member)).ToList();
            enemies = opponents.Select(id => new Combatant(CreatureCatalog.Get(id), false, enemyScale)).ToList();
            if (allies.Count < 1 || allies.Count > 3 || members.Select(member => member.id).Distinct().Count() != allies.Count || enemies.Count < 1 || enemies.Count > 3)
                throw new ArgumentException("Battle needs one to three unique allies and one to three enemies.");
            AssignOrder(0, allies.Count);
            Advance();
        }

        /// <summary>Player-versus-player battle. Both parties use their own individual stats at full health.
        /// The host's units win speed ties on both clients, so the two screens play the same turns.</summary>
        public BattleSession(IEnumerable<OwnedCreature> mine, IEnumerable<OwnedCreature> theirs, bool mineIsHost)
        {
            random = new Random(0);
            var own = mine.ToList();
            var other = theirs.ToList();
            if (own.Count < 1 || own.Count > 3 || other.Count < 1 || other.Count > 3 ||
                own.Select(member => member.id).Distinct().Count() != own.Count ||
                other.Select(member => member.id).Distinct().Count() != other.Count)
                throw new ArgumentException("Each duel party needs one to three unique creatures.");
            allies = own.Select(member => new Combatant(CreatureCatalog.Get(member.speciesId), true, 1f, member)).ToList();
            enemies = other.Select(member => new Combatant(CreatureCatalog.Get(member.speciesId), false, 1f, member)).ToList();
            if (mineIsHost) AssignOrder(0, 10); else AssignOrder(10, 0);
            Advance();
        }

        private void AssignOrder(int allyStart, int enemyStart)
        {
            for (int i = 0; i < allies.Count; i++) allies[i].Order = allyStart + i;
            for (int i = 0; i < enemies.Count; i++) enemies[i].Order = enemyStart + i;
        }

        /// <summary>Same value on both duel clients when their battles agree.</summary>
        public int StateChecksum()
        {
            unchecked
            {
                int hash = 17 * 31 + Round;
                foreach (var unit in allies.Concat(enemies).OrderBy(x => x.Order))
                {
                    hash = hash * 31 + unit.Hp;
                    hash = hash * 31 + unit.Shield;
                    hash = hash * 31 + unit.Cooldown;
                    hash = hash * 31 + unit.BurnTurns * 100 + unit.SlowTurns * 10 + unit.WeakTurns;
                }
                hash = hash * 31 + (Current == null ? -1 : Current.Order);
                return hash;
            }
        }

        /// <summary>Acts for whichever side owns the current turn. Used to replay an online opponent's move.</summary>
        public bool ActCurrent(BattleAction action, Combatant target)
        {
            if (Result != BattleResult.InProgress || Current == null || !ValidTarget(Current, action, target)) return false;
            feedback.Clear();
            Execute(Current, action, target);
            Advance();
            return true;
        }

        public bool IsFriendlySkill(Combatant actor) => actor.Species.SkillEffect == SkillEffect.Heal || actor.Species.SkillEffect == SkillEffect.Shield;

        public bool Act(BattleAction action, Combatant target)
        {
            return IsPlayerTurn && ActCurrent(action, target);
        }

        public bool EnemyAct()
        {
            if (Result != BattleResult.InProgress || Current == null || Current.IsAlly) return false;
            var actor = Current;
            var action = actor.Cooldown == 0 && random.NextDouble() < .65 ? BattleAction.Skill : BattleAction.Attack;
            var targets = action == BattleAction.Skill && IsFriendlySkill(actor) ? enemies : allies;
            var target = targets.Where(x => x.Alive).OrderBy(x => (float)x.Hp / x.MaxHp).FirstOrDefault();
            if (!ValidTarget(actor, action, target)) return false;
            feedback.Clear();
            Execute(actor, action, target); Advance(); return true;
        }

        private bool ValidTarget(Combatant actor, BattleAction action, Combatant target)
        {
            if (actor == null || target == null || !actor.Alive || !target.Alive || (!allies.Contains(target) && !enemies.Contains(target))) return false;
            if (action != BattleAction.Attack && action != BattleAction.Skill) return false;
            if (action == BattleAction.Skill && actor.Cooldown > 0) return false;
            bool friendly = action == BattleAction.Skill && IsFriendlySkill(actor);
            return target.IsAlly == (friendly ? actor.IsAlly : !actor.IsAlly);
        }

        private void Execute(Combatant actor, BattleAction action, Combatant target)
        {
            var species = actor.Species;
            bool skill = action == BattleAction.Skill;
            if (skill) actor.Cooldown = species.SkillCooldown + 1;
            if (skill && species.SkillEffect == SkillEffect.Heal)
            {
                int amount = Math.Min(target.MaxHp - target.Hp, Math.Max(1, target.MaxHp * species.SkillPower / 100));
                target.Hp += amount; AddLog($"{species.Name} → {target.Species.Name}: 체력 {amount} 회복");
                feedback.Add(new CombatFeedback(actor, target, FeedbackKind.Heal, amount, skill: true));
            }
            else if (skill && species.SkillEffect == SkillEffect.Shield)
            {
                int amount = Math.Max(1, target.MaxHp * species.SkillPower / 100);
                target.Shield = Math.Max(target.Shield, amount); AddLog($"{species.Name} → {target.Species.Name}: 보호막 {amount} 부여");
                feedback.Add(new CombatFeedback(actor, target, FeedbackKind.Shield, amount, skill: true));
            }
            else if (skill && species.SkillEffect == SkillEffect.GroupDamage)
            {
                foreach (var foe in (actor.IsAlly ? enemies : allies).Where(x => x.Alive).ToArray()) Damage(actor, foe, species.SkillPower, true);
            }
            else
            {
                Damage(actor, target, skill ? species.SkillPower : 100, skill);
                if (skill && target.Alive)
                {
                    if (species.SkillEffect == SkillEffect.Burn) target.BurnTurns = Math.Max(target.BurnTurns, 2);
                    if (species.SkillEffect == SkillEffect.Slow) target.SlowTurns = Math.Max(target.SlowTurns, 2);
                    if (species.SkillEffect == SkillEffect.Weaken) target.WeakTurns = Math.Max(target.WeakTurns, 2);
                }
            }
            if (actor.WeakTurns > 0) actor.WeakTurns--;
            if (actor.SlowTurns > 0) actor.SlowTurns--;
            if (actor.Cooldown > 0) actor.Cooldown--;
            CheckResult();
        }

        private void Damage(Combatant actor, Combatant target, int power, bool skill)
        {
            float multiplier = CreatureCatalog.ElementMultiplier(actor.Species.Element, target.Species.Element);
            float weakness = actor.WeakTurns > 0 ? .75f : 1f;
            int attack = skill ? actor.SpecialAttack : actor.Attack;
            int defense = skill ? target.SpecialDefense : target.Defense;
            int amount = Math.Max(1, (int)Math.Round((attack * power / 100f * weakness - defense * .35f) * multiplier));
            int blocked = Math.Min(target.Shield, amount);
            target.Shield -= blocked;
            int damage = Math.Min(target.Hp, amount - blocked);
            target.Hp -= damage;
            feedback.Add(new CombatFeedback(actor, target, FeedbackKind.Damage, damage, blocked, skill));
            AddLog($"{actor.Species.Name} → {target.Species.Name}: 피해 {damage}{(multiplier > 1f ? " [상성 우위]" : multiplier < 1f ? " [상성 불리]" : "")}{(blocked > 0 ? $" (보호막 {blocked} 흡수)" : "")}");
        }

        private void Advance()
        {
            Current = null;
            while (Result == BattleResult.InProgress)
            {
                CheckResult(); if (Result != BattleResult.InProgress) return;
                if (queue.Count == 0)
                {
                    Round++;
                    queue.AddRange(allies.Concat(enemies).Where(x => x.Alive).OrderByDescending(x => x.Speed).ThenBy(x => x.Order));
                }
                var next = queue[0]; queue.RemoveAt(0);
                if (!next.Alive) continue;
                if (next.BurnTurns > 0)
                {
                    next.BurnTurns--; int damage = Math.Min(next.Hp, Math.Max(1, next.MaxHp / 12));
                    next.Hp -= damage; AddLog($"{next.Species.Name}: 화상 피해 {damage}");
                    feedback.Add(new CombatFeedback(next, next, FeedbackKind.Burn, damage));
                    CheckResult(); if (Result != BattleResult.InProgress) return;
                    if (!next.Alive) continue;
                }
                Current = next; return;
            }
        }

        private void CheckResult()
        {
            if (!enemies.Any(x => x.Alive)) Result = BattleResult.Victory;
            else if (!allies.Any(x => x.Alive)) Result = BattleResult.Defeat;
            if (Result != BattleResult.InProgress) Current = null;
        }

        private void AddLog(string message) { log.Add(message); if (log.Count > 40) log.RemoveAt(0); }
    }
}
