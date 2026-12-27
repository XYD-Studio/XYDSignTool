import math
S=72/25.4
def parts(a,x,y):
 seq=[]
 for item in a['items']:
  ty=item[0]
  if ty=='re':ps=[item[1].bl,item[1].br,item[1].tr,item[1].tl,item[1].bl]
  else:ps=item[1:]
  c=[complex((p.x-x)*100/S,(y-p.y)*100/S) for p in ps]
  if seq and abs(seq[-1]-c[0])>.03:
   yield seq;seq=[]
  if not seq:seq.append(c[0])
  if ty=='c':
   a0,b0,c0,d0=c
   def seg(a,b,c,d):
    if max(abs(a-2*b+c),abs(b-2*c+d))<.17:
     seq.append(d);return
    ab,bc,cd=(a+b)/2,(b+c)/2,(c+d)/2
    e,f=(ab+bc)/2,(bc+cd)/2;g=(e+f)/2
    seg(a,ab,e,g);seg(g,f,cd,d)
   seg(*c)
  else:seq.extend(c[1:])
 if seq:yield seq
def polyarc(coords):
 z=[complex(*v) for v in coords]
 n=len(z);res=[];i=0
 while i<n-1:
  start=z[i];out=i+1;bulge=0
  for j in range(i+3,min(i+80,n)):
   end=z[j];delta=end-start
   if abs(delta)<.1:break
   mid=z[(i+j)//2]
   u=(mid-start)/delta
   if abs(u.imag)<.001:continue
   t=(abs(u)**2-u.real)/2/u.imag
   center=start+delta*(.5+1j*t);radius=abs(center-start)
   if radius>2500:continue
   if abs(t)<.012:break
   if any(abs(abs(p-center)-radius)>.24 for p in z[i+1:j]):continue
   if max(abs(p-q) for p,q in zip(z[i:j],z[i+1:j+1]))**2>radius*4.1:continue
   angles=[math.atan2(v.imag,v.real) for v in [(p-center)/(q-center) for p,q in zip(z[i+1:j+1],z[i:j])]]
   if abs(sum(angles))>math.pi or abs(sum(angles))<.055 or min(angles)*max(angles)<0:continue
   out=j;bulge=math.tan(sum(angles)/4)
  res.append((round(start.real,4),round(start.imag,4),round(bulge,7)))
  i=out
 if len(res)<3:return [(v.real,v.imag,0) for v in z[:-1]]
 return res
