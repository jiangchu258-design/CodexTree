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
    // Only the viewport is bounded. Every valid row participates in workspace ordering.
    int PlanCapacity {get{int available=MapBody.Height-PlanHeader-(cfg.workCollapsed?32:WorkHead+26);
        return Math.Min(Math.Max(1,Math.Min(3,available/PlanRow)),Math.Max(1,planLines.Length-1));}}
    static int PlanRank(string line){
        int end=line.IndexOf(' '),n;
        return end>1&&line[0]=='P'&&PlanLabel(line).Length>end+1&&
            int.TryParse(line.Substring(1,end-1),NumberStyles.None,CultureInfo.InvariantCulture,out n)?n:-1;
    }
    Color PlanTone(int rank){
        return rank==0?C(night?"FFAFA8":"A53B38"):rank==1?C(night?"FFD09C":"92500D"):green;
    }
    bool SmallPlan {get{return !cfg.workCollapsed&&planLines!=null&&MapBody.Height<PlanHeader+PlanCapacity*PlanRow+163;}}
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

    void ReloadPlan(){
        try{
            if(cfg.orderDay!=null&&!cfg.orderDay.StartsWith(DateTime.Today.ToString("yyyyMMdd")+"-",StringComparison.Ordinal))ResetDay();
            if(!File.Exists(planPath)){
                if(planLines!=null){planSource=planLines=null;planScroll=workScroll=0;planDate=DateTime.MinValue;ApplyDay();}else if(ManualToday&&dayRanks.Count==0)ApplyDay();
                return;
            }
            if(new FileInfo(planPath).Length>4096)return;
            var lines=File.ReadAllLines(planPath).Select(s=>s.Trim()).Where(s=>s.Length>0).ToArray();
            if(lines.Length==0)return;
            DateTime date;
            if(!DateTime.TryParseExact(lines[0],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))return;
            if(lines.Skip(1).Any(s=>PlanRank(s)<0))return;
            // LINQ OrderBy is stable for equal priorities.
            lines=lines.Take(1).Concat(lines.Skip(1).OrderBy(PlanRank)).ToArray();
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
            int h=PlanHeader+(PlanFolded?0:PlanCapacity*PlanRow+8);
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
    bool PlanMouse(MouseEventArgs e,bool down){
        var b=PlanBounds;
        if(!b.Contains(e.Location))return false;
        int row=e.Y-b.Top-PlanHeader;
        int index=row<2||row>=PlanCapacity*PlanRow+2?0:(row-2)/PlanRow+1+planScroll;
        string line=index>0&&index<planLines.Length?planLines[index]:"";
        var thread=PlanThread(line);
        if(down){
            if(row<0&&e.Button==MouseButtons.Left&&e.Clicks==1){
                if(SmallPlan)smallPlanOpen=!smallPlanOpen;else planCollapsed=!planCollapsed;
                tips.Hide(this);Invalidate();
            }else if(index>0&&line!=""&&e.Button==MouseButtons.Left){
                tips.Hide(this);
                BeginTask(e.Location,PlanKey(line),true);
            }
        }else{
            if(mapHover!=null){DirtyCard(mapHover);mapHover=null;}
            string hint=row<0?(PlanFolded?"展开待办":"收起待办"):PlanLabel(line);
            if(thread!=null)hint+="\n双击打开 · "+thread.name;
            else if(line.IndexOf('\t')>=0)hint+="\n关联会话暂不可用";
            if(tooltip!=hint){tooltip=hint;tips.SetToolTip(this,hint);}
            Cursor=row<0||thread!=null?Cursors.Hand:Cursors.Default;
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
        LabelAt(g,planDate.ToString("MM/dd",CultureInfo.InvariantCulture),nodeMeta,dim,b.Right-72,y,39,PlanHeader,true);
        if(PlanFolded)return;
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
            Color tone=PlanTone(PlanRank(s));
            int prefix=s.IndexOf(' ');
            Box(g,Blend(surface,tone,night ? .19 : .11),x+12,top+6,31,20,6);
            LabelAt(g,s.Substring(0,prefix),nodeMeta,tone,x+12,top+6,31,20,true);
            bool linked=PlanThread(s)!=null;
            LabelAt(g,PlanLabel(s).Substring(prefix+1),normal,ink,x+52,top,w-(linked?86:62),PlanRow);
            if(linked){
                int l=b.Right-29,t=top+9;
                using(var pen=new Pen(green,1.45f)){
                    g.DrawLines(pen,new[]{new Point(l,t),new Point(l+14,t),new Point(l+14,t+10),
                        new Point(l+7,t+10),new Point(l+3,t+14),new Point(l+3,t+10),new Point(l,t+10),new Point(l,t)});
                    g.DrawLine(pen,l+3,t+5,l+11,t+5);
                }
            }
        }
    }
}
