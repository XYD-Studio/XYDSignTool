"""Build the linked atlas from individual DWG To PDF window plots. See windows.py."""
import sys
from pathlib import Path
import fitz
from library import library,unlit,trains
from windows import windows
root=Path(sys.argv[1])
out=fitz.open()
entries=list(windows())
by_kind=[[r for r in entries if r[1]==k] for k in range(len(library))]
sections=[(name,[k for k in range(len(library)) if (k in unlit)==i])
          for i,name in enumerate(('发光标识','不发光标识'))]
sheets=[]
for k,d in enumerate(library):
 group=by_kind[k]
 if d.mode=='coach':
  for caption,n in trains:
   sheets.append((k,group[:n],caption))
   group=group[n:]
  assert not group
 else:
  for start in range(0,len(group),8):
   sheets.append((k,group[start:start+8],''))
assert [r for _,rows,_ in sheets for r in rows]==entries
pages=len(sections)+len(sheets)+1
ink=(.055,.15,.24)
teal=(0,.41,.38)
soft=(.33,.41,.48)
rule=(.81,.85,.87)
toc=[]
links=[]
def label(x,y,content,size=12,c=ink,bold=False):
 p.insert_text((x,y),content,fontsize=size,fontname='title' if bold else 'body',
  fontfile='C:/Windows/Fonts/'+('msyhbd.ttc' if bold else 'msyh.ttc'),color=c)
def link(rect,num):
 links.append((len(out)-1,fitz.Rect(rect),num))
def page(head,minor):
 global p
 p=out.new_page(width=842,height=595)
 toc.append([1,head,len(out)])
 label(36,36,'XYD     /     铁路标识图册',11,teal,True)
 label(741,36,'%02d   /   %02d'%(len(out),pages),11,soft)
 label(36,78,head,23,ink,True)
 label(36,102,minor,11,soft)
 p.draw_line((36,118),(806,118),color=rule)
 p.draw_line((36,550),(806,550),color=rule)
 label(36,573,'Rail1230A     ·     2026.12.30     /     图幅按版面缩放，标注单位为毫米，实际尺寸以 DWG 为准。',10,soft)
 for i,name in enumerate(['发光目录','不发光目录','遮罩对照']):
  x=580+80*i
  label(x,573,name,11,teal,True)
  link((x-4,554,x+69,585),[0,1,pages-1][i])
def place_plot(rect,entry,folder):
 n,k,j,title,w,h,x,y,height=entry
 with fitz.open(root/folder/f'{n:03}.pdf') as doc:
  doc[0].remove_rotation()
  assert doc[0].rect==fitz.Rect(0,0,792,612)
  s=min(696/w,584/height)/2
  clip=fitz.Rect(396-w*s-3,306-height*s-3,396+w*s+3,306+height*s+3)
  p.show_pdf_page(rect,doc,0,clip=clip)
for caption,kinds in sections:
 count=sum(len(by_kind[k]) for k in kinds)
 page(caption+'目录',f'本类 {len(kinds)} 种图块，{count} 个示例。点击名称查看 CAD 打印图，点击页脚切换分类。')
 for i,k in enumerate(kinds):
  rows=(len(kinds)+1)//2
  x=36+i//rows*395
  y=142+i%rows*min(28,390/(rows-1))
  label(x,y,'%02d'%(k+1),11,teal,True)
  label(x+33,y,library[k].name[4:],11.5,ink,True)
  label(x+286,y,'%d 个示例'%len(by_kind[k]),10,soft)
  target=next(j for j,s in enumerate(sheets,2) if s[0]==k)
  label(x+346,y,'%02d'%(target+1),10,teal,True)
  p.draw_line((x,y+8),(x+373,y+8),color=rule,width=.45)
  link((x,y-16,x+373,y+7),target)
