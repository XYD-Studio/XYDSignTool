"""CAD plot windows for the full library, in the order used by Drawing.PlaceLibrary."""
from pathlib import Path
from library import library,plate_modes,views
import json
inc=json.loads(Path(__file__).with_name('increment.json').read_text('utf8'))
def windows():
 n=0
 for k,d in enumerate(library):
  for number,(j,title,route) in enumerate(views(k)):
   w,h=d.width,d.height
   x=n%8*11000;y=-(n//8)*3100
   if d.mode in plate_modes:
    p=inc[str(d.panels[j])]
    w,h=p['w'],p['h']
   if k==0 and j>=6 or k==19 and j==1:w=1500
   if k==12 and j==1:w=1000
   if k==20 and j==1:w=800
   if k==60 and not j:w=2000
   if k==21 and j==5:w=6800
   elif k==21 and j>=6:
    w=800 if j<8 else 1500
    x+=w*.5*(1 if j%2==0 else -1)
    w+=800
   elif d.sw:
    l,r=bool(d.panels[j][0]),bool(d.panels[j][-1])
    x+=(r-l)*w*.5
    w=d.sw+w*(int(l)+int(r));h=max(h,d.sh)
   height=h
   if d.mode=='post':height+=580;y-=290
   yield n,k,number,title,w,h,x,y,height
   n+=1
 assert n==279

def script(first,last,sub='plots'):
 commands=['_.TILEMODE','1','_.OSMODE','0','_.WIPEOUTFRAME','0','_.ZOOM','_E','_.BACKGROUNDPLOT','0']
 for n,k,j,title,w,h,x,y,height in windows():
  if not first<=n<last:continue
  a=w*.53;b=height*.53
  commands+=['_.-PLOT','_Y','','DWG To PDF.pc3','','_M','_L','_N','_W',
    f'{x-a:.4f},{y-b:.4f}',f'{x+a:.4f},{y+b:.4f}','_F','_C','_N','.','_N','_A',f'{sub}/{n:03}.pdf','_N','_Y']
 return '\n'.join(commands+['_.QUIT','_Y'])
