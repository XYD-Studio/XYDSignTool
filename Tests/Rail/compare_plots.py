"""Compare paired, individually plotted AutoCAD windows at the same scale."""
import sys
from pathlib import Path
import fitz
from PIL import Image,ImageChops,ImageStat
from windows import windows

root=Path(sys.argv[1])
def render(folder,n,rect):
 with fitz.open(root/folder/f'{n:03}.pdf') as doc:
  p=doc[0]
  p.remove_rotation()
  assert p.rect==fitz.Rect(0,0,792,612)
  pix=p.get_pixmap(matrix=fitz.Matrix(1.5,1.5),clip=rect)
  return Image.frombytes('RGB',(pix.width,pix.height),pix.samples)
scores=[]
for n,k,j,title,w,h,x,y,height in windows():
 s=min(696/w,584/height)/2
 r=fitz.Rect(396-w*s-3,306-height*s-3,396+w*s+3,306+height*s+3)
 before=render('prints',n,r)
 after=render('curved',n,r)
 delta=ImageStat.Stat(ImageChops.difference(before,after))
 scores.append((sum(delta.mean)/765,n,title))
print('Pairs',len(scores),'mean absolute RGB difference',sum(r[0] for r in scores)/len(scores))
for d,n,title in sorted(scores,reverse=True)[:20]:print(n,title,f'{d:.3%}')