for k,items,part in sheets:
 d=library[k]
 first,last=items[0][2]+1,items[-1][2]+1
 detail=sections[int(k in unlit)][0]+'     /     %d 个原生状态     /     %d 个示例'%(len(d.states),len(by_kind[k]))
 if len(items)<len(by_kind[k]):detail+=f'     /     本页 {first} 至 {last}'
 if k==21:detail+='     /     含时钟的组合按整组尺寸标注'
 elif d.sw:detail+='     /     单牌 %d × %d，动态屏 %d × %d'%(d.width,d.height,d.sw,d.sh)
 if d.mode=='post':detail+='     /     立柱另高 580'
 page('%02d   %s'%(k+1,d.name)+('    /    '+part if part else ''),detail)
 cols=4 if part else min(len(items),2)
 if not part and all(r[4]<r[-1] for r in items):cols=min(3,len(items))
 if d.mode=='wall':cols=1
 rows=(len(items)+cols-1)//cols
 for i,(n,_,j,title,w,h,_,_,height) in enumerate(items):
  x=36+i%cols*(780/cols)
  y=130+i//cols*413/rows
  bw=780/cols-10
  bh=413/rows-8
  p.draw_rect((x,y,x+bw,y+bh),color=rule,width=.65)
  label(x+10,y+18,'%02d   %s'%(j+1,title.split(' · ')[-1] if part else title),10,ink,True)
  label(x+bw-(78 if part else 98),y+18,'%d × %d'%(w,h),9.5,soft)
  place_plot(fitz.Rect(x+9,y+24,x+bw-9,y+bh-6),items[i],'prints')
page('底层遮罩开关对照','同一块卫生间标识、同一组红线，均未添加底色。两张图均来自 AutoCAD 实际打印。')
for j,(name,title) in enumerate([('line','开启遮罩（默认）'),('noLineMask','关闭遮罩')]):
 y=148+j*204
 label(36,y,title,13,ink,True)
 with fitz.open(root/('new'+name+'.pdf')) as doc:
  doc[0].remove_rotation()
  p.show_pdf_page(fitz.Rect(51,y+15,790,y+169),doc,0,clip=fitz.Rect(40,235,752,377))
assert len(out)==pages
for origin,rect,num in links:
 out[origin].insert_link({'kind':fitz.LINK_GOTO,'from':rect,'page':num,'to':fitz.Point(0,0)})
out.set_toc(toc)
out.set_metadata({'title':f'铁路标识图册 · {len(library)} 种图块与 {len(entries)} 个示例'})
out.subset_fonts()
out.save(root/'preview.pdf',garbage=4,deflate=True)

# Use the same CAD windows in the shorter review, without external links.
changes={
 19:'原 8 例，现 14 例。常规版与简版各保留一个原生状态，箭头方向和位置可独立调整。',
 20:'原 2 例，现 3 例。新增站台在前的版式，原仅编号状态仍保留。',
 21:'原 3 例，现 12 例。新增带时钟、双屏中置时钟及不带屏的组合。',
 22:'原 3 例，现 5 例。标准双牌、右侧带电梯、左侧带电梯各一个状态，两侧箭头分别设置。',
 59:'新增组合牌。左侧指向出站口，右侧指向站台，可分侧调整。',
 60:'新增 12 例。单牌及两种左右组合共 3 个原生状态，各区方向单独设置。',
 61:'新增独立无障碍电梯标识。'
}
review=[(k,g) for k,g,_ in sheets if k in changes]
out=fitz.open()
toc=[]
for k,items in review:
 p=out.new_page(width=842,height=595)
 head=library[k].name[4:]
 toc.append([1,head,len(out)])
 label(36,36,'XYD     /     铁路标识修订图     /     Rail1230A',11,teal,True)
 label(741,36,'%02d   /   %02d'%(len(out),len(review)),11,soft)
 label(36,78,head,23,ink,True)
 label(36,102,changes[k],11,soft)
 p.draw_line((36,118),(806,118),color=rule)
 cols=1 if len(items)<3 else 2
 rows=(len(items)+cols-1)//cols
 for i,entry in enumerate(items):
  n,_,j,title,w,h,*rest=entry
  x=36+i%cols*(780/cols)
  y=130+i//cols*413/rows
  bw=780/cols-10
  bh=413/rows-8
  p.draw_rect((x,y,x+bw,y+bh),color=rule,width=.65)
  label(x+10,y+18,'%02d   %s'%(j+1,title),10,ink,True)
  label(x+bw-96,y+18,'%d × %d'%(w,h),9.5,soft)
  place_plot(fitz.Rect(x+9,y+24,x+bw-9,y+bh-6),entry,'prints')
 p.draw_line((36,550),(806,550),color=rule)
 label(36,573,'AutoCAD 2024     /     配色版实打印     /     单位 mm     /     图幅按版面缩放',10,soft)
 label(625,573,'全套图册   ·   第 %02d 类'%(k+1),10,teal,True)
