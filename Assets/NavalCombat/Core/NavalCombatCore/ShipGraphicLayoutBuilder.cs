using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Deterministic physical layout; no canvas, glyph scale or per-ship target state.</summary>
public static class ShipGraphicLayoutBuilder
{
    // Lower ring of the waterline mesh, in metres (Z) and fractions of the upper ring (XY).
    public const double HullBottomZ = -.3, HullBottomBeamScale = .9, HullBottomLengthScale = .99;
    public static ShipGraphicParameters EditableParameters(ShipClassPlaceholderRenderInput input)
    {
        var layout=Build(input);
        ShipGraphicStructure BoundSource(ShipGraphicPart part) => part.OutlineControlIndices==null?null:part.SourceStructure;
        return new ShipGraphicParameters
        {
            source=input.graphicParameters?.source??"",notes=input.graphicParameters?.notes??"",
            freeboard=layout.Freeboard,bowFullness=input.graphicParameters?.bowFullness??1,sternFullness=input.graphicParameters?.sternFullness??.65,
            hullDeckMaterial=layout.HullDeckMaterial,
            addHullRails=layout.AddHullRails,
            hullHalfOutline=input.graphicParameters?.hullHalfOutline?.ToArray(),
            insetDeckHalfOutline=input.graphicParameters?.insetDeckHalfOutline?.ToArray(),
            stemProjection=input.graphicParameters?.stemProjection??0,
            sternProjection=input.graphicParameters?.sternProjection??0,
            waterlineToDeckBeam=layout.WaterlineToDeckBeam,
            replaceStructures=true,mainBridgeId=layout.MainBridgeId,
            structures=layout.Parts.Where(p=>p.Kind is ShipGraphicPartKind.Deck or ShipGraphicPartKind.Deckhouse or ShipGraphicPartKind.Bridge or ShipGraphicPartKind.Mast or ShipGraphicPartKind.Funnel)
                .Select(p=>new ShipGraphicStructure {objectId=p.StructureId,kind=p.Kind,x=p.X,y=p.Y,z=p.Z,width=BoundSource(p)?.width??p.Width,length=p.Length,height=p.Height,style=p.StructureStyle,topMaterial=p.TopMaterial,
                    halfOutline=(BoundSource(p)?.halfOutline??p.HalfOutline)?.ToArray(),windowBand=p.WindowBand,roofRail=p.RoofRail,screenedRail=p.ScreenedRail,forwardWindscreen=p.ForwardWindscreen,
                    fittings=p.Fittings?.Select(f=>f with {}).ToArray(),
                    wingWidth=p.WingWidth,crossbarWidth=p.CrossbarWidth,rakeDegrees=p.RakeDegrees}).ToList(),
            mounts=layout.Parts.Where(p=>p.Kind==ShipGraphicPartKind.Gun)
                .Select(p=>new ShipGraphicMountOverride {batteryId=p.BatteryId,mountRecordId=p.MountRecordId,
                    x=p.X,y=p.Y,z=p.Z,width=p.Width,length=p.Length,height=p.Height,barbetteDiameter=p.BarbetteDiameter,barrelLength=0,exposedBarrelLength=p.ExposedBarrelLength,restAngle=p.RestAngle,appearance=p.Appearance,housingShape=p.HousingShape,fixedHousing=p.FixedHousing}).ToList(),
            customObserver=input.graphicParameters?.customObserver??false,observerX=input.graphicParameters?.observerX??0,
            observerY=input.graphicParameters?.observerY??0,observerZ=input.graphicParameters?.observerZ??0
        };
    }
    public static (double Length, double Beam) Dimensions(ShipClassPlaceholderRenderInput input)
    {
        var small = input.type is PlaceholderShipType.Destroyer or PlaceholderShipType.TorpedoBoat or PlaceholderShipType.PatrolGunboat;
        return (Positive(input.lengthFoot * .3048, small ? 60 : 110), Positive(input.beamFoot * .3048, small ? 7 : 18));
    }
    static double Positive(double value, double fallback) => double.IsFinite(value) && value > 0 ? value : fallback;
    static double Finite(double value, double fallback = 0) => double.IsFinite(value) ? value : fallback;

    public static ShipGraphicParameters AutomaticHull(PlaceholderShipType type,double beamFoot)
    {
        bool torpedoCraft=type is PlaceholderShipType.Destroyer or PlaceholderShipType.TorpedoBoat;
        var beam=Positive(beamFoot*.3048,torpedoCraft || type==PlaceholderShipType.PatrolGunboat?7:18);
        return new ShipGraphicParameters {
            freeboard=type==PlaceholderShipType.LandBattery?2.4:Math.Max(1.5,beam*.22),
            hullDeckMaterial=type==PlaceholderShipType.Destroyer?ShipTopMaterial.Linoleum:
                type==PlaceholderShipType.TorpedoBoat?ShipTopMaterial.PaintedMetal:ShipTopMaterial.WoodDeck,
            addHullRails=torpedoCraft
        };
    }

    static bool SupportsMount(ShipGraphicPart surface,ShipGraphicPart mount)
    {
        // A deck step follows the centre. A roof must carry the central 70% of
        // both dimensions, even if there is a recess between the end stations.
        if(surface.Kind==ShipGraphicPartKind.Deck)return surface.Overlaps(mount.X,mount.Y);
        if(surface.Kind!=ShipGraphicPartKind.Deckhouse)return false;
        var offset=mount.X-surface.X;
        var edge=Math.Abs(offset)+mount.Width*.35;
        var x=surface.X+(offset<0?-edge:edge);
        var lo=mount.Y-mount.Length*.35;
        var hi=mount.Y+mount.Length*.35;
        if(!surface.Overlaps(x,lo) || !surface.Overlaps(x,hi))return false;
        if(surface.HalfOutline!=null)
            foreach(var station in surface.HalfOutline)
            {
                var y=surface.Y+station.y*surface.Length;
                if(lo<y && y<hi && station.x*surface.Width<edge)return false;
            }
        return true;
    }

