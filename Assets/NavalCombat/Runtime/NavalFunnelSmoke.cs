using NavalCombat.Avalonia.Controls;
using NavalCombatCore;
using UnityEngine;
using UnityEngine.Rendering;

namespace NavalCombat.Unity;

public sealed partial class NavalWorld
{
    const float TailLifetime=48;
    const int SamplesPerFunnel=40;
    readonly Dictionary<ShipLayoutMesh.Model,Mesh> funnelMeshes=new();
    Material funnelMaterial;
    MaterialPropertyBlock funnelProperties;

    void BuildFunnelSmoke(ShipView view)
    {
        var model=view.Geometry;
        if(model.FunnelOutlets.Count==0)return;
        if(!funnelMaterial)
        {
            funnelMaterial=new Material(Resources.Load<Shader>("Naval/FunnelSmoke"));
            funnelMaterial.SetTexture("_FunnelNoise",Resources.Load<Texture2D>("Naval/FunnelNoise"));
            funnelMaterial.SetFloat("_TailLifetime",TailLifetime);
            funnelMaterial.SetFloat("_SampleSeconds",TailLifetime/SamplesPerFunnel);
            SetWaveParameters(funnelMaterial);
            funnelProperties=new MaterialPropertyBlock();
        }
        if(!funnelMeshes.TryGetValue(model,out var mesh))
            funnelMeshes.Add(model,mesh=CreateFunnelMesh(model));
        var go=Child("Funnel smoke",view.Model).gameObject;
        go.AddComponent<MeshFilter>().sharedMesh=mesh;
        view.FunnelSmoke=go.AddComponent<MeshRenderer>();
        view.FunnelSmoke.sharedMaterial=funnelMaterial;
        view.FunnelSmoke.shadowCastingMode=ShadowCastingMode.Off;
        view.FunnelSmoke.receiveShadows=false;
        view.SmokeSpeed=float.NaN;
    }

    void UpdateFunnelSmoke(ShipView view,ShipLog ship,bool destroyed,float speed)
    {
        if(!view.FunnelSmoke)return;
        view.FunnelSmoke.enabled=!destroyed && ship.operationalState==ShipOperationalState.Operational;
        int seaState=Mathf.Clamp(Session.GameState.scenarioState.seaStateBeaufort,0,12);
        // Only fresh exhaust responds to additional steam demand. Use the order
        // received by the boiler room, which can lag behind the bridge.
        float demand=Mathf.Clamp01((Mathf.Abs((float)ship.desiredSpeedKnotsForBoilerRoom)-Mathf.Abs(speed))*.25f);
        if(!view.FunnelSmoke.enabled || (speed==view.SmokeSpeed && seaState==view.SmokeSeaState && demand==view.SmokeDemand))return;
        view.SmokeSpeed=speed;
        view.SmokeSeaState=seaState;
        view.SmokeDemand=demand;
        funnelProperties.SetFloat("_ShipSpeed",speed);
        funnelProperties.SetFloat("_SteamDemand",demand);
        funnelProperties.SetFloat("_SmokePhase",(ship.GetHashCode() & 1023)/1024f);
        view.FunnelSmoke.SetPropertyBlock(funnelProperties);

        // Local -Z is aft. Wind can blow across the hull from either side.
        var bounds=funnelMeshes[view.Geometry].bounds;
        float aft=-Mathf.Clamp(speed,-30,30)*.5144f*TailLifetime;
        float spread=seaState*.65f*TailLifetime+80; // wind displacement plus stretched puffs and eddies
        bounds.center+=new Vector3(0,30,aft*.5f);
        bounds.Expand(new Vector3(2*spread,200,Mathf.Abs(aft)+2*spread));
        view.FunnelSmoke.localBounds=bounds;
    }

    // One draw for all funnels on a ship. The shader expands and advects each puff
    // from its outlet, so pausing and fast-forwarding require no particle catch-up.
    static Mesh CreateFunnelMesh(ShipLayoutMesh.Model model)
    {
        Vector2[] corners={new(-1,-1),new(1,-1),new(1,1),new(-1,1)};
        var vertices=new List<Vector3>();
        var data=new List<Vector4>();
        var indices=new List<int>();
        foreach(var (center,radius) in model.FunnelOutlets)
        {
            var outlet=new Vector3(center.X,center.Z,center.Y);
            float outletRadius=Mathf.Clamp(radius,.18f,4);
            for(int i=SamplesPerFunnel-1;i>=0;i--)
            {
                float u=(i+.5f)/SamplesPerFunnel;
                int start=vertices.Count;
                foreach(var corner in corners)
                {
                    vertices.Add(outlet);
                    data.Add(new Vector4(corner.x,corner.y,u,outletRadius));
                }
                indices.Add(start);indices.Add(start+1);indices.Add(start+2);
                indices.Add(start);indices.Add(start+2);indices.Add(start+3);
            }
        }
        var mesh=new Mesh{name="Funnel smoke billboards"};
        if(vertices.Count>65535)mesh.indexFormat=IndexFormat.UInt32;
        mesh.SetVertices(vertices);mesh.SetUVs(0,data);mesh.SetTriangles(indices,0);
        mesh.UploadMeshData(true);
        return mesh;
    }
}