out.set_toc(toc)
out.set_metadata({'title':'铁路标识 · 7 类修订与新增示例'})
out.subset_fonts()
out.save(root/'changes.pdf',garbage=4,deflate=True)

# Print proofs for uncoloured safety artwork and text reflow.
if (root/'plain').is_dir():
 out=fitz.open()
 p=out.new_page(width=842,height=690)
 label(36,35,'XYD     /     铁路标识打印对照',11,teal,True)
 label(36,74,'无底色与原稿配色',23,ink,True)
 label(36,98,'两栏均保留底层遮罩。去底后红色警示图形仍为红色，深色填充中的图案和文字依然可辨。',11,soft)
 for x,t in [(36,'图块'),(159,'01     可编辑母版 · 无底色'),(491,'02     可编辑配色版')]:
  label(x,130,t,12,teal,True)
 for i,k in enumerate([24,35,33,38,44]):
  row=by_kind[k][0]
  y=143+102*i
  p.draw_line((36,y),(806,y),color=rule)
  name=library[k].name[4:].removesuffix('标识').split('+')
  for j,t in enumerate(name):label(36,y+44+j*17,t,12,ink,True)
  for x,folder in [(159,'plain'),(491,'prints')]:
   place_plot(fitz.Rect(x,y+7,x+311,y+95),row,folder)
 p.draw_line((36,653),(806,653),color=rule)
 label(36,674,'AutoCAD 2024    /    DWG To PDF    /    各图已按版面缩放',10,soft)
 if (root/'long.pdf').exists():
  p=out.new_page(width=842,height=690)
  label(36,35,'XYD     /     铁路标识打印对照',11,teal,True)
  label(36,74,'文字增加时，图文一起缩小',23,ink,True)
  label(36,98,'同一行的两块牌面尺寸相同。第一行加长中文，第二行加长英文。图标和两行文字按同一比例缩放。',11,soft)
  for x,t in [(64,'原始文字'),(450,'加长文字')]:label(x,135,t,12,teal,True)
  with fitz.open(root/'long.pdf') as doc:
   doc[0].remove_rotation()
   p.show_pdf_page(fitz.Rect(45,138,797,434),doc,0,clip=fitz.Rect(20,158,772,454))
  p.draw_line((36,448),(806,448),color=rule)
  for x,width,k,caption in [(64,203,30,'卫生间门牌    /    Restrooms'),(325,451,50,'小心站台间隙    /    Beware of Gap')]:
   label(x,476,caption,12,teal,True)
   entry=by_kind[k][13 if k==30 else 0]
   place_plot(fitz.Rect(x,490,x+width,637),entry,'prints')
  p.draw_line((36,653),(806,653),color=rule)
  label(36,674,'AutoCAD 2024    /    DWG To PDF    /    各图已按版面缩放',10,soft)
 out.subset_fonts()
 out.save(root/'contrast.pdf',garbage=4,deflate=True)
