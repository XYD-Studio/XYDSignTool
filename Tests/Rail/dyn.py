import ezdxf,math,uuid,io,collections,os
from pathlib import Path

def tags(*args):return list(zip(args[::2],args[1::2]))
def pt(i,p):return [(1010+i,p[0]),(1020+i,p[1]),(1030+i,0.)]
def many(i,vs):return [(i,v) for v in vs]
def write(lst):return ''.join(f'{k:3d}\n{v}\n' for k,v in lst)
import json
classes=json.load(open('classes.json'))
class Project:
 def __init__(self):
  self.d=ezdxf.new('R2018',units=4)
  self.d.header['$INSUNITS']=4
  self.d.header['$MEASUREMENT']=1
  self.d.header['$ATTMODE']=1
  self.d.header['$LUNITS']=2
  self.d.header['$LUPREC']=2
  for name in ['AcDbBlockRepETag','AcDbDynamicBlockGUID','AcDbDynamicBlockTrueName']:
   self.d.appids.new(name)
  self.blocks=[]
 def save(self,name):
  extra=[]
  for bl in self.blocks:extra+=bl.finish()
  buf=io.StringIO()
  self.d.write(buf)
  content=buf.getvalue()
  counts=collections.Counter(r[0][1] for r in extra)
  seq=''
  for t,count in counts.items():
   if t=='DICTIONARY' or ('  1\n'+t+'\n') in content:continue
   seq+=write([(k,v if k!=91 else count) for k,v in classes[t]])
  pos=content.index('  0\nENDSEC',content.index('  2\nCLASSES\n'))
  content=content[:pos]+seq+content[pos:]
  pos=content.index('  0\nENDSEC',content.index('  2\nOBJECTS\n'))
  content=content[:pos]+''.join(write(i) for i in extra)+content[pos:]
  for bl in self.blocks:
   key='  0\nBLOCK_RECORD\n  5\n'+bl.btr+'\n'
   assert key in content
   content=content.replace(key,key+write(tags(102,'{ACAD_XDICTIONARY',360,bl.dh,102,'}')))
  Path(name+'.dxf').write_text(content,encoding='utf8')
