#include "Outline.h"
#include <objbase.h>
#include <fstream>
#include <sstream>
#include <charconv>
#include <array>
#include <map>
#include <filesystem>

extern "C" IMAGE_DOS_HEADER __ImageBase;
namespace rail {
wstring wide(const string& s) {
    int len=static_cast<int>(s.size());
    wstring w(MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,s.data(),len,nullptr,0),0);
    MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,s.data(),len,w.data(),int(w.size()));
    return w;
}
string utf(const wstring& s) {
    int len=static_cast<int>(s.size());
    string r(WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,s.data(),len,nullptr,0,nullptr,nullptr),0);
    WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,s.data(),len,r.data(),int(r.size()),nullptr,nullptr);
    if(len&&!r.size())throw runtime_error("无效的文字");
    return r;
}
string resource(int id) {
    auto h=reinterpret_cast<HMODULE>(&__ImageBase);
    auto r=FindResourceW(h,MAKEINTRESOURCEW(100),RT_RCDATA);
    if(!r||id<0)throw runtime_error("缺少标识模板");
    auto raw=static_cast<const char*>(LockResource(LoadResource(h,r)));
    auto index=reinterpret_cast<const uint32_t*>(raw);
    if(!raw||unsigned(id)>=index[0]||index[id+2]>SizeofResource(h,r))throw runtime_error("无效的标识模板编号");
    return string(raw+index[id+1],raw+index[id+2]);
}
string num(double d) {
    if(!isfinite(d))throw runtime_error("尺寸无效");
    char b[80];
    auto res=to_chars(b,b+80,d,chars_format::fixed,10);
    if(res.ec!=errc{})throw runtime_error("数值超出范围");
    while(res.ptr[-1]=='0')--res.ptr;
    if(res.ptr[-1]=='.')--res.ptr;
    return string(b,res.ptr);
}
string xy(double x,double y){return " 10\n"+num(x)+"\n 20\n"+num(y)+"\n";}
struct Rect { double x,y,w,h,designW,designH; };
struct Ratios {
    double cn=.46,en=.23,pair=.8,digit=.9,suffix=.75;
};
struct Label {
    string key,tag,value,face,original;
    int index;
    Ink ink;
    bool en,composite;
    bool number()const{return tag.find("编号")!=string::npos;}
    void suffix(double ratio){
        auto s=wide(value);
        if(!number()||s.size()<2||!iswdigit(s[s.size()-2])||
            !((s.back()>=L'A'&&s.back()<=L'Z')||(s.back()>=L'a'&&s.back()<=L'z')))return;
        auto tail=shape(wide(face),s.substr(s.size()-1));
        ink=shape(wide(face),s.substr(0,s.size()-1));
        double k=ink.height()*ratio/tail.height();
        for(auto& ring:tail.rings){
            ink.rings.emplace_back();
            for(auto p:ring){
                Pt q{ink.advance+p.x*k,ink.y+(p.y-tail.y)*k};
                ink.rings.back().push_back(q);ink.bound(q);
            }
        }
        composite=true;
    }
    // Calibrate against the cap of this face even when the actual word contains no A.
    void standard(const Ratios& spec,double a,double mid){
        if(value.empty())return;
        wf=1;
        if(number()){
            h=a*spec.digit/ink.height();y=mid-a*spec.digit*.5;
        }else if(en){
            auto cap=shape(wide(face),L"A");
            h=a*spec.en/cap.height();
            y=mid-a*spec.pair*.5+(ink.y-cap.y)*h;
        }else{
            h=a*spec.cn/ink.height();y=mid+a*(spec.pair*.5-spec.cn);
        }
    }
    double x,y,h,wf;
    double width()const{return h*wf*ink.width();}
    void place(Rect r,bool alignRight,bool center=false) {
        h=r.h*(en?1466:1432)/r.designH;
        wf=r.w*r.designH/(r.h*r.designW);
        y=r.y+(r.h-ink.height()*h)*.5;
        x=center?-width()*.5:alignRight?r.x-width():r.x;
    }
};
struct Group {
    vector<Label> lines;
    double origin=0,left=0,right=0,dx=0;
    double span()const{return right-left;}
    void layout(int kind,int i,char side,const Ratios& spec) {
        if(side=='S') {
            auto& l=lines.front();
            l.place({0,-174.035,1175.46,348.07,5933,1937},false,true);
            left=l.x;right=-left;return;
        }
        Rect c={},e={};
        bool sidebar=kind==1&&side!='M',rt=side=='R';
        if(!kind) {
            left=i<3?-676.35:i<7?-964.4:i==7?-406.01:-486.63;
            c={i<3?-83.23:204.71,-58.59,759.58,251.44,5786,1908};
            e={i<3?-90.99:196.95,-191.95,558.04,86,9661,1490};
            if(i==7) {c={180.89,-58.05,225.12,235.76,1715,1810};e={178.87,-191.95,213.06,86,3691,1490};}
            if(i==8) {c={98.97,-55.18,244.66,244.94,1864,1865};e={90.8,-191.95,395.83,86,6890,1490};}
        } else if(sidebar) {
            bool ticket=rt?i!=1:i==1;
            origin=rt?4000-(ticket?233.29:184.23):-4000+(ticket?224.48:175.42);
            double x=rt?3054.75:-4000+(ticket?936.26:945.24);
            c=ticket?Rect{x,-197.46,529.38,159.71,6038,1939}:Rect{x,-196.99,495.53,159.6,5627,1944};
            e=ticket?Rect{x,-315.64,333.91,79.11,6359,1490}:Rect{x,-314.56,171.82,78.67,3237,1480};
        } else if(kind==1) {
            left=-913.71;c={-108.33,-35.4,1022.06,310.64,5814,1891};
            e={-108.33,-279.99,844.78,158.23,7950,1490};
        } else {
            origin=rt?3000:-3000;left=-869.43;
            c={-62.32,-32.14,931.74,321.93,5627,1944};e={-62.31,-289.82,351.57,160.97,3237,1480};
        }
        auto& a=lines.at(0);auto& b=lines.at(1);
        if(!sidebar)e.x=c.x;
        a.place(c,sidebar&&rt);b.place(e,sidebar&&rt);
        if(kind==0){a.standard(spec,480,0);b.standard(spec,480,0);}
        right=max(a.x+a.width(),b.x+b.width());
        if(sidebar){left=rt?min(a.x,b.x):origin;if(rt)right=origin;}
        else dx=-(left+right)*.5;
    }
};
struct Builder {
    int kind,tint; long long mask;
    map<string,string> directions;
    unordered_map<string,string> slots;
    map<string,Group> groups;
    unordered_map<string,string> glyphs;
    Ratios spec;
    double inset=-1;
    double wallRatio=1;
    int wallColor=-1;
    // Chain linear stretch and distance actions to realize the minimum in vanilla AutoCAD.
    double fit(string key,double w,double h,double limit,double fixed=0,double edge=0,bool half=false) {
        double k=h/limit,d=((w-fixed)*k-h)*.5,r=hypot(d,.003),t=h+d-r;
        slots["d"+key]=num(d);slots["r"+key]=num(r);slots["t"+key]=num(t);slots["k"+key]=num(half?k*.5:k);
        if(edge>0) {
            double a=(t-edge/.05255)*.5,b=hypot(a,.003);
            slots["a"+key]=num(a);slots["b"+key]=num(b);slots["c"+key]=num(t-a-b);
            t-=a+b;
        }
        // First-generation groups use the original drawing's 0.15a fit.
        if((kind==0||resource(15+kind*6).empty())&&inset>=0)t*=1.3/(1+2*inset);
        return t/h;
    }
    void emit(string id,double f) {
        auto& g=groups.at(id);
        bool side=kind==1&&id.back()!='M',screen=id.back()=='S';
        double base=(side?1-f:1)*g.origin+f*g.dx;
        slots["s"+id]=num(f);slots["x"+id]=num(base);slots["y"+id]="0";
        for(auto& l:g.lines) {
            double h=l.h*f,x=(side?base:g.origin+f*g.dx)+f*l.x-l.ink.x*h*l.wf,y=l.y*f-l.ink.y*h;
            placeWord(l,f,x,y,screen?-1:16777215);
        }
    }
    void placeWord(const Label& l,double f,double x,double y,int color,bool composed=false){
            auto n=to_string(l.index);
            bool curve=composed||l.composite||(mask&(1LL<<l.index))!=0;
            string s=color<0?" 62\n1\n":(tint&1)?"420\n"+to_string(color)+"\n":" 62\n0\n";
            double h=l.h*f;
            slots["type"+n]=curve?"INSERT":"ATTDEF";
            slots["child"+n]="XYD_RAIL_INK_"+slots["guid"].substr(1,36)+"_"+n;
            slots["entity"+n]="POINT";
            slots["glyph"+n]="100\nAcDbPoint\n 10\n0\n 20\n0\n 30\n0\n";
            if(curve&&l.value.empty()){
                slots["type"+n]="POINT";
                s+="100\nAcDbPoint\n 10\n0\n 20\n0\n 30\n0\n";
            } else if(!curve) {
                s+="100\nAcDbText\n"+xy(x,y)+" 30\n0\n 40\n"+num(h)+"\n  1\n"+l.value+"\n 41\n"+num(l.wf)+
                   "\n  7\n铁路标识"+(l.en?"英文":"中文")+"\n100\nAcDbAttributeDefinition\n280\n0\n  3\n"+l.tag+
                   "\n  2\n"+l.tag+"\n 70\n8\n280\n1\n";
            } else {
                auto it=glyphs.emplace((composed?n:"")+l.face+":"+num(l.wf)+":"+l.value,slots["child"+n]);
                s+="100\nAcDbBlockReference\n  2\n"+it.first->second+"\n"+xy(x,y)+" 30\n0\n 41\n"+num(h)+"\n 42\n"+num(h)+"\n 43\n"+num(h)+"\n";
                if(it.second) {
                    slots["entity"+n]="HATCH";
                    string body=" 62\n0\n100\nAcDbHatch\n 10\n0\n 20\n0\n 30\n0\n210\n0\n220\n0\n230\n1\n  2\nSOLID\n 70\n1\n 71\n0\n 91\n"+to_string(l.ink.rings.size())+"\n";
                    for(auto& ring:l.ink.rings) {
                        body+=" 92\n2\n 72\n0\n 73\n1\n 93\n"+to_string(ring.size())+"\n";
                        for(auto p:ring)body+=xy(p.x*l.wf,p.y);
                        body+=" 97\n0\n";
                    }
                    slots["glyph"+n]=body+" 75\n0\n 76\n1\n 98\n0\n";
                }
            }
            slots["word"+n]=move(s);
    }
    #include "Flow.inl"
    void state(int i) {
        string key=to_string(i),pre="0"+key;
        for(auto& kv:groups)if(kv.first.substr(0,2)==pre)kv.second.layout(kind,i,kv.first.back(),spec);
        if(!kind) {
            double fn=600/624.15;
            emit(pre+"M",fn*fit(key,2300,600,(groups.at(pre+"M").span()+146)*fn));
        } else if(kind==1) {
            double main=groups.at(pre+"M").span(),edge=0,outer=0,sidebar=0;
            for(auto s:{"L","R"})if(groups.count(pre+s)){
                auto& g=groups.at(pre+s);
                double margin=4000-abs(g.origin);
                edge=edge?min(edge,margin):margin;outer=max(outer,margin);sidebar=max(sidebar,g.span());
            }
            double f=fit(key,8000,1000,main+(edge?2*(sidebar+212):212),2*outer,edge);
            for(auto s:{"L","M","R"})if(groups.count(pre+s))emit(pre+s,f);
        } else {
            double span=0;
            for(auto s:{"L","R"})if(groups.count(pre+s))span=max(span,groups.at(pre+s).span());
            double f=fit(key,2000,1000,span+212,0,0,true);
            for(auto s:{"L","R"})if(groups.count(pre+s))emit(pre+s,f);
            emit(pre+"S",fit(key+"s",4000,1000,groups.at(pre+"S").span()+212));
        }
    }
    void build(LPCWSTR name,LPCWSTR cn,LPCWSTR en,LPCWSTR words,LPCWSTR path) {
        GUID guid;wchar_t id[40]={};
        if(FAILED(CoCreateGuid(&guid)))throw runtime_error("GUID");
        StringFromGUID2(guid,id,40);
        slots["name"]=utf(name);slots["cn"]=utf(cn);slots["en"]=utf(en);slots["guid"]=utf(id);
        istringstream tags(resource(14+kind*6));
        wistringstream values(words);
        string line;int i=0;
        while(getline(tags,line)) {
            istringstream row(line);
            Label l={};string role;
            getline(row,l.key,'|');getline(row,l.tag,'|');getline(row,role,'|');
            getline(row,l.original);l.index=i++;l.en=role.back()=='1';
            wstring w;
            if(!getline(values,w))throw runtime_error("缺少文字");
            wstring face=l.en?en:cn;
            auto split=w.find(L'\t');
            if(split!=wstring::npos){face=w.substr(split+1);w.resize(split);}
            if(w.size()>240||w.find(L"%%")!=wstring::npos||w.find(L'\\')!=wstring::npos)
                throw runtime_error("标识每行限 240 字，不支持 CAD 控制码");
            l.face=utf(face);l.value=utf(w);l.ink=shape(face,w);
            if(l.ink.rings.empty()&&l.tag.find("编号")==string::npos&&l.tag.find("括号")==string::npos) throw runtime_error("标识文字不能为空");
            groups[l.key].lines.push_back(move(l));
        }
        double radius=16;
        wstring options;
        if(getline(values,options)){
            wistringstream fields(options);fields.imbue(locale::classic());
            if(!(fields>>radius>>wallColor>>wallRatio))throw runtime_error("标识附加参数错误");
            fields>>ws;
            if(!fields.eof()&&!(fields>>spec.cn>>spec.en>>spec.pair>>spec.digit>>spec.suffix))
                throw runtime_error("标识比例参数不完整");
            double custom;
            if(fields>>custom)inset=custom;
        }
        for(auto& kv:groups)for(auto& l:kv.second.lines)l.suffix(spec.suffix);
        while(getline(values,options)) {
            if(options.empty())continue;
            auto route=utf(options);
            if(route.size()!=7 || route.find_first_not_of("0123456789",3)!=string::npos)
                throw runtime_error("无效的标识方向");
            directions[route.substr(0,3)]=route.substr(3);
        }
        for(int sign:{-1,1}){
            slots["rw"+to_string(sign)]=num(sign*(300-radius));
            slots["rh"+to_string(sign)]=num(sign*(100-radius));
        }
        for(int c:{0xfff100,0x00a1e9})slots["bg"+to_string(c)]=to_string(wallColor<0?c:wallColor);
        auto src=resource(10+kind*6+tint);
        // The two first-generation hand-calibrated templates remain accessible
        // outside the insert catalog, even when the catalog grows.
        if(resource(15+kind*6).empty()){
            if(kind>2)kind=groups.count("01S")?2:1;
            for(int n=1;n<=(kind==0?8:kind==1?4:6);n++)state(n);
        }else layoutAll();
        ofstream file(filesystem::path(path),ios::out);
        for(size_t p=0;p<src.size();) {
            auto a=src.find('@',p);
            file<<src.substr(p,a-p);
            if(a==string::npos)break;
            if(src[a+1]==' '){file<<'@';p=a+1;continue;}
            auto b=src.find('@',a+1);
            if(b==string::npos)throw runtime_error("模板字段截断");
            file<<slots.at(src.substr(a+1,b-a-1));
            p=b+1;
        }
        file.close();if(!file)throw runtime_error("无法写入临时图形文件");
    }
};
}
using namespace rail;
#define API extern "C" __declspec(dllexport) LPCWSTR WINAPI
static thread_local wstring message;
#define FAIL catch(const exception& e){message=wide(e.what());return message.c_str();}catch(...){return L"轮廓计算失败";}
API RailVariants() {try{message=wide(resource(1));return message.c_str();}FAIL
}
API RailCatalog() {try{message=wide(resource(0));return message.c_str();}FAIL
}
API RailLayout(int kind) {
    try{message=wide(resource(15+kind*6));return message.c_str();}FAIL
}
API RailMap(int kind) {
    try{message=wide(resource(14+kind*6));return message.c_str();}FAIL
}
API RailBuild(int kind,int tint,long long mask,LPCWSTR name,LPCWSTR cn,LPCWSTR en,LPCWSTR words,LPCWSTR path) {
    try{Builder b={kind,tint,mask,{},{},{}};b.build(name,cn,en,words,path);return nullptr;}FAIL
}
typedef void (WINAPI *RingProc)(int,const Pt*);
API RailGlyph(LPCWSTR face,LPCWSTR text,int flags,RingProc proc) {
    try {auto ink=shape(face,text,flags);for(auto& r:ink.rings)proc(int(r.size()),r.data());return nullptr;}FAIL
}
