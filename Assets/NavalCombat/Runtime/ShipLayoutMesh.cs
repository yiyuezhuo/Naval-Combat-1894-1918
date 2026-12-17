using System.Numerics;
using System.Runtime.CompilerServices;
using CoreUtils;
using NavalCombat.Application;
using NavalCombat.Unity;
using NavalCombatCore;
using NavalCombat.Avalonia.Services;

namespace NavalCombat.Avalonia.Controls;

/// <summary>Physical mesh generation independent of 2D glyph sizing.</summary>
internal static class ShipLayoutMesh
{
    static readonly ConditionalWeakTable<ShipClass, Dictionary<(ShipPaintScheme Scheme,bool Early),Model>> models = new();
    // Linear vertex colours shared by the shipyard, Campaign inspection and battlefield.
    readonly struct Paint(Vector3 hull, Vector3 upper, Vector3 funnel, float cap, Vector3 spar, Vector3? trim=null)
    {
        public readonly Vector3 Hull=hull, Upper=upper, Funnel=funnel, Spar=spar;
        public readonly Vector3? Trim=trim;
        public readonly float Cap=cap;
        public static Paint For(ShipPaintScheme scheme)
        {
            Vector3 warGrey=new(.21f,.25f,.27f), neutralGrey=new(.28f,.295f,.31f);
            Vector3 japanBlack=new(.051f,.056f,.06f), russianBlack=new(.045f,.052f,.06f);
            Vector3 buff=new(.58f,.37f,.14f);
            return scheme switch
            {
                ShipPaintScheme.JapaneseWarGrey=>new(new(.175f,.209f,.228f),new(.225f,.262f,.28f),warGrey,.055f,warGrey),
                ShipPaintScheme.JapaneseHome1902=>new(new(.052f,.061f,.067f),new(.57f,.585f,.58f),japanBlack,.055f,japanBlack),
                ShipPaintScheme.RussianBlackYellow=>new(russianBlack,new(.072f,.081f,.087f),new(.85f,.52f,.064f),.25f,russianBlack),
                ShipPaintScheme.BritishHomeBuff=>new(new(.055f,.062f,.067f),new(.68f,.66f,.605f),buff,.09f,buff),
                _=>new(new(.21f,.222f,.23f),new(.315f,.33f,.34f),neutralGrey,.06f,neutralGrey)
            };
        }

        // Display-only interpretations of period liveries, including for later ships
        // that never wore them. Never write these back to a scenario or campaign.
        public static Paint Peacetime(ShipClass ship)
        {
            Vector3 black=new(.027f,.036f,.048f), ivory=new(.82f,.79f,.69f);
            Vector3 white=new(.74f,.78f,.80f), buff=new(.89f,.55f,.15f);
            Vector3 ochre=new(.57f,.30f,.071f), yellow=new(.94f,.56f,.07f);
            if(ship.type is ShipType.Transport or ShipType.Repair or ShipType.ArmedMerchantCruiser)
                return new(black,ivory,new(.55f,.10f,.047f),.24f,ochre,ivory);
            if(ship.type is ShipType.Destroyer or ShipType.TorpedoBoat)
                return new(black,new(.13f,.16f,.18f),ship.country==Country.Russia?yellow:buff,.19f,ochre);
            return ship.country switch
            {
                Country.China => new(black,new(.62f,.66f,.67f),yellow,.09f,ochre,ivory),
                Country.Japan => new(white,ivory,buff,.17f,ochre,black),
                Country.Russia => new(black,white,yellow,.24f,yellow,white),
                Country.Germany => new(white,new(.70f,.45f,.19f),ochre,.12f,ochre,black),
                Country.UnitedStates => new(white,new(.83f,.64f,.35f),buff,.13f,buff,ochre),
                Country.France => new(new(.06f,.082f,.11f),ivory,new(.63f,.32f,.12f),.18f,ochre,ivory),
                // Victorian home fleet colours, also the fallback for other navies.
                _ => new(black,ivory,buff,.11f,buff,ivory)
            };
        }
    }
    static readonly ConditionalWeakTable<ShipLog, Pose> poses = new();
    internal sealed class Pose(Model model)
    {
        internal readonly Model Model=model;
        internal readonly double[] Angles=new double[model.weapons.Count];
        internal readonly Dictionary<string,int> Mounts=[];
        internal readonly AbstractMountStatusRecord[] States=new AbstractMountStatusRecord[model.weapons.Count];
        internal readonly float[][] Recoils=model.weapons.Select(w=>new float[w.Part.Barrels]).ToArray();
        internal void ApplyShots(ShipLog ship,GunneryVisualTracker visuals,float heading)
        {
            foreach(var recoil in Recoils) Array.Clear(recoil, 0, recoil.Length);
            if(visuals==null)return;
            foreach(var shell in visuals.BridgeShells)
            {
                if(shell.Shot.ShooterId!=ship.objectId || shell.Shot.WeaponKind!=GunneryWeaponKind.Battery
                    || !Mounts.TryGetValue(shell.Shot.WeaponId,out var index) || Recoils[index].Length==0)continue;
                var barrel=shell.BarrelSequence%Recoils[index].Length;
                var part=Model.weapons[index].Part;
                Recoils[index][barrel]=Math.Max(Recoils[index][barrel],(float)shell.RecoilFraction*(float)Math.Clamp(part.Caliber*2,.08,.65));
                // Freeze launch orientation once. Subsequent tracking must not bend an in-flight shot.
                shell.Muzzle ??= Model.Muzzle(index,barrel,Angles[index],heading);
            }
        }
        internal void Update(ShipLog ship) => Model.UpdatePose(ship,Angles,States);
    }
    internal static Pose UpdatePose(ShipLog ship,int year)
    {
        var model=Cached(ship.shipClass,ship.paintScheme,year,ship.paintCountry);
        if(!poses.TryGetValue(ship,out var pose) || !ReferenceEquals(pose.Model,model))
        {
            poses.Remove(ship);poses.Add(ship,pose=new Pose(model));
            var states=ship.batteryStatus.SelectMany(b=>b.mountStatus.Cast<AbstractMountStatusRecord>())
                .Concat(ship.torpedoSectorStatus.mountStatus).Where(m=>!string.IsNullOrEmpty(m.mountRecordId))
                .ToDictionary(m=>m.mountRecordId);
            for(var i=0;i<model.weapons.Count;i++)
            {
                var part=model.weapons[i].Part;
                var state=states.GetValueOrDefault(part.MountRecordId);
                pose.States[i]=state;
                if(part.Kind==ShipGraphicPartKind.Gun && state!=null) pose.Mounts[state.objectId]=i;
            }
        }
        pose.Update(ship);return pose;
    }
    internal static bool CanGenerate(ShipClass ship) => ship != null
        && double.IsFinite(ship.lengthFoot) && ship.lengthFoot > 0 && double.IsFinite(ship.beamFoot) && ship.beamFoot > 0;
    internal static void Invalidate(ShipClass ship) => models.Remove(ship);
    internal static ShipClassGraphicLayout Layout(ShipClass ship) => ShipGraphicLayoutBuilder.Build(ShipClassPlaceholderRenderAdapter.CreateRenderInput(ship));
    internal static Model Cached(ShipClass ship,ShipPaintScheme scheme=ShipPaintScheme.NeutralGrey,int year=0,Country owner=Country.General)
    {
        bool early=NavalPaintPreferences.UseEarly(ship,year,owner);
        if(early || scheme==ShipPaintScheme.Auto)scheme=ShipPaintScheme.NeutralGrey;
        var variants=models.GetOrCreateValue(ship);
        var key=(scheme,early);
        if(!variants.TryGetValue(key,out var model) ||
           model.Revision!=ship.RuntimeLayoutRevision || model.Ram!=ship.ram)
            variants[key]=model=new Model(ship,scheme,early);
        return model;
    }
    internal static Vector3 Eye(ShipClass ship)
    {
        var eye=Cached(ship).Layout.Observer;
        return new((float)eye.X,(float)eye.Y,(float)eye.Z);
    }
    internal sealed class Model
    {
        internal readonly ShipClassGraphicLayout Layout;
        internal readonly int Revision;
        internal readonly RamType Ram;
        // Simple local-space volumes for soft deck shadows, independent of the tactical model.
        internal readonly List<(Vector3 Base, Vector3 Size, bool Round, OutlineStation[] Outline)> ShadeVolumes=[];
        internal readonly List<(Vector3 Center,float Radius)> FunnelOutlets=[];
        readonly ShipClassPlaceholderRenderInput input;
        readonly List<float> hullRaw = [], structureRaw = [];
        readonly List<(ShipGraphicPart Part,int Start,int Count)> structureRanges=[];
        readonly float[] staticPrepared, hullPrepared;
        internal readonly List<(ShipGraphicPart Part,Vector3 Origin,float[] Raw,float[] Prepared)> weapons = [];
        internal readonly List<(PlaceholderMountRenderRecord Record,bool CanTrain)> weaponBindings=[];
        readonly List<(float[] Housing,float[][] Barrels)> weaponPieces=[];
        internal float[] StaticGeometry => staticPrepared;
        internal float[] DestroyedGeometry => hullPrepared;
        internal IReadOnlyList<(float[] Housing,float[][] Barrels)> WeaponGeometry => weaponPieces;
        internal IEnumerable<(ShipGraphicPart Part,float[] Raw)> StructureGeometry => structureRanges.Where(r=>ShipGraphicLayoutBuilder.IsStructure(r.Part.Kind)).Select(r=>(r.Part,structureRaw.Skip(r.Start).Take(r.Count).ToArray()));
        internal NavalPickMesh PickMesh {get;private set;}
        internal NavalPickMesh DestroyedPickMesh {get;private set;}
        readonly float length, beam;
        const float BowStart=.42f, BowKnee=.55f;
        Vector3 DeckEdge((double X,double Y) p) =>
            new((float)Layout.HullXAtDepth(p.X,p.Y,0)*beam,(float)p.Y*length,(float)Layout.Freeboard);
        Vector3 SectionPoint((double X,double Y) p, double depth) => ShapeHullEnds(new(
            (float)Layout.HullXAtDepth(p.X,p.Y,depth)*beam,
            (float)(p.Y*(1-depth*(1-ShipGraphicLayoutBuilder.HullBottomLengthScale)))*length,
            (float)(Layout.Freeboard*(1-depth)+ShipGraphicLayoutBuilder.HullBottomZ*depth)));
        Vector3 HullBottom(Vector3 top) => new(
            top.X*(float)Layout.WaterlineToDeckBeam,
            top.Y*(float)ShipGraphicLayoutBuilder.HullBottomLengthScale,
            (float)ShipGraphicLayoutBuilder.HullBottomZ);
        static Vector3 Deep(Vector3 point)=>new(point.X*.86f,point.Y*.975f,-5);

