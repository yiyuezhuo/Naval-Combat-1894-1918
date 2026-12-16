using System;
using System.Collections.Generic;
using System.Linq;
using CoreUtils;

namespace NavalCombatCore
{
    public enum LeaderRuleMode { None, Classic, Enhanced }

    public partial class ScenarioState
    {
        public LeaderRuleMode leaderRules = LeaderRuleMode.Classic;
        public bool leaderRulesChosen, commandChainPrepared;
        public int leaderInfluenceSeed;
    }

    public static class BattleLeaderRules
    {
        public const LeaderSkillLevel AnonymousCaptainSkill = LeaderSkillLevel.BarelyCompetent;
        public static LeaderRuleMode Current => NavalGameState.Instance.scenarioState.leaderRules;

        public static LeaderSkillLevel Adjust(LeaderSkillLevel level, int change) =>
            level == LeaderSkillLevel.Unknown ? level : (LeaderSkillLevel)Math.Clamp((int)level + change,
                (int)LeaderSkillLevel.BarelyCompetent, (int)LeaderSkillLevel.Gifted);

        public static int Tier(LeaderSkillLevel level) => Math.Max(0, (int)level - (int)LeaderSkillLevel.BarelyCompetent);

        // A roll belongs to the subordinate's battle post, independent of iteration order and save/load.
        public static int Influence(int seed, string post, LeaderSkillLevel superior)
        {
            unchecked
            {
                uint hash = (uint)seed ^ 2166136261u;
                foreach (char c in post) hash = (hash ^ c) * 16777619u;
                var random = new Random((int)hash);
                return superior switch
                {
                    LeaderSkillLevel.BarelyCompetent => random.NextDouble() < .5 ? -1 : 0,
                    LeaderSkillLevel.AboveAverage => random.NextDouble() < .5 ? 1 : 0,
                    LeaderSkillLevel.Outstanding => random.NextDouble() < .75 ? (random.NextDouble() < .25 ? 2 : 1) : 0,
                    LeaderSkillLevel.Gifted => random.NextDouble() < .9 ? (random.NextDouble() < .5 ? 2 : 1) : 0,
                    _ => 0
                };
            }
        }
    }

    public partial class ShipGroup
    {
        public int leaderBattleShift;
        public LeaderSkillLevel BattleOperationalSkill() => BattleLeaderRules.Adjust(
            leader?.navalOperational ?? LeaderSkillLevel.Unknown, BattleLeaderRules.Current == LeaderRuleMode.Enhanced ? leaderBattleShift : 0);
    }

    public partial class ShipLog
    {
        public int captainBattleShift;
        LeaderSkillLevel BattleCaptainSkill(LeaderSkillLevel? level) =>
            BattleLeaderRules.Current == LeaderRuleMode.Enhanced
                ? BattleLeaderRules.Adjust(level ?? BattleLeaderRules.AnonymousCaptainSkill, captainBattleShift)
                : level ?? LeaderSkillLevel.Unknown;

        public int EnhancedTacticalTier() => BattleLeaderRules.Current == LeaderRuleMode.Enhanced
            ? BattleLeaderRules.Tier(BattleCaptainSkill(leader?.navalTactical)) : 0;
        public double TorpedoReloadSeconds() => 360 * (1 - .05 * EnhancedTacticalTier());
        public double TorpedoAngleErrorDegrees() => BattleLeaderRules.Current != LeaderRuleMode.Enhanced
            ? TorpedoMountStatusRecord.torpedoFiringAngleErrorDeg
            : EnhancedTacticalTier() switch { 1 => .5, 2 => .25, 3 => .1, 4 => 0, _ => 1 };
    }

    public partial class NavalGameState
    {
        public void PrepareLeaderInfluence()
        {
            var state = scenarioState;
            if (state.leaderRules != LeaderRuleMode.Enhanced || state.commandChainPrepared) return;
            if (state.leaderInfluenceSeed == 0) state.leaderInfluenceSeed = Guid.NewGuid().GetHashCode();
            foreach (var (superior, post) in CommandInfluences())
            {
                int shift = BattleLeaderRules.Influence(state.leaderInfluenceSeed, post.objectId, superior.BattleOperationalSkill());
                if (post is ShipGroup group) group.leaderBattleShift = shift;
                else ((ShipLog)post).captainBattleShift = shift;
            }
            state.commandChainPrepared = true;
        }

        public IEnumerable<(ShipGroup superior, IShipGroupMember post)> CommandInfluences()
        {
            // The campaign puts the sortie's actual commander on the fleet node.
            // Resolve that echelon first so each division uses its adjusted skill for its ships.
            var divisions = shipGroups.Where(g => g.type == GroupType.Division ||
                (g.type == GroupType.General && ((IShipGroupMember)g).GetParentGroup() != null &&
                 g.GetChildren().Any(member => member is ShipLog))).ToHashSet();
            foreach (var division in divisions)
            {
                var fleet = ((IShipGroupMember)division).GetParentGroup();
                while (fleet != null && fleet.type != GroupType.Fleet && ((IShipGroupMember)fleet).GetParentGroup() is ShipGroup parent)
                    fleet = parent;
                if (division.leader == null || fleet?.leader == null || fleet.leader == division.leader) continue;
                yield return (fleet, division);
            }
            foreach (var ship in shipLogs)
            {
                var division = ((IShipGroupMember)ship).GetParentGroup();
                while (division != null && !divisions.Contains(division)) division = ((IShipGroupMember)division).GetParentGroup();
                if (division?.leader == null || division.leader == ship.leader) continue;
                yield return (division, ship);
            }
        }
    }
}