    // Trim only the parallel sides of the generated central house. Keep the
    // ends under the bridges and release hull binding only across the recess.
    static (double Width,double ShoulderY) FitCentralHouse(ShipGraphicStructure house,
        List<(ShipGraphicPart Part,bool ManualHeight)> guns,double length,double beam)
    {
        var path=house.halfOutline;
        double halfWidth=house.width/2, aft=.5, fore=-.5;
        foreach(var (gun,manual) in guns)
        {
            if(manual || gun.X==0 || gun.Appearance==ShipGunAppearance.Casemate)continue;
            // Keep a small mount that belongs on a full-width roof there.
            if(gun.Appearance!=ShipGunAppearance.Turret && Math.Abs(gun.X)<house.width/2)continue;
            double radius=Math.Max(gun.BarbetteDiameter,Math.Max(gun.Width*beam,gun.Length*length))/2;
            double room=Math.Abs(gun.X)-(radius+.1)/beam;
            double y=(gun.Y-house.y)/house.length, span=(radius+.1)/(length*house.length);
            if(room<=0 || room>=house.width/2 || y+span<=path[1].y || y-span>=path[2].y)continue;
            halfWidth=Math.Min(halfWidth,room);
            aft=Math.Min(aft,y-span);
            fore=Math.Max(fore,y+span);
        }
        if(aft>=fore)return (house.width,0);

        double inset=halfWidth/house.width;
        const double shoulder=.04;
        var outline=new List<OutlineStation>();
        if(aft-shoulder>path[1].y)
        {
            outline.Add(path[0]);
            outline.Add(path[1]);
            outline.Add(new(.5,aft-shoulder));
            outline.Add(new(inset,aft));
        }
        else outline.Add(new(Math.Min(inset,path[0].x),-.5));
        if(fore+shoulder<path[2].y)
        {
            outline.Add(new(inset,fore));
            outline.Add(new(.5,fore+shoulder){followHull=path[1].followHull});
            outline.Add(path[2]);
            outline.Add(path[3]);
        }
        else outline.Add(new(Math.Min(inset,path[3].x),.5));
        house.halfOutline=outline.ToArray();
        return (halfWidth*2,(Math.Max(-aft,fore)+shoulder)*house.length);
    }

    // Use the same editable footprints and deck attachments as a hand-built model.
    // Width and station are hull fractions; a storey and its railings are in metres.
    static List<ShipGraphicStructure> DefaultStructures(ShipClassPlaceholderRenderInput input,double length,double beam,
        List<(ShipGraphicPart Part,bool ManualHeight)> guns)
    {
        var parts=new List<ShipGraphicStructure>();
        ShipGraphicStructure Add(string id,string name,ShipGraphicPartKind kind,double y,double width,
            double span,double height,ShipGraphicStructure parent=null)
        {
            var s=new ShipGraphicStructure {objectId="auto-"+id,name=new(){english=name},kind=kind,
                attachedToDeck=true,parentId=parent?.objectId??"",y=y,z=0,width=width,length=span,height=height};
            if(kind is ShipGraphicPartKind.Deck or ShipGraphicPartKind.Deckhouse)
                s.halfOutline=new[]{new OutlineStation(.36,-.5),new(.5,-.32),new(.5,.3),new(.33,.5)};
            parts.Add(s);
            return s;
        }
        void Mast(string id,double y,double height,ShipStructureStyle style)
        {
            var mast=Add(id,id=="foremast"?"Foremast":"Mainmast",ShipGraphicPartKind.Mast,y,.025,.004,height);
            mast.style=style;
            mast.crossbarWidth=.4;
        }
        void Funnel(int i,double y,double width,double height,ShipGraphicStructure casing)
        {
            var funnel=Add("funnel-"+i,"Funnel "+i,ShipGraphicPartKind.Funnel,y,width,width*beam/length,height,casing);
            funnel.style=ShipStructureStyle.RoundFunnel;
        }
        var type=input.type;
        bool torpedoCraft=type is PlaceholderShipType.Destroyer or PlaceholderShipType.TorpedoBoat;
        bool merchant=type is PlaceholderShipType.Transport or PlaceholderShipType.Repair or PlaceholderShipType.ArmedMerchantCruiser;
        bool capital=type is PlaceholderShipType.Battleship or PlaceholderShipType.Battlecruiser;
        bool early=input.extraShipType switch
        {
            NavalCombatCore.ExtraShipType.Ironclad or NavalCombatCore.ExtraShipType.Predreatought => true,
            NavalCombatCore.ExtraShipType.Dreadnought => false,
            _ => input.referenceYear>0 && input.referenceYear<1906
        };
        bool tinyBoat=type==PlaceholderShipType.TorpedoBoat && length<55;
        double storey=Math.Clamp(beam*.15,torpedoCraft?.85:1.45,2.45);
        var deckKind=ShipGraphicPartKind.Deck;
        var houseKind=ShipGraphicPartKind.Deckhouse;
        if(torpedoCraft)
        {
            var bow=Add("forecastle","Forecastle",deckKind,.34,1,.32,Math.Clamp(beam*.12,.42,1.5));
            bow.halfOutline=new[]{new OutlineStation(.44,-.5){followHull=true},new(0,.5)};
            bow.topMaterial=ShipTopMaterial.PaintedMetal;
            if(early || tinyBoat)bow.style=ShipStructureStyle.Turtleback;
            else bow.roofRail=true;
            var shelter=Add("wheelhouse","Steering shelter",houseKind,-.12,tinyBoat?.29:.38,.05,storey,bow);
            shelter.windowBand=!tinyBoat;
            if(!tinyBoat)
            {
                var platform=Add("compass","Compass platform",deckKind,0,.62,.056,.14,shelter);
                platform.roofRail=true;
                platform.topMaterial=ShipTopMaterial.NonSlip;
            }
            var casing=Add("casing","Machinery casing",houseKind,.015,.40,.26,Math.Clamp(beam*.08,.25,.7));
            int count=tinyBoat?1:input.speedKnots>=28?3:2;
            for(int i=0;i<count;i++)
                Funnel(i+1,(.5*(count-1)-i)*.077,.16,Math.Clamp(beam*.64,2,6),casing);
            Mast("foremast",.157,Math.Clamp(beam*1.6,4,15),ShipStructureStyle.PoleMast);
            if(!tinyBoat && length>55)Mast("mainmast",-.30,beam*1.25,ShipStructureStyle.PoleMast);
            return parts;
        }

        var mounts=input.batteryRecords.SelectMany(b=>b.mountLocationRecords).ToArray();
        bool sideBattery=mounts.Count(m=>m.casemate &&
            m.mountLocation is PlaceholderMountLocation.PortMidship or PlaceholderMountLocation.StarboardMidship)>=4;
        bool wingTurrets=input.batteryRecords.Any(b=>b.shellSizeInch>=6 &&
            b.mountLocationRecords.Any(m=>!m.casemate && m.barrels>=2 &&
                m.mountLocation is PlaceholderMountLocation.StarboardMidship or PlaceholderMountLocation.PortMidship));
        bool centralTurret=input.batteryRecords.Any(b=>b.shellSizeInch>=8 &&
            b.mountLocationRecords.Any(m=>m.mountLocation==PlaceholderMountLocation.Midship));
        bool flushBattery=sideBattery && !wingTurrets && !centralTurret &&
            (type==PlaceholderShipType.ArmoredCruiser || capital && early);
        double width=flushBattery?1:wingTurrets?.40:merchant?.60:.54;
        double baseHeight=merchant?storey:capital || type==PlaceholderShipType.ArmoredCruiser?storey*1.1:storey*.82;
        var forward=Add("deckhouse",flushBattery?"Central battery":"Deckhouse",houseKind,
            centralTurret?.15:0,width,centralTurret?.15:merchant?.31:.45,baseHeight);
        if(flushBattery)
            forward.halfOutline=new[]{new OutlineStation(.34,-.5),new(.5,-.36){followHull=true},new(.5,.36),new(.32,.5)};
        forward.topMaterial=ShipTopMaterial.WoodDeck;
        var after=centralTurret?Add("after-house","After deckhouse",houseKind,-.15,width,.15,baseHeight):forward;
        after.topMaterial=ShipTopMaterial.WoodDeck;
        var (roofWidth,shoulderY)=centralTurret?(width,0d):FitCentralHouse(forward,guns,length,beam);
        double funnelWidth=merchant?.15:.18;
        // Leave space for the centreline funnel and both edges of the berth.
        double available=(roofWidth-funnelWidth)*beam/2;
        double boatWidth=Math.Min(Math.Min(2.4,roofWidth*beam*.16),available-.2);
        if(!merchant && length>=55 && boatWidth>=.8)
        {
            var berth=centralTurret?after:forward;
            double boatX=Math.Max(roofWidth*beam*.32,(funnelWidth*beam+boatWidth)/2+.1);
            double boatLength=Math.Min(boatWidth*4.4,berth.length*length*.65);
            berth.fittings=new[]{-1,1}.Select(side=>new ShipDeckFitting {
                kind=ShipFittingKind.OpenBoat,x=side*boatX,width=boatWidth,
                length=boatLength,height=boatWidth*.48
            }).ToArray();
        }
        double bridgeY=merchant?.11:.17;
        var foundation=merchant?forward:Add("bridge-base","Bridge house",houseKind,bridgeY-forward.y,.38,.067,storey,forward);
        var wings=Add("bridge-wings","Navigating bridge",deckKind,merchant?bridgeY-forward.y:0,merchant?.66:.59,.076,.18,foundation);
        wings.roofRail=true;
        var wheelhouse=Add("wheelhouse","Wheelhouse",houseKind,.012,.29,.046,storey*.88,wings);
        wheelhouse.windowBand=true;
        wheelhouse.roofRail=capital && !early;
        if(merchant)
        {
            forward.windowBand=true;
            foreach(int end in new[]{-1,1})
            {
                var raised=Add(end>0?"forecastle":"poop",end>0?"Forecastle":"Poop deck",deckKind,end*.415,1,.17,storey*.65);
                raised.halfOutline=new[]{new OutlineStation(end>0?.4:0,-.5){followHull=true},new(end>0?0:.4,.5)};
                raised.roofRail=true;
            }
        }
        if(capital && !centralTurret)
        {
            var aft=Add("after-bridge","After bridge",houseKind,-.17,.36,.066,storey*.85,after);
            aft.windowBand=true;
            aft.roofRail=true;
        }
        var stations=merchant || (early && input.displacementTons<4500) || type==PlaceholderShipType.PatrolGunboat
            ? new[]{-.018} : (type is PlaceholderShipType.Battlecruiser or PlaceholderShipType.ArmoredCruiser || input.speedKnots>=23)
            ? new[]{.085,0,-.085} : new[]{.065,-.065};
        if(centralTurret)stations=new[]{.104,-.105};
        for(int i=0;i<stations.Length;i++)
        {
            var y=stations[i];
            var baseDeck=y<0?after:forward;
            // On a very narrow waist, keep the whole foot on the wider end.
            if(roofWidth<funnelWidth && y!=0)
                y=Math.Sign(y)*Math.Max(Math.Abs(y),shoulderY+funnelWidth*beam/(2*length));
            Funnel(i+1,y-baseDeck.y,y==0?Math.Min(roofWidth,funnelWidth):funnelWidth,Math.Clamp(beam*.58,3,15),baseDeck);
        }
        var mastStyle=capital && !early && input.referenceYear>=1906 ? ShipStructureStyle.TripodMast :
            merchant || type==PlaceholderShipType.PatrolGunboat ? ShipStructureStyle.PoleMast : ShipStructureStyle.Standard;
        // Merchant cargo masts stand on the open decks. Warship foremast stands abaft the bridge.
        Mast("foremast",merchant?.30:.126,Math.Clamp(beam*1.55,7,37),mastStyle);
        Mast("mainmast",merchant?-.31:-.20,Math.Clamp(beam*1.32,6,32),merchant?ShipStructureStyle.PoleMast:ShipStructureStyle.Standard);
        return parts;
    }

