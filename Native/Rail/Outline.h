#pragma once
#include <windows.h>
#include <algorithm>
#include <cmath>
#include <stdexcept>
#include <memory>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>

namespace rail {
using namespace std;
struct Pt {
    double x,y;
    Pt operator+(Pt q) const { return {x+q.x,y+q.y}; }
    Pt operator*(double k) const { return {x*k,y*k}; }
};
using Ring = vector<Pt>;
struct Ink {
    vector<Ring> rings;
    double x=1e12,y=1e12,r=-1e12,t=-1e12,advance=0;
    double width() const { return r-x; }
    double height() const { return t-y; }
    void bound(Pt p) {
        x=min(x,p.x);y=min(y,p.y);r=max(r,p.x);t=max(t,p.y);
    }
};
// Flatten a quadratic/cubic with error measured in glyph design units.
inline void curve(Ring& dst,Pt p,Pt a,Pt b,Pt q,int n=0) {
    auto err=[](Pt u,Pt v){return hypot(u.x-v.x,u.y-v.y);};
    if(n>=12 || max(err(a,(p*2+q)*(1./3)),err(b,(q*2+p)*(1./3)))<=1.1) {
        dst.push_back(q);return;
    }
    Pt m=(a+b)*.5, l=(p+a)*.5, h=(q+b)*.5;
    Pt c=(l+m)*.5,d=(m+h)*.5,e=(c+d)*.5;
    curve(dst,p,l,c,e,n+1);
    curve(dst,e,d,h,q,n+1);
}
struct Face {
    HDC dc=CreateCompatibleDC(nullptr);
    HFONT font=nullptr;
    HGDIOBJ prev=nullptr;
    double cap=1;
    MAT2 mat={{0,1},{0,0},{0,0},{0,1}};
    ~Face() {
        if(prev) SelectObject(dc,prev);
        if(font) DeleteObject(font);
        if(dc) DeleteDC(dc);
    }
    void init(const wstring& family,int flags) {
        font=CreateFontW(-2048,0,0,0,(flags&1)?FW_BOLD:FW_NORMAL,flags&2,FALSE,FALSE,
            DEFAULT_CHARSET,OUT_TT_ONLY_PRECIS,CLIP_DEFAULT_PRECIS,ANTIALIASED_QUALITY,0,family.c_str());
        if(!font||!dc) throw runtime_error("字体资源不足");
        prev=SelectObject(dc,font);
        wchar_t name[128]={};
        GetTextFaceW(dc,128,name);
        if(_wcsicmp(name,family.c_str()) && !(family==L"汉仪中黑简"&&!_wcsicmp(name,L"HYZhongHeiJ"))
            && !(family==L"幼圆"&&!_wcsicmp(name,L"YouYuan")))
            throw runtime_error("未找到指定字体，已阻止字体替换");
        GLYPHMETRICS gm={};
        if(GetGlyphOutlineW(dc,'A',GGO_METRICS|GGO_UNHINTED,&gm,0,nullptr,&mat)==GDI_ERROR || gm.gmptGlyphOrigin.y<=0)
            throw runtime_error("无法取得 TrueType 字高");
        cap=gm.gmptGlyphOrigin.y;
    }
    Ink glyph(wchar_t ch) {
        WORD idx=0;
        if(GetGlyphIndicesW(dc,&ch,1,&idx,GGI_MARK_NONEXISTING_GLYPHS)==GDI_ERROR||idx==0xffff)
            throw runtime_error("所选字体缺少字符，未转曲");
        GLYPHMETRICS gm={};
        UINT mode=GGO_NATIVE|GGO_UNHINTED|GGO_GLYPH_INDEX;
        DWORD bytes=GetGlyphOutlineW(dc,idx,mode,&gm,0,nullptr,&mat);
        if(bytes==GDI_ERROR||bytes>16000000) throw runtime_error("无法读取字形");
        Ink result;
        result.advance=gm.gmCellIncX/cap;
        if(!bytes)return result;
        vector<BYTE> buf(bytes);
        if(GetGlyphOutlineW(dc,idx,mode,&gm,bytes,buf.data(),&mat)!=bytes) throw runtime_error("字形读取失败");
        auto point=[](POINTFX p)->Pt{return {p.x.value+p.x.fract/65536.,p.y.value+p.y.fract/65536.};};
        for(size_t off=0;off<bytes;) {
            auto bad=[](){throw runtime_error("字形轮廓格式错误");};
            if(off+sizeof(TTPOLYGONHEADER)>bytes) bad();
            auto h=reinterpret_cast<TTPOLYGONHEADER*>(&buf[off]);
            if(h->cb<sizeof(*h)||off+h->cb>bytes)bad();
            size_t end=off+h->cb;
            Ring ring{point(h->pfxStart)};
            off+=sizeof(*h);
            while(off<end) {
                if(off+sizeof(TTPOLYCURVE)>end)bad();
                auto c=reinterpret_cast<TTPOLYCURVE*>(&buf[off]);
                int count=c->cpfx;
                off+=offsetof(TTPOLYCURVE,apfx)+sizeof(POINTFX)*count;
                if(off>end||count==0)bad();
                auto at=[c,point](int i){return point(c->apfx[i]);};
                if(c->wType==TT_PRIM_LINE)for(int i=0;i<count;i++)ring.push_back(at(i));
                else if(c->wType==TT_PRIM_QSPLINE)for(int i=0;i<count-1;i++) {
                    Pt a=at(i),p=ring.back(),q=i+2==count?at(i+1):(a+at(i+1))*.5;
                    curve(ring,p,(p+a*2)*(1./3),(q+a*2)*(1./3),q);
                } else if(c->wType==TT_PRIM_CSPLINE&&count%3==0)
                    for(int i=0;i<count;i+=3)curve(ring,ring.back(),at(i),at(i+1),at(i+2));
                else bad();
            }
            ring.erase(unique(ring.begin(),ring.end(),[](Pt a,Pt b){return hypot(a.x-b.x,a.y-b.y)<.01;}),ring.end());
            if(hypot(ring.front().x-ring.back().x,ring.front().y-ring.back().y)<.01) ring.pop_back();
            if(ring.size()<3)continue;
            for(Pt& p:ring){p=p*(1/cap);result.bound(p);}
            result.rings.push_back(move(ring));
        }
        return result;
    }
};
inline Ink shape(const wstring& family,const wstring& text,int flags=0) {
    static mutex gate;
    static unordered_map<wstring,shared_ptr<const Ink>> cache;
    Face face;
    Ink line;
    for(wchar_t ch:text) {
        if(ch<32) throw runtime_error("请使用单行可打印文字");
        auto key=family+wchar_t(flags)+ch;
        shared_ptr<const Ink> g;
        {lock_guard<mutex> l(gate);auto i=cache.find(key);if(i!=cache.end())g=i->second;}
        if(!g) {
            if(!face.font)face.init(family,flags);
            g=make_shared<Ink>(face.glyph(ch));
            lock_guard<mutex> l(gate);
            if(cache.size()>=4096) cache.clear();
            cache.emplace(key,g);
        }
        Pt delta{line.advance,0};
        for(auto& ring:g->rings) {
            line.rings.emplace_back();
            for(Pt p:ring)line.rings.back().push_back(p+delta);
        }
        if(!g->rings.empty()) {
            line.bound(Pt{g->x,g->y}+delta);line.bound(Pt{g->r,g->t}+delta);
        }
        line.advance+=g->advance;
    }
    if(line.rings.empty())line.x=line.r=line.t=line.y=0;
    return line;
}
}
