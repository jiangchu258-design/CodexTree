using System;
using System.Linq;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Collections.Generic;
class Dual{
    [STAThread] static int Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{using(var d=new Dock()){d.DualTest(args.Length>0);}return 0;}
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
partial class Dock{
    int Pixels(Bitmap bmp,Rectangle r,Color color){
        r.Intersect(new Rectangle(Point.Empty,bmp.Size));
        int count=0;
        for(int y=r.Top;y<r.Bottom;y++)for(int x=r.Left;x<r.Right;x++){
            var c=bmp.GetPixel(x,y);
            if(Math.Abs(c.R-color.R)+Math.Abs(c.G-color.G)+Math.Abs(c.B-color.B)<8)count++;
        }
        return count;
    }
    void DualTestFrame(string name,string[] ids){
        using(var bmp=new Bitmap(Width,Height)){
            DrawToBitmap(bmp,ClientRectangle);
            bmp.Save(name+".png",ImageFormat.Png);
            foreach(var id in ids){
                var node=index[id];var rect=node.box;var z=cam.zoom;
                var bounds=Rectangle.Round(new RectangleF(Center.X+(rect.X-cam.x)*z,Center.Y+(rect.Y-cam.y)*z,rect.Width*z,rect.Height*z));
                int wi=workRows.FindIndex(t=>t.id==id);
                var wr=new Rectangle(10,WorkList.Top+WorkTop(wi)-workScroll,WorkBar.Width-22,WorkRow-5);
                Console.WriteLine(name+" id"+Array.IndexOf(ids,id)+" work-index="+wi+" running="+WorkRunning(byId[id])+" cardLive="+Running(node.data)+" card green="+Pixels(bmp,bounds,runFace)+" badge="+Pixels(bmp,bounds,runBadge)+" work green="+Pixels(bmp,wr,runFace)+" plan green="+Pixels(bmp,PlanBounds,runBadge));
            }
        }
    }
    public void DualTest(bool before){
        cfg=new Settings{canvas=true};ApplyAccent("BDD5E9");fold.Clear();todos.Clear();archivedProjects.Clear();
        var h=Handle;Size=new Size(1020,740);var p=new Entry{id="project:demo",name="桌面工具"};
        string[] ids=Enumerable.Range(0,3).Select(i=>Guid.NewGuid().ToString()).ToArray();
        string[] titles={"整理测试流程和自动化回归的执行细节","回归测试","准备发布"};
        var rows=titles.Select((s,i)=>new Entry{id=ids[i],name=s,title=s,project=p.id,parent="",sideCount=0}).ToArray();
        todos.UnionWith(ids.Take(2));
        File.WriteAllLines(planPath,new[]{DateTime.Today.ToString("yyyy-MM-dd"),"P0 本日功能验证\t"+ids[1]});
        ReloadPlan();Receive(new Response{rows=rows,projects=new[]{p}});
        var currentIds=ids.Take(2).ToArray();
        current=ids[0];FitMap();cam.zoom=.7284543f;
        var start=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-200;
        var running=new Response{running=currentIds,started=new Dictionary<string,long>{{ids[0],start},{ids[1],start+160}}};
        Receive(running);DualTestFrame(before?"before":"after",currentIds);
        if(before)return;
                Assert(WorkRunning(byId[ids[0]])&&WorkRunning(byId[ids[1]])&&runningTodos==2,"two pinned conversations in progress");
        Assert(TaskLabel(ids[0],true)=="运行中","compact label explicit");
        Assert(!WorkRunning(byId[ids[2]]),"control not active");
        Assert(FindQuick("",true).Count(v=>v.live)==2,"two quick list rows marked running");
        var child=Guid.NewGuid().ToString();
        byId[ids[1]].sideCount=1;
        Receive(new Response{sideParents=new Dictionary<string,string>{{child,ids[1]}},sideUnread=new[]{child},sideTitles=new Dictionary<string,string>{{child,"侧边回归"}}});
        current=ids[1];
        Receive(new Response{running=new[]{ids[0],child},started=new Dictionary<string,long>{{child,start},{ids[0],start+5}}});
        DualTestFrame("side",currentIds);
        Assert(TaskLabel(ids[1],true)=="侧聊运行中"&&WorkRunning(byId[ids[1]])&&!Running(byId[ids[1]]),"only side live, do not relabel native thread");
        Assert(runningTodos==2&&workRows.Count==2,"side and main tracked separately");
        Receive(new Response{running=new[]{ids[0],child},waiting=new Dictionary<string,string>{{child,"reply"}}});
        Assert(NeedsUser(ids[1])&&runningTodos==1&&TaskLabel(ids[1],true)=="侧聊待回复","waiting side alongside running parent");
        DualTestFrame("wait",currentIds);
        Receive(new Response{running=new[]{ids[1]},finished=new[]{ids[0],child},started=new Dictionary<string,long>{{ids[1],start}}});
        Assert(runningTodos==1&&!WorkRunning(byId[ids[0]])&&WorkRunning(byId[ids[1]]),"one completion keeps other green");
        DualTestFrame("remaining",currentIds);
        Receive(new Response{running=new string[0]});
        Assert(workRows.Count==2&&runningTodos==0&&workLive==0,"idle keeps pins, clears active");
        cfg.foldedWorkGroups=WorkFold.Todos;Receive(running);
        Assert(bands[0].closed&&runningTodos==2,"folded tasks preserve running tally");
        cfg.foldedWorkGroups=WorkFold.None;ApplyAccent("191D25");Receive(running);
        DualTestFrame("dark",currentIds);
        Assert(sent.Count==0,"no mutations");
    }
}