        // Sample the same shell rings used by the model, including the projecting stem.
        internal Vector3 HullAtHeight(int station,float z)
        {
            var p=Layout.Hull[station];
            if(Layout.InsetDeck!=null)
            {
                var depth=(Layout.Freeboard-z)/(Layout.Freeboard-ShipGraphicLayoutBuilder.HullBottomZ);
                if(depth<=1)return SectionPoint(p,Math.Max(0,depth));
                var foot=SectionPoint(p,1);
                var keel=Deep(foot);
                return Vector3.Lerp(foot,keel,Math.Clamp((z-foot.Z)/(keel.Z-foot.Z),0,1));
            }
            var upper=DeckEdge(p);
            var bottom=HullBottom(upper);
            var lower=ShapeHullEnds(bottom);
            if(z<lower.Z){upper=lower;lower=Deep(lower);}
            else if(Ram==RamType.TrueRamShip&&p.Y>BowStart)
            {
                var knee=ShapeHullEnds(Vector3.Lerp(upper,bottom,BowKnee));
                if(z<knee.Z)upper=knee;else lower=knee;
            }
            return Vector3.Lerp(lower,upper,Math.Clamp((z-lower.Z)/(upper.Z-lower.Z),0,1));
        }

        // Recover the deck station from the
        // tapered shell so the same profile also applies to surface details.
        Vector3 ShapeHullEnds(Vector3 point)
        {
            var projection=input.graphicParameters?.stemProjection??0;
            bool custom=projection>0 && projection<=length*.1;
            var sternReach=input.graphicParameters?.sternProjection??0;
            bool rakedStern=sternReach>0 && sternReach<=length*.1;
            if(Ram==RamType.None && !custom && !rakedStern)return point;
            float height=(float)Layout.Freeboard;
            float depth=Math.Clamp((height-point.Z)/(height-(float)ShipGraphicLayoutBuilder.HullBottomZ),0,1);
            float taper=depth*(1-(float)ShipGraphicLayoutBuilder.HullBottomLengthScale);
            float station=point.Y/(length*(1-taper));
            if(station<0)
            {
                if(rakedStern)
                {
                    float aftWeight=Math.Clamp((-station-.35f)/.15f,0,1);
                    point.Y-=aftWeight*(.5f*length*taper+(float)sternReach*depth);
                }
                return point;
            }
            if(Ram==RamType.None && !custom)return point;
            float weight=Math.Clamp((station-BowStart)/(.5f-BowStart),0,1);
            bool beaked=Ram==RamType.TrueRamShip;
            float reach=custom?(float)projection:beaked?Math.Min(height*1.12f,length*.04f):Math.Min(height*.68f,length*.025f);
            // On a true ram ship most of the projection is below the crease.
            float slope=depth;
            if(beaked)
                slope=depth<BowKnee ? .22f*depth/BowKnee : .22f+.78f*(depth-BowKnee)/(1-BowKnee);
            point.Y+=weight*(.5f*length*taper+reach*slope);
            return point;
        }

        readonly Paint paint;
        internal Model(ShipClass ship,bool hideFittings=false)
            : this(ship,ShipPaintScheme.NeutralGrey,NavalPaintPreferences.UseEarly(ship),hideFittings) {}

