"""Check the direction matrix and optionally compare the exact exported DXF templates."""
import ctypes as ct
from pathlib import Path
import re
import sys
import tempfile
from library import views,routes

def open_lib(path):
 dll=ct.WinDLL(str(Path(path).resolve()))
 w=ct.c_wchar_p
 dll.RailMap.restype=w
 dll.RailBuild.argtypes=[ct.c_int,ct.c_int,ct.c_longlong,w,w,w,w,w]
 dll.RailBuild.restype=w
 return dll

def route_map(k):
 return {f'{i:02}'+part[0]:part[1:] for i,page in enumerate(routes[k],1) for part in page.split()}

def build(lib,k,groups,target,variant=3):
 words=[row.split('|')[-1] for row in lib.RailMap(k).splitlines()]
 payload='\n'.join(words+['16 -1 1']+[a+b for a,b in sorted(groups.items())])+'\n'
 mask=(1<<len(words))-1 if variant==3 else 0
 msg=lib.RailBuild(k,variant,mask,'RailTest','幼圆' if k==49 else '汉仪中黑简','Arial',payload,str(target))
 assert not msg,(k,groups,msg)
 return re.sub(rb'[0-9A-Fa-f]{8}-(?:[0-9A-Fa-f]{4}-){3}[0-9A-Fa-f]{12}',b'{GUID}',target.read_bytes())

with tempfile.TemporaryDirectory() as work:
 target=Path(work)/'test.dxf'
 actual=open_lib(sys.argv[1])
 cases=0
 for k in routes:
  base=route_map(k)
  for key,code in base.items():
   for field,choices in enumerate(('012345678','1357','12','12')):
    if code[field]=='9':continue
    variants=set()
    for v in choices:
     groups=dict(base)
     groups[key]=code[:field]+v+code[field+1:]
     data=build(actual,k,groups,target)
     variants.add(data)
     cases+=1
    if field<2:assert len(variants)==len(choices),(k,key,field,len(variants))
 print('PASS',cases,'independent settings',flush=True)
 if len(sys.argv)>2:
  previous=open_lib(sys.argv[2])
  count=0
  for k in routes:
   for j,title,overrides in views(k):
    groups=route_map(k)
    for code in overrides.split():groups[f'{j+1:02}'+code[0]]=code[1:]
    for variant in [2,3]:
     a=build(actual,k,groups,target,variant)
     b=build(previous,k,groups,target,variant)
     assert a==b,(k,title,variant,len(a),len(b))
     count+=1
  print('PASS',count,'shipped preset templates vs plot build')
