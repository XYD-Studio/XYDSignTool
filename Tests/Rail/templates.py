"""Offline compiler for the CDR-derived action graphs. Run in this directory (tested with ezdxf 1.3.5).
@...@ slots are calibrated by the native module before DXFIN. No Python in the installer.
"""
from dyn import *
import re
root=Path('../../Native/Rail')
art=json.load(open('paths.json'))
from library import library,unlit,legacy_guide,plate_modes,legacy,revised,routes,metadata_line
import struct
names=[d.states for d in library]
catalog=json.loads(Path('catalog.json').read_text('utf8'))
increment=json.loads(Path('increment.json').read_text('utf8'))
guides=json.loads(Path('guides.json').read_text('utf8'))
assert not (catalog.keys() & guides['panels'].keys())
catalog.update(guides['panels'])
catalog.update(json.loads(Path('dec30.json').read_text('utf8')))
increment['3183']['words']=guides['gap']
increment['4552']['parts']=[p for p in increment['4552']['parts'] if p[0] in guides['business_layers']]
def safety(c):return (c>>16)>=185 and (c>>8&255)<85 and (c&255)<80
resources={}
def mask(w,h,x=0):
 pts=[(x-w/2,-h/2),(x+w/2,-h/2),(x+w/2,h/2),(x-w/2,h/2)]
 m=bl.b.add_wipeout(pts)
 # AutoCAD recomputes clip vertices in normalized, square image coordinates.
 m.dxf.v_pixel=(0,w,0)
 m.set_boundary_path([(-.5,.5),(.5,.5),(.5,.5-h/w),(-.5,.5-h/w)])
 return m
def panel(w,h,x,color,withmask=True):
 els=[mask(w,h,x)] if wipe and withmask else []
 els.append(box(bl.b,w,h,x))
 if tint:
  bg=bl.b.add_solid([(x-w/2,-h/2),(x+w/2,-h/2),(x-w/2,h/2),(x+w/2,h/2)])
  bg.rgb=color;els.append(bg)
 return els
def stretch(p,panels,idx,point='End',ang=0):
 bl.stretch(p,[(e,[5-i if e.dxftype()=='SOLID' and i>=2 else i for i in idx]) for pn in panels for e in pn],angle=ang,point=point)
def pair(pn,w,h,prefix='外框',minw=100):
 a=bl.param(prefix+'横向图长',(-w/2,0),(w/2,0),center=True,mn=minw)
 b=bl.param(prefix+'纵向图长',(0,-h/2),(0,h/2),center=True,mn=20 if kind>=27 else 80)
 stretch(a,[pn],[1,2]);stretch(a,[pn],[0,3],'Base')
 stretch(b,[pn],[2,3]);stretch(b,[pn],[0,1],'Base')
 return a,b
def calibrated(key,w,h,sidecap=0,single=False):
 # The movement of the auxiliary end points computes min(height, width * k).
 D=bl.param('差'+key,(0,0),('@d'+key+'@',.003),False,False,True)
 R=bl.param('幅'+key,(0,0),('@r'+key+'@',0),False,False,True)
 T=bl.param('适配'+key,(0,0),('@t'+key+'@',0),False,False,True)
 bl.stretch(w,[],'@k'+key+'@',0,[(D,[1]),(T,[1])])
 bl.stretch(h,[],1,math.pi/2,[(D,[1])])
 bl.stretch(h,[],1,-math.pi/2,[(T,[1])])
 bl.scale(D,[],(0,0),[R])
 bl.stretch(R,[],1,math.pi,[(T,[1])])
 if sidecap:
  delta=bl.param('侧差'+key,(0,0),('@a'+key+'@',.003),False,False,True)
  distance=bl.param('侧幅'+key,(0,0),('@b'+key+'@',0),False,False,True)
  capped=bl.param('侧限'+key,(0,0),('@c'+key+'@',0),False,False,True)
  bl.stretch(T,[],.5,0,[(delta,[1]),(capped,[1])])
  bl.scale(delta,[],(0,0),[distance])
  bl.stretch(distance,[],1,math.pi,[(capped,[1])])
  T=capped
 return T
