using NavalCombat.Application;
using NavalCombatCore;

namespace NavalCombat.Tests;

public sealed class BattleConclusionTests
{
    [Fact]
    public void RecoverableDamageCannotMaskPermanentMachineryLoss()
    {
        var session = ScenarioFixture.LoadSession();
        var ship = session.RootGroups.First().Walk<ShipLog>().First(s => s.IsOnMap());
        ship.speedKnots = 0;
        Assert.Equal(BattleMobility.Mobile, ship.GetBattleMobility());

        var pump = new FeedwaterPumpDamaged { hasLoseAllPropulsion = true };
        ship.subStates.Add(pump);
        Assert.Equal(BattleMobility.Recoverable, ship.GetBattleMobility());
        Assert.True(ship.CountsAsOperationalFleetMember());

        ship.dynamicStatus.propulsionShaftHits = ship.shipClass.speedKnotsPropulsionShaftLevels.Count;
        Assert.Equal(BattleMobility.Immobile, ship.GetBattleMobility());
        Assert.False(ship.CountsAsOperationalFleetMember());
    }

    [Fact]
    public void MobilityDecisionPausesOncePerFleetSituation()
    {
        var session = ScenarioFixture.LoadSession();
        var other = session.RootGroups.Last().Walk<ShipLog>().Where(s => s.IsOnMap()).ToList();
        session.StartBattle(session.RootGroups.First().objectId);
        foreach (var ship in other)
            ship.subStates.Add(new DynamicModifier { lifeCycle = StateLifeCycle.GivenTime, givenTimeSeconds = 600, maxSpeedUpperLimit = 0 });
        session.DelegateToAi();
        var command = session.RootGroups.First();
        Assert.Equal(SimulationSpeed.Accelerated, session.Speed);
        Assert.All(command.Walk<IShipGroupMember>(), member => {
            Assert.Equal(AutomaticType.Automatic, member.doctrine.GetManeuverAutomaticType());
            Assert.Equal(AutomaticType.Automatic, member.doctrine.GetFireAutomaticType());
            Assert.Equal(AutomaticType.Automatic, member.doctrine.GetSearchlightAutomaticType());
        });
        session.AdvanceWallClock(1d / 480);
        Assert.False(session.AwaitingMobilityDecision);

        foreach (var ship in other) ship.dynamicStatus.maxSpeedKnotsOffset = -1000;
        var before = session.GameState.scenarioState.dateTime;
        session.AdvanceWallClock(1);
        Assert.Equal(before.AddSeconds(1), session.GameState.scenarioState.dateTime);
        Assert.True(session.AwaitingMobilityDecision);
        Assert.Equal(SimulationSpeed.Paused, session.Speed);
        session.ResolveMobilityDecision(false);
        Assert.Equal(SimulationSpeed.Accelerated, session.Speed);
        session.AdvanceWallClock(1d / 480);
        Assert.False(session.AwaitingMobilityDecision);
        Assert.Equal(BattlePhase.Running, session.Phase);

        foreach (var ship in command.Walk<ShipLog>()) ship.dynamicStatus.maxSpeedKnotsOffset = -1000;
        session.AdvanceWallClock(1d / 480);
        Assert.True(session.AwaitingMobilityDecision);
        session.ResolveMobilityDecision(true);
        Assert.Equal(BattleEndCause.FleetMobility, session.EndCause);
        Assert.Equal(BattlePhase.Ended, session.Phase);
    }

    [Theory]
    [InlineData(false, true, false, 0.29, false)]
    [InlineData(true, false, false, 0.29, false)]
    [InlineData(true, true, true, 0.29, false)]
    [InlineData(true, true, false, 0.30, false)]
    [InlineData(true, true, false, 0.29, true)]
    public void TacticalSettlementUsesNearbyArmedShipsBeforeScoring(bool enabled, bool armedEnemy,
        bool armedEscort, double enemyLongitude, bool sunk)
    {
        var session = ScenarioFixture.LoadSession();
        var allies = session.RootGroups.First().Walk<ShipLog>().Where(s => s.IsOnMap()).ToList();
        var victim = allies[0];
        var escort = allies.First(s => s.shipClass != victim.shipClass);
        var enemy = session.RootGroups.Last().Walk<ShipLog>().First(s => s.IsOnMap());
        session.StartBattle(session.RootGroups.First().objectId);
        foreach (var ship in session.GameState.shipLogs.Where(s => s != victim && s != escort && s != enemy))
            ship.mapState = MapState.NotDeployed;
        void Disarm(ShipLog ship)
        {
            ship.shipClass.batteryRecords.Clear();
            ship.shipClass.rapidFireBatteryRecords.Clear();
            ship.shipClass.torpedoSector.mountLocationRecords.Clear();
        }
        victim.position = new LatLon(0, 0);
        victim.dynamicStatus.maxSpeedKnotsOffset = -1000;
        Disarm(victim);
        escort.position = victim.position.Clone();
        if (!armedEscort) Disarm(escort);
        enemy.position = new LatLon(0, enemyLongitude);
        if (!armedEnemy) Disarm(enemy);
        session.GameState.scenarioState.resolveImmobileShips = enabled;

        Assert.True(session.ConcludeBattle("Test"));
        Assert.True(session.ConcludeBattle("Test"));
        Assert.Equal(sunk, victim.mapState == MapState.Destroyed);
        Assert.Equal(sunk ? 1 : 0, session.ImmobileShipLosses.Count);
        Assert.Equal(sunk, session.Victory.sideVictoryStatuses.First(s => s.sideObjectId == session.PlayerRootGroupId)
            .shipDetailItems.Single(s => s.name == victim.GetMemberName()).isSunk);
    }
}
