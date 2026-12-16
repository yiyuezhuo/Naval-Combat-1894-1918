using System;
using System.Collections.Generic;
using System.Linq;
using CoreUtils;

namespace NavalCombatCore
{
    public enum LeaderPost { Captain, Commander, DeputyCommander, ChiefOfStaff, StaffOfficer, VisitingOfficial }

    public class EmbarkedLeader
    {
        public string leaderObjectId;
        public string commandObjectId;
        public LeaderPost post;
        public GlobalString title;
        public int? displayPriority;

        public int GetDisplayPriority() => displayPriority ?? (post switch
        {
            LeaderPost.VisitingOfficial => 0,
            LeaderPost.Commander => 10,
            LeaderPost.DeputyCommander => 20,
            LeaderPost.ChiefOfStaff => 30,
            LeaderPost.Captain => 40,
            _ => 50
        });

        public int GetCommandDepth()
        {
            var command = EntityManager.Instance.Get<ShipGroup>(commandObjectId);
            if (command == null) return int.MaxValue;
            int depth = 0;
            var visited = new HashSet<string>();
            while (command != null && visited.Add(command.objectId))
            {
                depth++;
                command = EntityManager.Instance.Get<ShipGroup>(command.parentObjectId);
            }
            return depth;
        }
    }

    public class LeaderAppointment : EmbarkedLeader
    {
        public string shipObjectId;
    }

    public partial class NavalGameState
    {
        public bool leaderEmbarkationInitialized;
        public List<LeaderAppointment> leaderAppointments = new();

        public void InitializeLeaderEmbarkation()
        {
            if (leaderEmbarkationInitialized) return;
            if (leaderAppointments.GroupBy(a => a.leaderObjectId).Any(group => group.Select(a => a.shipObjectId).Distinct().Count() > 1))
                throw new InvalidOperationException("A leader cannot be appointed to multiple ships in the same scenario.");
            foreach (var appointment in leaderAppointments)
            {
                if (!leaders.Any(l => l.objectId == appointment.leaderObjectId) ||
                    !shipLogs.Any(s => s.objectId == appointment.shipObjectId) ||
                    (!string.IsNullOrEmpty(appointment.commandObjectId) &&
                     !shipGroups.Any(g => g.objectId == appointment.commandObjectId) &&
                     !shipLogs.Any(s => s.objectId == appointment.commandObjectId)))
                    throw new InvalidOperationException($"Invalid leader appointment: {appointment.leaderObjectId}, ship {appointment.shipObjectId}");
            }
            // Scenario appointments replace all inferred posts for that person.
            var appointed = leaderAppointments.Select(a => a.leaderObjectId).ToHashSet();
            var stations = new Dictionary<string, ShipLog>();
            foreach (var ship in shipLogs)
            {
                ship.embarkedLeaders = new List<EmbarkedLeader>();
                var captain = ship.leader;
                if (captain == null || appointed.Contains(captain.objectId)) continue;
                stations.TryAdd(captain.objectId, ship);
                ship.embarkedLeaders.Add(new EmbarkedLeader
                {
                    leaderObjectId = captain.objectId,
                    commandObjectId = ship.objectId,
                    post = LeaderPost.Captain
                });
            }
            foreach (var appointment in leaderAppointments)
            {
                shipLogs.Single(s => s.objectId == appointment.shipObjectId).embarkedLeaders.Add(new EmbarkedLeader
                {
                    leaderObjectId = appointment.leaderObjectId,
                    commandObjectId = appointment.commandObjectId,
                    post = appointment.post,
                    title = appointment.title?.Clone(),
                    displayPriority = appointment.displayPriority
                });
            }

            AssignCommanders(appointed, stations);
            SeparateSuperiorAndSubordinateCommanders(appointed);
            leaderEmbarkationInitialized = true;
        }