def addgroup(state,where,icon,t,origin,moves,title,words):
 group=f'{state:02}{where}'
 els=[]
 if icon:
  name='XYD_RAIL_ART_'+str(icon)+where
  if name not in pr.d.blocks:
   child=pr.d.blocks.new(name);child.block_record.dxf.explode=0
   cw,ch=[(1500 if icon in (176,174) else 2300,600),(8000,1000),(2000,1000)][kind]
   for _,bb,loops in art[str(icon)]:
    if kind==1 and ('L' if bb[0]<2200 else 'R' if bb[0]>5800 else 'M')!=where:continue
    e=child.add_hatch(color=0);e.set_solid_fill(color=0,style=0)
    for n,ring in enumerate(loops):e.paths.add_polyline_path([(round(x-cw/2,4),round(y-ch/2,4),a) for x,y,a in ring],is_closed=True,flags=1 if n==0 else 0)
  e=bl.b.add_blockref(name,(0,0),dxfattribs={'color':0})
  if tint:e.rgb=(255,255,255)
  inserts[e.dxf.handle]=group
  els.append(e)
 for lang,word in enumerate(words):
  tag=f'{state:02}'+dict(L='左',R='右',M='主',S='屏')[where]+('英文' if lang else '中文')
  slots.append('|'.join((group,tag,title+str(lang),word)))
  e=bl.b.add_point((0,0));points[e.dxf.handle]=len(slots)-1;els.append(e)
 sc=[]
 for p in (t,u):
  bl.scale(p,els,(origin,0));sc.append(len(bl.nodes))
 for p,mul,sgn in moves:
  bl.move(p,els,mul,math.pi if sgn<0 else 0,sc)
  for dest in sc:bl.edge(len(bl.nodes),dest)
 return els
def build():
 global pr,bl,points,inserts,slots,u,layout,hidden
 pr=Project();points={};inserts={};slots=[];layout=[];hidden={}
 for sty,fn,family,num in [('铁路标识中文','f017.ttf','汉仪中黑简',8326),('铁路标识英文','arial.ttf','Arial',34)]:
  st=pr.d.styles.new(sty,dxfattribs={'font':fn});st.set_xdata('ACAD',[(1000,family),(1071,num)])
 bl=Dyn(pr,'XYD_RAIL_TEMPLATE')
 if d.mode in plate_modes:
  plates()
  return
 if kind>=3 or modern and kind in (1,2):
  panelset()
  return
 if kind==0:
  mid=panel(2300,600,0,(81,84,87));w,h=pair(mid,2300,600)
 elif kind==1:
  mid=panel(8000,1000,0,(0,60,131));w,h=pair(mid,8000,1000,minw=500)
 else:
  mid=panel(4000,1000,0,(35,25,22));right=panel(2000,1000,3000,(0,121,108));left=panel(2000,1000,-3000,(0,121,108))
  w,h,sw,sh=screenaxes(mid,left,right,[(False,True)]*2+[(True,False)]*2+[(True,True)]*2)
 u=bl.param('图文微调图长',(0,0),(100,0),grip=False,mn=1,mx=100,desc='比例为 1 时，输入 100 恢复自动排版')
 states={}
 for i,n in enumerate(d.states,1):
  cur=mid.copy()
  if kind==0:
   t=calibrated(str(i),w,h)
   word=['卫生间','Restrooms'] if i<7 else ['男','Men'] if i==7 else ['女','Women']
   cur+=addgroup(i,'M',[379,375,370,368,367,348,176,174][i-1],t,0,[],word[0],word)
  elif kind==1:
   t=calibrated(str(i),w,h,i<4)
   cur+=addgroup(i,'M',412,t,0,[],'进站口',['进站口','Entrance'])
   for sg,pic,margin,ticket in ([(-1,412,224.48,1),(1,412,184.23,0)] if i==1 else [(-1,438,175.42,0),(1,438,233.29,1)] if i==2 else [(1,438,233.29,1)] if i==3 else []):
    word=['售票处','Tickets'] if ticket else ['出站口','Exit']
    cur+=addgroup(i,'L' if sg<0 else 'R',pic,t,sg*(4000-margin),[(w,1,sg)],word[0],word)
  else:
   t=calibrated(str(i),w,h,single=True);ts=calibrated(str(i)+'s',sw,sh)
   cur+=addgroup(i,'S',None,ts,0,[],'动态屏',['动态屏'])
   for sg in ([1] if i<3 else [-1] if i<5 else [-1,1]):
    cur+=left if sg<0 else right
    cur+=addgroup(i,'L' if sg<0 else 'R',255 if i in (2,3,6) else 259,t,sg*3000,[(w,.5,sg),(sw,1,sg)],'出站口',['出站口','Exit'])
  states[f'{i:02} '+n]=cur
 finish(states,sw if kind==2 else w,sh if kind==2 else h)
