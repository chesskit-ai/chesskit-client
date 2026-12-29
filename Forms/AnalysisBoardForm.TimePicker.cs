namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    internal sealed partial class LocalMatch
    {
        private readonly StudioButton timePicker=new(){IconPaths=IconRenderer.Paths.Clock,AccessibleName="Time controls",
            BackColor=ButtonFill,ForeColor=Amber};
        private StudioClock? preset,gameClock;
        private Form? clockWindow;
        private void ShowClocks()
        {
            if(running)return;
            if(clockWindow is { IsDisposed:false }) {clockWindow.Activate();return;}
            var window=clockWindow=ClockDialog(out var read);
            window.StartPosition=FormStartPosition.Manual;
            var work=Screen.FromControl(this).WorkingArea;
            window.Location=new Point(
                Math.Clamp(Left+(Width-window.Width)/2,work.Left,Math.Max(work.Left,work.Right-window.Width)),
                Math.Clamp(Top+(Height-window.Height)/2,work.Top,Math.Max(work.Top,work.Bottom-window.Height)));
            window.FormClosed+=(_,_)=>clockWindow=null;
            window.Controls.OfType<Button>().Single(b=>b.DialogResult==DialogResult.OK).Click+=(_,_)=>{
                if(!running)SelectTime(read());
                window.Close();
            };
            window.Controls.OfType<Button>().Single(b=>b.DialogResult==DialogResult.Cancel).Click+=(_,_)=>window.Close();
            window.Show(this);
        }
        private bool applying;
        private StudioClock SelectedClock=>preset??StudioClock.Custom(Seconds[speed.SelectedIndex],
            Seconds[speed.SelectedIndex]==0?0:increment.SelectedIndex);

        private void SelectTime(StudioClock clock)
        {
            applying=true;
            try
            {
                preset=clock;
                if(speed.Items.Count>Seconds.Length)speed.Items.RemoveAt(Seconds.Length);
                int index=Array.IndexOf(Seconds,clock.Seconds);
                if(index<0||clock.After40>0||clock.Seconds==0)
                    index=speed.Items.Add(clock.After40>0?clock.Label:clock.Seconds==0?"0 min":$"{clock.Seconds/60}:{clock.Seconds%60:00}");
                speed.SelectedIndex=index;
                increment.SelectedIndex=clock.Increment;
                increment.Enabled=clock.After40==0&&!running;
                tips.SetToolTip(speed,clock.Detail);
                incrementLabel.Text=clock.IncrementStart>1?$"FROM MOVE {clock.IncrementStart}":"INCREMENT";
            }
            finally{applying=false;}
            RefreshPresets();
        }

        private Form ClockDialog(out Func<StudioClock> read)
        {
            var form=new Form{Text="ChessKit  |  Time controls",StartPosition=FormStartPosition.CenterParent,
                FormBorderStyle=FormBorderStyle.FixedDialog,ShowInTaskbar=false,BackColor=Canvas,
                AutoScaleMode=AutoScaleMode.None,MinimizeBox=false,MaximizeBox=false,ClientSize=new Size(S(606),S(438))};
            StudioVisual.Apply(form,Amber,IconRenderer.Paths.Clock);
            var current=SelectedClock;
            read=()=>current;
            Label LabelAt(string text,int x,int y,int width,int size,Color color){
                var l=new MatchLabel{Text=text,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,
                    Font=new Font("Segoe UI Semibold",size),Bounds=new Rectangle(S(x),S(y),S(width),S(36))};
                form.Controls.Add(l);return l;
            }
            StudioButton ButtonAt(string text,int x,int y,int width){
                var b=new StudioButton{Text=text,BackColor=ButtonFill,ForeColor=Ink,Font=new Font("Segoe UI Semibold",10),
                    Bounds=new Rectangle(S(x),S(y),S(width),S(37))};
                form.Controls.Add(b);return b;
            }
            LabelAt("Time controls",21,13,306,16,Ink);
            var groupLabel=LabelAt("",167,61,420,12,Soft);
            var summary=LabelAt("",21,329,565,10,Amber);
            var accept=ButtonAt("Use clock",431,377,153);
            accept.DialogResult=DialogResult.OK;accept.BackColor=Amber;accept.ForeColor=Canvas;
            var dismiss=ButtonAt("Cancel",21,377,105);dismiss.DialogResult=DialogResult.Cancel;
            form.AcceptButton=accept;form.CancelButton=dismiss;
            var tabs=new Dictionary<string,StudioButton>();
            var choices=new Dictionary<StudioClock,StudioButton>();
            var custom=new List<Control>();
            void Pick(StudioClock clock)
            {
                current=clock;summary.Text=clock.Detail;
                foreach(var (key,b) in choices)
                {
                    bool selected=key.Tag==clock.Tag;
                    b.BackColor=selected?Color.FromArgb(74,54,30):ButtonFill;
                    b.ForeColor=selected?Amber:Ink;
                }
            }
            var fields=new List<TextBox>();
            int[] maximum=[360,59,180];
            foreach(var title in new[]{"Minutes","Seconds","Increment (s)"}){
                int i=fields.Count,x=168+i*140;
                custom.Add(LabelAt(title,x,112,135,10,Soft));
                var field=new TextBox{AccessibleName=title,MaxLength=3,TextAlign=HorizontalAlignment.Center,
                    Text=(i==0?current.Seconds/60:i==1?current.Seconds%60:current.Increment).ToString(),
                    BackColor=ButtonFill,ForeColor=Ink,BorderStyle=BorderStyle.None,
                    Font=new Font("Segoe UI Semibold",14),Bounds=new Rectangle(S(x+37),S(160),S(55),S(34))};
                fields.Add(field);form.Controls.Add(field);custom.Add(field);
                field.TextChanged+=(_,_)=>Custom();
                void Step(int delta){
                    int.TryParse(field.Text,out int value);
                    field.Text=Math.Clamp((long)value+delta,0,maximum[i]).ToString();
                }
                foreach(int direction in new[]{-1,1}){
                    var step=ButtonAt("",direction<0?x:x+96,154,33);
                    step.IconPaths=direction<0?["M5 12h14"]:["M5 12h14","M12 5v14"];
                    step.AccessibleName=(direction<0?"Decrease ":"Increase ")+title;
                    step.Click+=(_,_)=>Step(direction);custom.Add(step);
                }
                field.KeyDown+=(_,e)=>{
                    if(e.KeyCode is Keys.Up or Keys.Down){Step(e.KeyCode==Keys.Up?1:-1);e.SuppressKeyPress=true;}
                };
                custom.Add(LabelAt("0 - "+maximum[i],x,195,130,9,Soft));
            }
            void Custom()
            {
                int[] values=new int[3];
                for(int i=0;i<3;i++)
                    if(!int.TryParse(fields[i].Text,out values[i])||values[i]<0||values[i]>maximum[i])
                    {
                        accept.Enabled=false;
                        summary.Text=$"{fields[i].AccessibleName}: enter a number from 0 to {maximum[i]}.";
                        return;
                    }
                int sec=values[0]*60+values[1];
                Pick(StudioClock.Custom(sec,values[2]));
                accept.Enabled=current.Initial>0;
                if(!accept.Enabled)summary.Text="Choose at least one second of time or increment.";
            }
            void Page(string group)
            {
                foreach(var (key,b) in tabs){b.ForeColor=key==group?Canvas:Soft;b.BackColor=key==group?Amber:ButtonFill;}
                foreach(var (clock,b) in choices)b.Visible=clock.Group==group;
                foreach(var control in custom)control.Visible=group=="Custom";
                groupLabel.Text=group=="FIDE"?"Tournament clocks":group=="Custom"?"Custom clock":"Minutes + increment in seconds";
                if(group=="Custom")Custom();
                else{
                    var selected=choices.Keys.FirstOrDefault(c=>c.Group==group&&c.Tag==current.Tag);
                    accept.Enabled=true;
                    Pick(selected??choices.Keys.First(c=>c.Group==group));
                }
            }
            foreach(string group in StudioClock.All.Select(c=>c.Group).Distinct().Append("Custom")){
                var tab=ButtonAt(group,21,62+tabs.Count*43,124);
                tabs.Add(group,tab);tab.Click+=(_,_)=>Page(group);
                int i=0;
                foreach(var clock in StudioClock.All.Where(c=>c.Group==group)){
                    var b=ButtonAt(clock.Label,168+(i%3)*141,106+(i/3)*44,132);
                    choices.Add(clock,b);b.AccessibleDescription=clock.Detail;
                    b.Click+=(_,_)=>Pick(clock);i++;
                }
            }
            var initialGroup=choices.ContainsKey(current)?current.Group:
                StudioClock.All.FirstOrDefault(c=>c.Tag==current.Tag)?.Group??"Custom";
            Page(initialGroup);
            return form;
        }
    }
}
