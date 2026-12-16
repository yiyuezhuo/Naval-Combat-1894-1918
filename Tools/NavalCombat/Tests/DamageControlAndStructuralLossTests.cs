using NavalCombatCore;

namespace NavalCombat.Tests;

public sealed class DamageControlAndStructuralLossTests
{
    [Fact]
    public void AllocationEvaluatesEachCandidateOnceAndGivesTheWorstFiresPriority()
    {
        var ship = ScenarioFixture.LoadSession().GameState.shipLogs.First();
        ship.shipClass.damageControlRatingUnmodified = 2;
        ship.damageControlRatingHits = 0;
        ship.crewDamageControlFactor = 1;
        var fires = Enumerable.Range(1, 64).Select(i => new CountingFire
        {
            lifeCycle = StateLifeCycle.ShipboardFire, severity = i
        }).ToList();
        foreach (var fire in fires) fire.BeginAt(ship);
        var damage = new SubState { lifeCycle = StateLifeCycle.SeverityBased, severity = 1 };
        damage.BeginAt(ship);

        ship.DamageControlAssetAllocation();

        Assert.All(fires, fire => Assert.Equal(1, fire.PriorityCalls));
        Assert.Equal(new[] { 63d, 64d }, fires.Where(f => f.damageControlApplied).Select(f => f.severity));
        Assert.False(damage.damageControlApplied);
        new DamageControlModifier { isFightingFireBlocked = true }.BeginAt(ship);
        ship.DamageControlAssetAllocation();
        Assert.All(fires, fire => Assert.Equal(1, fire.PriorityCalls));
        Assert.True(damage.damageControlApplied);
    }

    sealed class CountingFire : ShipboardFireState
    {
        public int PriorityCalls;
        public override double GetDamageControlPriorityCoef() { PriorityCalls++; return 1; }
    }

    [Theory]
    [InlineData(true, 999.99, false)]
    [InlineData(true, 1000, false)]
    [InlineData(true, 1000.01, true)]
    [InlineData(false, 1000.01, false)]
    public void StructuralLossUsesStrictThresholdAndBattleSetting(bool enabled, double damage, bool sunk)
    {
        var game = ScenarioFixture.LoadSession().GameState;
        Assert.True(game.scenarioState.sinkOnStructuralDamage);
        game.scenarioState.sinkOnStructuralDamage = enabled;
        var ship = game.shipLogs.First();
        ship.shipClass.damagePoint = 100;
        ship.mapState = MapState.Deployed;
        ship.damagePoint = damage;
        ship.StepDamageResolution(1);
        Assert.Equal(sunk, ship.mapState == MapState.Destroyed);
        Assert.Equal(sunk ? 1 : 0, ship.logs.OfType<ShipLogStringLog>()
            .Count(l => l.description.Contains("structural damage")));
    }

    [Fact]
    public void FireDamageCrossingTheThresholdSinksInTheSameStep()
    {
        var game = ScenarioFixture.LoadSession().GameState;
        var ship = game.shipLogs.First();
        ship.mapState = MapState.Deployed;
        ship.shipClass.damagePoint = 100;
        ship.damagePoint = 1000;
        ship.subStates.Add(new DamageDuringStep());
        ship.StepDamageResolution(1);
        Assert.Equal(MapState.Destroyed, ship.mapState);
        Assert.Equal(1001d, ship.damagePoint);
        Assert.Equal(0d, ship.pendingDamagePoint);
        Assert.Contains(ship.logs.OfType<ShipLogStringLog>(), l => l.description.Contains("structural damage"));
    }

    sealed class DamageDuringStep : SubState
    {
        public override void DoStep(ISubject subject, double deltaSeconds) => ((ShipLog)subject).AddDamagePoint(1);
    }
}
