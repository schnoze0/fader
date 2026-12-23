using System;
using System.Windows;
using System.Windows.Controls;

partial class Studio
{
    Grid workspace, workspaceTabs, topBar, monitorBody;
    Border routingPanel, mixerPanel, monitorPanel, eqPanel, boardPanel;
    Button mixerTab;
    bool mixerPage, compact;
    bool? horizontalMonitor;

    void SwitchPage(bool mixer,bool voices)
    {
        mixerPage=mixer;
        showVoices=voices;
        PaintVoice();
    }

    void BuildWorkspace(Grid root)
    {
        workspace=Add(root,Gap(Col(286,12,0),15,0,15),0,1);
        for(int i=0;i<7;i++)workspace.RowDefinitions.Add(new RowDefinition());
        horizontalMonitor=null;
        routingPanel=Add(workspace,Routing());
        mixerPanel=Add(workspace,Mixer());
        monitorPanel=Add(workspace,Monitor());
        eqPanel=Add(workspace,Equalizer());
        boardPanel=Add(workspace,Soundboard());
        VoicePage(workspace);
        root.SizeChanged+=(s,e)=>{if(s==host)ArrangeWorkspace();};
        ArrangeWorkspace();
    }
    static void Place(FrameworkElement box,bool visible,int col,int row,int cols=1,int rows=1)
    {
        box.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        Grid.SetColumn(box,col);Grid.SetColumnSpan(box,cols);
        Grid.SetRow(box,row);Grid.SetRowSpan(box,rows);
    }
    void LayoutMonitor(bool wide)
    {
        if(horizontalMonitor==wide)return;
        horizontalMonitor=wide;
        var g=monitorBody;
        g.RowDefinitions.Clear();g.ColumnDefinitions.Clear();
        if(wide){
            foreach(var w in new[]{212,156,0,236})
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?new GridLength(1,GridUnitType.Star):new GridLength(w)});
        }else{
            foreach(var h in new[]{27,40,39,51,26})
                g.RowDefinitions.Add(new RowDefinition{Height=new GridLength(h)});
        }
        for(int i=0;i<g.Children.Count;i++){
            var child=(FrameworkElement)g.Children[i];
            Place(child,!wide||i!=4,wide?i:0,wide?0:i);
            child.Margin=wide?new Thickness(i==0?0:16,0,0,0):new Thickness(0,i==3?6:0,0,0);
        }
        monitorPanel.MaxHeight=wide?84:214;
        monitorPanel.VerticalAlignment=wide?VerticalAlignment.Stretch:VerticalAlignment.Top;
    }
    void ArrangeWorkspace()
    {
        if(workspace==null||host.ActualWidth<400||host.ActualHeight<350)return;
        double width=host.ActualWidth-30,height=host.ActualHeight-75;
        compact=width<936 || height<609;
        bool wide=!compact && height>=710 && !showVoices;
        if(!compact || showVoices)mixerPage=false;
        bool tools=!compact||mixerPage;
        bool studio=!showVoices&&!mixerPage;
        bool mixerBoard=compact&&mixerPage&&height>=530;
        bool badge=width>=(compact?1010:900);
        connection.Visibility=badge?Visibility.Visible:Visibility.Collapsed;
        topBar.ColumnDefinitions[3].Width=new GridLength(badge?222:0);
        workspaceTabs.ColumnDefinitions[2].Width=new GridLength(compact?98:0);
        workspaceTabs.ColumnDefinitions[3].Width=new GridLength(compact?4:0);
        mixerTab.Visibility=compact?Visibility.Visible:Visibility.Collapsed;
        studioTab.Background=B(studio?"#403851":"Transparent");
        mixerTab.Background=B(mixerPage?"#403851":"Transparent");
        double side=compact?Math.Min(410,width*.46):Math.Min(355,Math.Max(286,width*.245));
        workspace.ColumnDefinitions[0].Width=new GridLength(side);
        double top=compact?Math.Min(365,Math.Max(250,height-224)):Math.Min(405,Math.Max(385,height-226));
        double[] rows=compact
            ?(mixerPage?new double[]{99,12,214,12,height-337,0,0}:new double[]{top,12,height-top-12,0,0,0,0})
            :new double[]{99,12,top-111,12,wide?84:height-top-12,wide?12:0,wide?height-top-108:0};
        for(int i=0;i<rows.Length;i++)workspace.RowDefinitions[i].Height=new GridLength(Math.Max(0,rows[i]));
        Place(routingPanel,tools,0,0);
        Place(mixerPanel,tools,compact?2:0,compact?0:2,1,compact?3:1);
        Place(monitorPanel,tools,0,compact?2:4,wide?3:1);
        LayoutMonitor(wide);
        Place(eqPanel,studio,compact?0:2,0,compact?3:1,compact?1:3);
        Place(boardPanel,studio||mixerBoard,compact||wide?0:2,mixerBoard?4:compact?2:wide?6:4,compact||wide?3:1);
        Place(voiceView,showVoices,compact?0:2,0,compact?3:1,7);
        double boardWidth=compact||wide?width:width-side-12;
        int columns=Math.Max(2,Math.Min(5,(int)((boardWidth-40)/302)));
        if(columns!=padColumns){padColumns=columns;DrawPads();}
    }
}