def finish(states,a,b):
 for label,value in [('标识宽度',d.width),('标识高度',d.height)]+([('动态屏宽度',d.sw),('动态屏高度',d.sh)] if d.sw else [])+[('图文比例',100),('独立状态编号',0)]:
  ft=bl.b.add_attdef(label,(0,0),str(value),height=1,dxfattribs={'flags':9,'lock_position':1,'prompt':label})
  for el in states.values():el.append(ft)
 bl.b.block_record.entity_space.entities.sort(key=lambda e:0 if e.dxftype()=='WIPEOUT' else 1)
 v=bl.vis((-(d.sw or d.width)/2,(d.sh or d.height)/2),states)
 for index,excluded in hidden.items():
  tags=bl.nodes[v];ix=tags.index((303,list(states)[index]))+2
  ix+=tags[ix-1][1]
  assert tags[ix][0]==95
  tags[ix]=(95,tags[ix][1]-len(excluded))
  for n in excluded:tags.pop(tags.index((333,bl.ids[n]),ix))
 bl.move(a,[],angle=math.pi,aux=[v]);bl.move(b,[],aux=[v])
 glyphs={}
 for idx in range(len(slots)):
  glyph=pr.d.blocks.new('XYD_GLYPH_SLOT_'+str(idx)+'_')
  glyph.block_record.dxf.explode=0
  glyphs[glyph.add_point((0,0)).dxf.handle]=idx
 if modern and kind in routes:
  empty=pr.d.blocks.new('XYD_RAIL_EMPTY')
  empty.block_record.dxf.explode=0
  for j,defs in enumerate(routes[kind],1):
   for spec in defs.split():record('O',f'{j:02}'+spec[0],spec[1:])
 pr.save('tmp')
 s=Path('tmp.dxf').read_text(encoding='utf8');Path('tmp.dxf').unlink()
 # Use native IDs for all generated entities, keeping their action/visibility links intact.
 lines=s.splitlines();out=[]
 for k in range(0,len(lines),2):
  if lines[k].strip()=='0':rec=lines[k+1];handle=''
  if lines[k].strip()=='5':handle=lines[k+1]
  if rec=='INSERT' and handle in inserts and lines[k].strip()=='2' and modern and kind in routes:
   g=inserts[handle]
   out+=['  2','@ref'+g+'@',' 50','@angle'+g+'@']
   record('B',g,lines[k+1])
   continue
  if rec=='INSERT' and handle in inserts and lines[k].strip()=='10':
   g=inserts[handle]
   out+=[' 41','@s'+g+'@',' 42',('@v' if d.mode=='wall' else '@s')+g+'@',' 43','@s'+g+'@',' 10','@x'+g+'@'];continue
  if rec=='INSERT' and handle in inserts and lines[k].strip()=='20':
   out+=[' 20','@y'+inserts[handle]+'@'];continue
  out+=lines[k:k+2]
 s='\n'.join(out)+'\n'
 for hnd,idx in glyphs.items():
  start=s.index('  0\nPOINT\n  5\n'+hnd+'\n')
  end=s.index('  0\nENDBLK',start)
  rec=s[start:end].replace('POINT','@entity'+str(idx)+'@',1)
  rec=rec[:rec.index('100\nAcDbPoint')]+'@glyph'+str(idx)+'@'
  s=s[:start]+rec+s[end:]
  s=s.replace('XYD_GLYPH_SLOT_'+str(idx)+'_','@child'+str(idx)+'@')
 for hnd,idx in points.items():
  start=s.index('  0\nPOINT\n  5\n'+hnd+'\n');end=s.index('1001\nAcDbBlockRepETag',start)
  rec=s[start:end].replace('POINT','@type'+str(idx)+'@',1)
  rec=rec[:rec.index('100\nAcDbPoint')]+'@word'+str(idx)+'@'
  s=s[:start]+rec+s[end:]
 s=s.replace('XYD_RAIL_TEMPLATE','@name@')
 s=re.sub(r'(1001\nAcDbDynamicBlockGUID\n1000\n).*',r'\g<1>@guid@',s)
 s=re.sub(r'(1001\nACAD\n1000\n)(汉仪中黑简|Arial)',lambda m:m[1]+('@cn@' if m[2]=='汉仪中黑简' else '@en@'),s)
 s=s.replace('WipeOut\n 90\n127\n','WipeOut|Product Desc: Object Enabler for WipeOut entity | Company: Autodesk, Inc. | WEB Address: www.autodesk.com\n 90\n2175\n')
 s=s.replace('283\n0\n360\n0\n 71\n2\n','283\n0\n290\n0\n360\n0\n 71\n2\n')
 if d.mode=='round':
  for v,k in [(d.width*.5,'rw'),(d.height*.5,'rh')]:
   for sign in (-1,1):
    s=s.replace('\n'+str(sign*(v-16.123456))+'\n','\n@'+k+str(sign)+'@\n')
  assert all('@'+axis+str(sign)+'@' in s for axis in ('rw','rh') for sign in (-1,1))
 if d.mode=='wall':
  for c in (0xfff100,0x00a1e9):s=s.replace('420\n'+str(c)+'\n','420\n@bg'+str(c)+'@\n')
 resources[10+6*template+variant]=s
 resources[10+6*template+4]='\n'.join(slots)
 resources[10+6*template+5]='\n'.join(layout)
