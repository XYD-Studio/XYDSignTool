"""Compile the four blank dynamic frames. No artwork or Python needed at runtime."""
import gzip
import re
from types import SimpleNamespace
from pathlib import Path
import templates as t

for v in range(4):
    t.variant, t.template, t.kind, t.modern = v, 0, 3, False
    t.tint, t.wipe = v & 1, v & 2
    w,h = 3478, 986
    t.d = SimpleNamespace(width=w,height=h,sw=0,sh=0,mode='plain',states=['新建'])
    t.pr = t.Project()
    for style, fn, face, flags in [('铁路标识中文','f017.ttf','汉仪中黑简',8326),('铁路标识英文','arial.ttf','Arial',34)]:
        st=t.pr.d.styles.new(style,dxfattribs={'font':fn})
        st.set_xdata('ACAD',[(1000,face),(1071,flags)])
    t.bl=t.Dyn(t.pr,'XYD_RAIL_TEMPLATE')
    t.points,t.inserts,t.hidden,t.slots,t.layout={},{},{},[],[]
    panel=t.panel(w,h,0,(20,74,118))
    a,b=t.pair(panel,w,h,minw=20)
    u=t.bl.param('图文微调图长',(0,0),(100,0),grip=False,mn=1,mx=100)
    for param in (u,t.calibrated('0',a,b)):
        t.bl.scale(param,[])
    t.finish({'01 新建':panel},a,b)
    s=t.resources[10+v]
    for val, token in [(w,'W'), (h,'H'), (w/2,'X'), (h/2,'Y'), (.5-h/w,'clip')]:
        s=re.sub(r'(?m)^(-?)'+re.escape(str(val))+r'(?:\.0)?$',r'\1@'+token+'@',s)
    with Path('../../Rail/Frame'+str(v)+'.gz').open('wb') as f:
        f.write(gzip.compress(s.encode(),mtime=0))
