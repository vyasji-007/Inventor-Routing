using System;
using System.Collections.Generic;
using Inventor;

namespace Routing;

// Only interaction graphics are used. Inventor owns their lifetime for the command.
internal sealed class DirectionArrow
{
    private readonly InteractionGraphics graphics;
    private readonly GraphicsCoordinateSet coordinates;
    private readonly GraphicsNode node;
    private readonly Matrix? inverse;
    private readonly List<double> values = new();

    internal DirectionArrow(InteractionGraphics graphics,Inventor.Matrix? frame=null)
    {
        this.graphics = graphics;
        var data = graphics.GraphicsDataSets;
        coordinates = data.CreateCoordinateSet(1);
        var colors = data.CreateColorSet(2);
        colors.Add(1,255,110,12);
        node = graphics.OverlayClientGraphics.AddNode(1);
        if(frame!=null)
        {
            node.Transformation=frame;
            inverse=frame.Copy();
            inverse.Invert();
        }
        node.Selectable = false;
        var lines = node.AddLineGraphics();
        lines.CoordinateSet = coordinates;
        lines.ColorSet = colors;
        lines.ColorBinding = ColorBindingEnum.kOverallColor;
        lines.LineWeight = 4;
        lines.BurnThrough = true;
    }

    private void Line(XYZ start, XYZ end)
    {
        values.Add(start.X); values.Add(start.Y); values.Add(start.Z);
        values.Add(end.X); values.Add(end.Y); values.Add(end.Z);
    }

    internal void Clear(View view)
    {
        node.Visible = false;
        graphics.UpdateOverlayGraphics(view);
    }

    private void Rim(XYZ center,XYZ normal,double diameter)
    {
        var x = Segment.Transverse(normal,0);
        var y = normal.Cross(x);
        XYZ At(int i) => center+(x*Math.Cos(i*Math.PI/24)+y*Math.Sin(i*Math.PI/24))*(diameter/2);
        for (int i=0;i<48;i++) Line(At(i),At(i+1));
    }

    private void DrawPart(Segment part)
    {
        void Ends(int first)
        {
            for (int n=first;n<part.Ends.Length;n++)
            {
                var end = part.Ends[n];
                Rim(part.World(end.Center),part.Turn(end.Normal),end.OD);
                if (part.Kind is Kind.Gasket or Kind.Reducer) Rim(part.World(end.Center),part.Turn(end.Normal),end.ID);
            }
        }
        switch (part.Kind)
        {
            case Kind.Elbow:
                var last = part.ArcPoint(0);
                Line(part.Inlet.Center,last);
                int steps = Math.Max(2,(int)Math.Ceiling(part.AngleRadians*72/Math.PI));
                for (int i=1;i<=steps;i++)
                {
                    var next = part.ArcPoint(part.AngleRadians*i/steps);
                    Line(last,next);
                    last = next;
                }
                Line(last,part.End);
                Ends(1);
                break;
            case Kind.Reducer:
                for (int i=0;i<4;i++)
                {
                    var side = new XYZ(Math.Cos(i*Math.PI/2),Math.Sin(i*Math.PI/2),0);
                    Line(part.World(side*(part.InletOD/2)),part.World(part.Ends[1].Center+side*(part.OutletOD/2)));
                }
                Ends(1);
                break;
            case Kind.Tee:
                var middle = part.World(new XYZ(0,0,part.Crossing));
                foreach (var end in part.Ends) Line(middle,part.World(end.Center));
                Ends(1);
                break;
            case Kind.Flange:
                Ends(0);
                var back = new XYZ(0,0,part.FaceFirst ? part.Thickness : part.Size-part.Thickness);
                Rim(part.World(back),part.Inlet.Direction,Math.Max(part.InletOD,part.OutletOD));
                break;
            case Kind.Gasket: Ends(0); break;
            case Kind.Olet:
                // The line runs along the pipe from the end where the distance starts.
                Rim(part.Inlet.Center,part.Axis,part.PipeOD);
                Line(part.Inlet.Center,part.Origin);
                Line(part.Origin,part.End);
                XYZ Level(double share) => part.World(new XYZ(part.PipeOD/2+part.Size*share,0,0));
                Rim(Level(0),part.OutletDirection,part.BaseOD);
                Rim(Level(Segment.Shoulder),part.OutletDirection,part.BaseOD);
                Rim(Level(Segment.Neck),part.OutletDirection,part.OutletOD);
                Ends(0);
                break;
        }
    }

