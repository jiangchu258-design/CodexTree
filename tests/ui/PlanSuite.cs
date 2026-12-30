using System;
using System.Linq;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
class PlanSuite {
    [STAThread] static void Main(){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{using(var d=new Dock())d.CheckPlan();}catch(Exception e){Console.WriteLine(e);Environment.Exit(1);}
    }
}
partial class Dock{
    public void CheckPlan(){
        cfg=new Settings{canvas=true};ApplyAccent("BDD5E9");todos.Clear();archivedProjects.Clear();
        var h=Handle; Size=new Size(1010,786);
        var p=new Entry{id="project:a",name="桌面工具"};
        var q=new Entry{id="project:b",name="春季发布"};
        var ids=Enumerable.Range(0,6).Select(i=>Guid.NewGuid().ToString()).ToArray();
        var demo=new[]{"写用例","跑回归","核对数据","整理发布说明","跑回归","旧会话"}
            .Select((n,i)=>new Entry{id=ids[i],project=i<3?p.id:q.id,name=n,title=n,archived=i==5,parent=""}).ToArray();
        Receive(new Response{rows=demo,projects=new[]{p,q}});
        var today=DateTime.Today;string day=today.ToString("yyyy-MM-dd");
        string[] start={day,"P1 写用例\t"+ids[0],"P2 核对数据\t"+ids[2],"P2 整理发布说明\t"+ids[3]};
        File.WriteAllLines(planPath,start);
        ReloadPlan();FitMap();sent.Clear();
        Assert(PlanAdd.Right<PlanBounds.Right&&PlanBounds.Contains(PlanAdd),"plus in header");
        Func<PlanEditor,string,Button> btn=(dialog,text)=>dialog.Controls.OfType<Button>().First(x=>x.Text==text);
        for(int k=0;k<2;k++){
            ApplyAccent(k==0?"BDD5E9":"191D25");
            using(var f=new PlanEditor(this,planLines[1],null)){
                f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-16000,-16000);
                f.Show();Application.DoEvents();
                var list=f.Controls.OfType<ListBox>().Single();
                var boxes=f.Controls.OfType<TextBox>().OrderBy(x=>x.Top).ToArray();
                Assert(list.Items.Count==5&&((Entry)list.SelectedItem).id==ids[0],"original link, archived filtered");
                boxes[0].Text="回归测试 · 复查交互";
                boxes[1].Text="春季发布";
                Assert(list.Items.Count==2&&list.SelectedIndex<0,"search by project without auto-relink");
                boxes[1].Text="跑回归";list.SelectedIndex=0;
                Assert(list.Items.Count==2&&((Entry)list.SelectedItem).id==ids[1],"same name, specific ID selected");
                f.Controls.OfType<ComboBox>().Single().SelectedIndex=0;
                using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save("edit"+k+".png",ImageFormat.Png);}
                if(k==0){
                    btn(f,"解除关联").PerformClick();
                    Assert(list.SelectedIndex==-1&&!btn(f,"解除关联").Enabled,"remove link control");
                    btn(f,"取消").PerformClick();
                    Assert(File.ReadAllLines(planPath).SequenceEqual(start),"cancel unchanged");
                }else{
                    var prev=planSource;
                    string error="not saved";
                    f.Commit=line=>{error=WritePlan(prev,today,prev[1],line);return null;};
                    btn(f,"保存").PerformClick();
                    Assert(error==null,"editor save "+error);
                }
            }
        }
        Assert(File.ReadAllLines(planPath+".bak").SequenceEqual(start),"last plan backed up");
        Assert(!planOrder.ContainsKey(ids[0])&&workRows[0].id==ids[1]&&PlanRank(planLines[1])==0&&PlanTitle(workRows[0])=="回归测试 · 复查交互","unpin A and link B with priority and label");
        Assert(FindQuick("",true).First().id==ids[1]&&FindQuick("",true).First().name=="回归测试 · 复查交互","frog task projection");
        Assert(sent.Count==0&&byId[ids[1]].name=="跑回归","native data unchanged");
        ApplyAccent("BDD5E9");paintedTitles.Clear();SnapWork("manual");
        Assert(paintedTitles.First()=="跑回归"&&!paintedTitles.Contains("回归测试 · 复查交互"),"relink retains native workspace title");
        var pt=new Point(PlanBounds.Left+42,PlanBounds.Top+PlanHeader+10);
        WorkClick(pt,1);WorkClick(pt,2);
        Assert(sent.Count==1&&sent[0].StartsWith("open "+ids[1]+" "),"double click uses new thread");
        sent.Clear();
        todos.Add(ids[1]);RefreshWork();ReorderDay(ids[3],ids[1]);
        Assert(WritePlan(planSource,today,planLines[2],"P0 再次更换\t"+ids[0])==null,"relink after drag");
        Assert(PlanLink(planLines[2])==ids[0]&&workRows[1].id==ids[0]&&todos.Contains(ids[1])&&workRows.Any(x=>x.id==ids[1]),"drag slot moved, manual pin stays");
        Assert(WritePlan(planSource,today,planLines[2],"P0 离线事项")==null&&!workRows.Any(x=>x.id==ids[0]),"unlink removes ordinary A");
        Assert(WritePlan(planSource,today,null,"P0 新事项\t"+ids[4])==null&&workRows[0].id==ids[4],"add P0 updates order");
        Assert(WritePlan(planSource,today,planLines[1],null)==null&&!planOrder.ContainsKey(ids[4]),"delete after insertion");
        ResetDay();
        var old=planSource;
        Assert(WritePlan(old,today,old[1],"P1 禁用\t"+ids[5])!=null,"reject archived target");
        Assert(WritePlan(old,today,old[1],"P1 "+new string('测',1600))!=null,"reject oversize");
        Assert(WritePlan(old,today.AddDays(-1),old[1],"P1 跨日")!=null,"reject stale date");
        File.WriteAllLines(planPath,new[]{day,"P2 外部任务"});
        Assert(WritePlan(old,today,old[1],"P0 冲突")!=null&&File.ReadAllLines(planPath)[1]=="P2 外部任务","external edit detected");
        ReloadPlan();
        Assert(WritePlan(old,today,old[1],"P0 冲突")!=null,"background reload detected");
        Assert(WritePlan(planSource,today,planLines[1],null)==null&&planLines.Length==1&&todos.Contains(ids[1]),"delete last keeps date and pin");
        File.Move(planPath,planPath+".fixture-"+Guid.NewGuid());ReloadPlan();
        Assert(WritePlan(null,today,null,"P2 创建清单\t"+ids[0])==null&&workRows[0].id==ids[0],"create missing file");
        Assert(WritePlan(planSource,today,null,"P1 先办\t"+ids[3])==null&&workRows[0].id==ids[3],"priority insertion");
        Assert(WritePlan(planSource,today,planLines[2],"P0 升级\t"+ids[0])==null&&workRows[0].id==ids[0],"change priority");
        using(var next=new Dock()){next.ReloadPlan();Assert(next.planLines.SequenceEqual(planLines),"restart reads persisted changes");}
        using(var menu=new ContextMenuStrip()){
            DailyOption(menu,demo[3]);DailyOption(menu,demo[4]);DailyOption(menu,demo[5]);
            Assert(menu.Items.Count==2&&menu.Items[0].Text.Contains("编辑")&&menu.Items[1].Text.Contains("加入"),"node menus, skips archived");
        }
        using(var f=new PlanEditor(this,null,demo[4])){
            f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-16000,-16000);
            f.Show();Application.DoEvents();
            var search=f.Controls.OfType<TextBox>().OrderBy(x=>x.Top).Last();
            var list=f.Controls.OfType<ListBox>().Single();
            Assert(((Entry)list.SelectedItem).id==ids[4],"adding from node selects the correct thread");
            search.Text="no such thread";
            Assert(!list.Visible&&list.Items.Count==0,"empty search");
            string result=null;
            f.Commit=value=>{result=value;return null;};
            btn(f,"保存").PerformClick();
            Assert(result=="P1 跑回归\t"+ids[4],"filter does not reassign previously chosen thread");
        }
        using(var f=new PlanEditor(this,null,null)){
            f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-16000,-16000);
            f.Show();Application.DoEvents();
            var list=f.Controls.OfType<ListBox>().Single();
            Assert(list.SelectedIndex==-1&&!btn(f,"解除关联").Enabled,"new item starts without unsolicited binding");
        }
        var first=planLines[1];string another="P1 另一项\t"+ids[0];
        Assert(WritePlan(planSource,today,null,another)==null&&workRows.Count(x=>x.id==ids[0])==1,"two items share a linked conversation");
        Assert(WritePlan(planSource,today,planLines[1],null)==null&&PlanTitle(byId[ids[0]])=="另一项","remaining link survives deletion");
        Assert(sent.Count==0,"no app server edits");
    }
}