def screenaxes(mid,left,right,options):
 W,H,S=d.width,d.height,d.sw
 w=bl.param('单牌横向图长',(S/2,0),(S/2+W,0),False,False,True,mn=100)
 h=bl.param('单牌纵向图长',(0,-H/2),(0,H/2),False,False,True,center=True,mn=80)
 grips={}
 for sign,side in [(-1,'左'),(1,'右')]:
  x=sign*(S+W)*.5
  # Separate native handles allow the visibility table to hide the inactive side.
  grips[sign]=(bl.param(side+'牌宽夹点',(sign*S/2,0),(sign*(S/2+W),0),show=False,mn=1),
               bl.param(side+'牌高夹点',(x,-H/2),(x,H/2),show=False,center=True,mn=1))
 for index,(hasL,hasR) in enumerate(options):
  if not hasL:hidden[index]=grips[-1]
  elif not hasR:hidden[index]=grips[1]
 sw,sh=pair(mid,S,d.sh,'屏幕')
 for sign,els in [(-1,left),(1,right)]:
  ang=math.pi if sign<0 else 0
  a,b=grips[sign];other,tall=grips[-sign]
  bl.stretch(a,[],1,ang,[(w,[1])])
  bl.move(a,[],1,math.pi,[other])
  bl.stretch(b,[],1,0,[(h,[1])])
  bl.stretch(b,[],1,0,[(h,[0])],point='Base')
  bl.move(b,[],1,0,[tall])
  stretch(w,[els],[1,2] if sign>0 else [0,3],ang=ang)
  bl.move(sw,els,angle=ang,aux=[a,b])
  bl.move(w,[],mul=.5,angle=ang,aux=[b])
 stretch(h,[right,left],[2,3]);stretch(h,[right,left],[0,1],'Base')
 return w,h,sw,sh

def color(c):return ((c>>16)&255,(c>>8)&255,c&255)
def record(*values):layout.append(' '.join(str(round(t,6)) if type(t)==float else str(t) for t in values))
def objects(i,ref,side,key,t,origin=(0,0),moves=(),region='M'):
 src=(increment if kind==26 else catalog)[str(ref)]
 X,Y=origin
 def take(x,w):
  if d.mode!='gate':return True
  v=x+w/2
  return ('L' if v<2100 else 'R' if v>5900 else 'M')==region
 art=[a for a in src.get('art',[]) if take(a[2],a[4])]
 lines=[a for a in src['words'] if take(a[1],a[3])]
 if not art and not lines:return []
 group=f'{i:02}'+side;els=[]
 base=min(a[2] for a in art) if region=='L' else max(a[2]+a[4] for a in art)-src['w'] if region=='R' else 0
 if base:X=math.copysign(d.width*.5,-base)+base
 fg=0xe0b282 if ref==1236 else 0xffffff
 if side in ('S','A','B'):fg=-1
 # In the last standalone platform layout the bilingual column ends at the number.
 record('G',group,key,X,Y,base,fg,src['h'],int(d.mode=='gate' and side in ('L','R')),*([0,'R'] if ref in (94678,124783,124850,124851) else []))
 # Store each picture at its original offset. Text columns can then push arrows apart.
 for j,c,x,y,w,h,paths in art:
  tag='P'+str(j)
  block='XYD_RAIL_CDR_'+str(j)
  clock=tint and 'hands' in src
  if clock:block+='_CLOCK'
  if block not in pr.d.blocks:
   child=pr.d.blocks.new(block);child.block_record.dxf.explode=0
   for rings in paths:
    e=child.add_hatch(color=0);e.set_solid_fill(color=0,style=0)
    for n,ring in enumerate(rings):e.paths.add_polyline_path(ring,is_closed=True,flags=1 if not n else 0)
   if clock:
    for _,ink,_,_,_,_,components in src['hands']:
     for rings in components:
      mark=child.add_hatch(color=0);mark.set_solid_fill(color=0,style=0);mark.rgb=color(ink)
      for n,ring in enumerate(rings):mark.paths.add_polyline_path(ring,is_closed=True,flags=1 if not n else 0)
  e=bl.b.add_blockref(block,(0,0),dxfattribs={'color':0})
  if tint or safety(c):e.rgb=color(c)
  inserts[e.dxf.handle]=tag;els.append(e)
  # A directional arrow has a nine-segment contour. Its slot is separate
  # from the framed icon so it can be hidden without hiding the text.
  arrows={51,59,441,443,431,455,450,459,464,960,1124,1152,91014,91016,94666,94679,
          120024,120029,120047,120008,120042,124696,124707,125162,125170,125177,
          124872,124874,125000,124907,124905,124937,124939}
  record('D' if modern and j in arrows else 'A',tag,x,y,w,h)
 if not art and not lines:raise ValueError(ref)
 langName=next((v[0] for v in lines if not v[0].isascii()),'站台')
 numbers=0
 for word,x,y,w,h,dw,dh in sorted(lines,key=lambda v:(v[0].isascii(),v[1])):
  en=word.isascii()
  suffix='英文' if en else '中文'
  role=langName+str(int(en))
  if kind==26 and word=='A':suffix='字母';role='检票'+side+'字母1'
  if word.isdigit():
   numbers+=1;suffix='编号'+('二' if numbers==2 else '')
   role=('站台'+side if d.mode=='screen' and kind!=6 else '标识')+suffix+'1'
  elif word.startswith('('):suffix='括号';role='括号1'
  tag=group[:2]+dict(M='主',L='左',R='右',S='屏',A='左屏',B='右屏')[side]+suffix
  idx=len(slots)
  slots.append('|'.join((group,tag,role,word)))
  record('T',idx,x,y,w,h,dw,dh)
  e=bl.b.add_point((0,0));points[e.dxf.handle]=idx;els.append(e)
 sc=[]
 for p in (t,u):
  bl.scale(p,els,(X,Y));sc.append(len(bl.nodes))
 for p,mul,angle in moves:
  bl.move(p,els,mul,angle,sc)
  for dest in sc:bl.edge(len(bl.nodes),dest)
 return els

