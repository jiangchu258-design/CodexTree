using System;
using System.Windows.Automation;
using System.Windows.Forms;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Text;
using System.Drawing;

partial class Dock {
    const string Loose="project:unassigned";
    HashSet<string> archivedProjects=new HashSet<string>();
    List<Entry> allGroups=new List<Entry>(),allThreads=new List<Entry>();

    // Retain native membership and all local links so restoration can be lossless.
    void RefreshProjectView(){
        projects=allGroups.Where(p=>p.id==Loose||!archivedProjects.Contains(p.id)).ToList();
        entries=allThreads.Where(t=>t.project==Loose||!archivedProjects.Contains(t.project)).ToList();
        byId=entries.ToDictionary(t=>t.id);
        projectCount=projects.Count(p=>p.id!=Loose);
        branchCount=entries.Count(t=>t.up!=null||t.parentHint.Length!=0);
        RefreshWork();Build();Highlight();
    }
    void SetArchived(string id,bool archive){
        var group=allGroups.FirstOrDefault(g=>g.id==id);
        if(id==Loose||group==null)return;
        if(archive){
            if(!archivedProjects.Add(id))return;
            if(cfg.mapProject==id)cfg.mapProject=null;
        }else if(!archivedProjects.Remove(id))return;
        hover=-1;
        RefreshProjectView();
        if(MapVisible){
            if(archive)FitMap();else ChooseProject(group);
        }
        feedback=archive?"已从工作树收起项目":"已显示项目，原生归档的会话保持归档";
        expires=DateTime.UtcNow.AddSeconds(4);
        Save();Invalidate();
    }
    void RestoreProjectsOption(ContextMenuStrip menu){
        var list=allGroups.Where(g=>g.id!=Loose&&archivedProjects.Contains(g.id)).ToList();
        if(list.Count==0)return;
        var sub=new ToolStripMenuItem("已归档项目  ·  "+list.Count);
        foreach(var g in list){
            string id=g.id;
            sub.DropDownItems.Add("重新显示「"+g.name.Replace("&","&&")+"」",null,(s,e)=>SetArchived(id,false));
        }
        menu.Items.Add(sub);
    }
    void ManageProjectOptions(ContextMenuStrip menu,Entry group){
        if(group.id==Loose)return;
        menu.Items.Add(new ToolStripSeparator());
        var archive=menu.Items.Add("归档项目及会话…",null,
            (s,e)=>BeginInvoke(new Action(()=>RequestArchive(group))));
        archive.Enabled=!pending&&!openingProject;
        archive.ToolTipText="核对清单并确认后将本项目的会话归档至 Codex，保留项目和子项目";
        var remove=menu.Items.Add("删除项目（从 Codex 移除）…",null,
            (s,e)=>BeginInvoke(new Action(()=>RequestRemoval(group))));
        remove.Enabled=host!=IntPtr.Zero&&!pending&&!openingProject;
        remove.ForeColor=night?C("FFA7A1"):C("B7433C");
    }
    string batchToken,batchProject;
    bool ArchiveSelection(Entry group,Entry[] selected){
        var live=projects.FirstOrDefault(g=>g.id==group.id);
        return live!=null&&live.header&&group.id!=Loose&&live.name==group.name
            &&!live.children.Any(Running)
            &&new HashSet<string>(live.children.Where(t=>!t.archived).Select(t=>t.id))
                .SetEquals(selected.Select(t=>t.id));
    }
    bool ReviewArchive(Entry group,Entry[] selected){
        using(var f=new Form{Text="归档项目及会话  ·  1 / 2",StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,
            ShowInTaskbar=false,ClientSize=new Size(510,393),Font=normal,BackColor=surface,ForeColor=ink}){
            var title=new Label{Text="「"+group.name+"」  ·  "+selected.Length+" 条会话",Font=bold,
                AutoEllipsis=true,UseMnemonic=false,Bounds=new Rectangle(19,18,472,28)};
            var list=new ListBox{BackColor=surface,ForeColor=ink,BorderStyle=BorderStyle.FixedSingle,
                HorizontalScrollbar=true,IntegralHeight=false,Bounds=new Rectangle(20,54,470,186)};
            foreach(var t in selected)list.Items.Add(t.name+"   ·   "+t.id.Substring(Math.Max(0,t.id.Length-8)));
            if(selected.Length==0)list.Items.Add("没有未归档会话，仅从工作树隐藏此项目。");
            var info=new Label{Text="只处理该项目直接所属的会话，不包含画布子项目。\r\nCodex 可能同时归档会话启动的子代理。保留原生项目和文件。\r\n重新显示工作树项目不会自动恢复聊天。",Bounds=new Rectangle(18,251,480,77)};
            var next=new Button{Text="下一步",DialogResult=DialogResult.OK,Bounds=new Rectangle(380,339,110,35)};
            var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel,Bounds=new Rectangle(276,339,90,35)};
            if(night){next.FlatStyle=cancel.FlatStyle=FlatStyle.Flat;next.BackColor=cancel.BackColor=soft;}
            f.Controls.AddRange(new Control[]{title,list,info,cancel,next});
            f.AcceptButton=f.CancelButton=cancel;f.ActiveControl=cancel;
            return f.ShowDialog(this)==DialogResult.OK;
        }
    }
    void RequestArchive(Entry group){
        if(pending||openingProject||group.id==Loose)return;
        var selected=group.children.Where(t=>!t.archived).ToArray();
        if(!ArchiveSelection(group,selected)){
            FinishChange("项目正在运行或会话列表已变化，请稍后再试。",true);return;
        }
        if(!ReviewArchive(group,selected))return;
        string impact=selected.Length==0?"项目没有未归档会话，将仅在工作树中隐藏。":
            "将在 Codex 归档清单中的 "+selected.Length+" 条会话，并从工作树隐藏该项目。";
        if(!Confirm("最后确认  ·  2 / 2","确认归档「"+group.name+"」？\r\n\r\n"+impact+
            "\r\n不会移除 Codex 项目。操作中途失败时，已归档的对话不会自动回滚。"))return;
        SubmitArchive(group,selected);
    }
    void SubmitArchive(Entry group,Entry[] selected){
        if(pending||openingProject)return;
        if(!ArchiveSelection(group,selected)||worker==null||worker.HasExited){
            FinishChange("会话清单、运行状态或本机连接已变化，未执行归档。请重新确认。",true);return;
        }
        batchToken=Guid.NewGuid().ToString("N");batchProject=group.id;
        var data=new {token=batchToken,project=group.id,name=group.name,confirmed=true,
            threads=selected.Select(t=>t.id).ToArray()};
        pending=true;feedback="正在向 Codex 提交 "+selected.Length+" 条会话…";
        expires=DateTime.UtcNow.AddSeconds(90+25*selected.Length);
        Send("project-archive "+Convert.ToBase64String(Encoding.UTF8.GetBytes(json.Serialize(data))));
        if(!pending)batchToken=batchProject=null;
        Invalidate();
    }
    void ArchiveResponse(Response m){
        if(batchToken==null||m.batch!=batchToken)return;
        string id=batchProject;batchToken=batchProject=null;
        if(!m.failed)SetArchived(id,true);
        FinishChange(m.notice,m.failed);
    }
    bool RemovalTarget(Entry group){
        return group.header&&group.id!=Loose&&!String.IsNullOrWhiteSpace(group.name)
            &&allGroups.Count(g=>g.name==group.name)==1
            &&projects.Any(g=>g.id==group.id&&g.name==group.name&&!g.children.Any(Running));
    }
    void RequestRemoval(Entry group){
        if(pending||openingProject||host==IntPtr.Zero)return;
        if(!RemovalTarget(group)){
            FinishChange("项目重名、已变化或存在运行中的会话，暂不能移除。请在 Codex 中核对。",true);return;
        }
        if(!Confirm("从 Codex 移除项目",
            "确认从 Codex 移除「"+group.name+"」？\r\n\r\n当前显示 "+group.children.Count+
            " 条会话。将执行原生「移除项目」，可能影响聊天归属和可见性，无法通过工作树的归档功能撤销。\r\n\r\n不会删除磁盘文件或操作画布上的子项目。"))return;
        if(!RemovalTarget(group)||host==IntPtr.Zero||openingProject||pending)return;
        IntPtr window=host;
        priorProjects=null;
        openingProject=true;TopMost=false;inFront=false;Hide();BringHost(window);
        ThreadPool.QueueUserWorkItem(delegate{
            bool invoked=false;
            try{
                invoked=NativeRemove(window,group.name,true);
                if(invoked){
                    Thread.Sleep(650);
                    for(int i=0;i<300&&IsWindowVisible(window);i++){
                        var root=AutomationElement.FromHandle(window);
                        if(NamedControl(root,ControlType.Button,"取消","Cancel","关闭对话框","Close dialog")==null)break;
                        Thread.Sleep(450);
                    }
                }
            }catch(Exception){ /* Never retry a potentially committed operation. */ }
            if(IsDisposed||!IsHandleCreated)return;
            try{BeginInvoke(new Action(()=>{
                openingProject=false;Follow();
                if(worker!=null&&!worker.HasExited)Send("projects");
                if(!invoked)FinishChange("未能核实原生项目操作，请在 Codex 侧栏核对项目名称和状态。未自动重试。",true);
            }));}catch(InvalidOperationException){}
        });
    }

    // Only a single, exact, expanded local-project menu can supply the action.
    static bool NativeRemove(IntPtr window,string name,bool commit){
        var root=AutomationElement.FromHandle(window);
        var buttons=root.FindAll(TreeScope.Descendants,new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
            new OrCondition(new PropertyCondition(AutomationElement.NameProperty,name+" 的项目操作"),
                            new PropertyCondition(AutomationElement.NameProperty,"Project actions for "+name))));
        if(buttons.Count!=1||!buttons[0].Current.IsEnabled)return false;
        var button=buttons[0];
        var toggle=(ExpandCollapsePattern)button.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        if(toggle.Current.ExpandCollapseState!=ExpandCollapseState.Collapsed)return false;
        object scroll;
        if(button.Current.IsOffscreen&&button.TryGetCurrentPattern(ScrollItemPattern.Pattern,out scroll)){
            ((ScrollItemPattern)scroll).ScrollIntoView();Thread.Sleep(250);
        }
        if(NamedControl(root,ControlType.MenuItem,"移除项目","Remove project")!=null)return false;
        bool submitted=false;
        try{
            toggle.Expand();
            for(int i=0;i<10;i++){
                Thread.Sleep(140);
                if(toggle.Current.ExpandCollapseState!=ExpandCollapseState.Expanded)continue;
                var action=NamedControl(root,ControlType.MenuItem,"移除项目","Remove project");
                if(action==null||!action.Current.IsEnabled)continue;
                var menu=TreeWalker.ControlViewWalker.GetParent(action);
                if(menu==null||NamedControl(menu,ControlType.MenuItem,"本地项目设置","Local project settings")==null)continue;
                if(toggle.Current.ExpandCollapseState!=ExpandCollapseState.Expanded)return false;
                if(!commit)return true;
                if(GetForegroundWindow()!=window||!IsWindowVisible(window))return false;
                string label=button.Current.Name;
                if(label!=name+" 的项目操作"&&label!="Project actions for "+name)return false;
                ((InvokePattern)action.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                submitted=true;
                return true;
            }
            return false;
        }finally{
            if(!submitted&&toggle.Current.ExpandCollapseState==ExpandCollapseState.Expanded)toggle.Collapse();
        }
    }
}
