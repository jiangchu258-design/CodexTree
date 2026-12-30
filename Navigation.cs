using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

partial class Dock {
    // Personal order is an overlay. Never rewrite daily-plan.txt or its priorities.
    string[] planSource;
    string OrderDay {get{return DateTime.Today.ToString("yyyyMMdd")+"-"+planDate.ToString("yyyyMMdd");}}
    bool ManualToday {get{return cfg.orderDay==OrderDay&&cfg.dayOrder!=null;}}
    readonly Dictionary<string,int> dayRanks=new Dictionary<string,int>();
    static string PlanKey(string line){
        Guid id;int i=line.IndexOf('\t');
        if(i>=0&&Guid.TryParse(line.Substring(i+1),out id))return id.ToString("D");
        // A non-linked line has no conversation ID. Do not store checklist text in state.
        return Fingerprint(line);
    }
    static string Fingerprint(string line){
        using(var h=System.Security.Cryptography.SHA256.Create())
            return "plan:"+Convert.ToBase64String(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(line)));
    }
    int DayRank(string id){int i;return dayRanks.TryGetValue(id,out i)?i:int.MaxValue;}
    void ApplyDay(){
        dayRanks.Clear();
        if(ManualToday)foreach(string key in cfg.dayOrder)
            if(!string.IsNullOrEmpty(key)&&!dayRanks.ContainsKey(key))dayRanks[key]=dayRanks.Count;
        if(planSource!=null)
            planLines=dayRanks.Count==0?planSource:planSource.Take(1).Concat(planSource.Skip(1).OrderBy(x=>DayRank(PlanKey(x)))).ToArray();
        IndexDailyCompletion();
        RefreshWork();Invalidate();
    }
    void ResetDay(){
        cfg.dayOrder=null;cfg.orderDay=null;ApplyDay();Changed();
    }
    bool IsTask(Entry t){return t!=null&&(todos.Contains(t.id)||planOrder.ContainsKey(t.id));}
    void ReorderDay(string from,string to){
        var keys=new List<string>();
        if(planLines!=null)keys.AddRange(planLines.Skip(1).Select(PlanKey));
        keys.AddRange(workRows.Take(workTodos).Select(t=>t.id));
        keys=keys.Distinct().OrderBy(DayRank).ToList();
        int a=keys.IndexOf(from),b=keys.IndexOf(to);
        if(a<0||b<0||a==b)return;
        keys.RemoveAt(a);keys.Insert(b,from);
        cfg.orderDay=OrderDay;cfg.dayOrder=keys.ToArray();
        ApplyDay();Changed();
    }
    Point dragAt;
    string dragKey,dropKey;
    bool draggingTask,fromPlan;
    int dropLine;
    void BeginTask(Point at,string key,bool plan){
        dragAt=at;dragKey=key;fromPlan=plan;draggingTask=false;dropKey=null;Capture=true;
    }
    int PlanIndex(Point p){
        var b=PlanBounds;
        if(!b.Contains(p)||PlanFolded)return -1;
        int y=p.Y-b.Y-PlanHeader-2;
        int i=1+planScroll+y/PlanRow;
        return y>=0&&y<PlanRow*PlanCapacity&&i<planLines.Length?i:-1;
    }
    bool MoveTask(Point p){
        if(dragKey==null)return false;
        if(!draggingTask&&Math.Abs(p.Y-dragAt.Y)+Math.Abs(p.X-dragAt.X)<6)return true;
        draggingTask=true;dropKey=null;tips.Hide(this);
        int i=PlanIndex(p);
        if(fromPlan&&i>0){
            dropKey=PlanKey(planLines[i]);
            dropLine=PlanBounds.Y+PlanHeader+2+(i-planScroll-1)*PlanRow+(p.Y>dragAt.Y?PlanRow:0);
        }else if(!fromPlan){
            var t=WorkAt(p);
            if(IsTask(t)){
                dropKey=t.id;
                dropLine=WorkList.Top-workScroll+bands[0].RowTop(workRows.IndexOf(t))+(p.Y>dragAt.Y?WorkRow-3:-2);
            }
        }
        Cursor=dropKey==null?Cursors.No:Cursors.SizeNS;
        Invalidate(WorkBar);if(fromPlan)Invalidate(PlanBounds);
        return true;
    }
    void PaintDrop(Graphics g){
        if(!draggingTask||dropKey==null)return;
        var b=fromPlan?PlanBounds:WorkList;
        if(dropLine>=b.Top&&dropLine<=b.Bottom)Box(g,green,b.Left+12,dropLine-1,b.Width-24,3,1);
    }
    bool ReleaseTask(MouseEventArgs e){
        if(dragKey==null)return false;
        var key=dragKey;bool moving=draggingTask;
        dragKey=null;draggingTask=false;Capture=false;Cursor=Cursors.Default;
        if(moving){
            workPress=null;lastThreadClick=null;
            if(e.Button==MouseButtons.Left&&dropKey!=null)ReorderDay(key,dropKey);
            Invalidate();return true;
        }
        if(!fromPlan)return false;
        int i=PlanIndex(e.Location);
        if(i>0&&e.Button==MouseButtons.Left&&PlanKey(planLines[i])==key){
            var t=PlanThread(planLines[i]);if(t!=null)ConversationClick(t.id);
        }
        return true;
    }

    bool miniHeld;
    Rectangle MiniBox {
        get{
            var b=MapBody;
            if(!MapVisible||cam==null||graph.IsEmpty||b.Width<340||b.Height<245)return Rectangle.Empty;
            int w=cfg.miniFolded?36:Math.Min(216,Math.Max(147,b.Width*29/100)),h=cfg.miniFolded?32:w*3/5;
            return new Rectangle(b.Right-14-w,b.Bottom-14-h,w,h);
        }
    }
    RectangleF MiniContent(out float zoom){
        var b=MiniBox;
        zoom=Math.Min((b.Width-20)/Math.Max(1,graph.Width),(b.Height-30)/Math.Max(1,graph.Height));
        float w=graph.Width*zoom,h=graph.Height*zoom;
        return new RectangleF(b.Left+(b.Width-w)/2,b.Top+18+(b.Height-22-h)/2,w,h);
    }
    void PaintMini(Graphics g){
        var b=MiniBox;
        if(b.IsEmpty||!g.IsVisible(b))return;
        Box(g,cardBorder,b.Left,b.Top,b.Width,b.Height,12);
        Box(g,surface,b.Left+1,b.Top+1,b.Width-2,b.Height-2,11);
        if(cfg.miniFolded){LabelAt(g,"＋",head,green,b.Left,b.Top,b.Width,b.Height,true);return;}
        LabelAt(g,"缩略图",nodeMeta,dim,b.Left+10,b.Top+1,66,19);
        LabelAt(g,"−",bold,green,b.Right-27,b.Top,23,20,true);
        float z;var area=MiniContent(out z);
        using(var normalBrush=new SolidBrush(cardHover))
        using(var projectBrush=new SolidBrush(green))
        using(var liveBrush=new SolidBrush(runBadge))
        using(var pen=new Pen(edge,1f)){
            foreach(var n in nodes){
                float x=area.X+(n.box.X-graph.X)*z,y=area.Y+(n.box.Y-graph.Y)*z;
                if(n.parent!=null)g.DrawLine(pen,area.X+(n.parent.box.Right-graph.X)*z,area.Y+(n.parent.mid-graph.Y)*z,x,y+n.box.Height*z/2);
                g.FillRectangle(WorkRunning(n.data)?liveBrush:n.data.header||n.data.id==current?projectBrush:normalBrush,x,y,Math.Max(2,n.box.Width*z),Math.Max(2,n.box.Height*z));
            }
        }
        float w=MapBody.Width*z/cam.zoom,h=MapBody.Height*z/cam.zoom;
        var rect=RectangleF.Intersect(new RectangleF(b.Left+4,b.Top+20,b.Width-8,b.Height-25),
            new RectangleF(area.X+(cam.x-graph.X)*z-w/2,area.Y+(cam.y-graph.Y)*z-h/2,w,h));
        if(rect.Width>0&&rect.Height>0)using(var fill=new SolidBrush(Color.FromArgb(30,green)))using(var pen=new Pen(green,1.5f)){
            g.FillRectangle(fill,rect);g.DrawRectangle(pen,rect.X,rect.Y,rect.Width,rect.Height);
        }
    }
    void MiniPan(Point p){
        if(cam==null||MiniBox.IsEmpty)return;
        float z;var area=MiniContent(out z);
        cam.x=graph.Left+Math.Max(0,Math.Min(graph.Width,(p.X-area.Left)/z));
        cam.y=graph.Top+Math.Max(0,Math.Min(graph.Height,(p.Y-area.Top)/z));
        cam.fit=false;cfg.mapProject=null;Invalidate(MapBody);
    }
    bool MiniPress(MouseEventArgs e){
        var b=MiniBox;if(!b.Contains(e.Location))return false;
        if(e.Button==MouseButtons.Left&&e.Clicks==1){
            if(cfg.miniFolded||e.Y<b.Top+20){
                cfg.miniFolded=!cfg.miniFolded;Changed();
            }else{miniHeld=true;Capture=true;MiniPan(e.Location);}
        }
        return true;
    }
    bool MiniHover(Point p){
        if(!MiniBox.Contains(p))return false;
        if(mapHover!=null){DirtyCard(mapHover);mapHover=null;}
        string hint=cfg.miniFolded?"展开缩略图":p.Y<MiniBox.Top+20?"收起缩略图":"点击或拖动定位";
        if(tooltip!=hint){tooltip=hint;tips.SetToolTip(this,hint);}Cursor=Cursors.Hand;return true;
    }
}
