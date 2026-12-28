using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

partial class Dock {
    static readonly string[] accents={"BADBCF","BDD5E9","D4C9EA","EAC7D2","F1D2B6","CCD5DC","FFFFFF","191D25"};
    static readonly string[] legacy={"087654","2563CB","7553C1","B04975","BD5B1E","475569"};
    static readonly string[] palette={"薄荷奶绿","海盐雾蓝","香芋紫","草莓奶霜","杏桃奶油","燕麦灰","纯白","夜间"};
    Color runFace,runHover,runText,runEdge,runBadge,runBadgeInk;
    Color surface;
    bool night;
    Color swatch,projectFace,cardTint,cardBorder,cardHover,folderIcon,folderText;
    static Color Blend(Color a,Color b,double t){
        return Color.FromArgb((int)(a.R+(b.R-a.R)*t),(int)(a.G+(b.G-a.G)*t),(int)(a.B+(b.B-a.B)*t));
    }
    static Color Accessible(Color color){
        // Keep the accent legible on light controls, including custom yellows.
        while((color.R*299+color.G*587+color.B*114)>115000)
            color=Blend(color,Color.Black,.10);
        return color;
    }
    void ApplyAccent(string code){
        if(String.IsNullOrEmpty(code)||!System.Text.RegularExpressions.Regex.IsMatch(code,"^[0-9a-fA-F]{6}$"))code=accents[0];
        cfg.accent=code.ToUpperInvariant();swatch=C(code);
        // Preserve the hue of a pastel fill when deriving high-contrast text.
        int min=Math.Min(swatch.R,Math.Min(swatch.G,swatch.B));
        var hue=Color.FromArgb(swatch.R-min,swatch.G-min,swatch.B-min);
        if(min>110)green=Accessible(Color.FromArgb(64+hue.R,70+hue.G,74+hue.B));
        else green=Accessible(swatch);
        pine=Blend(green,C("212737"),.49);
        projectFace=min>160?swatch:Blend(Color.White,swatch,.36);
        soft=Blend(Color.White,projectFace,.36);pale=Blend(Color.White,projectFace,.74);
        edge=Blend(projectFace,green,.29);cardTint=Blend(Color.White,projectFace,.65);
        cardBorder=Blend(Color.White,green,.18);cardHover=Blend(Color.White,green,.55);
        folderIcon=green;folderText=Blend(pine,green,.46);
        night=cfg.accent=="191D25";
        surface=night?C("252D39"):Color.White;
        ink=night?C("E9EDF4"):C("252C2A");dim=night?C("B6C2D0"):C("6C7674");
        border=night?C("37404F"):C("E3E8E5");
        todoFill=night?C("59402E"):C("FFE9D4");todoEdge=night?C("DFAD78"):C("E9B88C");
        todoHover=night?C("674934"):C("FFE1C4");
        if(night){
            edge=C("596D83");soft=C("344252");pale=C("324D47");
            green=C("9BDFC5");pine=C("DDF8EE");projectFace=C("31474B");
            cardBorder=C("44505E");cardTint=pale;cardHover=C("84B9AB");
            folderIcon=green;folderText=C("C2DDDC");
        }else if(cfg.accent=="FFFFFF"){
            projectFace=Color.White;edge=C("A7B6BE");
            green=C("386B5E");pine=C("253F3B");soft=C("F0F4F6");pale=cardTint=C("E5F4EE");
            folderIcon=green;folderText=C("506369");
        }
        runFace=night?C("104832"):C("CCF5DC");
        runHover=night?C("18583E"):C("B8F0CD");
        runText=night?C("DCFFEB"):C("104C32");
        runEdge=night?C("61E5A7"):C("20A269");
        runBadge=night?C("78F0B3"):C("10794A");
        runBadgeInk=night?C("0C3827"):Color.White;
        menus.Night=night;
        BackColor=detail.BackColor=surface;detail.ForeColor=ink;
        Invalidate();
    }
    ToolStripMenuItem ThemeMenu(){
        var m=new ToolStripMenuItem("主题颜色");
        for(int i=0;i<accents.Length;i++){
            string code=accents[i];
            var item=new ToolStripMenuItem(palette[i]){Checked=cfg.accent==code};
            var icon=new Bitmap(16,16);
            using(var g=Graphics.FromImage(icon))using(var b=new SolidBrush(C(code))){
                g.SmoothingMode=SmoothingMode.AntiAlias;g.FillEllipse(b,1,1,14,14);if(code=="FFFFFF")g.DrawEllipse(Pens.Silver,1,1,13,13);
            }
            item.Image=icon;
            item.Disposed+=(s,e)=>icon.Dispose();
            item.Click+=(s,e)=>{ApplyAccent(code);Changed();};
            m.DropDownItems.Add(item);
        }
        m.DropDownItems.Add(new ToolStripSeparator());
        m.DropDownItems.Add("自定义颜色…",null,(s,e)=>{
            using(var picker=new ColorDialog{Color=swatch,FullOpen=true,AnyColor=true}){
                if(picker.ShowDialog(this)==DialogResult.OK){
                    ApplyAccent((picker.Color.ToArgb()&0xffffff).ToString("X6"));Changed();
                }
            }
        });
        return m;
    }

    string lastThreadClick,listPress,canvasOpenToken;
    bool doublePress;
    void ArmConversation(MouseEventArgs e){
        doublePress=e.Clicks==2;
        if(!doublePress)lastThreadClick=null;
    }
    void ConversationClick(string id){
        if(doublePress&&lastThreadClick==id){
            lastThreadClick=null;
            // Only canvas double-clicks request a receipt. List and context-menu opens stay visible.
            canvasOpenToken=MapVisible?Guid.NewGuid().ToString("N"):null;
            Send("open "+id+(canvasOpenToken==null?"":" "+canvasOpenToken));
        }else lastThreadClick=id;
    }
    void ReleaseList(MouseEventArgs e){
        var id=listPress;listPress=null;
        int i=Index(e.Y);
        if(id!=null&&e.Button==MouseButtons.Left&&i>=0&&i<lines.Count&&lines[i].id==id)
            ConversationClick(id);
    }
}
