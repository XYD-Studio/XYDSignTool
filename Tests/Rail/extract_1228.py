"""One-time mapping for the 2026-12-28 CDR export. Never overwrites the V2.2 catalog."""
from pathlib import Path
import sys,json,fitz,os
from shapely.geometry import Polygon,LineString
from shapely import symmetric_difference_all
from paths import parts,S
src=Path(sys.argv[1])
pdf=fitz.open(src/'source.pdf')
D=pdf[0].get_drawings()
def flat(items):
 for item in items:
  if 'grp' in item:yield from flat(item['grp'])
  elif item['t']==6:yield item
texts=list(flat(json.loads((src/'cdr.json').read_text('utf8'))))
assert len(D)==4675 and len(set(a['text'] for a in texts if 'XYD-' in a['text']))==58
assert abs(D[1358]['rect'].x0/S-704.933)<.001 and abs(D[2133]['rect'].y0/S-793.1)<.1
def rgb(c):return sum(round(z*255)<<(16-8*i) for i,z in enumerate(c))
def rect(i):return fitz.Rect(D[i]['rect'])
def merge(*ids):
 r=fitz.Rect()
 for j in ids:r|=rect(j)
 return r
def contours(d,r,scale):
 paths=[]
 for seq in parts(d,r.x0,r.y1):
  pts=[(z.real*scale/100,z.imag*scale/100) for z in seq]
  if len(pts)<2:continue
  if d['type']=='s':p=LineString(pts).buffer(max(.35,(d['width'] or .1)*scale/S/2),quad_segs=2)
  elif len(pts)<3:continue
  else:
   p=Polygon(pts)
   if not p.is_valid:p=p.buffer(0)
  if p.area>.001:paths.append(p)
 if not paths:return []
 g=symmetric_difference_all(paths).simplify(.035 if scale==10 else .18,preserve_topology=True)
 return [[[(round(x,3),round(y,3)) for x,y in list(t.coords)[:-1]] for t in [p.exterior,*p.interiors]] for p in getattr(g,'geoms',[g]) if p.geom_type=='Polygon' and p.area>.002]
data={}
black=0x231916
white=0xffffff
def panel(j,scale=10,*,region=None,bg=None,fg=None,keep=None,words=None,auto=False,omit=(),size=None):
 r=region or rect(j)
 assert j not in data
 if bg is None:bg=rgb(D[j]['fill'])
 if fg is None:fg=white if bg in (0x515457,0x003c83,0x565e69,0x3e3938,0xa2e64,0x595757) else black
 width,height=size or (round(r.width*scale/S),round(r.height*scale/S))
 def bound(q):return [(q.x0-r.x0)*scale/S,(r.y1-q.y1)*scale/S,q.width*scale/S,q.height*scale/S]
 lines=[]
 if auto:
  for a in texts:
   x,y,b,h=a['box']
   # Both document axes have an 0.0826 mm PDF offset in this export.
   x=(x-.0826-r.x0/S)*scale;y=(y-.0826-2000+r.y1/S)*scale
   if 0<x+b*scale/2<width and 0<y+h*scale/2<height:
    lines.append([a['text'].strip(),x,y,b*scale,h*scale])
 for t,q,*extra in words or []:
  if isinstance(q,int):q=rect(q)
  if isinstance(q,fitz.Rect):q=bound(q)
  lines.append([t,*q,*extra])
 layers=[]
 if keep is None:
  box=r+(-.15,-.15,.15,.15)
  keep=[k for k,d in enumerate(D) if k!=j and box.contains(d['rect'])]
 for k in keep:
  if k in omit:continue
  d=D[k]
  rings=contours(d,r,scale)
  if rings:layers.append([k,rgb(d['fill'] or d['color']),rings])
 data[j]=dict(w=width,h=height,bg=bg,fg=fg,words=lines,parts=layers)
 return data[j]
# Illuminated, drawn 1:100. Keep the CDR's small A suffix separately editable.
for j in range(1349,1361):panel(j,100,auto=True)
panel(1390,100,auto=True)
panel(1361,100,region=merge(*range(1361,1375)),bg=black,fg=white,keep=range(1362,1375),auto=True)
data[3912]=dict(w=1010,h=590,bg=-1,fg=0xbe7a00,words=[['1 2',0,0,1010,590]],parts=[])
for j in (2190,2192,2194,2209,2202,2189,2167,2166,2165,2164,2163,2162,2219,2218,2217,2216):
 if j in (2190,2192,2167,2166):
  x=149 if j in (2190,2192) else 199
  panel(j,words=[('男' if j in (2190,2167) else '女',[x,104,72,73]),('Men' if j in (2190,2167) else 'Women',[x-39,46,148,42])])
 else:panel(j,auto=True)
# Recover outlined labels from their original ink boxes. Keep the safety glyphs intact.
def warning(j,cn,en,icons,c,e):
 panel(j,keep=icons,words=[(cn,c),(en,e)])
for j in (2275,2309):
 warning(j,'当心滑倒','Warning Slippery Surface',range(j+1,j+8),merge(*range(j+8,j+12)),merge(*range(j+12,j+34)))
panel(2343,keep=range(2344,2351),words=[('当心滑倒',merge(*range(2351,2355))),('Warning Slippery',merge(*range(2355,2370))),('Surface',merge(*range(2370,2377)))])
for j,c,e in [(2409,2411,2410),(2422,2424,2423),(2425,2450,2449),(1667,1679,1680),(1682,1683,1684),(1697,1710,1711),(1769,1771,1772),(1778,1779,1780),(1787,1794,1795)]:
 a,b=('请勿躺卧','No Lying') if j>=2400 else ('禁止吸烟','No Smoking') if j<1769 else ('非饮用水','Not Drinking Water')
 panel(j,words=[(a,c),(b,e)],omit=(c,e))
