using System;
using System.Linq;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Collections.Generic;
class WorkTests{
    [STAThread] static void Main(){
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        try{using(var d=new Dock()){ d.TestWork(); }}catch(Exception e){Console.WriteLine(e);Environment.Exit(1);}
    }
}
partial class Dock{
    static void Assert(bool yes,string name){if(!yes)throw new Exception(name);Console.WriteLine("PASS "+name);}
    void SnapWork(string file){
        using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,ClientRectangle);bmp.Save(file+".png",ImageFormat.Png);}
    }
    void WorkClick(Point p,int n){
        OnMouseDown(new MouseEventArgs(MouseButtons.Left,n,p.X,p.Y,0));
        OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,p.X,p.Y,0));
    }
    int WorkTop(int i){
        var band=bands.Single(b=>b.start<=i&&i<b.start+b.count);
        return band.RowTop(i);
    }
    Point BandPoint(WorkBand b){return new Point(WorkBar.Right-24,WorkList.Top+b.top+16-workScroll);}
    void VerifyFolds(string unreadId){
        sent.Clear();
        Assert(cfg.foldedWorkGroups==WorkFold.None,"old settings default expanded");
        foreach(int mask in new[]{1,3,2,6,7,5,4,0}){
            foreach(var b in bands.Where(b=>b.count>0)){
                if(b.closed!=(((int)b.key&mask)!=0))WorkClick(BandPoint(b),1);
            }
            int height=0;
            foreach(var b in bands.Where(b=>b.count>0)){
                if(b.closed!=(((int)b.key&mask)!=0)||b.top!=height||HeadingAt(BandPoint(b))!=b||WorkAt(BandPoint(b))!=null)throw new Exception("position or hit");
                height+=WorkSection;
                if(!b.closed)for(int j=b.start;j<b.start+b.count;j++){
                    if(WorkAt(WorkPoint(j))!=workRows[j])throw new Exception("row hit");
                    height+=WorkRow;
                }
            }
            Assert(workHeight==height&&(int)cfg.foldedWorkGroups==mask,"independent layout and click mask "+mask);
            if(mask==2)SnapWork("fold-running");
            if(mask==7)SnapWork("fold-all");
        }
        WorkClick(BandPoint(bands[0]),1);WorkClick(BandPoint(bands[3]),1);
        Assert(sent.Count==0&&workRows.Count==6&&workUnread==1,"fold does not open a thread or change unread");
        WorkClick(BandPoint(bands[3]),2);
        Assert(bands[3].closed,"double-click on title does not undo toggle");
        Receive(new Response{unread=new string[0]});
        Assert(bands[3].count==0&&bands[3].closed,"empty group retains flag");
        Receive(new Response{unread=new[]{unreadId}});
        Assert(bands[3].count==1&&bands[3].closed&&!bands[1].closed,"unread group returns still closed");
        WorkClick(new Point(20,Bar+10),1);WorkClick(new Point(20,Bar+10),1);
        Assert(cfg.foldedWorkGroups==(WorkFold.Todos|WorkFold.Unread),"sidebar collapse independent");
        Save();
        using(var reopened=new Dock()){
            Assert(reopened.cfg.foldedWorkGroups==(WorkFold.Todos|WorkFold.Unread),"reload actual state.json in new form");
        }
        WorkClick(BandPoint(bands[0]),1);WorkClick(BandPoint(bands[3]),1);
        Size=new Size(420,320);workScroll=WorkMax;
        int before=WorkMax;
        var btm=bands[3];
        workScroll=btm.top;
        WorkClick(BandPoint(btm),1);
        Assert(btm.closed&&workScroll==WorkMax&&workScroll<before,"fold after scrolling clamps to new bounds");
        WorkClick(BandPoint(btm),1);
        workScroll=0;Size=new Size(1080,910);
        Assert(cfg.foldedWorkGroups==WorkFold.None&&WorkAt(WorkPoint(5)).id==unreadId,"expand scrolled group");
        Save();
    }
    Point WorkPoint(int i){return new Point(54,WorkList.Top+WorkTop(i)+16-workScroll);}
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern IntPtr TestSend(IntPtr h,int msg,int w,int l);
    void MoreTests(string[] ids,Entry[] ex){
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var side=Guid.NewGuid().ToString();
        ex[6].sideCount=1;
        Receive(new Response{sideParents=new Dictionary<string,string>{{side,ids[6]}},sideTitles=new Dictionary<string,string>{{side,"窗口边缘测试"}},sideUnread=new[]{side}});
        Receive(new Response{running=new[]{ids[2],ids[4],side},waiting=new Dictionary<string,string>{{ids[4],"approval"},{side,"reply"}},
          started=new Dictionary<string,long>{{ids[2],now-725},{ids[4],now-44},{side,now-60}}});
        Assert(workWait==2&&TaskLabel(ids[4]).StartsWith("待审批")&&TaskLabel(ids[6]).Contains("待回复"),"waiting group plus side");
        Assert(TaskLabel(ids[2]).Contains("12m"),"elapsed from task start");
        Assert(FindQuick("窗口边缘",false).Single().parent==ids[6]&&FindQuick("桌面工具",false).Any(x=>x.project),"project and side search");
        Assert(FindQuick("整理测试",false).Single().id==ids[0],"main title search");
        Assert(FindQuick("",true).First().wait,"mini waiting first");
        SnapWork("status");
        var before=cam.zoom;var box=MiniBox;
        Assert(box.Width==216&&box.Height==129,"minimap enlarged");
        var pos=new Point(box.Left+22,box.Bottom-29);
        float oldX=cam.x;WorkClick(pos,1);
        Assert(cam.x!=oldX&&before==cam.zoom,"minimap click preserves zoom");
        WorkClick(new Point(box.Right-14,box.Top+10),1);
        Assert(MiniBox.Width==36&&MiniBox.Height==32,"compact map unchanged");
        Assert(cfg.miniFolded,"minimap collapse");WorkClick(new Point(MiniBox.Left+12,MiniBox.Top+10),1);
        Assert(!cfg.miniFolded,"minimap restore");FitMap();
        string file=File.ReadAllText(planPath);sent.Clear();
        var a=WorkPoint(0);var b=WorkPoint(2);
        OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,a.X,a.Y,0));
        OnMouseMove(new MouseEventArgs(MouseButtons.Left,0,b.X,b.Y,0));
        OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,b.X,b.Y,0));
        Assert(workRows[2].id==ids[1]&&PlanKey(planLines[3])==ids[1]&&sent.Count==0,"workspace drag reorders both lists");
        ReloadPlan();Assert(PlanKey(planLines[3])==ids[1]&&File.ReadAllText(planPath)==file,"poll preserves manual order and source");
        a=new Point(40,PlanBounds.Top+PlanHeader+14);b=new Point(a.X,a.Y+PlanRow*2);
        OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,b.X,b.Y,0));
        OnMouseMove(new MouseEventArgs(MouseButtons.Left,0,a.X,a.Y,0));
        OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,a.X,a.Y,0));
        Assert(PlanKey(planLines[1])==ids[1]&&workRows[0].id==ids[1],"daily list drag updates workspace");
        ReorderDay(ids[1],ids[0]);cfg.orderDay="19990101-19990101";ReloadPlan();
        Assert(!ManualToday&&workRows[0].id==ids[1],"day rollover clears override");
        var temp=new Settings{frogSize=128,frogOpacity=100};
        using(var f=new Frog(temp,()=>{},()=>{},()=>{})){
            f.SetUnread(3);
            f.SetTasks(2,0,false);
            using(var bmp=f.Surface()){bmp.Save("busy.png",ImageFormat.Png);}
            foreach(int size in new[]{40,64,128,160}){
                f.Adjust(size,100);f.SetTasks(0,0,false);
                using(var baseImage=f.Surface()){
                    f.SetTasks(2,0,false);
                    using(var anim=f.Surface()){
                        bool bottom=true;int count=0;
                        for(int x=0;x<size;x++)for(int y=0;y<size;y++){
                            if(baseImage.GetPixel(x,y)==anim.GetPixel(x,y))continue;
                            if(x>=size/2||y>=size/2)bottom=false;
                            count++;
                        }
                        Assert(bottom&&count>30,"only upper left changed "+size);
                        if(size==64)anim.Save("normal-size.png",ImageFormat.Png);
                    }
                    f.SetTasks(9,1,false);
                    using(var alert=f.Surface()){
                        f.SetTasks(0,1,false);
                        using(var only=f.Surface()){
                            bool equal=true;
                            for(int x=0;x<size;x++)for(int y=0;y<size;y++)
                                if(only.GetPixel(x,y)!=alert.GetPixel(x,y))equal=false;
                            Assert(equal,"waiting priority, no running count "+size);
                        }
                    }
                }
            }
            f.Adjust(128,100);
            f.SetTasks(2,1,false);
            using(var bmp=f.Surface()){bmp.Save("approval.png",ImageFormat.Png);}
            f.Adjust(40,100);
            using(var bmp=f.Surface()){bmp.Save("tiny.png",ImageFormat.Png);}
            Assert(f.UnreadCount==3,"busy and wait keep unread count");
        }
        Receive(new Response{running=new[]{ids[2],side},started=new Dictionary<string,long>{{ids[2],now-725},{side,now-60}},
            waiting=new Dictionary<string,string>{{side,"reply"}},finished=new[]{ids[4]}});
        Assert(FindQuick("",true).Any(h=>h.id==ids[4]&&h.done),"completion appears in mini");
        using(var f=new Frog(temp,()=>{},()=>{},()=>{})){
            frog=f;
            quick=new QuickPanel(this,true);var panel=quick;
            panel.Location=new Point(-15000,-15000);
            panel.Show();Application.DoEvents();
            using(var bmp=new Bitmap(panel.Width,panel.Height)){panel.DrawToBitmap(bmp,panel.ClientRectangle);bmp.Save("popup.png",ImageFormat.Png);}
            var lb=panel.Controls.OfType<ListBox>().First();
            var hit=FindQuick("",true).ToList();
            int ix=hit.FindIndex(x=>x.id==ids[2]);var wh=lb.Handle;
            int l=21+((ix*51+12)<<16);
            sent.Clear();
            TestSend(wh,513,1,l);TestSend(wh,514,0,l);TestSend(wh,515,1,l);TestSend(wh,514,0,l);
            Application.DoEvents();
            Assert(sent.Count==1&&sent[0].StartsWith("open "+ids[2]+" "),"native mini double click");
            CloseQuick();
            quick=new QuickPanel(this,false);
            quick.Controls.OfType<TextBox>().Single().Text="窗口边缘";
            Assert(quick.Controls.OfType<ListBox>().Single().Items.Count==1,"search live filtering");
            CloseQuick();
            frog=null;
        }
        sent.Clear();QuickOpen(FindQuick("窗口边缘",false).Single(),false);
        Assert(sent.Single().StartsWith("open-side "+ids[6]+" "+side+" "),"side pair dispatch");
        CloseSides();ex[6].sideCount=0;
        Receive(new Response{sideParents=new Dictionary<string,string>()});
        Receive(new Response{running=new[]{ids[2],ids[4]}});
        sent.Clear();
    }
    public void TestWork(){
        cfg=new Settings{canvas=true};ApplyAccent("BDD5E9");
        fold.Clear();todos.Clear();archivedProjects.Clear();
        var handle=Handle; Size=new Size(1040,698);
        var p=new Entry{id="project:demo",name="桌面工具"};
        var q=new Entry{id="project:two",name="春季发布"};
        var labels=new[]{"执行回归测试","交互细节复核","窗口适配与多屏显示","更新使用说明","优化搜索筛选条件","归档记录"};
        var list=labels.Select((s,i)=>new Entry{id="t"+i,project=i<3?p.id:q.id,name=s,title=s,sideCount=i==1?1:0,archived=i==5,parent=i==2?"t1":""}).ToArray();
        todos.UnionWith(new[]{"t0","t2","t3","t5","missing"});
        planLines=new[]{"2026-12-28","P0 验证核心流程","P1 复查发布清单"};planDate=DateTime.Today;
        Receive(new Response{rows=list,projects=new[]{p,q}});
        Receive(new Response{unread=new[]{"t2"}});
        Receive(new Response{sideParents=new Dictionary<string,string>{{"side","t1"}},sideUnread=new[]{"side"}});
        Receive(new Response{running=new[]{"t0","side","t5"}});
        current="t0";FitMap();
        Assert(workRows.Select(x=>x.id).SequenceEqual(new[]{"t0","t2","t3","t1"})&&workLive==2,"pinned first, pin deduplication, archive excluded");
        Assert(PlanBounds.Bottom<WorkList.Top&&WorkBar.Right==MapBody.Left,"plan and board separated");
        SnapWork("preview");
        ApplyAccent("191D25");Size=new Size(804,660);SnapWork("night");
        ApplyAccent("BDD5E9");
        fold.Add(p.id);Build();Assert(!index.ContainsKey("t1")&&workRows.Count==4,"folded threads still accessible");
        var pt=WorkPoint(3);
        WorkClick(pt,1);
        Assert(sent.Last().StartsWith("sides t1 "),"sidebar single click loads sides");
        Receive(new Response{sideToken=sideToken,sides=new[]{new Entry{id="side",name="附加检查"}}});
        Assert(!SideBox.IsEmpty&&SideBox.Left>WorkBar.Right,"side popup in board");
        WorkClick(pt,2);
        Assert(sent.Last().StartsWith("open t1 ")&&canvasOpenToken!=null,"double click sends correct native open");
        sent.Clear();WorkClick(WorkPoint(0),1);
        Assert(sent.Count==0&&sideParent==null,"no-side single click does not open");
        WorkClick(WorkPoint(0),2);
        Assert(sent.Count==1&&sent[0].StartsWith("open t0 "),"double click only once");
        Receive(new Response{running=new string[0]});
        Assert(workUnread==1&&WorkUnreadStart==3&&workRows.Last().id=="t1","unread side parent moves down after completing");
        Receive(new Response{sideParents=new Dictionary<string,string>{{"side","t1"}},sideUnread=new string[0]});
        Receive(new Response{unread=new string[0]});
        Assert(workLive==0&&workRows.Count==3&&workRows[0].id=="t0","finished tasks leave, pinned tasks stay");
        todos.Add(q.id);RefreshWork();
        Assert(workRows.Contains(q),"project todos included");
        float zoom=cam.zoom;
        WorkClick(new Point(20,Bar+10),1);
        Assert(cfg.workCollapsed&&WorkWidth==42,"collapse");SnapWork("collapsed");
        Assert(json.Deserialize<Settings>(json.Serialize(cfg)).workCollapsed,"saved collapse flag");
        WorkClick(new Point(20,Bar+10),1);
        Assert(!cfg.workCollapsed,"expand");
        Size=new Size(420,320);
        Receive(new Response{running=new[]{"t0","side"}});
        Assert(PlanFolded&&PlanBounds.Right<MapBody.Left,"short plan is folded in sidebar");
        SnapWork("narrow");
        Assert(MiniBox.IsEmpty,"small window map hidden");
        Assert(WorkMax>0,"overflow");
        var w=WorkPoint(0);zoom=cam.zoom;
        OnMouseWheel(new MouseEventArgs(MouseButtons.None,0,w.X,w.Y,-120));
        Assert(workScroll>0&&cam.zoom==zoom,"scroll never zooms canvas");
        SnapWork("scroll");
        for(int i=0;i<workRows.Count;i++){
            workScroll=Math.Min(WorkMax,WorkTop(i));
            Assert(WorkAt(WorkPoint(i))==workRows[i],"row target "+i);
        }
        workScroll=0;
        var first=WorkPoint(0); sent.Clear();
        OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,first.X,first.Y,0));
        todos.Remove("t0");Receive(new Response{running=new[]{"side"}});
        OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,first.X,first.Y,0));
        Assert(sent.Count==0,"reordering cancels old target");
        todos.Clear();Receive(new Response{running=new string[0]});
        Assert(workRows.Count==0&&workScroll==0,"empty state");
        SnapWork("empty");
        Size=new Size(1080,780); ApplyAccent("BDD5E9");fold.Clear();
        var ids=Enumerable.Range(0,7).Select(i=>Guid.NewGuid().ToString("D")).ToArray();
        string[] names={"整理测试用例","检查窗口适配","对照回归结果","准备发布说明","导出运行报告","归档任务","核对发布结果"};
        var example=names.Select((s,i)=>new Entry{id=ids[i],project=i<3?p.id:q.id,name=s,title=s,archived=i==5,parent=""}).ToArray();
        var groups=new[]{new Entry{id=p.id,name=p.name},new Entry{id=q.id,name=q.name}};
        string day=DateTime.Today.ToString("yyyy-MM-dd");
        string next=DateTime.Today.AddDays(1).ToString("yyyy-MM-dd");
        Func<int,int,string> line=(rank,i)=>"P"+rank+" "+names[i]+"\t"+ids[i];
        todos.UnionWith(ids.Take(4));
        File.WriteAllLines(planPath,new[]{day,line(2,0),line(1,2),line(0,1)});
        ReloadPlan();
        Receive(new Response{rows=example,projects=groups});
        Receive(new Response{running=new[]{ids[2],ids[4]}});
        current=ids[2];FitMap();
        Assert(workRows.Select(x=>x.id).SequenceEqual(new[]{ids[1],ids[2],ids[0],ids[3],ids[4]})&&workTodos==4,"P0 P1 P2 manual and live after early file load");
        Assert(WorkRunning(workRows[1])&&workLive==2,"running pin remains green in priority order");
        SnapWork("priority");
        Size=new Size(1080,910);
        Receive(new Response{unread=new[]{ids[0],ids[4],ids[5],ids[6]}});
        Assert(workUnread==1&&workRows.Count==6&&workRows[5].id==ids[6],"all sections, no duplicates, archived omitted");
        Assert(WorkUnreadStart==5&&WorkAt(WorkPoint(5)).id==ids[6],"unread row target");
        var unreadPt=WorkPoint(5);
        Assert(WorkAt(new Point(50,unreadPt.Y-26))==null,"unread heading ignored");
        Assert(WorkAt(new Point(50,unreadPt.Y+42))==null,"gap ignored");
        SnapWork("inbox");ApplyAccent("191D25");SnapWork("inbox-night");ApplyAccent("BDD5E9");
        VerifyFolds(ids[6]);
        MoreTests(ids,example);
        sent.Clear();WorkClick(unreadPt,1);
        Assert(sent.Count==0&&workUnread==1,"single click does not acknowledge");
        WorkClick(unreadPt,2);
        Assert(sent.Last().StartsWith("open "+ids[6]+" "),"double click opens unread thread");
        Receive(new Response{unread=new string[0]});
        Assert(workUnread==0&&workRows.Count==5,"read receipt hides only unread-only row");
        WorkClick(WorkPoint(0),1);WorkClick(WorkPoint(0),2);
        Assert(sent.Last().StartsWith("open "+ids[1]+" "),"priority row native open request");
        File.WriteAllLines(planPath,new[]{day,line(2,0),line(0,2),line(0,1),line(1,6),line(1,2),line(0,5)});
        ReloadPlan();
        Assert(workRows.Select(x=>x.id).SequenceEqual(new[]{ids[2],ids[1],ids[6],ids[0],ids[3],ids[4]}),"hot reload, stable tie, duplicate highest, archived skipped, new unpinned included");
        Assert(!todos.Contains(ids[6])&&todos.Count==4,"manual pins unchanged");
        var wheel=new MouseEventArgs(MouseButtons.None,0,PlanBounds.Left+20,PlanBounds.Top+20,-120);
        zoom=cam.zoom;OnMouseWheel(wheel);
        Assert(planScroll==1&&cam.zoom==zoom,"plan scroll separate");
        var planPt=new Point(PlanBounds.Left+32,PlanBounds.Top+PlanHeader+11);
        WorkClick(planPt,1);WorkClick(planPt,2);
        Assert(sent.Last().StartsWith("open "+ids[1]+" "),"plan row click after scrolling");
        File.WriteAllLines(planPath,new[]{next,line(10,2),line(2,1),line(0,3),"P1 无关联记录"});
        ReloadPlan();
        Assert(workRows.Select(x=>x.id).SequenceEqual(new[]{ids[3],ids[1],ids[2],ids[0],ids[4]})&&planScroll==0,"next day replacement, numeric priority, removed item, no link");
        File.WriteAllLines(planPath,new[]{next,"P0"});
        ReloadPlan();Assert(workRows[0].id==ids[3],"partial write retains previous valid plan");
        File.WriteAllLines(planPath,new[]{next});
        ReloadPlan();Assert(planOrder.Count==0&&workTodos==4&&workRows.Last().id==ids[4],"date-only reset keeps pins and running");
        File.WriteAllLines(planPath,new[]{day,line(0,3)});
        ReloadPlan();Assert(workRows[0].id==ids[3],"new task after reset");
        File.Move(planPath,planPath+".test-"+Guid.NewGuid().ToString("N"));
        ReloadPlan();Assert(planOrder.Count==0&&workRows[0].id==ids[0],"file removed clears priorities");
        todos.Clear();
        example[0].updated=17;example[1].updated=42;
        Receive(new Response{unread=new[]{ids[0],ids[1]}});
        Assert(workTodos==0&&workLive==2&&WorkUnreadStart==2&&workUnread==2,"running and unread without todos");
        Receive(new Response{running=new string[0]});
        Assert(WorkUnreadStart==0&&workRows[0].id==ids[1]&&workRows[1].id==ids[0]&&WorkTop(0)==WorkSection,"unread-only newest first");
        todos.Add(ids[1]);RefreshWork();
        Assert(workTodos==1&&WorkUnreadStart==1&&workUnread==1&&WorkTop(1)==WorkSection*2+WorkRow,"todo and unread without running");
        Receive(new Response{unread=new string[0]});
        Assert(workRows.Count==1&&workRows[0].id==ids[1],"pin retained after read");
        todos.Clear();
        Receive(new Response{sideParents=new Dictionary<string,string>{{"unread-child",ids[6]}},sideUnread=new[]{"unread-child"}});
        Assert(workUnread==1&&workRows[0].id==ids[6],"side-only unread surfaces parent");
        Receive(new Response{unread=new[]{ids[6]}});
        Assert(workUnread==1&&workRows.Count==1,"main and side unread shown once");
        Receive(new Response{sideParents=new Dictionary<string,string>(),sideUnread=new string[0]});
        Assert(workUnread==1,"main stays unread after side read");
        Receive(new Response{unread=new string[0]});
        Assert(workUnread==0&&workRows.Count==0,"last read empties list");
        save.Stop();
    }
}