        internal Model(ShipClass ship,ShipPaintScheme scheme,bool early,bool hideFittings=false)
        {
            paint=early?Paint.Peacetime(ship):Paint.For(scheme);
            var rigging=early?new Vector3(.12f,.14f,.16f):paint.Hull;
            Revision=ship.RuntimeLayoutRevision;
            Ram=ship.ram;
            input=ShipClassPlaceholderRenderAdapter.CreateRenderInput(ship);
            Layout=ShipGraphicLayoutBuilder.Build(input);
            (length,beam)=NavalShipMesh.Dimensions(ship);
            var hull=new NavalMesh(); var submerged=new NavalMesh();
            var surface=paint.Upper; var deck=new Vector3(.52f,.37f,.20f);
            Vector3 TopColor(ShipTopMaterial material) => material switch
            {
                ShipTopMaterial.WoodDeck or ShipTopMaterial.Automatic => deck,
                ShipTopMaterial.NonSlip => new(.085f,.096f,.105f),
                ShipTopMaterial.Linoleum => new(.31f,.082f,.049f),
                _ => surface*.74f
            };
            var hullDeck=TopColor(Layout.HullDeckMaterial);
            var shell=paint.Hull;
            var height=(float)Layout.Freeboard;
            // Cut each existing pair of hull stations at the paint boundaries. The
            // trim and red bottom follow the taper and bow crease without overlays.
            var antifouling=new Vector3(.43f,.043f,.023f);
            float waterline=Math.Min(height*.12f,Math.Clamp(height*.07f,.10f,.42f));
            float trimBase=height-Math.Min(height*.035f,.16f);
            var trim=paint.Trim;
            void Side(Vector3 a,Vector3 b,Vector3 lowerB,Vector3 lowerA)
            {
                void Strip(float bottom,Vector3 color)
                {
                    float t=(a.Z-bottom)/(a.Z-lowerA.Z);
                    var endA=Vector3.Lerp(a,lowerA,t);
                    var endB=Vector3.Lerp(b,lowerB,t);
                    hull.Quad(a,b,endB,endA,color);
                    a=endA;b=endB;
                }
                if(trim.HasValue && a.Z>trimBase && lowerA.Z<trimBase)Strip(trimBase,trim.Value);
                if(a.Z>waterline && lowerA.Z<waterline)Strip(waterline,shell);
                hull.Quad(a,b,lowerB,lowerA,lowerA.Z<waterline?antifouling:shell);
            }
            bool customHull=ShipHullOutline.Valid(input.graphicParameters?.hullHalfOutline);
            for(var i=0;i<Layout.Hull.Count;i++)
            {
                var a=Layout.Hull[i]; var b=Layout.Hull[(i+1)%Layout.Hull.Count];
                if(a==b) continue; // The two hull sides share the stem; do not emit a degenerate face.
                var va=DeckEdge(a);
                var vb=DeckEdge(b);
                if (ship.type==ShipType.LandBattery)
                {
                    // Flat emplacement with a low earthen parapet and a battered outer face.
                    var earth = new Vector3(.33f,.285f,.20f);
                    Vector3 Ring(Vector3 point,float scale,float z) => new(point.X*scale,point.Y*scale,z);
                    var innerA=Ring(va,.85f,height); var innerB=Ring(vb,.85f,height);
                    var crestA=Ring(va,.89f,height+.75f); var crestB=Ring(vb,.89f,height+.75f);
                    hull.Triangle(new(0,0,height),innerB,innerA,earth);
                    hull.Quad(innerA,innerB,crestB,crestA,earth*.87f);
                    hull.Quad(crestA,crestB,Ring(vb,1,-.6f),Ring(va,1,-.6f),earth*.76f);
                    continue;
                }
                if(customHull || Layout.InsetDeck!=null)
                {
                    // Adjacent transverse strips also support concave sides.
                    // A fan from midships can cross the edge at a narrow station.
                    var centre=new Vector3(0,va.Y,height);
                    if(a.X!=0)hull.Triangle(centre,vb,va,hullDeck);
                    if(b.X!=0)hull.Triangle(centre,new(0,vb.Y,height),vb,hullDeck);
                }
                else hull.Triangle(new(0,0,height),vb,va,hullDeck);
                if(Layout.InsetDeck!=null)
                {
                    for(int r=1;r<ShipClassGraphicLayout.SectionRings.Count;r++)
                    {
                        var depth=ShipClassGraphicLayout.SectionRings[r].Depth;
                        var left=SectionPoint(a,depth); var right=SectionPoint(b,depth);
                        Side(va,vb,right,left);
                        va=left;vb=right;
                    }
                    submerged.Quad(va,vb,Deep(vb),Deep(va),antifouling*.7f);
                    continue;
                }
                var ba=HullBottom(va); var bb=HullBottom(vb);
                if(Ram==RamType.TrueRamShip && Math.Max(a.Y,b.Y)>BowStart)
                {
                    var ka=ShapeHullEnds(Vector3.Lerp(va,ba,BowKnee));
                    var kb=ShapeHullEnds(Vector3.Lerp(vb,bb,BowKnee));
                    Side(va,vb,kb,ka);
                    Side(ka,kb,ShapeHullEnds(bb),ShapeHullEnds(ba));
                }
                else Side(va,vb,ShapeHullEnds(bb),ShapeHullEnds(ba));
                var sa=ShapeHullEnds(ba);var sb=ShapeHullEnds(bb);
                submerged.Quad(sa,sb,Deep(sb),Deep(sa),antifouling*.7f);
            }
            hullRaw.AddRange(hull.Vertices);
            var structure=new NavalMesh();
            if(ship.type!=ShipType.LandBattery && (Layout.AddHullRails || (length>65 && beam>=9)))
                DeckRails(structure,height);
            foreach(var p in Layout.Parts)
            {
                // This is a waterline model, not a full underwater hull. Submerged
                // fixed tubes remain in the semantic/2D layout, but have no exposed mesh.
                if(p.Kind is ShipGraphicPartKind.RapidFire or ShipGraphicPartKind.SubmergedTorpedo or ShipGraphicPartKind.UnspecifiedTorpedo) continue;
                var pos=new Vector3((float)p.X*beam,(float)p.Y*length,(float)p.Z);
                var w=(float)p.Width*beam; var l=(float)p.Length*length; var h=(float)p.Height;
                if(p.HalfOutline!=null || p.Kind is ShipGraphicPartKind.Deckhouse or ShipGraphicPartKind.Deck or ShipGraphicPartKind.Funnel
                    || (p.Kind==ShipGraphicPartKind.Gun && p.Appearance==ShipGunAppearance.Turret))
                    ShadeVolumes.Add((pos,new(w,l,h),p.Kind is ShipGraphicPartKind.Funnel or ShipGraphicPartKind.Gun,p.HalfOutline));
                if(p.Kind is ShipGraphicPartKind.Gun or ShipGraphicPartKind.DeckTorpedo)
                {
                    if(ship.type==ShipType.LandBattery && p.Kind==ShipGraphicPartKind.Gun)
                    {
                        var radius=Math.Max(1.5f,Math.Max(w,l)*.72f);
                        structure.Cylinder(new(pos.X,pos.Y,height-.10f),radius,.14f,new(.48f,.47f,.43f),16);
                    }
                    if(p.Kind==ShipGraphicPartKind.Gun && p.Z>Layout.Freeboard+.1
                        && !Layout.Parts.Any(s=>s.Kind is ShipGraphicPartKind.Deck or ShipGraphicPartKind.Deckhouse
                            && s.Overlaps(p.X,p.Y) && s.Z+s.Height>=p.Z-.1))
                    {
                        // Barbette/sponson support must reach the hull; an elevated mount cannot float.
                        var support=(float)(p.Z-Layout.Freeboard);
                        var bottom=new Vector3(pos.X,pos.Y,(float)Layout.Freeboard);
                        if(p.Appearance==ShipGunAppearance.Casemate) structure.Box(bottom+new Vector3(0,0,support/2),new(w,l,support),surface);
                        else structure.Cylinder(bottom,p.BarbetteDiameter>0?(float)p.BarbetteDiameter/2:w*.48f,support,surface,24);
                    }
                    if(p.Kind==ShipGraphicPartKind.Gun && p.Appearance==ShipGunAppearance.Casemate)
                        CasemateHousing(structure,pos,w,l,h,surface);
                    if(p.Kind==ShipGraphicPartKind.Gun && (p.Appearance==ShipGunAppearance.FixedMount || (p.Appearance==ShipGunAppearance.Turret && p.FixedHousing)))
                    {
                        var housing=new NavalMesh();
                        if(p.Appearance==ShipGunAppearance.FixedMount)
                            housing.Box(new(0,0,h*.32f),new(w*.8f,l*.9f,h*.64f),surface);
                        else TurretHouse(housing,w,l,h,surface,p.HousingShape);
                        var a=(float)(p.RestAngle*Math.PI/180);var c=MathF.Cos(a);var sn=MathF.Sin(a);
                        for(var i=0;i<housing.Vertices.Count;i+=9)
                        {
                            var v=housing.Vertices;
                            structure.Vertices.AddRange([pos.X+c*v[i]+sn*v[i+1],pos.Y-sn*v[i]+c*v[i+1],pos.Z+v[i+2],
                                v[i+3],v[i+4],v[i+5],c*v[i+6]+sn*v[i+7],-sn*v[i+6]+c*v[i+7],v[i+8]]);
                        }
                    }
                    var raw=Weapon(p,w,l,h);
                    var pivot=pos+new Vector3((float)p.GunPivotOffset.X,(float)p.GunPivotOffset.Y,0);
                    weapons.Add((p,pivot,raw,NavalMesh.Prepare(raw)));
                    weaponPieces.Add(p.Kind==ShipGraphicPartKind.Gun
                        ? (NavalMesh.Prepare(Weapon(p,w,l,h,-2)),Enumerable.Range(0,p.Barrels).Select(i=>NavalMesh.Prepare(Weapon(p,w,l,h,i))).ToArray())
                        : (NavalMesh.Prepare(raw),Array.Empty<float[]>()));
                    var records=p.Kind==ShipGraphicPartKind.Gun?input.batteryRecords[p.BatteryIndex].mountLocationRecords:input.torpedoMountRecords;
                    var record=records[p.RecordIndex];
                    weaponBindings.Add((record,record.Trainable));
                    continue;
                }
                var structureStart=structure.Vertices.Count;
                var topColor=TopColor(p.EffectiveTopMaterial);
                if(p.HalfOutline!=null)
                {
                    OutlineBuilding(structure,p,pos,w,l,h,surface,topColor);
                }
                else switch(p.Kind)
                {
                    case ShipGraphicPartKind.HullTorpedoPort:
                        HullTorpedoPorts(structure,p);
                        break;
                    case ShipGraphicPartKind.Deck:
                        var polygon=Layout.Hull.Select(v=>(X:Layout.HullXAtDepth(v.X,v.Y,0),Y:v.Y)).ToList();
                        foreach(var boundary in new[]{(Axis:0,Limit:p.X-p.Width/2,Sign:1),(Axis:0,Limit:p.X+p.Width/2,Sign:-1),
                            (Axis:1,Limit:p.Y-p.Length/2,Sign:1),(Axis:1,Limit:p.Y+p.Length/2,Sign:-1)})
                        {
                            var clipped=new List<(double X,double Y)>();
                            for(var j=0;j<polygon.Count;j++)
                            {
                                var a=polygon[j];var b=polygon[(j+1)%polygon.Count];
                                var av=boundary.Axis==0?a.X:a.Y;var bv=boundary.Axis==0?b.X:b.Y;
                                var insideA=(av-boundary.Limit)*boundary.Sign>=0;var insideB=(bv-boundary.Limit)*boundary.Sign>=0;
                                if(insideA) clipped.Add(a);
                                if(insideA!=insideB) {var t=(boundary.Limit-av)/(bv-av);clipped.Add((a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t));}
                            }
                            polygon=clipped;
                        }
                        if(polygon.Count<3) break;
                        var center=new Vector3((float)polygon.Average(v=>v.X)*beam,(float)polygon.Average(v=>v.Y)*length,pos.Z+h);
                        for(var j=0;j<polygon.Count;j++)
                        {
                            var a=polygon[j];var b=polygon[(j+1)%polygon.Count];
                            var va=new Vector3((float)a.X*beam,(float)a.Y*length,pos.Z+h);var vb=new Vector3((float)b.X*beam,(float)b.Y*length,pos.Z+h);
                            structure.Triangle(center,vb,va,topColor);
                            structure.Quad(va,vb,vb-new Vector3(0,0,h),va-new Vector3(0,0,h),surface);
                        }
                        break;
                    case ShipGraphicPartKind.Mast:
                        var mastSlope=(float)p.LongitudinalSlope;
                        var mastRadius=Math.Max(.12f,w/2);
                        if(mastSlope==0)structure.Cylinder(pos,mastRadius,h,paint.Spar,8);
                        else Ellipse(structure,pos,mastRadius,mastRadius,h,paint.Spar,mastSlope);
                        structure.Box(pos+new Vector3(0,mastSlope*h*.7f,h*.7f),new((float)p.CrossbarWidth*beam,.14f,.14f),paint.Spar);
                        if(p.StructureStyle==ShipStructureStyle.PoleMast) break;
                        if(p.StructureStyle==ShipStructureStyle.TripodMast)
                            foreach(var side in new[]{-1,1})Rod(structure,pos+new Vector3(side*Math.Max(w*3,beam*.1f),-Math.Max(l,beam*.1f),0),pos+new Vector3(0,0,h*.8f),Math.Max(.10f,w*.3f),paint.Spar);
                        var platform=pos+Vector3.UnitZ*h*.53f;
                        if(h>14 && beam>9)
                        {
                            float radius=Math.Clamp(w*2.6f,1,2);
                            structure.Cylinder(platform,radius,.75f,paint.Spar,12);
                            structure.Cylinder(platform+Vector3.UnitZ*.72f,radius*1.04f,.12f,paint.Spar,12,topColor:surface);
                            if(Math.Abs(p.X)<.06 && Math.Abs(p.Y)<.32)
                                foreach(int side in new[]{-1,1})
                                foreach(int end in new[]{-1,1})
                                {
                                    var foot=pos+new Vector3(side*beam*.21f,end*h*.12f,0);
                                    Rod(structure,foot,platform+Vector3.UnitZ*h*.12f,.043f,rigging);
                                }
                        }
                        else structure.Cylinder(platform,Math.Max(.35f,w*1.8f),.18f,paint.Spar,12,topColor:surface);
                        break;
                    case ShipGraphicPartKind.Funnel:
                        var rake=(float)p.LongitudinalSlope;
                        Vector3 FunnelCenter(float z)=>pos+new Vector3(0,rake*z,z);
                        var outlet=FunnelCenter(h+.02f);
                        Funnel(structure,pos,FunnelCenter(h*(1-paint.Cap)),outlet,w,l,paint.Funnel);
                        FunnelOutlets.Add((outlet,Math.Min(w,l)*.5f));
                        void Band(float z,float thickness,Vector3 tint)=>
                            Ellipse(structure,FunnelCenter(z),w*.516f,l*.516f,thickness,tint,rake);
                        Band(0,h*.035f,shell);
                        if(h>5)foreach(float fraction in new[]{.32f,.65f})
                            Band(h*fraction,.07f,paint.Funnel*.72f);
                        break;
                    case ShipGraphicPartKind.Bridge:
                        // Start at the actual deck beneath the whole support, not at the
                        // bridge's authored elevation (which may be above empty space).
                        var platformBottom=pos.Z+h-.3f;
                        var supportBase=(float)Layout.Freeboard;
                        foreach(var deckPart in Layout.Parts.Where(s=>s.Kind is ShipGraphicPartKind.Deck or ShipGraphicPartKind.Deckhouse))
                            if(Math.Abs(p.X-deckPart.X)+p.Width*.21<=deckPart.Width/2
                                && Math.Abs(p.Y-deckPart.Y)+p.Length*.375<=deckPart.Length/2
                                && deckPart.Z+deckPart.Height<=platformBottom)
                                supportBase=Math.Max(supportBase,(float)(deckPart.Z+deckPart.Height));
                        var bridgeSupportHeight=platformBottom-supportBase;
                        if(bridgeSupportHeight>0)
                        {
                            structure.Box(new(pos.X,pos.Y,supportBase+bridgeSupportHeight/2),
                                new(w*.42f,l*.75f,bridgeSupportHeight),surface);
                            ShadeVolumes.Add((new(pos.X,pos.Y,supportBase),new(w*.42f,l*.75f,bridgeSupportHeight),false,null));
                            if(bridgeSupportHeight>1.3f && p.StructureStyle!=ShipStructureStyle.ClosedBridge)
                                BridgeWindows(structure,new(pos.X,pos.Y,platformBottom-.55f),w*.42f,l*.75f);
                        }
                        ShadeVolumes.Add((new(pos.X,pos.Y,platformBottom),new((float)p.WingWidth*beam,l,.3f),false,null));
                        structure.Box(pos+new Vector3(0,0,h-.15f),new((float)p.WingWidth*beam,l,.3f),surface,topColor);
                        if(p.StructureStyle==ShipStructureStyle.ClosedBridge)
                        {
                            var cabinHeight=Math.Min(2.4f,h);
                            structure.Box(pos+new Vector3(0,0,h-cabinHeight/2),new(w*.65f,l,cabinHeight),surface,topColor);
                            BridgeWindows(structure,pos+new Vector3(0,0,h-cabinHeight*.3f),w*.65f,l);
                        }
                        // Short front screen makes the open command platform readable without railings.
                        structure.Box(pos+new Vector3(0,l*.47f,h+.25f),new(w,.12f,.5f),surface);
                        break;
                    case ShipGraphicPartKind.Deckhouse when p.StructureStyle==ShipStructureStyle.BeveledDeckhouse:
                        var outline=ShipGraphicLayoutBuilder.HousingOutline(ShipGunHousingShape.Beveled);
                        for(var i=0;i<outline.Length;i++)
                        {
                            var a=outline[i];var b=outline[(i+1)%outline.Length];
                            var bottomA=pos+new Vector3((float)a.X*w,(float)a.Y*l,0);var bottomB=pos+new Vector3((float)b.X*w,(float)b.Y*l,0);
                            var topA=bottomA+new Vector3(0,0,h);var topB=bottomB+new Vector3(0,0,h);
                            structure.Quad(bottomA,bottomB,topB,topA,surface);structure.Triangle(pos+new Vector3(0,0,h),topA,topB,topColor);
                        }
                        break;
                    case ShipGraphicPartKind.Deckhouse:
                        float rim=Math.Min(.16f,h*.1f);
                        structure.Box(pos+new Vector3(0,0,(h-rim)/2),new(w,l,h-rim),surface);
                        structure.Box(pos+new Vector3(0,0,h-rim*.5f),new(w+.08f,l+.08f,rim),surface,topColor);
                        break;
                    default:
                        structure.Box(pos+new Vector3(0,0,h/2),new(w,l,h),p.Kind==ShipGraphicPartKind.Deck?deck:surface);
                        break;
                }
                if(!hideFittings)
                {
                    if(p.Fittings!=null)
                        foreach(var f in p.Fittings)DrawFitting(structure,f,pos+Vector3.UnitZ*h,surface);
                    else if(p.HalfOutline==null && p.Kind==ShipGraphicPartKind.Deckhouse && w>=9 && l>=25)
                        StowedBoats(structure,p,pos+Vector3.UnitZ*h,w,l);
                }
                structureRanges.Add((p,structureStart,structure.Vertices.Count-structureStart));
            }
            var masts=Layout.Parts.Where(p=>p.Kind==ShipGraphicPartKind.Mast && p.Height>14)
                .OrderBy(p=>p.Y).ToArray();
            for(int i=1;i<masts.Length;i++)
            {
                Vector3 Tip(ShipGraphicPart p)=>new((float)p.X*beam,(float)p.Y*length+(float)(p.LongitudinalSlope*p.Height*.96),(float)(p.Z+p.Height*.96));
                var a=Tip(masts[i-1]);var b=Tip(masts[i]);
                if(b.Y-a.Y<8)continue;
                var last=a;
                for(int j=1;j<=8;j++)
                {
                    float t=j/8f;
                    var next=Vector3.Lerp(a,b,t)-Vector3.UnitZ*(.09f*t*(1-t)*(b.Y-a.Y));
                    Rod(structure,last,next,.038f,rigging);
                    last=next;
                }
            }
            structureRaw.AddRange(structure.Vertices);
            PickMesh=new NavalPickMesh(hullRaw.Concat(structureRaw).ToArray(),9);
            DestroyedPickMesh=new NavalPickMesh(hullRaw.ToArray(),9);
            // Only the battlefield needs a skirt below the waterline. Keep the
            // shipyard, picking and all layout calculations at their original waterline.
            var wetHull=hullRaw.Concat(submerged.Vertices);
            hullPrepared=NavalMesh.Prepare(wetHull.ToArray());
            staticPrepared=NavalMesh.Prepare(wetHull.Concat(structureRaw).ToArray());
        }
        void DeckRails(NavalMesh mesh,float height)
        {
            var tint=new Vector3(.19f,.22f,.235f);
            var up=Vector3.UnitZ;
            Vector3 Edge(int i)
            {
                var p=DeckEdge(Layout.Hull[i%Layout.Hull.Count]);
                return new(p.X*.985f,p.Y*.997f,height);
            }
            float next=0;
            for(int i=0;i<Layout.Hull.Count;i++)
            {
                var a=Edge(i);var b=Edge(i+1);
                float span=Vector3.Distance(a,b);
                if(span<.001f)continue;
                var step=(b-a)/span;
                foreach(var (start,end) in Layout.ExposedEdge(null,(a.X/beam,a.Y/length),(b.X/beam,b.Y/length)))
                {
                    float lo=span*(float)start,hi=span*(float)end;
                    if(hi-lo<.005f)continue;
                    var left=a+step*lo;var right=a+step*hi;
                    mesh.Quad(left+up*.92f,right+up*.92f,right+up*.85f,left+up*.85f,tint);
                    mesh.Quad(left+up*.46f,right+up*.46f,right+up*.42f,left+up*.42f,tint);
                    // Preserve the continuous spacing of stanchions around the hull.
                    for(;next<hi;next+=2.4f)
                    {
                        if(next<lo)continue;
                        var foot=a+step*next;
                        mesh.Quad(foot+up*.92f,foot+step*.085f+up*.92f,foot+step*.085f,foot,tint);
                    }
                }
                while(next<span)next+=2.4f;
                next-=span;
            }
        }
        void OutlineBuilding(NavalMesh mesh,ShipGraphicPart p,Vector3 origin,float w,float l,float h,Vector3 wall,Vector3 topColor)
        {
            var up=Vector3.UnitZ;
            bool turtleback=p.Kind==ShipGraphicPartKind.Deck && p.StructureStyle==ShipStructureStyle.Turtleback;
            float crown=turtleback?h*.76f:0;
            h-=crown;
            Vector3 At(double x,double y)=>origin+new Vector3((float)x*w,(float)y*l,0);
            var outline=p.Outline().ToArray();
            // The port side traverses the same segments in reverse. Heights
            // belong to the aft station on either side, never to an end cap.
            var bulwarks=p.OutlineControlIndices!=null && p.HalfOutline.Any(v=>v.bulwarkHeight>0)
                ? p.HalfOutline.Where(v=>v.bulwarkHeight>0).ToDictionary(v=>v.y,v=>(float)v.bulwarkHeight) : null;
            var path=outline.Select(v=>At(v.X,v.Y)).ToArray();
            for(int i=0;i<path.Length;i++)
            {
                var a=path[i];var b=path[(i+1)%path.Length];var d=b-a;
                if(d.LengthSquared()<1e-10f) continue;
                mesh.Quad(a,b,b+up*h,a+up*h,wall);
                var edge=up*(h+.018f);
                var lip=Vector3.Normalize(Vector3.Cross(up,d))*Math.Min(.16f,Math.Min(w,l)*.035f);
                if(p.WindowBand && h>1 && d.Length()>.65f)
                {
                    var inset=Vector3.Normalize(Vector3.Cross(d,up))*.025f+up*(h-.82f);
                    int n=Math.Clamp((int)(d.Length()/1.1f),1,64);
                    for(int j=0;j<n;j++)
                    {
                        var left=a+inset+d*((j+.12f)/n);var right=a+inset+d*((j+.88f)/n);
                        mesh.Quad(left,right,right+up*.55f,left+up*.55f,new(.035f,.072f,.095f));
                    }
                }
                foreach(var (start,end) in Layout.ExposedEdge(p,(a.X/beam,a.Y/length),(b.X/beam,b.Y/length)))
                {
                    var left=a+d*(float)start;var right=a+d*(float)end;
                    float span=Vector3.Distance(left,right);
                    if(span<.005f)continue;
                    double y0=outline[i].Y,y1=outline[(i+1)%path.Length].Y;
                    if(bulwarks!=null && y0!=y1 && bulwarks.TryGetValue(Math.Min(y0,y1),out var wallHeight))
                    {
                        var outerA=left+up*h;var outerB=right+up*h;
                        // Offset across the beam so neighbouring strips meet
                        // exactly even where the deck edge changes direction.
                        Vector3 Inboard(Vector3 v)=>v-Vector3.UnitX*Math.Clamp(v.X-origin.X,-.10f,.10f);
                        var innerA=Inboard(outerA);var innerB=Inboard(outerB);
                        var rise=up*wallHeight;
                        mesh.Quad(outerA,outerB,outerB+rise,outerA+rise,wall);
                        mesh.Quad(innerB,innerA,innerA+rise,innerB+rise,wall);
                        mesh.Quad(outerA+rise,outerB+rise,innerB+rise,innerA+rise,wall*.8f);
                        mesh.Quad(innerA,outerA,outerA+rise,innerA+rise,wall);
                        mesh.Quad(outerB,innerB,innerB+rise,outerB+rise,wall);
                        continue;
                    }
                    mesh.Quad(left+edge,right+edge,right+edge+lip,left+edge+lip,wall*.65f);
                    if(!p.RoofRail)continue;
                    var rail=up*(h+.94f);
                    Rod(mesh,left+rail,right+rail,.038f,wall);
                    if(p.ScreenedRail)
                    {
                        // The windbreak sits above the floor; it must not raise the viewpoint.
                        var sill=up*(h+.08f);
                        mesh.Quad(left+sill,right+sill,right+rail,left+rail,wall*1.12f);
                    }
                    if(p.ForwardWindscreen)
                    {
                        // Only the middle of the flat forward edge carries glazing.
                        float front=origin.Y+l*.5f;
                        float clearWidth=d.Length()*(float)(2*Math.Min(.5-start,end-.5));
                        if(a.Y==front && b.Y==front && clearWidth>1)
                            BridgeWindscreen(mesh,(a+b)*.5f+rail,Math.Min(3.6f,clearWidth*.7f),wall);
                    }
                    int n=Math.Clamp((int)Math.Ceiling(span/2),1,100);
                    for(int j=0;j<n;j++)
                    {
                        var at=Vector3.Lerp(left,right,j/(float)n);
                        Rod(mesh,at+up*h,at+rail,.035f,wall);
                    }
                }
            }
            if(turtleback)
            {
                TurtlebackRoof(mesh,p.HalfOutline,origin,w,l,h,crown,topColor,wall);
                return;
            }
            // Longitudinal strips also triangulate concave shoulders and tapered ends.
            for(int i=1;i<p.HalfOutline.Length;i++)
            {
                var a=p.HalfOutline[i-1];var b=p.HalfOutline[i];
                if(a.y==b.y)continue;
                var v0=At(-a.x,a.y);var v1=At(a.x,a.y);var v2=At(b.x,b.y);var v3=At(-b.x,b.y);
                void Cap(Vector3 u,Vector3 v,Vector3 t)
                {
                    mesh.Triangle(u+up*h,v+up*h,t+up*h,topColor);
                    mesh.Triangle(t,v,u,wall);
                }
                if(a.x>0)Cap(v0,v1,v2);
                if(b.x>0)Cap(v0,v2,v3);
            }
        }

