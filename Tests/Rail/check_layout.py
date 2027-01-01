"""Measure real text outlines and the icon transforms emitted by XYDRail.dll."""
import sys,ctypes as ct,math,tempfile
from pathlib import Path
import ezdxf
from library import library
dll=ct.WinDLL(str(Path(sys.argv[1]).resolve()))
W=ct.c_wchar_p
dll.RailMap.restype=W
dll.RailBuild.argtypes=[ct.c_int,ct.c_int,ct.c_longlong,W,W,W,W,W]
dll.RailBuild.restype=W
def build(k,edit=None,tint=1,route="",ratios=None):
 slots=[line.split('|') for line in dll.RailMap(k).splitlines()]
 words=['A' if ratios and '英文' in slot[1] else slot[-1] for slot in slots]
 settings='16 -1 1'+(' '+' '.join(map(str,ratios)) if ratios else '')
 if edit is not None:
  words[edit]+='候车区域请注意安全' if not words[edit].isascii() else ' Please Allow More Time for Your Journey'
 with tempfile.TemporaryDirectory() as work:
  path=Path(work)/'view.dxf'
  err=dll.RailBuild(k,tint,(1<<len(words))-1,'TestBlock','幼圆' if k in (17,49) else '汉仪中黑简','Arial','\n'.join(words)+'\n'+settings+'\n'+route,str(path))
  assert not err,(k,err)
  doc=ezdxf.readfile(path)
 icons={};texts=[]
 for ref in doc.blocks['TestBlock'].query('INSERT'):
  name=ref.dxf.name
  if 'INK_' not in name:
   icons[name]=ref.dxf.xscale
   continue
  hatch=doc.blocks[name].query('HATCH')[0]
  pts=[(x*ref.dxf.xscale+ref.dxf.insert.x,y*ref.dxf.yscale+ref.dxf.insert.y) for ring in hatch.paths for x,y,b in ring.vertices]
  x,y=zip(*pts)
  texts.append((min(x),max(x),min(y),max(y),ref.dxf.xscale))
 return icons,texts
# Pick the expected edge from the layout, independent of the implementation.
right_edges={(k,f'{page:02}R') for k in (1,4) for page in (1,2,3)}
right_edges.update([(3,'02R'),(5,'02R'),(20,'03M'),(21,'11R'),(21,'12L'),
                    (22,'02R'),(23,'01R'),(58,'02M')])
count=right_count=0
for k in (0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,19,20,21,22,23,24,27,28,30,31,32,33,34,35,36,37,38,39,41,50,52,54,58,59,60,61):
 slots=[line.split('|') for line in dll.RailMap(k).splitlines()]
 icons,items=build(k)
 assert len(items)==len(slots)
 for key in sorted(set(a[0] for a in slots)):
  page=int(key[:2])-1
  if key.endswith('S'):continue
  if k in range(10,15) and page==1 or k==30 and page>=12 or 31<=k<=38 and page%3==2 or k==54 and page>=2:continue
  left=[items[i][0] for i,a in enumerate(slots) if a[0]==key and ('中文' in a[1] or '英文' in a[1])]
  if len(left)<2:continue
  if (k,key) in right_edges:
   right=[items[i][1] for i,a in enumerate(slots) if a[0]==key and ('中文' in a[1] or '英文' in a[1])]
   assert max(right)-min(right)<.05,(k,key,right)
   right_count+=1
   continue
  assert max(left)-min(left)<.05,(k,key,left)
  count+=1
assert right_count==len(right_edges),right_count
print('caption columns',count,'left',right_count,'right')
def check_edge(k,key,side,route='',edit=None):
 slots=[line.split('|') for line in dll.RailMap(k).splitlines()]
 ids=[i for i,a in enumerate(slots) if a[0]==key and ('中文' in a[1] or '英文' in a[1])]
 assert len(ids)==2,(k,key,ids)
 _,items=build(k,ids[edit] if edit is not None else None,route=route)
 edges=[items[i][side] for i in ids]
 assert abs(edges[0]-edges[1])<.05,(k,key,route,edit,edges)
# Long captions, independent arrow position, hidden arrow and reversed order.
for k,key in sorted(right_edges):
 for i in (0,1):check_edge(k,key,1,edit=i)
for k,key,codes in [
 (1,'01R',['3322','3312','0322','3321']), (1,'02R',['1922','1912','0922','1921']),
 (3,'02R',['3322','3312','0322','3321']), (23,'01R',['3322','3312','0322','3321']),
 (19,'01M',['3322','7712','0312','3321']), (60,'01M',['3922','3912','0922','3921']),
 (58,'02M',['3922','3912','0922','3921'])]:
 for i,code in enumerate(codes):check_edge(k,key,int(i<3),key+code+'\n')
for code in ('7921','3912'):
 check_edge(19,'02M',int(code[2]=='2'),'02M'+code+'\n')
for k,key in [(63,'01R'),(63,'02R'),(63,'03R'),(65,'02R'),(66,'01R'),(67,'02R'),(69,'03M'),(73,'01R')]:
 check_edge(k,key,1)
print('PASS custom bilingual ink edges and legacy templates')
for k in [28,30,31,32,33,34,35,36,37,38,39,50,52,54]:
 icons,base=build(k)
 name=next(n for n in icons if n.endswith('A_C'))
 for j in (0,1):
  other,changed=build(k,j)
  ratio=other[name]/icons[name]
  assert 0<ratio<.999,(k,j,ratio)
  for i in [0,1]:
   if i!=j:assert abs(changed[i][4]/base[i][4]-ratio)<.0001,(k,j,ratio,changed[i][4]/base[i][4])
 print('PASS shared scaling',k)

# Measure cap height, baseline and numeral suffix from the emitted DWG-bound outlines.
# No horizontal icon column on station-name panels, vertical captions and stacked states.
for spec in [(.46,.23,.8,.9,.75),(.4,.19,.73,.85,.65)]:
 count=suffixes=0
 for k in range(62):
  slots=[line.split('|') for line in dll.RailMap(k).splitlines()]
  if not any('英文' in a[1] for a in slots):continue
  _,ink=build(k,ratios=spec)
  assert len(ink)==len(slots),(k,len(ink),len(slots))
  for key in sorted(set(a[0] for a in slots)):
   page=int(key[:2])
   def field(role):
    found=[ink[i] for i,a in enumerate(slots) if a[0]==key and role in a[1]]
    return found[0] if len(found)==1 else None
   c,e,n,letter=map(field,['中文','英文','编号','字母'])
   if n and letter:
    assert abs((letter[3]-letter[2])/(n[3]-n[2])-spec[4])<.0005,(k,key,n,letter)
    assert abs(letter[2]-n[2])<.01,(k,key,n,letter)
    suffixes+=1
   if not c or not e or k in (18,25,26,43,45,49,53):continue
   if 10<=k<=14 and page==2 or k==30 and page>12 or 31<=k<=38 and page%3==0 or k==54 and page>2:continue
   a=(c[3]-c[2])/spec[0]
   heights=[(e[3]-e[2])/a,(c[3]-e[2])/a]
   if n:heights.append((n[3]-n[2])/a)
   assert all(abs(x-y)<.0005 for x,y in zip(heights,spec[1:])),(k,key,spec,heights)
   count+=1
 assert count==114 and suffixes==4,(count,suffixes)
 print('PASS',count,'horizontal caption pairs and',suffixes,'separate suffixes',spec)
