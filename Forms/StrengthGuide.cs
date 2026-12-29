namespace ChessKit;

internal sealed class StrengthGuide : Form
{
    internal StrengthGuide(string name,EngineSeat? seat,PlayerStrength.Estimate? estimate,int reported=0)
    {
        int S(int n)=>Dpi.Scale(this,n);
        var accent=seat==null?StudioVisual.Profile:StudioVisual.Review;
        Text="ChessKit  |  Understanding Elo";
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=MinimizeBox=ShowInTaskbar=false;
        StartPosition=FormStartPosition.CenterParent;
        AutoScaleMode=AutoScaleMode.None;
        StudioVisual.Apply(this,accent,IconRenderer.Paths.Gauge);
        BackColor=Color.FromArgb(19,21,25);
        ForeColor=Color.FromArgb(236,240,244);
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        int w=Math.Min(area.Width-S(48),S(550));
        var body=new Panel {AutoScroll=true,BackColor=BackColor};
        Controls.Add(body);
        int y=S(10),padding=S(25),width=w-padding*2-SystemInformation.VerticalScrollBarWidth;
        void Line(string text,float size,Color color,bool bold=false,int space=9)
        {
            var label=new Label{UseMnemonic=false,Text=text,ForeColor=color,
                Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular)};
            int height=label.GetPreferredSize(new Size(width,0)).Height+S(3);
            label.SetBounds(padding,y,width,height);
            body.Controls.Add(label);
            y+=height+S(space);
        }
        var muted=Color.FromArgb(188,201,218);
        Line(seat==null?"PLAYER ESTIMATE":"ENGINE STRENGTH",9,accent,true,4);
        Line(name.Length>50?name[..49]+"...":name,17,ForeColor,true,5);
        if(seat==null&&reported>0)
        {
            Line($"{reported} Elo   /   PGN rating",12,accent,true,6);
            Line("Reported by the game file, not verified by ChessKit. This rating is not used to predict this player's strength.",10,muted);
            if(estimate?.Rated!=true||reported is <1400 or >2850)
            {
                Line("No independent rating shown",11,ForeColor,true,4);
                Line("Use a complete tournament game with both ratings in the 1400-2850 reference pool, a result and at least 15 evaluated decisions per side. Move quality alone can miss elite strength by hundreds of points.",10,muted);
            }
            else Line("Independent game estimate",11,ForeColor,true,4);
        }
        bool show=reported==0 || (reported is >=1400 and <=2850 && estimate?.Rated==true);
        if(show) Line(seat?.Label(name,estimate)??estimate?.ToString()??"More evaluated moves needed",12,accent,true,16);

        if(seat!=null)
        {
            Line("What this number means",11,ForeColor,true,3);
            Line(seat.Mode switch
            {
                "Target"=>"The opponent was sent this UCI Elo target with strength limiting enabled. It is not a measured rating. The engine's calibration, thinking time and hardware affect the result.",
                "Mixed"=>"The engine played with different targets or switched between limited and full strength. There is no single rating for this game.",
                "Unused"=>"The opponent never made a move. No strength setting was applied to a move.",
                "Reported"=>"This rating came from the imported PGN. Its rating pool, hardware and time control are not verified by ChessKit.",
                "Full"=>"No UCI Elo limit was applied. Full strength is not the top value of the slider. It depends on hardware, engine build and time per move.",
                _=>"This game identifies an engine but does not record its strength settings. Its actual playing level is unknown."
            },10,muted,false,15);
            if(EngineSeat.Reference(name) is int reference)
            {
                Line($"{reference} Elo   /   CCRL Blitz",11,ForeColor,true,3);
                Line($"Reference for {name}, 64-bit, single CPU, 25 Dec 2026. This is a result against other engines under list conditions, not a FIDE rating or a measurement of this game. The analysis depth is separate from the opponent's strength.",10,muted);
                var link=new LinkLabel{Text="Open the CCRL Blitz rating list",AutoSize=true,Location=new Point(padding,y),LinkColor=accent,Font=new Font("Segoe UI",10)};
                link.LinkClicked+=(_,_)=>{
                    try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://computerchess.org.uk/404/rating_list_all.html"){UseShellExecute=true});}
                    catch(System.ComponentModel.Win32Exception){link.Text="computerchess.org.uk/404/rating_list_all.html";}
                };
                body.Controls.Add(link);y+=S(38);
            }
            else if(seat.NeedsProxy(name))
            {
                Line("Why the result is inconclusive",11,ForeColor,true,4);
                Line("No matching engine benchmark is available. A proxy compares these moves with human tournament play, not with other engines. It cannot measure the engine's Elo. Short games may have too little evidence even for that comparison.",10,muted);
            }
        }
        if(show&&(seat==null||seat.NeedsProxy(name)))
        {
            Line(estimate==null?"Which moves count?":$"{estimate.Decisions} decisions   /   {estimate.Games} game"+(estimate.Games==1?"":"s"),11,ForeColor,true,3);
            Line("One game needs 41 half-moves and 15 evaluated decisions per side. We skip the first six moves by each side, missing scores and positions already four pawns or more from equal.",10,muted,false,13);
            Line("How the estimate is built",11,ForeColor,true,3);
            Line("A model compares evaluation losses, the frequency of small and large slips, position balance, captures and checks with human tournament games. It does not use this player's published rating. "+
                (estimate?.Rated==true?"This estimate uses the opponent rating and game result too.":"No rated opponent context. Single-game ranges are unreliable for elite play."),10,muted,false,13);
            if(seat==null)
            {
                Line("How to read the range",11,ForeColor,true,3);
                Line("The range is based on errors for other players, not personal odds. Elite players can be substantially underestimated. Reference coverage is for tournament ratings 1400-2850 overall, not for your rating group. A short game, a different time control or a shallow search can change the estimate substantially.",10,muted);
                Line("Use Player profile for multiple games. One game can mislead. This is not an official or online rating.",10,muted);
            }
        }
        int height=Math.Min(y+S(12),area.Height-S(142));
        body.SetBounds(0,S(8),w,height);
        var done=new AnalysisBoardForm.StudioButton{Text="Got it",BackColor=accent,ForeColor=BackColor,
            Font=new Font("Segoe UI",10,FontStyle.Bold),DialogResult=DialogResult.OK};
        done.SetBounds(w-S(141),body.Bottom+S(10),S(112),S(36));
        Controls.Add(done);AcceptButton=CancelButton=done;
        done.Click+=(_,_)=>{if(!Modal)Close();};
        ClientSize=new Size(w,done.Bottom+S(18));
    }
}