    // Only the runtime layout expands the outline. Use the same vertices and
    // straight segments as the shell mesh, including on a tumblehome hull.
    static int[] FollowHull(ShipClassGraphicLayout layout,double beam,double x,double y,double length,
        ref double width, ref OutlineStation[] controls)
    {
        const double epsilon=1e-7;
        if(Math.Abs(x)>epsilon || controls[^1].followHull)return null;
        var edge=layout.Hull.Take(layout.Hull.Count/2+1)
            .Select(v=>new OutlineStation(Math.Abs(layout.HullXAtDepth(v.X,v.Y,0)),v.Y)).ToArray();
        var points=new List<OutlineStation>();
        var indices=new int[controls.Length];
        int j=0;
        for(int i=0;i<controls.Length;i++)
        {
            var c=controls[i];
            var prev=i>0?controls[i-1]:default;
            indices[i]=points.Count;
            if(!c.followHull && !prev.followHull)
            {
                points.Add(new(c.x*width,c.y));
                continue;
            }
            double start=y+c.y*length;
            double inset=(c.followHull?c.insetMeters:prev.insetMeters)/beam;
            if(start<-.5-epsilon || start>.5+epsilon || !double.IsFinite(inset) || inset<0 ||
                (prev.followHull && c.followHull && prev.insetMeters!=c.insetMeters))return null;
            while(j+2<edge.Length && edge[j+1].y<=start)j++;
            var a=edge[j];var b=edge[j+1];
            double t=Math.Clamp((start-a.y)/(b.y-a.y),0,1);
            var wall=c.followHull?c.bulwarkHeight:0;
            if(!double.IsFinite(wall)||wall<0||wall>10)return null;
            points.Add(new(a.x+(b.x-a.x)*t-inset,c.y){bulwarkHeight=wall});
            if(!c.followHull)continue;
            double end=y+controls[i+1].y*length;
            double projection=c.sponsonProjection;
            if(end>.5+epsilon || end-start<=epsilon || !double.IsFinite(projection) || projection<0)return null;
            int k=j+1;
            // Merge the hull corners with eight chords of a shallow parabolic arc.
            // Both ends meet the ordinary deck edge, including on a tapered hull.
            int chord=1;
            while(true)
            {
                double hullY=k<edge.Length?edge[k].y:double.PositiveInfinity;
                double arcY=projection>0 && chord<8?start+(end-start)*chord/8:double.PositiveInfinity;
                double station=Math.Min(hullY,arcY);
                if(station>=end-epsilon)break;
                if(station>start+epsilon)
                {
                    var lower=edge[k-1];var upper=edge[k];
                    double hullX=lower.x+(upper.x-lower.x)*(station-lower.y)/(upper.y-lower.y);
                    double f=(station-start)/(end-start);
                    double offset=4*f*(1-f)*projection/beam;
                    points.Add(new(hullX-inset+offset,(station-y)/length){bulwarkHeight=wall});
                }
                if(hullY<=station+epsilon)k++;
                if(arcY<=station+epsilon)chord++;
            }
        }
        // Re-normalize both bound and free points without moving the latter.
        var expanded=Math.Max(width,2*points.Max(p=>p.x));
        var path=points.Select(p=>new OutlineStation(p.x/expanded,p.y){bulwarkHeight=p.bulwarkHeight}).ToArray();
        if(!ShipGraphicPart.ValidOutline(path))return null;
        width=expanded;
        controls=path;
        return indices;
    }

