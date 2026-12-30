"""Reproduce the 2026-12-29 09:31 artwork delta from the matching Corel export."""
import json, os, sys
from pathlib import Path
import fitz
from fontTools.ttLib import TTFont
from shapely.geometry import Polygon
from paths import parts, polyarc, S

src=Path(sys.argv[1])
pdf=fitz.open(src/'source.pdf')
draw=pdf[0].get_drawings()
objects=json.loads((src/'cdr.json').read_text('utf8'))
assert len(draw)==4693 and len(objects)==1629 and abs(pdf[0].rect.height/S-2000)<.01

def flat(items):
 for a in items:
  if a['t']==6:yield a
  if 'grp' in a:yield from flat(a['grp'])
texts=list(flat(objects))
assert len([t for t in texts if 'XYD-' in t['text']])==59
fonts=[TTFont(os.path.expandvars(r'%localappdata%\Microsoft\Windows\Fonts\f017.ttf')),TTFont('C:/Windows/Fonts/arial.ttf')]
def metric(word):
 font=fonts[word.isascii()]
 cmap=font.getBestCmap();boxes=[];x=0
 for c in word:
  name=cmap[ord(c)];gly=font['glyf'][name]
  if gly.numberOfContours:boxes.append((x+gly.xMin,gly.yMin,x+gly.xMax,gly.yMax))
  x+=font['hmtx'][name][0]
 return [max(b[j+2] for b in boxes)-min(b[j] for b in boxes) for j in (0,1)]
def geometry(item,r):
 shape=Polygon()
 for seq in parts(item,r.x0,r.y1):
  if len(seq)<3:continue
  p=Polygon([(v.real,v.imag) for v in seq])
  if not p.is_valid:p=p.buffer(0)
  if p.area>.02:shape=shape.symmetric_difference(p)
 shape=shape.simplify(.23,preserve_topology=True)
 return [[polyarc(t.coords) for t in [p.exterior,*p.interiors]] for p in getattr(shape,'geoms',[shape]) if p.geom_type=='Polygon' and p.area>.04]
def rgb(item):return sum(round(z*255)<<(16-8*i) for i,z in enumerate(item['fill']))
def words(r,scale):
 result=[]
 for t in texts:
  x,y,a,b=t['box']
  x-=.0826+r.x0/S;y-=.0826+2000-r.y1/S
  if 0<x+a/2<r.width/S and 0<y+b/2<r.height/S:
   result.append([t['text'].strip(),x*scale,y*scale,a*scale,b*scale])
 return result

panels={}
for ref in (4671,1013,1012,1015,4656,4655,4658,4661,4660,4663,4665,4667,4669,4676,4678):
 item=draw[ref];r=item['rect']
 w,h=round(r.width*100/S),round(r.height*100/S)
 lines=words(r,100)
 for line in lines:line.extend(metric(line[0]))
 art=[]
 for j,d in enumerate(draw):
  v=d['rect']
  if j==ref or not d['fill'] or not r.contains(v):continue
  loops=geometry(d,r)
  if loops:
   art.append([90000+j,rgb(d),(v.x0-r.x0)*100/S,(r.y1-v.y1)*100/S,v.width*100/S,v.height*100/S,loops])
 print(ref,w,h,[t[0] for t in lines],[a[0] for a in art])
 assert (w,h,len(lines),len(art)) in ((3000,800,2,4),(4800,750,1,0),(2250,750,3,1),(2400,600,3,1))
 panels[90000+ref]=dict(w=w,h=h,bg=rgb(item),words=lines,art=art)
# Business lounge state 3 keeps the same frame, pictogram and vertical caption.
# Check their contours against the earlier extraction before dropping the arrow.
old=json.loads(Path(__file__).with_name('increment.json').read_text('utf8'))
frame=draw[4533]['rect']
assert not any(frame.contains(d['rect']) and d['rect'].y0>frame.y1-40*S for d in draw)
for i,layer in enumerate(old['4552']['parts'][:-1]):
 d=draw[4533+i];r=d['rect']
 x,y=zip(*(p for poly in layer[2] for ring in poly for p in ring))
 box=[(r.x0-frame.x0)*10/S,(frame.y1-r.y1)*10/S,r.width*10/S,r.height*10/S]
 assert rgb(d)==layer[1] and max(abs(a-b) for a,b in zip(box,[min(x),min(y),max(x)-min(x),max(y)-min(y)]))<.4
gap=words(draw[3164]['rect'],10)
assert {a[0] for a in gap}=={'Beware of Gap','小心站台间隙'}
def compact(v):
 if isinstance(v,dict):return {k:compact(x) for k,x in v.items()}
 if isinstance(v,(list,tuple)):return [compact(x) for x in v]
 return round(v,6) if isinstance(v,float) else v
data=dict(panels=panels,gap=gap,business_layers=[item[0] for item in old['4552']['parts'][:-1]])
(src/'guides.json').write_text(json.dumps(compact(data),ensure_ascii=False,separators=(',',':')),encoding='utf8')
