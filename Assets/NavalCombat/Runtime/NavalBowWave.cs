using NavalCombat.Avalonia.Controls;
using NavalCombatCore;
using UnityEngine;
using UnityEngine.Rendering;

namespace NavalCombat.Unity
{
public sealed partial class NavalWorld
{
    Material bowMaterial;
    readonly Dictionary<ShipLayoutMesh.Model,Mesh> bowMeshes=new();
    MaterialPropertyBlock bowProperties;

    void BuildBowWave(ShipView view)
    {
        if(bowMaterial==null)
        {
            bowMaterial=new Material(Resources.Load<Shader>("Naval/BowWave"));
            SetWaveParameters(bowMaterial);
            bowProperties=new MaterialPropertyBlock();
        }
        if(!bowMeshes.TryGetValue(view.Geometry,out var mesh))
            bowMeshes.Add(view.Geometry,mesh=CreateBowMesh(view.Geometry));
        var wave=Child("Hull waves",view.Model).gameObject;
        wave.AddComponent<MeshFilter>().sharedMesh=mesh;
        view.BowWave=wave.AddComponent<MeshRenderer>();
        view.BowWave.sharedMaterial=bowMaterial;
        view.BowWave.shadowCastingMode=ShadowCastingMode.Off;
        view.BowWave.receiveShadows=false;
        view.BowSpeed=-1;
    }

    void UpdateBowWave(ShipView view,ShipLog ship,bool destroyed,float speed)
    {
        if(view.BowWave==null)return;
        view.BowWave.enabled=!destroyed&&speed>.35f;
        if(!view.BowWave.enabled||view.BowSpeed==speed)return;
        view.BowSpeed=speed;
        bowProperties.SetFloat("_BowSpeed",speed);
        bowProperties.SetFloat("_BowPhase",ship.GetHashCode()%997);
        view.BowWave.SetPropertyBlock(bowProperties);
    }

    // A pair of strips meeting at the stem and stern. The inner edges tuck
    // under the shell. Slopes let the shader follow the changing waterline in swells.
    static Mesh CreateBowMesh(ShipLayoutMesh.Model model)
    {
        var hull=model.Layout.Hull;
        int stem=0;
        for(int i=1;i<hull.Count;i++)if(hull[i].Y>hull[stem].Y)stem=i;
        float beam=2*Enumerable.Range(0,hull.Count).Max(i=>Mathf.Abs(model.HullAtHeight(i,0).X));
        float spread=Mathf.Clamp(beam*.22f,1.35f,5.5f);
        var vertices=new List<Vector3>();
        var uv=new List<Vector3>();
        var slopes=new List<Vector4>();
        var indices=new List<int>();
        const int rows=96,columns=12;
        foreach(int side in new[]{-1,1})
        {
            int a=stem;
            for(int row=0;row<=rows;row++)
            {
                // Concentrate rows at the curved ends. The hull polygon starts
                // at the stern, so the starboard strip wraps back to station zero.
                float t=Mathf.SmoothStep(0,1,row/(float)rows);
                double station=hull[stem].Y*(1.0-t)+hull[0].Y*t;
                int b=(a+side)%hull.Count;
                while(b!=0&&hull[b].Y>station)
                {
                    a=b;
                    b=(a+side)%hull.Count;
                }
                float f=(float)((hull[a].Y-station)/(hull[a].Y-hull[b].Y));
                Vector2 Sample(float height)
                {
                    var p=System.Numerics.Vector3.Lerp(model.HullAtHeight(a,height),model.HullAtHeight(b,height),f);
                    return new(p.X,p.Y);
                }
                var edge=Sample(0);
                var up=(Sample(2)-edge)*.5f;
                var down=(Sample(-2)-edge)*.5f;
                float angle=Mathf.PI*.5f*(1-Mathf.Exp(-t*98)+Mathf.Exp(-(1-t)*44));
                var outward=new Vector2(side*Mathf.Sin(angle),Mathf.Cos(angle));
                float width=spread*(.62f+Mathf.Min(1.15f,3.37f*t));
                for(int col=0;col<=columns;col++)
                {
                    float u=-.5f+1.5f*col/columns;
                    var p=edge+outward*(u*width);
                    int j=vertices.Count,k=j-columns-1;
                    vertices.Add(new(side*Mathf.Max(0,side*p.x),0,p.y));
                    uv.Add(new(t,u,spread));
                    slopes.Add(new(up.x,up.y,down.x,down.y));
                    if(row==0||col==0)continue;
                    indices.Add(k-1);indices.Add(k);indices.Add(j);
                    indices.Add(k-1);indices.Add(j);indices.Add(j-1);
                }
            }
        }
        var mesh=new Mesh{name="Hull waves"};
        mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetUVs(1,slopes);mesh.SetTriangles(indices,0);
        var bounds=mesh.bounds;bounds.Expand(new Vector3(10,24,14));mesh.bounds=bounds;
        mesh.UploadMeshData(true);
        return mesh;
    }
}
}