def floorstate(i,w,h):
 # Keep the plinth, posts, reveal and header depths constant while stretching the display.
 els=[];rows=catalog['floor'+str(i-1)]
 for k,c,x,y,a,b in rows:
  x=round(x);y=round(y);a=round(a);b=round(b)
  px=x+a/2-1800;py=y+b/2-1200
  e=box(bl.b,a,b,px,py);pn=[e]
  if tint:
   f=bl.b.add_solid([(x-1800,y-1200),(x+a-1800,y-1200),(x-1800,y+b-1200),(x+a-1800,y+b-1200)])
   f.rgb=color(c);pn.append(f)
  els+=pn
  if a<100:bl.move(w,pn,angle=math.pi if px<0 else 0)
  else:stretch(w,[pn],[1,2]);stretch(w,[pn],[0,3],'Base')
  if b>=1200:stretch(h,[pn],[2,3]);stretch(h,[pn],[0,1],'Base')
  else:bl.move(h,pn,point='Base' if py<0 else 'End')
  if k in (1298,1299,1325):
   key=str(k)
   ht=bl.param('牌额高'+key,(0,0),(0,b),False,False)
   t=calibrated(key,w,ht)
   record('F',key,3600,b,150,0)
   els+=objects(i,k,'S' if k==1299 else 'M',key,t,(0,py),[(h,1,0)])
 return els

def twin(i,refs,w,h,sw,sh):
 # The reference point is the centre of the clock. sw drives both displays.
 W,S=d.width,d.sw
 cur=[]
 for idx,(ref,side) in enumerate(zip(refs,'LASBR')):
  display=idx in (1,3)
  sign=-1 if idx<2 else 1
  ang=math.pi if sign<0 else 0
  width,height=(S,d.sh) if display else (W,d.height)
  x=0 if idx==2 else sign*((W+S)*.5 if display else W+S)
  pn=panel(width,height,x,color(catalog[str(ref)]['bg']))
  def edge(axis,indices,mul,angle):
   bl.stretch(axis,[(e,[5-i if e.dxftype()=='SOLID' and i>=2 else i for i in indices]) for e in pn],mul,angle)
  if idx==2:
   edge(w,[0,3],.5,math.pi);edge(w,[1,2],.5,0);moves=[]
  elif display:
   edge(sw,[0,3] if sign<0 else [1,2],2,ang)
   bl.move(w,pn,.5,ang);moves=[(w,.5,ang),(sw,1,ang)]
  else:
   edge(w,[0,3] if sign<0 else [1,2],1.5,ang)
   edge(w,[1,2] if sign<0 else [0,3],.5,ang)
   bl.move(sw,pn,2,ang);moves=[(w,1,ang),(sw,2,ang)]
  a,b=(sw,sh) if display else (w,h)
  stretch(b,[pn],[2,3]);stretch(b,[pn],[0,1],'Base')
  key=str(i)+side
  record('F',key,width,height,0,int(not display))
  cur+=pn+objects(i,ref,side,key,calibrated(key,a,b),(x,0),moves)
 return cur

