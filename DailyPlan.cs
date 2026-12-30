using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

partial class Dock {
    // Optional tab + Codex thread ID. Never execute text or open URLs from a task.
    readonly string planPath=Path.Combine(dir,"daily-plan.txt");
    string[] planLines;
    DateTime planDate;
    bool planCollapsed,smallPlanOpen;
    int planScroll;
    // Keep a row preference, not an absolute window coordinate. Zero follows the list.
    const int PlanFooter=15;
    int planDragY,planStartHeight,planPreview;
    bool resizingPlan;
    int DefaultPlanRows {get{return Math.Max(1,Math.Min(3,planLines==null?0:planLines.Length-1));}}
    int MaxPlanRows {get{
        // Leave room for a workspace heading and a card, or the floating panel margins.
        int reserved=cfg.workCollapsed?24:WorkHead+7+9+6+WorkSection+WorkRow;
        return Math.Max(1,(MapBody.Height-PlanHeader-PlanFooter-reserved)/PlanRow);
    }}
    int PlanBodyHeight {get{
        if(resizingPlan)return Math.Min(planPreview,MaxPlanRows*PlanRow);
        int rows=cfg.planVisibleRows>0?cfg.planVisibleRows:DefaultPlanRows;
        return Math.Min(rows,MaxPlanRows)*PlanRow;
    }}
    int PlanCapacity {get{return PlanBodyHeight/PlanRow;}}
    void ClampPlanScroll(){
        if(planLines!=null)planScroll=Math.Max(0,Math.Min(planScroll,planLines.Length-1-PlanCapacity));
    }
    void MovePlanGrip(int y){
        int height=Math.Max(PlanRow,Math.Min(MaxPlanRows*PlanRow,planStartHeight+y-planDragY));
        if(height==planPreview)return;
        var before=PlanBounds;
        planPreview=height;
        ClampPlanScroll();
        if(cfg.workCollapsed){
            var dirty=Rectangle.Union(before,PlanBounds);dirty.Inflate(6,10);Invalidate(dirty);
        }else Invalidate(WorkBar);
    }
    void EndPlanGrip(){
        resizingPlan=false;
        if(planPreview!=planStartHeight&&planLines!=null&&MapVisible){
            int rows=Math.Min(MaxPlanRows,(planPreview+PlanRow/2)/PlanRow);
            if(rows!=planStartHeight/PlanRow){cfg.planVisibleRows=rows;Changed();}
        }
        ClampPlanScroll();Capture=false;Cursor=Cursors.Default;Invalidate();
    }
    bool PlanGrip(MouseEventArgs e,bool down,Rectangle b){
        if(PlanFolded||e.Y<b.Bottom-PlanFooter+2)return false;
        Cursor=Cursors.SizeNS;
        if(!down){
            const string hint="上下拖动调整清单高度 · 双击恢复默认";
            if(tooltip!=hint){tooltip=hint;tips.SetToolTip(this,hint);}
        }else if(e.Button==MouseButtons.Left){
            tips.Hide(this);workHover=null;
            if(e.Clicks==2){
                cfg.planVisibleRows=0;ClampPlanScroll();Changed();
            }else{
                planDragY=e.Y;planStartHeight=planPreview=PlanBodyHeight;
                resizingPlan=true;Capture=true;Invalidate(b);
            }
        }else if(e.Button==MouseButtons.Right)PlanMenu(e.Location,"");
        return true;
    }
    static int PlanRank(string line){
        int end=line.IndexOf(' '),n;
        return end>1&&line[0]=='P'&&PlanLabel(line).Length>end+1&&
            int.TryParse(line.Substring(1,end-1),NumberStyles.None,CultureInfo.InvariantCulture,out n)?n:-1;
    }
    // The plan and its linked workspace rows share a scale independent of drag order.
    static readonly Color[] planLight={C("F6BCB1"),C("FFDBB9"),C("FFF0D9")};
    static readonly Color[] planDark={C("602F35"),C("664232"),C("665342")};
    static readonly Color[] planBadges={C("983E3C"),C("ECA16A"),C("F7D8A7")};
    static readonly Color planBrown=C("49280F");
    Color PlanFill(int rank,bool hot=false){
        var fill=(night?planDark:planLight)[Math.Min(rank,2)];
        if(rank>2)fill=Blend(fill,night?C("65636A"):Color.White,1.0-1.0/rank);
        return hot?Blend(fill,night?Color.White:planBrown,.07):fill;
    }
    void PriorityBadge(Graphics g,int rank,int x,int y,int w,int h,bool done=false){
        var fill=done?border:planBadges[Math.Min(rank,2)];
        var text=done?dim:rank==0?Color.White:planBrown;
        Box(g,fill,x,y,w,h,6);
        LabelAt(g,"P"+rank,nodeMeta,text,x,y,w,h,true);
    }
    bool SmallPlan {get{return !cfg.workCollapsed&&planLines!=null&&MapBody.Height<PlanHeader+DefaultPlanRows*PlanRow+163;}}
    bool PlanFolded {get{return SmallPlan?!smallPlanOpen:planCollapsed;}}
    const int PlanHeader=40, PlanRow=32;
    static string PlanLabel(string line){
        int tab=line.IndexOf('\t');
        return tab<0?line:line.Substring(0,tab).TrimEnd();
    }
    Entry PlanThread(string line){
        int tab=line.IndexOf('\t');
        Guid id;
        Entry entry;
        if(tab<0||!Guid.TryParseExact(line.Substring(tab+1),"D",out id))return null;
        // Recheck live membership on each use, including after a rename or archive.
        return byId.TryGetValue(id.ToString("D"),out entry)&&!entry.archived&&!entry.header?entry:null;
    }

