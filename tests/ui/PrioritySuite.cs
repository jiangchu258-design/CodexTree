using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
class PrioritySuite{
    [STAThread]static int Main(){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{using(var d=new Dock())d.PriorityTests();return 0;}catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
partial class Dock {
    static double Channel(byte value){
        double n=value/255.0;return n<=.04045?n/12.92:Math.Pow((n+.055)/1.055,2.4);
    }
    static double Luminance(Color c){return .2126*Channel(c.R)+.7152*Channel(c.G)+.0722*Channel(c.B);}
    static double Contrast(Color a,Color b){double x=Luminance(a),y=Luminance(b);return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);}
    public void PriorityTests(){
        cfg=new Settings{canvas=true};ApplyAccent("BDD5E9");fold.Clear();todos.Clear();archivedProjects.Clear();
        var h=Handle;Size=new Size(1000,718);var p=new Entry{id="project:demo",name="桌面工具"};
        string[] ids=Enumerable.Range(0,3).Select(i=>Guid.NewGuid().ToString()).ToArray();
        string[] titles={"登录故障排查","交互回归测试","发布说明"};
        var rows=titles.Select((s,i)=>new Entry{id=ids[i],name=s,title=s,project=p.id,parent="",sideCount=0}).ToArray();
        string day=DateTime.Today.ToString("yyyy-MM-dd");
        string[] initial={day,"P0 修复登录异常\t"+ids[0],"P1 检查菜单交互\t"+ids[1],"P2 整理更新日志\t"+ids[2]};
        File.WriteAllLines(planPath,initial);ReloadPlan();Receive(new Response{rows=rows,projects=new[]{p}});FitMap();cam.zoom=.76f;sent.Clear();
        foreach(string code in new[]{"BDD5E9","191D25"}){
            ApplyAccent(code);
            using(var bmp=new Bitmap(Width,Height)){
                DrawToBitmap(bmp,ClientRectangle);
                bmp.Save(night?"priority-night.png":"priority-light.png",System.Drawing.Imaging.ImageFormat.Png);
                for(int i=0;i<3;i++){
                    Assert(Contrast(Blend(dim,ink,.28),PlanFill(i))>3,"checkbox visible "+code+" P"+i);
                    int top=PlanBounds.Top+PlanHeader+2+PlanRow*i;
                    int wtop=WorkList.Top+WorkTop(i);
                    var color=PlanFill(i);
                    Assert(bmp.GetPixel(PlanBounds.Right-42,top+16).ToArgb()==color.ToArgb()&&bmp.GetPixel(WorkBar.Right-50,wtop+23).ToArgb()==color.ToArgb(),"matching rendered colors "+code+" P"+i);
                    Assert(Contrast(ink,color)>4.5&&Contrast(ink,PlanFill(i,true))>4.5&&Contrast(planBadges[i],i==0?Color.White:planBrown)>4.5,"readable foreground "+code+" P"+i);
                    Assert(Luminance(color)<Luminance(PlanFill(i+1))&&Luminance(PlanFill(i,true))<Luminance(PlanFill(i+1,true)),"depth order "+code+" P"+i);
                }
            }
        }
        ApplyAccent("BDD5E9");ReorderDay(ids[2],ids[0]);Assert(workRows[0].id==ids[2]&&PlanRank(planLines[1])==2,"drag independent");
        using(var bmp=new Bitmap(Width,Height)){
            DrawToBitmap(bmp,ClientRectangle);
            Assert(bmp.GetPixel(WorkBar.Right-50,WorkList.Top+WorkTop(0)+23).ToArgb()==PlanFill(2).ToArgb(),"P2 dragged to first remains light");
        }
        ResetDay();
        Receive(new Response{running=ids.Take(2).ToArray(),waiting=new Dictionary<string,string>{{ids[1],"approval"}}});
        Receive(new Response{unread=new[]{ids[2]}});
        using(var bmp=new Bitmap(Width,Height)){
            DrawToBitmap(bmp,ClientRectangle);
            Assert(bmp.GetPixel(WorkBar.Right-50,WorkList.Top+WorkTop(0)+23).ToArgb()==runFace.ToArgb(),"running green");
            Assert(bmp.GetPixel(WorkBar.Right-50,WorkList.Top+WorkTop(1)+23).ToArgb()==amber.ToArgb(),"waiting yellow");
            Assert(WorkHasUnread(rows[2]),"unread retained");
            bmp.Save("priority-live.png",System.Drawing.Imaging.ImageFormat.Png);
        }
        ToggleDaily(planLines[3]);
        using(var bmp=new Bitmap(Width,Height)){
            DrawToBitmap(bmp,ClientRectangle);
            Assert(bmp.GetPixel(PlanBounds.Right-42,PlanBounds.Top+PlanHeader+2+PlanRow*2+16).ToArgb()==surface.ToArgb(),"done muted");
        }
        Assert(File.ReadAllLines(planPath).SequenceEqual(initial),"source unchanged");
    }
}
