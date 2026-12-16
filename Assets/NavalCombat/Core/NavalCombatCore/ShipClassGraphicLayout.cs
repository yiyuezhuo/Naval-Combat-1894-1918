using System;
using System.Collections.Generic;

public enum ShipGraphicPartKind { Deckhouse, Funnel, Mast, Gun, RapidFire, DeckTorpedo, SubmergedTorpedo, Bridge, Deck, HullTorpedoPort, UnspecifiedTorpedo }
public enum ShipGunAppearance { Open, Shield, Turret, Casemate, FixedMount, HoodedShield }
public enum TorpedoInstallation { Automatic, Surface, Underwater, AboveWaterInHull, AboveWaterUnspecified }

/// <summary>Appearance only. Positions use beam/length fractions, dimensions use metres.
/// Zero dimensions infer defaults; tubePivot is the fraction of tube length behind its pivot.</summary>
public sealed class TorpedoGraphicParameters
{
    public TorpedoInstallation installation;
    public bool customPosition;
    public double x, y, z;
    public double tubeLength, tubeDiameter, tubeSpacing, tubeAxisHeight;
    public double tubePivot = .5;
    public double tubeSplay;
    public double stowedAngle;
    [System.Xml.Serialization.XmlIgnore]
    public bool HasOverrides => installation != TorpedoInstallation.Automatic || customPosition ||
        tubeLength != 0 || tubeDiameter != 0 || tubeSpacing != 0 || tubeAxisHeight != 0 ||
        tubePivot != .5 || tubeSplay != 0 || stowedAngle != 0;
}

public enum GunHeightMode { Legacy, Automatic, Manual }

// Local coordinates in fractions of structure width and length, aft to forward.
// Adjacent stations at the same Y define a step. The other side is mirrored.
public struct OutlineStation
{
    [System.Xml.Serialization.XmlAttribute] public double x;
    [System.Xml.Serialization.XmlAttribute] public double y;
    // On structure outlines only: bind the segment from this station to the next.
    // x remains the editable fallback when the segment is released.
    [System.Xml.Serialization.XmlAttribute, System.ComponentModel.DefaultValue(false)] public bool followHull;
    [System.Xml.Serialization.XmlAttribute, System.ComponentModel.DefaultValue(0d)] public double insetMeters;
    // A solid wall above this bound segment, independent of the deck thickness.
    [System.Xml.Serialization.XmlAttribute, System.ComponentModel.DefaultValue(0d)] public double bulwarkHeight;
    // Maximum outward reach of a rounded sponson on this hull-bound interval, in metres.
    [System.Xml.Serialization.XmlAttribute, System.ComponentModel.DefaultValue(0d)] public double sponsonProjection;
    public OutlineStation(double halfWidth, double along) : this() { x = halfWidth; y = along; }
}

public enum ShipGunHousingShape { Beveled, Circular }
public enum ShipStructureStyle { Standard, ClosedBridge, RoundFunnel, TripodMast, BeveledDeckhouse, BoatDeck, FunnelGallery, PoleMast, Turtleback }
public enum ShipTopMaterial { Automatic, WoodDeck, PaintedMetal, NonSlip, Linoleum }

// Shared plan for the fitted boat deck. Coordinates are fractions of the parent roof.
public static class ShipBoatDeck
{
    // Normalized seat positions and spans for the generic small craft in both views.
    public static IEnumerable<(double Y,double Span)> Seats(ShipFittingKind kind)
    {
        if(kind is not (ShipFittingKind.Launch or ShipFittingKind.OpenBoat))yield break;
        yield return (-.31,.81);
        yield return (-.16,.87);
        if(kind==ShipFittingKind.OpenBoat)
        {
            yield return (0,.87);
            yield return (.16,.85);
        }
        yield return (.30,.70);
    }
    public static readonly IReadOnlyList<(double X,double Y)> Hull = Array.AsReadOnly(new (double,double)[] {
        (-.31,-.5),(.31,-.5),(.46,-.35),(.5,-.12),(.49,.15),(.39,.32),(.22,.44),
        (0,.5),(-.22,.44),(-.39,.32),(-.49,.15),(-.5,-.12),(-.46,-.35)
    });