    // Port numbers, drawn as strokes that face the viewer beside each end.
    private static readonly double[][] digits =
    {
        new[] { -.4,.6, 0,1, 0,-1 },
        new[] { -.5,1, .5,1, .5,0, -.5,0, -.5,-1, .5,-1 },
        new[] { -.5,1, .5,1, .5,0, -.5,0, .5,0, .5,-1, -.5,-1 }
    };
    private void DrawNumbers(Segment tee,XYZ view,XYZ screenUp,double pixel)
    {
        var across = view.Cross(screenUp).Unit();
        var upward = across.Cross(view).Unit();
        foreach (var end in tee.Ends)
        {
            var beside = tee.Turn(end.Normal).Cross(view);
            var at = tee.World(end.Center)+(beside.Length>.05 ? beside.Unit() : across)*(end.OD/2+pixel*18);
            var path = digits[end.Number-1];
            XYZ Point(int i) => at+(across*path[i]+upward*path[i+1])*(pixel*9);
            for (int i=0;i+3<path.Length;i+=2) Line(Point(i),Point(i+2));
        }
    }

    private void DrawCatalog(CatalogPlacement plan)
    {
        // Mark measured port planes only. The connecting lines are schematic.
        foreach(var end in plan.Member.Ports)
        {
            var p=plan.Position(end.Center);
            var n=plan.Rotate(end.Normal);
            var x=Segment.Transverse(n,0);
            var y=n.Cross(x);
            XYZ Rim(int i) => p+(x*Math.Cos(i*Math.PI/24)+y*Math.Sin(i*Math.PI/24))*(end.OD/2);
            for(int i=0;i<48;i++) Line(Rim(i),Rim(i+1));
            if(end!=plan.Inlet) Line(plan.Source.Center,p);
        }
    }

    internal string Show(Connection port, View view,Segment? preview,CatalogPlacement? catalog)
    {
        values.Clear();
        var camera = view.Camera;
        camera.GetExtents(out _,out double height);
        var eyePosition=camera.Eye;
        var targetPosition=camera.Target;
        var cameraUp=camera.UpVector;
        if(inverse!=null)
        {
            eyePosition.TransformBy(inverse);
            targetPosition.TransformBy(inverse);
            cameraUp.TransformBy(inverse);
        }
        var eye=new XYZ(eyePosition);
        var target=new XYZ(targetPosition);
        var forward = (target-eye).Unit();
        var origin = catalog?.End ?? preview?.End ?? port.Center;
        var axis = catalog?.Direction ?? preview?.OutletDirection ?? port.Direction;
        if(catalog!=null) DrawCatalog(catalog);
        if (preview != null) DrawPart(preview);
        double pixel = height/Math.Max(1,view.Height);
        if (camera.Perspective)
        {
            pixel *= Math.Max(0.01,(origin-eye).Dot(forward)/(target-eye).Length);
            forward = (origin-eye).Unit();
        }

        if (preview is { Kind: Kind.Tee }) DrawNumbers(preview,forward,new XYZ(cameraUp),pixel);
        var transverse = axis.Cross(forward);
        string legend = "";
        if (transverse.Length < 0.12)
        {
            // Looking down the axis: dot points towards the viewer, cross points away.
            var right = forward.Cross(new XYZ(cameraUp)).Unit();
            var up = right.Cross(forward).Unit();
            XYZ OnCircle(double a) => origin + (right*Math.Cos(a)+up*Math.Sin(a))*(pixel*17);
            for (int i=0;i<40;i++)
                Line(OnCircle(i*Math.PI/20),OnCircle((i+1)*Math.PI/20));
            if (axis.Dot(forward)>0)
            {
                foreach (int sign in new[] {-1,1})
                {
                    var delta = (right + up*sign)*(pixel*7);
                    Line(origin-delta,origin+delta);
                }
                legend = "Cross points away from you";
            }
            else
            {
                for (int i=-2;i<=2;i++)
                    Line(origin+(right*i-up*2)*pixel,origin+(right*i+up*2)*pixel);
                legend = "Dot points toward you";
            }
        }
        else
        {
            // A camera-facing arrowhead stays legible even at an oblique angle.
            double length = pixel*Math.Min(150,view.Height*0.22)/transverse.Length;
            var tip = origin + axis*length;
            var wing = transverse.Unit()*(pixel*10);
            Line(origin,tip);
            for (int i=0;i<=8;i++)
            {
                var basePoint = tip-axis*(length*0.2);
                Line(tip,basePoint + wing*((i-4)/4.0));
            }
            Line(origin-transverse.Unit()*(pixel*5),origin+transverse.Unit()*(pixel*5));
        }
        double[] xyz = values.ToArray();
        coordinates.PutCoordinates(ref xyz);
        node.Visible = true;
        graphics.UpdateOverlayGraphics(view);
        return legend;
    }
}