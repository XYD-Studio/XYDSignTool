import sys,os,itertools
def records(name):
 lines=open(name+'.dxf',encoding='utf8',errors='ignore').read().splitlines()
 rec=[]
 for code,s in zip(lines[::2],lines[1::2]):
  code=int(code)
  if code==0 and rec:yield rec;rec=[]
  rec.append((code,s.strip()))
 if rec:yield rec
def val(r,c,d=''):
 return next((s for i,s in r if i==c),d)
def get(name):
 return {val(r,5):r for r in records(name) if val(r,5)}
def raw(r):return ' '.join(str(i)+':'+s for i,s in r)
if __name__=='__main__':
 d=get(sys.argv[1])
 if len(sys.argv)>2:
  for k in sys.argv[2:]:
   for h,r in d.items():
    if h==k or r[0][1]==k:print(raw(r))
 else:
  for h,r in d.items():
   t=r[0][1]
   if t=='BLOCK_RECORD' and val(r,360):print(h,val(r,2),val(r,360),[v for k,v in d[val(r,360)] if k in (3,360,350)])
   if t.startswith('BLOCK') and t not in ('BLOCK','BLOCK_RECORD','BLOCKREPRESENTATION'): print(h,val(r,330),t,val(r,300),val(r,301),val(r,91))