def panelset():
 global u
 W,H=d.width,d.height
 if d.mode=='screen':
  l,s,r=d.panels[0]
  source=increment if kind==26 else catalog
  mid=panel(d.sw,d.sh,0,color(source[str(s)]['bg']))
  X=(W+d.sw)/2
  bg=color(source[str(l or r)]['bg'])
  left=panel(W,H,-X,bg);right=panel(W,H,X,bg)
  w,h,sw,sh=screenaxes(mid,left,right,[(v[0],v[-1]) for v in d.panels])
 elif d.mode in ('floor','split'):
  mid=[mask(W,H)] if wipe else []
  w,h=pair(mid,W,H,minw=750 if d.mode=='floor' else 200)
  if d.mode=='floor':
   node=bl.nodes[h];node[node.index((141,80))]=(141,1250)
 else:
  mid=panel(W,H,0,color(catalog[str(d.panels[0])]['bg']))
  w,h=pair(mid,W,H,minw=510 if d.mode=='gate' else 100)
 u=bl.param('图文微调图长',(0,0),(100,0),grip=False,mn=1,mx=100)
 states={}
 for i,(name,panels) in enumerate(zip(d.states,d.panels),1):
  cur=mid.copy();key=str(i)
  if d.mode=='floor':cur+=floorstate(i,w,h)
  elif d.mode=='screen':
   if len(panels)==5:
    states[f'{i:02} '+name]=twin(i,panels,w,h,sw,sh)
    continue
   l,s,r=panels
   if kind==21 and i>6:
    cur=panel(d.sw,d.sh,0,color(catalog[str(s)]['bg']))
    stretch(sw,[cur],[1,2]);stretch(sw,[cur],[0,3],'Base')
    stretch(sh,[cur],[2,3]);stretch(sh,[cur],[0,1],'Base')
   record('F',key+'s',d.sw,d.sh,0,0)
   cur+=objects(i,s,'S',key+'s',calibrated(key+'s',sw,sh))
   record('F',key,W,H,0,1);t=calibrated(key,w,h)
   for side,ref,sgn in [('L',l,-1),('R',r,1)]:
    if not ref:continue
    cur+=left if sgn<0 else right
    ang=math.pi if sgn<0 else 0
    cur+=objects(i,ref,side,key,t,(X*sgn,0),[(w,.5,ang),(sw,1,ang)])
  elif d.mode=='split' and len(panels)==1:
   pn=panel(W,H,0,color(catalog[str(panels[0])]['bg']),False)
   stretch(w,[pn],[1,2]);stretch(w,[pn],[0,3],'Base')
   stretch(h,[pn],[2,3]);stretch(h,[pn],[0,1],'Base')
   record('F',key,W,H,0,0)
   cur+=pn+objects(i,panels[0],'M',key,calibrated(key,w,h))
  elif d.mode=='split':
   for side,ref,sgn in [('L',panels[0],-1),('R',panels[1],1)]:
    x=sgn*W/4
    pn=panel(W/2,H,x,color(catalog[str(ref)]['bg']),False)
    stretch(w,[pn],[0,3] if sgn<0 else [1,2],'Base' if sgn<0 else 'End')
    stretch(h,[pn],[2,3]);stretch(h,[pn],[0,1],'Base')
    cur+=pn
    part=key+side
    t=calibrated(part,w,h)
    record('F',part,W/2,H,0,1)
    cur+=objects(i,ref,side,part,t,(x,0),[(w,.5,math.pi if sgn<0 else 0)])
  else:
   sides=d.mode=='gate' and (kind in (1,4) and i<4 or i<3)
   t=calibrated(key,w,h,sides)
   record('F',key,W,H,0,0)
   cur+=objects(i,panels,'M',key,t)
   if sides:
    for side,ang in [('L',math.pi),('R',0)]:
     cur+=objects(i,panels,side,key,t,moves=[(w,1,ang)],region=side)
  states[f'{i:02} '+name]=cur
 finish(states,sw if d.sw else w,sh if d.sw else h)

