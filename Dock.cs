using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Automation;
using System.Threading;
using Timer=System.Windows.Forms.Timer;

class Entry {
    public string id{get;set;} public string title{get;set;} public string name{get;set;}
    public string parent{get;set;} public bool archived{get;set;} public long updated{get;set;}
    public List<Entry> children=new List<Entry>();
    public string project{get;set;}
    public int? sideCount{get;set;}
    public bool header;
    public string parentHint="";
    public Entry up;
    public int depth,order;public bool more;

}
class Response {
    public string localVersion{get;set;}
    public Dictionary<string,string> waiting{get;set;}
    public Dictionary<string,string> sideTitles{get;set;}
    public Dictionary<string,long> started{get;set;}
    public string[] finished{get;set;}
    public string pairToken{get;set;} public string parentId{get;set;}
    public string mainTitle{get;set;} public string sideTitle{get;set;}
    public string anchor{get;set;} public bool exact{get;set;} public bool repeated{get;set;} public string beforeAnchor{get;set;} public string afterAnchor{get;set;}
    public string focusToken{get;set;} public string target{get;set;}
    public string sideToken{get;set;} public string selectedSide{get;set;}
    public Entry[] sides{get;set;}
    public string desktopArchive{get;set;}
    public string archiveToken{get;set;}
    public string openToken{get;set;}
    public Dictionary<string,string> sideParents{get;set;}
    public string[] sideUnread{get;set;}
    public string[] unread{get;set;}
    public Dictionary<string,string> revisions{get;set;}
    public string[] running{get;set;}
    public string text{get;set;} public string next{get;set;}
    public string batch{get;set;}
    public string notice{get;set;} public bool failed{get;set;}
    public Entry[] projects{get;set;} public string warning{get;set;}
    public Entry[] rows{get;set;} public int missing{get;set;} public string error{get;set;}
    public string point{get;set;} public int turn{get;set;} public string q{get;set;} public string a{get;set;}
}
class Settings {
    public int planVisibleRows{get;set;}
    public int workspaceWidth{get;set;}
    public string[] finishedDaily{get;set;}
    public string[] finishedPins{get;set;}
    public string orderDay{get;set;}
    public string[] dayOrder{get;set;}
    public bool miniFolded{get;set;}
    public bool workCollapsed{get;set;}
    public WorkFold foldedWorkGroups{get;set;}
    public bool maximized{get;set;}
    public int frogSize{get;set;} public int frogOpacity{get;set;}
    public int? frogX{get;set;} public int? frogY{get;set;}
    public string[] archivedProjects{get;set;}
    public string[] todos{get;set;}
    public string accent{get;set;}
    public string lastPlaced{get;set;}
    public Dictionary<string,string> projectParents{get;set;}
    public Dictionary<string,BoardAnchor> projectLocations{get;set;}
    public Camera board{get;set;}
    public bool detached{get;set;} public int dragX{get;set;} public int dragY{get;set;}
    public int windowWidth{get;set;} public int windowHeight{get;set;}
    public Dictionary<string,string> links{get;set;}
    public bool canvas{get;set;}
    public string mapProject{get;set;}
    public Dictionary<string,Camera> views{get;set;}
    public string[] folded{get;set;} public int scroll{get;set;} public bool archive{get;set;}
    public bool slim{get;set;}
}
partial class Dock : Form {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w,out RECT r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr w,int key,out RECT r,int cb);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] static extern int Cloaked(IntPtr w,int key,out int v,int cb);
    struct RECT {public int l,t,r,b;}
    static string dir=AppDomain.CurrentDomain.BaseDirectory, state=Path.Combine(dir,"state.json");
    static JavaScriptSerializer json=new JavaScriptSerializer(){MaxJsonLength=16000000};
    static Color C(string hex){return ColorTranslator.FromHtml("#"+hex);}
    Color ink=C("252C2A"), dim=C("6C7674"),green=C("087654"),border=C("E3E8E5"),pale=C("DCF4E8");
    Font normal=new Font("Microsoft YaHei UI", 9.5f), small=new Font("Microsoft YaHei UI",8.5f),
        bold=new Font("Microsoft YaHei UI",10,FontStyle.Bold), head=new Font("Microsoft YaHei UI",12,FontStyle.Bold);
    Timer tick=new Timer(){Interval=160},save=new Timer(){Interval=320};
    Settings cfg=new Settings();
    Color todoFill=C("FFE9D4"),todoEdge=C("E9B88C"),todoHover=C("FFE1C4");
    HashSet<string> todos=new HashSet<string>();
    HashSet<string> fold=new HashSet<string>();
    List<Entry> entries=new List<Entry>(), lines=new List<Entry>();
    Dictionary<string,Entry> byId=new Dictionary<string,Entry>();
    Process worker;
    bool badgeOnly;
    IntPtr host;
    string cli="", current="", document="", status="正在连接本机会话…", point="", tooltip="";
    bool querying=false, inFront=false, overlay=false, connected=false;
    int ticks=0,hover=-1,offset=0,grab=-1,branchCount=0,projectCount=0;
    List<Entry> projects=new List<Entry>();
    const int top=80, bottom=42, row=39;
    TextBox detail=new TextBox(){Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
        BorderStyle=BorderStyle.None,BackColor=Color.White,Visible=false,WordWrap=true};
    ToolTip tips=new ToolTip(){InitialDelay=530,ReshowDelay=250,AutoPopDelay=8000,ShowAlways=true};
    protected override bool ShowWithoutActivation { get{return true;} }
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr w,int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr w,out int pid);
    static EventWaitHandle wake;
    static int ourPid=Process.GetCurrentProcess().Id;
    bool firstLaunch=true;
    static void BringHost(IntPtr w){
        if(w==IntPtr.Zero)return;
        if(IsIconic(w))ShowWindowAsync(w,9);
        SetForegroundWindow(w);
    }
    static void Relaunch(){
        foreach(var name in new[]{"ChatGPT","Codex"})
        foreach(var p in Process.GetProcessesByName(name))using(p){
            try{
                var w=p.MainWindowHandle;
                if(w==IntPtr.Zero||p.MainModule.FileName.IndexOf(@"\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)<0)continue;
                BringHost(w);return;
            }catch{}
        }
    }
    [STAThread] static void Main(string[] args){
        bool startup=args.Contains("--startup");
        SetProcessDPIAware();
        using(var single=new Mutex(true,@"Local\CodexTree.Desk.V1",out created)){
            wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CodexTree.Show.V1");
            if(!created){if(!startup){Relaunch();wake.Set();}return;}
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            var d=new Dock();d.firstLaunch=!startup;var h=d.Handle;d.AttachFrog();d.tick.Start();Application.Run();
            GC.KeepAlive(d);
        }
    }
    static bool created;
    public Dock(){
        Text="CodexTree · 会话树";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
        SetStyle(ControlStyles.StandardClick|ControlStyles.StandardDoubleClick,true);
        DoubleBuffered=true;BackColor=Color.White;StartPosition=FormStartPosition.Manual;
        foreach(string f in new[]{state,state+".bak"}){
            try { cfg=json.Deserialize<Settings>(File.ReadAllText(f));if(cfg!=null)break; }catch{}
        }
        if(cfg==null)cfg=new Settings();
        int previous=Array.IndexOf(legacy,cfg.accent);
        ApplyAccent(previous<0?cfg.accent:accents[previous]);
        archivedProjects=new HashSet<string>(cfg.archivedProjects??new string[0]);
        todos=new HashSet<string>(cfg.todos??new string[0]);
        fold=new HashSet<string>(cfg.folded??new string[0]);offset=Math.Max(0,cfg.scroll);
        if(cfg.views==null)cfg.views=new Dictionary<string,Camera>();
        Disposed+=(s,e)=>menus.Dispose();
        detail.Font=normal;detail.ForeColor=ink;Controls.Add(detail);
        tick.Tick+=(s,e)=>Follow();save.Tick+=(s,e)=>Save();
        FormClosing+=(s,e)=>{
            if(!exiting&&frog!=null&&e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;
                if(!cfg.slim)Slim();
                return;
            }
            tick.Stop();CloseQuick();if(frog!=null)frog.Dispose();Save();Stop();tips.Dispose();ReleaseMap();Application.ExitThread();};
        UpdateCorners();
        Resize+=(s,e)=>{UpdateCorners();if(connected)Clamp();LayoutDetail();ResizeMap();Invalidate();};
        KeyPreview=true;KeyDown+=(s,e)=>{
            focusToken=null;
            if(e.Control&&e.KeyCode==Keys.F&&point==""){ShowSearch();e.SuppressKeyPress=true;return;}
            if(sideParent!=null && e.KeyCode==Keys.Escape){CloseSides();e.SuppressKeyPress=true;return;}
            if(e.Control&&e.KeyCode==Keys.L){ToggleArchive();e.SuppressKeyPress=true;}
            if(MapVisible && e.Control && e.KeyCode==Keys.D0){FitMap();Changed();e.SuppressKeyPress=true;}
            if(e.KeyCode==Keys.Escape){if(point!="")ClosePoint();else if(MaxCanvas)ToggleMax();else Slim();}};
    }
    bool exiting;
    void Quit(){exiting=true;Close();}
    // Setup posts this private message only to the verified CodexTree window.
    protected override void WndProc(ref Message m){
        if(m.Msg==0x8352){Quit();return;}
        base.WndProc(ref m);
    }
    void Changed(){save.Stop();save.Start();Invalidate();}
    DateTime backupDay;
    void BackupView(){
        if(backupDay==DateTime.Today||!File.Exists(state))return;
        try{
            // Rotate a week of last-known-good settings; a corrupt file never overwrites a backup.
            string prior=File.ReadAllText(state);
            if(json.Deserialize<Settings>(prior)==null)return;
            var folder=Path.Combine(dir,"layout-backups");Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"state-"+(int)DateTime.Today.DayOfWeek+".json");
            if(!File.Exists(file)||File.GetLastWriteTime(file).Date!=DateTime.Today)
                File.WriteAllText(file,prior,Encoding.UTF8);
            backupDay=DateTime.Today;
        }catch{backupDay=DateTime.Today.AddDays(-1);}
    }
    void Save(){
        save.Stop();cfg.archivedProjects=archivedProjects.ToArray();cfg.todos=todos.ToArray();cfg.folded=fold.ToArray();cfg.scroll=offset;
        try{
            BackupView();
            File.WriteAllText(state+".tmp",json.Serialize(cfg),Encoding.UTF8);
            if(File.Exists(state)) File.Replace(state+".tmp",state,state+".bak");
            else File.Move(state+".tmp",state);
        }catch{status="状态保存失败";Invalidate();}
    }
    void FindHost(){
        var focus=GetForegroundWindow();
        IntPtr best=IntPtr.Zero;string path="";
        foreach(string name in new[]{"ChatGPT","Codex"}){
            foreach(var p in Process.GetProcessesByName(name))using(p){
                try{
                    IntPtr w=p.MainWindowHandle;if(w==IntPtr.Zero)continue;
                    string exe=p.MainModule.FileName;
                    if(exe.IndexOf(@"\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)<0)continue;
                    string app=Path.Combine(Path.GetDirectoryName(exe),"resources","codex.exe");
                    if(File.Exists(app)&&(best==IntPtr.Zero||w==host||w==focus)){
                        best=w;path=app;
                        if(w==focus)break;
                    }
                }catch{}
            }
            if(best!=IntPtr.Zero)break;
        }
        if(path!=cli){Stop();cli=path;}
        if(best!=host){host=best;document="";current="";focusToken=null;CloseSides();}
    }
    void Follow(){
        if(grip!=0||windowHeld||openingProject)return;
        if(feedback!=""&&DateTime.UtcNow>=expires){
            if(pending){batchToken=batchProject=null;FinishChange("请求超时，请在 Codex 核对结果",true);}
            else {feedback="";Invalidate();}
        }
        if(focusToken!=null&&DateTime.UtcNow>=focusUntil)focusToken=null;
        if(sideToken!=null&&DateTime.UtcNow>=sideUntil)
            ShowSides(new Response{sideToken=sideToken,error="读取超时，请重新单击会话"});
        ticks++;PulseTick();if(ticks==1||ticks%15==0)ReloadPlan();
        bool requested=wake.WaitOne(0);
        if(requested||ticks==1||ticks%12==0)FindHost();
        if(requested){
            cfg.slim=false;
            ClosePoint();Changed();
        }
        if(requested||firstLaunch){
            firstLaunch=false;
            BringHost(host);
        }
        // The launcher needs receipts even when startup restores a collapsed canvas.
        if(host!=IntPtr.Zero&&cli!=""){
            bool compact=cfg.slim||IsIconic(host);
            if(worker==null||worker.HasExited){
                if(ticks==1||ticks%18==0||requested){badgeOnly=compact;StartWorker();}
            }else if(compact!=badgeOnly){
                badgeOnly=compact;Send(compact?"badge-on":"badge-off");
            }
        }
        RECT r;int cloaked;
        if((cfg.slim&&frog!=null)||host==IntPtr.Zero||!IsWindowVisible(host)||IsIconic(host)||
            (Cloaked(host,14,out cloaked,4)==0&&cloaked!=0)||!GetWindowRect(host,out r)){
            if(inFront){TopMost=false;inFront=false;}if(Visible)Hide();return;
        }
        RECT v;if(DwmGetWindowAttribute(host,9,out v,16)==0)r=v;
        var area=Screen.FromHandle(host).WorkingArea;
        int y=Math.Max(r.t,area.Top), h=Math.Min(area.Bottom,r.b)-y;
        if(h<130){Hide();return;}
        int l=r.l-area.Left, right=area.Right-r.r;
        bool left=l>=242||l>=right;
        int space=left?l:right;
        overlay=space<242;
        int width=cfg.slim?36:overlay?256:Math.Min(294,space-4);
        int x=overlay?Math.Max(area.Left,r.l)+3:left?r.l-width-4:r.r+4;
        x=Math.Max(area.Left,Math.Min(area.Right-width,x));
        if(cfg.canvas&&!cfg.slim){
            DockCanvas(area,r.l,ref x,ref y,ref width,ref h);
        }
        if(cfg.slim){y+=Math.Min(90,h-80);h=76;}
        hostOrigin=new Point(r.l,r.t);
        var rect=cfg.detached?FloatingBounds(width,h):new Rectangle(x,y,width,h);
        if(MaxCanvas)rect=Screen.FromRectangle(rect).WorkingArea;
        if(Bounds!=rect)Bounds=rect;
        var active=GetForegroundWindow();
        int pid;GetWindowThreadProcessId(active,out pid);
        bool front=active==host||pid==ourPid;
        if(!Visible)Show();
        // While the host is active a normal non-activating window can fall behind it.
        // Release topmost immediately when another application takes focus.
        if(front!=inFront||requested){
            TopMost=front;
            inFront=front;
            if(front&&frog!=null)frog.Raise();
        }
        if(requested)LayoutDetail();
        if(!cfg.slim&&!querying&&(ticks==1||ticks%6==0||(focusToken!=null&&!focusSent&&worker!=null&&DateTime.UtcNow>=nextFocusRead)))ReadDocument();
    }
    void ReadDocument(){
        querying=true;IntPtr w=host;string request=focusToken;
        if(request!=null)nextFocusRead=DateTime.UtcNow.AddMilliseconds(750);
        ThreadPool.QueueUserWorkItem(delegate {
            string title="";
            try{
                var root=AutomationElement.FromHandle(w);
                var doc=root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document));
                if(doc!=null)title=doc.Current.Name.Trim();
            }catch{}
            try{BeginInvoke(new Action(()=>{querying=false;if(host!=w)return;
                if(title!=document){document=title;Highlight();if(focusSent)focusToken=null;}
                if(request!=null&&request==focusToken&&!focusSent&&worker!=null&&title!=""){
                    focusSent=true;Send("focus "+request+" "+Convert.ToBase64String(Encoding.UTF8.GetBytes(title)));
                }}));}catch{}
        });
    }
    void Highlight(){
        var hits=entries.Where(e=>document!=""&&e.title==document).ToList();
        string next=hits.Count==1?hits[0].id:"";
        if(next!=current){current=next;Invalidate();}
    }
    void Stop(){
        canvasOpenToken=null;
        if(archiveToken!=null){archiveToken=archiveId=null;pending=false;feedback="归档连接中断，请在 Codex 核对";expires=DateTime.UtcNow.AddSeconds(10);}
        if(batchToken!=null){batchToken=batchProject=null;pending=false;feedback="归档连接中断，请在 Codex 核对";expires=DateTime.UtcNow.AddSeconds(10);}
        waiting.Clear();starts.Clear();sideTitles.Clear();recentDone.Clear();
        if(frog!=null&&!frog.IsDisposed)frog.SetTasks(0,0,false);
        localVersion="未连接";connected=false;activeThreads.Clear();unreadThreads.Clear();unreadMarks.Clear();readRevisions.Clear();
        sideParents.Clear();sideUnread.Clear();UpdateSideMarks();RefreshWork();
        if(frog!=null&&!frog.IsDisposed)frog.SetUnread(0);
        var p=worker;worker=null;
        if(p==null)return;
        try{p.StandardInput.Close();}catch{}
        p.Dispose();
    }
    void StartWorker(){
        Stop();
        try{
            string py=Environment.GetEnvironmentVariable("CODEXTREE_PYTHON");
            if(string.IsNullOrWhiteSpace(py))
                py=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@".cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe");
            if(!Path.IsPathRooted(py)||!File.Exists(py)){
                status="找不到 Python，请检查 CODEXTREE_PYTHON 设置";Invalidate();return;
            }
            var si=new ProcessStartInfo(py,"-I -X utf8 -B -u -c \"import sys,runpy;sys.path.insert(0,sys.argv.pop(1));runpy.run_module('worker',run_name='__main__')\" \""+dir.TrimEnd('\\')+"\" \""+cli+"\" "+(cfg.archive?"1":"0")+(badgeOnly?" badge":"")){
                WorkingDirectory=dir,CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,
                RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,RedirectStandardError=true};
            var p=worker=new Process(){StartInfo=si};
            p.OutputDataReceived+=(s,e)=>{
                if(e.Data==null)return;
                try {var resp=new JavaScriptSerializer(){MaxJsonLength=16000000}.Deserialize<Response>(e.Data);
                    BeginInvoke(new Action(()=>{if(p==worker)Receive(resp);}));}catch{}
            };
            p.Start();p.BeginOutputReadLine();p.BeginErrorReadLine();

        }catch{Stop();status="无法启动本机 Python";Invalidate();}
    }
    void Send(string s){
        try{worker.StandardInput.WriteLine(s);worker.StandardInput.Flush();}
        catch{pending=false;feedback="";status="正在重新连接…";Invalidate();}
    }
    string localVersion="连接中";
    void Receive(Response m){
        if(m.localVersion!=null){localVersion=m.localVersion;return;}
        if(m.pairToken!=null){OpenPair(m);return;}
        if(m.focusToken!=null){ApplyFocus(m);return;}
        if(m.sideToken!=null){ShowSides(m);return;}
        if(m.openToken!=null){
            if(m.openToken!=canvasOpenToken)return;
            canvasOpenToken=null;
            if(m.error!=null){status=m.error;if(cfg.slim&&frog!=null)tips.Show(status,frog,0,-34,3500);Invalidate();return;}
            // Main conversations keep Codex's native reading position. Only an explicit side chat seeks a quote.
            if(MapVisible||cfg.slim){
                if(MapVisible)Slim();else pairRun++;
                BringHost(host);
            }
            return;
        }
        if(m.unread!=null){
            if(m.revisions!=null)readRevisions=m.revisions;
            unreadThreads=new HashSet<string>(m.unread);
            if(frog!=null)frog.SetUnread(unreadThreads.Count);
            UpdateUnread();RefreshWork();Invalidate();return;
        }
        if(m.sideParents!=null){
            sideTitles=m.sideTitles??new Dictionary<string,string>();sideParents=m.sideParents;sideUnread=new HashSet<string>(m.sideUnread??new string[0]);
            UpdateSideMarks();RefreshWork();Invalidate();return;
        }
        if(m.running!=null){
            ApplyPulse(m);return;
        }
        if(m.batch!=null){ArchiveResponse(m);return;}
        if(m.desktopArchive!=null){DesktopArchive(m);return;}
        if(m.notice!=null){FinishChange(m.notice,m.failed);return;}
        if(m.point!=null){
            if(m.point!=point)return;
            if(Reading){ShowPage(m);return;}
            detail.Text=m.error??(m.turn==0?"找不到共同轮次，无法推断。":
                "共同历史截至第 "+m.turn+" 轮（推断）\r\n\r\n问\r\n"+m.q+"\r\n\r\n答\r\n"+m.a);
            detail.Select(0,0);detail.ScrollToCaret();return;
        }
        if(m.error!=null){connected=false;status=m.error;Invalidate();return;}
        if(m.rows==null)return;
        connected=true;status=m.missing==0?"":m.missing+" 条关系暂未读到";
        if(!String.IsNullOrEmpty(m.warning))status=m.warning;
        projects=(m.projects??new Entry[0]).ToList();
        projectCount=projects.Count(p=>p.id!="project:unassigned");
        var previous=byId;
        entries=m.rows.ToList();byId=entries.ToDictionary(t=>t.id);
        int n=0;
        foreach(var t in entries){
            Entry old;
            t.order=previous.TryGetValue(t.id,out old)?old.order:1000000+n++;
        }
        n=0;foreach(var t in entries.OrderBy(t=>t.order).ToList())t.order=n++;
        var groups=projects.ToDictionary(p=>p.id);
        foreach(var group in projects)group.header=true;
        foreach(var t in entries){
            Entry group;
            if(!groups.TryGetValue(t.project??"",out group)){
                status="项目数据不完整";Invalidate();return;
            }
            group.children.Add(t);
            Entry parent;if(!byId.TryGetValue(t.parent,out parent))continue;
            if(parent.project!=t.project){
                t.parentHint="跨项目分支 · "+groups[parent.project].name+" / "+parent.name;
                continue;
            }
            Entry a=parent;while(a!=null&&a!=t)a=a.up;
            if(a!=null)continue;
            parent.children.Add(t);t.up=parent;
        }

        allGroups=projects;allThreads=entries;
        RefreshProjectView();CheckNewProject();
        if(sideParent!=null&&((!workSides&&!index.ContainsKey(sideParent))||!byId.ContainsKey(sideParent)||SideCount(sideParent)==0))CloseSides();
    }
    void Build(){
        lines.Clear();
        foreach(var group in projects){
            lines.Add(group);
            if(fold.Contains(group.id))continue;
            var stack=new Stack<Entry>(group.children.Where(t=>t.up==null)
                .OrderBy(t=>t.children.Count>0).ThenByDescending(t=>t.order));
            while(stack.Count>0){
                var t=stack.Pop();t.depth=t.up==null?0:t.up.depth+1;lines.Add(t);
                if(!fold.Contains(t.id)){
                    bool isLast=true;
                    foreach(var child in t.children.OrderByDescending(c=>c.order)){
                        child.more=!isLast;isLast=false;stack.Push(child);
                    }
                }
            }
        }
        Clamp();RebuildMap();Invalidate();
    }
    int ListHeight {get{return Math.Max(1,Height-top-bottom);}}
    int MaxOffset {get{return Math.Max(0,lines.Count*row-ListHeight);}}
    void Clamp(){if(!cfg.slim&&!cfg.canvas)offset=Math.Min(MaxOffset,Math.Max(0,offset));}
    int Indent(Entry t){return t.header?11:23+Math.Min(t.depth,5)*15;}
    void LayoutDetail(){
        detail.Bounds=new Rectangle(15,top+4,Math.Max(1,Width-30),Math.Max(1,ListHeight-8));
        detail.Visible=!cfg.slim&&point!="";
    }
    void ClosePoint(){nextPage=null;point="";detail.Text="";LayoutDetail();Invalidate();}
    void Slim(){pairRun++;CloseSides();focusToken=canvasOpenToken=null;cfg.slim=!cfg.slim;hover=-1;Follow();LayoutDetail();Changed();}
    void Box(Graphics g,Color c,int x,int y,int w,int h,int rad){
        if(w<=0||h<=0)return;
        using(var brush=new SolidBrush(c))using(var path=new GraphicsPath()){
            int d=2*rad;
            path.AddArc(x,y,d,d,180,90);path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90);path.AddArc(x,y+h-d,d,d,90,90);path.CloseFigure();g.FillPath(brush,path);
        }
    }
    void LabelAt(Graphics g,string s,Font font,Color color,int x,int y,int w,int h,bool center=false){
        if(w<1)return;
        TextRenderer.DrawText(g,s,font,new Rectangle(x,y,w,h),color,TextFormatFlags.PreserveGraphicsClipping|TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|
            TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|(center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
    }
    void Logo(Graphics g,int x,int y){
        using(var p=new Pen(green,1.8f))using(var b=new SolidBrush(green)){
            g.DrawLines(p,new[]{new Point(x+3,y+3),new Point(x+3,y+14),new Point(x+14,y+14)});
            g.DrawLines(p,new[]{new Point(x+3,y+8),new Point(x+14,y+8),new Point(x+14,y+2)});
            foreach(var a in new[]{new Point(x+3,y+3),new Point(x+14,y+14),new Point(x+14,y+2)})g.FillEllipse(b,a.X-3,a.Y-3,6,6);
        }
    }
    Rectangle Thumb(){
        if(MaxOffset==0)return Rectangle.Empty;
        int h=Math.Max(18,ListHeight*ListHeight/(lines.Count*row));
        return new Rectangle(Width-6,top+(ListHeight-h)*offset/MaxOffset,4,h);
    }
    protected override void OnPaint(PaintEventArgs e){
        Graphics g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        int w=Width,h=Height;
        using(var pen=new Pen(border)){
            if(MaxCanvas)g.DrawRectangle(pen,0,0,w-1,h-1);
            else if(w>2&&h>2)using(var rim=Round(.5f,.5f,w-1,h-1,Corner))g.DrawPath(pen,rim);
            if(cfg.slim){Logo(g,9,12);LabelAt(g,"展开",small,green,0,33,w,28,true);return;}
            if(MapVisible){PaintMap(g);PaintMini(g);PaintWork(g);PaintPlan(g);PaintDrop(g);PaintSides(g);GripMark(g);return;}
            Logo(g,16,17);LabelAt(g,point==""?"会话树":Reading?"对话内容":"分叉位置",head,ink,44,4,w-123,43);
            if(point==""){
                Box(g,pale,w-125,11,52,26,7);
                LabelAt(g,"画布",small,green,w-125,11,52,26,true);
            }
            LabelAt(g,"···",bold,dim,w-71,6,29,36,true);
            LabelAt(g,point!=""?"×":overlay?"‹": "−",head,dim,w-40,6,32,36,true);
            LabelAt(g,point==""?projectCount+" 项目   ·   "+entries.Count+" 会话   ·   "+branchCount+" 分支":Reading?readerTitle:"按父子会话的共同轮次 ID 比对",small,dim,16,43,w-25,26);
            g.DrawLine(pen,1,top-3,w-2,top-3);g.DrawLine(pen,1,h-bottom+1,w-2,h-bottom+1);
            if(point==""){
                var saved=g.Save();g.SetClip(new Rectangle(1,top,w-2,ListHeight));
                for(int i=offset/row;i<lines.Count;i++){
                    int y=top+i*row-offset;if(y>=h-bottom)break;
                    var t=lines[i];int x=Indent(t);bool sel=t.id==current,has=t.children.Count>0;
                    bool todo=todos.Contains(t.id);
                    Color tint=hover==i?todoHover:todoFill;
                    if(t.header){
                        bool closed=fold.Contains(t.id);
                        bool active=t.children.Any(c=>c.id==current);
                        Color accent=active?green:dim;
                        Box(g,todo?tint:hover==i?pale:soft,7,y+2,w-16,row-4,13);
                        using(var p=new Pen(accent,1.5f)){
                            int m=y+19;
                            if(has){
                                if(closed)g.DrawLines(p,new[]{new Point(16,m-4),new Point(20,m),new Point(16,m+4)});
                                else g.DrawLines(p,new[]{new Point(14,m-2),new Point(18,m+2),new Point(22,m-2)});
                            }
                            g.DrawPolygon(p,new[]{new Point(30,m-6),new Point(36,m-6),new Point(38,m-4),
                                new Point(45,m-4),new Point(45,m+6),new Point(30,m+6)});
                            g.DrawLine(p,30,m-2,45,m-2);
                        }
                        LabelAt(g,t.name,bold,active?green:ink,53,y,w-103,row);
                        LabelAt(g,t.children.Count.ToString(),small,accent,w-45,y,32,row,true);
                        if(unreadMarks.ContainsKey(t.id))UnreadDot(g,w-14,y+8,4.5f,1.4f);
                        continue;
                    }
                    bool live=WorkRunning(t);
                    if(live||todo||sel||hover==i)Box(g,live?runFace:todo?tint:sel?pale:soft,7,y+2,w-16,row-4,13);
                    if(live&&todo)Box(g,C("DD8A47"),10,y+15,6,9,3);
                    if(t.up!=null){
                        int a=x-8;g.DrawLine(pen,a,y,a,y+19);g.DrawLine(pen,a,y+19,x+3,y+19);
                        if(t.more)g.DrawLine(pen,a,y+19,a,y+row);
                        for(var b=t.up;b.up!=null;b=b.up)
                            if(b.more&&b.depth<5)g.DrawLine(pen,Indent(b)-8,y,Indent(b)-8,y+row);
                    }
                    if(has){
                        using(var p=new Pen(sel?green:dim,1.6f)){
                            int l=x+5,m=y+19;
                            if(fold.Contains(t.id))g.DrawLines(p,new[]{new Point(l,m-4),new Point(l+4,m),new Point(l,m+4)});
                            else g.DrawLines(p,new[]{new Point(l-1,m-2),new Point(l+3,m+2),new Point(l+7,m-2)});
                        }
                    }else using(var b=new SolidBrush(sel?green:t.up!=null?cardHover:C("BCC6C1")))g.FillEllipse(b,x+6,y+17,5,5);
                    int right=t.parent!=""?w-54:w-16;
                    if(unreadMarks.ContainsKey(t.id))UnreadDot(g,w-14,y+8,4.5f,1.4f);
                    if(live){
                        bool wait=NeedsUser(t.id);right-=78;Box(g,wait?amber:runBadge,right,y+8,76,23,11);
                        LabelAt(g,TaskLabel(t.id,true),small,wait?amberText:runBadgeInk,right,y,76,row,true);
                    }
                    LabelAt(g,(t.archived?"[归档] ":"")+t.name,sel?bold:normal,live?runText:sel?green:ink,x+21,y,right-x-21,row);
                    if(t.parent!="")LabelAt(g,t.parentHint.Length==0?"分叉":"跨组",small,sel?green:dim,w-52,y,40,row,true);
                }
                var th=Thumb();if(!th.IsEmpty)Box(g,C("C9D2CE"),th.X,th.Y,4,th.Height,2);g.Restore(saved);
            }
        }
        int f=h-bottom;
        if(point!=""){
            LabelAt(g,"‹  返回会话树",normal,green,16,f,w-125,bottom);
            if(Reading&&nextPage!=null)LabelAt(g,"加载后续",normal,green,w-98,f,88,bottom,true);
            return;
        }
        if(status!="")LabelAt(g,status,small,dim,14,f,w-68,bottom);
        else{
            using(var b=new SolidBrush(connected?green:dim))g.FillEllipse(b,16,f+18,7,7);
            LabelAt(g,current==""?"本机同步 · 未定位":"本机同步 · 已定位",small,dim,30,f,w-85,bottom);
        }
        LabelAt(g,"刷新",small,green,w-55,f,45,bottom,true);
    }
    int Index(int y){return (point!=""||y<top||y>=Height-bottom)?-1:(y-top+offset)/row;}
    protected override void OnMouseMove(MouseEventArgs e){
        if(resizingWork){MoveWorkGrip(e.X);return;}
        if(resizingPlan){MovePlanGrip(e.Y);return;}
        if(miniHeld){MiniPan(e.Location);return;}
        if(MoveTask(e.Location))return;
        if(windowHeld){MoveWindowTo(PointToScreen(e.Location));return;}
        if(SizeMove(e))return;
        if(!mapHeld&&WindowHandleAt(e.Location)){
            Cursor=MaxCanvas?Cursors.Default:Cursors.SizeAll;
            string moveHint=MaxCanvas?"双击还原窗口":cfg.slim?"点击展开，拖动移动窗口":"拖动移动窗口";
            if(tooltip!=moveHint){tooltip=moveHint;tips.SetToolTip(this,moveHint);}
            return;
        }
        if(MapVisible){if(!mapHeld&&(HoverSides(e)||WorkGrip(e,false)||PlanMouse(e,false)||HoverWork(e)||MiniHover(e.Location)))return;MoveMap(e);return;}
        if(grab>=0){offset=(e.Y-grab-top)*MaxOffset/Math.Max(1,ListHeight-Thumb().Height);Clamp();Changed();return;}
        int i=Index(e.Y);if(hover!=i){hover=i;Invalidate();}
        string hint="";
        if(cfg.slim)hint="展开会话树";
        else if(point==""&&e.Y<48&&e.X>=Width-125&&e.X<Width-71)hint="打开节点画布";
        else if(i>=0&&i<lines.Count){
            var t=lines[i];
            hint=t.header?t.name+"  ·  "+t.children.Count+" 个会话":
                t.parentHint.Length!=0?t.parentHint:t.name+"  ·  "+t.id.Substring(Math.Max(0,t.id.Length-6));
            hint=UnreadHint(t.id)+hint;
        }else if(e.Y<48&&e.X>Width-76)hint=e.X>Width-41?(point!=""?"返回":"收起会话树"):"会话树选项";
        if(hint!=tooltip){tips.SetToolTip(this,hint);tooltip=hint;}
        Cursor=hint!=""||e.Y>Height-bottom?Cursors.Hand:Cursors.Default;
    }
    protected override void OnMouseLeave(EventArgs e){hover=-1;mapHover=null;Invalidate();}
    protected override void OnMouseWheel(MouseEventArgs e){
        if(resizingWork||resizingPlan||cfg.slim||point!="")return;
        focusToken=null;
        if(ScrollSides(e))return;
        CloseSides();
        if(ScrollPlan(e)||ScrollWork(e)||MiniBox.Contains(e.Location))return;
        if(MapVisible){if(MapBody.Contains(e.Location)&&!PlanBounds.Contains(e.Location))ZoomAt(e.Location,(float)Math.Pow(1.15,e.Delta/120.0));return;}
        offset-=e.Delta*row*3/120;Clamp();Changed();
    }
    protected override void OnMouseUp(MouseEventArgs e){
        if(resizingWork){if(e.Button==MouseButtons.Left){MoveWorkGrip(e.X);EndWorkGrip();}return;}
        if(resizingPlan){if(e.Button==MouseButtons.Left){MovePlanGrip(e.Y);EndPlanGrip();}return;}
        if(miniHeld){miniHeld=false;Capture=false;Changed();return;}if(ReleaseDailyCheck(e)||ReleaseSide(e)||ReleaseTask(e)||ReleaseWork(e))return;if(windowHeld){FinishWindowMove(true);return;}if(grip!=0){EndGrip();return;}if(mapHeld){EndMap(e);return;}ReleaseList(e);grab=-1;Capture=false;}
    void ToggleArchive(){ClosePoint();cfg.archive=!cfg.archive;Send("archive "+(cfg.archive?"1":"0"));Changed();}
    void MenuAt(Point location,Entry entry=null){
        var m=menus.Prepare();m.Font=normal;
        if(entry!=null){TodoOption(m,entry);ReadOption(m,entry);BranchOption(m,entry);if(entry.header)ManageProjectOptions(m,entry);}
        if(MapVisible)CreateOption(m);
        if(entry==null)m.Items.Add("新增今日待办…",null,(s,e)=>EditPlan(null));
        RestoreProjectsOption(m);
        m.Items.Add(cfg.slim?"展开会话树":"收起会话树",null,(a,b)=>Slim());
        m.Items.Add(cfg.canvas?"切换到列表":"打开节点画布",null,(a,b)=>SwitchMode());
        if(MapVisible)m.Items.Add(MaxCanvas?"还原窗口":"最大化画布",null,(a,b)=>ToggleMax());
        m.Items.Add("搜索项目、会话和侧聊    Ctrl+F",null,(s,e)=>ShowSearch());
        m.Items.Add(ThemeMenu());
        if(ManualToday)m.Items.Add("恢复今日默认顺序",null,(s,e)=>ResetDay());
        if(cfg.canvas)m.Items.Add("自动排列项目",null,(a,b)=>{Anchors.Clear();Build();FitMap();Changed();}).Enabled=Anchors.Count>0;
        m.Items.Add("恢复默认停靠位置",null,(a,b)=>RestoreAnchor()).Enabled=cfg.detached;
        m.Items.Add("定位当前会话",null,(a,b)=>Locate()).Enabled=current!="";
        if(cfg.canvas){
            m.Items.Add("恢复默认窗口大小",null,(a,b)=>{cfg.maximized=false;cfg.windowWidth=cfg.windowHeight=0;Follow();Changed();});

        }
        m.Items.Add("展开全部",null,(a,b)=>{fold.Clear();Build();Changed();});
        m.Items.Add("折叠全部",null,(a,b)=>{foreach(var group in projects)if(Foldable(group))fold.Add(group.id);Build();Changed();});
        ((ToolStripMenuItem)m.Items.Add(cfg.archive?"隐藏归档":"包含归档",null,(a,b)=>ToggleArchive())).ShortcutKeyDisplayString="Ctrl+L";
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("本机兼容性检查",null,(a,b)=>{
            string msg="App Server  "+localVersion+"\n"+(connected&&worker!=null&&!worker.HasExited?
                "已读取 "+entries.Count+" 条会话，"+sideParents.Count+" 条侧聊。":"列表尚未就绪，请检查桌面客户端和运行环境。");
            if(localVersion!="0.180.0-alpha.5.1")msg+="\n客户端版本与本次测试环境不同，请核对跳转和状态识别。";
            if(status!="")msg+="\n"+status;
            MessageBox.Show(this,msg,"本机兼容性检查",MessageBoxButtons.OK,MessageBoxIcon.Information);
        });
        m.Items.Add("退出会话树",null,(a,b)=>BeginInvoke(new Action(Quit)));
        m.Show(this,location);
    }
    protected override void OnMouseDown(MouseEventArgs e){
        if(resizingWork||resizingPlan)return;
        checkPress=null;quickPair=false;focusToken=canvasOpenToken=null;
        listPress=null;ArmConversation(e);
        if(PressSide(e))return;
        CloseSides();
        if(MapVisible&&(WorkGrip(e,true)||PlanMouse(e,true)||PressWork(e)||MiniPress(e)))return;
        if(BeginGrip(e)||BeginWindowMove(e))return;
        if(e.Button==MouseButtons.Right){
            if(MapVisible&&cam!=null&&MapBody.Contains(e.Location))BeginMap(e);
            else {
                int idx=cfg.canvas||cfg.slim?-1:Index(e.Y);
                MenuAt(e.Location,idx>=0&&idx<lines.Count?lines[idx]:null);
            }
            return;
        }
        if(MapVisible){BeginMap(e);return;}
        if(e.Button!=MouseButtons.Left)return;
        if(cfg.slim){Slim();return;}
        if(e.Y<48&&e.X>=Width-41){if(point!="")ClosePoint();else Slim();return;}
        if(e.Y<48&&e.X>=Width-71){MenuAt(e.Location);return;}
        if(point==""&&e.Y<48&&e.X>=Width-125){SwitchMode();return;}
        if(e.Y>=Height-bottom){
            if(Reading&&nextPage!=null&&e.X>=Width-98)RequestPage();
            else if(point!="")ClosePoint();
            else if(e.X>=Width-60){status="正在刷新…";Send("refresh");Invalidate();}
            return;
        }
        var thumb=Thumb();
        if(e.X>Width-10&&!thumb.IsEmpty){
            if(thumb.Contains(thumb.X,e.Y)){grab=e.Y-thumb.Y;Capture=true;}
            else {offset+=e.Y<thumb.Y?-ListHeight:ListHeight;Clamp();Changed();}
            return;
        }
        int i=Index(e.Y);if(i<0||i>=lines.Count)return;
        var t=lines[i];
        if(t.header&&t.children.Count==0)return;
        if((t.header||e.X<Indent(t)+20)&&t.children.Count>0){
            if(!fold.Remove(t.id))fold.Add(t.id);
            Build();Changed();return;
        }
        listPress=t.id;
    }
}
