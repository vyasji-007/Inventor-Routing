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

    private void DrawReducer(Segment reducer)
    {
        var x = reducer.LocalX;
        var y = reducer.Inlet.Direction.Cross(x);
        var start = reducer.Inlet.Center;
        var end = reducer.End;
        double r = reducer.Inlet.OD!.Value/2;
        XYZ Radial(int i) => x*Math.Cos(i*Math.PI/24)+y*Math.Sin(i*Math.PI/24);
        for (int i=0;i<48;i++)
        {
            var a = Radial(i);
            var b = Radial(i+1);
            Line(end+a*(reducer.OutletOD/2),end+b*(reducer.OutletOD/2));
            Line(end+a*(reducer.OutletID/2),end+b*(reducer.OutletID/2));
            if (i%12==0) Line(start+a*r,end+a*(reducer.OutletOD/2));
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
        if (preview is { IsReducer: true }) DrawReducer(preview);
        if (preview is { IsElbow: true } bend)
        {
            var last = port.Center;
            int steps = Math.Max(2,(int)Math.Ceiling(bend.AngleRadians*72/Math.PI));
            for (int i=1;i<=steps;i++)
            {
                var next = bend.ArcPoint(bend.AngleRadians*i/steps);
                Line(last,next);
                last = next;
            }
        }
        double pixel = height/Math.Max(1,view.Height);
        if (camera.Perspective)
        {
            pixel *= Math.Max(0.01,(origin-eye).Dot(forward)/(target-eye).Length);
            forward = (origin-eye).Unit();
        }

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