# Each row records one source frame. Screen rows are (left, screen, right).
# Paired travel instructions use a total width, independent of the screen rule.
from collections import namedtuple
Design=namedtuple("Design","name mode width height sw sh states panels")
entry=['左售票处／右出站口','左出站口／右售票处','右售票处','仅进站口']
exit=['左进站口','右进站口','仅出站口 A','仅出站口 B']
combo=['右牌向下','右牌向上','左牌向上','左牌向下','双牌向下','双牌向上']
variants=['横排','上下排']
library=[]
def add(name,mode,w,h,panels,states=None,sw=0,sh=0):
 library.append(Design('XYD-'+name+'标识',mode,w,h,sw,sh,states or ['标准'],panels))
add('卫生间','plain',2300,600,[],['女左男右','男左女右','男左女右＋家庭无障碍','女左男右＋家庭无障碍','女左男右＋轮椅','男左女右＋轮椅','男卫生间','女卫生间'])
add('进站口','gate',8000,1000,[],entry)
add('出站口动静结合','screen',2000,1000,[],combo,4000,1000)
add('出站口','gate',8000,1000,[38,52,60,34],exit)
add('进站口带编号','gate',8000,1000,[438,427,436,437],entry)
add('出站口带编号','gate',8000,1000,[449,460,465,448],exit)
add('出站口带编号动静结合','screen',2500,1000,[(0,825,826),(0,827,852),(856,828,0),(860,829,0),(864,830,868),(872,831,876)],combo,4000,1000)
add('检票口','plain',5000,600,[721])
add('检票口带编号','plain',5000,600,[890])
add('自动售票','plain',4000,600,[78])
for name,width,refs in [('第三卫生间',1000,[163,98]),('无障碍卫生间',1000,[218,217]),('母婴室',1500,[246,899]),('公安值班室',1000,[178,912]),('客运值班室',1000,[168,919])]:
 add(name,'plain',width,600,refs,variants)
add('行李寄存','plain',2300,600,[1205])
add('手机充电区','plain',2300,600,[1202])
add('商务候车','plain',2400,600,[1236])
add('站名','plain',3000,800,[964])
add('出站引导','plain',3000,800,[959,974,989,979,984,994,996,94671],['直行','左转','右转','左下','右下','简版左下','简版右下','向下'])
add('站台编号','plain',1500,800,[1014,1015],['编号及站台','仅编号'])
add('站台编号动静结合','screen',800,800,[(1027,1028,0),(0,1061,1062),(1063,1064,1065)],['左编号','右编号','双编号'],2200,800)
add('站台编号指引动静结合','screen',2250,750,[(1010,1009,1012),(1070,1066,1067),(1075,1073,1074),(1080,1079,1082)],['左右单号','左右双号','左双号直行／右单号','左单号／右双号直行'],4800,750)
# The four-state layout is still used to render existing DWGs with double numbers.
legacy_guide=library.pop()
add('站台编号指引动静结合','screen',2250,750,[(91013,91012,91015),(94656,94655,94658),(94661,94660,94663)],
    ['左向左／右向右','左直行／右向右','左向左／右直行'],4800,750)
add('旅客止步+出站引导','split',9000,1000,[(1119,1120),(1148,1147)],['右侧出站','左侧出站'])
add('旅客止步','plain',2700,600,[1277])
add('落地式站名','floor',3600,2400,[(1298,1299),(1325,)],['带 LED 条屏','无条屏'])
# 2026-12-28: append only. These keys live in a separate namespace from catalog.json.
add('检票口动静结合','screen',800,800,[(1358,1359,1360),(1355,1356,1357),(1349,1350,1351),(1352,1353,1354)],
    ['检票口及编号','检票口及字母编号','仅编号','仅字母编号'],2200,800)
add('信息服务','plate',2950,2400,[1361])
add('综合服务中心','plate',3500,600,[1390])
add('地道墙面站台编号','digits',1010,590,[3912])
unlit_start=len(library)
door=['男','女','第三卫生间','卫生间','无障碍卫生间','哺乳室']
add('卫生间门牌','plate',300,300,[2190,2192,2194,2209,2202,2189,2167,2166,2165,2164,2163,2162,2219,2218,2217,2216],
    ['方形 · '+v for v in door]+['横版 · '+v for v in door]+['图文 · '+v for v in door[2:]])
