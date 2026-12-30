using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

[Flags]
enum WorkFold { None=0, Todos=1, Running=2, Unread=4, Waiting=8 }

partial class Dock {
    // A projection of the existing catalog, independent of the canvas hierarchy and camera.
    const int WorkHead=48, WorkSection=33, WorkRow=61;
    readonly List<Entry> workRows=new List<Entry>();
    readonly Dictionary<string,string> workProjects=new Dictionary<string,string>();
    int workLive,workTodos,workUnread,workScroll,workWait,runningTodos;
    int WorkUnreadStart {get{return workRows.Count-workUnread;}}
    bool WorkHasUnread(Entry t){return unreadThreads.Contains(t.id)||parentsWithUnread.Contains(t.id);}
    bool WorkUnreadOnly(Entry t){
        return !t.header&&!todos.Contains(t.id)&&!planOrder.ContainsKey(t.id)&&!WorkRunning(t)&&WorkHasUnread(t);
    }
    readonly Dictionary<string,int> planOrder=new Dictionary<string,int>();
    int WorkOrder(Entry t){
        int position;
        if(IsTask(t)&&dayRanks.TryGetValue(t.id,out position))return position;
        if(planOrder.TryGetValue(t.id,out position))return dayRanks.Count+position;
        if(todos.Contains(t.id))return int.MaxValue-3;
        if(NeedsUser(t.id))return int.MaxValue-2;
        return WorkRunning(t)?int.MaxValue-1:int.MaxValue;
    }
    string workHover,workPress;
    // A narrow window may constrain the sidebar without replacing its saved width.
    const int MinWorkWidth=194,MinMapWidth=224;
    bool resizingWork;
    int workDragX,workStartWidth,workPreview;
    int ClampWorkWidth(int width){
        return Math.Max(MinWorkWidth,Math.Min(width,Width-2-MinMapWidth));
    }
    int WorkWidth {get{
        if(cfg.workCollapsed)return 42;
        int preferred=resizingWork?workPreview:cfg.workspaceWidth;
        return ClampWorkWidth(preferred>0?preferred:Math.Min(266,Width*29/100));
    }}
    bool WorkGrip(MouseEventArgs e,bool down){
        var b=WorkBar;
        if(cfg.workCollapsed||e.Y<b.Top||e.Y>=b.Bottom||e.X<b.Right-5||e.X>=b.Right+5)return false;
        if(down&&e.Button!=MouseButtons.Left)return false;
        Cursor=Cursors.SizeWE;
        if(!down){
            const string hint="左右拖动调整工作区宽度 · 双击恢复自动宽度";
            if(tooltip!=hint){tooltip=hint;tips.SetToolTip(this,hint);}
            if(workHover!=null){workHover=null;Invalidate(b);}
            if(mapHover!=null){DirtyCard(mapHover);mapHover=null;}
        }else{
            tips.Hide(this);workPress=workHover=null;mapHover=null;
            if(e.Clicks==2){
                cfg.workspaceWidth=0;ResizeMap();Changed();Cursor=Cursors.Default;
            }else{
                workDragX=e.X;workStartWidth=workPreview=WorkWidth;
                resizingWork=true;Capture=true;Invalidate();
            }
        }
        return true;
    }
    void MoveWorkGrip(int x){
        int width=ClampWorkWidth(workStartWidth+x-workDragX);
        if(width==workPreview)return;
        workPreview=width;ResizeMap();Invalidate();
    }
    void EndWorkGrip(){
        resizingWork=false;
        if(workPreview!=workStartWidth){cfg.workspaceWidth=workPreview;Changed();}
        Capture=false;Cursor=Cursors.Default;Invalidate();
    }
    Rectangle WorkBar {get{return new Rectangle(1,Bar,WorkWidth,Math.Max(1,Height-Bar-Foot));}}
    Rectangle WorkList {
        get{
            var b=WorkBar;var plan=PlanBounds;
            int start=!plan.IsEmpty&&plan.Left<b.Right?plan.Bottom+9:b.Top+WorkHead;
            return new Rectangle(b.Left,start,b.Width,Math.Max(1,b.Bottom-6-start));
        }
    }
    bool WorkRunning(Entry t){return Running(t)||parentsRunning.Contains(t.id);}
    sealed class WorkBand {
        public readonly WorkFold key;
        public readonly string title;
        public int start,count,top;
        public bool closed;
        public WorkBand(WorkFold key,string title){this.key=key;this.title=title;}
        public int RowTop(int i){return top+WorkSection+(i-start)*WorkRow;}
    }
    readonly WorkBand[] bands={
        new WorkBand(WorkFold.Todos,"待办"),new WorkBand(WorkFold.Waiting,"等待操作"),new WorkBand(WorkFold.Running,"运行中"),
        new WorkBand(WorkFold.Unread,"未读")
    };
    int workHeight;
    int WorkMax {get{return Math.Max(0,workHeight-WorkList.Height);}}
    void LayoutWorkBands(){
        // Stable keys survive empty groups and transfers between sections.
        workHeight=0;
        foreach(var band in bands){
            band.start=band.key==WorkFold.Todos?0:band.key==WorkFold.Waiting?workTodos:band.key==WorkFold.Running?workTodos+workWait:WorkUnreadStart;
            int end=band.key==WorkFold.Todos?workTodos:band.key==WorkFold.Waiting?workTodos+workWait:band.key==WorkFold.Running?WorkUnreadStart:workRows.Count;
            band.count=end-band.start;
            band.top=workHeight;
            band.closed=(cfg.foldedWorkGroups&band.key)!=0;
            if(band.count>0)workHeight+=WorkSection+(band.closed?0:band.count*WorkRow);
        }
        workScroll=Math.Min(workScroll,WorkMax);workHover=null;
    }
    WorkBand HeadingAt(Point p){
        if(cfg.workCollapsed||!WorkList.Contains(p))return null;
        int y=p.Y-WorkList.Top+workScroll;
        foreach(var band in bands)
            if(band.count>0&&y>=band.top&&y<band.top+WorkSection)return band;
        return null;
    }
    void RefreshWork(){
        workProjects.Clear();
        foreach(var p in projects)workProjects[p.id]=p.name;
        workRows.Clear();
        // Map only live links. Rebuild on both plan and catalog changes, without changing saved pins.
        planOrder.Clear();
        if(planLines!=null)for(int i=1;i<planLines.Length;i++){
            if(DailyDone(i))continue;
            var t=PlanThread(planLines[i]);
            if(t!=null&&!planOrder.ContainsKey(t.id))planOrder.Add(t.id,i);
        }
        var items=entries.Where(t=>!t.archived&&(todos.Contains(t.id)||planOrder.ContainsKey(t.id)||WorkRunning(t)||WorkHasUnread(t)))
            .Concat(projects.Where(p=>todos.Contains(p.id)));
        workRows.AddRange(items.OrderBy(WorkOrder)
            .ThenByDescending(t=>WorkUnreadOnly(t)?t.updated:0L).ThenBy(t=>t.order));
        workUnread=workRows.Count(WorkUnreadOnly);
        workTodos=workRows.Count(t=>todos.Contains(t.id)||planOrder.ContainsKey(t.id));
        workWait=workRows.Skip(workTodos).Count(t=>NeedsUser(t.id));
        workLive=workRows.Count(WorkRunning);
        // A running task stays at its daily priority, even when the task group is folded.
        runningTodos=workRows.Take(workTodos).Count(t=>WorkRunning(t)&&!NeedsUser(t.id));
        LayoutWorkBands();
    }
    Entry WorkAt(Point p){
        if(cfg.workCollapsed||!WorkList.Contains(p))return null;
        int y=p.Y-WorkList.Top+workScroll;
        foreach(var band in bands){
            if(band.closed||band.count==0)continue;
            int dy=y-band.RowTop(band.start);
            if(dy>=0&&dy<band.count*WorkRow&&dy%WorkRow<WorkRow-5)
                return workRows[band.start+dy/WorkRow];
        }
        return null;
    }
    void WorkMenu(Entry t,Point pt){
        var menu=menus.Prepare(false);menu.Font=normal;
        TodoOption(menu,t);
        if(ManualToday&&IsTask(t))menu.Items.Add("恢复今日默认顺序",null,(s,e)=>ResetDay());
        menu.Items.Add(t.header?"聚焦此项目":"在画布中定位",null,(s,e)=>{
            if(t.header)ChooseProject(t);else Locate(t.id,true);
        });
        if(!t.header)ReadStateOption(menu,t);
        menu.Show(this,pt);
    }
    bool PressWork(MouseEventArgs e){
        workPress=null;
        if(!WorkBar.Contains(e.Location))return false;
        var t=WorkAt(e.Location);
        if(e.Button==MouseButtons.Left){
            if(!cfg.workCollapsed&&WorkSearch.Contains(e.Location)){ShowSearch();return true;}
            if(cfg.workCollapsed||e.Y<Bar+WorkHead){
                if(e.Clicks==1){
                    cfg.workCollapsed=!cfg.workCollapsed;
                    workHover=null;tips.Hide(this);ResizeMap();Changed();
                }
            }else if(t!=null){workPress=t.id;if(IsTask(t))BeginTask(e.Location,t.id,false);}
            else{
                var band=HeadingAt(e.Location);
                if(band!=null&&e.Clicks==1){
                    cfg.foldedWorkGroups^=band.key;
                    LayoutWorkBands();tips.Hide(this);Changed();
                }
            }
        }else if(e.Button==MouseButtons.Right&&t!=null)WorkMenu(t,e.Location);
        return true;
    }
    bool ReleaseWork(MouseEventArgs e){
        string id=workPress;workPress=null;
        if(id==null)return false;
        var t=WorkAt(e.Location);
        if(!MapVisible||e.Button!=MouseButtons.Left||t==null||id!=t.id)return true;
        if(t.header){ChooseProject(t);return true;}
        bool opening=doublePress&&lastThreadClick==id;
        ConversationClick(id);
        if(!opening&&t.sideCount>0)RequestSides(id,e.Location,true);
        return true;
    }
    bool ScrollWork(MouseEventArgs e){
        if(!MapVisible||!WorkBar.Contains(e.Location))return false;
        if(!cfg.workCollapsed&&WorkList.Contains(e.Location)){
            workScroll=Math.Max(0,Math.Min(WorkMax,workScroll-e.Delta*WorkRow/120));
            workHover=null;tips.Hide(this);Invalidate(WorkBar);
        }
        return true;
    }
    bool HoverWork(MouseEventArgs e){
        bool inside=WorkBar.Contains(e.Location);
        var t=inside?WorkAt(e.Location):null;
        string id=t==null?null:t.id;
        if(id!=workHover){workHover=id;Invalidate(WorkBar);}
        if(!inside)return false;
        if(mapHover!=null){DirtyCard(mapHover);mapHover=null;}
        var heading=HeadingAt(e.Location);
        string hint=cfg.workCollapsed?"展开工作区":WorkSearch.Contains(e.Location)?"搜索项目、会话和侧聊  Ctrl+F":e.Y<Bar+WorkHead?"收起工作区":
            heading!=null?(heading.closed?"展开":"收起")+heading.title:
            t==null?"":t.header?"聚焦项目 · "+t.name:(IsTask(t)?"拖动排序 · ":"")+SideHint(t.id)+"双击打开 · "+t.name;
        if(tooltip!=hint){tooltip=hint;tips.SetToolTip(this,hint);}
        Cursor=hint==""?Cursors.Default:Cursors.Hand;
        return true;
    }
    void WorkHeading(Graphics g,int y,WorkBand band){
        var b=WorkBar;
        Color color=band.key==WorkFold.Todos?(night?C("FFC18B"):C("A04D16")):
                    band.key==WorkFold.Waiting?amberText:band.key==WorkFold.Running?runBadge:(night?C("FFA6B1"):C("AE3249"));
        using(var dot=new SolidBrush(color))g.FillEllipse(dot,17,y+13,7,7);
        LabelAt(g,band.title+"  "+band.count,nodeMeta,color,31,y,b.Width-65,WorkSection);
        if(band.key==WorkFold.Todos&&runningTodos>0){
            int left=b.Right-110;
            Box(g,runFace,left,y+6,68,21,10);
            LabelAt(g,"运行中 "+runningTodos,nodeMeta,runText,left,y,68,WorkSection,true);
        }
        int x=b.Right-24,m=y+WorkSection/2;
        using(var pen=new Pen(dim,1.55f)){
            if(band.closed)g.DrawLines(pen,new[]{new Point(x-2,m-4),new Point(x+2,m),new Point(x-2,m+4)});
            else g.DrawLines(pen,new[]{new Point(x-4,m-2),new Point(x,m+2),new Point(x+4,m-2)});
        }
    }
    Rectangle WorkSearch {get{return new Rectangle(WorkBar.Right-76,Bar+8,35,32);}}
    void PaintWork(Graphics g){
        var b=WorkBar;
        if(!g.IsVisible(b))return;
        using(var bg=new SolidBrush(surface))g.FillRectangle(bg,b);
        using(var p=new Pen(resizingWork?green:border))g.DrawLine(p,b.Right-1,b.Top,b.Right-1,b.Bottom-1);
        if(!cfg.workCollapsed)Box(g,resizingWork?green:Blend(dim,surface,.35),b.Right-4,b.Top+b.Height/2-22,4,44,2);
        int x=b.Right-23,y=b.Top+24;
        Box(g,soft,x-13,y-13,26,26,8);
        using(var p=new Pen(green,1.55f)){
            int s=cfg.workCollapsed?1:-1;
            g.DrawLines(p,new[]{new Point(x-s*2,y-5),new Point(x+s*3,y),new Point(x-s*2,y+5)});
        }
        if(cfg.workCollapsed){
            LabelAt(g,"工",bold,ink,1,y+20,b.Width,22,true);
            LabelAt(g,"作",bold,ink,1,y+41,b.Width,22,true);
            LabelAt(g,"区",bold,ink,1,y+62,b.Width,22,true);
            if(workRows.Count>0){
                Box(g,workLive>0?runFace:workTodos>0?todoFill:soft,6,y+94,b.Width-11,25,11);
                LabelAt(g,workRows.Count.ToString(),small,workLive>0?runText:ink,6,y+94,b.Width-11,25,true);
            }
            return;
        }
        using(var p=new Pen(green,1.8f)){
            int sx=WorkSearch.Left+15,sy=WorkSearch.Top+14;
            g.DrawEllipse(p,sx-6,sy-6,12,12);g.DrawLine(p,sx+5,sy+5,sx+10,sy+10);
        }
        LabelAt(g,"工作区",head,ink,16,b.Top,60,WorkHead);
        if(workRows.Count>0){
            Box(g,soft,76,b.Top+13,34,22,10);
            LabelAt(g,workRows.Count.ToString(),nodeMeta,pine,76,b.Top+13,34,22,true);
        }
        using(var p=new Pen(border))g.DrawLine(p,13,b.Top+WorkHead-1,b.Right-14,b.Top+WorkHead-1);
        var list=WorkList;
        workScroll=Math.Min(workScroll,WorkMax);
        if(list.Height<28)return;
        if(workRows.Count==0){
            LabelAt(g,"暂无待办、运行或未读对话",small,dim,8,list.Top+10,b.Width-16,28,true);
            LabelAt(g,"右键节点可设为待办",small,dim,8,list.Top+35,b.Width-16,24,true);
            return;
        }
        var saved=g.Save();g.SetClip(list,System.Drawing.Drawing2D.CombineMode.Intersect);
        int origin=list.Top-workScroll;
        foreach(var band in bands){
            if(band.count==0)continue;
            int heading=origin+band.top;
            if(heading>=list.Bottom)break;
            if(heading+WorkSection>list.Top)WorkHeading(g,heading,band);
            if(band.closed)continue;
            int skip=Math.Max(0,(list.Top-heading-WorkSection)/WorkRow);
            for(int i=band.start+skip;i<band.start+band.count;i++){
                int top=origin+band.RowTop(i);
                if(top>=list.Bottom)break;
                var t=workRows[i];
                bool live=WorkRunning(t),hot=t.id==workHover,pin=todos.Contains(t.id);
                bool unread=WorkHasUnread(t),inbox=i>=WorkUnreadStart;
                bool wait=NeedsUser(t.id);
                int pos;
                int rank=planOrder.TryGetValue(t.id,out pos)?PlanRank(planLines[pos]):-1;
                var fill=wait?amber:inbox?Blend(surface,unreadColor,hot ? .16 : .085):
                    live?(hot?runHover:runFace):rank>=0?PlanFill(rank,hot):(hot?todoHover:todoFill);
                int w=b.Width-22;
                if(t.id==current)Box(g,live?runEdge:green,10,top,w,WorkRow-5,12);
                int pad=t.id==current?2:0;
                Box(g,fill,10+pad,top+pad,w-pad*2,WorkRow-5-pad*2,12-pad);
                int text=pin?39:23;
                if(pin)TodoPin(g,15,top+14,true);
                LabelAt(g,t.name,bold,wait?amberText:live?runText:ink,text,top+5,b.Right-text-(unread?36:21),24);
                if(unread)UnreadDot(g,b.Right-24,top+15,5,1.5f);
                string sub;
                if(t.header)sub="项目 · "+t.children.Count+" 条会话";
                else{
                    if(!workProjects.TryGetValue(t.project??"",out sub))sub="未归属项目";
                    if(parentsWithUnread.Contains(t.id))sub="侧聊未读 · "+sub;
                    else if(t.sideCount>0)sub="侧聊 "+t.sideCount+" · "+sub;
                }
                if(rank>=0){
                    PriorityBadge(g,rank,text,top+29,31,19);
                    text+=36;
                }
                if(live)sub=TaskLabel(t.id)+" · "+sub;
                var detailInk=rank>=0?(night?C("FFE7D3"):C("63371F")):(night?C("FBD6B2"):C("805135"));
                LabelAt(g,sub,nodeMeta,wait?amberText:inbox?dim:live?runText:detailInk,text,top+28,b.Right-text-19,22);
            }
        }
        g.Restore(saved);
        int max=WorkMax;
        if(max>0){
            int h=Math.Max(14,list.Height*list.Height/(list.Height+max));
            Box(g,cardHover,b.Right-9,list.Top+(list.Height-h)*workScroll/max,3,h,1);
        }
    }
}