class Dyn:
 def __init__(self,pr,name):
  self.pr=pr;pr.blocks.append(self)
  d=pr.d
  self.b=d.blocks.new(name);self.name=name
  bt=self.b.block_record; self.btr=bt.dxf.handle
  bt.dxf.explode=0;bt.dxf.scale=1;bt.dxf.units=4
  bt.set_xdata('AcDbDynamicBlockTrueName',[(1000,name)])
  bt.set_xdata('AcDbDynamicBlockGUID',[(1000,'{'+str(uuid.uuid4()).upper()+'}')])
  self.new=d.entitydb.next_handle
  self.dh=self.new();self.gh=self.new();self.nodes={};self.edges=[];self.ids={};self.chains=set();self.pos={}
 def start(self,typ,label=None):
  i=len(self.nodes)+1;h=self.new(); self.ids[i]=h
  a=tags(0,'BLOCK'+typ,5,h,330,self.gh,100,'AcDbEvalExpr',90,i,98,33,99,248)
  if label!=None:a+=tags(100,'AcDbBlockElement',300,label,98,33,99,248,1071,0)
  self.nodes[i]=a
  return i,a
 def edge(self,a,b,n=1):
  self.edges.append((a,b,n))
 def grip(self,i,xy,lin=True):
  g,a=self.start('LINEARGRIP' if lin else 'VISIBILITYGRIP','End Grip' if lin else 'Grip')
  a+=tags(100,'AcDbBlockGrip',91,g+1,92,g+2)+pt(0,xy)+tags(280,int(lin),93,0 if lin else -1,100,'AcDbBlockLinearGrip' if lin else 'AcDbBlockVisibilityGrip')
  if lin:a+=tags(140,xy[0],141,xy[1],142,0.)
  self.edge(g,i,2 if lin else 1)
  for v in ('X','Y'):
   k,u=self.start('GRIPLOCATIONCOMPONENT')
   u+=tags(100,'AcDbBlockGripExpr',91,i,300,('UpdatedEnd' if lin else 'Updated')+v)
   self.edge(i,k)
 def param(self,name,start,end,grip=True,show=True,chain=False,center=False,mn=0,mx=0,desc='',loc=None):
  i,a=self.start('LINEARPARAMETER',name)
  if chain:self.chains.add(i)
  self.pos[i]=(start,end)
  g=i+1 if grip else 0
  a+=tags(100,'AcDbBlockParameter',280,int(show),281,int(chain),100,'AcDbBlock2PtParameter')+pt(0,start)+pt(1,end)+tags(170,4,91,0,91,g,91,0,91,0,171,0,172,0)
  a+=tags(173,1,94,g,303,'UpdatedX',174,1,95,g,304,'UpdatedY') if g else tags(173,0,174,0)
  a+=tags(177,int(center),100,'AcDbBlockLinearParameter',305,name,306,desc,140,-80.,307,'',96,(1 if mn else 0)+(2 if mx else 0),141,mn,142,mx,143,0.,175,0)
  if g:self.grip(i,loc or end)
  return i
 def action(self,p,typ,els,aux=()):
  i,a=self.start(typ.upper()+'ACTION',typ+str(len(self.nodes)))
  hs=[e.dxf.handle for e in els]+[self.ids[v] for v in aux]
  a+=tags(100,'AcDbBlockAction',70,len(aux))+many(91,aux)+[(71,len(hs))]+many(330,hs)+pt(0,(i*10,-100))
  self.edge(p,i,5 if typ=='Scale' else 2)
  for q in aux:
   if q in self.chains:self.edge(i,q)
  return a
 def stretch(self,p,elts=(),mul=1,angle=0,aux=(),point='End'):
  a=self.action(p,'Stretch',[e for e,idx in elts],[k for k,idx in aux])
  x,y=self.pos[p][point=='End']
  if isinstance(x,str):x=0
  a+=tags(100,'AcDbBlockStretchAction',92,p,301,point+'XDelta',93,p,302,point+'YDelta',72,2,1011,x+35,1021,y+35,1011,x-35,1021,y-35,73,len(elts))
  for e,idx in elts:a+=tags(331,e.dxf.handle,74,len(idx))+many(94,idx)
  a+=[(75,len(aux))]
  for k,idx in aux:a+=tags(95,k,76,len(idx))+many(94,idx)
  a+=tags(140,mul,141,angle,280,0)
 def move(self,p,els,mul=1,angle=0,aux=(),point='End'):
  a=self.action(p,'Move',els,aux)
  a+=tags(100,'AcDbBlockMoveAction',92,p,301,point+'XDelta',93,p,302,point+'YDelta',140,mul,141,angle,280,0)
 def scale(self,p,els,base=(0,0),aux=()):
  a=self.action(p,'Scale',els,aux)
  a+=tags(100,'AcDbBlockActionWithBasePt',92,p,93,p,301,'UpdatedBaseX',302,'UpdatedBaseY')+pt(1,base)+[(280,0)]+pt(2,(0,0))+tags(100,'AcDbBlockScaleAction',94,p,95,p,96,p,303,'Scale',304,'XScale',305,'YScale')
 def vis(self,xy,states,prop='标识状态'):
  allh=[e.dxf.handle for e in self.b]
  ids=[self.ids[k] for k,n in self.nodes.items() if n[0][1]!='BLOCKGRIPLOCATIONCOMPONENT']
  i,a=self.start('VISIBILITYPARAMETER',prop)
  a+=tags(100,'AcDbBlockParameter',280,1,281,0,100,'AcDbBlock1PtParameter')+pt(0,xy)+tags(93,i+1,170,0,171,0,100,'AcDbBlockVisibilityParameter',281,1,301,prop,302,'切换标识版式',91,0,93,len(allh))+many(331,allh)+[(92,len(states))]
  for j,(name,els) in enumerate(states.items()):
   hs=[e.dxf.handle for e in els]
   a+=tags(303,name,94,len(hs))+many(332,hs)+[(95,len(ids))]+many(333,ids)
   if j==0:
    for e in self.b:
     if e.dxf.handle not in hs:e.dxf.invisible=1
  self.grip(i,xy,False)
  return i
 def finish(self):
  for n,e in enumerate(self.b):
   e.set_xdata('AcDbBlockRepETag',tags(1070,1,1071,n,1005,e.dxf.handle))
  nh=len(self.nodes);dh=self.dh;gh=self.gh;ph=self.new()
  dic=tags(0,'DICTIONARY',5,dh,330,self.btr,100,'AcDbDictionary',280,1,281,1,3,'ACAD_ENHANCEDBLOCK',360,gh,3,'AcDbDynamicBlockRoundTripPurgePreventer',360,ph)
  head=tags(102,'{ACAD_REACTORS',330,dh,102,'}',330,dh)
  purge=tags(0,'ACDB_DYNAMICBLOCKPURGEPREVENTER_VERSION',5,ph)+head+tags(100,'AcDbDynamicBlockPurgePreventer',70,1)
  g=tags(0,'ACAD_EVALUATION_GRAPH',5,gh)+head+tags(100,'AcDbEvalGraph',96,nh,97,nh)
  incoming=collections.defaultdict(list);outgoing=collections.defaultdict(list)
  for i,(a,b,n) in enumerate(self.edges):
   incoming[b].append(i);outgoing[a].append(i)
  def ends(l):return [l[0],l[-1]] if l else [-1,-1]
  def near(l,k):
   j=l.index(k);return [l[j-1] if j else -1,l[j+1] if j+1<len(l) else -1]
  for i in self.nodes:g+=tags(91,i-1,93,32,95,i,360,self.ids[i])+many(92,ends(incoming[i])+ends(outgoing[i]))
  for i,(a,b,n) in enumerate(self.edges):
   g+=tags(92,i,93,0,94,n,91,a-1,91,b-1)+many(92,near(incoming[b],i)+near(outgoing[a],i)+[-1])
  return [dic,g]+list(self.nodes.values())+[purge]
 def insert(self,at):
  br=self.pr.d.modelspace().add_blockref(self.name,at)
  br.add_auto_attribs({})
  return br
def box(b,w,h,x=0,y=0):
 return b.add_lwpolyline([(x-w/2,y-h/2),(x+w/2,y-h/2),(x+w/2,y+h/2),(x-w/2,y+h/2)],close=True,dxfattribs={'color':0})
