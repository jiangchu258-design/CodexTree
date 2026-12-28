using System;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using A=System.Windows.Automation.AutomationElement;
using CT=System.Windows.Automation.ControlType;

partial class Dock {
    volatile int pairRun;
    void OpenPair(Response m){
        if(m.pairToken!=canvasOpenToken||(!MapVisible&&!quickPair)||sideParent!=m.parentId)return;
        quickPair=false;
        canvasOpenToken=null;
        Entry t;
        Guid id;
        if(!Guid.TryParse(m.parentId,out id)||!byId.TryGetValue(m.parentId,out t)||t.title!=m.mainTitle){
            status="主会话已变化，请刷新后重试";Invalidate();return;
        }
        try{Process.Start(new ProcessStartInfo("codex://threads/"+id){UseShellExecute=true});}
        catch{status="无法打开主会话";Invalidate();return;}
        if(!cfg.slim)Slim();else CloseSides();BringHost(host);
        var w=host;int seq=pairRun;
        ThreadPool.QueueUserWorkItem(delegate {
            string note="";
            try{
                var pair=new PairNavigator(w,m,()=>seq==pairRun&&host==w&&cfg.slim);
                note=pair.Open();
            }catch(OperationCanceledException){return;}
            catch(Exception){note="请在主会话的「摘要」中打开侧边聊天";}
            if(note!="")try{BeginInvoke(new Action(()=>{
                if(seq==pairRun&&frog!=null&&frog.Visible)tips.Show(note,frog,0,-35,4200);
            }));}catch(InvalidOperationException){}
        });
    }
    void OpenLatest(Response m){
        // Only a confirmed main-chat launch gets here. A side click uses OpenPair.
        Entry t;
        if(string.IsNullOrEmpty(m.target)||string.IsNullOrWhiteSpace(m.mainTitle)||
           !byId.TryGetValue(m.target,out t)||t.title!=m.mainTitle||
           entries.Count(e=>e.title==m.mainTitle)!=1)return;
        var w=host;int seq=pairRun;
        ThreadPool.QueueUserWorkItem(delegate {
            try{
                var nav=new PairNavigator(w,m,()=>seq==pairRun&&host==w&&cfg.slim);
                nav.Latest();
            }catch(OperationCanceledException){}
            catch(ElementNotAvailableException){}
            catch(InvalidOperationException){}
            catch(ArgumentException){}
            catch(System.Runtime.InteropServices.COMException){}
        });
    }
    sealed class PairNavigator {
        readonly IntPtr window;
        readonly Response data;
        readonly Func<bool> active;
        A doc;
        public PairNavigator(IntPtr w,Response data,Func<bool> active){
            this.window=w;this.data=data;this.active=active;
        }
        static Condition Filter(CT type,string name=null){
            var kind=new PropertyCondition(A.ControlTypeProperty,type);
            if(name==null)return kind;
            return new AndCondition(kind,new PropertyCondition(A.NameProperty,name));
        }
        static A Find(A root,CT type,string name=null){
            return root==null?null:root.FindFirst(TreeScope.Descendants,Filter(type,name));
        }
        static T Pattern<T>(A el,AutomationPattern kind) where T:class{
            object obj;
            return el!=null&&el.TryGetCurrentPattern(kind,out obj)?obj as T:null;
        }
        static bool Click(A el){
            var p=Pattern<InvokePattern>(el,InvokePattern.Pattern);
            if(p==null)return false;
            p.Invoke();return true;
        }
        static bool Toggle(A el){
            var p=Pattern<TogglePattern>(el,TogglePattern.Pattern);
            if(p==null)return false;
            p.Toggle();return true;
        }
        void Guard(){
            var fg=GetForegroundWindow();
            if(!active()||IsIconic(window)||(fg!=window&&fg!=IntPtr.Zero)||
               (doc!=null&&doc.Current.Name.Trim()!=data.mainTitle))throw new OperationCanceledException();
        }
        bool Until(Func<bool> ready,int ms){
            var sw=Stopwatch.StartNew();
            do{
                if(!active())throw new OperationCanceledException();
                try{if(ready())return true;}catch(ElementNotAvailableException){}
                Thread.Sleep(100);
            }while(sw.ElapsedMilliseconds<ms);
            return false;
        }
        A MainGroup(){return Find(doc,CT.Group,"对话")??Find(doc,CT.Group,"Conversation");}
        A JumpButton(){
            return doc.FindFirst(TreeScope.Descendants,new OrCondition(
                Filter(CT.Button,"跳转到用户消息 "+data.turn),Filter(CT.Button,"Jump to user message "+data.turn)));
        }
        bool HasSide(){
            var pane=Find(doc,CT.Pane,data.sideTitle);
            if(pane==null||pane.Current.IsOffscreen||Find(doc,CT.TabItem,data.sideTitle)==null)return false;
            var main=MainGroup();
            return main!=null&&pane.Current.BoundingRectangle.Left>=main.Current.BoundingRectangle.Right-2;
        }
        bool Jump(){
            if(data.turn<=0)return false;
            Guard();
            // A narrow split hides the main chat's message navigator. Hide tabs
            // temporarily without closing them, then let Summary reopen the pair.
            var hide=doc.FindFirst(TreeScope.Descendants,new OrCondition(
                Filter(CT.Button,"隐藏标签页"),Filter(CT.Button,"Hide tabs")));
            if(hide!=null){Guard();Toggle(hide);Thread.Sleep(160);}
            A button=null;
            Until(()=>{Guard();button=JumpButton();return button!=null;},2500);
            Guard();
            if(button==null||!Click(button))return false;
            Thread.Sleep(460);return true;
        }
        bool Panel(){
            Guard();
            var bar=Find(doc,CT.ToolBar,"聊天工具栏")??Find(doc,CT.ToolBar,"Chat toolbar");
            if(Find(bar,CT.Button,"隐藏标签页")!=null&&HasSide())return true;
            var summary=Find(bar,CT.Button,"摘要")??Find(bar,CT.Button,"Summary");
            var popup=Pattern<ExpandCollapsePattern>(summary,ExpandCollapsePattern.Pattern);
            var toggle=Pattern<TogglePattern>(summary,TogglePattern.Pattern);
            if(popup!=null)popup.Expand();
            else if(toggle!=null){if(toggle.Current.ToggleState!=ToggleState.On)toggle.Toggle();}
            else if(!Click(summary))return false;
            try{
                A match=null;
                bool expanded=false;
                if(!Until(()=>{
                    Guard();
                    // Native summary can be a popover or a docked pane. Scope title
                    // matching to its side chat section, excluding the chat toolbar.
                    var header=Find(doc,CT.Button,"侧边聊天")??Find(doc,CT.Button,"Side chats");
                    if(header==null)return false;
                    var expand=Pattern<ExpandCollapsePattern>(header,ExpandCollapsePattern.Pattern);
                    if(!expanded&&expand!=null&&expand.Current.ExpandCollapseState==ExpandCollapseState.Collapsed){
                        expanded=true;expand.Expand();return false;
                    }
                    var walker=TreeWalker.ControlViewWalker;
                    var container=walker.GetParent(walker.GetParent(header));
                    if(container==null)return false;
                    var options=container.FindAll(TreeScope.Descendants,Filter(CT.Button,data.sideTitle))
                        .Cast<A>().Where(b=>!b.Equals(header)&&b.Current.BoundingRectangle.Top>=header.Current.BoundingRectangle.Bottom-1).ToArray();
                    if(options.Length!=1)return false;
                    match=options[0];return true;
                },2400))return false;
                Guard();
                if(!Click(match))return false;
                return Until(HasSide,3000);
            }finally{
                try{if(popup!=null&&popup.Current.ExpandCollapseState==ExpandCollapseState.Expanded){Guard();popup.Collapse();}}catch(ElementNotAvailableException){}
            }
        }
        // Search only the left conversation. The right pane repeats the same quote.
        int direction;
        bool RevealAnchor(){
            direction=0;
            if(string.IsNullOrEmpty(data.anchor))return false;
            Guard();
            var main=MainGroup();
            var pattern=Pattern<TextPattern>(doc,TextPattern.Pattern);
            if(main==null||pattern==null)return false;
            var range=pattern.RangeFromChild(main);
            string raw=range.GetText(-1);
            var compact=new StringBuilder();var offsets=new List<int>();
            for(int i=0;i<raw.Length;i++){
                char ch=raw[i];
                if(char.IsLetterOrDigit(ch)){
                    compact.Append(char.ToLowerInvariant(ch));offsets.Add(i);
                }
            }
            string text=compact.ToString();
            int hit=text.IndexOf(data.anchor,StringComparison.Ordinal),length=data.anchor.Length;
            if(!data.repeated&&hit>=0&&text.LastIndexOf(data.anchor,StringComparison.Ordinal)!=hit)return false;
            // Formatting and inline widgets can separate pieces of a multi-line quote.
            if(hit<0){
                int best=13;
                for(int i=0;i+best<data.anchor.Length;i++){
                    for(int size=data.anchor.Length-i;size>best;size--){
                        string piece=data.anchor.Substring(i,size);
                        int j=text.IndexOf(piece,StringComparison.Ordinal);
                        if(j<0||text.LastIndexOf(piece,StringComparison.Ordinal)!=j)continue;
                        hit=j;length=best=size;break;
                    }
                }
            }
            if(hit<0){
                bool prev=!string.IsNullOrEmpty(data.beforeAnchor)&&data.beforeAnchor.Length>=10&&text.Contains(data.beforeAnchor);
                bool next=!string.IsNullOrEmpty(data.afterAnchor)&&data.afterAnchor.Length>=10&&text.Contains(data.afterAnchor);
                if(prev!=next)direction=prev?1:-1;
                return false;
            }
            int start=offsets[hit],end=offsets[hit+length-1]+1;
            string fragment=raw.Substring(start,end-start);
            var target=range.FindText(fragment,false,false);
            if(target==null){
                foreach(string line in fragment.Split('\r','\n','\uFFFC').OrderByDescending(x=>x.Length)){
                    if(line.Trim().Length<4||raw.IndexOf(line,StringComparison.Ordinal)!=raw.LastIndexOf(line,StringComparison.Ordinal))continue;
                    target=range.FindText(line,false,false);if(target!=null)break;
                }
            }
            if(target==null)return false;
            var area=main.Current.BoundingRectangle;
            Func<bool> visible=()=>target.GetBoundingRectangles().Any(r=>r.Top>=area.Top&&r.Top<area.Bottom-145&&r.Left<area.Right);
            if(visible())return true;
            Guard();target.ScrollIntoView(true);Thread.Sleep(220);
            if(visible())return true;
            var item=Pattern<ScrollItemPattern>(target.GetEnclosingElement(),ScrollItemPattern.Pattern);
            if(item!=null){Guard();item.ScrollIntoView();Thread.Sleep(220);}
            return visible();
        }
        bool WaitForMain(){
            return Until(()=>{
                var a=Find(A.FromHandle(window),CT.Document);
                if(a==null||a.Current.Name.Trim()!=data.mainTitle||Find(a,CT.ToolBar)==null)return false;
                doc=a;return MainGroup()!=null;
            },5500);
        }
        public void Latest(){
            if(!WaitForMain())return;
            Thread.Sleep(350);
            // Codex can restore the previous quote on mount. Target the main
            // transcript only, never send global End keys to a focused editor.
            int settled=0;bool invoked=false;
            Until(()=>{
                Guard();
                var main=MainGroup();
                var scroll=Pattern<ScrollPattern>(main,ScrollPattern.Pattern);
                if(scroll==null)return false;
                if(!scroll.Current.VerticallyScrollable||scroll.Current.VerticalScrollPercent>=99.99)
                    return ++settled>=3;
                settled=0;
                var down=invoked?null:main.FindFirst(TreeScope.Descendants,new OrCondition(
                    Filter(CT.Button,"滚动到底部"),Filter(CT.Button,"Scroll to bottom")));
                Guard();
                if(!Click(down))scroll.SetScrollPercent(ScrollPattern.NoScroll,100);
                invoked=true;
                Thread.Sleep(240);
                return false;
            },2200);
        }
        public string Open(){
            if(!WaitForMain())return "未能确认主会话，请在 Codex 核对";
            Thread.Sleep(450);
            string matched=data.repeated?"本轮有多处相同引用，已显示首处匹配":"";
            if(data.exact&&Find(doc,CT.TabItem,data.sideTitle)!=null&&HasSide()&&RevealAnchor())return matched;
            bool jump=Jump();
            if(!Panel())return "主会话已打开，请在「摘要」中选择侧边聊天";
            Thread.Sleep(350);
            bool exact=RevealAnchor();
            if(!exact&&data.exact){
                // Virtualized transcripts sometimes land one message off after reflow.
                // Move only while a known neighboring turn confirms the direction.
                if(direction==0){Thread.Sleep(300);exact=RevealAnchor();}
                int step=direction;
                var scroll=Pattern<ScrollPattern>(MainGroup(),ScrollPattern.Pattern);
                for(int k=0;!exact&&k<4&&scroll!=null&&step!=0&&direction==step;k++){
                    Guard();
                    scroll.Scroll(ScrollAmount.NoAmount,step>0?ScrollAmount.LargeIncrement:ScrollAmount.LargeDecrement);
                    Thread.Sleep(250);exact=RevealAnchor();
                }
            }
            if(!data.exact&&jump)return "引用不唯一或缺失，已按时间估算位置";
            if(!exact)return jump?"已请求跳转到第 "+data.turn+" 条消息，未确认原文可见":"已打开两个对话，未能定位原文";
            return matched;
        }
    }
}
