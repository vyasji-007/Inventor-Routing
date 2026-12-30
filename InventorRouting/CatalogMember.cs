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
    internal bool FromGeometry => Axis==0;
    internal CatalogPort(XYZ point,XYZ normal,double od,double id,int axis,int number)
    {
        Center=point; Normal=normal; OD=od; ID=id; Axis=axis; Number=number;
    }
    internal bool Fits(Connection port) => port.CanCreate && FitsOD(port.OD!.Value);
    internal bool FitsOD(double sourceOD) => Connection.MatchingOD(OD,sourceOD);
    public override string ToString() => $"Port {Number}   ·   OD {OD*10:0.###}   ID {ID*10:0.###} mm" +
        (FromGeometry ? $"   ·   Geometry XYZ (mm) {Center.X*10:0.##}, {Center.Y*10:0.##}, {Center.Z*10:0.##}" : "");
}

// The part exists but Routing cannot join it. Trying the same size again gives the same answer.
internal sealed class NoEndsException : InvalidOperationException
{
    internal NoEndsException(string message) : base(message) { }
}

internal sealed class CatalogMember
{
    internal string FileName { get; }
    private readonly DateTime modified;
    private readonly long length;
    internal void VerifyFile()
    {
        CadPath.Existing(FileName,System.IO.Path.GetExtension(FileName));
        var file=new System.IO.FileInfo(FileName);
        if(file.Length!=length || file.LastWriteTimeUtc!=modified)
            throw new InvalidOperationException("The component changed after inspection. Select it again.");
    }
    internal List<CatalogPort> Ports { get; }=new();
    internal bool IsCustom { get; }
    internal string? FamilyId { get; }
    internal string? RowId { get; }

    internal static CatalogMember OpenComponent(Application app,string path,Connection source)
    {
        var file=path;
        var ext=System.IO.Path.GetExtension(file).ToLowerInvariant();
        if(ext!=".ipt" && ext!=".iam")
            throw new ArgumentException("Choose an existing Inventor part or assembly.");
        CadPath.Existing(file,ext);
        if(string.Equals(app.ActiveDocument.FullFileName,file,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("An assembly cannot contain itself.");
        var doc=app.Documents.Open(file,false);
        try
        {
            if(!string.Equals(doc.FullFileName,file,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Inventor resolved a different component. Check the active project.");
            if(doc==app.ActiveDocument || doc.AllReferencedDocuments.Cast<Document>().Any(d=>d==app.ActiveDocument))
                throw new InvalidOperationException("A component cannot reference the destination assembly.");
            var item=new CatalogMember(file);
            void Measure(SurfaceBody body)
            {
                if(!body.IsSolid) return;
                foreach(Face face in body.Faces)
                {
                    if(!Connection.TryAnnulus(face,true,out var center,out var od,out var id)) continue;
                    var normal=Connection.Normal(face).Unit();
                    if(item.Ports.Any(p=>(p.Center-center).Length<1e-5 && p.Normal.Dot(normal)>0.999999 &&
                        Math.Abs(p.OD-od)<1e-5 && Math.Abs(p.ID-id)<1e-5)) continue;
                    item.Ports.Add(new CatalogPort(center,normal,od,id,0,item.Ports.Count+1));
                }
            }
            if(doc is PartDocument part)
            {
                foreach(SurfaceBody body in part.ComponentDefinition.SurfaceBodies) Measure(body);
            }
            else if(doc is AssemblyDocument assembly)
            {
                foreach(ComponentOccurrence occurrence in assembly.ComponentDefinition.Occurrences)
                    foreach(var body in RouteBuilder.Bodies(occurrence)) Measure(body);
            }
            if(!item.Ports.Any(p=>item.Ports.Any(q=>(q.Center-p.Center).Length>1e-5)))
                throw new InvalidOperationException("Choose a component with two distinct flat circular ports.");
            return item;
        }
        finally { doc.ReleaseReference(); }
    }

    private CatalogMember(string file)
    {
        FileName=file;
        IsCustom=true;
        var info=new System.IO.FileInfo(file);
        length=info.Length;
        modified=info.LastWriteTimeUtc;
    }

    internal CatalogMember(string file,PartComponentDefinition def,bool custom=false,string? familyId=null,string? rowId=null) : this(file)
    {
        IsCustom=custom;
        FamilyId=familyId;
        RowId=rowId;
        if((!custom && !def.IsContentMember) || def.SurfaceBodies.Count!=1 || !def.SurfaceBodies[1].IsSolid)
            throw new NoEndsException("Choose a single-solid Content Center member.");
        // Preserve native indices even when a work feature is suppressed or unavailable.
        var candidates=new List<CatalogPort>();
        var points=def.WorkPoints;
        var axes=def.WorkAxes;
        foreach(Face face in def.SurfaceBodies[1].Faces)
        {
            if(!Connection.TryAnnulus(face,true,out var center,out var od,out var id)) continue;
            if(candidates.Any(p=>(p.Center-center).Length<1e-5)) continue;
            var normal=Connection.Normal(face).Unit();
            int point=0,axis=0;
            for(int i=2;i<=points.Count;i++)
            {
                try { if((new XYZ(points[i].Point)-center).Length<1e-5) { point=i; break; } }
                catch(System.Runtime.InteropServices.COMException) { continue; }
            }
            for(int i=4;point>0 && i<=axes.Count;i++)
            {
                try
                {
                    var line=axes[i].Line;
                    if(Math.Abs(new XYZ(line.Direction).Dot(normal))>0.999999 &&
                        (center-new XYZ(line.RootPoint)).Cross(normal).Length<1e-5) { axis=i; break; }
                }
                catch(System.Runtime.InteropServices.COMException) { continue; }
            }
            candidates.Add(new CatalogPort(center,normal,od,id,axis,point>0 ? point-1 : points.Count+candidates.Count));
        }
        // Prefer authored connections. Expose unmarked annuli only when those cannot form a route.
        var authored=candidates.Where(p=>!p.FromGeometry).ToList();
        Ports.AddRange(authored.Count>=2 ? authored : candidates);
        Ports.Sort((a,b)=>a.Number.CompareTo(b.Number));
        if(Ports.Count<2)
            throw new NoEndsException("Fewer than two verifiable circular ends. Choose another member or Custom/Fabricated.");
    }
}

// Map the member's inlet to the confirmed assembly connection without changing its IPT.
internal sealed class CatalogPlacement
{
    internal readonly CatalogMember Member;
    internal readonly CatalogPort Inlet,Outlet;
    internal readonly Connection Source;
    private readonly double roll;
    // The same fitting and roll on another connection.
    internal CatalogPlacement On(Connection source)=>new(source,Member,Inlet,Outlet,roll);
    internal double Length=>(Outlet.Center-Inlet.Center).Length;
    private readonly XYZ localX,localY,localZ,x,y,z;
    internal XYZ End => Position(Outlet.Center);
    internal XYZ Direction => Rotate(Outlet.Normal);
    internal CatalogPlacement(Connection source,CatalogMember member,CatalogPort inlet,CatalogPort outlet,double roll)
    {
        if(!member.Ports.Contains(inlet) || !member.Ports.Contains(outlet) ||
            (inlet.Center-outlet.Center).Length<=1e-5 || !source.CanCreate)
            throw new InvalidOperationException("Choose an inlet and a separate outlet.");
        if(double.IsNaN(roll) || double.IsInfinity(roll)) throw new ArgumentOutOfRangeException(nameof(roll));
        Member=member; Inlet=inlet; Outlet=outlet; Source=source; this.roll=roll;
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