        void AssignCommanders(HashSet<string> appointed, Dictionary<string, ShipLog> stations)
        {
            // Visit subordinate formations first so a commander with several posts
            // retains the station of the more specific command.
            var flagships = new Dictionary<ShipGroup, ShipLog>();
            ShipLog ResolveFlagship(ShipGroup group)
            {
                if (!flagships.TryAdd(group, null)) return flagships[group];
                var children = group.GetChildren().ToList();
                var formations = children.OfType<ShipGroup>().Select(ResolveFlagship).Where(s => s != null);
                var heads = children.OfType<ShipLog>().Where(s => s.controlMode == ControlMode.Independent)
                    .OrderByDescending(s => s.shipClass?.displacementTons ?? 0)
                    .ThenBy(s => s.objectId, StringComparer.Ordinal);
                // Stable ordering preserves the order of battle between equivalent
                // formations. Tonnage only breaks ties among directly attached ships.
                var flagship = formations.Concat(heads).OrderByDescending(FlagshipPriority).FirstOrDefault();
                flagships[group] = flagship;
                var leader = group.leader;
                if (leader == null || appointed.Contains(leader.objectId)) return flagship;
                if (!stations.TryGetValue(leader.objectId, out var station))
                {
                    if (flagship == null) return null;
                    station = flagship;
                    stations.Add(leader.objectId, station);
                }
                station.embarkedLeaders.Add(new EmbarkedLeader
                {
                    leaderObjectId = leader.objectId,
                    commandObjectId = group.objectId,
                    post = LeaderPost.Commander
                });
                return flagship;
            }
            foreach (var group in shipGroups.Where(g => string.IsNullOrEmpty(g.parentObjectId))) ResolveFlagship(group);
            foreach (var group in shipGroups) ResolveFlagship(group);
        }

        static int FlagshipPriority(ShipLog ship) => ship.shipClass?.type switch
        {
            ShipType.Battleship => 3,
            ShipType.Battlecruiser => 2,
            ShipType.ArmoredCruiser => 1,
            _ => 0
        };

        void SeparateSuperiorAndSubordinateCommanders(HashSet<string> appointed)
        {
            var moves = new List<(ShipLog source, ShipLog target, EmbarkedLeader entry)>();
            foreach (var ship in shipLogs)
            {
                var commanders = ship.embarkedLeaders.Where(entry => entry.post == LeaderPost.Commander).ToList();
                if (commanders.Count < 2) continue;
                foreach (var posts in commanders.GroupBy(entry => entry.leaderObjectId))
                {
                    if (appointed.Contains(posts.Key) || ship.leader?.objectId == posts.Key) continue;
                    var command = posts.OrderByDescending(entry => entry.GetCommandDepth())
                        .Select(entry => EntityManager.Instance.Get<ShipGroup>(entry.commandObjectId))
                        .FirstOrDefault(group => group != null && commanders.Any(other => other.leaderObjectId != posts.Key &&
                            IsSuperiorCommand(other.commandObjectId, group)));
                    if (command == null) continue;
                    var tail = FindFormationTail(ship, command);
                    if (tail != ship)
                        foreach (var entry in posts) moves.Add((ship, tail, entry));
                }
            }
            foreach (var move in moves)
            {
                move.source.embarkedLeaders.Remove(move.entry);
                move.target.embarkedLeaders.Add(move.entry);
            }
        }

        static bool IsSuperiorCommand(string candidateId, ShipGroup command)
        {
            var visited = new HashSet<string>();
            while (command != null && visited.Add(command.objectId))
            {
                command = EntityManager.Instance.Get<ShipGroup>(command.parentObjectId);
                if (command != null && command.objectId == candidateId) return true;
            }
            return false;
        }

        static ShipLog FindFormationTail(ShipLog head, ShipGroup command)
        {
            var members = command.Walk<ShipLog>().Distinct().ToList();
            var visited = new HashSet<ShipLog> { head };
            var current = head;
            while (true)
            {
                // Relative-position escorts are not part of the line ahead.
                var followers = members.Where(ship => ship != current && ship.controlMode == ControlMode.FollowTarget &&
                    ship.GetControlModeAndTargetInlucdeNonMap().Item2 == current).ToList();
                if (followers.Count == 0) return current;
                // Branching formations and cycles do not identify a unique tail.
                if (followers.Count != 1 || !visited.Add(followers[0])) return head;
                current = followers[0];
            }
        }
    }
}
