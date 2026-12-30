using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Text;
using System.Collections.Generic;

partial class Dock {
    const string PlanChanged="清单已经更新或日期已变化，请重新打开编辑。";
    static string PlanLink(string line){
        int tab=line==null?-1:line.IndexOf('\t');
        return tab<0?"":line.Substring(tab+1);
    }
    static string PlanText(string line){
        return PlanLabel(line).Substring(line.IndexOf(' ')+1).Trim();
    }
    string PlanTitle(Entry t){
        int i;
        return planOrder.TryGetValue(t.id,out i)?PlanText(planLines[i]):t.name;
    }
    void DailyOption(ContextMenuStrip menu,Entry t){
        if(t.header||t.archived)return;
        int i;
        string line=planDate==DateTime.Today&&planOrder.TryGetValue(t.id,out i)?planLines[i]:null;
        menu.Items.Add(line==null?"加入今日待办…":"编辑今日待办…",null,(s,e)=>EditPlan(line,t));
    }
    void PlanMenu(Point pt,string line){
        var menu=menus.Prepare(false);menu.Font=normal;
        if(line!=""){
            DailyCheckOption(menu,line,false);
            menu.Items.Add("编辑待办与关联…",null,(s,e)=>EditPlan(line));
            menu.Items.Add("删除这条待办…",null,(s,e)=>DeletePlan(line));
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add("新增今日待办…",null,(s,e)=>EditPlan(null));
        if(ManualToday)menu.Items.Add("恢复今日默认顺序",null,(s,e)=>ResetDay());
        menu.Show(this,pt);
    }
    void DeletePlan(string line){
        var previous=planSource;var date=DateTime.Today;
        if(!Confirm("删除清单条目","从清单删除「"+PlanText(line)+"」？\n关联的会话和单独设置的图钉都会保留。"))return;
        var error=WritePlan(previous,date,line,null);
        if(error!=null)MessageBox.Show(this,error,"每日待办");
    }
    void EditPlan(string line,Entry seed=null){
        var previous=planSource;var date=DateTime.Today;
        if(line!=null&&(previous==null||!previous.Any(x=>object.ReferenceEquals(x,line)))){
            MessageBox.Show(this,PlanChanged,"每日待办");return;
        }
        if(line==null&&previous!=null&&planDate!=date&&
           !Confirm("新建今日清单","现有清单日期为 "+previous[0]+"。保存后将备份该清单，并新建今天的清单。是否继续？"))return;
        tips.Hide(this);CloseQuick();
        using(var f=new PlanEditor(this,line,seed)){
            f.Commit=value=>WritePlan(previous,date,line,value);
            f.ShowDialog(this);
        }
    }

    // Keep the original row by identity, even with repeated text, duplicate links or a drag override.
    string WritePlan(string[] previous,DateTime day,string before,string after){
        string tmp=null;
        try{
            if(day!=DateTime.Today||previous!=planSource)return PlanChanged;
            int at=before==null?-1:previous==null?-1:Array.FindIndex(previous,x=>object.ReferenceEquals(x,before));
            if(before!=null&&at<1)return PlanChanged;
            if(before==after)return null;
            if(after!=null){
                if(PlanRank(after)<0||PlanText(after)==""||after.IndexOfAny(new[]{'\r','\n'})>=0)
                    return "请输入单行待办内容。";
                if(PlanLink(after)!=""&&PlanLink(before)!=PlanLink(after)&&PlanThread(after)==null)
                    return "所选会话已归档或不可用，请重新选择。";
            }
            var rows=previous==null||(before==null&&planDate!=day)
                ?new List<string>{day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)}:previous.ToList();
            if(at<0)rows.Add(after);
            else if(after==null)rows.RemoveAt(at);
            else rows[at]=after;
            var output=rows.Take(1).Concat(rows.Skip(1).OrderBy(PlanRank)).ToArray();
            byte[] data=Encoding.UTF8.GetBytes(string.Join("\r\n",output)+"\r\n");
            if(data.Length>4096)return "清单超过 4096 字节，请缩短内容后保存。";
            tmp=planPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllBytes(tmp,data);
            // The daily planner may have replaced the file while the modal editor was open.
            if(previous==null){
                if(File.Exists(planPath))return "清单已存在或格式异常，未覆盖原文件。请刷新后再试。";
                File.Move(tmp,planPath);
            }else{
                DateTime seen;
                var current=ReadPlanFile(out seen);
                if(current==null||!current.SequenceEqual(previous))return PlanChanged;
                File.Replace(tmp,planPath,planPath+".bak");
            }
            tmp=null;
            // Dragging affects today only. A relink follows the row, not the previous conversation.
            if(ManualToday&&planDate==day){
                var keys=cfg.dayOrder.ToList();
                string oldKey=before==null?null:PlanKey(before),newKey=after==null?null:PlanKey(after);
                int position=oldKey==null?-1:keys.IndexOf(oldKey);
                if(position>=0&&!output.Skip(1).Any(x=>PlanKey(x)==oldKey))keys.RemoveAt(position);
                if(newKey!=null&&(before==null||PlanRank(before)!=PlanRank(after))){
                    keys.Remove(newKey);
                    // The first lower-priority row on screen can differ from the first one on disk.
                    var ranks=output.Skip(1).GroupBy(PlanKey).ToDictionary(g=>g.Key,g=>g.Select(PlanRank).Min());
                    int dest=keys.FindIndex(k=>ranks.ContainsKey(k)&&ranks[k]>ranks[newKey]);
                    if(dest<0)dest=keys.FindLastIndex(ranks.ContainsKey)+1;
                    keys.Insert(dest,newKey);
                }else if(newKey!=null&&oldKey!=newKey&&position>=0){
                    int other=keys.IndexOf(newKey);
                    if(other>=0&&other<position)position--;
                    keys.Remove(newKey);
                    keys.Insert(position,newKey);
                }
                cfg.dayOrder=keys.Distinct().ToArray();
                Changed();
            }
            CarryDailyCompletion(output,before,after);
            ReloadPlan();
            if(planSource==null||!planSource.SequenceEqual(output))return "写入后清单已变化，请重新打开核对。";
            if(after!=null){
                int i=Array.IndexOf(planLines,after);
                planCollapsed=false;smallPlanOpen=true;
                planScroll=Math.Max(0,i-PlanCapacity);
            }
            if(quick!=null&&!quick.IsDisposed)quick.Sync();
            Invalidate();
            return null;
        }catch(IOException){return "无法写入清单，文件可能正被占用或已移走。请稍后重试。";}
        catch(UnauthorizedAccessException){return "清单目录不可写，请检查权限。";}
        finally{if(tmp!=null)try{File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }

    sealed class PlanEditor:Form {
        readonly Dock d;
        readonly TextBox title=new TextBox(),search=new TextBox();
        readonly ComboBox rank=new ComboBox();
        readonly ListBox choices=new ListBox();
        readonly Label selection=new Label(),empty=new Label();
        readonly Button clear=new Button(),ok=new Button();
        readonly List<Entry> options;
        string link;
        public Func<string,string> Commit;
        Label Hint(string text,int x,int y,int width){
            var l=new Label{Text=text,Bounds=new Rectangle(x,y,width,23),ForeColor=d.dim,
                Font=d.small,TextAlign=ContentAlignment.MiddleLeft};
            Controls.Add(l);return l;
        }
        void Field(Control field,int x,int y,int width){
            field.SetBounds(x,y,width,28);field.BackColor=d.soft;field.ForeColor=d.ink;
            Controls.Add(field);
        }
        void ActionButton(Button b,string label,int x,int y,bool primary){
            b.Text=label;b.SetBounds(x,y,90,34);b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;
            b.BackColor=primary?C("167858"):d.soft;b.ForeColor=primary?Color.White:d.ink;
            b.Cursor=Cursors.Hand;Controls.Add(b);
        }
        public PlanEditor(Dock owner,string line,Entry seed){
            d=owner;
            Text=line==null?"新增今日待办":"编辑待办  ·  "+d.planSource[0];
            StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
            MinimizeBox=MaximizeBox=ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.None;Font=d.normal;BackColor=d.surface;ForeColor=d.ink;
            ClientSize=new Size(510,462);
            Hint("待办内容",22,13,326);Hint("优先级",392,13,90);
            Field(title,22,40,355);title.MaxLength=512;
            title.Text=line!=null?PlanText(line):seed==null?"":seed.name;
            rank.DropDownStyle=ComboBoxStyle.DropDownList;rank.FlatStyle=FlatStyle.Flat;
            int priority=line!=null?PlanRank(line):1;
            foreach(int n in new[]{0,1,2,priority}.Distinct())rank.Items.Add("P"+n);
            rank.SelectedItem="P"+priority;Field(rank,392,39,96);
            Hint("关联会话    ·    输入项目名或会话名查找，单击选中",22,82,460);
            Field(search,22,109,466);
            choices.SetBounds(22,146,466,179);choices.IntegralHeight=false;choices.Height=179;
            choices.BorderStyle=BorderStyle.None;choices.BackColor=d.soft;choices.ForeColor=d.ink;
            choices.DrawMode=DrawMode.OwnerDrawFixed;choices.ItemHeight=44;
            choices.DrawItem+=DrawChoice;Controls.Add(choices);
            empty.Bounds=choices.Bounds;empty.TextAlign=ContentAlignment.MiddleCenter;
            empty.BackColor=d.soft;empty.ForeColor=d.dim;Controls.Add(empty);
            selection.SetBounds(22,333,365,34);selection.TextAlign=ContentAlignment.MiddleLeft;
            selection.AutoEllipsis=true;selection.UseMnemonic=false;Controls.Add(selection);
            ActionButton(clear,"解除关联",398,333,false);
            Hint("仅修改本机清单，保留原会话名称和手动图钉。",22,373,466);
            var cancel=new Button{DialogResult=DialogResult.Cancel};
            ActionButton(cancel,"取消",298,410,false);ActionButton(ok,"保存",398,410,true);
            CancelButton=cancel;AcceptButton=ok;
            link=line!=null?PlanLink(line):seed==null?"":seed.id;
            options=d.entries.Where(t=>!t.archived&&!t.header&&IsGuid(t.id))
                .OrderByDescending(t=>t.id==link).ThenByDescending(t=>t.updated).ToList();
            choices.SelectedIndexChanged+=(s,e)=>{
                var t=choices.SelectedItem as Entry;
                if(t!=null){link=t.id;ShowLink();}
            };
            clear.Click+=(s,e)=>{link="";choices.ClearSelected();ShowLink();};
            search.TextChanged+=(s,e)=>Filter();
            search.KeyDown+=(s,e)=>{
                if(e.KeyCode!=Keys.Down||choices.Items.Count==0)return;
                choices.Focus();choices.SelectedIndex=0;e.SuppressKeyPress=true;
            };
            ok.Click+=(s,e)=>{
                string text=title.Text.Trim();
                if(text==""||text.IndexOfAny(new[]{'\t','\r','\n'})>=0){
                    MessageBox.Show(this,"请填写单行待办内容，不含制表符。","每日待办");title.Focus();return;
                }
                string error=Commit(rank.Text+" "+text+(link==""?"":"\t"+link));
                if(error!=null){MessageBox.Show(this,error,"每日待办");return;}
                DialogResult=DialogResult.OK;
            };
            Filter();ShowLink();
            Shown+=(s,e)=>{title.Focus();title.SelectAll();};
        }
        static bool IsGuid(string id){Guid value;return Guid.TryParseExact(id,"D",out value);}
        string Project(Entry entry){
            string project;
            return d.workProjects.TryGetValue(entry.project??"",out project)?project:"未归属项目";
        }
        void ShowLink(){
            var t=options.FirstOrDefault(x=>x.id==link);
            selection.Text=link==""?"未关联会话":t==null?"原会话暂不可用 · 保留原关联":"已选  ·  "+Project(t)+"  /  "+t.name;
            selection.ForeColor=link==""?d.dim:d.green;
            clear.Enabled=link!="";choices.Invalidate();
        }
        void Filter(){
            string q=search.Text.Trim();
            choices.BeginUpdate();choices.Items.Clear();
            foreach(var t in options){
                if(q!=""&&(t.name??"").IndexOf(q,StringComparison.OrdinalIgnoreCase)<0&&
                   Project(t).IndexOf(q,StringComparison.OrdinalIgnoreCase)<0)continue;
                int i=choices.Items.Add(t);
                if(t.id==link)choices.SelectedIndex=i;
            }
            choices.EndUpdate();
            empty.Text=q==""?"暂无可关联的会话":"没有匹配的会话，请换个关键词";
            empty.Visible=choices.Items.Count==0;choices.Visible=choices.Items.Count>0;
        }
        void DrawChoice(object sender,DrawItemEventArgs e){
            if(e.Index<0||e.Index>=choices.Items.Count)return;
            var t=(Entry)choices.Items[e.Index];var b=e.Bounds;
            bool selected=t.id==link;
            using(var brush=new SolidBrush(selected?d.pale:d.soft))e.Graphics.FillRectangle(brush,b);
            d.LabelAt(e.Graphics,t.name,d.normal,selected?d.green:d.ink,11,b.Y+2,b.Width-41,22);
            d.LabelAt(e.Graphics,Project(t)+"   ·   "+t.id.Substring(t.id.Length-6),d.small,d.dim,11,b.Y+22,b.Width-40,19);
            if(selected)d.LabelAt(e.Graphics,"✓",d.bold,d.green,b.Right-32,b.Y,28,b.Height,true);
        }
    }
}
