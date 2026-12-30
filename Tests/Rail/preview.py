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
 label(36,573,'铁路标准模板 20261225     /     图幅按版面缩放，标注单位为毫米，实际尺寸以 DWG 为准。',10,soft)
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
 page(caption+'目录',f'本类 {len(kinds)} 种图块，{count} 个状态。点击名称查看 CAD 打印图，点击页脚切换分类。')
 for i,k in enumerate(kinds):
  rows=(len(kinds)+1)//2
  x=36+i//rows*395
  y=142+i%rows*min(28,390/(rows-1))
  label(x,y,'%02d'%(k+1),11,teal,True)
  label(x+33,y,library[k].name[4:],11.5,ink,True)
  label(x+286,y,'%d 个状态'%len(by_kind[k]),10,soft)
  target=next(j for j,s in enumerate(sheets,2) if s[0]==k)
  label(x+346,y,'%02d'%(target+1),10,teal,True)
  p.draw_line((x,y+8),(x+373,y+8),color=rule,width=.45)
  link((x,y-16,x+373,y+7),target)
for k,items,part in sheets:
 d=library[k]
 first,last=items[0][2]+1,items[-1][2]+1
 detail=sections[int(k in unlit)][0]+'     /     共 %d 个状态'%len(d.states)
 if len(items)<len(d.states):detail+=f'     /     本页 {first} 至 {last}'
 if d.sw:detail+='     /     单牌 %d × %d，动态屏 %d × %d'%(d.width,d.height,d.sw,d.sh)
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
out.set_metadata({'title':f'铁路标识图册 · {len(library)} 种图块与 {len(entries)} 个状态'})
out.subset_fonts()
out.save(root/'preview.pdf',garbage=4,deflate=True)

# One-page review with the revised CAD windows at a readable scale.
out=fitz.open()
p=out.new_page(width=1000,height=822)
label(36,34,'XYD    /    铁路标识    /    2026.12.29',11,teal,True)
label(36,76,'站台编号指引与本次修订',25,ink,True)
label(693,74,'AutoCAD 2024   /   配色版实打印   /   单位 mm',11,soft)
p.draw_line((36,95),(964,95),color=rule)
label(36,123,'站台编号指引动静结合',16,ink,True)
label(36,144,'单牌 2250 × 750     /     动态屏 4800 × 750',11,soft)
label(661,123,'站台编号指引',16,ink,True)
label(661,144,'独立牌 2400 × 600',11,soft)
for i,entry in enumerate(by_kind[22]):
 y=166+121*i
 label(36,y+11,('左右分流','左侧直行，右侧向右','左侧向左，右侧直行')[i],11,teal,True)
 place_plot(fitz.Rect(36,y+26,616,y+75),entry,'prints')
for i,entry in enumerate(by_kind[58]):
 y=163+112*i
 label(661,y+12,entry[3],11,teal,True)
 place_plot(fitz.Rect(661,y+22,964,y+101),entry,'prints')
p.draw_line((637,115),(637,746),color=rule)
p.draw_line((36,502),(616,502),color=rule)
label(36,534,'出站引导    /    新增向下',13,ink,True)
place_plot(fitz.Rect(36,545,312,624),by_kind[19][7],'prints')
label(36,655,'小心站台间隙    /    英文更新',13,ink,True)
place_plot(fitz.Rect(36,667,312,759),by_kind[50][0],'prints')
label(338,534,'商务候车指引    /    第三款去掉箭头',13,ink,True)
for i,entry in enumerate(by_kind[49]):
 x=338+i*94
 place_plot(fitz.Rect(x,547,x+87,722),entry,'prints')
 label(x+18,741,('01 向左','02 向右','03 无箭头')[i],10,teal,True)
p.draw_line((36,779),(964,779),color=rule)
label(36,803,'图幅按版面缩放。旧图中的双编号动静结合牌仍按原四种状态显示，新插入时提供上方三种版式。',11,soft)
out.set_metadata({'title':'铁路标识 · 站台编号指引与本次修订'})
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
