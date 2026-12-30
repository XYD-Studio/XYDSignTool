using System;
using System.Collections.Generic;
using System.Linq;

namespace XYDSignTool.CdrImport
{
    internal struct V
    {
        internal readonly double X, Y;
        internal V(double x, double y) { X = x; Y = y; }
        public static V operator +(V a, V b) => new V(a.X + b.X, a.Y + b.Y);
        public static V operator -(V a, V b) => new V(a.X - b.X, a.Y - b.Y);
        public static V operator *(V a, double f) => new V(a.X * f, a.Y * f);
        internal double Cross(V b) => X * b.Y - Y * b.X;
        internal double Dot(V b) => X * b.X + Y * b.Y;
        internal double Length => Math.Sqrt(Dot(this));
        internal V Left => new V(-Y, X);
        internal double ToSegment(V a, V b)
        {
            V d = b - a;
            double t = d.Dot(d) == 0 ? 0 : (this - a).Dot(d) / d.Dot(d);
            return (this - a - d * Math.Max(0, Math.Min(1, t))).Length;
        }
    }

    internal struct Box
    {
        internal readonly V Min, Max;
        internal Box(V a, V b)
        {
            Min = new V(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
            Max = new V(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }
        internal double W => Max.X - Min.X;
        internal double H => Max.Y - Min.Y;
        internal V Anchor(int i) => new V(Min.X + W * (i % 3) / 2, Max.Y - H * (i / 3) / 2);
        internal V[] Corners => new[] { Min, Anchor(8), Max, Anchor(0) };
        internal bool Contains(V p) => p.X >= Min.X && p.Y >= Min.Y && p.X <= Max.X && p.Y <= Max.Y;
        internal bool Contains(Box b) => Contains(b.Min) && Contains(b.Max);
        internal bool Overlaps(Box b) => Max.X >= b.Min.X && Max.Y >= b.Min.Y && Min.X <= b.Max.X && Min.Y <= b.Max.Y;
        internal Box Union(Box b) => new Box(new V(Math.Min(Min.X,b.Min.X), Math.Min(Min.Y,b.Min.Y)),
            new V(Math.Max(Max.X,b.Max.X), Math.Max(Max.Y,b.Max.Y)));
        internal static Box Around(IEnumerable<V> points) => points.Select(p => new Box(p,p)).Aggregate((a,b) => a.Union(b));
        internal bool Crosses(V a, V b, double radius)
        {
            // The segment and rectangle can separate along X, Y, or the segment normal.
            if (Math.Max(a.X,b.X) + radius < Min.X || Math.Min(a.X,b.X) - radius > Max.X ||
                Math.Max(a.Y,b.Y) + radius < Min.Y || Math.Min(a.Y,b.Y) - radius > Max.Y) return false;
            V d = b - a;
            return Math.Abs(d.Cross(Anchor(4) - a)) <= (Math.Abs(d.X)*H + Math.Abs(d.Y)*W)/2 + radius*d.Length;
        }
    }

    internal struct Edge
    {
        internal V End, C1, C2;
        internal bool Cubic;
        internal Edge(V end) : this() { End = end; }
        internal Edge(V c1, V c2, V end) { End = end; C1 = c1; C2 = c2; Cubic = true; }
        internal void Flatten(V a, List<V> points, double error, int depth = 0)
        {
            if (!Cubic || depth >= 20 || (C1.ToSegment(a, End) <= error && C2.ToSegment(a, End) <= error))
            {
                if ((a - End).Length > 1e-10) points.Add(End);
                return;
            }
            V l = (a+C1)*.5, m = (C1+C2)*.5, r = (C2+End)*.5;
            V s = (l+m)*.5, t = (m+r)*.5, mid = (s+t)*.5;
            new Edge(l,s,mid).Flatten(a,points,error,depth+1);
            new Edge(t,r,End).Flatten(mid,points,error,depth+1);
        }
    }

    internal sealed class Contour
    {
        internal V Start;
        internal bool Closed;
        internal readonly List<Edge> Edges = new List<Edge>();
        private List<V> preview;
        internal List<V> Preview => preview ?? (preview = Flatten(.005));

        // Closed contours have an explicit last point here, but not in a CAD polyline.
        internal List<V> Flatten(double error)
        {
            var points = new List<V> { Start };
            foreach (var edge in Edges) edge.Flatten(points[points.Count-1], points, error);
            if (Closed && (Start - points[points.Count-1]).Length > 1e-10) points.Add(Start);
            return points;
        }

        internal static bool Inside(IList<V> ring, V p)
        {
            bool inside = false;
            for (int i=0, j=ring.Count-1; i<ring.Count; j=i++)
            {
                V a=ring[j], b=ring[i];
                if ((a.Y>p.Y) != (b.Y>p.Y) && p.X < a.X + (p.Y-a.Y)*(b.X-a.X)/(b.Y-a.Y)) inside=!inside;
            }
            return inside;
        }

        internal static double Area(IList<V> ring)
        {
            double area=0;
            for (int i=2; i<ring.Count; i++) area += (ring[i-1]-ring[0]).Cross(ring[i]-ring[0]);
            return area*.5;
        }
    }

    internal sealed class CadPath
    {
        internal readonly List<V> Points = new List<V>();
        internal readonly List<double> Bulges = new List<double>();
        internal bool Closed;
        internal List<V> Sample;

        // Reserve part of the error budget for de Casteljau subdivision, the rest for
        // line/arc fitting. Keep hard direction changes and never fit across subpaths.
        internal static CadPath Fit(Contour source, double scale)
        {
            Box b = Box.Around(source.Preview);
            double tol = Math.Min(.01 / scale, Math.Max(b.W,b.H)*.001);
            if (source.Closed && Math.Min(b.W,b.H)>0) tol = Math.Min(tol, Math.Min(b.W,b.H)*.02);
            tol = Math.Max(1e-9,tol);
            var p = source.Flatten(tol*.3);
            var path = new CadPath { Closed=source.Closed, Sample=p };
            int last = p.Count-1;
            for (int i=0; i<last;)
            {
                int end=i+1;
                while (end<last && end-i<1024)
                {
                    V u=p[end]-p[end-1], v=p[end+1]-p[end];
                    if (u.Dot(v)<.94*u.Length*v.Length) break;
                    end++;
                }
                // Find a long valid run without quadratic searches on dense drawings.
                int best=i+1;
                double bulge=0;
                for (int step=2; step/2<end-i; step*=2)
                {
                    int k = Math.Min(end,i+step);
                    double test;
                    if (!TryFit(p,i,k,tol*.7,out test))
                    {
                        int upper=k;
                        while (upper-best>1)
                        {
                            int m=(best+upper)/2;
                            if (TryFit(p,i,m,tol*.7,out test)) { best=m; bulge=test; }
                            else upper=m;
                        }
                        break;
                    }
                    best=k; bulge=test;
                }
                path.Points.Add(p[i]);
                path.Bulges.Add(bulge);
                i=best;
            }
            if (!source.Closed) { path.Points.Add(p[last]); path.Bulges.Add(0); }
            if (source.Closed && path.Points.Count<3 && last>=3)
            {
                // Some CAD releases reject a two-vertex closed hatch boundary.
                int k = path.Points.Count==2 && path.Points[1].ToSegment(p[0],p[1]) < 1e-9 ? 1 : 0;
                if (path.Bulges.Count>k && path.Bulges[k]!=0)
                {
                    V a=path.Points[k], d=path.Points[(k+1)%path.Points.Count]-a;
                    path.Points.Insert(k+1, a+(d-d.Left*path.Bulges[k])*.5);
                    path.Bulges[k]=Math.Tan(.5*Math.Atan(path.Bulges[k]));
                    path.Bulges.Insert(k+1,path.Bulges[k]);
                }
                else
                {
                    path.Points.Clear(); path.Bulges.Clear();
                    for (int i=0;i<last;i++) { path.Points.Add(p[i]); path.Bulges.Add(0); }
                }
            }
            return path;
        }

        private static bool TryFit(List<V> p, int i, int j, double error, out double bulge)
        {
            bulge=0;
            V a=p[i], chord=p[j]-a;
            if (chord.Length<1e-10) return false;
            bool straight=true;
            for (int k=i+1;k<j;k++)
                if (p[k].ToSegment(a,p[j])>error) { straight=false; break; }
            if (straight) return true;
            V half=p[(i+j)/2]-a;
            double cross=half.Cross(chord);
            if (Math.Abs(cross)<1e-14) return false;
            V center=a+(chord+chord.Left*((chord.Dot(half)-half.Dot(half))/cross))*.5;
            double r=(a-center).Length, sweep=0;
            for (int k=i+1;k<=j;k++)
            {
                V u=p[k-1]-center,v=p[k]-center;
                // Check the complete chord, including its closest approach to the center.
                if (Math.Abs(v.Length-r)>error || r-center.ToSegment(p[k-1],p[k])>error) return false;
                double angle=Math.Atan2(u.Cross(v),u.Dot(v));
                if (angle*cross<=0) return false;
                sweep+=angle;
            }
            if (Math.Abs(sweep)>Math.PI+1e-8) return false;
            bulge=Math.Tan(sweep/4);
            return true;
        }
    }
}
