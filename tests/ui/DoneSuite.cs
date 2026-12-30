using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
class DoneSuite{
    [STAThread]static int Main(){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{using(var d=new Dock())d.DoneTests();return 0;}catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
partial class Dock {
    void ClickAction(Entry t,string text){
        using(var menu=new ContextMenuStrip()){
            TodoOption(menu,t);menu.Items.Cast<ToolStripItem>().Single(x=>x.Text==text).PerformClick();
        }
    }
    public void DoneTests(){
        cfg=new Settings{canvas=true};ApplyAccent("BDD5E9");fold.Clear();todos.Clear();archivedProjects.Clear();
        var h=Handle;Size=new Size(1020,740);var p=new Entry{id="project:demo",name="桌面工具"};
        string[] ids=Enumerable.Range(0,3).Select(i=>Guid.NewGuid().ToString()).ToArray();
        string[] titles={"检查桌面交互","回归测试","准备发布"};
        var rows=titles.Select((s,i)=>new Entry{id=ids[i],name=s,title=s,project=p.id,parent="",sideCount=0}).ToArray();
        todos.Add(ids[0]);string day=DateTime.Today.ToString("yyyy-MM-dd");
        string[] initial={day,"P0 核对交互\t"+ids[0],"P1 执行回归\t"+ids[1],"P2 整理说明"};
        File.WriteAllLines(planPath,initial);ReloadPlan();Receive(new Response{rows=rows,projects=new[]{p}});FitMap();cam.zoom=.76f;sent.Clear();
        paintedTitles.Clear();SnapWork("linked");
        Assert(paintedTitles.SequenceEqual(titles.Take(2)),"linked workspace titles use native names with and without pin");
        Assert(PlanText(planLines[1])=="核对交互"&&PlanText(planLines[2])=="执行回归","daily labels unaffected");
        var check=new Point(PlanBounds.Left+15,PlanBounds.Top+PlanHeader+18);
        WorkClick(check,1);
        Assert(DailyDone(1)&&!planOrder.ContainsKey(ids[0])&&todos.Contains(ids[0])&&workTodos==2,"pin preserved");
        WorkClick(check,2);
        Assert(DailyDone(1)&&!sent.Any(),"double click does not open or reverse");
        Assert(FindQuick("",true).Any(t=>t.id==ids[0]&&t.name==titles[0]),"mini title restored");
        SnapWork("done");
        using(var next=new Dock()){
            next.ReloadPlan();
            Assert(next.DailyDone(1)&&next.todos.Contains(ids[0]),"disk reload on new form");
        }
        WorkClick(check,1);
        Assert(!DailyDone(1)&&planOrder.ContainsKey(ids[0]),"daily undo");
        OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,check.X,check.Y,0));
        OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,check.X+65,check.Y,0));
        Assert(!DailyDone(1),"release outside cancels");
        ClickAction(rows[0],"完成图钉待办");
        Assert(!todos.Contains(ids[0])&&IsTask(rows[0]),"daily still active without pin");
        ClickAction(rows[0],"完成待办 · 核对交互");
        Assert(!IsTask(rows[0])&&workTodos==1&&!FindQuick("",true).Any(t=>t.id==ids[0]),"both complete hidden in mini and workspace");
        using(var next=new Dock()){
            next.ReloadPlan();
            Assert(next.cfg.finishedPins.Contains(ids[0])&&!next.todos.Contains(ids[0])&&next.DailyDone(1),"pin completion persisted");
        }
        ClickAction(rows[0],"撤销图钉完成");
        Assert(todos.Contains(ids[0])&&DailyDone(1)&&workTodos==2,"independent undo");
        ClickAction(rows[0],"撤销完成 · 核对交互");
        Assert(!DailyDone(1)&&todos.Contains(ids[0]),"daily menu undo");
        WorkClick(new Point(check.X,check.Y+PlanRow*2),1);
        Assert(DailyDone(3)&&workTodos==2,"unlinked completed");
        Assert(File.ReadAllLines(planPath).SequenceEqual(initial)&&!sent.Any(),"no plan mutation or command");
        Assert(!File.ReadAllText(state).Contains("整理说明"),"state excludes task text");
        Receive(new Response{running=ids.Take(2).ToArray()});
        WorkClick(new Point(check.X,check.Y+PlanRow),1);
        Assert(workLive==2&&workTodos==1&&WorkRunning(rows[1])&&workRows[1].id==ids[1],"running remains visible");
        paintedTitles.Clear();SnapWork("done-running");
        Assert(paintedTitles.SequenceEqual(titles.Take(2)),"running rows after completion still use original names");
        ApplyAccent("191D25");Size=new Size(510,590);SnapWork("done-dark");Size=new Size(1020,740);
        Receive(new Response{running=ids.Take(2).ToArray(),waiting=new Dictionary<string,string>{{ids[1],"approval"}}});
        Assert(workWait==1&&NeedsUser(ids[1]),"approval retained");
        Receive(new Response{running=new string[0]});Receive(new Response{unread=new[]{ids[1]}});
        Assert(workUnread==1&&WorkUnreadOnly(rows[1]),"unread retained");
        ReorderDay(ids[1],ids[0]);
        Assert(DailyDone(1)&&PlanLink(planLines[1])==ids[1]&&!DailyDone(2),"drag order preserves done");
        Assert(WritePlan(planSource,DateTime.Today,planLines[1],"P0 变更目标\t"+ids[2])==null&&DailyDone(Array.FindIndex(planLines,x=>PlanLink(x)==ids[2]))&&!IsTask(rows[2]),"rename and relink retain completion");
        ResetDay();
        string item="P0 重复任务\t"+ids[2];
        File.WriteAllLines(planPath,new[]{day,item,item,"P2 其他任务\t"+ids[2]});ReloadPlan();
        Assert(cfg.finishedDaily.Length==0,"replace daily text clears old status");
        ToggleDaily(planLines[2]);Assert(!DailyDone(1)&&DailyDone(2)&&!DailyDone(3)&&planOrder[ids[2]]==1,"exact duplicate separate");
        Assert(WritePlan(planSource,DateTime.Today,planLines[1],null)==null&&DailyDone(1)&&planOrder[ids[2]]==2,"delete duplicate retains other row");
        ToggleDaily(planLines[2]);
        Assert(!IsTask(rows[2]),"all tasks under thread done");
        string nextDay=DateTime.Today.AddDays(1).ToString("yyyy-MM-dd");
        File.WriteAllLines(planPath,new[]{nextDay,item});ReloadPlan();
        Assert(!DailyDone(1)&&IsTask(rows[2]),"new day resets same title");
        p.header=true;todos.Add(p.id);RefreshWork();
        ClickAction(p,"完成图钉待办");Assert(!todos.Contains(p.id),"project pin done");
        ClickAction(p,"撤销图钉完成");Assert(todos.Contains(p.id),"project pin undo");
    }
}