    string[] ReadPlanFile(out DateTime date){
        date=DateTime.MinValue;
        if(new FileInfo(planPath).Length>4096)return null;
        var lines=File.ReadAllLines(planPath).Select(s=>s.Trim()).Where(s=>s.Length>0).ToArray();
        if(lines.Length==0)return null;

        if(!DateTime.TryParseExact(lines[0],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))return null;
        if(lines.Skip(1).Any(s=>PlanRank(s)<0))return null;
        // LINQ OrderBy is stable for equal priorities.
        lines=lines.Take(1).Concat(lines.Skip(1).OrderBy(PlanRank)).ToArray();
        return lines;
    }

    void ReloadPlan(){
        try{
            if(cfg.orderDay!=null&&!cfg.orderDay.StartsWith(DateTime.Today.ToString("yyyyMMdd")+"-",StringComparison.Ordinal))ResetDay();
            if(!File.Exists(planPath)){
                if(planLines!=null){planSource=planLines=null;planScroll=workScroll=0;planDate=DateTime.MinValue;ApplyDay();}else if(ManualToday&&dayRanks.Count==0)ApplyDay();
                return;
            }
            DateTime date;
            var lines=ReadPlanFile(out date);
            if(lines==null)return;
            if(planSource!=null&&planSource.SequenceEqual(lines))return;
            if(planDate!=date){planCollapsed=false;smallPlanOpen=false;}
            planDate=date;planSource=lines;planScroll=workScroll=0;ApplyDay();
            Invalidate();
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    Rectangle PlanBounds {
        get{
            if(!MapVisible||planLines==null)return Rectangle.Empty;
            var b=MapBody;
            int h=PlanHeader+(PlanFolded?0:PlanBodyHeight+PlanFooter);
            if(!cfg.workCollapsed)return new Rectangle(11,b.Top+WorkHead+7,WorkWidth-21,h);
            return new Rectangle(b.X+13,b.Y+12,Math.Min(PlanFolded?176:266,b.Width-26),h);
        }
    }
    bool ScrollPlan(MouseEventArgs e){
        var b=PlanBounds;
        if(!b.Contains(e.Location))return false;
        if(!PlanFolded&&planLines.Length-1>PlanCapacity){
            planScroll=Math.Max(0,Math.Min(planLines.Length-1-PlanCapacity,planScroll-Math.Sign(e.Delta)));
            tips.Hide(this);Invalidate(b);
        }
        return true;
    }
    Rectangle PlanAdd {get{
        var b=PlanBounds;return new Rectangle(b.Right-60,b.Top+5,28,30);
    }}
    bool PlanMouse(MouseEventArgs e,bool down){
        var b=PlanBounds;
        if(!b.Contains(e.Location))return false;
        if(PlanGrip(e,down,b))return true;
        int row=e.Y-b.Top-PlanHeader;
        int index=row<2||row>=PlanCapacity*PlanRow+2?0:(row-2)/PlanRow+1+planScroll;
        string line=index>0&&index<planLines.Length?planLines[index]:"";
        var thread=PlanThread(line);
        bool add=PlanAdd.Contains(e.Location);
        bool check=line!=""&&!PlanFolded&&DailyCheckBox(b,b.Top+PlanHeader+2+(index-1-planScroll)*PlanRow).Contains(e.Location);
        if(down){
            if(e.Button==MouseButtons.Right){
                tips.Hide(this);PlanMenu(e.Location,line);
            }else if(check&&e.Button==MouseButtons.Left){
                if(e.Clicks==1){checkPress=line;Capture=true;tips.Hide(this);}
            }else if(add&&e.Button==MouseButtons.Left){
                if(e.Clicks==1)BeginInvoke(new Action(()=>EditPlan(null)));
            }else if(row<0&&e.Button==MouseButtons.Left&&e.Clicks==1){
                if(SmallPlan)smallPlanOpen=!smallPlanOpen;else planCollapsed=!planCollapsed;
                tips.Hide(this);Invalidate();
            }else if(index>0&&line!=""&&e.Button==MouseButtons.Left){
                tips.Hide(this);
                BeginTask(e.Location,PlanKey(line),true);
            }
        }else{
            if(mapHover!=null){DirtyCard(mapHover);mapHover=null;}
            string hint=add?"新增今日待办":row<0?(PlanFolded?"展开待办":"收起待办"):PlanLabel(line)+"\n右键编辑待办与关联";
            if(thread!=null)hint+=(WorkRunning(thread)?"\n"+TaskLabel(thread.id):"")+"\n双击打开 · "+thread.name;
            else if(line.IndexOf('\t')>=0)hint+="\n关联会话暂不可用";
            if(check)hint=DailyDone(index)?"撤销完成":"标记完成";
            if(tooltip!=hint){tooltip=hint;tips.SetToolTip(this,hint);}
            Cursor=row<0||check||thread!=null?Cursors.Hand:Cursors.Default;
        }
        return true;
    }
    void PaintPlan(Graphics g){
        var b=PlanBounds;
        if(b.IsEmpty||!g.IsVisible(b.X-4,b.Y-4,b.Width+8,b.Height+12))return;
        int x=b.X,y=b.Y,w=b.Width,h=b.Height;
        Box(g,Color.FromArgb(20,0,0,0),x-1,y+3,w+2,h+1,14);
        Box(g,cardBorder,x,y,w,h,13);
        Box(g,surface,x+1,y+1,w-2,h-2,12);
        Box(g,pale,x+10,y+8,24,24,8);
        using(var p=new Pen(green,1.6f)){
            g.DrawLines(p,new[]{new Point(x+18,y+15),new Point(x+26,y+15),new Point(x+25,y+20),new Point(x+28,y+22),new Point(x+16,y+22),new Point(x+19,y+20),new Point(x+18,y+15)});
            g.DrawLine(p,x+22,y+22,x+22,y+27);
            int d=PlanFolded?-2:2;
            g.DrawLines(p,new[]{new Point(b.Right-24,y+20+d),new Point(b.Right-20,y+20-d),new Point(b.Right-16,y+20+d)});
        }
        LabelAt(g,planDate==DateTime.Today?"今日待办":"待办清单",nodeName,ink,x+42,y,66,PlanHeader);
        int completed=cfg.finishedDaily==null?0:cfg.finishedDaily.Length;
        bool progress=completed>0&&planDate==DateTime.Today;
        if(w>=211)LabelAt(g,progress?completed+"/"+(planLines.Length-1):planDate.ToString("MM/dd",CultureInfo.InvariantCulture),
            nodeMeta,progress?green:dim,b.Right-104,y,39,PlanHeader,true);
        var add=PlanAdd;
        Box(g,pale,add.Left+2,add.Top+3,24,24,8);
        using(var p=new Pen(green,1.7f)){
            g.DrawLine(p,add.Left+8,y+20,add.Left+20,y+20);
            g.DrawLine(p,add.Left+14,y+14,add.Left+14,y+26);
        }
        if(PlanFolded)return;
        ClampPlanScroll();
        Box(g,resizingPlan?green:Blend(dim,surface,.35),x+w/2-20,b.Bottom-9,40,4,2);
        using(var p=new Pen(border))g.DrawLine(p,x+12,y+PlanHeader-1,b.Right-12,y+PlanHeader-1);
        if(planLines.Length==1)LabelAt(g,"暂无待办",normal,dim,x+15,y+PlanHeader,w-30,PlanRow);
        if(planLines.Length-1>PlanCapacity){
            int track=PlanCapacity*PlanRow;
            int thumb=Math.Max(12,track*PlanCapacity/(planLines.Length-1));
            Box(g,cardHover,b.Right-8,y+PlanHeader+2+(track-thumb)*planScroll/(planLines.Length-1-PlanCapacity),3,thumb,1);
        }
        for(int i=1+planScroll;i<planLines.Length&&i<=planScroll+PlanCapacity;i++){
            var s=planLines[i];
            int top=y+PlanHeader+(i-1-planScroll)*PlanRow+2;
            bool done=DailyDone(i);
            int rank=PlanRank(s);
            if(!done)Box(g,PlanFill(rank),x+4,top+2,w-14,PlanRow-4,8);
            PaintDailyCheck(g,x+9,top+8,done);
            var thread=PlanThread(s);
            bool live=thread!=null&&WorkRunning(thread);
            int badge=live?(TaskId(thread.id)==thread.id?51:73):0;
            bool compact=w<212&&live;
            if(!compact)PriorityBadge(g,rank,x+31,top+6,28,20,done);
            int start=compact?31:65;
            int space=w-start-(live?badge+21:thread!=null?38:16);
            if(done){
                using(var strike=new Font(normal,FontStyle.Strikeout))
                    LabelAt(g,PlanText(s),strike,dim,x+start,top,space,PlanRow);
            }else LabelAt(g,PlanText(s),normal,ink,x+start,top,space,PlanRow);
            if(live){
                int left=b.Right-15-badge;
                bool wait=NeedsUser(thread.id);
                Box(g,wait?C("FFCF55"):runBadge,left,top+5,badge,22,10);
                LabelAt(g,TaskLabel(thread.id,true),nodeMeta,wait?C("583800"):runBadgeInk,left,top,badge,PlanRow,true);
            }else if(thread!=null){
                int l=b.Right-31,t=top+9;
                using(var pen=new Pen(done?green:Blend(ink,PlanFill(rank),.24),1.45f)){
                    g.DrawLines(pen,new[]{new Point(l,t),new Point(l+14,t),new Point(l+14,t+10),
                        new Point(l+7,t+10),new Point(l+3,t+14),new Point(l+3,t+10),new Point(l,t+10),new Point(l,t)});
                    g.DrawLine(pen,l+3,t+5,l+11,t+5);
                }
            }
        }
    }
}