        // The crown dies away with the hull breadth at the stem. The aft centre is
        // flat across the steering shelter footprint and stays at the authored deck height.
        static void TurtlebackRoof(NavalMesh mesh,OutlineStation[] stations,Vector3 origin,float width,float length,
            float eave,float crown,Vector3 paint,Vector3 wall)
        {
            const int panels=8;
            Vector3 Point(OutlineStation station,int panel,bool raised)
            {
                float side=2f*panel/panels-1;
                float rise=raised?crown*Math.Min(1,(float)station.x*4):0;
                float shoulder=Math.Max(0,(Math.Abs(side)-.5f)*2);
                return origin+new Vector3((float)station.x*width*side,(float)station.y*length,
                    eave+rise*(1-shoulder*shoulder));
            }
            void Patch(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 color)
            {
                if(Vector3.Cross(b-a,c-a).LengthSquared()>1e-12f)mesh.Triangle(a,b,c,color);
                if(Vector3.Cross(c-a,d-a).LengthSquared()>1e-12f)mesh.Triangle(a,c,d,color);
            }
            for(int j=0;j<panels;j++)
            {
                var first=stations[0];var last=stations[^1];
                Patch(Point(first,j,false),Point(first,j+1,false),Point(first,j+1,true),Point(first,j,true),wall);
                Patch(Point(last,j+1,false),Point(last,j,false),Point(last,j,true),Point(last,j+1,true),wall);
                for(int i=1;i<stations.Length;i++)
                {
                    var a=stations[i-1];var b=stations[i];
                    Patch(Point(a,j,true),Point(a,j+1,true),Point(b,j+1,true),Point(b,j,true),paint);
                    var bottom=Vector3.UnitZ*eave;
                    Patch(Point(a,j,false)-bottom,Point(b,j,false)-bottom,
                        Point(b,j+1,false)-bottom,Point(a,j+1,false)-bottom,wall);
                }
            }
        }

