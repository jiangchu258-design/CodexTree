using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;

partial class Dock {
    Dictionary<string,string> waiting=new Dictionary<string,string>(),sideTitles=new Dictionary<string,string>();
    Dictionary<string,long> starts=new Dictionary<string,long>();
    readonly Dictionary<string,string> sideBusy=new Dictionary<string,string>();
    readonly Dictionary<string,DateTime> recentDone=new Dictionary<string,DateTime>();
    Color amber {get{return night?C("644917"):C("FFF2BA");}}
    Color amberText {get{return night?C("FFE5A0"):C("794400");}}
    string TaskId(string id){
        string child;
        if(waiting.ContainsKey(id))return id;
        if(sideBusy.TryGetValue(id,out child)&&(waiting.ContainsKey(child)||!activeThreads.Contains(id)))return child;
        return id;
    }
    bool NeedsUser(string id){return waiting.ContainsKey(TaskId(id));}
    string TaskLabel(string id,bool compact=false){
        string task=TaskId(id),kind;
        bool side=task!=id;
        string label=waiting.TryGetValue(task,out kind)?(kind=="approval"?"待审批":"待回复"):"运行中";
        long start;
        if(starts.TryGetValue(task,out start)&&start>0){
            long seconds=Math.Max(0,DateTimeOffset.UtcNow.ToUnixTimeSeconds()-start);
            string duration=seconds>=3600?(seconds/3600)+"h"+(seconds/60%60)+"m":seconds>=60?(seconds/60)+"m":seconds+"s";
            if(!compact)label+=" "+duration;
        }
        return (side?"侧聊":"")+label;
    }
    void ApplyPulse(Response m){
        starts=m.started??new Dictionary<string,long>();
        waiting=m.waiting??new Dictionary<string,string>();
        activeThreads=new HashSet<string>(m.running);
        foreach(string id in activeThreads)recentDone.Remove(id);
        bool bounce=false;
        if(m.finished!=null)foreach(string id in m.finished){
            if(activeThreads.Contains(id))continue;
            recentDone[id]=DateTime.UtcNow.AddMinutes(10);bounce=true;
        }
        if(frog!=null&&!frog.IsDisposed)frog.SetTasks(activeThreads.Count(id=>!waiting.ContainsKey(id)),waiting.Count,bounce);
        UpdateSideMarks();RefreshWork();Invalidate();
    }
    void PulseTick(){
        if(frog==null||frog.IsDisposed)return;
        frog.Step();
        HoverTick();
        if(ticks%7!=0)return;
        if(recentDone.Count!=0)foreach(var id in recentDone.Where(k=>k.Value<DateTime.UtcNow).Select(k=>k.Key).ToList())recentDone.Remove(id);
        if(quick!=null&&!quick.IsDisposed&&quick.Visible)quick.Sync();
        if(!Visible||starts.Count==0)return;
        if(MapVisible){
            Invalidate(WorkList);
            if(!SideBox.IsEmpty)Invalidate(SideBox);
            foreach(var id in activeThreads){
                string parent;Node n;
                if(index.TryGetValue(sideParents.TryGetValue(id,out parent)?parent:id,out n)&&n.box.IntersectsWith(graph))DirtyCard(n);
            }
        }else if(point==""&&!cfg.slim)Invalidate(new Rectangle(1,top,Width-2,ListHeight));
    }
    sealed partial class Frog {
        int runningCount,waitingCount,step;
        // The 160 ms poll still drives the spinner. Only the short hop needs frame ticks.
        readonly Timer hopTimer=new Timer{Interval=15};
        readonly System.Diagnostics.Stopwatch hopClock=new System.Diagnostics.Stopwatch();
        const int HopDuration=780;
        void HopTick(object sender,EventArgs e){
            if(hopClock.ElapsedMilliseconds>=HopDuration){
                hopTimer.Stop();
                hopClock.Reset();
            }
            if(Visible&&IsHandleCreated)Render();
        }
        static float Arc(double t){
            return (float)(4*t*(1-t));
        }
        // Positions are sampled from elapsed time so a busy UI never stretches the hop.
        // Squash from the feet, then follow two parabolic flights with a softer rebound.
        static void HopPose(double ms,out float rise,out float squash,out float reserve){
            rise=squash=0;
            reserve=1;
            if(ms<100)squash=.031f*Arc(ms/100);
            else if(ms<460)rise=.086f*Arc((ms-100)/360);
            else if(ms<550)squash=.024f*Arc((ms-460)/90);
            else if(ms<720)rise=.019f*Arc((ms-550)/170);
            else if(ms<HopDuration)squash=.006f*Arc((ms-720)/60);
            // Ease back to the full-size silhouette if the last badge disappeared.
            if(ms>550){
                double t=Math.Min(1,(ms-550)/(HopDuration-550));
                reserve=(float)(1-t*t*(3-2*t));
            }
        }
        public bool CanPreview {get{return Visible&&!held&&!optionsOpen;}}
        bool optionsOpen;
        public void SetTasks(int run,int wait,bool done){
            if(!done&&run==runningCount&&wait==waitingCount)return;
            runningCount=run;waitingCount=wait;
            if(done&&!hopClock.IsRunning&&Visible&&IsHandleCreated){
                hopClock.Restart();
                hopTimer.Start();
            }
            if(Visible&&IsHandleCreated)Render();
        }
        public void Step(){
            if(!Visible||!IsHandleCreated||held)return;
            if(waitingCount>0||runningCount==0)return;
            step=(step+1)%Spokes;
            Render();
        }
        const int Spokes=12;
        void PaintSpinner(Graphics g){
            float size=Math.Max(15f,Math.Min(42f,Width*.31f));
            float stroke=Math.Max(1.55f,size*.087f);
            var state=g.Save();
            g.TranslateTransform(size/2+1,size/2+1);
            g.RotateTransform(step*360f/Spokes);
            using(var halo=new Pen(Color.FromArgb(170,255,255,255),stroke+1f))
            using(var tick=new Pen(Color.Empty,stroke)){
                halo.StartCap=halo.EndCap=tick.StartCap=tick.EndCap=LineCap.Round;
                for(int i=0;i<Spokes;i++){
                    float inner=size*.255f,outer=size*.4375f;
                    tick.Color=Blend(C("505050"),C("FAFAFA"),i/(double)(Spokes-1));
                    g.DrawLine(halo,0,-inner,0,-outer);
                    g.DrawLine(tick,0,-inner,0,-outer);
                    g.RotateTransform(-360f/Spokes);
                }
            }
            g.Restore(state);
        }
        void PaintTask(Graphics g){
            if(waitingCount==0){
                if(runningCount>0)PaintSpinner(g);
                return;
            }
            float d=Math.Max(15,Math.Min(38,Width*.31f)),r=d/2,c=r+.5f;
            g.FillEllipse(Brushes.White,.5f,.5f,d,d);
            using(var fill=new SolidBrush(C("FFCD46")))g.FillEllipse(fill,2,2,d-3,d-3);
            using(var p=new Pen(C("5C3904"),Math.Max(1.8f,d*.115f))){
                p.StartCap=p.EndCap=LineCap.Round;
                g.DrawLine(p,c,c-r*.5f,c,c+r*.02f);
                g.DrawLine(p,c,c+r*.43f,c,c+r*.44f);
            }
        }
    }
}
