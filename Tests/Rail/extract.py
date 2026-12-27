"""Recompile geometry from the matching CorelDRAW object list and vector PDF export.
python extract.py <folder with cdr.json and source.pdf> (PyMuPDF, Shapely, fontTools).
"""
from pathlib import Path
import sys,os,json,fitz
from fontTools.ttLib import TTFont
from shapely.geometry import Polygon
from paths import parts,polyarc,S
src=Path(sys.argv[1])
doc=fitz.open(src/'source.pdf')
draw=doc[0].get_drawings()
objects=json.loads((src/'cdr.json').read_text('utf8'))
def flat(a):
 if 'grp' in a:
  for item in a['grp']:yield from flat(item)
 else:yield a
labels=[e for item in objects for e in flat(item) if e['t']==6]
def geometry(a,x,y):
 g=Polygon()
 for seq in parts(a,x,y):
  if len(seq)<3:continue
  p=Polygon([(v.real,v.imag) for v in seq])
  if not p.is_valid:p=p.buffer(0)
  if p.area>.02:g=g.symmetric_difference(p)
 g=g.simplify(.23,preserve_topology=True)
 if g.is_empty:return []
 return [[polyarc(t.coords) for t in [p.exterior,*p.interiors]] for p in getattr(g,'geoms',[g]) if p.geom_type=='Polygon' and p.area>.04]
def color(a):
 return sum(round(z*255)<<(16-8*i) for i,z in enumerate(a['fill']))
fonts=[TTFont(os.path.expandvars(r'%localappdata%\Microsoft\Windows\Fonts\f017.ttf')),TTFont('C:/Windows/Fonts/arial.ttf')]
def metric(w,en):
 f=fonts[en];m=f.getBestCmap();x=0;lo=1e9;hi=-1e9;b=1e9;t=-1e9
 for c in w:
  key=m[ord(c)];g=f['glyf'][key]
  if g.numberOfContours:
   lo=min(lo,x+g.xMin);hi=max(hi,x+g.xMax);t=max(t,g.yMax);b=min(b,g.yMin)
  x+=f['hmtx'][key][0]
 return hi-lo,t-b
def bounds(j,r):
 a=draw[j]['rect']
 return [(a.x0-r.x0)*100/S,(r.y1-a.y1)*100/S,a.width*100/S,a.height*100/S]
def panel(j):
 a=draw[j];r=a['rect'];w,h=round(r.width*100/S),round(r.height*100/S)
 x0=r.x0/S+.029;y0=841-r.y1/S+.039
 words=[]
 for txt in labels:
  x,y,tw,th=txt['box']
  x=(x-x0)*100;y=(y-y0)*100;tw*=100;th*=100
  if 0<x+tw/2<w and 0<y+th/2<h:words.append([txt['text'].strip(),x,y,tw,th])
 if j==168: # The horizontal passenger office labels were already converted to curves.
  for n,t in [(170,'客运值班室'),(169,'Passenger Transport Office')]:words.append([t,*bounds(n,r)])
 art=[]
 for k,d in enumerate(draw):
  if k==j or not d['fill'] or not r.contains(d['rect']):continue
  if j==168 and k in (169,170) or j==1236 and k>1245 or j==1299:continue
  b=bounds(k,r)
  if any(b[0]>=x-3 and b[1]>=y-3 and b[0]+b[2]<=x+tw+3 and b[1]+b[3]<=y+th+3 for _,x,y,tw,th in words):continue
  loops=geometry(d,r.x0,r.y1)
  if loops:art.append([k,color(d),*b,loops])
 for item in words:item.extend(metric(item[0],item[0].isascii()))
 return dict(w=w,h=h,bg=color(a),words=words,art=art)
panels=[38,52,60,34,438,427,436,437,449,460,465,448,721,890,78,163,98,218,217,246,899,178,912,168,919,1205,1202,
 1236,964,959,974,989,979,984,994,996,1014,1015,826,852,856,860,864,868,872,876,825,827,828,829,830,831,
 1010,1012,1009,1067,1070,1066,1074,1075,1073,1080,1082,1079,1027,1028,1061,1062,1063,1064,1065,
 1119,1120,1148,1147,1277,1298,1325,1299]
data={j:panel(j) for j in panels}
for j,p in data.items():print(j,len(p['art']),*[w[0] for w in p['words']])
for first,n in [(1295,0),(1322,1)]:
 r=fitz.Rect(draw[first]['rect'])
 indexes=list(range(first,1311 if not n else 1332))
 if not n:indexes=[j for j in indexes if not 1300<=j<=1304]
 for k in indexes:r|=draw[k]['rect']
 data['floor'+str(n)]=[[k,color(draw[k]),*bounds(k,r)] for k in indexes]
def trim(o):
 if isinstance(o,dict):return {k:trim(v) for k,v in o.items()}
 if isinstance(o,(list,tuple)):return [trim(v) for v in o]
 return round(o,6) if isinstance(o,float) else o
Path('catalog.json').write_text(json.dumps(trim(data),ensure_ascii=False,separators=(',',':')),encoding='utf8')
