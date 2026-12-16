using CoreUtils;
using NavalCombat.Application;
using NavalCombatCore;
using UnityEngine;

namespace NavalCombat.Unity
{
public sealed partial class NavalWorld
{
    // Presentation only. Orders, contact checks and saves always use the model.
    readonly Dictionary<ShipLog,(Vector3 position,float heading,float speed)> previousShips=new();
    readonly List<(LaunchedTorpedo torpedo,Vector3 position,float heading,double traveled)> previousTorpedoes=new();
    readonly Queue<TorpedoLaunchedEvent> queuedLaunches=new();
    readonly List<TorpedoLaunchedEvent> dueLaunches=new();
    internal event Action<IReadOnlyList<TorpedoLaunchedEvent>,SimulationSpeed> TorpedoesPresented;
    readonly Queue<GunneryShotResolvedEvent> queuedShots=new();
    readonly List<GunneryShotResolvedEvent> dueShots=new();
    internal event Action<IReadOnlyList<GunneryShotResolvedEvent>,SimulationSpeed> ShotsPresented;
    DateTime previousStep,displayTime;
    float motionFraction=1;
    double displayDelta;
    float visualSeconds;

    void DetachMotion()
    {
        if(Session==null)return;
        Session.BeforeLastStep-=CapturePositions;
        Session.TorpedoesLaunched-=QueueLaunches;
    }
    void AttachMotion(BattleSession session)
    {
        DetachMotion();
        previousShips.Clear();queuedShots.Clear();dueShots.Clear();
        previousTorpedoes.Clear();queuedLaunches.Clear();dueLaunches.Clear();
        previousStep=default;motionFraction=1;
        displayTime=session.GameState.scenarioState.dateTime;
        session.BeforeLastStep+=CapturePositions;
        session.TorpedoesLaunched+=QueueLaunches;
    }
    void CapturePositions()
    {
        previousStep=Session.GameState.scenarioState.dateTime;
        previousShips.Clear();
        foreach(var ship in Session.GameState.shipLogsOnMap)
            if(Session.CanDisplay(ship))
                previousShips[ship]=(Project(ship.position.LatDeg,ship.position.LonDeg),(float)ship.headingDeg,(float)ship.speedKnots);
        previousTorpedoes.Clear();
        foreach(var torpedo in Session.GameState.launchedTorpedosOnMap)
            previousTorpedoes.Add((torpedo,Project(torpedo.position.LatDeg,torpedo.position.LonDeg),
                (float)torpedo.headingDeg,torpedo.movedDistanceYards));
    }
    internal Vector3 DisplayPosition(ShipLog ship)
    {
        var current=Project(ship.position.LatDeg,ship.position.LonDeg);
        return motionFraction<1 && previousShips.TryGetValue(ship,out var before)
            ? Vector3.Lerp(before.position,current,motionFraction) : current;
    }
    internal float DisplayHeading(ShipLog ship)
    {
        float current=(float)ship.headingDeg;
        return motionFraction<1 && previousShips.TryGetValue(ship,out var before)
            ? Mathf.LerpAngle(before.heading,current,motionFraction) : current;
    }
    internal void QueueShots(IReadOnlyList<GunneryShotResolvedEvent> shots)
    {
        foreach(var shot in shots)queuedShots.Enqueue(shot);
    }
    void QueueLaunches(IReadOnlyList<TorpedoLaunchedEvent> launches,SimulationSpeed speed)
    {
        foreach(var launch in launches)queuedLaunches.Enqueue(launch);
    }
    void DrawTorpedoes(float lineWidth)
    {
        // Membership at the start of the interval delays both appearance and removal
        // until the display clock reaches the tick where the change was resolved.
        if(displayTime<Session.GameState.scenarioState.dateTime)
        {
            foreach(var (torpedo,start,heading,traveled) in previousTorpedoes)
            {
                if(Session.HasPlayerFog&&!Session.IsPlayerSideMember(torpedo.GetShooter()))continue;
                var end=Project(torpedo.position.LatDeg,torpedo.position.LonDeg);
                // A blocked final step records distance but leaves the position unchanged.
                // Approximate only that last visual segment. The model is never modified.
                if(torpedo.mapState!=MapState.Deployed&&end==start)
                    end+=Quaternion.Euler(0,heading,0)*Vector3.forward*(float)((torpedo.movedDistanceYards-traveled)*.9144);
                DrawTorpedo(Vector3.Lerp(start,end,motionFraction),
                    Mathf.LerpAngle(heading,(float)torpedo.headingDeg,motionFraction),lineWidth);
            }
            return;
        }
        foreach(var torpedo in Session.GameState.launchedTorpedosOnMap)
        {
            if(Session.HasPlayerFog&&!Session.IsPlayerSideMember(torpedo.GetShooter()))continue;
            DrawTorpedo(Project(torpedo.position.LatDeg,torpedo.position.LonDeg),(float)torpedo.headingDeg,lineWidth);
        }
    }
    void DrawTorpedo(Vector3 position,float heading,float lineWidth)
    {
        var p=position+Vector3.up*2;
        var direction=Quaternion.Euler(0,heading,0)*Vector3.forward;
        Line(p,p-direction*Mathf.Max(30,distance*.004f),new Color(.6f,.9f,.9f),Mathf.Max(1,lineWidth*.7f));
    }
    void AdvancePresentation()
    {
        var now=Session.GameState.scenarioState.dateTime;
        double fraction=now.Ticks-previousStep.Ticks==TimeSpan.TicksPerSecond ? Session.StepFraction : 1;
        motionFraction=(float)fraction;
        var next=now.AddTicks(-(long)((1-fraction)*TimeSpan.TicksPerSecond));
        displayDelta=Math.Max(0,(next-displayTime).TotalSeconds);
        displayTime=next;
        var speed=Session.Speed==SimulationSpeed.Paused
            ? Session.LastNonPausedSpeed??SimulationSpeed.Realtime : Session.Speed;
        visualSeconds=(float)(displayDelta/Math.Max(1,(int)speed));
        Gunfire.AdvanceSimulation(displayDelta,speed);
        dueLaunches.Clear();
        while(queuedLaunches.Count>0&&queuedLaunches.Peek().LaunchTime<=displayTime)
        {
            var launch=queuedLaunches.Dequeue();
            if(!Session.HasPlayerFog||Session.CanDisplay(EntityManager.Instance.Get<ShipLog>(launch.ShooterId)))
                dueLaunches.Add(launch);
        }
        if(dueLaunches.Count>0)TorpedoesPresented?.Invoke(dueLaunches,speed);
        dueShots.Clear();
        while(queuedShots.Count>0 && queuedShots.Peek().ResolutionTime<=displayTime)
        {
            var shot=queuedShots.Dequeue();
            if(Session.CanPresentShot(shot))dueShots.Add(shot);
        }
        if(dueShots.Count==0)return;
        Gunfire.Enqueue(dueShots,speed);
        ShotsPresented?.Invoke(dueShots,speed);
    }
}
}
