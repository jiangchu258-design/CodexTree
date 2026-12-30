using System;
using System.Text;
using System.Windows.Automation;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;

partial class Dock {
    // Fork metadata always stays in Entry.parent. Only the canvas copies use custom up/children.
    readonly Dictionary<string,Entry> mapById=new Dictionary<string,Entry>();
    readonly List<Entry> mapLines=new List<Entry>();
    Dictionary<string,string> Links {
        get{if(cfg.links==null)cfg.links=new Dictionary<string,string>();return cfg.links;}
    }
    bool CanParent(Entry child,Entry parent){
        if(parent==null)return true;
        if(parent.header)return parent.id==child.project;
        if(child.project!=parent.project)return false;
        for(var p=parent;p!=null;p=p.up)if(p.id==child.id)return false;
        return true;
    }
    void LocalTree(Entry group){
        mapLines.Clear();
        foreach(var t in group.children){
            mapById[t.id]=new Entry{id=t.id,name=t.name,title=t.title,order=t.order,project=t.project,
                updated=t.updated,parent=t.parent,archived=t.archived,parentHint=t.parentHint};
        }
        foreach(var t in group.children.Select(c=>mapById[c.id]).OrderBy(e=>Links.ContainsKey(e.id)?1:0)){
            string parent;Entry up;
            if(!Links.TryGetValue(t.id,out parent) || (parent!=""&&!mapById.ContainsKey(parent)))parent=t.parent;
            if(String.IsNullOrEmpty(parent)||!mapById.TryGetValue(parent,out up)||!CanParent(t,up))continue;
            up.children.Add(t);t.up=up;
        }
        if(fold.Contains(group.id))return;
        var stack=new Stack<Entry>(group.children.Select(c=>mapById[c.id]).Where(t=>t.up==null)
            .OrderBy(t=>t.children.Count>0).ThenByDescending(t=>t.order));
        while(stack.Count>0){
            var t=stack.Pop();t.depth=t.up==null?0:t.up.depth+1;mapLines.Add(t);
            if(!fold.Contains(t.id))foreach(var child in t.children.OrderByDescending(c=>c.order))stack.Push(child);
        }
    }
    bool Reparent(string id,string parent){
        Entry t,p=null;
        if(!mapById.TryGetValue(id,out t))return false;
        if(parent!=null&&parent!=""&&(!mapById.TryGetValue(parent,out p)||!CanParent(t,p)))return false;
        if(parent==null||parent==t.parent)Links.Remove(id);
        else Links[id]=parent;
        fold.Remove(t.project);
        RebuildMap();
        if(mapById.TryGetValue(id,out t))for(var a=t.up;a!=null;a=a.up)fold.Remove(a.id);
        Build();FocusProject(t.project);Changed();return true;
    }
    string ClipName(Entry t){
        var text=t.name.Replace("&","&&");
        return text.Length<=32?text:text.Substring(0,31)+"…";
    }
    Entry moving,dropTarget;
    Point pointer;
    void DragLink(Graphics g){
        if(moving==null||!moved||cam==null)return;
        Node n;if(!index.TryGetValue(moving.id,out n))return;
        var start=new PointF(Center.X+(n.box.Left-cam.x)*cam.zoom,Center.Y+(n.mid-cam.y)*cam.zoom);
        using(var p=new Pen(dropTarget==null?dim:green,2f)){
            p.DashStyle=System.Drawing.Drawing2D.DashStyle.Dash;
            g.DrawLine(p,start,pointer);
            if(dropTarget!=null&&index.TryGetValue(dropTarget.id,out n)){
                var r=n.box;p.DashStyle=System.Drawing.Drawing2D.DashStyle.Solid;
                using(var path=Round(Center.X+(r.Left-cam.x)*cam.zoom-3,Center.Y+(r.Top-cam.y)*cam.zoom-3,
                    r.Width*cam.zoom+6,r.Height*cam.zoom+6,Math.Min(12,cam.zoom*20)))g.DrawPath(p,path);
            }
        }
    }
    bool pending;
    string feedback="";
    DateTime expires;
    void SendChange(string action,Entry t,string value,string expected,string expectedRevision=null){
        if(pending)return;
        if(worker==null||worker.HasExited){FinishChange("本机连接已断开，请稍后重试。",true);return;}
        if(action=="archive"){
            if(WorkRunning(t)){FinishChange("会话或侧聊仍在运行，请结束后再归档。",true);return;}
            archiveToken=Guid.NewGuid().ToString("N");archiveId=t.id;expected=t.title;
        }
        var payload=new {action=action,id=t.id,value=value,expectedName=expected,fromProject=t.project,expectedRevision=expectedRevision,archiveToken=action=="archive"?archiveToken:null};
        pending=true;feedback="正在提交至 Codex…";expires=DateTime.UtcNow.AddSeconds(70);
        Send("change "+Convert.ToBase64String(Encoding.UTF8.GetBytes(json.Serialize(payload))));
        Invalidate();
    }
    void FinishChange(string notice,bool failed){
        archiveToken=archiveId=null;
        pending=false;feedback=notice;expires=DateTime.UtcNow.AddSeconds(failed?9:4);
        Invalidate();
        if(failed)MessageBox.Show(this,notice,"CodexTree",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    bool Confirm(string title,string message){
        return MessageBox.Show(this,message,title,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2)==DialogResult.OK;
    }
    void RenameProject(Entry project){RenameItem(project,true);}
    void RenameItem(Entry project,bool isProject){
        string previous=isProject?project.name:(project.title??"");
        using(var f=new Form{Text=isProject?"修改 Codex 项目名称":"修改 Codex 会话名称",StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,
            ShowInTaskbar=false,ClientSize=new Size(395,152),Font=normal,BackColor=surface,ForeColor=ink}){
            var info=new Label{Text=isProject?"更改将同步到 Codex，不会重命名磁盘目录。":"更改将同步到原生会话，聊天内容保持不变。",AutoSize=true,Location=new Point(17,16)};
            var box=new TextBox{BackColor=surface,ForeColor=ink,Text=previous,MaxLength=100,Location=new Point(20,49),Width=353};
            var ok=new Button{Text="确认改名",DialogResult=DialogResult.OK,Bounds=new Rectangle(270,97,103,33)};
            var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel,Bounds=new Rectangle(173,97,87,33)};
            if(night){ok.FlatStyle=cancel.FlatStyle=FlatStyle.Flat;ok.BackColor=cancel.BackColor=soft;}
            f.Controls.AddRange(new Control[]{info,box,ok,cancel});f.CancelButton=cancel;f.AcceptButton=ok;
            f.Shown+=(s,e)=>{box.SelectAll();box.Focus();};
            if(f.ShowDialog(this)==DialogResult.OK&&box.Text.Trim()!=""&&box.Text.Trim()!=previous)
                SendChange(isProject?"rename":"title",project,box.Text.Trim(),previous);
        }
    }
    // WinForms may still use the dropdown while unwinding Closed (including modal dialogs).
    // Keep one root per window. Replace the items only when opening the next menu.
    sealed class NightColors:ProfessionalColorTable {
        public override Color ToolStripDropDownBackground {get{return C("252D39");}}
        public override Color MenuItemSelected {get{return C("354A50");}}
        public override Color MenuItemBorder {get{return C("456257");}}
        public override Color MenuBorder {get{return C("455363");}}
        public override Color ImageMarginGradientBegin {get{return ToolStripDropDownBackground;}}
        public override Color ImageMarginGradientMiddle {get{return ToolStripDropDownBackground;}}
        public override Color ImageMarginGradientEnd {get{return ToolStripDropDownBackground;}}
        public override Color SeparatorDark {get{return MenuBorder;}}
        public override Color SeparatorLight {get{return MenuBorder;}}
    }
    sealed class NightRenderer:ToolStripProfessionalRenderer {
        public NightRenderer():base(new NightColors()){RoundedEdges=false;}
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
            e.TextColor=e.Item.Enabled?C("E9EDF4"):C("91A0AF");
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e){
            e.ArrowColor=C("CBD6E3");base.OnRenderArrow(e);
        }
    }
    sealed class MenuHost:IDisposable {
        static readonly NightRenderer dark=new NightRenderer();
        public bool Night;
        readonly ContextMenuStrip popup=new ContextMenuStrip();
        public MenuHost(){
            popup.Padding=new Padding(3,6,3,6);
            popup.Opened+=(s,e)=>RoundWindow(popup,12);
        }
        public ContextMenuStrip Prepare(bool icons=true,bool checks=false){
            if(popup.Visible)popup.Close();
            while(popup.Items.Count>0){
                var item=popup.Items[0];popup.Items.RemoveAt(0);item.Dispose();
            }
            if(Night)popup.Renderer=dark;else popup.RenderMode=ToolStripRenderMode.ManagerRenderMode;
            popup.ShowImageMargin=icons;popup.ShowCheckMargin=checks;
            return popup;
        }
        public void Dispose(){popup.Dispose();}
    }
    readonly MenuHost menus=new MenuHost();
    void TodoOption(ContextMenuStrip menu,Entry entry){
        string id=entry.id;
        TaskOptions(menu,entry);
        DailyOption(menu,entry);
        if(cfg.finishedPins==null||!cfg.finishedPins.Contains(id)){
            menu.Items.Add(todos.Contains(id)?"取消图钉待办":"设为待办",null,(s,e)=>{
                if(!todos.Remove(id))todos.Add(id);
                RefreshTasks();
            });
        }
        menu.Items.Add(new ToolStripSeparator());
    }
    void BranchOption(ContextMenuStrip menu,Entry t){
        if(t.header||string.IsNullOrEmpty(t.parent))return;
        menu.Items.Add("查看原始分叉点",null,(s,e)=>{
            point=t.id;detail.Text="正在比对轮次…";LayoutDetail();Invalidate();Send("point "+t.id);
        });
    }
    Dictionary<string,string> readRevisions=new Dictionary<string,string>();
    void ReadStateOption(ContextMenuStrip menu,Entry t){
        if(t.header||t.archived)return;
        string revision;readRevisions.TryGetValue(t.id,out revision);
        bool unread=unreadThreads.Contains(t.id);
        menu.Items.Add(unread?"标记为已读":"标记为未读",null,(s,e)=>{
            SendChange("readState",t,unread?"read":"unread",null,revision);
        }).Enabled=!pending&&!string.IsNullOrEmpty(revision);
    }
    void NodeMenu(Node n,Point location){
        var m=menus.Prepare(false);m.Font=normal;
        TodoOption(m,n.data);ReadStateOption(m,n.data);ReadOption(m,n.data);
        var t=n.data;
        if(t.header){
            ProjectOptions(m,t);
            m.Items.Add("聚焦此项目",null,(s,e)=>ChooseProject(t));
            m.Items.Add("修改项目名称…",null,(s,e)=>RenameProject(t)).Enabled=!pending&&t.id!="project:unassigned";
            var open=new ToolStripMenuItem("打开项目内会话");
            foreach(var entry in t.children){
                var item=entry;
                open.DropDownItems.Add(ClipName(item),null,(s,e)=>Send("open "+item.id));
            }
            open.Enabled=t.children.Count>0;m.Items.Add(open);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("恢复本项目原始分支…",null,(s,e)=>{
                if(!Confirm("恢复原始分支","清除本项目的自定义连线，按真实 Fork 显示？"))return;
                foreach(var a in t.children)Links.Remove(a.id);
                Build();FitMap();Changed();
            }).Enabled=t.children.Any(a=>Links.ContainsKey(a.id));
            ManageProjectOptions(m,t);
        }else{
            m.Items.Add("修改会话名称…",null,(s,e)=>RenameItem(t,false)).Enabled=!pending;
            m.Items.Add("打开原生会话",null,(s,e)=>Send("open "+t.id));
            BranchOption(m,t);
            var parents=new ToolStripMenuItem("调整上级（仅画布）");
            parents.DropDownItems.Add("移到项目根节点",null,(s,e)=>Reparent(t.id,"")).Enabled=t.up!=null;
            parents.DropDownItems.Add("恢复原始分支",null,(s,e)=>Reparent(t.id,null)).Enabled=Links.ContainsKey(t.id);
            parents.DropDownItems.Add(new ToolStripSeparator());
            foreach(var entry in mapById.Values.Where(x=>CanParent(t,x)&&x!=t.up)){
                var candidate=entry;
                parents.DropDownItems.Add(ClipName(candidate),null,(s,e)=>Reparent(t.id,candidate.id));
            }
            m.Items.Add(parents);
            m.Items.Add(new ToolStripSeparator());
            var destinations=new ToolStripMenuItem("移动到 Codex 项目…");
            foreach(var g in projects.Where(p=>p.id!=t.project&&p.id!="project:unassigned")){
                var dest=g;
                destinations.DropDownItems.Add(ClipName(dest),null,(s,e)=>{
                    if(Confirm("移动会话","将「"+t.name+"」移动到「"+dest.name+"」？\n\n仅移动这条会话，子节点保留原归属。此操作将同步到 Codex。"))
                        SendChange("move",t,dest.id,dest.name);
                });
            }
            destinations.Enabled=!pending&&destinations.DropDownItems.Count>0;m.Items.Add(destinations);
            string verb=t.archived?"恢复会话":"归档会话";
            m.Items.Add(verb+"…",null,(s,e)=>{
                string msg=t.archived?"恢复到 Codex 未归档列表？":"确认在 Codex 归档这条会话？\n请先确认任务已结束。Codex 也可能归档由它启动的子代理会话。\n若会话被占用，核对后会通过原生侧栏归档。";
                if(Confirm(verb,"「"+t.name+"」\n\n"+msg))SendChange(t.archived?"restore":"archive",t,"","");
            }).Enabled=!pending;
        }
        m.Show(this,location);
    }