for name,refs in [('当心滑倒',[2275,2309,2343]),('请勿躺卧',[2409,2422,2425]),('禁止吸烟',[1667,1682,1697]),
 ('请勿乱扔废弃物',[1440,1481,1491]),('请勿翻越栏杆',[1536,1576,1605]),('禁止抛物',[1563,1712,1725]),
 ('非饮用水',[1769,1778,1787]),('当心烫伤',[1386,1388,4642,4591,4613,4651])]:
 labels=['深灰横版','浅灰横版','浅灰竖版']
 add(name,'round',600,200,refs,labels if len(refs)==3 else [v+' '+a for a in ['A','B'] for v in labels])
add('安检台牌','plate',450,130,[2489])
add('乘梯须知','plate',550,300,[2615,2664],['垂直电梯','扶梯'])
add('扶梯','plate',800,300,[2127,2932],['请站稳扶好','禁止停留'])
add('急停按钮','plate',150,30,[2944,4674],['横向指引','向下急停'])
add('小心台阶','plate',1000,100,[2978,2981],['长条','上下排'])
add('取票流程','fixed',2000,400,[1827])
add('玻璃防撞条','plate',1200,120,[2995])
add('无障碍柜台','plate',300,300,[3010,3024],['方形','轮廓'])
add('一米黄线','plate',1000,100,[3126])
add('公告栏','plate',1000,2400,[2966])
add('商务候车指引','plate',660,1200,[3025,3057,4552],['向左','向右','无箭头'])
add('小心站台间隙','plate',1200,400,[3183])
add('黄黑警示条','plate',1200,200,[3207])
add('禁止通行','plate',800,300,[3234])
add('禁止攀爬','plate',550,650,[3267])
add('双面单向出口','plate',4100,600,[3139,3146,3151,3167,3155,3160],['单向出口旅客止步','单向出口','在此区域等待','禁止停留','竖版单向出口','竖版旅客止步'])
add('动车组停车位置','post',400,1200,[3292])
library.append(Design('XYD-站台挡墙警示标语','wall',10000,800,0,0,['黄底警示条','黄底','蓝底'],[3336,3475,3476]))
trains=[('正向16编组',16),('正向17编组',17),('反向16编组',16),('反向17编组',17),('反向短编组',8),('正向短编组',8)]
coaches=[3543,3546,3552,3558,3564,3570,3576,3582,3588,3594,3600,3606,3612,3618,3624,3630,
 4017,4024,4036,4048,4060,4072,4084,4096,4108,4120,4132,4144,4156,4168,4180,4192,4204,
 4011,4005,3999,3993,3987,3981,3975,3969,3963,3957,3951,3945,3939,3933,3920,3926,
 3825,3813,3801,3789,3777,3765,3753,3741,3729,3717,3705,3693,3681,3669,3657,3636,3648,
 3477,3483,3492,3501,3510,3519,3528,3537,3832,3835,3841,3847,3853,3859,3865,3871]
library.append(Design('XYD-车厢位置标','coach',300,200,0,0,
 [f'{group} · {n-i if group.startswith("反") else i+1}车' for group,n in trains for i in range(n)],coaches))
unlit=range(unlit_start,len(library))
# Keep the DWG type IDs stable even when the new item belongs above the divider.
add('站台编号指引','plain',2400,600,[94665,94667,94669,94676,94678],
    ['向左','向上','向下','向右 · 编号在前','向右 · 站台在前'])
plate_modes={'plate','round','coach','fixed','wall','digits','post'}

# Rail1230A. Native visibility states describe structures. A plotted example may
# override directions without adding a visibility state or another text slot.
previous=library.copy()
revised=(1,2,3,4,5,6,19,20,21,22,23,49,58)
legacy=[legacy_guide]+[previous[k] for k in revised]
def revise(k,panels,titles):
 assert len(panels)==len(titles)
 library[k]=library[k]._replace(panels=panels,states=titles)
revise(1,[120021,120001,120013,120017],entry)
revise(2,[(0,120753,120754),(120764,120763,0),(120774,120773,120778)],['右牌','左牌','双牌'])
for k in (3,5):revise(k,library[k].panels[:3],['左进站口','右进站口','仅出站口'])
revise(6,[library[6].panels[i] for i in (0,2,4)],['右牌','左牌','双牌'])
revise(19,[959,124695],['常规版','简版'])
revise(20,[1014,1015,124783],['编号在前','仅编号','站台在前'])
revise(21,library[21].panels+[
 (124725,124726,124729),(124709,124727,124728),(124745,124746,124747,124763,124764),
 (0,124765,124781),(124800,124784,0),(0,124801,124782),(124817,124818,0),
 (0,124834,124850),(124851,124852,0)],library[21].states+[
 '编号＋屏＋时钟','时钟＋屏＋编号','双屏中置时钟','时钟＋编号','编号＋时钟',
 '时钟＋编号站台','编号站台＋时钟','时钟＋站台编号','站台编号＋时钟'])
