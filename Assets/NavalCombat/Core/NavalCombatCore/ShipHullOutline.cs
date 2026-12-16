using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Symmetric deck outline, sampled once so side attachments and both renderers
/// see the same boundary. The interpolation preserves local extrema.</summary>
public sealed class ShipHullOutline
{
    public const double MinSpacing = .0001;
    public const int MaxStations = 64;
    public IReadOnlyList<OutlineStation> Samples { get; }

    public static bool Valid(OutlineStation[] path, bool requireFullBeam = true)
    {
        if (path == null || path.Length < 3 || path.Length > MaxStations ||
            path[0].y != -.5 || path[^1].y != .5 || path[0].x != 0 || path[^1].x != 0)
            return false;
        for (int i=1; i<path.Length; ++i)
        {
            if (!(path[i].y-path[i-1].y >= MinSpacing-1e-12)) return false;
            if (i<path.Length-1 && !(path[i].x >= MinSpacing && path[i].x <= .5)) return false;
        }
        return !requireFullBeam || path.Any(v=>v.x==.5);
    }

    public ShipHullOutline(OutlineStation[] path, bool requireFullBeam = true)
    {
        if (!Valid(path,requireFullBeam)) throw new ArgumentException("Invalid hull outline",nameof(path));
        int n=path.Length;
        var h=new double[n-1];
        var d=new double[n-1];
        var slopes=new double[n];
        for(int i=0;i<n-1;++i)
        {
            h[i]=path[i+1].y-path[i].y;
            d[i]=(path[i+1].x-path[i].x)/h[i];
        }
        // PCHIP: use a weighted harmonic mean inside monotone runs and zero
        // slope at a turning point. Bound one-sided slopes at the two tips.
        double End(int i,int j) => d[i]*Math.Clamp(
            ((2*h[i]+h[j])-h[i]*d[j]/d[i])/(h[i]+h[j]),0,3);
        slopes[0]=End(0,1);
        slopes[n-1]=End(n-2,n-3);
        for(int i=1;i<n-1;++i)
        {
            if(d[i-1]*d[i]<=0)continue;
            double a=2*h[i]+h[i-1], b=h[i]+2*h[i-1];
            slopes[i]=(a+b)/(a/d[i-1]+b/d[i]);
        }
        var samples=new List<OutlineStation>{path[0]};
        for(int i=0;i<n-1;++i)
        {
            int steps=Math.Max(3,(int)Math.Ceiling(h[i]*64));
            for(int j=1;j<steps;++j)
            {
                double t=(double)j/steps;
                double x=path[i].x+(path[i+1].x-path[i].x)*t*t*(3-2*t)
                    +h[i]*t*(1-t)*((1-t)*slopes[i]-t*slopes[i+1]);
                samples.Add(new(x,path[i].y+h[i]*t));
            }
            samples.Add(path[i+1]);
        }
        Samples=samples;
    }

    public double Breadth(double y)
    {
        if(y<=-.5 || y>=.5)return 0;
        int lo=0,hi=Samples.Count-1;
        while(hi-lo>1)
        {
            int mid=(hi+lo)/2;
            if(Samples[mid].y<=y)lo=mid;else hi=mid;
        }
        var a=Samples[lo];var b=Samples[hi];
        return a.x+(b.x-a.x)*((y-a.y)/(b.y-a.y));
    }
}
