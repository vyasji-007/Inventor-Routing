using System;
using System.Collections.Generic;
using System.Linq;
using Inventor;

namespace Routing;

internal sealed class CatalogPort
{
    internal readonly XYZ Center,Normal;
    internal readonly double OD,ID;
    internal readonly int Axis,Number;
    internal CatalogPort(XYZ point,XYZ normal,double od,double id,int axis,int number)
    {
        Center=point; Normal=normal; OD=od; ID=id; Axis=axis; Number=number;
    }
    internal bool Fits(Connection port) => port.CanCreate &&
        Math.Abs(OD-port.OD!.Value)<1e-5 && Math.Abs(ID-port.ID!.Value)<1e-5;
    public override string ToString() => $"Port {Number}   ·   OD {OD*10:0.###}   ID {ID*10:0.###} mm";
}

internal sealed class CatalogMember
{
    internal string FileName { get; }
    internal List<CatalogPort> Ports { get; }=new();
    internal CatalogMember(string file,PartComponentDefinition def)
    {
        FileName=file;
        if(!def.IsContentMember || def.SurfaceBodies.Count!=1 || !def.SurfaceBodies[1].IsSolid)
            throw new InvalidOperationException("Choose a single-solid Content Center member.");
        // Only use a work point backed by an axis and a measured annular face.
        // Do not infer connection order from localized work feature names.
        var points=def.WorkPoints.Cast<WorkPoint>().Skip(1).Select(p=>new XYZ(p.Point)).ToArray();
        var lines=def.WorkAxes.Cast<WorkAxis>().Skip(3).Select(a=>a.Line).ToArray();
        foreach(Face face in def.SurfaceBodies[1].Faces)
        {
            if(!Connection.TryAnnulus(face,true,out var center,out var od,out var id)) continue;
            int point=Array.FindIndex(points,p=>(center-p).Length<1e-5);
            if(point<0) continue;
            var normal=Connection.Normal(face).Unit();
            int axis=Array.FindIndex(lines,l=>Math.Abs(new XYZ(l.Direction).Dot(normal))>0.999999 &&
                (center-new XYZ(l.RootPoint)).Cross(normal).Length<1e-5);
            if(axis<0 || Ports.Any(p=>(p.Center-center).Length<1e-5)) continue;
            Ports.Add(new CatalogPort(center,normal,od,id,axis+4,point+1));
        }
        Ports.Sort((a,b)=>a.Number.CompareTo(b.Number));
        if(Ports.Count<2)
            throw new InvalidOperationException("Fewer than two verifiable circular ends. Choose another member or Custom/Fabricated.");
    }
}

// Map the member's inlet to the confirmed assembly connection without changing its IPT.
internal sealed class CatalogPlacement
{
    internal readonly CatalogMember Member;
    internal readonly CatalogPort Inlet,Outlet;
    internal readonly Connection Source;
    private readonly XYZ localX,localY,localZ,x,y,z;
    internal XYZ End => Position(Outlet.Center);
    internal XYZ Direction => Rotate(Outlet.Normal);
    internal CatalogPlacement(Connection source,CatalogMember member,CatalogPort inlet,CatalogPort outlet,double roll)
    {
        if(!member.Ports.Contains(inlet) || !member.Ports.Contains(outlet) || inlet==outlet || !inlet.Fits(source))
            throw new InvalidOperationException("Choose a matching inlet and a separate outlet.");
        if(double.IsNaN(roll) || double.IsInfinity(roll)) throw new ArgumentOutOfRangeException(nameof(roll));
        Member=member; Inlet=inlet; Outlet=outlet; Source=source;
        localZ=inlet.Normal*(-1);
        // A branch defines the zero-roll plane even when continuing along a tee's run.
        var lateral=member.Ports.Select(p=>p.Center-inlet.Center)
            .Select(d=>d-localZ*d.Dot(localZ)).OrderByDescending(d=>d.Length).First();
        localX=lateral.Length>1e-6 ? lateral.Unit() : Segment.Transverse(localZ,0);
        localY=localZ.Cross(localX);
        z=source.Direction;
        x=Segment.Transverse(z,roll);
        y=z.Cross(x);
    }
    internal XYZ Rotate(XYZ a) => x*a.Dot(localX)+y*a.Dot(localY)+z*a.Dot(localZ);
    internal XYZ Position(XYZ p) => Source.Center+Rotate(p-Inlet.Center);
    internal string Describe(CatalogPort p)
    {
        double angle=Math.Acos(Math.Max(-1,Math.Min(1,localZ.Dot(p.Normal))))*180/Math.PI;
        return $"{p}   ·   {angle:0.##}°";
    }
    internal Matrix Transform(TransientGeometry tg)
    {
        Vector Axis(XYZ a) { var b=Rotate(a); return tg.CreateVector(b.X,b.Y,b.Z); }
        var origin=Position(default);
        var matrix=tg.CreateMatrix();
        matrix.SetCoordinateSystem(tg.CreatePoint(origin.X,origin.Y,origin.Z),
            Axis(new XYZ(1,0,0)),Axis(new XYZ(0,1,0)),Axis(new XYZ(0,0,1)));
        return matrix;
    }
}
