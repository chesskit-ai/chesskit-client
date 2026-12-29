namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    internal sealed partial class LocalMatch
    {
        private readonly StudioButton resources=new(){AccessibleName="Opponent resources",
            BackColor=ButtonFill,ForeColor=Amber,IconPaths=IconRenderer.Paths.Settings};

        private async void ConfigureOpponent()
        {
            if(running||engine is not {IsRemote:false} local)return;
            var manager=parentBoard._appSettingsManager;
            using var dialog=ResourceDialog(local,OpponentLimits.Read(manager.Load()),out var read);
            if(dialog.ShowDialog(this)!=DialogResult.OK || IsDisposed || engine!=local)return;
            var settings=manager.Load();
            var value=read();
            settings.MatchCpuShare=value.CpuShare;
            settings.MatchThreads=value.Threads;
            settings.MatchHash=value.Hash;
            if(!manager.Save(settings)){ state.Text="Settings could not be saved";return; }
            var previous=strength.Value;
            bool unrestricted=full.Checked;
            var selected=opponent.SelectedIndex;
            await Connect();
            if(IsDisposed||engine==null||engine.IsRemote||opponent.SelectedIndex!=selected)return;
            strength.Value=previous;
            full.Checked=unrestricted||engine.MaxElo==0;
            UpdateLimit();
        }

        private Form ResourceDialog(PracticeEngine local,OpponentLimits current,out Func<OpponentLimits> read)
        {
            var form=new Form{Text="ChessKit  |  Opponent resources",BackColor=Canvas,
                StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,AutoScaleMode=AutoScaleMode.None,
                ClientSize=new Size(S(436),S(427))};
            StudioVisual.Apply(form,Amber,IconRenderer.Paths.Cpu);
            Label TextAt(string text,int x,int y,int width,int size,Color color)
            {
                var label=new MatchLabel{Text=text,ForeColor=color,Font=new Font("Segoe UI Semibold",size),
                    UseMnemonic=false,Bounds=new Rectangle(S(x),S(y),S(width),S(27))};
                form.Controls.Add(label);
                return label;
            }
            TextAt("Local opponent",24,18,388,16,Ink);
            TextAt(local.Name,24,49,388,10,Amber);
            StudioScale Slider(int y,string title,int value,(int Min,int Max)? limits,Func<int,string> format)
            {
                var (min,max)=limits??(1,1);
                TextAt(title,24,y,265,11,Ink);
                var amount=TextAt("",305,y,113,11,limits.HasValue?Amber:Soft);
                var scale=new StudioScale{AccessibleName=title,Minimum=min,Maximum=max,Value=value,
                    Accent=Amber,Enabled=max>min,LargeChange=Math.Max(1,(max-min)/10),
                    Bounds=new Rectangle(S(20),S(y+28),S(396),S(32))};
                void Update()=>amount.Text=limits.HasValue?format(scale.Value):"Not offered";
                scale.ValueChanged+=(_,_)=>Update();
                Update();
                form.Controls.Add(scale);
                return scale;
            }
            var cpu=Slider(87,"Share of CPU budget",current.CpuShare,(10,100),v=>$"{v}%");
            var threads=Slider(159,"Search threads",current.Threads,local.ThreadRange,v=>v.ToString());
            var hash=Slider(231,"Hash table",current.Hash,local.HashRange,v=>$"{v} MB");
            TextAt(PerformanceBudget.Error==0?$"Shared CPU ceiling: {PerformanceBudget.Cpu}%   /   Overlay settings unchanged":"Shared CPU limit unavailable on this system",24,310,395,10,Soft);
            read=()=>new(cpu.Value,local.ThreadRange.HasValue?threads.Value:current.Threads,local.HashRange.HasValue?hash.Value:current.Hash);
            var apply=new StudioButton{Text="Apply",DialogResult=DialogResult.OK,BackColor=Amber,
                ForeColor=Canvas,Bounds=new Rectangle(S(245),S(365),S(167),S(38))};
            var cancel=new StudioButton{Text="Cancel",DialogResult=DialogResult.Cancel,BackColor=ButtonFill,
                ForeColor=Ink,Bounds=new Rectangle(S(24),S(365),S(135),S(38))};
            form.Controls.AddRange([apply,cancel]);
            form.AcceptButton=apply;form.CancelButton=cancel;
            return form;
        }
    }
}