    string archiveToken,archiveId;
    void DesktopArchive(Response m){
        if(!pending||archiveToken==null||m.archiveToken!=archiveToken||m.desktopArchive!=archiveId)return;
        archiveToken=archiveId=null; // Consume the confirmed request once, including rejected matches.
        Entry t;
        if(host==IntPtr.Zero||openingProject||DateTime.UtcNow>=expires||string.IsNullOrWhiteSpace(m.mainTitle)
            ||!byId.TryGetValue(m.desktopArchive,out t)||t.archived||t.title!=m.mainTitle||WorkRunning(t)
            ||allThreads.Count(x=>x.name==m.mainTitle||x.title==m.mainTitle)!=1){
            FinishChange("会话已变化、正在运行或存在重名，已停止归档。请刷新核对。",true);return;
        }
        var fg=GetForegroundWindow();int pid;GetWindowThreadProcessId(fg,out pid);
        if(fg!=host&&pid!=ourPid){
            FinishChange("Codex 已切到后台，未执行原生归档。请回到画布后重试。",true);return;
        }
        IntPtr window=host;
        openingProject=true;TopMost=false;inFront=false;Hide();BringHost(window);
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            bool submitted=false;
            string problem="无法核实原生归档结果，请在 Codex 中核对。";
            try{
                System.Threading.Thread.Sleep(180);
                submitted=InvokeArchive(window,m.mainTitle,true,out problem);
                if(submitted){
                    // Leave any native confirmation to the user. Never click a generic OK button.
                    System.Threading.Thread.Sleep(500);
                    for(int i=0;i<80&&GetForegroundWindow()==window;i++){
                        var root=AutomationElement.FromHandle(window);
                        if(NamedControl(root,ControlType.Button,"取消","Cancel","关闭对话框","Close dialog")==null)break;
                        System.Threading.Thread.Sleep(400);
                    }
                }
            }catch(Exception){problem="Codex 侧栏控件已变化，请先核对归档结果。未重复提交。";}
            if(IsDisposed||!IsHandleCreated)return;
            try{BeginInvoke(new Action(()=>{
                openingProject=false;
                if(submitted&&worker!=null&&!worker.HasExited){
                    feedback="正在核对 Codex 归档结果…";
                    Send("verify-archive "+m.desktopArchive);
                }else{
                    FinishChange(problem,true);
                }
                Follow();
            }));}catch(InvalidOperationException){}
        });
    }

    // Pinned chats are direct list items. Project chats have a draggable Group in between.
    // Do not search arbitrary ancestors: another list can contain a button with the same title.
    static bool IsArchiveRow(AutomationElement row,TreeWalker walk){
        if(!(" "+row.Current.ClassName+" ").Contains(" sidebar-item "))return false;
        var item=walk.GetParent(row);
        if(item!=null&&item.Current.ControlType==ControlType.Group){
            if(!(" "+item.Current.ClassName+" ").Contains(" cursor-grab "))return false;
            item=walk.GetParent(item);
        }
        if(item==null||item.Current.ControlType!=ControlType.ListItem)return false;
        var list=walk.GetParent(item);
        return list!=null&&list.Current.ControlType==ControlType.List;
    }
    static AutomationElement ArchiveButton(AutomationElement root,string title,out string problem){
        problem="在 Codex 侧栏没有找到该会话。请展开对应项目，确认能看到这条对话后重试。";
        if(string.IsNullOrWhiteSpace(title))return null;
        var button=new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button);
        var rows=root.FindAll(TreeScope.Descendants,new AndCondition(button,
            new PropertyCondition(AutomationElement.NameProperty,title)));
        var walk=TreeWalker.ControlViewWalker;
        AutomationElement found=null;
        foreach(AutomationElement row in rows){
            if(!(" "+row.Current.ClassName+" ").Contains(" sidebar-item "))continue;
            // A project may have exactly the same name as a chat. Only skip a proven project row.
            var parent=walk.GetParent(row);
            if(parent!=null&&parent.Current.ControlType==ControlType.Group&&parent.Current.ClassName=="contents"&&
               row.FindFirst(TreeScope.Children,new AndCondition(button,new OrCondition(
                   new PropertyCondition(AutomationElement.NameProperty,title+" 的项目操作"),
                   new PropertyCondition(AutomationElement.NameProperty,"Project actions for "+title))))!=null)continue;
            if(found!=null){
                problem="Codex 侧栏有多条同名记录，已停止归档。请在原生侧栏核对。";
                return null;
            }
            found=row;
        }
        if(found==null)return null;
        problem="该会话在原生侧栏中的布局或按钮状态已变化，未执行归档。";
        if(!IsArchiveRow(found,walk)||!found.Current.IsEnabled)return null;
        var buttons=found.FindAll(TreeScope.Children,new AndCondition(button,new OrCondition(
            new PropertyCondition(AutomationElement.NameProperty,"归档聊天"),
            new PropertyCondition(AutomationElement.NameProperty,"Archive chat"))));
        if(buttons.Count!=1||!buttons[0].Current.IsEnabled)return null;
        return buttons[0];
    }
    static bool InvokeArchive(IntPtr window,string name,bool commit,out string problem){
        var root=AutomationElement.FromHandle(window);
        var action=ArchiveButton(root,name,out problem);
        object pattern;
        if(action==null||!action.TryGetCurrentPattern(InvokePattern.Pattern,out pattern))return false;
        if(!commit)return true;
        const string background="Codex 已切到后台，未执行原生归档。";
        if(GetForegroundWindow()!=window||!IsWindowVisible(window)||IsIconic(window)){
            problem=background;return false;
        }
        if(action.Current.IsOffscreen){
            problem="归档按钮在可见范围外，请先把会话滚动到 Codex 侧栏的可见位置。";
            object scroll;
            if(!action.TryGetCurrentPattern(ScrollItemPattern.Pattern,out scroll))return false;
            ((ScrollItemPattern)scroll).ScrollIntoView();
            for(int i=0;i<10&&action.Current.IsOffscreen;i++)System.Threading.Thread.Sleep(80);
        }
        // Scroll can recycle a row. Match the exact title and its own archive button again.
        action=ArchiveButton(root,name,out problem);
        if(action==null||!action.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)||
           TreeWalker.ControlViewWalker.GetParent(action).Current.Name!=name)return false;
        if(action.Current.IsOffscreen){
            problem="归档按钮仍不可见，请在 Codex 侧栏核对会话位置。";return false;
        }
        if(GetForegroundWindow()!=window){problem=background;return false;}
        // After dispatch even an automation error can mean the row has already disappeared.
        // In that case only read the result by ID. Never send the command a second time.
        try{((InvokePattern)pattern).Invoke();}catch(ElementNotAvailableException){}
        catch(System.Runtime.InteropServices.COMException){}
        return true;
    }
}