def artblock(ref,parts,role):
 # One INSERT per picture. Keep overlapping parts in PDF paint order.
 name=('XYD_RAIL_GUIDE_'+str(ref) if ref==4552 else 'XYD_RAIL_ART2_'+str(ref))+role+('_C' if tint else '_L')
 child=pr.d.blocks.new(name);child.block_record.dxf.explode=0
 # In the steam warning the CDR overpaints solid black with a smaller
 # yellow triangle. Cut that area out when there is no background ink.
 cutout={4585:4586,4636:4637,4644:4645}
 # Keep the frame on top. Intersect the red stripe with its inner edge
 # so regenerating or sorting the hatches cannot paint over the frame.
 frame={1536:1557,1576:1597,1605:1626}.get(ref)
 if frame:
  from shapely.geometry import Polygon
  border=next(p for j,c,p in parts if j==frame)
  inner=Polygon(border[0][1])
  parts=sorted(parts,key=lambda z:2 if z[0]==frame else 1 if safety(z[1]) else 0)
 for j,c,loops in parts:
  if frame and safety(c):
   cut=Polygon(loops[0][0]).intersection(inner)
   assert cut.geom_type=='Polygon' and cut.area>1000
   loops=[[[*list(cut.exterior.coords)[:-1]]]]
  if not tint:
   if j in cutout.values():continue
   if j in cutout:
    inner=next(p for idx,_,p in parts if idx==cutout[j])
    assert len(loops)==len(inner)==len(loops[0])==len(inner[0])==1
    loops=[[loops[0][0],inner[0][0]]]
  outline=not tint and (j in (1362,1363,1364,1365,1366,1367,1368,1369,3147,3156,4674,3024)
   or 2958<=j<=2967 or j in (3025,3026,3057,3058,4552,4553)
   or c in (0xfff100,0xfbef09) or (ref==1827 and c==0xffffff and j in (1842,1854,1890,1898,1908,1914,1920,1927,1933)))
  if ref==3207 and c==0xfff100:continue
  if j==3024:outline=True
  for rings in loops:
   if outline:
    for pts in rings:
     e=child.add_lwpolyline(pts,close=True,dxfattribs={'color':0})
     if safety(c):e.rgb=color(c)
    continue
   e=child.add_hatch(color=0);e.set_solid_fill(color=0,style=0)
   if tint or safety(c):e.rgb=color(c)
   for n,ring in enumerate(rings):e.paths.add_polyline_path(ring,is_closed=True,flags=1 if not n else 0)
 e=bl.b.add_blockref(name,(0,0),dxfattribs={'color':0})
 inserts[e.dxf.handle]='P'+str(ref)+role
 return e

def rounded(w,h,c):
 # Stretch two tangency points per corner. Radius is substituted before DXFIN.
 W,H=d.width/2,d.height/2
 r=16.123456
 pts=[(-W+r,-H),(W-r,-H),(W,-H+r),(W,H-r),(W-r,H),(-W+r,H),(-W,H-r),(-W,-H+r)]
 frame=bl.b.add_lwpolyline([(x,y,math.sqrt(2)-1 if n%2 else 0) for n,(x,y) in enumerate(pts)],'xyb',close=True,dxfattribs={'color':0})
 els=[frame]
 for par,hi,lo in [(w,[1,2,3,4],[0,5,6,7]),(h,[3,4,5,6],[0,1,2,7])]:
  bl.stretch(par,[(frame,hi)]);bl.stretch(par,[(frame,lo)],point='Base')
 if tint:
  def solid(q):
   e=bl.b.add_solid(q);e.rgb=color(c);els.append(e);return e
  mid=solid([(-W+r,-H),(W-r,-H),(-W+r,H),(W-r,H)])
  stretch(w,[[mid]],[1,2]);stretch(w,[[mid]],[0,3],'Base')
  stretch(h,[[mid]],[2,3]);stretch(h,[[mid]],[0,1],'Base')
  for sx in (-1,1):
   X=sx*W;U=sx*(W-r)
   side=solid([(X,-H+r),(U,-H+r),(X,H-r),(U,H-r)])
   stretch(h,[[side]],[2,3]);stretch(h,[[side]],[0,1],'Base')
   bl.move(w,[side],point='End' if sx>0 else 'Base')
   for sy in (-1,1):
    Y=sy*H;V=sy*(H-r)
    corner=bl.b.add_hatch();corner.set_solid_fill(color=0);corner.rgb=color(c)
    corner.paths.add_polyline_path([(U,V,0),(X,V,(math.sqrt(2)-1)*sx*sy),(U,Y,0)],is_closed=True)
    els.append(corner)
    bl.move(w,[corner],point='End' if sx>0 else 'Base')
    bl.move(h,[corner],point='End' if sy>0 else 'Base')
 return els