    public static ShipClassGraphicLayout Build(ShipClassPlaceholderRenderInput input)
    {
        var (length, beam) = Dimensions(input);
        var p = input.graphicParameters;
        var landBattery = input.type == PlaceholderShipType.LandBattery;
        var hull=p??AutomaticHull(input.type,input.beamFoot);
        var deck=Positive(hull.freeboard,landBattery?2.4:Math.Max(1.5,beam*.22));
        var result=new ShipClassGraphicLayout {Freeboard=deck,HullDeckMaterial=hull.hullDeckMaterial,AddHullRails=hull.addHullRails};
        if(p!=null)
        {
            if(p.waterlineToDeckBeam>=.5 && p.waterlineToDeckBeam<=2)
                result.WaterlineToDeckBeam=p.waterlineToDeckBeam;
            else result.Warnings.Add("Invalid waterline to deck beam ratio. Using default hull section.");
        }
        var bow = Math.Clamp(Positive(p?.bowFullness ?? 1, 1), .4, 2);
        var stern = Math.Clamp(Positive(p?.sternFullness ?? .65, .65), .2, 1.5);
        var curve=ShipHullOutline.Valid(p?.hullHalfOutline)?new ShipHullOutline(p.hullHalfOutline):null;
        if(curve==null && p?.hullHalfOutline!=null)result.Warnings.Add("Invalid hull outline. Using automatic shape.");
        double Breadth(double y) => curve!=null ? curve.Breadth(y) : y > .15 ? .5 * Math.Pow(Math.Max(0, (.5-y)/.35), bow * .65)
            : y < -.28 ? .5 * Math.Pow(Math.Max(0,1-Math.Pow((-y-.28)/.22,2)),stern*.75) : .5;
        var stations=curve?.Samples.Select(v=>v.y).ToArray() ?? Enumerable.Range(0,17).Select(i=>-.5+.22*(1-Math.Cos(i*Math.PI/32)))
            .Concat(Enumerable.Range(1,40).Select(i=>-.28+.78*i/40)).ToArray();
        if(p?.insetDeckHalfOutline!=null)
        {
            if(ShipHullOutline.Valid(p.insetDeckHalfOutline,false))
            {
                result.InsetDeck=new ShipHullOutline(p.insetDeckHalfOutline,false);
                stations=stations.Concat(result.InsetDeck.Samples.Select(v=>v.y))
                    .GroupBy(y=>Math.Round(y,7)).Select(group=>group.First()).OrderBy(y=>y).ToArray();
            }
            else result.Warnings.Add("Invalid inset deck outline. Using uniform hull section.");
        }
        if (landBattery)
        {
            // A clipped earthwork footprint shared by the plan and the 3D model.
            result.Hull.AddRange(new (double, double)[] {
                (-.34,-.5), (-.5,-.32), (-.5,.32), (-.34,.5),
                (.34,.5), (.5,.32), (.5,-.32), (.34,-.5)
            });
        }
        else
        {
            foreach(var y in stations) result.Hull.Add((-Breadth(y),y));
            foreach(var y in stations.Skip(1).SkipLast(1).Reverse()) result.Hull.Add((Breadth(y),y));
        }
        var entries = new List<(PlaceholderMountRenderRecord Record,int Battery,int RecordIndex,double Caliber,string BatteryId)>();
        for(var b=0;b<input.batteryRecords.Count;b++)
            for(var r=0;r<input.batteryRecords[b].mountLocationRecords.Count;r++)
                entries.Add((input.batteryRecords[b].mountLocationRecords[r],b,r,input.batteryRecords[b].shellSizeInch,input.batteryRecords[b].objectId ?? ""));
        // Horizontal placement is independent of the superstructure. Fit generated roofs
        // around the actual footprints before deciding which surface supports each part.
        var guns = new List<(ShipGraphicPart Part,bool ManualHeight)>(entries.Count);
        var used = new HashSet<ShipGraphicMountOverride>();
        var elevated = new List<(int Upper,int Lower)>();
        var partIndex = new Dictionary<(int,int),int>();
        var shoreStations = new Dictionary<(int,int),(double X,double Y)>();
        if (landBattery && entries.Count > 0)
        {
            int columns = (int)Math.Ceiling(Math.Sqrt(entries.Count * beam / length));
            columns = Math.Max(1, Math.Min(entries.Count, columns));
            int rows = (entries.Count + columns - 1) / columns;
            for (int i = 0; i < entries.Count; i++)
            {
                int row = i / columns, count = Math.Min(columns, entries.Count - row * columns);
                shoreStations[(entries[i].Battery, entries[i].RecordIndex)] =
                    (((i % columns + .5) / count - .5) * .76, (.5 - (row + .5) / rows) * .76);
            }
        }
        foreach(var group in entries.GroupBy(e=>e.Record.mountLocation))
        {
            var placements=landBattery ? group.ToDictionary(e=>(e.Battery,e.RecordIndex), e=>shoreStations[(e.Battery,e.RecordIndex)].Y) : PlaceGuns(group.Select(e=>
                new GunPlacement(e.Battery,e.RecordIndex,e.Record,e.Caliber,
                    p?.mounts.FirstOrDefault(o=>!o.automaticPosition && !string.IsNullOrEmpty(e.Record.objectId) && o.batteryId==e.BatteryId && o.mountRecordId==e.Record.objectId))),length,beam,result.Warnings);
            // Resolve links by stable IDs, independent of XML record order.
            var ordered = new List<((int,int) Upper,(int,int) Lower)>();
            var status = new Dictionary<(int,int),bool>();
            bool Visit(int b,int r)
            {
                if (status.TryGetValue((b,r),out bool valid)) return valid;
                status[(b,r)]=false; // also breaks cycles
                var record=input.batteryRecords[b].mountLocationRecords[r];
                var id=record.superfiresOverMountId;
                if (!string.IsNullOrEmpty(id))
                {
                    var targets=group.Where(t=>t.Battery==b && t.Record.objectId==id).ToArray();
                    if (targets.Length!=1 || !Visit(b,targets[0].RecordIndex))
                    {
                        result.Warnings.Add("Invalid superfiring link: "+record.objectId);
                        return false;
                    }
                    ordered.Add(((b,r),(b,targets[0].RecordIndex)));
                }
                return status[(b,r)]=true;
            }
            foreach(var e in group)
                if (!string.IsNullOrEmpty(e.Record.superfiresOverMountId)) Visit(e.Battery,e.RecordIndex);

            // Order existing slots from the outside in; never move authored XY.
            bool ManualXY((int b,int r) key) => p?.mounts.Any(o=>!o.automaticPosition &&
                o.batteryId==input.batteryRecords[key.b].objectId &&
                o.mountRecordId==input.batteryRecords[key.b].mountLocationRecords[key.r].objectId)==true;
            for (int pass=0;pass<ordered.Count;pass++)
                foreach(var (upper,lower) in ordered)
                {
                    if (ManualXY(upper) || ManualXY(lower)) continue;
                    if (Math.Abs(placements[upper])>Math.Abs(placements[lower]))
                        (placements[upper],placements[lower])=(placements[lower],placements[upper]);
                }
            foreach(var e in group)
            {
                var (x,_)=Position(e.Record.mountLocation,0,1);
                var y=placements[(e.Battery,e.RecordIndex)];
                var caliber=Positive(e.Caliber,.1)*.0254;
                if (landBattery) x=shoreStations[(e.Battery,e.RecordIndex)].X;
                var style=landBattery ? ShipGunAppearance.Open : DefaultAppearance(e.Caliber,e.Record);
                var size=GunSize(e.Caliber,e.Record.barrels,beam,style);
                var width=size.Width;
                var o=p?.mounts.FirstOrDefault(o=>!string.IsNullOrEmpty(e.Record.objectId) && o.batteryId==e.BatteryId && o.mountRecordId==e.Record.objectId);
                if(o!=null) used.Add(o);
                var rest=o==null ? DefaultAngle(e.Record) : Finite(o.restAngle);
                var angle=rest*Math.PI/180;
                var actualWidth=o==null?width:Positive(o.width,width/beam)*beam;
                var actualLength=o==null?size.Length:Positive(o.length,size.Length/length)*length;
                var appearance=o?.appearance??style;
                var baseDiameter=Positive(o?.barbetteDiameter??0,appearance==ShipGunAppearance.Turret?actualWidth*1.08:0);
                var height=Positive(o?.height??0,GunSize(e.Caliber,e.Record.barrels,beam,appearance).Height);
                bool manualXY=o!=null&&!o.automaticPosition;
                if(manualXY){x=Finite(o.x);y=Finite(o.y);}
                var z=deck;
                if(appearance==ShipGunAppearance.Casemate && x!=0)
                {
                    // One battery deck below the weather deck, with clearance above the waterline on low hulls.
                    z=deck-Math.Min(Math.Max(2.4,height+.25),deck*.65);
                    var depth=(deck-(z+height*.5))/(deck-HullBottomZ);
                    var station=y/(1-depth*(1-HullBottomLengthScale));
                    var side=result.HullXAtDepth(Breadth(station),station,depth);
                    // The fixed housing spans X in ship axes. Bury most of it and leave its outer face exposed.
                    if(!manualXY)x=Math.Sign(x)*Math.Max(0,side-actualWidth*.25/beam);
                }
                else
                {
                    // At arbitrary training angles either footprint axis can face the hull edge.
                    if(!landBattery && !manualXY && x!=0) x=Math.Sign(x)*Math.Min(Math.Abs(x),Math.Max(0,result.HullXAtDepth(Breadth(y),y,0)-Math.Max(baseDiameter,Math.Max(actualWidth,actualLength))/beam*.5));
                }
                (double X,double Y) pivot=(0,0);
                if(appearance==ShipGunAppearance.Casemate)
                    pivot=x!=0 ? (Math.Sign(x)*actualWidth*.38,0) : (0,Math.Sign(y)*actualLength*.38);
                var barrelTotal=Positive(o?.barrelLength??0,caliber*Positive(input.batteryRecords[e.Battery].barrelLengthCalibers,30));
                var start=-Math.Min(barrelTotal*.2,actualWidth*.35);
                var face=appearance switch {
                    ShipGunAppearance.Turret=>actualLength*.47,
                    ShipGunAppearance.Shield=>actualLength*.15+.075,
                    ShipGunAppearance.HoodedShield=>actualLength*.5,
                    ShipGunAppearance.Casemate=>(x!=0?actualWidth:actualLength)*.5,
                    _=>0d
                };
                var exposed=Positive(o?.exposedBarrelLength??0,Math.Max(caliber,barrelTotal+start-face));
                barrelTotal=face+exposed-start;
                var pivotDepth=Math.Abs(pivot.X)+Math.Abs(pivot.Y);
                bool manualHeight=o!=null && !o.AutomaticHeight && double.IsFinite(o.z);
                if(manualHeight) z=o.z;
                partIndex[(e.Battery,e.RecordIndex)]=guns.Count;
                guns.Add((new(ShipGraphicPartKind.Gun,x,y,actualWidth/beam,actualLength/length,Math.Sin(angle),Math.Cos(angle),Math.Max(1,e.Record.barrels))
                { Z=z,Height=height,BarbetteDiameter=baseDiameter,GunPivotOffset=pivot,BarrelLength=barrelTotal,Caliber=caliber,BarrelStart=start-pivotDepth,BarrelFace=face-pivotDepth,ExposedBarrelLength=exposed,
                    BatteryId=e.BatteryId,MountRecordId=e.Record.objectId??"",BatteryIndex=e.Battery,RecordIndex=e.RecordIndex,
                    AuthoredRestAngle=o!=null,RestAngle=rest,Appearance=o?.appearance??style,HousingShape=o?.housingShape??ShipGunHousingShape.Beveled,FixedHousing=o?.fixedHousing??false },manualHeight));
            }
            foreach(var (upper,lower) in ordered)
                elevated.Add((partIndex[upper],partIndex[lower]));
        }

        var authored=p?.structures??new();
        var structures=landBattery || p?.replaceStructures==true ? authored :
            DefaultStructures(input,length,beam,guns).Concat(authored).ToList();
        var resolved=new Dictionary<ShipGraphicStructure,ShipGraphicPart>();
        var visiting=new HashSet<ShipGraphicStructure>();
        ShipGraphicPart Resolve(ShipGraphicStructure s)
        {
            if(resolved.TryGetValue(s,out var found))return found;
            if(!visiting.Add(s)){result.Warnings.Add("Structure attachment cycle: "+s.objectId);return null;}
            var parent=string.IsNullOrEmpty(s.parentId)?null:structures.FirstOrDefault(v=>v.objectId==s.parentId);
            var support=parent!=null&&IsStructure(parent.kind)?Resolve(parent):null;
            if(!string.IsNullOrEmpty(s.parentId)&&support==null)result.Warnings.Add("Missing structure support: "+s.objectId);
            var x=Finite(s.x)+(support?.X??0);var y=Finite(s.y)+(support?.Y??0);
            var z=Finite(s.z)+(support!=null?support.Z+support.Height:s.attachedToDeck?deck:0);
            var w=Positive(s.width,.1);var l=Positive(s.length,.02);
            if(s.kind==ShipGraphicPartKind.Funnel&&s.style==ShipStructureStyle.RoundFunnel)l=w*beam/length;
            var outline=CanBeBridge(s.kind) && ShipGraphicPart.ValidOutline(s.halfOutline) ? s.halfOutline : null;
            if (s.halfOutline?.Length>0 && outline==null) result.Warnings.Add("Invalid outline: "+s.objectId);
            int[] handles=null;
            if(outline?.Any(v=>v.followHull)==true)
            {
                handles=FollowHull(result,beam,x,y,l,ref w,ref outline);
                if(handles==null)result.Warnings.Add("Invalid hull edge binding. Using manual outline: "+s.objectId);
            }
            found=new(s.kind,x,y,w,l,0,1,0) { Z=z,Height=Positive(s.height,1),
                StructureId=string.IsNullOrEmpty(s.objectId)?"legacy-"+authored.IndexOf(s):s.objectId,SourceStructure=s,
                HalfOutline=outline?.ToArray(),OutlineControlIndices=handles,WindowBand=s.windowBand,RoofRail=s.roofRail,ScreenedRail=s.screenedRail,
                ForwardWindscreen=s.forwardWindscreen,
                Fittings=s.fittings?.Where(f=>f!=null && f.IsValid).Select(f=>f with {}).ToArray(),
                StructureStyle=s.style,TopMaterial=s.topMaterial,WingWidth=Positive(s.wingWidth,w),CrossbarWidth=Positive(s.crossbarWidth,.45),RakeDegrees=Math.Clamp(Finite(s.rakeDegrees),-45,45) };
            visiting.Remove(s);resolved[s]=found;return found;
        }
        foreach(var s in structures)
        {
            if(!IsStructure(s.kind)){result.Warnings.Add("Structure cannot create weapons: "+s.kind);continue;}
            result.Parts.Add(Resolve(s));
        }
        for(int i=0;i<result.Parts.Count;i++)
        {
            var part=result.Parts[i];
            if(part.Fittings==null && ShipFittingPresets.IsPreset(part.StructureStyle))
                result.Parts[i]=part with { Fittings=ShipFittingPresets.Generate(part.StructureStyle,part,result,length,beam).ToArray() };
        }

        int firstGun=result.Parts.Count;
        foreach(var (gun,manualHeight) in guns)
        {
            if(manualHeight || gun.Appearance==ShipGunAppearance.Casemate && gun.X!=0)
            {
                result.Parts.Add(gun);
                continue;
            }
            double z=deck;
            for(int i=0;i<firstGun;i++)
            {
                var structure=result.Parts[i];
                if(structure.Z+structure.Height>z && SupportsMount(structure,gun))
                    z=structure.Z+structure.Height;
            }
            if(gun.Appearance==ShipGunAppearance.Turret) z+=.65;
            result.Parts.Add(gun with { Z=z });
        }
        foreach(var (upperIndex,lowerIndex) in elevated)
        {
            if(guns[upperIndex].ManualHeight)continue;
            var upper=result.Parts[firstGun+upperIndex];
            var lower=result.Parts[firstGun+lowerIndex];
            // Schematic tier, never added again when an existing deck already supplies it.
            result.Parts[firstGun+upperIndex]=upper with { Z=Math.Max(upper.Z,lower.Z+lower.Height) };
        }
        foreach(var o in p?.mounts ?? new()) if(!used.Contains(o)) result.Warnings.Add($"Unmatched mount: {o.batteryId}/{o.mountRecordId}");
        for(var r=0;r<input.torpedoMountRecords.Count;r++)
        {
            var rec=input.torpedoMountRecords[r];
            {
                var index=input.torpedoMountRecords.Take(r).Count(t=>t.mountLocation==rec.mountLocation);
                var count=input.torpedoMountRecords.Count(t=>t.mountLocation==rec.mountLocation);
                var (x,y)=Position(rec.mountLocation,index,count);
                var g=rec.torpedoGraphic??new TorpedoGraphicParameters();
                var installation=g.installation;
                // Small early boats commonly carried their fixed bow tubes in the stem.
                if(installation==TorpedoInstallation.Automatic && !g.customPosition &&
                    input.type==PlaceholderShipType.TorpedoBoat && length<55 && input.referenceYear is >0 and <1906 &&
                    !rec.Trainable && rec.mountLocation==PlaceholderMountLocation.Forward)
                    installation=TorpedoInstallation.AboveWaterInHull;
                var submerged=IsSubmerged(input.type,rec);
                var diameter=Positive(g.tubeDiameter,Positive(input.torpedoDiameterIn,18)*.0254+.06);
                if(installation is TorpedoInstallation.AboveWaterInHull or TorpedoInstallation.AboveWaterUnspecified)
                {
                    var side=x;
                    if(rec.mountLocation==PlaceholderMountLocation.Midship && g.customPosition) side=Finite(g.x);
                    var broadside=side!=0;
                    var sign=(broadside?side:y)<0?-1:1;
                    var radius=Math.Min(diameter/2,deck*.4);
                    var axisZ=Math.Clamp(g.customPosition?Finite(g.z,deck*.55):deck*.55,radius,deck-radius);
                    var barrels=Math.Max(1,rec.barrels);
                    var portSpacing=Math.Max(diameter*1.15,Positive(g.tubeSpacing,diameter*1.4));
                    var along=broadside?y:(index-(count-1)*.5)*barrels*portSpacing/beam;
                    if(g.customPosition) along=Finite(broadside?g.y:g.x,along);
                    var known=installation==TorpedoInstallation.AboveWaterInHull;
                    if(known) (x,y)=result.HullPortPosition(broadside,sign,along,axisZ);
                    else if(g.customPosition) (x,y)=(Finite(g.x,x),Finite(g.y,y));
                    result.Parts.Add(new(known?ShipGraphicPartKind.HullTorpedoPort:ShipGraphicPartKind.UnspecifiedTorpedo,
                        x,y,diameter/beam,diameter/length,broadside?sign:0,broadside?0:sign,barrels)
                    { Z=axisZ,Height=radius*2,Caliber=diameter,TubeSpacing=portSpacing,Trainable=rec.Trainable,
                        RecordIndex=r,MountRecordId=rec.objectId??"",RestAngle=broadside?(sign>0?90:270):(sign>0?0:180) });
                    continue;
                }
                var tubeLength=Positive(g.tubeLength,submerged?.7:input.torpedoDiameterIn>0 && input.torpedoDiameterIn<=14?4.5:5);
                var splay=Math.Clamp(Finite(g.tubeSplay),-45,45);
                var pivot=Math.Clamp(Finite(g.tubePivot,.5),0,1);
                var spacing=Math.Max(diameter*1.15+2*tubeLength*Math.Max(pivot,1-pivot)*Math.Sin(Math.Abs(splay)*Math.PI/360),Positive(g.tubeSpacing,diameter*1.4));
                var rest=rec.Trainable?Normalize(Finite(g.stowedAngle)):DefaultAngle(rec); var a=rest*Math.PI/180;
                var z=deck;
                if(submerged) { if(x!=0) x=Math.Sign(x)*Breadth(y); else y=Math.Sign(y)*.48; z=-.6; }
                if(g.customPosition) { x=Finite(g.x);y=Finite(g.y);z=Finite(g.z,deck); }
                else if(!submerged)
                {
                    // Reserve the full longitudinal tube footprint; never bury a launcher in a deckhouse.
                    var half=tubeLength/length/2+.012;
                    bool Clear(double cy)=>!result.Parts.Any(s=>s.Kind is ShipGraphicPartKind.Deckhouse or ShipGraphicPartKind.Bridge or ShipGraphicPartKind.Funnel or ShipGraphicPartKind.Deck
                        && s.Overlaps(x,cy,diameter/beam,half))
                        && !result.Parts.Any(s=>s.Kind==ShipGraphicPartKind.DeckTorpedo && Math.Abs(cy-s.Y)<s.Length/2+half);
                    var candidates=Enumerable.Range(0,81).Select(i=>-.44+i*.011).Where(cy=>Math.Abs(cy)+half<.49).OrderBy(cy=>Math.Abs(cy-y));
                    if(!Clear(y)) { var available=candidates.Where(Clear).ToArray();if(available.Length>0)y=available[0];else result.Warnings.Add("No clear torpedo deck position: "+rec.objectId); }
                }
                result.Parts.Add(new(submerged?ShipGraphicPartKind.SubmergedTorpedo:ShipGraphicPartKind.DeckTorpedo,x,y,
                    (diameter+spacing*(Math.Max(1,rec.barrels)-1))/beam,tubeLength/length,Math.Sin(a),Math.Cos(a),Math.Max(1,rec.barrels))
                { Z=z,Height=Positive(g.tubeAxisHeight,diameter/2+.4),BarrelLength=tubeLength,Caliber=diameter,
                    BarrelStart=-tubeLength*pivot,TubeSpacing=spacing,TubeSplay=splay,Trainable=rec.Trainable,
                    RecordIndex=r,MountRecordId=rec.objectId??"",RestAngle=rest });
            }
        }
        var bridge=result.Parts.FirstOrDefault(s=>CanBeBridge(s.Kind)&&s.StructureId==p?.mainBridgeId)
            ??result.Parts.FirstOrDefault(s=>s.StructureId=="auto-wheelhouse")
            ??result.Parts.FirstOrDefault(s=>s.Kind==ShipGraphicPartKind.Bridge);
        result.MainBridgeId=bridge?.StructureId??"";
        result.Observer=bridge==null ? (beam*.1,length*.22,deck+(landBattery ? 0 : beam*.25)+1.7)
            : (bridge.X*beam+(bridge.HalfOutline==null?Math.Min(1,bridge.Width*beam*.2):0),(bridge.Y+bridge.Length*.3)*length,bridge.Z+bridge.Height+1.7);
        if(p?.customObserver==true) result.Observer=(Finite(p.observerX)*beam,Finite(p.observerY)*length,Finite(p.observerZ,result.Observer.Z));
        return result;
    }