    public static IEnumerable<(double X,double Width,double Length,bool Launch)> Boats(ShipGraphicPart roof)
    {
        for(int row=-2;row<=2;row++)
        {
            bool launch=Math.Abs(row)==1;
            double x=row*.168, w=launch?.133:.127, l=launch?.88:.79;
            bool fits=true;
            foreach(var v in Hull)
                if(!roof.Overlaps(roof.X+(x+v.X*w)*roof.Width,roof.Y+v.Y*l*roof.Length))
                { fits=false;break; }
            if(fits)yield return (x,w,l,launch);
        }
    }

    public static IEnumerable<double> Derricks(ShipGraphicPart roof)
    {
        foreach(double sign in new[]{-1d,1d})
            if(roof.Overlaps(roof.X+sign*.27*roof.Width,roof.Y+.435*roof.Length))
                yield return sign*.27;
    }
}

/// <summary>Optional archival appearance overrides. XY and footprint use beam/length fractions;
/// vertical coordinates and barrel lengths are metres above the waterline.</summary>
public sealed class ShipGraphicParameters
{
    public string source = "";
    public string notes = "";
    public double freeboard = 4;
    [System.ComponentModel.DefaultValue(ShipTopMaterial.WoodDeck)]
    public ShipTopMaterial hullDeckMaterial = ShipTopMaterial.WoodDeck;
    [System.ComponentModel.DefaultValue(false)]
    public bool addHullRails;
    public double bowFullness = 1;
    public double sternFullness = .65;
    // Width of the near-waterline ring relative to the weather deck. Values above 1
    // give tumblehome. The wider ring always retains the ship's specified beam.
    [System.ComponentModel.DefaultValue(ShipGraphicLayoutBuilder.HullBottomBeamScale)]
    public double waterlineToDeckBeam = ShipGraphicLayoutBuilder.HullBottomBeamScale;
    // Optional plan of the wider ring. X is half-breadth / beam, Y is station / length.
    public OutlineStation[] hullHalfOutline;
    // Optional inset weather deck, in the same ship coordinates. When present,
    // hullHalfOutline defines the lower ring and this replaces the uniform ratio.
    public OutlineStation[] insetDeckHalfOutline;
    // Optional projection of the lower stem beyond the deck tip, in metres.
    // Affects the visible profile only.
    [System.ComponentModel.DefaultValue(0d)]
    public double stemProjection;
    // Aft reach of the lower stern beyond the deck tip, in metres.
    [System.ComponentModel.DefaultValue(0d)]
    public double sternProjection;
    public bool replaceStructures;
    public List<ShipGraphicStructure> structures = new();
    public string mainBridgeId = "";
    public List<ShipGraphicMountOverride> mounts = new();
    public bool customObserver;
    public double observerX, observerY, observerZ;
}

/// <summary>XY are offsets from the parent centre (or hull centre), in beam/length fractions.
/// Z is metres above the parent roof, main deck when attachedToDeck, or waterline for legacy absolute placement.</summary>
public sealed class ShipGraphicStructure
{
    public string objectId = "", parentId = "", mirrorId = "";
    public CoreUtils.GlobalString name = new(){english=""};
    public bool attachedToDeck;
    public ShipGraphicPartKind kind = ShipGraphicPartKind.Deckhouse;
    public double x, y, z = 4, width = .4, length = .1, height = 2;
    public ShipStructureStyle style;
    [System.ComponentModel.DefaultValue(ShipTopMaterial.Automatic)] public ShipTopMaterial topMaterial;
    public OutlineStation[] halfOutline;
    [System.Xml.Serialization.XmlArrayItem("Fitting")] public ShipDeckFitting[] fittings;
    [System.ComponentModel.DefaultValue(false)] public bool windowBand;
    [System.ComponentModel.DefaultValue(false)] public bool roofRail;
    [System.ComponentModel.DefaultValue(false)] public bool screenedRail;
    [System.ComponentModel.DefaultValue(false)] public bool forwardWindscreen;
    public double wingWidth, crossbarWidth, rakeDegrees;
}

