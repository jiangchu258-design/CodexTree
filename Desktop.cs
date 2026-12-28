using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using System.Collections.Generic;

partial class Dock {
    HashSet<string> unreadThreads=new HashSet<string>();
    readonly Dictionary<string,int> unreadMarks=new Dictionary<string,int>();
    static readonly System.Drawing.Color unreadColor=C("F04756");

    // The canvas may override the native fork and project hierarchies.
    // Place each unread thread on exactly one visible node in the current view.
    void UpdateUnread(){
        unreadMarks.Clear();
        if(unreadThreads.Count==0)return;
        var listed=cfg.canvas?null:new HashSet<string>(lines.Select(t=>t.id));
        foreach(string id in unreadThreads){
            Entry original;
            if(!byId.TryGetValue(id,out original)||original.archived)continue;
            string target=null;
            if(cfg.canvas){
                Entry local;
                mapById.TryGetValue(id,out local);
                for(var t=local;t!=null;t=t.up){
                    if(index.ContainsKey(t.id)){target=t.id;break;}
                }
                if(target==null){
                    string project=original.project,parent;
                    while(!index.ContainsKey(project)&&upper.TryGetValue(project,out parent))project=parent;
                    if(index.ContainsKey(project))target=project;
                }
            }else{
                for(var t=original;t!=null;t=t.up){
                    if(listed.Contains(t.id)){target=t.id;break;}
                }
                if(target==null&&listed.Contains(original.project))target=original.project;
            }
            if(target==null)continue;
            int count;unreadMarks.TryGetValue(target,out count);unreadMarks[target]=count+1;
        }
    }
    string UnreadHint(string id){
        int count;
        if(!unreadMarks.TryGetValue(id,out count))return "";
        bool own=unreadThreads.Contains(id);
        if(own)count--;
        return (own?"未读 · ":"")+(count>0?"下含 "+count+" 条未读会话 · ":"");
    }
    void UnreadDot(System.Drawing.Graphics g,float x,float y,float r,float rim){
        using(var halo=new System.Drawing.SolidBrush(surface))
        using(var red=new System.Drawing.SolidBrush(unreadColor)){
            float outer=r+rim;
            g.FillEllipse(halo,x-outer,y-outer,2*outer,2*outer);
            g.FillEllipse(red,x-r,y-r,2*r,2*r);
        }
    }
    HashSet<string> activeThreads=new HashSet<string>();
    bool Running(Entry t){return !t.header&&!t.archived&&activeThreads.Contains(t.id);}
    bool Reading {get{return point.StartsWith("content:",StringComparison.Ordinal);}}
    string readerTitle="",readerId="",nextPage;
    void ReadOption(ContextMenuStrip menu,Entry t){
        if(t.header||t.project=="project:unassigned")return;
        menu.Items.Add("查看对话内容",null,(s,e)=>{
            readerTitle=t.name;readerId=t.id;nextPage=null;
            detail.Text="正在读取对话…";RequestPage();
            LayoutDetail();Invalidate();
        });
    }
    void RequestPage(){
        point="content:"+Guid.NewGuid().ToString("N");
        var request=new {token=point,id=readerId,cursor=nextPage};
        if(worker==null||worker.HasExited){detail.Text="连接中，请稍后重新打开";nextPage=null;return;}
        nextPage=null;
        Send("content "+Convert.ToBase64String(Encoding.UTF8.GetBytes(json.Serialize(request))));
        Invalidate();
    }
    void ShowPage(Response m){
        string msg=(m.error??m.text??"暂无文本").Replace("\r\n","\n").Replace("\n","\r\n");
        if(detail.Text=="正在读取对话…")detail.Clear();
        int start=detail.TextLength;
        detail.AppendText((start==0?"":"\r\n\r\n")+msg);
        detail.Select(start,0);detail.ScrollToCaret();
        nextPage=String.IsNullOrEmpty(m.next)?null:m.next;
        Invalidate();
    }

    // Let the desktop own creation. A standalone project/create is not registered in
    // this version of the desktop's local-projects map. Never write its settings.
    bool openingProject;
    HashSet<string> priorProjects;
    DateTime projectDeadline;
    void CreateOption(ContextMenuStrip menu){
        menu.Items.Add("新建 Codex 项目…",null,(s,e)=>BeginInvoke(new Action(CreateProject)))
            .Enabled=!pending&&!openingProject&&host!=IntPtr.Zero;
    }
    static AutomationElement NamedControl(AutomationElement root,ControlType type,params string[] names){
        var namesFilter=names.Select(n=>(Condition)new PropertyCondition(AutomationElement.NameProperty,n)).ToArray();
        return root.FindFirst(TreeScope.Descendants,new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,type),new OrCondition(namesFilter)));
    }
    static bool Creating(AutomationElement root){
        return NamedControl(root,ControlType.Edit,"项目名称","Project name")!=null&&
               NamedControl(root,ControlType.Button,"创建项目","Create project")!=null;
    }
    static bool OpenDialog(IntPtr window){
        var root=AutomationElement.FromHandle(window);
        if(Creating(root))return true;
        var add=NamedControl(root,ControlType.Button,"添加新项目","Add new project","New project");
        if(add==null)return false;
        object pattern;
        if(add.TryGetCurrentPattern(ScrollItemPattern.Pattern,out pattern)){
            ((ScrollItemPattern)pattern).ScrollIntoView();Thread.Sleep(220);
        }
        if(add.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out pattern))
            ((ExpandCollapsePattern)pattern).Expand();
        else if(add.TryGetCurrentPattern(InvokePattern.Pattern,out pattern))
            ((InvokePattern)pattern).Invoke();
        else return false;
        for(int i=0;i<10;i++){
            Thread.Sleep(240);
            if(Creating(root))return true;
        }
        return false;
    }
    void CreateProject(){
        if(openingProject||pending||host==IntPtr.Zero)return;
        var window=host;
        priorProjects=new HashSet<string>(projects.Select(p=>p.id));
        projectDeadline=DateTime.MaxValue;
        openingProject=true;TopMost=false;inFront=false;Hide();BringHost(window);
        ThreadPool.QueueUserWorkItem(delegate{
            bool opened=false;
            try{
                opened=OpenDialog(window);
                if(opened){
                    int absent=0;
                    while(absent<2&&IsWindowVisible(window)){
                        Thread.Sleep(480);
                        absent=Creating(AutomationElement.FromHandle(window))?0:absent+1;
                    }
                }
            }catch(Exception){
                // A desktop update or a closed window can invalidate the UI Automation provider.
                // Restore the canvas and let the normal project refresh reconcile the result.
            }
            if(IsDisposed||!IsHandleCreated)return;
            try{BeginInvoke(new Action(()=>{
                openingProject=false;
                if(!opened)priorProjects=null;
                projectDeadline=DateTime.UtcNow.AddSeconds(15);
                Follow();
                if(opened){
                    CheckNewProject();
                    if(worker!=null&&!worker.HasExited)Send("projects");
                }else FinishChange("未找到 Codex 的新建项目窗口。请展开原生侧边栏及项目区，再试一次。",true);
            }));}catch(InvalidOperationException){}
        });
    }
    void CheckNewProject(){
        if(priorProjects==null||openingProject)return;
        if(DateTime.UtcNow>projectDeadline){priorProjects=null;return;}
        var added=projects.Where(p=>p.id!="project:unassigned"&&!priorProjects.Contains(p.id)).ToList();
        if(added.Count==0)return;
        priorProjects=null;
        if(added.Count==1&&MapVisible)ChooseProject(added[0]);
    }
}