    public static bool CanBeBridge(ShipGraphicPartKind kind) =>
        kind is ShipGraphicPartKind.Deck or ShipGraphicPartKind.Deckhouse or ShipGraphicPartKind.Bridge;

    public static bool IsStructure(ShipGraphicPartKind kind) => kind is ShipGraphicPartKind.Deck or ShipGraphicPartKind.Deckhouse or ShipGraphicPartKind.Bridge or ShipGraphicPartKind.Mast or ShipGraphicPartKind.Funnel;

    // IDs associate authored overrides only. Physical size and armament determine placement.
    sealed record GunPlacement(int Battery,int RecordIndex,PlaceholderMountRenderRecord Record,double Caliber,ShipGraphicMountOverride Override);
    internal static ShipGunAppearance DefaultAppearance(double caliber,PlaceholderMountRenderRecord record) =>
        record.fixedMount?ShipGunAppearance.FixedMount:record.casemate?ShipGunAppearance.Casemate:caliber>=7 || record.barrels>1?ShipGunAppearance.Turret:ShipGunAppearance.Shield;

    // Envelope fit to the plan comparisons in docs/SHIP_GUN_APPEARANCE.md, not measured hardware.
    // Crew/breech room is additive; shield/open footprints must not inherit enclosed-turret bulk.
    internal static (double Width,double Length,double Height) GunSize(double caliber,int barrels,double beam,ShipGunAppearance appearance)
    {
        var d=Positive(caliber,.1)*.0254;var extra=Math.Max(0,barrels-1);
        var width=appearance switch {
            ShipGunAppearance.Turret=>1.5+d*(14+7*extra),
            ShipGunAppearance.Casemate=>.8+d*(9+4*extra),
            ShipGunAppearance.Shield or ShipGunAppearance.HoodedShield=>.7+d*(10+4*extra),
            _=>.55+d*(7+4*extra)
        };
        width=Math.Clamp(width,.65,Math.Max(.65,beam*.75));
        var length=appearance==ShipGunAppearance.Turret?width*1.05:width*.9;
        var height=appearance==ShipGunAppearance.Turret?Math.Clamp(.7+4*d,1,2.4):Math.Clamp(.55+3*d,.65,1.7);
        return (width,length,height);
    }