public sealed class ShipGraphicMountOverride
{
    public bool automaticPosition;
    [System.ComponentModel.DefaultValue(GunHeightMode.Legacy)] public GunHeightMode heightMode;
    public bool AutomaticHeight => heightMode == GunHeightMode.Automatic ||
        (heightMode == GunHeightMode.Legacy && automaticPosition);
    public string batteryId = "", mountRecordId = "";
    public double x, y, z = 4, width = .12, length = .035;
    // Metres; zero infers height/base diameter from the appearance. Base is distinct from gunhouse.
    public double height, barbetteDiameter;
    // Zero uses Battery calibres (30 if unknown); a positive exposed length takes precedence.
    public double barrelLength, exposedBarrelLength, restAngle;
    public ShipGunAppearance appearance = ShipGunAppearance.Shield;
    public ShipGunHousingShape housingShape;
    public bool fixedHousing;
}

/// <summary>Plan coordinates: X is starboard / beam, Y is forward / length, origin at hull centre.
/// Sizes are fractions of beam and length respectively. Heights are deliberately not historical data.</summary>
public sealed record ShipGraphicPart(ShipGraphicPartKind Kind, double X, double Y,
    double Width, double Length, double DirectionX, double DirectionY, int Barrels)
{
    public double Z { get; init; }
    public double Height { get; init; }
    public string StructureId { get; init; } = "";
    public ShipGraphicStructure SourceStructure { get; internal init; }
    public ShipStructureStyle StructureStyle { get; init; }
    public ShipTopMaterial TopMaterial { get; init; }
    public ShipTopMaterial EffectiveTopMaterial => TopMaterial != ShipTopMaterial.Automatic
        ? TopMaterial : Kind switch
        {
            ShipGraphicPartKind.Deck => ShipTopMaterial.WoodDeck,
            ShipGraphicPartKind.Bridge => ShipTopMaterial.NonSlip,
            _ => ShipTopMaterial.PaintedMetal
        };
    public OutlineStation[] HalfOutline { get; init; }
    // Maps authored handles onto the expanded runtime path. Never saved to the catalog.
    public int[] OutlineControlIndices { get; init; }
    public ShipDeckFitting[] Fittings { get; init; }
    public bool WindowBand { get; init; }
    public bool RoofRail { get; init; }
    public bool ScreenedRail { get; init; }
    public bool ForwardWindscreen { get; init; }

    public static bool ValidOutline(OutlineStation[] path)
    {
        if (path == null || path.Length < 2 || path[0].y != -.5 || path[^1].y != .5) return false;
        for (int i = 0; i < path.Length; ++i)
        {
            var p = path[i];
            if (!double.IsFinite(p.x) || !double.IsFinite(p.y) || p.x < 0 || p.x > .5 ||
                (p.x == 0 && i > 0 && i < path.Length-1)) return false;
            if (i == 0) continue;
            var a = path[i-1];
            if (p.y < a.y || p.x+a.x == 0 || (p.y == a.y &&
                (i == 1 || i == path.Length-1 || p.x == a.x || path[i-2].y == p.y))) return false;
        }
        return true;
    }

    public IEnumerable<(double X, double Y)> Outline()
    {
        foreach (var v in HalfOutline) yield return (v.x,v.y);
        for (int i=HalfOutline.Length-1; i>=0; --i)
            if (HalfOutline[i].x > 0) yield return (-HalfOutline[i].x,HalfOutline[i].y);
    }

    // Exact intersection with a rectangular footprint. Check each linear span,
    // including either side of a shoulder, instead of using the bounding box.
    public bool Overlaps(double x, double y, double halfWidth=0, double halfLength=0)
    {
        if (Math.Abs(x-X)>Width/2+halfWidth || Math.Abs(y-Y)>Length/2+halfLength) return false;
        if (HalfOutline == null) return true;
        double lo=(y-Y-halfLength)/Length, hi=(y-Y+halfLength)/Length;
        for (int i=1; i<HalfOutline.Length; ++i)
        {
            var a=HalfOutline[i-1]; var b=HalfOutline[i];
            if (hi<a.y || lo>b.y) continue;
            double t=b.x>a.x ? Math.Min(b.y,hi) : Math.Max(a.y,lo);
            double extent=b.y==a.y ? Math.Max(a.x,b.x) : a.x+(b.x-a.x)*(t-a.y)/(b.y-a.y);
            if (Math.Abs(x-X)<=extent*Width+halfWidth) return true;
        }
        return false;
    }

    public double WingWidth { get; init; }
    public double CrossbarWidth { get; init; }
    public double RakeDegrees { get; init; }
    // Forward displacement per metre of rise. Fittings remain relative to the base centreline.
    public double LongitudinalSlope => Kind==ShipGraphicPartKind.Funnel ||
        (Kind==ShipGraphicPartKind.Mast && StructureStyle==ShipStructureStyle.PoleMast)
        ? -Math.Tan(RakeDegrees*Math.PI/180) : 0;
    public double BarbetteDiameter { get; init; }
    public double BarrelLength { get; init; }
    // Ship-space displacement in metres from the fixed housing centre to the visual swivel.
    public (double X,double Y) GunPivotOffset { get; init; }
    public double Caliber { get; init; }
    public double BarrelStart { get; init; }
    public double BarrelFace { get; init; }
    public double ExposedBarrelLength { get; init; }
    public string BatteryId { get; init; } = "";
    public string MountRecordId { get; init; } = "";
    public int BatteryIndex { get; init; } = -1;
    public int RecordIndex { get; init; } = -1;
    public bool AuthoredRestAngle { get; init; }
    public double RestAngle { get; init; }
    public ShipGunAppearance Appearance { get; init; }
    public ShipGunHousingShape HousingShape { get; init; }
    public bool FixedHousing { get; init; }
    public double TubeSpacing { get; init; }
    public double TubeSplay { get; init; }
    public bool Trainable { get; init; }
}

