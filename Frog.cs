using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

partial class Dock {
    Frog frog;
    void AttachFrog(){
        frog=new Frog(cfg,ToggleFromFrog,Changed,Quit);
        frog.SetUnread(unreadThreads.Count);
        frog.Show();
        Activated+=(s,e)=>frog.Raise();
    }
    void ToggleFromFrog(){
        if(Visible&&inFront){Slim();return;}
        FindHost();
        if(host==IntPtr.Zero){
            MessageBox.Show(frog,"请先打开 Codex 桌面客户端。","会话树");
            return;
        }
        cfg.slim=false;if(MapVisible)RequestFocus();BringHost(host);Follow();LayoutDetail();Changed();
        if(Visible){Activate();frog.Raise();}
    }

    // Per-pixel alpha leaves the outside of the silhouette click-through.
    sealed partial class Frog:Form {
        [StructLayout(LayoutKind.Sequential,Pack=1)]
        struct BlendFunction {public byte op,flags,alpha,format;}
        [DllImport("user32.dll",SetLastError=true)]
        static extern bool UpdateLayeredWindow(IntPtr h,IntPtr dest,ref Point pt,ref Size size,
            IntPtr src,ref Point origin,uint key,ref BlendFunction blend,uint flags);
        [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
        readonly MenuHost options=new MenuHost();
        readonly Settings prefs;
        readonly Action toggle,saveSettings,quit;
        readonly Bitmap picture;
        bool held,drag;
        Point start,anchor;
        protected override CreateParams CreateParams {
            get{var p=base.CreateParams;p.ExStyle|=0x80000|0x80|0x08000000;return p;}
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        public Frog(Settings settings,Action open,Action changed,Action exit){
            prefs=settings;toggle=open;saveSettings=changed;quit=exit;
            FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            Text="CodexTree · 奶蛙";ShowInTaskbar=false;TopMost=true;Cursor=Cursors.Hand;
            AutoScaleMode=AutoScaleMode.None;
            using(var stream=typeof(Frog).Assembly.GetManifestResourceStream("frog.png"))
            using(var img=Image.FromStream(stream))picture=new Bitmap(img);
            if(prefs.frogSize<40||prefs.frogSize>160)prefs.frogSize=80;
            if(prefs.frogOpacity<20||prefs.frogOpacity>100)prefs.frogOpacity=100;
            Size=new Size(prefs.frogSize,prefs.frogSize);
            var a=Screen.PrimaryScreen.WorkingArea;
            Location=Bounded(new Point(prefs.frogX??(a.Right-Width-24),prefs.frogY??(a.Bottom-Height-56)));
            hopTimer.Tick+=HopTick;
            Shown+=(s,e)=>Render();
        }
        protected override void Dispose(bool disposing){
            if(disposing){hopTimer.Dispose();options.Dispose();if(picture!=null)picture.Dispose();}
            base.Dispose(disposing);
        }
        public void Raise(){
            if(Visible&&!IsDisposed)SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x13);
        }
        Point Bounded(Point p){
            var a=Screen.FromRectangle(new Rectangle(p,Size)).WorkingArea;
            return new Point(Math.Max(a.Left,Math.Min(p.X,a.Right-Width)),Math.Max(a.Top,Math.Min(p.Y,a.Bottom-Height)));
        }
        void Remember(){
            Location=Bounded(Location);prefs.frogX=Left;prefs.frogY=Top;saveSettings();
        }
        public int UnreadCount {get;private set;}
        public void SetUnread(int count){
            count=Math.Max(0,count);
            if(IsDisposed||count==UnreadCount)return;
            UnreadCount=count;
            if(Visible&&IsHandleCreated)Render();
        }
        void PaintCount(Graphics g){
            string label=UnreadCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            float h=Math.Max(15f,Math.Min(38f,Width*.30f));
            float w=Math.Min(Width-1,h*(1+.32f*(label.Length-1)));
            float x=Width-w-.5f,y=.5f,ring=Math.Max(1.25f,h*.082f);
            using(var rim=Round(x,y,w,h,h/2))
            using(var fill=Round(x+ring,y+ring,w-2*ring,h-2*ring,h/2-ring))
            using(var red=new SolidBrush(unreadColor))
            using(var digits=new GraphicsPath())
            using(var family=new FontFamily("Segoe UI"))
            using(var format=StringFormat.GenericTypographic){
                g.FillPath(Brushes.White,rim);g.FillPath(red,fill);
                digits.AddString(label,family,(int)FontStyle.Bold,32,PointF.Empty,format);
                var b=digits.GetBounds();
                float scale=Math.Min((w-2*ring-h*.25f)/b.Width,(h-2*ring)*.60f/b.Height);
                using(var transform=new Matrix(scale,0,0,scale,
                    x+w/2-(b.Left+b.Width/2)*scale,y+h/2-(b.Top+b.Height/2)*scale)){
                    digits.Transform(transform);g.FillPath(Brushes.White,digits);
                }
            }
        }
        // The launcher outline follows the uploaded art in its original 500 x 488 coordinate space.
        public Bitmap Surface(){
            var b=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(b))
            using(var brush=new TextureBrush(picture))
            using(var path=new GraphicsPath()){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                // Reserve space above the eyes inside the existing window, including at 40 px.
                float rise=0,squash=0,reserve=0;
                if(hopClock.IsRunning)HopPose(hopClock.Elapsed.TotalMilliseconds,out rise,out squash,out reserve);
                if(UnreadCount>0||runningCount>0||waitingCount>0)reserve=1;
                float inset=reserve*Math.Max(6f,Width*.095f);
                float press=Height*squash;
                g.TranslateTransform(0,inset+press-Height*rise);
                g.ScaleTransform((Width-inset)/400f,(Height-inset-press)/410f);
                g.TranslateTransform(-34,-39);
                path.AddBeziers(new Point[]{
                    new Point(244,47),new Point(332,47),new Point(379,120),new Point(408,198),
                    new Point(445,278),new Point(432,353),new Point(382,394),
                    new Point(366,408),new Point(370,437),new Point(350,439),
                    new Point(335,442),new Point(328,433),new Point(322,424),
                    new Point(304,424),new Point(282,424),new Point(265,424),
                    new Point(255,448),new Point(229,448),new Point(214,424),
                    new Point(200,400),new Point(158,401),new Point(119,404),
                    new Point(79,405),new Point(53,361),new Point(42,307),
                    new Point(32,250),new Point(59,174),new Point(96,122),
                    new Point(130,72),new Point(192,48),new Point(244,47)});
                g.FillPath(brush,path);
                g.ResetTransform();PaintTask(g);if(UnreadCount>0)PaintCount(g);
            }
            return b;
        }
        void Render(){
            using(var bmp=Surface()){
                IntPtr dc=CreateCompatibleDC(IntPtr.Zero),bits=bmp.GetHbitmap(Color.FromArgb(0)),old=SelectObject(dc,bits);
                try{
                    Point at=Location,origin=Point.Empty;Size size=Size;
                    var blend=new BlendFunction{alpha=(byte)(255*prefs.frogOpacity/100),format=1};
                    if(!UpdateLayeredWindow(Handle,IntPtr.Zero,ref at,ref size,dc,ref origin,0,ref blend,2))
                        throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                }finally{SelectObject(dc,old);DeleteObject(bits);DeleteDC(dc);}
            }
        }
        public void Adjust(int size,int opacity){
            var center=new Point(Left+Width/2,Top+Height/2);
            prefs.frogSize=size;prefs.frogOpacity=opacity;
            Size=new Size(size,size);Location=new Point(center.X-size/2,center.Y-size/2);
            Remember();Render();
        }
        ToolStripMenuItem Options(bool size){
            var menu=new ToolStripMenuItem(size?"奶蛙大小":"不透明度");
            foreach(int value in size?new[]{40,56,64,80,96,128,160}:new[]{20,40,60,80,90,100}){
                var choice=new ToolStripMenuItem(value+(size?" px":"%")){Checked=value==(size?prefs.frogSize:prefs.frogOpacity)};
                choice.Click+=(s,e)=>Adjust(size?value:prefs.frogSize,size?prefs.frogOpacity:value);
                menu.DropDownItems.Add(choice);
            }
            return menu;
        }
        void ShowOptions(Point at){
            options.Night=prefs.accent=="191D25";
            var menu=options.Prepare();
            menu.Items.Add(Options(true));menu.Items.Add(Options(false));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出会话树",null,(s,e)=>BeginInvoke(quit));
            optionsOpen=true;menu.Closed-=OptionsClosed;menu.Closed+=OptionsClosed;menu.Show(this,at);
        }
        void OptionsClosed(object sender,ToolStripDropDownClosedEventArgs e){optionsOpen=false;}
        protected override void OnMouseDown(MouseEventArgs e){
            if(e.Button!=MouseButtons.Left)return;
            held=true;drag=false;start=PointToScreen(e.Location);anchor=Location;Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e){
            if(!held)return;
            var q=PointToScreen(e.Location);int x=q.X-start.X,y=q.Y-start.Y;
            if(!drag&&Math.Abs(x)<4&&Math.Abs(y)<4)return;
            drag=true;Location=new Point(anchor.X+x,anchor.Y+y);
        }
        protected override void OnMouseUp(MouseEventArgs e){
            if(e.Button==MouseButtons.Right&&!held){ShowOptions(e.Location);return;}
            if(!held||e.Button!=MouseButtons.Left)return;
            held=false;Capture=false;
            if(drag)Remember();else toggle();
        }
        protected override void OnMouseCaptureChanged(EventArgs e){
            if(held&&!Capture){held=false;if(drag)Remember();}
            base.OnMouseCaptureChanged(e);
        }
    }
}
