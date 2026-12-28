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
    bool planCollapsed;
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
            if(!File.Exists(planPath)){
                if(planLines!=null){planLines=null;Invalidate();}
                return;
            }
            if(new FileInfo(planPath).Length>4096)return;
            var lines=File.ReadAllLines(planPath).Select(s=>s.Trim()).Where(s=>s.Length>0).ToArray();
            if(lines.Length==0||lines.Length>4||(planLines!=null&&planLines.SequenceEqual(lines)))return;
            DateTime date;
            if(!DateTime.TryParseExact(lines[0],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))return;
            if(lines.Skip(1).Any(s=>PlanLabel(s).Length<4||s[0]!='P'||s[1]<'0'||s[1]>'2'||s[2]!=' '))return;
            if(planDate!=date)planCollapsed=false;
            planDate=date;planLines=lines;
            Invalidate();
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    Rectangle PlanBounds {
        get{
            if(!MapVisible||planLines==null)return Rectangle.Empty;
            var b=MapBody;
            int h=PlanHeader+(planCollapsed?0:Math.Max(1,planLines.Length-1)*PlanRow+8);
            return new Rectangle(b.X+13,b.Y+12,Math.Min(planCollapsed?176:266,b.Width-26),h);
        }
    }
    bool PlanMouse(MouseEventArgs e,bool down){
        var b=PlanBounds;
        if(!b.Contains(e.Location))return false;
        int row=e.Y-b.Top-PlanHeader;
        int index=row<0?0:row/PlanRow+1;
        string line=index>0&&index<planLines.Length?planLines[index]:"";
        var thread=PlanThread(line);
        if(down){
            if(row<0&&e.Button==MouseButtons.Left&&e.Clicks==1){
                planCollapsed=!planCollapsed;
                tips.Hide(this);Invalidate();
            }else if(thread!=null&&e.Button==MouseButtons.Left){
                tips.Hide(this);
                ConversationClick(thread.id);
            }
        }else{
            if(mapHover!=null){DirtyCard(mapHover);mapHover=null;}
            string hint=row<0?(planCollapsed?"展开待办":"收起待办"):PlanLabel(line);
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
            int d=planCollapsed?-2:2;
            g.DrawLines(p,new[]{new Point(b.Right-24,y+20+d),new Point(b.Right-20,y+20-d),new Point(b.Right-16,y+20+d)});
        }
        LabelAt(g,planDate==DateTime.Today?"今日待办":"待办清单",nodeName,ink,x+42,y,66,PlanHeader);
        LabelAt(g,planDate.ToString("MM/dd",CultureInfo.InvariantCulture),nodeMeta,dim,b.Right-72,y,39,PlanHeader,true);
        if(planCollapsed)return;
        using(var p=new Pen(border))g.DrawLine(p,x+12,y+PlanHeader-1,b.Right-12,y+PlanHeader-1);
        if(planLines.Length==1)LabelAt(g,"暂无待办",normal,dim,x+15,y+PlanHeader,w-30,PlanRow);
        for(int i=1;i<planLines.Length;i++){
            var s=planLines[i];
            int top=y+PlanHeader+(i-1)*PlanRow+2;
            Color tone=s[1]=='0'?C(night?"FFAFA8":"A53B38"):s[1]=='1'?C(night?"FFD09C":"92500D"):green;
            Box(g,Blend(surface,tone,night ? .19 : .11),x+12,top+6,31,20,6);
            LabelAt(g,s.Substring(0,2),nodeMeta,tone,x+12,top+6,31,20,true);
            bool linked=PlanThread(s)!=null;
            LabelAt(g,PlanLabel(s).Substring(3),normal,ink,x+52,top,w-(linked?86:62),PlanRow);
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
