using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

partial class Dock {
    // A daily row and an independently pinned conversation are two distinct tasks.
    // Drag order uses the thread ID. Completion uses the date, text, link and occurrence.
    string[] dailyKeys=new string[0];
    string checkPress;
    static string[] DailyKeys(string[] rows){
        if(rows==null)return new string[0];
        var keys=new string[rows.Length];
        var seen=new Dictionary<string,int>();
        for(int i=1;i<rows.Length;i++){
            int count;
            seen.TryGetValue(rows[i],out count);seen[rows[i]]=count+1;
            keys[i]=Fingerprint(rows[0]+"\n"+rows[i]+"\n"+count);
        }
        return keys;
    }
    void IndexDailyCompletion(){
        dailyKeys=DailyKeys(planLines);
        if(planLines!=null&&cfg.finishedDaily!=null)
            cfg.finishedDaily=cfg.finishedDaily.Intersect(dailyKeys).ToArray();
    }
    bool DailyDone(int i){
        return i>0&&i<dailyKeys.Length&&cfg.finishedDaily!=null&&cfg.finishedDaily.Contains(dailyKeys[i]);
    }
    int FindDailyLine(string line){
        return planLines==null?-1:Array.FindIndex(planLines,s=>object.ReferenceEquals(s,line));
    }
    // The editor retains the old string instances for rows it didn't change.
    // Carry the check through edits, including identical rows whose occurrence number changes.
    void CarryDailyCompletion(string[] output,string before,string after){
        if(planLines==null||output[0]!=planLines[0]||cfg.finishedDaily==null||cfg.finishedDaily.Length==0)return;
        var next=DailyKeys(output);
        var done=new List<string>();
        for(int i=1;i<output.Length;i++){
            var old=object.ReferenceEquals(output[i],after)?before:output[i];
            if(old!=null&&DailyDone(FindDailyLine(old)))done.Add(next[i]);
        }
        cfg.finishedDaily=done.ToArray();Changed();
    }
    void RefreshTasks(){
        RefreshWork();
        if(quick!=null&&!quick.IsDisposed)quick.Sync();
        tips.Hide(this);tooltip="";lastThreadClick=null;
        Save();Invalidate();
    }
    void ToggleDaily(string line){
        int i=FindDailyLine(line);
        if(i<1||i>=dailyKeys.Length)return;
        var done=new HashSet<string>(cfg.finishedDaily??new string[0]);
        if(!done.Remove(dailyKeys[i]))done.Add(dailyKeys[i]);
        cfg.finishedDaily=done.ToArray();
        RefreshTasks();
    }
    void DailyCheckOption(ContextMenuStrip menu,string line,bool linked){
        int i=FindDailyLine(line);
        if(i<1)return;
        string action=DailyDone(i)?"撤销完成":"标记完成";
        if(linked)action=(DailyDone(i)?"撤销完成 · ":"完成待办 · ")+PlanText(line).Replace("&","&&");
        if(action.Length>38)action=action.Substring(0,37)+"…";
        menu.Items.Add(action,null,(s,e)=>ToggleDaily(line));
    }
    void TaskOptions(ContextMenuStrip menu,Entry t){
        string id=t.id;
        if(!t.header&&!t.archived&&planLines!=null){
            int i;
            if(planOrder.TryGetValue(id,out i))DailyCheckOption(menu,planLines[i],true);
            else{
                var line=planLines.Skip(1).FirstOrDefault(x=>PlanLink(x)==id);
                if(line!=null)DailyCheckOption(menu,line,true);
            }
        }
        bool pinned=todos.Contains(id);
        bool finished=cfg.finishedPins!=null&&cfg.finishedPins.Contains(id);
        if(pinned||finished){
            menu.Items.Add(pinned?"完成图钉待办":"撤销图钉完成",null,(s,e)=>{
                if(todos.Contains(id)!=pinned)return;
                var done=new HashSet<string>(cfg.finishedPins??new string[0]);
                if(pinned){todos.Remove(id);done.Add(id);}
                else{todos.Add(id);done.Remove(id);}
                cfg.finishedPins=done.ToArray();
                RefreshTasks();
            });
        }
    }
    static Rectangle DailyCheckBox(Rectangle b,int top){
        return new Rectangle(b.Left+4,top+3,23,26);
    }
    bool ReleaseDailyCheck(MouseEventArgs e){
        if(checkPress==null)return false;
        string line=checkPress;
        checkPress=null;Capture=false;
        int i=PlanIndex(e.Location);
        if(e.Button==MouseButtons.Left&&i>0&&object.ReferenceEquals(planLines[i],line)&&
            DailyCheckBox(PlanBounds,PlanBounds.Top+PlanHeader+2+(i-planScroll-1)*PlanRow).Contains(e.Location))
            ToggleDaily(line);
        return true;
    }
    void PaintDailyCheck(Graphics g,int x,int y,bool done){
        if(done){
            Box(g,runBadge,x,y,16,16,5);
            using(var p=new Pen(runBadgeInk,1.9f)){
                p.StartCap=p.EndCap=System.Drawing.Drawing2D.LineCap.Round;
                g.DrawLines(p,new[]{new Point(x+4,y+8),new Point(x+7,y+11),new Point(x+12,y+5)});
            }
        }else{
            using(var path=Round(x+.5f,y+.5f,15,15,5))
            using(var p=new Pen(Blend(dim,ink,.28),1.3f))g.DrawPath(p,path);
        }
    }
}