for j,t,ids in [(1440,'请勿乱扔废弃物',[1449]),(1481,'请勿乱扔废弃物',[1490]),(1491,'请勿乱扔|废弃物',[1500,1501]),(1536,'请勿翻越栏杆',[1562]),(1576,'请勿翻越栏杆',[1602]),(1605,'请勿翻越|栏杆',[1632,1633])]:
 panel(j,auto=True,words=list(zip(t.split('|'),ids)),omit=ids)
for j,n in [(1563,1564),(1712,1713),(1725,1726)]:
 panel(j,auto=True,words=[('No Tossing',n)],omit=[n])
for j,n in [(1386,1387),(1388,1389),(4642,4650),(4591,4592),(4613,4617),(4651,4652)]:
 panel(j,auto=True,words=[('当心烫伤',n)],omit=[n])
panel(2489,keep=range(2490,2498),words=[
 ('请将随身物品（包括肩挎小包）放入危险',[153,95,260,15]),('品检查仪接受安检，并妥善保管，谢谢！',[153,73,260,15]),
 ('Please Put All Luggage and Belongings on',[153,55,252,12]),('to the Conveyor Belt. Thank You for Your',[153,37,248,12]),('Cooperation!',[153,19,77,12])])
panel(2615,bg=white,size=(550,300))
panel(2664,bg=white,region=merge(2664,2665,2670),size=(550,400))
panel(2127,words=[('请站稳扶好',2129),('Please Stand Firm',2130)],omit=[2129,2130])
panel(2932,words=[('禁止停留',2933),('No Stopping',2934)],keep=range(2935,2938))
panel(2944,words=[('紧急停止按钮',2946)],omit=[2946])
panel(4674,keep=[4674],auto=True,bg=-1,fg=white)
for j in (2978,2981):panel(j,words=[('小心台阶',j+1),('Watch Your Step',j+2)],keep=[])
panel(1827)
panel(2995,fg=0x003c83,words=[('某某某站欢迎您',[441,54,318,42]),('Welcome to Xxxxxxxxxx Railway Station',[348,21,504,24])])
panel(3010)
panel(3024,bg=-1,keep=[3024])
panel(3126,words=[('请在黄线外排队等候',3127)],keep=[])
panel(2966,region=merge(*range(2958,2968)),bg=-1,fg=white,keep=range(2958,2968),auto=True)
for j in (3025,3057,4552):
 panel(j,bg=-1,fg=0xe0b282,keep=[*range(j,j+12),j+31],words=[('商务座候车区',[321,451,72,435],'V'),('Business Class Lounge',[266,409,43,477],'R')])
panel(3183,auto=True)
panel(3207)
panel(3234,words=[('禁止通行',merge(*range(3235,3239))),('No Thoroughfare',merge(*range(3239,3253)))],keep=range(3253,3256))
panel(3267,words=[('禁止攀爬',[93,140,365,85]),('No Climbing',[139,74,273,51])])
for j in (3139,3146):panel(j,auto=True)
panel(3151,words=[('请您在',[209,404,383,117]),('此区域等待',[81,211,637,121])],keep=[3152])
panel(3167,words=[('禁止停留',3169)],keep=[3168])
for j in (3155,3160):
 d=panel(j,auto=True)
 for l in d['words']:l.append('R' if l[0].isascii() else 'V')
panel(3292,words=[('动车组停车位置',3293,'V')],keep=[])
for j in (3336,3475,3476):
 panel(j,100,words=[('禁止跳下站台',[0,150,10000,500],'W')],fg=white if j==3476 else black)
# Six ordered rows. Use the artwork from each individual physical sign, including end arrows.
train=sorted((round(d['rect'].y0/S,1),d['rect'].x0,j) for j,d in enumerate(D)
             if rect(4366).contains(d['rect']) and d['fill'] and 29.9<d['rect'].width/S<30.1)
assert len(train)==82
for _,_,j in train:panel(j)
# Metrics for editable lettering in the composite check-in signs.
from fontTools.ttLib import TTFont
fonts=[TTFont(os.path.expandvars(r'%localappdata%\Microsoft\Windows\Fonts\f017.ttf')),TTFont('C:/Windows/Fonts/arial.ttf')]
for ref in range(1349,1361):
 for line in data[ref]['words']:
  f=fonts[line[0].isascii()];m=f.getBestCmap();x=0;boxes=[]
  for ch in line[0]:
   glyph=m[ord(ch)];g=f['glyf'][glyph]
   if g.numberOfContours:boxes.append((x+g.xMin,g.yMin,x+g.xMax,g.yMax))
   x+=f['hmtx'][glyph][0]
  line.extend([max(b[2] for b in boxes)-min(b[0] for b in boxes),max(b[3] for b in boxes)-min(b[1] for b in boxes)])
# Explicit proofreading corrections. Exported CDR stays untouched.
for panel_data in data.values():
 for row in panel_data['words']:
  row[0]={'Reatrooms':'Restrooms','Bewareo Of Gap':'Mind the Gap'}.get(row[0],row[0])
def compact(v):
 if isinstance(v,dict):return {k:compact(x) for k,x in v.items()}
 if isinstance(v,(list,tuple)):return [compact(x) for x in v]
 return round(v,4) if isinstance(v,float) else v
for k,v in data.items():print(k,v['w'],v['h'],len(v['parts']),*[a[0] for a in v['words']])
(src/'increment.json').write_text(json.dumps(compact(data),ensure_ascii=False,separators=(',',':')),encoding='utf8')