    public static (double X, double Y)[] HousingOutline(ShipGunHousingShape shape) => shape == ShipGunHousingShape.Circular
        ? Enumerable.Range(0,48).Select(i => (Math.Cos(i*Math.PI/24)*.5, Math.Sin(i*Math.PI/24)*.5)).ToArray()
        : new (double,double)[] {(-.5,-.25),(-.32,-.5),(.32,-.5),(.5,-.25),(.5,.28),(.32,.5),(-.32,.5),(-.5,.28)};

    // Clip only invisible gunhouse internals. Nominal length, muzzle and taper stations stay unchanged.
    public static double VisibleBarrelStart(ShipGraphicPart part,double mountLength) =>
        part.Appearance switch {
            ShipGunAppearance.Casemate => Math.Max(0,part.BarrelStart),
            ShipGunAppearance.Turret => Math.Max(part.BarrelStart,-mountLength*.30+Math.Clamp(part.Caliber*2,.08,.65)),
            _ => part.BarrelStart
        };

    static Dictionary<(int,int),double> PlaceGuns(IEnumerable<GunPlacement> source,double length,double beam,List<string> warnings)
    {
        var guns=source.ToArray();var positions=new Dictionary<(int,int),double>();
        if(guns.Length==0)return positions;
        var location=guns[0].Record.mountLocation;
        var (_,center)=Position(location,0,1);
        var radius=center==0?.22:.095;
        var occupied=new List<(double Y,double Half)>();
        double Half(GunPlacement g)
        {
            var size=GunSize(g.Caliber,g.Record.barrels,beam,g.Override?.appearance??DefaultAppearance(g.Caliber,g.Record));
            var w=Positive(g.Override?.width??0,size.Width/beam)*beam;
            var l=Positive(g.Override?.length??0,size.Length/length)*length;
            var appearance=g.Override?.appearance??DefaultAppearance(g.Caliber,g.Record);
            var baseDiameter=Positive(g.Override?.barbetteDiameter??0,appearance==ShipGunAppearance.Turret?w*1.08:0);
            return Math.Max(baseDiameter,Math.Max(w,l))/length/2;
        }
        // Authored mounts reserve space before automatic mounts are assigned.
        foreach(var g in guns.Where(g=>g.Override!=null))
        {
            var y=Finite(g.Override.y);positions[(g.Battery,g.RecordIndex)]=y;
            occupied.Add((y,Half(g)));
        }
        var crowded=false;
        foreach(var family in guns.Where(g=>g.Override==null)
            .GroupBy(g=>(Caliber:Positive(g.Caliber,.1),g.Record.barrels,g.Record.casemate))
            .OrderByDescending(g=>g.Key.Caliber).ThenByDescending(g=>g.Key.barrels).ThenBy(g=>g.Key.casemate))
        {
            var members=family.OrderBy(g=>DefaultAngle(g.Record)).ToArray();
            var half=members.Max(Half);
            var clearance=Math.Max(.005,1/length);
            var available=Math.Max(0,radius-half);
            var pitch=Math.Max(.055,half*2+clearance);
            for(var i=0;i<members.Length;i++)
            {
                var preferred=center+Math.Clamp(((members.Length-1)*.5-i)*pitch,-available,available);
                double Overlap(double y)=>occupied.Sum(o=>Math.Max(0,half+o.Half+clearance-Math.Abs(y-o.Y)));
                // Bounded deterministic search: pack near the preferred station, expanding only as needed.
                var candidates=Enumerable.Range(0,401).Select(n=>center-available+available*2*n/400).Append(preferred);
                var y=candidates.OrderBy(v=>Math.Round(Overlap(v),8)).ThenBy(v=>Math.Abs(v-preferred)).ThenByDescending(v=>v).First();
                if(Overlap(y)>1e-8)crowded=true;
                var g=members[i];positions[(g.Battery,g.RecordIndex)]=y;
                occupied.Add((y,Half(g)));
            }
        }
        if(crowded)warnings.Add("Crowded automatic mount layout: "+location);
        return positions;
    }

