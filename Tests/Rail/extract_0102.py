"""Reproduce the Jan 2 delta from the matching saved CDR and vector PDF export."""
import json, os, sys
from pathlib import Path
import fitz
from fontTools.ttLib import TTFont
from panel_geometry import geometry, rgb
from paths import S

src=Path(sys.argv[1])
pdf=fitz.open(src/'source.pdf')
page=pdf[0]
draw=page.get_drawings()
assert len(draw)==5219 and len(json.loads((src/'cdr.json').read_text('utf8')))==1877
fonts=[TTFont(os.path.expandvars(r'%localappdata%\Microsoft\Windows\Fonts\f017.ttf')),TTFont('C:/Windows/Fonts/arial.ttf')]

# A single CDR Story can contain several font sizes and independent baselines.
def captions(rect,scale):
    for block in page.get_text('dict',clip=rect)['blocks']:
        for line in block.get('lines',[]):
            for text in line['spans']:
                word=text['text'].strip()
                font=fonts[word.isascii()]
                x,y=text['origin']
                advance=0
                boxes=[]
                for char in word:
                    name=font.getBestCmap()[ord(char)]
                    glyph=font['glyf'][name]
                    if glyph.numberOfContours:
                        boxes.append((advance+glyph.xMin,glyph.yMin,advance+glyph.xMax,glyph.yMax))
                    advance+=font['hmtx'][name][0]
                unit=text['size']/font['head'].unitsPerEm
                left=min(b[0] for b in boxes)
                bottom=min(b[1] for b in boxes)
                w=max(b[2] for b in boxes)-left
                h=max(b[3] for b in boxes)-bottom
                yield [word, *[round(v*scale/S,5) for v in [x-rect.x0+unit*left,rect.y1-y+unit*bottom,w*unit,h*unit]],w,h]

result={'catalog':{},'doors':{}}
for ref in [5191,5188,5204,5211]:
    item=draw[ref]
    r=item['rect']
    captions_in_panel=list(captions(r,100))
    art=[]
    for j,layer in enumerate(draw):
        v=layer['rect']
        if j==ref or not layer['fill'] or not r.contains(v):continue
        loops=geometry(layer,r)
        if loops:
            art.append([130000+j,rgb(layer),(v.x0-r.x0)*100/S,(r.y1-v.y1)*100/S,v.width*100/S,v.height*100/S,loops])
    assert len(captions_in_panel)=={5191:2,5188:2,5204:3,5211:4}[ref] and art
    result['catalog'][130000+ref]=dict(w=round(r.width*100/S),h=round(r.height*100/S),bg=rgb(item),words=captions_in_panel,art=art)
for key,ref in [(2190,2172),(2192,2174),(2167,2149),(2166,2148),(2219,2201),(2218,2200),(2217,2199),(2216,2198)]:
    lines=[a[:5] for a in captions(draw[ref]['rect'],10)]
    assert len(lines)==2
    result['doors'][key]=lines
def compact(v):
    if isinstance(v,dict):return {k:compact(x) for k,x in v.items()}
    if isinstance(v,(list,tuple)):return [compact(x) for x in v]
    return round(v,6) if isinstance(v,float) else v
(src/'jan02.json').write_text(json.dumps(compact(result),ensure_ascii=False,separators=(',',':')),encoding='utf8')
