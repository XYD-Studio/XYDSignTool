// Layout schema is generated from the CDR bounding boxes in Tests/Rail/templates.py.
// Objects in one column (e.g. Chinese and English) share horizontal space. Arrows,
// digits and parentheses in adjacent columns move together when a label changes.
struct Item {
    string id;
    Rect rect{};
    Label* label=nullptr;
    double placed=0;
    double width()const{return label?label->width():rect.w;}
};
struct Layout {
    string name,key;
    double x=0,y=0,edge=0,height=0,width=0,icon=0,spanY=0,midY=0;
    int color=0,side=0;
    vector<Item> items;
    void flow(){
        double bot=1e9,top=-1e9;
        for(auto& item:items){
            auto r=item.rect;
            if(item.label){
                auto& l=*item.label;
                l.place(r,false);
                if(l.value.empty())continue;
                r.y=l.y;r.h=l.ink.height()*l.h;
            }else icon=max(icon,r.h);
            bot=min(bot,r.y);top=max(top,r.y+r.h);
        }
        if(top<=bot)throw runtime_error("请至少保留一行标识内容");
        spanY=top-bot;midY=(bot+top)*.5;
        if(icon==0)icon=spanY;
        sort(items.begin(),items.end(),[](auto& a,auto& b){return a.rect.x<b.rect.x;});
        double prev=0;
        for(size_t i=0;i<items.size();){
            double start=items[i].rect.x,end=start+items[i].rect.w,used=0;
            size_t j=i+1;
            while(j<items.size()&&items[j].rect.x<end-.1){
                end=max(end,items[j].rect.x+items[j].rect.w);++j;
            }
            for(size_t k=i;k<j;++k){
                auto& obj=items[k];
                bool align=obj.label&&obj.rect.w<end-start-.01;
                double shift=align?0:obj.rect.x-start;
                used=max(used,shift+obj.width());
            }
            if(used>0){
                width+=i?start-prev:0;
                for(size_t k=i;k<j;++k){
                    auto& obj=items[k];Rect r=obj.rect;
                    double pad=r.x-start,space=end-start-r.w;
                    if(obj.label&&space>.01){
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
void layoutAll(){
    map<string,Band> bands;
    istringstream stream(resource(15+kind*6));
    string line;
    Layout* current=nullptr;
    while(getline(stream,line)){
        istringstream in(line);in.imbue(locale::classic());
        string type,id;in>>type>>id;
        if(type=="F"){
            auto& p=bands[id];in>>p.w>>p.h>>p.fixed>>p.half;
        }else if(type=="G"){
            string key;in>>key;auto& list=bands.at(key).groups;
            list.emplace_back();current=&list.back();current->name=id;
            in>>current->x>>current->y>>current->edge>>current->color>>current->height>>current->side;
        }else{
            if(!current)throw runtime_error("模板缺少图文组");
            Item item;item.id=id;
            auto& r=item.rect;in>>r.x>>r.y>>r.w>>r.h;
            if(type=="T"){
                in>>r.designW>>r.designH;
                auto& labels=groups.at(current->name).lines;
                int index=stoi(id);
                auto it=find_if(labels.begin(),labels.end(),[index](auto& l){return l.index==index;});
                if(it==labels.end())throw runtime_error("标识文字与图形不匹配");
                item.label=&*it;
            }
            current->items.push_back(item);
        }
        if(!in)throw runtime_error("标识模板字段错误");
    }
    for(auto& entry:bands){
        auto& band=entry.second;
        double norm=1,limit=1,main=0,mark=0,outer=0,inner=0,sidebar=0;
        for(auto& g:band.groups){
            g.flow();
            norm=min(norm,band.h/(g.spanY+.30*g.icon+.18));
            if(g.side){
                sidebar=max(sidebar,g.width);
                outer=max(outer,abs(g.edge));inner=inner?min(inner,abs(g.edge)):abs(g.edge);
            }else{
                main=max(main,g.width);mark=max(mark,g.icon);
                limit=max(limit,g.width+.30*g.icon+2.);
            }
        }
        if(inner>0)limit=max(limit,main+2*(sidebar+.30*mark+2));
        double f=norm*fit(entry.first,band.w,band.h,limit*norm,band.fixed+2*outer,inner,band.half!=0);
        for(auto& g:band.groups){
            double base=g.x-(g.side?(g.edge<0?g.width:0):g.width*.5)*f;
            double y=g.y-g.midY*f;
            if(g.side)y=g.y+(-mark*.5+g.icon*.5-g.midY)*f;
            for(auto& item:g.items){
                double x=base+item.placed*f;
                if(item.label){
                    auto& l=*item.label;
                    placeWord(l,f,x-l.ink.x*l.h*l.wf*f,y+(l.y-l.ink.y*l.h)*f,g.color);
                }else{
                    slots["x"+item.id]=num(x-item.rect.x*f);
                    slots["y"+item.id]=num(y);
                    slots["s"+item.id]=num(f);
                }
            }
        }
    }
}