    static (double X,double Y) Position(PlaceholderMountLocation location,int index,int count)
    {
        var name=location.ToString(); var side=name.StartsWith("Port")?-1:name.StartsWith("Starboard")?1:0;
        var y=name.Contains("Forward")?.32:name.Contains("After")?-.34:0;
        var span=y==0?.44:.14;
        if(count>1) y+=(.5-index/(double)(count-1))*span;
        return (side*.43,y);
    }
    public static double DefaultAngle(PlaceholderMountRenderRecord record)
    {
        var name=record.mountLocation.ToString();
        var angle=name.StartsWith("Port")?270:name.StartsWith("Starboard")?90:name.Contains("After")?180:0;
        return Constrain(record,angle);
    }
    public static double Normalize(double a) => (a%360+360)%360;
    public static double Constrain(PlaceholderMountRenderRecord record,double angle)
    {
        angle=Normalize(angle);
        var hasArc=false;var nearest=angle;var best=double.PositiveInfinity;
        foreach(var arc in record.mountArcs)
        {
            if(!double.IsFinite(arc.startDeg)||!double.IsFinite(arc.CoverageDeg)||arc.CoverageDeg<=0) continue;
            hasArc=true;
            if(arc.CoverageDeg>=360 || Normalize(angle-arc.startDeg)<=arc.CoverageDeg) return angle;
            var start=Normalize(arc.startDeg);var end=Normalize(arc.startDeg+arc.CoverageDeg);
            var distance=Math.Abs(Normalize(start-angle+180)-180);
            if(distance<best) {best=distance;nearest=start;}
            distance=Math.Abs(Normalize(end-angle+180)-180);
            if(distance<best) {best=distance;nearest=end;}
        }
        return hasArc?nearest:angle;
    }
    public static bool IsSubmerged(PlaceholderShipType type, PlaceholderMountRenderRecord record)
    {
        var installation = record.torpedoGraphic?.installation ?? TorpedoInstallation.Automatic;
        return installation == TorpedoInstallation.Underwater ||
            (installation == TorpedoInstallation.Automatic && !record.Trainable &&
             type is not (PlaceholderShipType.TorpedoBoat or PlaceholderShipType.Destroyer) &&
             record.mountLocation != PlaceholderMountLocation.Midship);
    }

    public static double ResolveDirection(ShipGraphicPart part,PlaceholderMountRenderRecord record,double targetAngle)
        => (part.AuthoredRestAngle && !double.IsFinite(targetAngle)) ||
           (part.Kind!=ShipGraphicPartKind.Gun && (!record.Trainable || !double.IsFinite(targetAngle)))
            ? part.RestAngle : Constrain(record,double.IsFinite(targetAngle)?targetAngle:part.RestAngle);

    public static double Direction(ShipGraphicPart part,ShipClassPlaceholderRenderInput input)
    {
        PlaceholderMountRenderRecord record;
        if(part.Kind==ShipGraphicPartKind.Gun) record=input.batteryRecords[part.BatteryIndex].mountLocationRecords[part.RecordIndex];
        else if(part.Kind is ShipGraphicPartKind.DeckTorpedo or ShipGraphicPartKind.SubmergedTorpedo) record=input.torpedoMountRecords[part.RecordIndex];
        else return part.RestAngle;
        return ResolveDirection(part,record,record.mountDirectionDeg);
    }
}
