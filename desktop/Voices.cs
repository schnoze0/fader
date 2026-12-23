using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

partial class Studio
{
    static readonly string[] VoiceNames = "Iris Miles Alba Leo Hana Ren Mei Wei Camille Jules Lena Felix Viola Elio Clara Caio Yuna Joon Anya Lev Lyra Nova Sage Ember Sprite Elf Oracle Siren Wraith Goblin Dragon Titan".Split(' ');
    static readonly string[] Origins = "en es ja zh fr de it pt ko ru".Split(' ');
    readonly StackPanel[] waves = new StackPanel[VoiceNames.Length];
    readonly Button[] voiceCards = new Button[VoiceNames.Length];
    UniformGrid originals,quickGrid;
    Button originalsButton,quickButton;
    bool? quickPage;
    Button studioTab, voiceTab, voicePower;
    Border voiceView;
    TextBlock voiceStatus;
    bool showVoices, voiceOn;
    string voiceState = "off";
    bool installed = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Voice", "fader-voice.exe"));
    int SelectedVoice { get { return Math.Max(0, Array.IndexOf(VoiceNames, Get("voice"))); } }
    string VoiceSpec { get { int i = SelectedVoice; if(i>=20)return "quick_"+VoiceNames[i].ToLowerInvariant(); return Origins[i/2] + (i%2==0 ? "_female" : "_male"); } }

    void ChangeVoice(bool enable)
    {
        Request("/voice", enable ? VoiceSpec : "off");
        voiceOn = enable;
        voiceState = enable ? "loading" : "off";
        PaintVoice();
    }
    void PaintVoice()
    {
        if (voiceStatus == null) return;
        ArrangeWorkspace();
        voiceTab.Background = B(showVoices ? "#403851" : "Transparent");
        bool failed = voiceState == "failed";
        string color = failed ? Pink : voiceOn ? Mint : Muted;
        voiceTab.Foreground = B(voiceOn ? color : White);
        voiceTab.Content = (voiceOn ? (failed ? "!  " : "●  ") : "") + L("Voice changer");
        voicePower.IsEnabled = !installed || voiceOn || (live && mic.SelectedIndex>0);
        voicePower.Content = L(!installed?"Install":voiceOn ? "Turn Off" : "Turn On");
        voicePower.Background = B(voiceOn ? "#403851" : Mint);
        voicePower.Foreground = B(voiceOn ? White : Ink);
        voiceStatus.Foreground = B(color);
        voiceStatus.Text = !installed ? L("Install the voice pack") : failed ? L("Voice failed · mic muted") :
            !live ? L("Offline") : !voiceOn ? (mic.SelectedIndex<=0 ? L("Choose a microphone") : L("Off")) :
            VoiceNames[SelectedVoice] + "   →   " + virtualName + "   ·   " + (voiceState=="active" ? L("Live") : "…");
        bool quick=quickPage??(SelectedVoice>=20);
        originals.Visibility=quick?Visibility.Collapsed:Visibility.Visible;
        quickGrid.Visibility=quick?Visibility.Visible:Visibility.Collapsed;
        originalsButton.Background=B(quick?"Transparent":"#403851");
        quickButton.Background=B(quick?"#403851":"Transparent");
        originalsButton.Foreground=B(quick?Muted:White);
        quickButton.Foreground=B(quick?Mint:Muted);
        for (int i=0;i<voiceCards.Length;i++)
        {
            foreach(Border bar in waves[i].Children) bar.Background=B(i==SelectedVoice?Ink:Palette[i%12]);
            voiceCards[i].Background = B(i==SelectedVoice ? Lilac : "#383248");
            voiceCards[i].Foreground = B(i==SelectedVoice ? Ink : White);
        }
    }
    void VoicePage(Grid layout)
    {
        var body = Rows(39,0,47);
        voiceView = Add(layout, Box(body), 2);
        var head=Add(body,Col(0,128,4,144));
        Add(head, Heading("\uE720","Voice changer",Pink));
        originalsButton=Add(head,Btn("Originals",()=>{quickPage=false;PaintVoice();}),1);
        quickButton=Add(head,Btn("Quick voices",()=>{quickPage=true;PaintVoice();}),3);
        originals=Add(body,Gap(new UniformGrid {Columns=4,Rows=5},-4,4,-4,6),0,1);
        quickGrid=Add(body,Gap(new UniformGrid {Columns=4,Rows=3},-4,4,-4,6),0,1);
        string[] styles={"Natural","Bright","Warm","Deep"};
        for (int i=0;i<voiceCards.Length;i++)
        {
            int index=i;
            var line = H();
            bool fast=i>=20;
            if(fast) line.Orientation=Orientation.Vertical;
            var bars = waves[i] = H();
            bars.HorizontalAlignment=HorizontalAlignment.Center;
            for(int j=0;j<7;j++)
                bars.Children.Add(new Border { Width=3,Height=6+Math.Abs(Math.Sin((i+2)*0.74+j*1.8))*(j==0||j==6?6:20),Background=B(i==SelectedVoice?Ink:Palette[i%12]),Margin=new Thickness(1,0,1,0),CornerRadius=new CornerRadius(2) });
            line.Children.Add(Gap(bars,0,0,fast?0:12,fast?9:0));
            var label = new StackPanel { Width=fast?110:54 };
            string caption=fast?L(i<24?styles[i-20]:"Fantasy"):Origins[i/2].ToUpperInvariant()+"  ·  "+(i%2==0?"F":"M");
            var align=fast?TextAlignment.Center:TextAlignment.Left;
            label.Children.Add(new TextBlock { Text=VoiceNames[i], FontSize=fast?18:16,TextAlignment=align });
            label.Children.Add(new TextBlock { Text=caption, FontSize=fast?12:11,Opacity=.8,TextAlignment=align });
            line.Children.Add(label);
            var card = voiceCards[i] = Btn(line, () => {
                if (index==SelectedVoice) return;
                prefs["voice"]=VoiceNames[index]; saveNeeded=true;
                if (voiceOn) ChangeVoice(true); else PaintVoice();
            });
            card.VerticalAlignment=VerticalAlignment.Stretch;
            (fast?quickGrid:originals).Children.Add(Gap(card,4,4,4,4));
        }
        var bottom = Add(body,Col(0,126),0,2);
        voiceStatus=Add(bottom,Txt("",14,Muted,true));
        voicePower=Add(bottom,Btn("Turn On",()=>{if(installed)ChangeVoice(!voiceOn);else VoicePrompt();}),1);
        voicePower.Height=36;
    }
}
