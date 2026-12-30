"""CAD plot windows for the full library, in the order used by Drawing.PlaceLibrary."""
from pathlib import Path
from library import library,plate_modes
import json
inc=json.loads(Path(__file__).with_name('increment.json').read_text('utf8'))
def windows():
 n=0
 for k,d in enumerate(library):
  for j,title in enumerate(d.states):
   w,h=d.width,d.height
   x=n%8*11000;y=-(n//8)*3100
   if d.mode in plate_modes:
    p=inc[str(d.panels[j])]
    w,h=p['w'],p['h']
   if k==0 and j>=6 or k==19 and j in (5,6):w=1500
   if k==12 and j==1:w=1000
   if k==20 and j==1:w=800
   if d.sw:
    if k==2:l,r=j>=2,j<2 or j>3
    else:l,r=bool(d.panels[j][0]),bool(d.panels[j][-1])
    x+=(r-l)*w*.5
    w=d.sw+w*(int(l)+int(r));h=max(h,d.sh)
   height=h
   if d.mode=='post':height+=580;y-=290
   yield n,k,j,title,w,h,x,y,height
   n+=1
 assert n==243

def script(first,last,sub='plots'):
 commands=['_.TILEMODE','1','_.OSMODE','0','_.WIPEOUTFRAME','0','_.ZOOM','_E','_.BACKGROUNDPLOT','0']
 for n,k,j,title,w,h,x,y,height in windows():
  if not first<=n<last:continue
  a=w*.53;b=height*.53
  commands+=['_.-PLOT','_Y','','DWG To PDF.pc3','','_M','_L','_N','_W',
    f'{x-a:.4f},{y-b:.4f}',f'{x+a:.4f},{y+b:.4f}','_F','_C','_N','.','_N','_A',f'{sub}/{n:03}.pdf','_N','_Y']
 return '\n'.join(commands+['_.QUIT','_Y'])
