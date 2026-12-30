using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
class WidthSuite{
    [STAThread]static int Main(){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{using(var d=new Dock())d.WidthTests();return 0;}catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
partial class Dock {
    Point SplitPoint(){return new Point(WorkBar.Right-2,WorkBar.Top+WorkBar.Height/2);}
    void DragWidth(int delta,bool lose=false){
        var pt=SplitPoint();int old=WorkWidth;
        OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,pt.X,pt.Y,0));
        Assert(resizingWork&&Capture&&!resizingPlan&&dragKey==null&&!mapHeld,"width only");
        OnMouseMove(new MouseEventArgs(MouseButtons.Left,0,pt.X+delta,pt.Y+70,0));
        Assert(WorkWidth==ClampWorkWidth(old+delta)&&MapBody.Left==WorkBar.Right&&PlanBounds.Width==WorkWidth-21,"preview layout");
        if(lose)Capture=false;
        else OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,pt.X+delta,pt.Y+70,0));
        Assert(!resizingWork&&!Capture,"released");
    }
    public void WidthTests(){
        cfg=new Settings{canvas=true};ApplyAccent("BDD5E9");fold.Clear();todos.Clear();archivedProjects.Clear();
        var h=Handle;Size=new Size(1000,745);var p=new Entry{id="project:demo",name="桌面工具"};
        string[] ids=Enumerable.Range(0,3).Select(i=>Guid.NewGuid().ToString()).ToArray();
        string[] titles={"检查登录流程和错误提示的显示位置","桌面菜单交互回归测试","整理本周的发布说明"};
        var rows=titles.Select((s,i)=>new Entry{id=ids[i],name=s,title=s,project=p.id,parent="",sideCount=0}).ToArray();
        var initial=new[]{DateTime.Today.ToString("yyyy-MM-dd"),"P0 修复登录异常\t"+ids[0],"P1 检查菜单交互\t"+ids[1],"P2 整理更新日志\t"+ids[2]};
        File.WriteAllLines(planPath,initial);ReloadPlan();Receive(new Response{rows=rows,projects=new[]{p}});FitMap();sent.Clear();
        var pt=SplitPoint();
        Assert(WorkWidth==266&&cfg.workspaceWidth==0,"initial default");
        OnMouseMove(new MouseEventArgs(MouseButtons.None,0,pt.X,pt.Y,0));
        Assert(Cursor==Cursors.SizeWE,"cursor");
        int planHeight=PlanBounds.Height;
        DragWidth(104);
        Assert(WorkWidth==370&&cfg.workspaceWidth==370&&cam.fit&&PlanBounds.Height==planHeight,"widen and auto fit");
        Assert(WorkAt(new Point(330,WorkPoint(0).Y)).id==ids[0],"widened area hit");
        Assert(MapBody.Width==628&&PlanAdd.Right<WorkBar.Right&&WorkSearch.Right<WorkBar.Right,"workspace and plan alignment");
        SnapWork("wide-sidebar");Save();
        using(var next=new Dock()){
            next.Size=Size;next.ReloadPlan();
            Assert(next.WorkWidth==370&&next.cfg.workspaceWidth==370,"restart recovers saved width");
        }
        Size=new Size(420,400);Assert(WorkWidth==194&&cfg.workspaceWidth==370&&MapBody.Width==224,"narrow window preserves preference");
        WorkClick(SplitPoint(),1);
        Assert(cfg.workspaceWidth==370,"clamped single click no overwrite");
        Size=new Size(1000,745);Assert(WorkWidth==370,"grow restores");
        WorkClick(new Point(20,Bar+10),1);Assert(cfg.workCollapsed&&WorkWidth==42,"collapsed");
        WorkClick(new Point(20,Bar+10),1);Assert(WorkWidth==370,"reopen retains width");
        cam.fit=false;cam.zoom=.78f;float x=cam.x,y=cam.y;
        DragWidth(-90,true);Assert(WorkWidth==280&&cfg.workspaceWidth==280&&cam.zoom==.78f&&cam.x==x&&cam.y==y,"capture loss and manual camera");
        DragWidth(-2000);Assert(WorkWidth==194&&cfg.workspaceWidth==194,"minimum");
        DragWidth(2000);Assert(MapBody.Width==224&&WorkWidth==774,"maximum");
        WorkClick(SplitPoint(),2);Assert(WorkWidth==266&&cfg.workspaceWidth==0,"double click automatic");
        Size=new Size(760,600);Assert(WorkWidth==220,"auto follows window");
        cfg.maximized=true;Size=new Size(1200,840);DragWidth(96);
        Assert(WorkWidth==362,"maximized drag");
        DragHeight(-PlanRow);Assert(PlanCapacity==2&&WorkWidth==362,"height and width independent");
        ApplyAccent("191D25");SnapWork("wide-night");
        Assert(sent.Count==0&&File.ReadAllLines(planPath).SequenceEqual(initial)&&!ManualToday,"no send or plan change");
        WorkClick(WorkPoint(0),1);WorkClick(WorkPoint(0),2);
        Assert(sent.Last().StartsWith("open "+ids[0]+" "),"double click still targets linked thread");
    }
}
