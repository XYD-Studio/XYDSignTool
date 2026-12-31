"""Reproduce the 2026-12-30 12:24 artwork delta from the matching Corel export."""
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
assert len(draw)==5178 and len(objects)==1865 and abs(pdf[0].rect.height/S-2000)<.01

def flat(items):
 for a in items:
  if a['t']==6:yield a
  if 'grp' in a:yield from flat(a['grp'])
texts=list(flat(objects))
assert len([t for t in texts if 'XYD-' in t['text']])==62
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

# The saved export is page 1, in millimetres after normalisation. Only these panel keys are used.
panels={}
refs=[1,13,17,21,753,754,763,764,773,774,778,4695,4783,4725,4726,4729,4709,4727,4728,
      4745,4746,4747,4763,4764,4765,4781,4800,4784,4801,4782,4817,4818,4834,4850,4851,4852,
      4706,4705,4708,5169,5168,5176,4868,4873,4986,4906,4891,4923,4938,5144]
for ref in refs:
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
   art.append([120000+j,rgb(d),(v.x0-r.x0)*100/S,(r.y1-v.y1)*100/S,v.width*100/S,v.height*100/S,loops])
 print(ref,w,h,[t[0] for t in lines],[a[0] for a in art])
 # Exclude the clock hands from the face so the ByBlock version has contrast.
 if ref in [4709,4729,4747,4765,4784,4801,4818,4834,4852]:
  assert len(art)==16-1
  from shapely.ops import unary_union
  holes=unary_union([Polygon([pt[:2] for pt in a[6][0][0]]) for a in art[1:]])
  art[0][6][0].extend([polyarc(p.exterior.coords) for p in getattr(holes,'geoms',[holes])])
  # Store the coloured version as well to retain the CDR hand colour.
  hands=art[1:]
  art=art[:1]
 panels[120000+ref]=dict(w=w,h=h,bg=rgb(item),words=lines,art=art)
 if len(art)==1 and art[0][0] in (124710,124730,124748,124766,124785,124802,124819,124835,124853):
  panels[120000+ref]['hands']=hands
def compact(v):
 if isinstance(v,dict):return {k:compact(x) for k,x in v.items()}
 if isinstance(v,(list,tuple)):return [compact(x) for x in v]
 return round(v,6) if isinstance(v,float) else v
(src/'dec30.json').write_text(json.dumps(compact(panels),ensure_ascii=False,separators=(',',':')),encoding='utf8')