        static void BridgeWindscreen(NavalMesh mesh,Vector3 center,float width,Vector3 frame)
        {
            var rise=Vector3.UnitZ*.48f;
            var span=Vector3.UnitX*width;
            var left=center-span*.5f;
            var right=center+span*.5f;
            mesh.Quad(right,left,left+rise,right+rise,new(.28f,.46f,.53f));
            Rod(mesh,left+rise,right+rise,.027f,frame);
            for(int i=0;i<=3;i++)
            {
                var foot=left+span*(i/3f);
                Rod(mesh,foot,foot+rise,.028f,frame);
            }
        }

        static void BridgeWindows(NavalMesh mesh,Vector3 center,float w,float l)
        {
            var glass=new Vector3(.035f,.072f,.095f);
            int count=Math.Clamp((int)(w/1.1f),2,8);
            for(int i=0;i<count;i++)
                mesh.Box(center+new Vector3(((i+.5f)/count-.5f)*w,l*.5f,0),new(.78f*w/count,.06f,.56f),glass);
            foreach(int side in new[]{-1,1})
                for(int i=-1;i<=1;i++)
                    mesh.Box(center+new Vector3(side*w*.5f,i*l*.29f,0),new(.06f,l*.22f,.56f),glass);
        }
        // Add a pair of small boats only where the authored roof has open space.
        // Build the local primitive, then apply the fitting's metric dimensions and
        // heading. No roof dimensions participate in this transform.
        void DrawFitting(NavalMesh target,ShipDeckFitting fitting,Vector3 roof,Vector3 wall)
        {
            var pos=roof+new Vector3((float)fitting.x,(float)fitting.y,(float)fitting.z);
            double angle=fitting.heading*Math.PI/180;
            float c=(float)Math.Cos(angle),sn=(float)Math.Sin(angle);
            if(fitting.kind==ShipFittingKind.Strut)
            {
                // Build at final scale to keep a circular section at any slope.
                var end=pos+new Vector3(sn*(float)fitting.length,c*(float)fitting.length,(float)fitting.height);
                Rod(target,pos,end,(float)fitting.width*.5f,wall);
                return;
            }
            var mesh=new NavalMesh();
            var up=Vector3.UnitZ;
            var iron=new Vector3(.072f,.088f,.10f);
            var dark=wall*.38f;
            var template=ShipDeckFitting.Create(fitting.kind);
            var foot=Vector3.Zero;
            if(fitting.kind==ShipFittingKind.Searchlight)
            {
                mesh.Cylinder(foot,.54f,.25f,dark,12);
                mesh.Cylinder(foot,.25f,1.33f,wall,12);
                var back=foot+Vector3.UnitZ*1.65f-Vector3.UnitY*.32f;
                var front=back+Vector3.UnitY*.75f;
                Vector3 Ring(int k)=>new(-.61f*MathF.Cos(k*MathF.PI/6),0,.61f*MathF.Sin(k*MathF.PI/6));
                for(int k=0;k<12;k++)
                {
                    var a=Ring(k);var b=Ring(k+1);
                    mesh.Quad(back+a,back+b,front+b,front+a,wall);
                    mesh.Triangle(back,back+b,back+a,dark);
                    mesh.Quad(front+a,front+b,front+b*.86f,front+a*.86f,wall);
                    mesh.Triangle(front,front+a*.86f,front+b*.86f,new(.052f,.079f,.09f));
                }
            }
            else if(fitting.kind==ShipFittingKind.CowlVentilator)
            {
                // Turn the circular shaft toward the bow and flare the mouth of the cowl.
                Vector3 RingPoint(int segment,float radius,float y,float z,float tilt)
                {
                    float angle=segment*MathF.PI/6;
                    float radial=radius*MathF.Sin(angle);
                    return new(radius*MathF.Cos(angle),y+radial*MathF.Cos(tilt),z-radial*MathF.Sin(tilt));
                }
                for(int k=0;k<12;k++)
                {
                    Vector3 Base(int i)=>RingPoint(i,.27f,0,0,0);
                    Vector3 Neck(int i)=>RingPoint(i,.27f,0,1.15f,0);
                    Vector3 Bend(int i)=>RingPoint(i,.35f,.13f,1.44f,.72f);
                    Vector3 Mouth(int i)=>RingPoint(i,.5f,.72f,1.5f,MathF.PI/2);
                    Vector3 Throat(int i)=>RingPoint(i,.33f,.36f,1.49f,MathF.PI/2);
                    mesh.Quad(Base(k),Base(k+1),Neck(k+1),Neck(k),wall);
                    mesh.Quad(Neck(k),Neck(k+1),Bend(k+1),Bend(k),wall);
                    mesh.Quad(Bend(k),Bend(k+1),Mouth(k+1),Mouth(k),wall);
                    mesh.Quad(Mouth(k),Mouth(k+1),Throat(k+1),Throat(k),wall*.62f);
                    mesh.Triangle(Throat(k),Throat(k+1),new Vector3(0,.35f,1.49f),dark);
                }
            }
            else if(fitting.kind==ShipFittingKind.Helm)
            {
                mesh.Cylinder(foot,.12f,.96f,wall,8);
                var hub=new Vector3(0,-.12f,.96f);
                var brass=new Vector3(.48f,.32f,.15f);
                for(int i=0;i<12;i++)
                {
                    Vector3 Rim(int k)=>hub+new Vector3(MathF.Cos(k*MathF.PI/6)*.36f,0,MathF.Sin(k*MathF.PI/6)*.36f);
                    Rod(mesh,Rim(i),Rim(i+1),.03f,brass);
                    if(i%2==0)Rod(mesh,hub,Rim(i),.022f,brass);
                }
            }
            else if(fitting.kind==ShipFittingKind.Ladder)
            {
                var rise=new Vector3(0,.7f,1.4f);
                var side=Vector3.UnitX*.26f;
                Rod(mesh,-side,rise-side,.025f,wall);
                Rod(mesh,side,rise+side,.025f,wall);
                for(int i=1;i<=5;i++)
                {
                    var rung=rise*(i/5f);
                    Rod(mesh,rung-side,rung+side,.023f,wall);
                }
            }
            else if(fitting.kind==ShipFittingKind.PedestalGun)
            {
                mesh.Cylinder(foot,.32f,.14f,wall,12);
                mesh.Cylinder(up*.14f,.18f,.78f,wall,10);
                mesh.Box(new(0,-.22f,1.05f),new(.4f,.7f,.32f),wall);
                Rod(mesh,new(0,.1f,1.08f),new(0,2.93f,1.13f),.083f,iron);
            }
            else if(fitting.kind==ShipFittingKind.Grille)
            {
                mesh.Box(up*.8f,new(4,.07f,1.6f),dark);
                for(int n=0;n<=7;n++)
                    mesh.Box(up*(.03f+1.54f*n/7),new(4,.21f,.06f),wall);
            }
            else if(fitting.kind==ShipFittingKind.Derrick)
            {
                var pivot=up*2.25f;
                var head=up*6.6f;
                var tip=new Vector3(0,(float)template.length,8.55f);
                mesh.Cylinder(foot,.46f,2.3f,wall,12);
                Rod(mesh,pivot,head,.18f,wall);
                Rod(mesh,pivot,tip,.145f,iron);
                Rod(mesh,head,tip,.034f,iron);
                Rod(mesh,tip,tip-up*3.1f,.03f,iron);
                mesh.Cylinder(tip-up*3.32f,.12f,.26f,iron,8);
            }
            else
            {
                bool launch=fitting.kind==ShipFittingKind.Launch;
                var canvas=new Vector3(.61f,.58f,.47f);
                var ivory=new Vector3(.52f,.52f,.46f);
                var teak=new Vector3(.33f,.18f,.074f);
                float width=(float)template.width,len=(float)template.length;
                Vector3 At(double x,double y,float z)=>new Vector3((float)x*width,(float)y*len,z);
                foreach(var y in new[]{-.30,.28})
                {
                    mesh.Box(At(0,y,.28f),new(width*.84f,.32f,.56f),iron);
                    foreach(var side in new[]{-1,1})
                        Rod(mesh,At(side*.24,y,.38f),At(side*.43,y,1.18f),.09f,teak);
                }
                var outline=ShipBoatDeck.Hull;
                for(int j=0;j<outline.Count;j++)
                {
                    var a=outline[j];var b=outline[(j+1)%outline.Count];
                    var left=At(a.X,a.Y,1.65f);var right=At(b.X,b.Y,1.65f);
                    mesh.Quad(At(a.X*.65,a.Y*.91,.48f),At(b.X*.65,b.Y*.91,.48f),
                              right,left,launch?wall:ivory);
                    Rod(mesh,left,right,.059f,teak);
                    if(fitting.kind==ShipFittingKind.CoveredBoat)
                    {
                        // Ridge of a fitted canvas cover follows the keel.
                        var ra=At(0,a.Y*.87,1.96f);var rb=At(0,b.Y*.87,1.96f);
                        if(a.Y==b.Y)mesh.Triangle(left,right,ra,canvas);
                        else mesh.Quad(left,right,rb,ra,canvas);
                    }
                    else
                    {
                        var innerA=At(a.X*.62,a.Y*.82,.77f);
                        var innerB=At(b.X*.62,b.Y*.82,.77f);
                        mesh.Quad(left,right,innerB,innerA,teak*.72f);
                        mesh.Triangle(At(0,0,.77f),innerA,innerB,teak*.49f);
                    }
                }
                foreach(var seat in ShipBoatDeck.Seats(fitting.kind))
                    mesh.Box(At(0,seat.Y,1.37f),new(width*(float)seat.Span,len*.027f,.09f),teak*1.52f);
                if(launch)
                {
                    // A low machinery cover and a single stack suggest steam propulsion.
                    // Keep both cockpits open without inventing a vessel-specific cabin.
                    Ellipse(mesh,At(0,.06,.76f),width*.31f,len*.17f,1.06f,ivory*.75f);
                    mesh.Cylinder(At(0,.07,1.82f),.19f,1.25f,iron,10);
                }
            }
            var xAxis=new Vector3(c,-sn,0)*(float)(fitting.width/template.width);
            var yAxis=new Vector3(sn,c,0)*(float)(fitting.length/template.length);
            var zAxis=up*(float)(fitting.height/template.height);
            var v=mesh.Vertices;
            Vector3 Point(int j)=>pos+xAxis*v[j]+yAxis*v[j+1]+zAxis*v[j+2];
            for(int j=0;j<v.Count;j+=27)
                target.Triangle(Point(j),Point(j+9),Point(j+18),new(v[j+3],v[j+4],v[j+5]));
            if(fitting.IsBoat)
            {
                // Match the projected bounds of the rotated boat's shadow ellipse.
                float w=(float)fitting.width,l=(float)fitting.length;
                ShadeVolumes.Add((pos,new(MathF.Sqrt(w*w*c*c+l*l*sn*sn),
                    MathF.Sqrt(l*l*c*c+w*w*sn*sn),1.75f*zAxis.Z),true,null));
            }
        }
        void StowedBoats(NavalMesh mesh,ShipGraphicPart roof,Vector3 center,float w,float l)
        {
            var wood=new Vector3(.25f,.125f,.047f);
            var iron=new Vector3(.13f,.16f,.17f);
            foreach(int side in new[]{-1,1})
            foreach(float station in new[]{-.16f,0,.16f})
            {
                var pos=center+new Vector3(side*w*.33f,station*l,0);
                if(Layout.Parts.Any(s=>s!=roof && s.Z+s.Height>pos.Z+.05 && s.Z<pos.Z+2.6 &&
                    Math.Abs(s.X*beam-pos.X)<Math.Max(s.Width,s.WingWidth)*beam*.5+1.45 &&
                    Math.Abs(s.Y*length-pos.Y)<s.Length*length*.5+4.4))continue;
                foreach(int end in new[]{-1,1})
                {
                    var cradle=pos+new Vector3(0,end*2.35f,0);
                    mesh.Box(cradle+Vector3.UnitZ*.21f,new(1.5f,.25f,.42f),iron);
                    var foot=cradle+Vector3.UnitX*side*1.12f;
                    var elbow=foot+Vector3.UnitZ*2.05f;
                    Rod(mesh,foot,elbow,.065f,iron);
                    Rod(mesh,elbow,cradle+Vector3.UnitZ*2.42f,.065f,iron);
                }
                Vector3 Edge(int i,float scale,float z)
                {
                    float a=i*MathF.PI/8;
                    return pos+new Vector3(MathF.Cos(a)*scale,MathF.Sin(a)*4*scale,z);
                }
                for(int i=0;i<16;i++)
                {
                    var a=Edge(i,1,1.22f);var b=Edge(i+1,1,1.22f);
                    mesh.Quad(Edge(i,.78f,.38f),Edge(i+1,.78f,.38f),b,a,new(.64f,.58f,.44f));
                    mesh.Triangle(pos+Vector3.UnitZ*.85f,a,b,wood*.44f);
                }
                for(int i=-1;i<=1;i++)
                    mesh.Box(pos+new Vector3(0,i*1.6f,1.16f),new(1.68f,.28f,.09f),wood);
                ShadeVolumes.Add((pos,new(2,8,1.22f),true,null));
                break;
            }
        }
        void HullTorpedoPorts(NavalMesh mesh,ShipGraphicPart part)
        {
            var broadside=part.DirectionX!=0;
            var sign=Math.Sign(broadside?part.DirectionX:part.DirectionY);
            var dark=new Vector3(.07f,.09f,.10f);
            var rim=new Vector3(.39f,.43f,.46f);
            for(var tube=0;tube<part.Barrels;tube++)
            {
                var center=(tube-(part.Barrels-1)*.5)*part.TubeSpacing;
                Vector3 Point(double radius,int segment)
                {
                    var angle=segment*Math.PI/8;
                    var offset=center+radius*part.Caliber*.5*Math.Cos(angle);
                    var along=broadside?part.Y+offset/length:part.X+offset/beam;
                    var z=part.Z+radius*part.Height*.5*Math.Sin(angle);
                    var (x,y)=Layout.HullPortPosition(broadside,sign,along,z);
                    return ShapeHullEnds(new((float)(x*beam+.025*part.DirectionX),(float)(y*length+.025*part.DirectionY),(float)z));
                }
                var hub=Point(0,0);
                var winding=broadside?sign:-sign;
                for(var i=0;i<16;i++)
                {
                    var a=i*winding; var b=(i+1)*winding;
                    mesh.Triangle(hub,Point(.82,a),Point(.82,b),dark);
                    mesh.Quad(Point(.82,a),Point(1,a),Point(1,b),Point(.82,b),rim);
                }
            }
        }
        float[] Weapon(ShipGraphicPart p,float width,float length,float height,int barrelFilter=-1)
        {
            var m=new NavalMesh(); var grey=paint.Upper*.93f; var dark=new Vector3(.12f,.15f,.17f);
            var gun=p.Kind==ShipGraphicPartKind.Gun;
            if(!gun)
            {
                var diameter=(float)p.Caliber;var axis=(float)p.Height;
                if(barrelFilter<0)
                {
                    if(p.Trainable)m.Cylinder(Vector3.Zero,Math.Max(.35f,width*.6f),.18f,grey,24);
                    m.Box(new(0,0,(axis-diameter/2)/2),new(Math.Max(width,.4f),.35f,Math.Max(.1f,axis-diameter/2)),grey);
                }
                if(barrelFilter!=-2)
                    for(var i=0;i<p.Barrels;i++)
                    {
                        if(barrelFilter>=0 && barrelFilter!=i)continue;
                        var offset=(i-(p.Barrels-1)/2f)*(float)p.TubeSpacing;
                        var angle=(i-(p.Barrels-1)/2f)*(float)p.TubeSplay*MathF.PI/180;
                        TorpedoTube(m,offset,angle,(float)p.BarrelStart,(float)p.BarrelLength,diameter,axis,grey,dark);
                    }
                return m.Vertices.ToArray();
            }
            if(gun && barrelFilter<0)
            {
                switch(p.Appearance)
                {
                    case ShipGunAppearance.Turret:
                        if(!p.FixedHousing) TurretHouse(m,width,length,height,grey,p.HousingShape); break;
                    case ShipGunAppearance.FixedMount:
                        break; // The carriage belongs to the static geometry.
                    case ShipGunAppearance.Casemate:
                        // The curved shield turns inside the fixed dark opening and stays put during recoil.
                        var socketRadius=Math.Min(width,length)*.15f;
                        for(var i=0;i<p.Barrels;i++)
                        {
                            var x=(i-(p.Barrels-1)/2f)*width/Math.Max(2,p.Barrels+1);
                            m.Cylinder(new(x,0,height*.39f),socketRadius,height*.53f,grey,16);
                        }
                        break;
                    case ShipGunAppearance.Shield:
                        m.Cylinder(Vector3.Zero,width*.25f,height*.65f,grey,10);
                        m.Box(new(0,length*.15f,height*.65f),new(width,.15f,height),grey); break;
                    case ShipGunAppearance.HoodedShield:
                        m.Cylinder(Vector3.Zero,width*.23f,height*.55f,dark,12);
                        // Open-ended hood: two cheeks, bevelled shoulders and a narrow roof.
                        // The hood trains with the gun while the loading shelter stays on deck.
                        var profile=new (float X,float Z)[]{(-.5f,.13f),(-.5f,.72f),(-.35f,1f),(.35f,1f),(.5f,.72f),(.5f,.13f)};
                        Vector3 HoodPoint(int i,bool front,bool inside)
                        {
                            var (x,z)=profile[i];
                            return new(x*width*(front?.82f:1f)*(inside?.94f:1f),
                                (front?.5f:-.5f)*length,z*height*(front?.94f:1f)-(inside?.035f:0));
                        }
                        for(int i=1;i<profile.Length;i++)
                        {
                            var a=HoodPoint(i-1,false,false);var b=HoodPoint(i,false,false);
                            var c=HoodPoint(i,true,false);var d=HoodPoint(i-1,true,false);
                            var ai=HoodPoint(i-1,false,true);var bi=HoodPoint(i,false,true);
                            var ci=HoodPoint(i,true,true);var di=HoodPoint(i-1,true,true);
                            m.Quad(a,b,c,d,grey);m.Quad(di,ci,bi,ai,grey*.62f);
                            m.Quad(b,a,ai,bi,grey);m.Quad(d,c,ci,di,grey);
                        }
                        break;
                    default:
                        m.Cylinder(Vector3.Zero,width*.2f,height*.7f,grey,10); break;
                }
            }
            var barrel=(float)p.BarrelLength;
            var spacing=width/Math.Max(2,p.Barrels+1);
            for(var i=0;i<p.Barrels;i++)
            {
                if(barrelFilter==-2 || (barrelFilter>=0 && barrelFilter!=i))continue;
                var x=(i-(p.Barrels-1)/2f)*spacing;
                if(gun) GunBarrel(m,new(x,(float)p.BarrelStart,height*(p.Appearance==ShipGunAppearance.Turret?.5f:.7f)),barrel,(float)p.Caliber,dark,(float)(ShipGraphicLayoutBuilder.VisibleBarrelStart(p,length)-p.BarrelStart));
                else m.Box(new(x,barrel*.42f,.2f),new(.45f,barrel,.45f),dark);
            }
            return m.Vertices.ToArray();
        }
        static void CasemateHousing(NavalMesh mesh,Vector3 pos,float width,float length,float height,Vector3 armor)
        {
            // A recessed horizontal opening between a fixed sill and roof. The hull hides the inboard half.
            var recess=new Vector3(.09f,.12f,.14f);
            const int sides=24;
            (float Radius,float Z,Vector3 Wall)[] rings=[
                (.48f,0,armor),(.5f,.34f,armor),(.43f,.34f,recess),
                (.43f,.94f,recess),(.5f,.94f,armor),(.49f,1,armor)];
            Vector3 Rim(int i,int ring)
            {
                var a=(i%sides)*2*MathF.PI/sides;
                var (radius,z,_)=rings[ring];
                return pos+new Vector3(MathF.Cos(a)*width*radius,MathF.Sin(a)*length*radius,z*height);
            }
            for(var i=0;i<sides;i++)
            {
                var j=i+1;
                for(var r=0;r<rings.Length-1;r++)
                    mesh.Quad(Rim(i,r),Rim(j,r),Rim(j,r+1),Rim(i,r+1),rings[r].Wall);
                mesh.Triangle(pos+Vector3.UnitZ*height,Rim(i,rings.Length-1),Rim(j,rings.Length-1),armor);
                mesh.Triangle(pos,Rim(j,0),Rim(i,0),armor);
            }
        }
        static void TorpedoTube(NavalMesh mesh,float offset,float angle,float start,float length,float diameter,float axis,Vector3 color,Vector3 dark)
        {
            // Eight radial faces keep thin tubes legible in line art, as with gun barrels.
            const int sides=8;
            var c=MathF.Cos(angle);var s=MathF.Sin(angle);
            Vector3 Point(float y,float radius,int i)
            {
                var a=i*(2 * MathF.PI)/sides;var x=MathF.Cos(a)*radius;
                return new(offset+x*c+y*s,-x*s+y*c,axis+MathF.Sin(a)*radius);
            }
            var rings=new (float Y,float R)[]{(start,diameter*.5f),(start+.08f,diameter*.5f),
                (start+.08f,diameter*.54f),(start+.15f,diameter*.54f),(start+.15f,diameter*.5f),
                (start+length-.15f,diameter*.5f),(start+length-.15f,diameter*.54f),
                (start+length,diameter*.54f),(start+length,diameter*.42f),(start+length-.12f,diameter*.42f)};
            for(var i=0;i<sides;i++)
            {
                for(var r=0;r<rings.Length-1;r++)mesh.Quad(Point(rings[r].Y,rings[r].R,i),Point(rings[r+1].Y,rings[r+1].R,i),Point(rings[r+1].Y,rings[r+1].R,i+1),Point(rings[r].Y,rings[r].R,i+1),color);
                mesh.Triangle(Point(start,0,0),Point(start,diameter*.5f,i+1),Point(start,diameter*.5f,i),color);
                mesh.Triangle(Point(start+length-.12f,0,0),Point(start+length-.12f,diameter*.42f,i),Point(start+length-.12f,diameter*.42f,i+1),dark);
            }
        }
        // A low armoured gunhouse with a broad front, bevelled corners and sloped sides.
        // Its fixed circular barbette is generated in the static hull mesh.
        static void TurretHouse(NavalMesh mesh,float width,float length,float height,Vector3 color,ShipGunHousingShape shape)
        {
            var outline=ShipGraphicLayoutBuilder.HousingOutline(shape).Select(p=>new Vector2((float)p.X,(float)p.Y)).ToArray();
            var taper=shape==ShipGunHousingShape.Circular?.96f:.88f;
            for(var i=0;i<outline.Length;i++)
            {
                var a=outline[i];var b=outline[(i+1)%outline.Length];
                var bottomA=new Vector3(a.X*width,a.Y*length,0);
                var bottomB=new Vector3(b.X*width,b.Y*length,0);
                var topA=new Vector3(bottomA.X*taper,bottomA.Y*taper,height);
                var topB=new Vector3(bottomB.X*taper,bottomB.Y*taper,height);
                mesh.Quad(bottomA,bottomB,topB,topA,color);
                mesh.Triangle(new(0,0,height),topA,topB,color);
            }
        }
        // Axial rings share vertices so contour adjacency hides triangulation seams.
        // Exterior diameters are schematic multiples of bore, independent of mount count.
        static void GunBarrel(NavalMesh mesh,Vector3 origin,float length,float caliber,Vector3 color,float clip)
        {
            var original=new[]{(T:0f,R:1.5f),(T:.2f,R:1.4f),(T:.6f,R:.9f),(T:1f,R:.7f)};
            var cut=Math.Clamp(clip/length,0,.99f);
            var segment=Enumerable.Range(0,3).First(i=>cut<=original[i+1].T);
            var a=original[segment];var b=original[segment+1];
            var radius=a.R+(b.R-a.R)*(cut-a.T)/(b.T-a.T);
            var stations=new[]{(T:cut,R:radius)}.Concat(original.Where(p=>p.T>cut)).ToArray();
            // Eight facets retain readable edges for small barrels in line-art views.
            const int sides=8;
            Vector3 Point(int ring,int side)
            {
                var a=(side%sides)*(2 * MathF.PI)/sides;
                return origin+new Vector3(MathF.Cos(a)*caliber*stations[ring].R,length*stations[ring].T,
                    MathF.Sin(a)*caliber*stations[ring].R);
            }
            for(var i=0;i<sides;i++)
            {
                for(var r=0;r<stations.Length-1;r++)
                    mesh.Quad(Point(r,i),Point(r+1,i),Point(r+1,i+1),Point(r,i+1),color);
                mesh.Triangle(origin+new Vector3(0,length*cut,0),Point(0,i),Point(0,i+1),color);
                mesh.Triangle(origin+new Vector3(0,length,0),Point(stations.Length-1,i+1),Point(stations.Length-1,i),color);
            }
        }
        static void Funnel(NavalMesh mesh,Vector3 foot,Vector3 collar,Vector3 outlet,float width,float length,Vector3 body)
        {
            // Join the barrel to the wider cap at its lower lip. Only the outlet has a top face.
            const int sides=16;
            var black=new Vector3(.026f,.029f,.032f);
            Vector3 Radial(int i)
            {
                float angle=(i%sides)*2*MathF.PI/sides;
                return new(MathF.Cos(angle)*width,MathF.Sin(angle)*length,0);
            }
            for(int i=0;i<sides;i++)
            {
                var a=Radial(i);var b=Radial(i+1);
                var innerA=collar+a*.5f;var innerB=collar+b*.5f;
                var outerA=collar+a*.516f;var outerB=collar+b*.516f;
                var topA=outlet+a*.516f;var topB=outlet+b*.516f;
                mesh.Quad(foot+a*.5f,foot+b*.5f,innerB,innerA,body);
                mesh.Quad(innerA,innerB,outerB,outerA,black);
                mesh.Quad(outerA,outerB,topB,topA,black);
                mesh.Triangle(outlet,topA,topB,black);
            }
        }
        static void Ellipse(NavalMesh mesh,Vector3 position,float rx,float ry,float height,Vector3 color,float rake=0)
        {
            var m=new NavalMesh();m.Cylinder(Vector3.Zero,1,height,color,16);
            for(var i=0;i<m.Vertices.Count;i+=9)
            {
                var n=Vector3.Normalize(new Vector3(m.Vertices[i+6]/rx,m.Vertices[i+7]/ry,m.Vertices[i+8]-rake*m.Vertices[i+7]/ry));
                mesh.Vertices.AddRange([position.X+m.Vertices[i]*rx,position.Y+m.Vertices[i+1]*ry+rake*m.Vertices[i+2],position.Z+m.Vertices[i+2],color.X,color.Y,color.Z,n.X,n.Y,n.Z]);
            }
        }
        static void Rod(NavalMesh mesh,Vector3 start,Vector3 end,float radius,Vector3 color)
        {
            var delta=end-start;
            var lengthSquared=delta.LengthSquared();
            if(!float.IsFinite(lengthSquared)||lengthSquared<1e-10f)return;
            var forward=delta/MathF.Sqrt(lengthSquared);
            // Longitudinal rails can be parallel to Y. Use a nonparallel axis
            // so the cross section stays finite in both render and pick meshes.
            var reference=MathF.Abs(forward.Y)>.99f?Vector3.UnitX:Vector3.UnitY;
            var right=Vector3.Normalize(Vector3.Cross(forward,reference));
            var up=Vector3.Cross(right,forward);
            Vector3 Offset(int i)=>radius*(right*MathF.Cos(i*MathF.PI/4)+up*MathF.Sin(i*MathF.PI/4));
            for(var i=0;i<8;i++)mesh.Quad(start+Offset(i),start+Offset(i+1),end+Offset(i+1),end+Offset(i),color);
        }
        internal void UpdatePose(ShipLog ship,Span<double> angles,AbstractMountStatusRecord[] states)
        {
            for(var i=0;i<weapons.Count;i++)
            {
                var part=weapons[i].Part;var binding=weaponBindings[i];ShipLog target=null;
                if(part.Kind==ShipGraphicPartKind.Gun || binding.CanTrain) target=states[i]?.GetFiringTarget();
                angles[i]=ShipGraphicLayoutBuilder.ResolveDirection(part,binding.Record,ShipDetailRenderer.GetTargetDirectionRelativeToBow(ship,target));
            }
        }
        internal (Vector3 Offset,Vector3 Direction) Muzzle(int index,int barrel,double angle,double heading)
        {
            var w=weapons[index];var p=w.Part;
            var spacing=(float)p.Width*beam/Math.Max(2,p.Barrels+1);
            var tip=new Vector3((barrel-(p.Barrels-1)/2f)*spacing,(float)(p.BarrelStart+p.BarrelLength),
                (float)p.Height*(p.Appearance==ShipGunAppearance.Turret?.5f:.7f));
            var a=(float)((heading+angle)*Math.PI/180);var h=(float)(heading*Math.PI/180);
            var body=new NavalSceneInstance([],Vector3.Zero,MathF.Cos(h),MathF.Sin(h));
            var gun=new NavalSceneInstance([],body.Transform(w.Origin),MathF.Cos(a),MathF.Sin(a));
            return (gun.Transform(tip),new(MathF.Sin(a),MathF.Cos(a),0));
        }
        internal float[] Prepared(ShipClassPlaceholderRenderInput pose,bool destroyed,bool white)
        {
            var result=new List<float>(destroyed?hullPrepared:staticPrepared);
            if(!destroyed)
                foreach(var w in weapons) Append(result,w.Prepared,w.Origin,ShipGraphicLayoutBuilder.Direction(w.Part,pose),MeijiPolitics.Rendering.SketchMesh.Stride);
            if(white)
                for(var i=0;i<result.Count;i+=MeijiPolitics.Rendering.SketchMesh.Stride)
                    if(result[i+3]==.30f) {result[i+3]=.72f;result[i+4]=.74f;result[i+5]=.71f;}
            return result.ToArray();
        }
        internal float[] Raw(Func<ShipGraphicPart,bool> highlighted=null)
        {
            var result=hullRaw.Concat(structureRaw).ToList();
            foreach(var range in structureRanges.Where(r=>highlighted?.Invoke(r.Part)==true))
                for(var i=hullRaw.Count+range.Start;i<hullRaw.Count+range.Start+range.Count;i+=9){result[i+3]=.2f;result[i+4]=.95f;result[i+5]=.85f;}
            foreach(var w in weapons)
            {
                var start=result.Count;
                Append(result,w.Raw,w.Origin,ShipGraphicLayoutBuilder.Direction(w.Part,input),9);
                if(highlighted?.Invoke(w.Part)==true)
                    for(var i=start;i<result.Count;i+=9){result[i+3]=.2f;result[i+4]=.95f;result[i+5]=.85f;}
            }
            return result.ToArray();
        }
        static void Append(List<float> output,float[] source,Vector3 pos,double degrees,int stride)
        {
            var a=(float)(degrees*Math.PI/180);var c=MathF.Cos(a);var s=MathF.Sin(a);
            for(var i=0;i<source.Length;i+=stride)
            {
                output.AddRange([pos.X+source[i]*c+source[i+1]*s,pos.Y-source[i]*s+source[i+1]*c,pos.Z+source[i+2],source[i+3],source[i+4],source[i+5]]);
                for(var n=6;n<stride;n+=3) output.AddRange([source[i+n]*c+source[i+n+1]*s,-source[i+n]*s+source[i+n+1]*c,source[i+n+2]]);
            }
        }
    }
}
