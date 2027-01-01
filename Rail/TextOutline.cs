using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool.Rail
{
    internal static class TextOutline
    {
        static void Append(Drawing d,BlockTableRecord space,DBText text,bool edges)
        {
            if(string.IsNullOrWhiteSpace(text.TextString))return;
            var style=d.Get<TextStyleTableRecord>(text.TextStyleId);
            var font=style.Font;
            if(string.IsNullOrEmpty(font.TypeFace)||style.IsVertical||style.FileName.EndsWith(".shx",StringComparison.OrdinalIgnoreCase)||
                text.TextString.Contains("%%")||text.HasFields||text.TextString.IndexOfAny(new[]{'\t','\r','\n'})>=0)
                throw new InvalidOperationException("含 SHX、竖排、字段或控制码，已保留原文");
            var loops=Native.Rings(font.TypeFace,text.TextString,(font.Bold?1:0)|(font.Italic?2:0));
            var plane=Matrix3d.WorldToPlane(text.Normal);
            var pos=text.Position.TransformBy(plane);
            double a=Math.Cos(text.Rotation),b=Math.Sin(text.Rotation);
            var h=new Hatch();
            h.SetDatabaseDefaults(d.Db);h.SetPropertiesFrom(text);
            space.AppendEntity(h);d.Tr.AddNewlyCreatedDBObject(h,true);
            h.Normal=text.Normal;h.Elevation=pos.Z;
            h.SetHatchPattern(HatchPatternType.PreDefined,"SOLID");h.Associative=false;
            h.HatchStyle=HatchStyle.Normal;
            foreach(var loop in loops){
                var points=new Point2dCollection();
                var bulges=new DoubleCollection();
                for(int i=0;i<loop.Length;i+=2){
                    double x=(loop[i]*text.WidthFactor+loop[i+1]*Math.Tan(text.Oblique))*text.Height*(text.IsMirroredInX?-1:1);
                    double y=loop[i+1]*text.Height*(text.IsMirroredInY?-1:1);
                    points.Add(new Point2d(pos.X+a*x-b*y,pos.Y+b*x+a*y));bulges.Add(0);
                }
                if(edges){
                    var edge=new Polyline(points.Count);
                    edge.SetDatabaseDefaults(d.Db);edge.SetPropertiesFrom(text);
                    edge.Normal=text.Normal;edge.Elevation=pos.Z;
                    for(int i=0;i<points.Count;i++)edge.AddVertexAt(i,points[i],0,0,0);
                    edge.Closed=true;
                    space.AppendEntity(edge);d.Tr.AddNewlyCreatedDBObject(edge,true);
                }
                // AppendLoop interprets the final point as the closing vertex.
                points.Add(points[0]);bulges.Add(0);
                h.AppendLoop(HatchLoopTypes.Polyline,points,bulges);
            }
            h.EvaluateHatch(true);
            if(h.NumberOfLoops!=loops.Count)throw new InvalidOperationException("转曲轮廓不完整");
        }
        internal static void Convert(Drawing d,Entity original,bool edges=false)
        {
            if(original.HasFields)throw new InvalidOperationException("文字含字段，已保留");
            var space=d.Get<BlockTableRecord>(original.OwnerId);
            Drawing.Write(space);
            if(original is MText mt){
                if(mt.BackgroundFill||mt.Contents.Contains(@"\S"))throw new InvalidOperationException("含遮罩或堆叠，已保留原文");
                var parts=new DBObjectCollection();
                try{
                    mt.Explode(parts);
                    if(parts.Count==0||parts.Cast<DBObject>().Any(p=>!(p is DBText)))
                        throw new InvalidOperationException("多行文字有特殊装饰，已保留原文");
                    foreach(DBText piece in parts)Append(d,space,piece,edges);
                }finally{foreach(DBObject part in parts)part.Dispose();parts.Dispose();}
            }else if(original.GetType()==typeof(DBText))Append(d,space,(DBText)original,edges);
            else throw new InvalidOperationException("仅支持普通单行、多行文字");
            Drawing.Write(original);original.Erase();
        }
    }
}
