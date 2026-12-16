using NavalCombatCore;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NavalCombat.Unity
{
public sealed partial class NavalWorld
{
    Material skyMaterial;
    static readonly int SunDirectionId=Shader.PropertyToID("_NavalSunDirection");
    static readonly int SunColorId=Shader.PropertyToID("_NavalSunColor");
    static readonly int AmbientId=Shader.PropertyToID("_NavalAmbient");
    static readonly int DaylightId=Shader.PropertyToID("_NavalDaylight");
    static readonly int MoonDirectionId=Shader.PropertyToID("_NavalMoonDirection");
    static readonly int MoonColorId=Shader.PropertyToID("_NavalMoonColor");
    static readonly int MoonDiskId=Shader.PropertyToID("_NavalMoonDisk");
    static readonly int FogRangeId=Shader.PropertyToID("_NavalFogRange");
    // Visual contrast falloff in metres, independent of the contact rules.
    static float FogRange(VisibilityDescription visibility)=>visibility switch
    {
        VisibilityDescription.DenseFog=>450,
        VisibilityDescription.LightFog=>950,
        VisibilityDescription.ThinFog=>1900,
        VisibilityDescription.Haze=>3900,
        VisibilityDescription.LightHaze=>8500,
        VisibilityDescription.Clear=>18000,
        VisibilityDescription.VeryClear1=>30000,
        VisibilityDescription.VeryClear2=>46000,
        _=>72000
    };
    UniversalRenderPipelineAsset activeHdrOverride;
    HDRColorBufferPrecision previousHdrPrecision;

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering+=ApplySunlight;
        RenderPipelineManager.endCameraRendering+=EndCameraRendering;
    }
    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering-=ApplySunlight;
        RenderPipelineManager.endCameraRendering-=EndCameraRendering;
        RestoreHdrPrecision();
    }
    void EndCameraRendering(ScriptableRenderContext context,Camera camera)
    {
        if(camera==ViewCamera)RestoreHdrPrecision();
    }
    void RestoreHdrPrecision()
    {
        if(!activeHdrOverride)return;
        activeHdrOverride.hdrColorBufferPrecision=previousHdrPrecision;
        activeHdrOverride=null;
    }
    void SetupSky(Camera camera)
    {
        if(skyMaterial==null)skyMaterial=new Material(Resources.Load<Shader>("Naval/Sky")){name="Scenario sky"};
        camera.clearFlags=CameraClearFlags.Skybox;
        camera.gameObject.AddComponent<Skybox>().material=skyMaterial;
    }
    public SunState SunAtCamera(Camera camera)=>Session.GameState.scenarioState.GetSunPosition(Unproject(camera.transform.position));
    public static Vector3 SunDirection(SunState sun)=>SkyDirection(sun.azimuthDeg,sun.altitudeDeg);
    static Vector3 SkyDirection(double azimuthDeg,double altitudeDeg)
    {
        float azimuth=(float)azimuthDeg*Mathf.Deg2Rad,altitude=(float)altitudeDeg*Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(azimuth)*Mathf.Cos(altitude),Mathf.Sin(altitude),Mathf.Cos(azimuth)*Mathf.Cos(altitude));
    }
    void ApplySunlight(ScriptableRenderContext context,Camera camera)
    {
        if(Session?.GameState==null||skyMaterial==null||(camera!=ViewCamera&&camera!=previewCamera))return;
        // URP reads this setting after beginCameraRendering. Packed HDR loses
        // blue precision when many faint smoke samples blend over the same sky pixels.
        if(camera==ViewCamera && !camera.targetTexture && camera.allowHDR &&
           GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline &&
           pipeline.supportsHDR && pipeline.hdrColorBufferPrecision!=HDRColorBufferPrecision._64Bits)
        {
            previousHdrPrecision=pipeline.hdrColorBufferPrecision;
            activeHdrOverride=pipeline;
            pipeline.hdrColorBufferPrecision=HDRColorBufferPrecision._64Bits;
        }
        var scenario=Session.GameState.scenarioState;
        var location=Unproject(camera.transform.position);
        var sun=scenario.GetSunPosition(location);
        var direction=SunDirection(sun);
        float altitude=(float)sun.altitudeDeg;
        float day=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-8,8,altitude));
        float direct=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.83f,5,altitude));
        var sunlight=Color.Lerp(new Color(1,.27f,.065f),new Color(1,.96f,.86f),Mathf.InverseLerp(0,25,altitude))*direct;
        var ambient=Color.Lerp(new Color(.006f,.009f,.018f),new Color(.24f,.29f,.36f),day);
        var moon=scenario.GetMoonState(location);
        var moonDirection=SkyDirection(moon.AzimuthDeg,moon.AltitudeDeg);
        bool showMoon=scenario.Moonlight!=MoonlightMode.Moonless;
        float moonStrength=showMoon ? (float)moon.Strength*(1-day) : 0;
        var moonColor=new Color(.085f,.105f,.135f)*moonStrength;
        // An authored moonlit night retains some diffuse light even before astronomical moonrise.
        float diffuse=scenario.Moonlight==MoonlightMode.Moonlit ? Mathf.Max(.15f*(1-day),moonStrength) : moonStrength;
        ambient+=new Color(.011f,.014f,.019f)*diffuse;
        float disk=showMoon && moon.AltitudeDeg>0 ? (float)moon.Transmission*Mathf.Lerp(1,.18f,day) : 0;
        var moonDisk=new Vector4((float)moon.LitFraction,disk,0,0);

        void Apply(Material material)
        {
            if(material==null)return;
            SetSun(material,direction,sunlight,ambient,day,scenario.visibility);
            material.SetVector(MoonDirectionId,moonDirection);
            material.SetColor(MoonColorId,moonColor);
            material.SetVector(MoonDiskId,moonDisk);
        }
        Apply(skyMaterial);Apply(shipMaterial);Apply(seaMaterial);
        Apply(wakeMaterial);Apply(bowMaterial);Apply(particleMaterial);Apply(funnelMaterial);
    }
    internal static void SetSun(Material material,Vector3 direction,Color sun,Color ambient,float day,VisibilityDescription visibility)
    {
        material.SetFloat(FogRangeId,FogRange(visibility));
        material.SetVector(SunDirectionId,direction);material.SetColor(SunColorId,sun);
        material.SetColor(AmbientId,ambient);material.SetFloat(DaylightId,day);
    }
}
}