public sealed class ShipClassGraphicLayout
{
    public string MainBridgeId { get; internal set; } = "";
    public ShipTopMaterial HullDeckMaterial { get; internal set; }
    public bool AddHullRails { get; internal set; }
    // Exposed fractions of a deck edge, in normalized hull coordinates. A null
    // owner is the main hull deck. Adjacent decks and walls at floor level block
    // rails; an overhead platform does not.
    public IEnumerable<(double Start, double End)> ExposedEdge(ShipGraphicPart owner,
        (double X, double Y) a, (double X, double Y) b)
    {
        double z = owner == null ? Freeboard : owner.Z + owner.Height;
        const double epsilon = 1e-6; // Shared edges may have rounded XML stations.
        List<(double Start, double End)> covered = null;
        foreach (var part in Parts)
        {
            if (ReferenceEquals(part, owner) || part.Z > z + .001 || part.Z + part.Height < z - .001)
                continue;
            if (part.HalfOutline == null && part.Kind != ShipGraphicPartKind.Deck &&
                part.Kind != ShipGraphicPartKind.Deckhouse) continue;
            if (Math.Max(a.X,b.X) < part.X-part.Width/2-epsilon || Math.Min(a.X,b.X) > part.X+part.Width/2+epsilon ||
                Math.Max(a.Y,b.Y) < part.Y-part.Length/2-epsilon || Math.Min(a.Y,b.Y) > part.Y+part.Length/2+epsilon)
                continue;

            // Clip against the same trapezoids as the roof mesh, including
            // concave shoulders. A bounding box would erase exposed side rails.
            void Cover(OutlineStation from, OutlineStation to)
            {
                if (from.y == to.y) return;
                double start = 0, end = 1;
                bool Clip(double u, double v)
                {
                    if (u < 0 && v < 0) return false;
                    if (u < 0) start = Math.Max(start, u/(u-v));
                    if (v < 0) end = Math.Min(end, u/(u-v));
                    return start < end;
                }
                double y0 = part.Y + from.y*part.Length, y1 = part.Y + to.y*part.Length;
                if (!Clip(a.Y-y0+epsilon, b.Y-y0+epsilon) || !Clip(y1-a.Y+epsilon, y1-b.Y+epsilon)) return;
                double dy = y1-y0, dx = (to.x-from.x)*part.Width;
                double Side((double X, double Y) point, int sign) =>
                    (from.x*part.Width-sign*(point.X-part.X))*dy + (point.Y-y0)*dx +
                    epsilon*(dy+Math.Abs(dx));
                if (Clip(Side(a,1),Side(b,1)) && Clip(Side(a,-1),Side(b,-1)))
                    (covered ??= new()).Add((start,end));
            }
            if (part.HalfOutline == null) Cover(new(.5,-.5),new(.5,.5));
            else for (int i=1; i<part.HalfOutline.Length; i++)
                Cover(part.HalfOutline[i-1],part.HalfOutline[i]);
        }
        double next = 0;
        if (covered != null)
        {
            covered.Sort();
            foreach (var (start,end) in covered)
            {
                if (start > next) yield return (next,start);
                next = Math.Max(next,end);
            }
        }
        if (next < 1) yield return (next,1);
    }

