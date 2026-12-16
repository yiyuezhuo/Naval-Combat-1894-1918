using System;
using System.Collections.Generic;
using System.Xml.Serialization;

public enum ShipFittingKind { CoveredBoat, Launch, Derrick, Searchlight, Grille, OpenBoat, Strut, CowlVentilator, Helm, Ladder, PedestalGun }

// Metres from the centre of the parent roof. Z is the bottom of the fitting;
// derricks and struts start at their foot and length is the horizontal reach.
// For a strut, width is the rod diameter and height is the rise.
// Heading runs clockwise from the bow. These are cosmetic, not deck supports.
public sealed record ShipDeckFitting
{
    [XmlAttribute] public ShipFittingKind kind;
    [XmlAttribute] public double x, y, z, heading, width, length, height;

    public bool IsRowboat => kind is ShipFittingKind.CoveredBoat or ShipFittingKind.OpenBoat;
    public bool IsBoat => IsRowboat || kind==ShipFittingKind.Launch;

    public bool IsValid => double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(z)
        && double.IsFinite(heading) && width>0 && (kind==ShipFittingKind.Strut ? length>=0 : length>0) && height>0
        && double.IsFinite(width+length+height);

    public static ShipDeckFitting Create(ShipFittingKind kind)
    {
        var (w,l,h) = kind switch {
            ShipFittingKind.CoveredBoat or ShipFittingKind.OpenBoat => (2.8,12.6,1.96),
            ShipFittingKind.Launch => (2.93,14.1,3.07),
            ShipFittingKind.Derrick => (.92,10.9,8.55),
            ShipFittingKind.Searchlight => (1.22,1.08,2.26),
            ShipFittingKind.Grille => (4.0,.21,1.6),
            ShipFittingKind.Strut => (.12,1.8,2.4),
            ShipFittingKind.CowlVentilator => (1,1,2),
            ShipFittingKind.Helm => (.78,.34,1.35),
            ShipFittingKind.Ladder => (.56,.7,1.4),
            ShipFittingKind.PedestalGun => (.65,3.5,1.22),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return new() {kind=kind,width=w,length=l,height=h};
    }
}

public static class ShipFittingPresets
{
    public static bool IsPreset(ShipStructureStyle style) =>
        style is ShipStructureStyle.BoatDeck or ShipStructureStyle.FunnelGallery;

    // Only used to stamp an initial arrangement, or resolve a legacy style with
    // no fitting records. An explicit empty array must stay empty.
    public static IEnumerable<ShipDeckFitting> Generate(ShipStructureStyle style,
        ShipGraphicPart roof, ShipClassGraphicLayout layout, double length, double beam)
    {
        double w=roof.Width*beam, l=roof.Length*length;
        if(style==ShipStructureStyle.BoatDeck)
        {
            double scale=Math.Min(w/22,l/16);
            foreach(var berth in ShipBoatDeck.Boats(roof))
                yield return new ShipDeckFitting {
                    kind=berth.Launch?ShipFittingKind.Launch:ShipFittingKind.CoveredBoat,
                    x=w*berth.X,width=w*berth.Width,length=l*berth.Length,
                    height=scale*(berth.Launch?3.07:1.96)
                };
            foreach(var x in ShipBoatDeck.Derricks(roof))
            {
                double dx=-.24*x*w, dy=-.675*l;
                yield return new ShipDeckFitting {
                    kind=ShipFittingKind.Derrick,x=x*w,y=.435*l,
                    heading=Math.Atan2(dx,dy)*180/Math.PI,
                    width=.92*scale,length=Math.Sqrt(dx*dx+dy*dy),height=8.55*scale
                };
            }
            yield break;
        }
        if(style!=ShipStructureStyle.FunnelGallery)yield break;
        var stations=roof.HalfOutline ?? new OutlineStation[]{new(.5,-.5),new(.5,.5)};
        foreach(var funnel in layout.Parts)
        {
            if(funnel.Kind!=ShipGraphicPartKind.Funnel || !roof.Overlaps(funnel.X,funnel.Y) ||
                Math.Abs(funnel.Z-roof.Z-roof.Height)>.01)continue;
            foreach(var side in new[]{-1,1})
            {
                for(int j=1;j<stations.Length;j++)
                {
                    var a=stations[j-1];var b=stations[j];
                    if(a.x!=b.x || roof.Height<1)continue;
                    double start=Math.Max(roof.Y+a.y*roof.Length,funnel.Y-funnel.Length*.44);
                    double end=Math.Min(roof.Y+b.y*roof.Length,funnel.Y+funnel.Length*.44);
                    if((end-start)*length<1)continue;
                    yield return ShipDeckFitting.Create(ShipFittingKind.Grille) with {
                        x=side*a.x*w,y=((start+end)*.5-roof.Y)*length,z=-roof.Height*.785,
                        width=(end-start)*length,height=roof.Height*.65,heading=side*90
                    };
                }
                foreach(var sign in new[]{-1,1})
                {
                    double x=funnel.X+side*funnel.Width*.53,y=funnel.Y+sign*funnel.Length*.53;
                    if(roof.Overlaps(x+side*.62/beam,y)&&roof.Overlaps(x,y+sign*.62/length))
                        yield return ShipDeckFitting.Create(ShipFittingKind.Searchlight) with {
                            x=(x-roof.X)*beam,y=(y-roof.Y)*length,heading=side*90
                        };
                }
            }
        }
    }
}