def plates():
 global u
 W,H=d.width,d.height
 mid=[mask(W,H)] if wipe else []
 w,h=pair(mid,W,H,minw=20)
 if d.mode=='fixed':
  for axis in (w,h):
   n=bl.nodes[axis];n[n.index((96,1))]=(96,3)
   n[next(k for k,v in enumerate(n) if v[0]==141)]=(141,W if axis==w else H)
   n[n.index((142,0))]=(142,W if axis==w else H)
 if d.mode=='post':
  pole=[box(bl.b,100,580,0,-890)]
  if tint:
   for j in range(10):
    x=-50+j*10
    strip=bl.b.add_solid([(x,-1180),(x+10,-1180),(x,-600),(x+10,-600)])
    strip.rgb=(int(251-abs(j-4.5)*13),)*3;pole.append(strip)
  bl.move(h,pole,point='Base');mid+=pole
 u=bl.param('图文微调图长',(0,0),(100,0),grip=False,mn=1,mx=100)
 states={};frames={};trains=[]
 for i,(title,ref) in enumerate(zip(d.states,d.panels),1):
  src=increment[str(ref)];key=str(i);group=f'{i:02}M'
  bg=src['bg']
  # Reuse identical frame geometry across visibility states.
  framekey=(bg if tint else 0) if bg>=0 else -1
  if framekey not in frames:
   if bg<0:pn=[]
   elif d.mode=='round':pn=rounded(w,h,bg)
   else:
    pn=panel(W,H,0,color(bg),False)
    stretch(w,[pn],[1,2]);stretch(w,[pn],[0,3],'Base')
    stretch(h,[pn],[2,3]);stretch(h,[pn],[0,1],'Base')
   frames[framekey]=pn
  cur=mid+frames[framekey]
  record('F',key,W,H,0,0)
  # Horizontal icon + caption, captions below an icon, or a framed inset.
  align='L' if (kind in (27,28,39,50,52) or d.mode=='round' and src['w']>src['h']
   or ref in (2190,2192,2167,2166,2932,3139,3146)) else 'C'
  record('G',group,key,0,0,0,src['fg'],src['h'],0,src['w'],align)
  els=[]
  layers=collections.defaultdict(list)
  for item in src['parts']:
   j=item[0]
   # F stays fixed. R follows the right edge of a growing caption.
   role='A'
   if (1362<=j<=1369 or j in (2128,3184,3185,3152,3168,3025,3026,3057,3058,4552,4553)
       or kind in (45,48,56)):role='F'
   elif j==2132 or ref==2944:role='R'
   elif j==2131:role='L'
   elif ref in (3025,3057,4552) and j==ref+31:role='D'
   layers[role].append(item)
  for role,parts in layers.items():
   els.append(artblock(ref,parts,role))
   xx,yy=zip(*(pt for _,_,polys in parts for poly in polys for ring in poly for pt in ring))
   record('A','P'+str(ref)+role,min(xx),min(yy),max(xx)-min(xx),max(yy)-min(yy))
  seen=collections.Counter()
  for word,x,y,a,b,*special in sorted(src['words'],key=lambda v:(v[0].isascii(),-v[2])):
   en=word.isascii()
   role='编号' if word.replace(' ','').isdigit() else '英文' if en else '中文'
   seen[role]+=1
   suffix=role+(str(seen[role]) if seen[role]>1 else '')
   tag=f'{i:02}主'+suffix
   idx=len(slots)
   # Do not overwrite a wrapped caption with a different state's entire line.
   link=word+suffix+str(int(en))
   slots.append('|'.join((group,tag,link,word)))
   record('T',idx,x,y,a,b,1,1,*special)
   e=bl.b.add_point((0,0));points[e.dxf.handle]=idx;els.append(e)
   if special:
    att=bl.b.add_point((0,0));points[att.dxf.handle]=1000+idx;cur.append(att)
  if d.mode=='coach':trains+=els
  else:
   t=calibrated(key,w,h)
   for p in (u,t):bl.scale(p,els,(0,0))
  states[f'{i:02} '+title]=cur+els
 if trains:
  for p in (u,calibrated('1',w,h)):bl.scale(p,trains,(0,0))
 finish(states,w,h)

if __name__ == '__main__':
 metadata=[]
 resources[1]='\n'.join(metadata_line(k) for k in range(len(library)))
 for template,d in enumerate(library+legacy):
  modern=template<len(library)
  kind=template if modern else ((22,)+revised)[template-len(library)]
  mode=d.mode+'~'+str(int(kind in unlit))
  if d.mode in plate_modes:mode+='~'+','.join(str(increment[str(j)]['w'])+'x'+str(increment[str(j)]['h']) for j in d.panels)
  if modern:metadata.append('|'.join(map(str,[d.name,mode,d.width,d.height,d.sw,d.sh,*d.states])))
  for variant in range(4):
   tint=variant&1;wipe=variant&2
   build()
  print(kind,d.name,len(d.states),len(slots),flush=True)
  assert len(slots)<=62
 resources[0]='\n'.join(metadata)
 end=max(resources)+1
 offsets=[4*(end+2)];payload=[]
 for i in range(end):
  value=resources.get(i,'').encode('utf8')
  payload.append(value);offsets.append(offsets[-1]+len(value))
 (root/'RailData.bin').write_bytes(struct.pack('<'+str(end+2)+'I',end,*offsets)+b''.join(payload))
 print(sum(len(v.states) for v in library),'states')
