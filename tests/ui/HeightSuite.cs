using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
class HeightSuite{
    [STAThread]static int Main(){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{using(var d=new Dock())d.HeightTests();return 0;}catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
partial class Dock {
    Point HandlePoint(){return new Point(PlanBounds.Left+PlanBounds.Width/2,PlanBounds.Bottom-7);}
    void DragHeight(int delta,bool lose=false){
        var pt=HandlePoint();
        OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,pt.X,pt.Y,0));
        Assert(resizingPlan&&Capture&&dragKey==null&&checkPress==null,"handle captures only height drag");
        OnMouseMove(new MouseEventArgs(MouseButtons.Left,0,pt.X+34,pt.Y+delta,0));
        if(lose)Capture=false;
        else OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,pt.X+34,pt.Y+delta,0));
        Assert(!resizingPlan&&!Capture,"pointer released");
    }
    public void HeightTests(){
        cfg=new Settings{canvas=true};ApplyAccent("BDD5E9");fold.Clear();todos.Clear();archivedProjects.Clear();
        var h=Handle;Size=new Size(1000,780);var p=new Entry{id="project:demo",name="桌面工具"};
        string[] ids=Enumerable.Range(0,3).Select(i=>Guid.NewGuid().ToString()).ToArray();
        string[] titles={"登录故障排查","交互回归测试","发布说明"};
        var rows=titles.Select((s,i)=>new Entry{id=ids[i],name=s,title=s,project=p.id,parent="",sideCount=0}).ToArray();
        string day=DateTime.Today.ToString("yyyy-MM-dd");
        string[] initial={day,"P0 修复登录异常\t"+ids[0],"P1 检查菜单交互\t"+ids[1],"P1 验证快捷键","P2 整理更新日志\t"+ids[2],"P2 核对截图","P2 复查清单","P2 记录结果"};
        File.WriteAllLines(planPath,initial);ReloadPlan();Receive(new Response{rows=rows,projects=new[]{p}});FitMap();cam.zoom=.76f;sent.Clear();
        var pt=HandlePoint();var old=PlanBounds;int top=WorkList.Top;
        Assert(PlanCapacity==3&&PlanIndex(pt)<0,"three rows default, handle outside tasks");
        OnMouseMove(new MouseEventArgs(MouseButtons.None,0,pt.X,pt.Y,0));
        Assert(Cursor==Cursors.SizeNS,"cursor");
        DragHeight(PlanRow*2+6);
        Assert(PlanCapacity==5&&PlanBounds.Height==old.Height+64&&WorkList.Top==top+64,"five rows with aligned workspace");
        Assert(!sent.Any()&&!ManualToday&&cam.zoom==.76f&&workTodos==3,"drag does not navigate or reorder");
        Assert(WorkAt(WorkPoint(0)).id==ids[0],"workspace hit testing after drag");
        SnapWork("height-five");Save();
        using(var next=new Dock()){
            next.Size=Size;next.ReloadPlan();
            Assert(next.cfg.planVisibleRows==5&&next.PlanCapacity==5,"restart persisted height");
        }
        DragHeight(-999);
        Assert(PlanCapacity==1,"minimum 1");
        for(int i=0;i<9;i++)OnMouseWheel(new MouseEventArgs(MouseButtons.None,0,pt.X,PlanBounds.Top+58,-120));
        Assert(planScroll==6,"scroll to last");
        DragHeight(PlanRow*4);
        Assert(planScroll==2&&PlanCapacity==5,"scroll clamps after expansion");
        WorkClick(new Point(PlanBounds.Left+14,PlanBounds.Top+PlanHeader+18),1);
        Assert(DailyDone(3)&&!DailyDone(1),"scrolled checkbox");
        ToggleDaily(planLines[3]);
        DragHeight(5000);
        Assert(PlanCapacity==MaxPlanRows&&WorkList.Height>=WorkRow+WorkSection,"max preserves workspace");
        WorkClick(HandlePoint(),2);
        Assert(cfg.planVisibleRows==0&&PlanCapacity==3,"double click resets");
        DragHeight(PlanRow*2,true);Assert(PlanCapacity==5,"lost capture ends drag");
        var header=new Point(PlanBounds.Left+24,PlanBounds.Top+20);
        WorkClick(header,1);Assert(PlanFolded&&PlanBounds.Height==PlanHeader,"fold still works");
        WorkClick(header,1);Assert(!PlanFolded&&PlanCapacity==5,"expand restores preference");
        Size=new Size(420,320);Assert(PlanFolded,"small form folds");
        WorkClick(header,1);Assert(!PlanFolded&&PlanCapacity==1&&PlanBounds.Bottom<WorkList.Top,"manual opening small window");
        Size=new Size(1000,780);Assert(PlanCapacity==5,"window grows back");
        WorkClick(new Point(20,Bar+10),1);
        Assert(cfg.workCollapsed&&PlanBounds.Left>WorkBar.Right,"floating");
        DragHeight(-PlanRow*2);Assert(PlanCapacity==3&&cfg.planVisibleRows==3,"floating resizable");
        ApplyAccent("191D25");SnapWork("height-float");
        WorkClick(new Point(20,Bar+10),1);Assert(!cfg.workCollapsed&&PlanCapacity==3,"return to sidebar");
        Assert(sent.Count==0&&File.ReadAllLines(planPath).SequenceEqual(initial),"no commands or plan mutation");
    }
}
