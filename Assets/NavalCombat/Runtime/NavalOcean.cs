using NavalCombat.Application;
using NavalCombat.Avalonia.Controls;
using NavalCombatCore;
using UnityEngine;
using UnityEngine.Rendering;

namespace NavalCombat.Unity
{
public sealed partial class NavalWorld
{
    public Transform EnvironmentRoot {get;private set;}
    Transform shipRenderRoot,lineRoot;
    float surfaceClock, waveClock;
    Material wakeMaterial;
    const float WakeLifetime=90;
    readonly Dictionary<ShipLog,WakeTrail> wakes=new();
    readonly struct WakeSample
    {
        public readonly Vector3 Position,Forward;
        public readonly float Time,Strength;
        public WakeSample(Vector3 p,Vector3 f,float t,float strength){Position=p;Forward=f;Time=t;Strength=strength;}
    }
    sealed class WakeTrail
    {
        public DateTime ContactSince;
        public GameObject Object;
        public Mesh Mesh;
        public float LastSampleTime;
        public readonly List<WakeSample> Samples=new();
        public readonly List<Vector3> Vertices=new();
        public readonly List<Vector2> UV=new();
        public readonly List<Color> Colors=new();
        public readonly List<int> Indices=new();
    }
    void SetupWorldHierarchy()
    {
        Transform Group(string name,Transform parent){var g=new GameObject(name);g.transform.SetParent(parent,false);return g.transform;}
        var world=Group("World (runtime)",transform);
        EnvironmentRoot=Group("Environment",world);
        shipRenderRoot=Group("Ships",world);
        var effectsRoot=Group("Effects",world);
        lineRoot=Group("Selection, routes and projectiles (pool)",effectsRoot);
    }
    // One continuous grid, recentered in the vertex shader for each camera.
    // Four-metre cells near the camera, then progressively wider to the horizon.
    internal static Mesh CreateOceanMesh()
    {
        const int half=160, size=2*half+1;
        float Coordinate(int i)
        {
            int n=Math.Abs(i);
            float d=n<=112 ? n*4 : n<=148 ? 448+(n-112)*8 : 736*Mathf.Pow(1.68f,n-148);
            return Math.Sign(i)*d;
        }
        var vertices=new Vector3[size*size];
        var indices=new int[(size-1)*(size-1)*6];
        int cursor=0;
        for(int z=0;z<size;z++)
        for(int x=0;x<size;x++)
        {
            int a=z*size+x;
            vertices[a]=new Vector3(Coordinate(x-half),0,Coordinate(z-half));
            if(x==size-1||z==size-1)continue;
            indices[cursor++]=a;indices[cursor++]=a+size;indices[cursor++]=a+1;
            indices[cursor++]=a+1;indices[cursor++]=a+size;indices[cursor++]=a+size+1;
        }
        var oceanMesh=new Mesh{name="Naval sea",indexFormat=IndexFormat.UInt32,vertices=vertices,triangles=indices};
        oceanMesh.bounds=new Bounds(Vector3.zero,new Vector3(2000000,32,2000000));
        oceanMesh.UploadMeshData(true);
        return oceanMesh;
    }
    void SetupOcean()
    {
        oceanMesh=CreateOceanMesh();
        var sea=Child("Sea",EnvironmentRoot).gameObject;
        sea.AddComponent<MeshFilter>().sharedMesh=oceanMesh;
        var renderer=sea.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=seaMaterial;
        renderer.shadowCastingMode=ShadowCastingMode.Off;
    }
    // Representative crest-to-trough heights, compressed in storms for stationary ship models.
    static readonly float[] WaveHeights={0,.1f,.2f,.6f,1,2,3,3.8f,4.4f,4.8f,5.2f,5.6f,6};
    void SetWaveParameters(Material material)
    {
        SetWaveParameters(material,Session.GameState.scenarioState.seaStateBeaufort,waveClock);
    }
    internal static void SetWaveParameters(Material material,int seaState,float time)
    {
        int level=Math.Clamp(seaState,0,12);
        material.SetFloat("_WaveTime",time);
        material.SetFloat("_SeaState",level);
        material.SetFloat("_WaveHeight",WaveHeights[level]);
    }
    void UpdateOcean()
    {
        if(Session.Phase==BattlePhase.Running)
        {
            surfaceClock+=(float)displayDelta;
            // Keep waves readable at fast-forward speeds. Wake age still follows the simulation.
            waveClock+=visualSeconds*Math.Min(2,(int)Session.Speed);
        }
        SetWaveParameters(seaMaterial);
        if(wakeMaterial!=null)SetWaveParameters(wakeMaterial);
        if(bowMaterial!=null)SetWaveParameters(bowMaterial);
        if(funnelMaterial!=null)SetWaveParameters(funnelMaterial);
    }
    void ResetWakes()
    {
        foreach(var trail in wakes.Values){Destroy(trail.Mesh);Destroy(trail.Object);}wakes.Clear();surfaceClock=waveClock=0;
    }
    void UpdateWakes()
    {
        foreach(var trail in wakes.Values)trail.Object.SetActive(false);
        foreach(var ship in Session.GameState.shipLogsOnMap.Where(Session.CanDisplay))
        {
            if(ship.IsLandBattery())continue;
            float speed=Mathf.Abs((float)ship.speedKnots),strength=Mathf.Clamp01(speed/12);
            if(!wakes.TryGetValue(ship,out var trail))
            {
                if(speed<.3f)continue;
                if(wakeMaterial==null){wakeMaterial=new Material(Resources.Load<Shader>("Naval/Wake"));SetWaveParameters(wakeMaterial);}
                var go=new GameObject($"{ship.GetMemberName()} — wake",typeof(MeshFilter),typeof(MeshRenderer));go.transform.SetParent(GetShipView(ship).Root,false);
                var mesh=new Mesh{name="Ship wake ribbon"};mesh.MarkDynamic();go.GetComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=go.GetComponent<MeshRenderer>();renderer.sharedMaterial=wakeMaterial;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
                wakes[ship]=trail=new WakeTrail{Object=go,Mesh=mesh};
                var p=DisplayPosition(ship);var f=Quaternion.Euler(0,DisplayHeading(ship),0)*Vector3.forward*Mathf.Sign((float)ship.speedKnots);
                // A steady-motion visual wake at scenario entry, replaced by sampled motion as play advances.
                trail.LastSampleTime=surfaceClock;
                if(!Session.IsContact(ship))for(int i=0;i<18;i++)trail.Samples.Add(new(p-f*speed*.514444f*i*5,f,surfaceClock-i*5,strength));
            }
            var since=Session.IsContact(ship)?Session.GameState.ContactSince(Session.PlayerRootGroupId,ship):default;
            if(trail.ContactSince!=since){trail.ContactSince=since;trail.Samples.Clear();}
            var position=DisplayPosition(ship);
            var forward=Quaternion.Euler(0,DisplayHeading(ship),0)*Vector3.forward*((float)ship.speedKnots<0?-1:1);
            if(speed>.3f)
            {
                // Move the head every frame, but keep history at simulation-second intervals.
                var head=new WakeSample(position,forward,surfaceClock,strength);
                if(trail.Samples.Count==0||surfaceClock-trail.LastSampleTime>=1f)
                {
                    trail.Samples.Insert(0,head);
                    trail.LastSampleTime=surfaceClock;
                }
                else trail.Samples[0]=head;
            }
            trail.Samples.RemoveAll(s=>surfaceClock-s.Time>WakeLifetime);
            if(trail.Samples.Count>128)trail.Samples.RemoveRange(128,trail.Samples.Count-128);
            if(trail.Samples.Count<2)continue;
            bool mainVisible=GetChartRepresentation(ship)!=ChartRepresentation.Dot;
            // At close range the stern can fill the frame with the ship centre off-screen.
            mainVisible = mainVisible && (InWakeView(position) ||
                InWakeView(position-forward*(.5f*NavalShipMesh.Dimensions(ship.shipClass).Length*ShipScale(ship))));
            if(!mainVisible&&!NearPreview(position))continue;
            trail.Object.layer=mainVisible?0:PreviewLayer;
            trail.Object.SetActive(true);BuildWakeMesh(trail,ship);
        }
    }
    bool InWakeView(Vector3 position)
    {
        var p=ViewCamera.WorldToViewportPoint(position);
        return p.z>=0&&p.x>=-.25f&&p.x<=1.25f&&p.y>=-.25f&&p.y<=1.25f;
    }
    void BuildWakeMesh(WakeTrail trail,ShipLog ship)
    {
        var (length,beam)=NavalShipMesh.Dimensions(ship.shipClass);float scale=ShipScale(ship),along=0;
        float inverseLength=1/Mathf.Max(1,length*scale);
        trail.Vertices.Clear();trail.UV.Clear();trail.Colors.Clear();trail.Indices.Clear();
        bool Nearby(Camera c)=>c!=null && c.enabled && !c.orthographic &&
            (c.transform.position-trail.Samples[0].Position).sqrMagnitude<2200f*2200f;
        // Even low swells can cross a wide, unsplit wake ribbon between its vertices.
        bool subdivide=Session.GameState.scenarioState.seaStateBeaufort>0 && (Nearby(ViewCamera)||Nearby(previewCamera));
        int columns=subdivide?Math.Clamp(Mathf.CeilToInt((beam+60)*scale/6),2,24):1;
        Vector3 lastCenter=default,lastSpan=default;
        float lastFade=0;
        for(int i=0;i<trail.Samples.Count;i++)
        {
            var sample=trail.Samples[i];float age=Mathf.Max(0,surfaceClock-sample.Time);
            var center=sample.Position-sample.Forward*length*.46f*scale+Vector3.up*.35f;
            var tangent=i+1<trail.Samples.Count?(sample.Position-trail.Samples[i+1].Position).normalized:sample.Forward;
            if(tangent.sqrMagnitude<.1f)tangent=sample.Forward;
            var side=new Vector3(tangent.z,0,-tangent.x);
            float width=(beam*.45f+age*.4f)*scale;
            float fade=Mathf.Pow(1-Mathf.Clamp01(age/WakeLifetime),1.6f)*sample.Strength*.8f;
            if(i==trail.Samples.Count-1)fade=0;
            float step=i==0?0:Vector3.Distance(lastCenter,center);
            int rows=subdivide?Math.Clamp(Mathf.CeilToInt(step/5),1,16):1;
            for(int row=1;row<=rows;row++)
            {
                float t=row/(float)rows;
                var mid=Vector3.Lerp(lastCenter,center,t);
                var span=Vector3.Lerp(lastSpan,side*width,t);
                for(int col=0;col<=columns;col++)
                {
                    float u=col/(float)columns;
                    int b=trail.Vertices.Count,a=b-columns-1;
                    trail.Vertices.Add(mid+span*(2*u-1));
                    trail.UV.Add(new(u,(along+t*step)*inverseLength));
                    trail.Colors.Add(new(1,1,1,Mathf.Lerp(lastFade,fade,t)));
                    if(i==0||col==columns)continue;
                    trail.Indices.Add(a);trail.Indices.Add(b);trail.Indices.Add(a+1);
                    trail.Indices.Add(a+1);trail.Indices.Add(b);trail.Indices.Add(b+1);
                }
            }
            along+=step;lastCenter=center;lastSpan=side*width;lastFade=fade;
        }
        trail.Mesh.Clear();trail.Mesh.SetVertices(trail.Vertices);trail.Mesh.SetUVs(0,trail.UV);trail.Mesh.SetColors(trail.Colors);trail.Mesh.SetTriangles(trail.Indices,0);trail.Mesh.RecalculateBounds();
        var bounds=trail.Mesh.bounds;bounds.Expand(Vector3.up*10);trail.Mesh.bounds=bounds;
    }
}
}
