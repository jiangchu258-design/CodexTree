using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;

partial class Dock {
    class QuickHit {
        public string id,parent,name,detail;
        public bool project,live,wait,unread,done;
    }
    QuickPanel quick;
    int hoverTicks,awayTicks;
    bool quickPair;
    IEnumerable<QuickHit> FindQuick(string query,bool mini){
        var found=new List<QuickHit>();
        if(!mini)foreach(var p in projects)found.Add(new QuickHit{id=p.id,name=p.name,project=true,detail="项目 · "+p.children.Count+" 条会话"});
        foreach(var t in entries){
            bool pinned=todos.Contains(t.id)||planOrder.ContainsKey(t.id);
            if(t.archived&&(!cfg.archive||mini))continue;
            if(mini&&!pinned&&!activeThreads.Contains(t.id)&&!recentDone.ContainsKey(t.id)&&!unreadThreads.Contains(t.id))continue;
            string project;workProjects.TryGetValue(t.project??"",out project);
            string title=mini?PlanTitle(t):t.name;
            string detail=(t.archived?"归档 · ":pinned?"待办 · ":"会话 · ")+project;
            if(mini&&title!=t.name)detail=t.name+" · "+project;
            if(!Running(t)&&parentsRunning.Contains(t.id))detail=TaskLabel(t.id,true)+" · "+detail;
            found.Add(new QuickHit{id=t.id,name=title,live=activeThreads.Contains(t.id),unread=unreadThreads.Contains(t.id),
                detail=detail});
        }
        foreach(var pair in sideParents){
            Entry parent;string title;
            if(!byId.TryGetValue(pair.Value,out parent)||parent.archived)continue;
            if(mini&&!activeThreads.Contains(pair.Key)&&!recentDone.ContainsKey(pair.Key)&&!sideUnread.Contains(pair.Key))continue;
            if(!sideTitles.TryGetValue(pair.Key,out title))title="侧边聊天";
            found.Add(new QuickHit{id=pair.Key,parent=pair.Value,name=title,detail="侧聊 · "+parent.name,
                live=activeThreads.Contains(pair.Key),unread=sideUnread.Contains(pair.Key)});
        }
        foreach(var h in found){
            h.wait=waiting.ContainsKey(h.id);h.done=!h.live&&recentDone.ContainsKey(h.id);
        }
        if(mini)return found.OrderByDescending(h=>h.wait).ThenByDescending(h=>h.live).ThenByDescending(h=>h.done)
            .ThenByDescending(h=>h.unread).ThenByDescending(h=>h.done?recentDone[h.id]:DateTime.MinValue)
            .ThenBy(h=>planOrder.ContainsKey(h.id)?planOrder[h.id]:int.MaxValue);
        return found.Where(h=>h.name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0||h.detail.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)
            .OrderByDescending(h=>h.name.StartsWith(query,StringComparison.OrdinalIgnoreCase));
    }
    void CloseQuick(){
        var q=quick;quick=null;hoverTicks=awayTicks=0;
        if(q!=null&&!q.IsDisposed)q.Close();
    }
    void QuickOpen(QuickHit hit,bool locate){
        CloseQuick(); CloseSides();focusToken=null;
        if(hit.project||locate){
            if(cfg.slim)Slim();
            if(!cfg.canvas)SwitchMode();
            if(hit.project){
                var p=projects.FirstOrDefault(x=>x.id==hit.id);
                if(p!=null)ChooseProject(p);
            }else Locate(hit.parent??hit.id,true);
            BringHost(host);return;
        }
        canvasOpenToken=Guid.NewGuid().ToString("N");
        quickPair=hit.parent!=null;
        if(quickPair){
            sideParent=hit.parent;
            Send("open-side "+hit.parent+" "+hit.id+" "+canvasOpenToken);
        }else Send("open "+hit.id+" "+canvasOpenToken);
    }
    void ShowSearch(){
        CloseQuick();focusToken=null;
        quick=new QuickPanel(this,false);
        quick.Show();quick.Activate();quick.FocusSearch();
    }
    void HoverTick(){
        if(quick!=null&&!quick.mini)return;
        Point pt=Cursor.Position;
        if(!frog.CanPreview||(Control.MouseButtons!=MouseButtons.None&&quick==null)||host==IntPtr.Zero){
            if(quick!=null)CloseQuick();hoverTicks=0;return;
        }
        if(frog.Bounds.Contains(pt)){
            awayTicks=0;
            if(quick==null&&++hoverTicks==3){
                quick=new QuickPanel(this,true);quick.Show();
            }
        }else if(quick!=null){
            if(quick.Bounds.Contains(pt))awayTicks=0;
            else if(++awayTicks>2)CloseQuick();
        }else hoverTicks=0;
    }
    sealed class QuickPanel:Form {
        readonly Dock d;
        public readonly bool mini;
        readonly TextBox query=new TextBox();
        readonly ListBox list=new ListBox();
        List<QuickHit> hits=new List<QuickHit>();
        string pressed;
        protected override bool ShowWithoutActivation{get{return mini;}}
        protected override CreateParams CreateParams{
            get{var cp=base.CreateParams;if(mini)cp.ExStyle|=0x8000000|0x80;return cp;}
        }
        public QuickPanel(Dock owner,bool small){
            d=owner;mini=small;
            FormBorderStyle=FormBorderStyle.None;TopMost=true;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            BackColor=d.surface;ForeColor=d.ink;DoubleBuffered=true;KeyPreview=true;AutoScaleMode=AutoScaleMode.None;
            Text=small?"奶蛙 · 任务":"会话树 · 搜索";
            var area=Screen.FromRectangle(small?d.frog.Bounds:d.Bounds).WorkingArea;
            Width=Math.Min(small?318:530,area.Width-12);
            list.BorderStyle=BorderStyle.None;list.DrawMode=DrawMode.OwnerDrawFixed;list.ItemHeight=51;
            list.IntegralHeight=false;list.BackColor=d.surface;list.DrawItem+=DrawHit;
            list.MouseDown+=(s,e)=>{
                int i=list.IndexFromPoint(e.Location);
                if(i<0||e.Button!=MouseButtons.Left)return;
                if(e.Clicks==1)pressed=hits[i].id;
            };
            // Some Windows list boxes deliver WM_LBUTTONDBLCLK via MouseDoubleClick only.
            list.MouseDoubleClick+=(s,e)=>{
                int i=list.IndexFromPoint(e.Location);
                if(!IsDisposed&&d.quick==this&&i>=0&&pressed==hits[i].id)d.QuickOpen(hits[i],false);
            };
            list.MouseMove+=(s,e)=>{int i=list.IndexFromPoint(e.Location);if(i>=0&&mini)list.SelectedIndex=i;};
            Controls.Add(list);
            if(!mini){
                query.SetBounds(18,45,Width-36,26);query.Font=d.bold;query.BackColor=d.surface;query.ForeColor=d.ink;
                query.BorderStyle=BorderStyle.FixedSingle;Controls.Add(query);
                query.TextChanged+=(s,e)=>Sync();
                Deactivate+=(s,e)=>{if(d.quick==this)d.CloseQuick();};
            }
            KeyDown+=(s,e)=>{
                if(e.KeyCode==Keys.Escape)d.CloseQuick();
                else if(e.KeyCode==Keys.Enter&&list.SelectedIndex>=0)d.QuickOpen(hits[list.SelectedIndex],e.Control);
                else if(query.Focused&&hits.Count>0&&(e.KeyCode==Keys.Down||e.KeyCode==Keys.Up))
                    list.SelectedIndex=Math.Max(0,Math.Min(hits.Count-1,list.SelectedIndex+(e.KeyCode==Keys.Down?1:-1)));
                else return;
                e.SuppressKeyPress=true;
            };
            FormClosed+=(s,e)=>{if(d.quick==this)d.quick=null;};
            MouseClick+=(s,e)=>{if(e.Y<39&&e.X>=Width-38){d.CloseQuick();d.hoverTicks=4;}};
            Sync();
        }
        public void FocusSearch(){query.Focus();}
        public void Sync(){
            var next=d.FindQuick(query.Text.Trim(),mini).ToList();
            bool same=hits.Select(x=>x.id).SequenceEqual(next.Select(x=>x.id));
            var prior=list.SelectedIndex>=0?hits[list.SelectedIndex].id:null;
            hits=next;
            if(!same){
                list.BeginUpdate();list.Items.Clear();
                foreach(var h in hits)list.Items.Add(h.id);
                if(hits.Count>0)list.SelectedIndex=Math.Max(0,hits.FindIndex(h=>h.id==prior));
                list.EndUpdate();
            }
            int head=mini?41:82;
            var area=Screen.FromRectangle(mini?d.frog.Bounds:d.Bounds).WorkingArea;
            int count=Math.Min(Math.Max(1,(area.Height-head-46)/51),mini?Math.Max(1,Math.Min(6,hits.Count)):7);
            int height=head+count*51+(mini?12:38);
            if(Height!=height||!Visible){
                Height=height;
                list.SetBounds(10,head,Width-20,count*51);
                int x=mini?(d.frog.Left-area.Left>Width+6?d.frog.Left-Width-5:d.frog.Right+5):d.Left+(d.Width-Width)/2;
                int y=mini?d.frog.Top+(d.frog.Height-Height)/2:d.Top+66;
                Location=new Point(Math.Max(area.Left,Math.Min(area.Right-Width,x)),Math.Max(area.Top,Math.Min(area.Bottom-Height,y)));
                RoundWindow(this,15);
            }
            list.Visible=hits.Count!=0;
            list.Invalidate();Invalidate();
        }
        void DrawHit(object sender,DrawItemEventArgs e){
            if(e.Index<0||e.Index>=hits.Count)return;
            var hit=hits[e.Index];int w=e.Bounds.Width,y=e.Bounds.Top;var g=e.Graphics;
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var fill=hit.wait?d.amber:hit.live?d.runFace:hit.done?d.pale:d.surface;
            if((e.State&DrawItemState.Selected)!=0)fill=Blend(fill,d.green,.12);
            using(var b=new SolidBrush(d.surface))g.FillRectangle(b,e.Bounds);
            d.Box(g,fill,0,y,w,48,10);
            d.LabelAt(g,hit.name,d.bold,hit.wait?d.amberText:hit.live?d.runText:d.ink,12,y+3,w-36,23);
            if(hit.unread)d.UnreadDot(g,w-14,y+13,4.5f,1);
            string status=hit.live?d.TaskLabel(hit.id):hit.done?"已完成":hit.unread?"未读":"";
            d.LabelAt(g,(status==""?"":status+" · ")+hit.detail,d.nodeMeta,hit.wait?d.amberText:hit.live?d.runText:d.dim,12,y+24,w-22,21);
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var path=Round(.5f,.5f,Width-1,Height-1,15))using(var p=new Pen(d.cardBorder))g.DrawPath(p,path);
            string header=mini?"任务  ·  "+d.waiting.Count+" 待处理   "+(d.activeThreads.Count-d.waiting.Count)+" 运行中":"搜索项目、会话和侧聊";
            d.LabelAt(g,header,d.bold,d.ink,17,2,Width-60,38);
            d.LabelAt(g,"×",d.head,d.dim,Width-39,0,34,38,true);
            if(hits.Count==0)d.LabelAt(g,mini?"暂时没有任务":"没有匹配结果",d.normal,d.dim,12,mini?40:94,Width-24,42,true);
            if(!mini)d.LabelAt(g,"双击或回车打开    Ctrl + 回车定位    Esc 关闭",d.small,d.dim,18,Height-34,Width-36,27);
        }
    }
}
