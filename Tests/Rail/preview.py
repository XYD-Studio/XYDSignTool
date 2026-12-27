"""Build the indexed preview from AutoCAD's vector plots of the 4-column sample drawings."""
import sys
from pathlib import Path
import fitz
from library import library

root=Path(sys.argv[1])
out=fitz.open()
def read(name):
 doc=fitz.open(root/('new'+name+'.pdf'))
 doc[0].remove_rotation()
 return doc
color=read('color-view')
ink=(.055,.15,.24)
teal=(0,.41,.38)
soft=(.33,.41,.48)
rule=(.81,.85,.87)
toc=[]
def label(x,y,content,size=12,c=ink,bold=False):
 p.insert_text((x,y),content,fontsize=size,fontname='title' if bold else 'body',
  fontfile='C:/Windows/Fonts/'+('msyhbd.ttc' if bold else 'msyh.ttc'),color=c)
def page(head,minor):
 global p
 p=out.new_page(width=842,height=595)
 toc.append([1,head,len(out)])
 label(36,36,'XYD     /     铁路标识图册',11,teal,True)
 label(741,36,'%02d   /   28'%len(out),11,soft)
 label(36,78,head,23,ink,True)
 label(36,102,minor,11,soft)
 p.draw_line((36,118),(806,118),color=rule)
 p.draw_line((36,550),(806,550),color=rule)
 label(36,573,'铁路标准模板 20261225     /     图册按版面缩放，尺寸以 DWG 为准。',10,soft)
 if len(out)>1:
  label(746,573,'返回目录',11,teal,True)
  p.insert_link({'kind':fitz.LINK_GOTO,'from':fitz.Rect(730,552,806,588),'page':0,'to':fitz.Point(0,0)})
page('铁路标识图块目录','26 种图块   /   74 个状态      点击图块名称查看各状态的 CAD 打印图。最后一页是遮罩开关对照。')
links=[]
for k,d in enumerate(library):
 x=36+k//13*395
 y=144+k%13*32
 label(x,y,'%02d'%(k+1),11,teal,True)
 label(x+35,y,d.name[4:],12,ink,True)
 label(x+307,y,'%d 个状态'%len(d.states),10,soft)
 p.draw_line((x,y+9),(x+373,y+9),color=rule,width=.45)
 links.append((fitz.Rect(x,y-17,x+360,y+8),k+1))
n=0
for k,d in enumerate(library):
 text='单牌 %d × %d mm     /     动态屏 %d × %d mm'%(d.width,d.height,d.sw,d.sh) if d.sw else '图幅以毫米为单位'
 page(d.name,text+'     /     共 %d 个状态'%len(d.states))
 rows=(len(d.states)+1)//2 if len(d.states)>1 else 1
 cols=1 if len(d.states)==1 else 2
 for j,title in enumerate(d.states):
  w,h=d.width,d.height
  a=0
  if k==0 and j>=6 or k==19 and j>=5:w=1500
  if k==12 and j==1:w=1000
  if k==20 and j==1:w=800
  if d.sw:
   if k==2:l,r=j>=2,j<2 or j>3
   else:l,r=bool(d.panels[j][0]),bool(d.panels[j][-1])
   a=(r-l)*w*.5
   w=d.sw+w*(int(l)+int(r))
   h=max(h,d.sh)
  s=.01730
  cx=128.90+(n%4)*178.20+s*a
  cy=20.25+(n//4)*30.277+(11.25 if k==25 else 0)
  crop=fitz.Rect(cx-s*w*.5-.68,cy-s*h*.5-.68,cx+s*w*.5+.68,cy+s*h*.5+.68)
  x=36+j%cols*395;y=130+j//cols*412/rows
  bw=770 if cols==1 else 375
  bh=412/rows-8
  p.draw_rect((x,y,x+bw,y+bh),color=rule,width=.7)
  label(x+11,y+19,'%02d   %s'%(j+1,title),10.8,ink,True)
  label(x+bw-98,y+19,'%d × %d'%(w,h),10,soft)
  p.show_pdf_page(fitz.Rect(x+12,y+26,x+bw-12,y+bh-7),color,0,clip=crop)
  n+=1
assert n==74
page('底层遮罩开关对照','同一块卫生间标识、同一组红线，均未添加底色。两张图均来自 AutoCAD 实际打印。')
for j,(name,title) in enumerate([('line','开启遮罩（默认）'),('noLineMask','关闭遮罩')]):
 y=148+j*204
 label(36,y,title,13,ink,True)
 doc=read(name)
 p.show_pdf_page(fitz.Rect(51,y+15,790,y+169),doc,0,clip=fitz.Rect(40,235,752,377))
p=out[0]
for rect,num in links:
 p.insert_link({'kind':fitz.LINK_GOTO,'from':rect,'page':num,'to':fitz.Point(0,0)})
out.set_toc(toc)
out.set_metadata({'title':'铁路标识图册 · 26 种图块与 74 个状态'})
out.subset_fonts()
out.save(root/'preview.pdf',garbage=4,deflate=True)
