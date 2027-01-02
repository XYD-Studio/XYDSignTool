// Layout schema is generated from the CDR bounding boxes in Tests/Rail/templates.py.
// Objects in one column (e.g. Chinese and English) share horizontal space. Arrows,
// digits and parentheses in adjacent columns move together when a label changes.
struct Item {
    string id;
    Rect rect{};
    Label* label=nullptr;
    double placed=0,tx=0,ty=0,advance=0,arrowScale=1,arrowMid=0;
    bool arrow=false;
    char orientation='H';
    double width()const{return label?label->width():advance>0?advance:rect.w;}
};
struct Layout {
    string name,key;
    double x=0,y=0,edge=0,height=0,width=0,icon=0,spanY=0,midY=0;
    int color=0,side=0;
    double sourceWidth=0;
    char align='C';
    vector<Item> items;
    string route;
    void flow(const Ratios& spec){
        // A pictogram may comprise dozens of overlaid fills. Use its full outside box.
        double bottom=1e9,ceiling=-1e9;
        Item *cn=nullptr,*en=nullptr,*number=nullptr,*letter=nullptr;
        for(auto& v:items){
            if(!v.label){
                if(!v.arrow){bottom=min(bottom,v.rect.y);ceiling=max(ceiling,v.rect.y+v.rect.h);}
            }else if(v.label->number())number=&v;
            else if(v.label->tag.find("字母")!=string::npos)letter=&v;
            else if(v.label->tag.find("括号")==string::npos)(v.label->en?en:cn)=&v;
        }
        double a=ceiling-bottom,mid=(bottom+ceiling)*.5;
        // On number-only guides the source digit is the reference, even if later cleared.
        if(a<=0&&number){
            a=number->rect.h/.9;mid=number->rect.y+number->rect.h*.5;
            if(cn&&en&&max(cn->rect.y+cn->rect.h,en->rect.y+en->rect.h)<=number->rect.y)a=0;
        }
        // Preserve stacked layouts (e.g. the second rest-room states). An arrow-only
        // guide uses the same nominal 70% row height as the adjacent pictogram guides.
        bool hasArrow=any_of(items.begin(),items.end(),[](const auto& v){return v.arrow;});
        if(a<=0&&hasArrow){a=height*.7;mid=height*.5;}
        if(cn&&en&&(ceiling<=min(cn->rect.y,en->rect.y)||bottom>=max(cn->rect.y+cn->rect.h,en->rect.y+en->rect.h))&&ceiling>bottom)a=0;
        bool standard=a>0&&cn&&en;
        if(standard&&hasArrow)for(auto& v:items)if(v.arrow){
            v.advance=a;v.arrowMid=mid;
            v.arrowScale*=.8*a;
        }
        if(a>0)icon=a;

        // Some check-in templates expose the suffix as a separate attribute.
        // Read the actual digit first, independent of field and column order.
        if(number){
            auto& n=*number->label;
            n.place(number->rect,false);
            if(a>0)n.standard(spec,a,mid);
        }
        double bot=1e9,top=-1e9;
        for(auto& item:items){
            auto r=item.rect;
            if(item.label){
                auto& l=*item.label;
                if(&item!=number)l.place(r,false);
                if(l.value.empty())continue;
                if(standard&&(&item==cn||&item==en))l.standard(spec,a,mid);
                if(&item==letter&&number&&!number->label->value.empty()){
                    auto& n=*number->label;
                    l.wf=1;l.h=n.ink.height()*n.h*spec.suffix/l.ink.height();l.y=n.y;
                }
                r.y=l.y;r.h=l.ink.height()*l.h;
                // Descenders draw below the baseline but do not move the row or change the fit.
                if(standard && &item==en){r.y=mid-a*spec.pair*.5;r.h=a*spec.en;}
            }else if(item.advance>0){
                r.y=mid-a*.5;r.h=a;
            }else if(a<=0)icon=max(icon,r.h);
            bot=min(bot,r.y);top=max(top,r.y+r.h);
        }
        if(top<=bot)throw runtime_error("请至少保留一行标识内容");
        spanY=top-bot;midY=(bot+top)*.5;
        if(icon==0)icon=spanY;
        sort(items.begin(),items.end(),[](auto& a,auto& b){return a.rect.x<b.rect.x;});
        // Resolve the ink edge after orient() has positioned or hidden components.
        // In legacy numbered layouts arrows are untagged graphics. Keep their
        // explicit number alignment instead of mistaking them for pictograms.
        const bool numbered=any_of(items.begin(),items.end(),[](const Item& item){
            return item.label&&item.label->tag.find("编号")!=string::npos;
        });
        auto picture=[](const Item& item){return !item.label&&!item.arrow;};
        double prev=0;
        for(size_t i=0;i<items.size();){
            double start=items[i].rect.x,end=start+items[i].rect.w,used=0;
            size_t j=i+1;
            while(j<items.size()&&items[j].rect.x<end-.1){
                end=max(end,items[j].rect.x+items[j].rect.w);++j;
            }
            bool captions=(i>0||j<items.size())&&j-i>1;
            for(size_t k=i;k<j;++k){
                auto& obj=items[k];
                if(!obj.label)captions=false;
                bool inColumn=obj.label&&obj.rect.w<end-start-.01;
                double shift=inColumn?0:obj.rect.x-start;
                used=max(used,shift+obj.width());
            }
            bool right=align=='R';
            if(captions&&(!numbered||!route.empty())){
                bool before=any_of(items.begin(),items.begin()+i,picture);
                bool after=any_of(items.begin()+j,items.end(),picture);
                if(before!=after)right=after;
                else if(!numbered&&!before)right=j<items.size()&&items[j].arrow;
            }
            if(used>0){
                width+=i?start-prev:0;
                for(size_t k=i;k<j;++k){
                    auto& obj=items[k];Rect r=obj.rect;
                    double pad=r.x-start,space=end-start-r.w;
                    if(captions)pad=right?used-obj.width():0;
                    else if(obj.label&&space>.01){
                        if(abs(pad-space*.5)<3)pad=(used-obj.width())*.5;
                        else if(abs(space-pad)<4)pad=used-obj.width();
                        else pad=min(pad,used-obj.width());
                    }
                    obj.placed=width+pad;
                }
                width+=used;
            }
            prev=end;i=j;
        }
    }
};
struct Band {double w=0,h=0,fixed=0;int half=0;vector<Layout> groups;};
// Preserve the placement of layered safety artwork, frames, and vertical signs.
// Each editable line has its own CDR ink box. Special layouts retain the original
// attribute for editing and use the same glyph geometry before and after outlining.
// Rotate the original artwork about its local centre. Translation is applied
// before the native scale actions so the pivot also survives grip edits.
void turn(Item& item,double cx,double cy,int steps){
    double rad=steps*acos(-1.)/4;
    slots["angle"+item.id]=num(steps*45.);
    item.tx+=cx-cos(rad)*cx+sin(rad)*cy;
    item.ty+=cy-sin(rad)*cx-cos(rad)*cy;
}
void plate(Band& band,Layout& g,const string& key){
    double width=g.sourceWidth,height=g.height;
    double scale=band.h/height;
    // Calibrate the nominal glyph size once from the source caption. A longer
    // replacement grows the column, then the same transform is applied to the
    // icon, Chinese and English. Keep decorative surrounds at panel scale.
    double left=width,extra=0,taller=0;
    double aHeight=0,aMid=0;
    int captions=0;
    for(auto& it:g.items){
        if(it.label)++captions;
        else if(it.id.back()=='A'||(kind==41&&(it.id.back()=='L'||it.id.back()=='R'))){
            aHeight=it.rect.h;aMid=it.rect.y+aHeight*.5;
        }
    }
    const bool doorSource=kind==30&&abs(spec.cn-.46)<1e-8&&abs(spec.en-.23)<1e-8&&abs(spec.pair-.8)<1e-8;
    const bool horizontal=!doorSource&&captions==2&&aHeight>0&&(g.align=='L'||kind==41);

    for(auto& obj:g.items)if(obj.label){
        auto& l=*obj.label;
        auto& r=obj.rect;
        left=min(left,r.x);
        if(obj.orientation=='W')continue;
        const bool rotated=obj.orientation=='R';
        if(obj.orientation=='V'){
            auto original=wide(l.original).size();
            double len=r.h*wide(l.value).size()/original;
            taller=max(taller,len-r.h);
            r.y+=r.h-len;r.h=len;
        }else{
            auto source=l.original==l.value?l.ink:shape(wide(l.face),wide(l.original));
            double h=rotated?r.w:r.h,w=rotated?r.h:r.w;
            double inkHeight=min(h,w*source.height()/max(.00001,source.width()));
            l.h=inkHeight/max(.00001,l.ink.height());l.wf=1;
            if(horizontal&&!rotated){
                l.standard(spec,aHeight,aMid);
                r.y=l.y;r.h=l.h*l.ink.height();
            }
            if(kind==48){
                // Let short titles use the full header instead of shrinking to the old word.
                l.h=min(l.h,width*.90/l.ink.width());r.x=width*.05;r.w=width*.90;
            }
            if(rotated){
                taller=max(taller,l.width()-r.h);
                r.y+=r.h-l.width();r.h=l.width();
            }else extra=max(extra,l.width()-r.w);
        }
    }
    bool aligned=!doorSource&&(g.align=='L'||(kind==41&&key=="1"));
    if(aligned){
        double base=0,actual=0;
        for(auto& item:g.items)if(item.label){
            base=max(base,item.rect.x+item.rect.w-left);
            actual=max(actual,item.label->width());
        }
        extra=max(0.,actual-base);
    }
    double firstGrowth=0;
    if(kind==43&&key=="1"){
        extra=0;
        for(auto& item:g.items)if(item.label){
            double growth=max(0.,item.label->width()-item.rect.w);
            if(!item.label->en)firstGrowth=growth;
            extra+=growth;
        }
    }
    if(kind==30||kind==50){
        // A centred caption from the source can begin inside the icon if
        // moved to a shared left edge (door plates and platform gap sign).
        for(auto& item:g.items)if(aligned&&!item.label&&item.id.back()=='A'){
            left=max(left,item.rect.x+item.rect.w+.15*item.rect.h);
            for(auto& line:g.items)if(line.label)
                extra=max(extra,left+line.label->width()+.08*item.rect.h-width);
        }
    }
    // Centre the ink, not the two source rectangles. Preserve clear space
    // on BOTH sides even if the original caption sat near the edge.
    double shiftX=0;
    if(aligned){
        double start=width,end=0,margin=0;
        for(auto& item:g.items){
            if(item.label)end=max(end,left+item.label->width());
            else if(item.id.back()=='A'){
                start=min(start,item.rect.x);
                margin=max(margin,.15*item.rect.h);
            }
        }
        if(start<width){
            extra=max(extra,end-start+2*margin-width);
            shiftX=(width-start-end+extra)*.5;
        }
    }
    double f=scale*fit(key,band.w,band.h,width*scale);
    const double shrink=min(width/(width+extra),height/(height+taller));
    const double content=f*shrink*(inset<0?1.:1.3/(1+2*inset));
    double cy=height*.5;
    if(kind==27)cy=2250;
    // The notice title belongs to the header, not the centre of the whole board.
    if(kind==48)for(const auto& obj:g.items)if(obj.label){cy=obj.rect.y+obj.rect.h*.5;break;}
    if(kind==50)cy=160;
    if(kind==49)cy=627;
    double originY=cy*(f-content)+taller*content*.5;
    double originX=aligned?shiftX-extra*.5:0;
    if(kind==42&&key=="1")originX=extra*.5;
    if(kind==56){
        width*=max(1.,wallRatio);
        height*=max(1.,1/wallRatio);
    }
    string verticalRoute=directions.count(g.name)?directions.at(g.name):g.route;
    if(kind==49&&!verticalRoute.empty()&&verticalRoute[0]=='0')originY-=80*content;
    for(auto& obj:g.items){
        auto r=obj.rect;
        if(!obj.label){
            char role=obj.id.back();
            bool fixed=role=='F';
            double k=fixed?f:content;
            double shift=role=='R'?extra*.5:role=='L'?-extra*.5:originX;
            double rise=role=='D'?-taller:0;
            if(kind==49&&role=='D'&&!verticalRoute.empty()){
                if(verticalRoute[0]=='0')slots["ref"+obj.id]="XYD_RAIL_EMPTY";
                else {
                    int step='7'-verticalRoute[0];
                    double cx=r.x+r.w*.5,cy0=r.y+r.h*.5;
                    turn(obj,cx,cy0,step);
                    if(step%4){
                        double reduced=k*.59;
                        shift+=obj.tx*reduced/k+cx*(1-reduced/k);
                        rise+=obj.ty*reduced/k+cy0*(1-reduced/k);
                        slots["x"+obj.id]=num(-width*k*.5+shift*k);
                        slots["y"+obj.id]=num(-height*f*.5+originY+rise*k);
                        slots["s"+obj.id]=num(reduced);continue;
                    }
                    shift+=obj.tx;rise+=obj.ty;
                }
            }
            slots["x"+obj.id]=num(-width*k*.5+(fixed?0:shift*k));
            slots["y"+obj.id]=num(-height*f*.5+(fixed?0:originY+rise*k));
            slots["s"+obj.id]=num(k*width/g.sourceWidth);
            slots["v"+obj.id]=num(k*height/g.height);
            continue;
        }
        auto& l=*obj.label;
        bool composed=obj.orientation!='H';
        int color=g.color;
        if(obj.orientation=='W'){
            r.x=0;r.w=width;r.y=.1875*height;r.h=.625*height;
            if(wallColor>=0){
                int c=wallColor;
                color=((c>>16)*299+((c>>8)&255)*587+(c&255)*114>145000)?0x231916:0xffffff;
            }
        }
        if(composed){
            auto n=to_string(l.index);
            // The editable source of a vertical or spaced label is a hidden
            // attribute. Remove it completely in a converted delivery drawing.
            string field=to_string(1000+l.index);
            bool frozen=(mask&(1LL<<l.index))!=0;
            slots["type"+field]=frozen?"POINT":"ATTDEF";
            slots["word"+field]=frozen?"100\nAcDbPoint\n 10\n0\n 20\n0\n 30\n0\n":
                "100\nAcDbText\n"+xy(0,0)+" 30\n0\n 40\n1\n  1\n"+l.value+
                "\n  7\n铁路标识"+(l.en?"英文":"中文")+"\n100\nAcDbAttributeDefinition\n280\n0\n  3\n"+l.tag+
                "\n  2\n"+l.tag+"\n 70\n9\n280\n1\n";
            Ink line;
            auto add=[&](const Ink& src,double k,double cx,double cy,bool rotate){
                for(auto& path:src.rings){
                    line.rings.emplace_back();
                    for(auto p:path){
                        double x=(p.x-(src.x+src.r)*.5)*k,y=(p.y-(src.y+src.t)*.5)*k;
                        Pt q{cx+(rotate?y:x),cy+(rotate?-x:y)};
                        line.rings.back().push_back(q);line.bound(q);
                    }
                }
            };
            if(obj.orientation=='R'){
                add(l.ink,min(r.h/l.ink.width(),r.w/l.ink.height()),0,0,true);
            }else{
                auto word=wide(l.value);
                bool vertical=obj.orientation=='V';
                double step=vertical?r.h/word.size():r.w/(word.size()+1);
                vector<Ink> letters;
                double k=1e9;
                for(wchar_t ch:word){
                    letters.push_back(shape(wide(l.face),wstring(1,ch)));
                    auto& ink=letters.back();
                    if(!ink.rings.empty())k=min(k,min((vertical?r.w:.9*step)/ink.width(),(vertical?.96*step:r.h)/ink.height()));
                }
                for(size_t i=0;i<letters.size();++i){
                    double offset=(double(i)-.5*(letters.size()-1))*step;
                    add(letters[i],k,vertical?0:offset,vertical?-offset:0,false);
                }
            }
            l.ink=move(line);l.h=1;l.wf=1;
        }
        double x=r.x+r.w*.5-l.width()*.5;
        if(aligned)x=left+originX;
        else if(kind==42&&key=="1")x=r.x-extra*.5;
        else if(kind==43&&key=="1")x=r.x-extra*.5+(l.en?firstGrowth:0.);
        double y=r.y+r.h*.5-.5*(l.ink.y+l.ink.t)*l.h;
        placeWord(l,content,(x-width*.5-l.ink.x*l.h)*content,
            y*content+originY-height*f*.5,color,composed);
    }
}
void orient(Layout& g){
    if(g.route.empty())return;
    auto code=directions.count(g.name)?directions.at(g.name):g.route;
    const auto& src=g.route;
    if(code[3]=='1'||code[3]=='2')g.align=code[3]=='2'?'R':'L';
    if(code==src)return;
    // A group contains at most one independent arrow, a composite pictogram,
    // the bilingual caption and optional platform number. Preserve ink spacing.
    vector<Item*> arrow,icon,text,digits;
    for(auto& item:g.items){
        if(item.arrow)arrow.push_back(&item);
        else if(!item.label)icon.push_back(&item);
        else if(item.label->tag.find("编号")!=string::npos)digits.push_back(&item);
        else text.push_back(&item);
    }
    auto bounds=[](const vector<Item*>& col){
        Rect r={1e8,1e8,-1e8,-1e8};
        for(auto obj:col){
            auto a=obj->rect;
            r.x=min(r.x,a.x);r.y=min(r.y,a.y);
            r.w=max(r.w,a.x+a.w);r.h=max(r.h,a.y+a.h);
        }
        r.w-=r.x;r.h-=r.y;return r;
    };
    if(!arrow.empty()){
        auto& a=*arrow.front();
        if(code[0]=='0')slots["ref"+a.id]="XYD_RAIL_EMPTY";
        else{
            auto& r=a.rect;
            double x=r.x+r.w/2,y=r.y+r.h/2;
            int steps=src[0]-code[0];
            turn(a,x,y,steps);
            double length=max(r.w,r.h);
            if(steps%2)r.w=r.h=length*.79;
            else if(steps%4)swap(r.w,r.h);
            r.x=x-r.w/2;r.y=y-r.h/2;
        }
    }
    if(!icon.empty()&&code[1]!=src[1]){
        auto r=bounds(icon);
        for(auto obj:icon)turn(*obj,r.x+r.w/2,r.y+r.h/2,src[1]-code[1]);
    }
    // Keep the native spacing when only the pictogram changes direction.
    if(code[0]!=src[0]||code[2]!=src[2]||code[3]!=src[3]){
        double next=0;
        auto column=[&](const vector<Item*>& items,double gap){
            if(items.empty())return;
            auto r=bounds(items);
            if(next>0)next+=gap*g.height;
            for(auto obj:items){
                obj->rect.x+=next-r.x;
                if(!obj->label)obj->tx+=next-r.x;
            }
            next+=r.w;
        };
        bool lead=code[3]!='2',show=code[0]!='0';
        if(show&&code[2]=='1')column(arrow,0);
        if(lead)column(icon,.18);
        if(lead||arrow.empty())column(digits,.09);
        column(text,.105);
        if(!lead&&!arrow.empty())column(digits,.09);
        if(!lead)column(icon,.105);
        if(show&&code[2]=='2')column(arrow,.18);
    }
    if(code[0]=='0'){
        for(auto obj:arrow){
            slots["x"+obj->id]=num(g.x);slots["y"+obj->id]=num(g.y);
            slots["s"+obj->id]="1";
        }
        g.items.erase(remove_if(g.items.begin(),g.items.end(),[](const Item& v){return v.arrow;}),g.items.end());
    }
}
void layoutAll(){
    map<string,Band> bands;
    istringstream stream(resource(15+kind*6));
    string line;
    Layout* current=nullptr;
    while(getline(stream,line)){
        istringstream in(line);in.imbue(locale::classic());
        string type,id;in>>type>>id;
        if(type=="O"){
            string route;in>>route;
            for(auto& b:bands)for(auto& g:b.second.groups)if(g.name==id)g.route=route;
        }else if(type=="B"){
            auto& child=slots["ref"+id];
            in>>child;slots["angle"+id]="0";
            // Layout metadata is shared between the four tint/mask resources.
            if(kind==49&&!(tint&1)&&child.size()>=2&&child.substr(child.size()-2)=="_C")child.back()='L';
        }else if(type=="F"){
            auto& p=bands[id];in>>p.w>>p.h>>p.fixed>>p.half;
        }else if(type=="G"){
            string key;in>>key;auto& list=bands.at(key).groups;
            list.emplace_back();current=&list.back();current->name=id;
            in>>current->x>>current->y>>current->edge>>current->color>>current->height>>current->side;
            if(in&&in.rdbuf()->in_avail()>0)in>>current->sourceWidth>>current->align;
        }else{
            if(!current)throw runtime_error("模板缺少图文组");
            Item item;item.id=id;item.arrow=type=="D";
            auto& r=item.rect;in>>r.x>>r.y>>r.w>>r.h;
            if(type=="T"){
                in>>r.designW>>r.designH;
                if(in&&in.rdbuf()->in_avail()>0)in>>item.orientation;
                auto& labels=groups.at(current->name).lines;
                int index=stoi(id);
                auto it=find_if(labels.begin(),labels.end(),[index](auto& l){return l.index==index;});
                if(it==labels.end())throw runtime_error("标识文字与图形不匹配");
                item.label=&*it;
            }
            if(item.arrow)item.arrowScale=1/max(r.w,r.h);
            current->items.push_back(item);
        }
        if(!in)throw runtime_error("标识模板字段错误");
    }
    for(auto& entry:bands){
        auto& band=entry.second;
        if(!band.groups.empty()&&band.groups[0].sourceWidth>0){
            plate(band,band.groups[0],entry.first);continue;
        }
        const double pad=inset<0?.15:inset;
        double norm=inset<0?1:1e9,limit=1,main=0,mark=0,outer=0,inner=0,sidebar=0;
        for(auto& g:band.groups){
            orient(g);
            g.flow(spec);
            norm=min(norm,band.h/(g.spanY+2*pad*g.icon+.18));
            if(g.side){
                sidebar=max(sidebar,g.width);
                outer=max(outer,abs(g.edge));inner=inner?min(inner,abs(g.edge)):abs(g.edge);
            }else{
                main=max(main,g.width);mark=max(mark,g.icon);
                limit=max(limit,g.width+2*pad*g.icon+2.);
            }
        }
        if(inner>0)limit=max(limit,main+2*(sidebar+.30*mark+2));
        double f=norm*fit(entry.first,band.w,band.h,limit*norm,band.fixed+2*outer,inner,band.half!=0);
        for(auto& g:band.groups){
            double base=g.x-(g.side?(g.edge<0?g.width:0):g.width*.5)*f;
            if(inset>=0&&g.side)base+=g.edge-(g.edge<0?-1:1)*pad*g.icon*f;
            double y=g.y-g.midY*f;
            if(g.side)y=g.y+(-mark*.5+g.icon*.5-g.midY)*f;
            for(auto& item:g.items){
                double x=base+item.placed*f;
                if(item.label){
                    auto& l=*item.label;
                    placeWord(l,f,x-l.ink.x*l.h*l.wf*f,y+(l.y-l.ink.y*l.h)*f,g.color);
                }else if(item.advance>0){
                    auto r=item.rect;
                    double k=item.arrowScale;
                    slots["x"+item.id]=num(x+f*(item.advance*.5+k*(item.tx-r.x-r.w*.5)));
                    slots["y"+item.id]=num(y+f*(item.arrowMid+k*(item.ty-r.y-r.h*.5)));
                    slots["s"+item.id]=num(k*f);
                }else{
                    slots["x"+item.id]=num(x+(item.tx-item.rect.x)*f);
                    slots["y"+item.id]=num(y+item.ty*f);
                    slots["s"+item.id]=num(f);
                }
            }
        }
    }
}