    public List<(double X, double Y)> Hull { get; } = new();
    public List<ShipGraphicPart> Parts { get; } = new();
    public double Freeboard { get; set; }
    public double WaterlineToDeckBeam { get; internal set; } = ShipGraphicLayoutBuilder.HullBottomBeamScale;
    public double DeckBeamScale => 1 / Math.Max(1, WaterlineToDeckBeam);
    public double BeamScaleAtDepth(double depth) => DeckBeamScale * (1-depth*(1-WaterlineToDeckBeam));
    public ShipHullOutline InsetDeck { get; internal set; }
    // Depth runs from deck to lower ring. Round the shoulder into a nearly
    // vertical lower side. Include the bow crease so the rings also join there.
    public static readonly IReadOnlyList<(double Depth,double Blend)> SectionRings =
        Array.AsReadOnly(new[]{(0d,0d),(.18,.17),(.38,.54),(.55,.81),(.70,.95),(.84,1d),(1d,1d)});

    public double HullXAtDepth(double x, double y, double depth)
    {
        if(InsetDeck==null)return x*BeamScaleAtDepth(depth);
        if(depth>=1)return x;
        double top=Math.Sign(x)*Math.Min(Math.Abs(x),InsetDeck.Breadth(y));
        if(depth<=0)return top;
        int i=1;
        while(SectionRings[i].Depth<depth)i++;
        var a=SectionRings[i-1];var b=SectionRings[i];
        double blend=a.Blend+(b.Blend-a.Blend)*(depth-a.Depth)/(b.Depth-a.Depth);
        return top+(x-top)*blend;
    }
    public (double X, double Y, double Z) Observer { get; set; }
    public List<string> Warnings { get; } = new();

    // Intersect a transverse or longitudinal line with the shell at the opening's height.
    public (double X,double Y) HullPortPosition(bool broadside,int sign,double along,double z)
    {
        var depth=Math.Clamp((Freeboard-z)/(Freeboard-ShipGraphicLayoutBuilder.HullBottomZ),0,1);
        var sx=InsetDeck==null?BeamScaleAtDepth(depth):1;
        var sy=1-depth*(1-ShipGraphicLayoutBuilder.HullBottomLengthScale);
        var station=Math.Clamp(along/(broadside?sy:sx),-.499999,.499999);
        double furthest=0;
        for(var i=0;i<Hull.Count;i++)
        {
            var a=Hull[i]; var b=Hull[(i+1)%Hull.Count];
            if(InsetDeck!=null)
            {
                a.X=HullXAtDepth(a.X,a.Y,depth);
                b.X=HullXAtDepth(b.X,b.Y,depth);
            }
            var start=broadside?a.Y:a.X; var end=broadside?b.Y:b.X;
            if(start==end || station<Math.Min(start,end) || station>Math.Max(start,end)) continue;
            var t=(station-start)/(end-start);
            var cross=broadside?a.X+t*(b.X-a.X):a.Y+t*(b.Y-a.Y);
            furthest=Math.Max(furthest,sign*cross);
        }
        return broadside?(sign*furthest*sx,station*sy):(station*sx,sign*furthest*sy);
    }
}