revise(22,[library[22].panels[0],(124706,124705,124708),(125169,125168,125176)],
 ['标准双牌','右牌带无障碍电梯','左牌带无障碍电梯'])
revise(49,[3025],['竖版'])
revise(58,[94665,94678],['编号在前','站台在前'])
add('出站口+站台号指引','split',3000,600,[(124868,124873)])
add('便捷换乘','split',4000,600,[(124986,),(124906,124891),(124923,124938)],
 ['单牌','左出站／右换乘','左换乘／右出站'])
add('无障碍电梯','plain',1500,400,[125144])
# Append to keep the old state IDs, field positions and DWG type IDs.
revise(13,[178,912,135204],variants+['左图标 · 中文两行'])
revise(14,[168,919,135211],variants+['左图标 · 中英文各两行'])
add('饮用水','plain',1600,600,[135191])
add('补票处','plain',1600,600,[135188])
# Per-group defaults. Clockwise from up (1..8), 0 hides, 9 = no such component.
# Last two digits are arrow edge and icon/number edge (1 left, 2 right).
routes={
 1:['M9591 L1911 R3322','M9591 L7711 R1922','M9591 R1922','M9591'],
 2:['R9591','L9191','L9591 R9591'],
 3:['M9191 L7711','M9191 R3322','M9191'],
 4:['M9591 L1911 R3322','M9591 L7711 R1922','M9591 R1922','M9591'],
 5:['M9191 L7711','M9191 R3322','M9191'],
 6:['R9191','L9191','L9191 R9191'],
 19:['M1111','M7911'],22:['L7911 R3921','L7911 R3921','L7911 R1921'],
 23:['R3322','L7711'],49:['M7999'],58:['M7911','M3922'],
 59:['L5511 R5911'],60:['M7911','L7711 R7911','L7911 R7711']}
# Orders follow the source examples, including right-justified vertical arrows.
def views(k):
 d=library[k]
 if k in (2,6):
  for j,name in enumerate(combo):
   v=1 if name.endswith("向上") else 5
   yield j//2,name,' '.join(f'{s}9{v}91' for s in ('R' if j<2 else 'L' if j<4 else 'LR'))
 elif k in (3,5):
  for j,name in enumerate(exit):yield min(j,2),name,'M9591' if j==3 else ''
 elif k==19:
  for j,code in enumerate(['1111','7711','3322','6711','4322','6911','4922','5511','7911','5911','1911','3922','5922','1922']):
   label=(previous[19].states+['简版左转','简版左置向下','简版左置向上','简版右转','简版右置向下','简版右置向上'])[j]
   yield int(code[1]=='9'),label,'M'+code
 elif k==22:
  for j,r in enumerate(['','L1911','R1921','','']):
   yield max(0,j-2),(previous[22].states+d.states[1:])[j],r
 elif k in (49,58):
  codes=['7999','3999','0999'] if k==49 else ['7911','1911','5911','3921','3922']
  for j,code in enumerate(codes):yield int(j==4),previous[k].states[j],'M'+code
 elif k==60:
  for j,(state,code) in enumerate([(0,'7'),(0,'3'),(1,'77'),(2,'77'),(1,'33'),(2,'33'),(1,'73'),(1,'13'),(1,'71'),(2,'73'),(2,'71'),(2,'13')]):
   title=d.states[state]+' '+''.join({'1':'↑','3':'→','7':'←'}[v] for v in code)
   def route(i,v):
    icon=v if state and i==state-1 else '9'
    edge='2' if v=='3' or i==1 and v=='1' else '1'
    if i==1 and v=='1' and state==2:icon='3'
    return ('M' if not state else 'LR'[i])+v+icon+edge+edge
   yield state,title,' '.join(route(i,v) for i,v in enumerate(code))
 elif k==20:
  for j in (0,2,1):yield j,d.states[j],''
 else:
  for j,name in enumerate(d.states):yield j,name,''
def metadata_line(k):
 oldIndex=1+revised.index(k)+len(library) if k in revised else -1
 states=','.join(previous[k].states) if k in revised else ''
 options=';'.join(routes.get(k,[]))
 samples=';'.join(str(i)+':'+s for i,_,s in views(k))
 return '|'.join([str(oldIndex),states,options,samples])
assert sum(len(list(views(k))) for k in range(len(library)))==279
