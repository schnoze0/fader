using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;

partial class Studio
{
    const string FaderName = "Fader Microphone";
    void RunPreview()
    {
        if (Environment.GetEnvironmentVariable("FADER_IDLE_TEST") == "1")
        {
            mic.SelectedIndex = 0;
            Start();
            StartShortcuts();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            timer.Interval = TimeSpan.FromMilliseconds(44);
            timer.Tick += (s, e) =>
            {
                Tick();
                if (elapsed.Elapsed.TotalSeconds >= 12)
                {
                    if (!live) File.WriteAllText(preview + ".error", notice.Text);
                    Close();
                }
            };
            timer.Start();
            return;
        }
        Dispatcher.BeginInvoke(new Action(() =>
        {
            bool closed = false;
            try
            {
                if (Environment.GetEnvironmentVariable("FADER_TRAY_TEST") != null)
                {
                    Closed += (sender, args) => closed = true;
                    exitRequested = false;
                    Close();
                    if (overlay == null || closed) throw new Exception("No close prompt");
                    CloseOverlay();
                    Close();
                    MinimizeToTray();
                    if (IsVisible || !tray.Visible || overlay != null) throw new Exception("Tray hide");
                    tray.ContextMenu.MenuItems[0].PerformClick();
                    if (!IsVisible || tray.Visible || closed) throw new Exception("Tray open");
                    Close();
                    MinimizeToTray();
                    tray.ContextMenu.MenuItems[2].PerformClick();
                    if (!closed || tray != null) throw new Exception("Tray exit");
                    File.WriteAllText(preview + ".ok", "Tray checks passed");
                    return;
                }
                if (Environment.GetEnvironmentVariable("FADER_TEST_NAMING") == "1")
                {
                    if (namingError != "" || virtualName != FaderName || mic.Items.Cast<string>().Any(n => n.StartsWith(FaderName))) throw new Exception("Naming: " + namingError + " / " + virtualName);
                    mic.SelectedIndex = 0; Start(); RefreshDevices(); Tick();
                    if (!live || virtualName != FaderName) throw new Exception("Refresh after rename");
                }
                foreach (var weight in new[] { FontWeights.Normal, FontWeights.SemiBold })
                {
                    var type = new Typeface(FontFamily, FontStyles.Normal, weight, FontStretches.Normal);
                    var sample = new FormattedText("Fader", Inv, FlowDirection.LeftToRight, type, 16, Brushes.White, 1.0);
                    var drawing = new DrawingGroup();
                    using (var dc = drawing.Open()) dc.DrawText(sample, new Point());
                    var uri = FirstFont(drawing);
                    if (uri == null || !uri.LocalPath.ToUpperInvariant().Contains(weight == FontWeights.Normal ? "SOURCESANS3-REGULAR" : "SOURCESANS3-SEMIBOLD")) throw new Exception("Unexpected font " + uri);
                }
                if(Environment.GetEnvironmentVariable("FADER_PORTABLE")!=null){
                    if(!black || selected!=1 || boards.Count!=2 || boards[1].Name!="Stars" || Current.Count!=2 ||
                       !Looping(Current[0]) || !Layer(Current[1]) || Binding(Current[1])!=70 || Binding(StopAllId)!=119 ||
                       paths.Values.Any(x=>!File.Exists(x)))throw new Exception("Moved library settings");
                    Save();
                }
                if(Environment.GetEnvironmentVariable("FADER_MIXER")!=null) SwitchPage(true,false);
                if(Environment.GetEnvironmentVariable("FADER_RESIZE")!=null){
                    foreach(var size in new[]{new Size(1240,860),new Size(1046,465),new Size(620,460),new Size(910,700),new Size(966,685),new Size(1040,700)}){
                        Width=size.Width; Height=size.Height; UpdateLayout();
                        foreach(int page in new[]{0,1,2,0}){
                            SwitchPage(page==1,page==2);UpdateLayout();
                            foreach(var part in new[]{routingPanel,mixerPanel,monitorPanel,boardPanel,eqPanel,voiceView}){
                                if(part.Visibility!=Visibility.Visible)continue;
                                var corner=part.TranslatePoint(new Point(part.ActualWidth,part.ActualHeight),(FrameworkElement)Content);
                                if(corner.X>ActualWidth+1 ||corner.Y>ActualHeight+1||part.ActualHeight<50||(part==mixerPanel && part.ActualHeight>328))
                                    throw new Exception("Bounds "+size+" "+corner+" "+part.ActualWidth+"x"+part.ActualHeight+" actual "+ActualWidth+" "+ActualHeight);
                            }
                        }
                    }
                }
                string testFile = Environment.GetEnvironmentVariable("FADER_TEST_CLIP");
                if (!String.IsNullOrEmpty(testFile)) CheckWindow(testFile);
                string favoriteTest = Environment.GetEnvironmentVariable("FADER_FAVORITE_TEST");
                if (favoriteTest != null) CheckFavorites(favoriteTest);
                string folderTest = Environment.GetEnvironmentVariable("FADER_FOLDER_TEST");
                if (folderTest != null) CheckFolderImport(folderTest);
                string boardTest = Environment.GetEnvironmentVariable("FADER_BOARD");
                if (boardTest != null) CheckBoard(boardTest);
                var voicePreview=Environment.GetEnvironmentVariable("FADER_VOICES");
                if(voicePreview!=null){
                    showVoices=true;
                    if(voicePreview=="quick" || voicePreview=="active" || voicePreview=="inactive"){
                        loading=true;
                        mic.SelectedIndex=mic.Items.Add("USB Microphone");
                        loading=false;
                        live=connected=true;
                        voiceOn=voicePreview!="inactive";
                        voiceState=voiceOn?"active":"off";
                        prefs["voice"]=voicePreview=="quick"?"Dragon":"Caio";
                    }
                    Paint();
                    if(voicePreview=="quick" && (VoiceSpec!="quick_dragon" || quickGrid.Visibility!=Visibility.Visible))throw new Exception("Quick voice");
                    if((string)voicePower.Content!=L(voiceOn?"Turn Off":"Turn On"))throw new Exception("Voice action");
                }
                if(Environment.GetEnvironmentVariable("FADER_OFFER")!=null){
                    installed=false; PaintVoice(); VoicePrompt();
                    ((Border)overlay.Children[0]).BeginAnimation(OpacityProperty,null);
                }
                string panel = Environment.GetEnvironmentVariable("FADER_PANEL");
                if (panel != null)
                {
                    if (panel == "add") Browse(); else if (panel == "close") ShowCloseChoice(); else if (panel == "pitch") PitchPanel(); else if (panel == "bind") Bind(Current[0]); else if (panel == "remove") ConfirmRemoval(Current.Last()); else Settings();

                    if (panel == "pitch" && Environment.GetEnvironmentVariable("FADER_PITCH_TEST") != null)
                    {
                        if (v[1] != -9 || v[40] != -16 || v[41] != 0 || v[42] != 0) throw new Exception("Legacy pitch defaults");
                        setters[41](-4.5); setters[42](7);
                        if (!Values().EndsWith(",-4.5,7,0") || Values().Split(',').Length != 43 || !dirty || !saveNeeded) throw new Exception("Pitch routing");
                        Save();
                    }
                    var card = (Border)overlay.Children[0]; card.BeginAnimation(OpacityProperty, null);
                }
                var limiterTest = Environment.GetEnvironmentVariable("FADER_LIMITER_TEST");
                if (limiterTest != null)
                {
                    if (limiterTest == "new") {
                        if (limiterToggle.IsChecked != false || !Values().EndsWith(",0") || Get("language") != SetupLanguage.Text("Name")) throw new Exception("Default settings");
                        limiterToggle.IsChecked = true;
                        limiterToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        prefs["language"] = "Español";
                        Save();
                    } else if (limiterToggle.IsChecked != true || Get("language") != "Español") throw new Exception("Preferences");
                    if (!Values().EndsWith(",1")) throw new Exception("Limiter toggle");
                    Meter(1,1.5);
                    if (bars[1].Background.ToString()!=B("#ff505e").ToString()) throw new Exception("Clip warning");
                }
                if (Environment.GetEnvironmentVariable("FADER_ALL") != null)
                {
                    foreach (var language in languages)
                    {
                        if (language.Length != languages[0].Length || language.Any(string.IsNullOrWhiteSpace)) throw new Exception("Translation table " + language[0]);
                        prefs["language"] = language[0]; BuildView(); UpdateLayout();
                        Settings(); UpdateLayout(); CloseOverlay();
                        if (preset.Items.Count != 7 || mode.Items.Count != 2) throw new Exception("Missing controls");
                    }
                }
                UpdateLayout();
                if (WindowState == WindowState.Maximized)
                {
                    var pos = PointToScreen(new Point(0, ActualHeight));
                    var info = new DisplayInfo { size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(DisplayInfo)) };
                    GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info);
                    File.WriteAllText(preview + ".bounds", pos.Y + " / " + info.endY);
                }
                Screenshot();
            }
            catch (Exception ex) { File.WriteAllText(preview + ".error", ex.ToString()); }
            finally { if (!closed) ExitFader(); }
        }), DispatcherPriority.ApplicationIdle); return;
    }
    static Uri FirstFont(Drawing drawing)
    {
        var text = drawing as GlyphRunDrawing;
        if (text != null) return text.GlyphRun.GlyphTypeface.FontUri;
        var group = drawing as DrawingGroup;
        return group == null ? null : group.Children.Select(FirstFont).FirstOrDefault(u => u != null);
    }
    static TextBox FindField(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var node = VisualTreeHelper.GetChild(root, i); var box = node as TextBox;
            if (box != null && Convert.ToString(box.ToolTip).StartsWith("Microphone")) return box;
            var match = FindField(node); if (match != null) return match;
        }
        return null;
    }
    void TestScrub(int id, int voice, double target)
    {
        UpdateLayout();
        var bar = ((Grid)((Grid)cards[id].Child).Children[1]).Children.OfType<Scrubber>().Single();
        double x = 6 + (bar.ActualWidth - 12) * target / tracks[voice].Duration;
        bar.Begin(6);
        bar.PreviewAt(x);
        System.Threading.Thread.Sleep(90); Tick(); DrawPads();
        if (!bar.IsMouseCaptured || Math.Abs(bar.Position - target) > 1) throw new Exception("Scrub interrupted " + bar.Position);
        Finish(voice);
        bar.Commit(x);
        if (tracks.ContainsKey(voice) || !Playing(id) || Math.Abs(tracks[tracks.Keys.Max()].Ms - target) > 1) throw new Exception("Seek ignored");
    }
    void CheckStopShortcut(int first)
    {
        if (!DefaultStop || Binding(StopAllId) != 27) throw new Exception("Default shortcut");
        stopShortcut.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var body = (StackPanel)((StackPanel)((Border)overlay.Children[0]).Child).Children[1];
        var apply = ((Grid)body.Children[3]).Children.OfType<Button>().Last();
        Action<Key> press = k => captureKey(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this), 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        press(Key.F);
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (overlay == null) throw new Exception("Allowed duplicate key");
        press(Key.F8);
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (DefaultStop || bindings[StopAllId] != 119) throw new Exception("Rebinding");
        for (int i = 0; i < 12; i++) Trigger(first);
        for (int i = 0; i < 40 && tracks.Values.Count(t => t.Ms > 0) < 12; i++) { System.Threading.Thread.Sleep(30); Tick(); }
        if (tracks.Count != 12 || tracks.Values.Any(t => t.Ms <= 0)) throw new Exception("Overlapping playback " + tracks.Count);
        ProcessShortcut(StopAllId, false, true); ProcessShortcut(StopAllId, true, true);
        if (tracks.Count != 0) throw new Exception("Stop all");
        Bind(StopAllId);
        body = (StackPanel)((StackPanel)((Border)overlay.Children[0]).Child).Children[1];
        ((Grid)body.Children[2]).Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ((Grid)body.Children[3]).Children.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (Binding(StopAllId) != 0 || bindings.ContainsKey(StopAllId)) throw new Exception("Clear stop shortcut");
        prefs.Remove("stopAll"); ReloadShortcuts(); UpdateStopShortcut();
    }
    void CheckRemoval()
    {
        int id = Current.Last();
        string path = paths[id];
        Action<bool> remove = confirm =>
        {
            var line = (Grid)((Grid)cards[id].Child).Children[0];
            line.Children.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (overlay == null || !Current.Contains(id)) throw new Exception("Missing confirmation");
            var body = (StackPanel)((StackPanel)((Border)overlay.Children[0]).Child).Children[1];
            var buttons = ((Grid)body.Children[2]).Children.OfType<Button>().ToArray();
            buttons[confirm ? 1 : 0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (overlay != null || Current.Contains(id) == confirm) throw new Exception("Removal result");
        };
        SelectBoard(2); remove(false); remove(true);
        if (!boards[0].Items.Contains(id) || !paths.ContainsKey(id)) throw new Exception("Library affected");
        boards[2].Items.Add(id); SelectBoard(0); remove(false); remove(true);
        if (boards.Any(b => b.Items.Contains(id)) || paths.ContainsKey(id) || !File.Exists(path)) throw new Exception("Library removal");
        AddFiles(new[] { path }); boards[2].Items.Add(Current.Last());
    }
    void CheckFavorites(string folder)
    {
        if (folder != "reload")
        {
            AddFiles(new[] { folder });
            var ids = Current.ToArray();
            boards.Add(new Board { Name = "Mix", Items = ids.ToList() });
            Action<int> clickStar = id => {
                var line = (Grid)((Grid)cards[id].Child).Children[0];
                var controls = (Grid)line.Children[0];
                ((Button)controls.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            clickStar(ids[2]); clickStar(ids[3]); clickStar(ids[1]); clickStar(ids[1]);
            Move(ids[3], ids[2]);
            Move(ids[0], ids[3]);
            AddFiles(new[] { paths[ids[0]] });
            if (!Current.SequenceEqual(new[] {ids[3],ids[2],ids[0],ids[1]})) throw new Exception("Favorite move or import");
            Save();
        }
        if (Current.Count != 4 || !Current.Select(Favorite).SequenceEqual(new[]{true,true,false,false}) ||
            !Current.Select(id=>Path.GetFileNameWithoutExtension(paths[id])).SequenceEqual(new[]{"Thunder","Rain","Bell","Chime"}) ||
            !boards[1].Items.Take(2).SequenceEqual(Current.Take(2).Reverse()))
            throw new Exception("Favorite persistence or tab order");
    }
    void CheckFolderImport(string folder)
    {
        if (folder != "reload")
        {
            AddFiles(new[] { Path.Combine(folder, "Before.wav"), Path.Combine(folder, "Tone.wav") });
            int tone = Current.Last();
            prefs[KeyFor("key", tone)] = "70";
            prefs[KeyFor("repeat", tone)] = "1";
            prefs[KeyFor("layer", tone)] = "1";
            var incoming = Path.Combine(folder, "incoming");
            AddFiles(new[] { incoming });
            if (Current.Count != 4 || Current[0] != tone || !paths[Current.Last()].EndsWith("Tone (2).wav"))
                throw new Exception("Folder filtering, promotion or filename collision failed");
            boards.Add(new Board { Name = "Mix", Items = Current.Skip(1).ToList() });
            SelectBoard(1);
            AddFiles(new[] { incoming, Path.Combine(incoming, "Alias.wav") });
            AddFiles(new[] { incoming });
            Save();
        }
        if (paths.Count != 4 || Directory.GetFiles(data.Sounds).Length != 4 || selected != 1 ||
            !Current.Select(id => Path.GetFileName(paths[id])).SequenceEqual(new[] { "Tone.wav", "New.WAV", "Tone (2).wav", "Before.wav" }) ||
            Binding(Current[0]) != 70 || !Looping(Current[0]) || !Layer(Current[0]))
            throw new Exception("Folder duplicate, order or shortcuts failed");
    }
    void CheckBoard(string folder)
    {
        if (folder == "reload")
        {
            if (boards.Count != 3 || boards[1].Items.Count != 2 || !Layer(Current[0]) || !black || Binding(Current[0]) != 70) throw new Exception("Reload failed");
            return;
        }
        SetPreset(5); setters[2](0); mic.SelectedIndex = 0; Start();
        AddFiles(Directory.GetFiles(folder, "*.wav").OrderBy(x => x)); UpdateLayout();
        if (Current.Any(Layer)) throw new Exception("Unexpected overlap");
        int first = Current[1]; Move(first, Current[0]);
        if (Current[0] != first) throw new Exception("Reorder");
        boards.Add(new Board { Name = "Favorites", Items = Current.Take(2).ToList() });
        boards.Add(new Board { Name = "Music", Items = Current.Skip(1).ToList() });
        SelectBoard(1); SelectBoard(0);
        prefs[KeyFor("layer", first)] = "1"; prefs[KeyFor("key", first)] = "70";
        prefs[KeyFor("repeat", Current[1])] = "1";
        CheckRemoval();
        CheckStopShortcut(first);
        Trigger(first); Trigger(first); var voice = tracks.Keys.Max();
        for (int i = 0; i < 12; i++) { System.Threading.Thread.Sleep(30); Tick(); }
        if (tracks.Count != 2 || tracks[voice].Ms == 0 || tracks[voice].Duration < 9000) throw new Exception("Overlap/duration " + notice.Text);
        TestScrub(first, voice, 7000);
        for (int i = 0; i < 12; i++) { System.Threading.Thread.Sleep(30); Tick(); }
        if (tracks.Count != 2 || tracks[tracks.Keys.Max()].Ms <= 7000) throw new Exception("Seek forward");
        TestScrub(first, tracks.Keys.Max(), 3200);
        for (int i = 0; i < 12; i++) { System.Threading.Thread.Sleep(30); Tick(); }
        if (tracks.Count != 2 || tracks[tracks.Keys.Max()].Ms <= 3200 || tracks[tracks.Keys.Max()].Ms > 5000) throw new Exception("Seek back");
        Save(); setters[2](100);
    }
    void CheckWindow(string clip)
    {
        var field = FindField((DependencyObject)Content);
        if (field == null) throw new Exception("Missing gain editor");
        field.Focus(); field.Text = "2,5"; settings.Focus();
        if (v[0] != 2.5) throw new Exception("Gain editor failed");
        setters[0](0);
        mic.SelectedIndex = 0; setters[2](200); setters[16](-60); setters[27](60);
        if (v[2] != 200 || v[16] != -60 || v[27] != 60) throw new Exception("Gain bounds failed");
        for (int j = 0; j < 6; j++)
        {
            preset.SelectedIndex = j; if (CurrentPreset() != j) throw new Exception("Preset " + j);
            setters[21](19); if (preset.SelectedIndex != 6) throw new Exception("Custom preset");
        }
        SetPreset(4); setters[2](0); Start(); AddFiles(new[] { clip });
        prefs[KeyFor("repeat", seq)] = "1"; DrawPads();
        prefs[KeyFor("key", seq)] = "65"; ReloadShortcuts();
        if (bindings[seq] != 65) throw new Exception("Binding missing");
        Bind(seq); if (overlay == null) throw new Exception("Binding UI"); CloseOverlay();
        Settings(); if (overlay == null) throw new Exception("Settings UI"); CloseOverlay();
        string outputName = Environment.GetEnvironmentVariable("FADER_TEST_OUTPUT");
        phones.SelectedIndex = 0;
        if (!String.IsNullOrWhiteSpace(outputName))
        {
            phones.SelectedIndex = Enumerable.Range(1, phones.Items.Count - 1)
              .Single(i => phones.Items[i].ToString() == outputName);
        }
        if (phones.SelectedIndex > 0) { setters[40](-60); monitoring = routeDirty = true; Tick(); }
        var oldState = WindowState; WindowState = WindowState.Minimized;
        ProcessShortcut(seq, true, true);
        ProcessShortcut(seq, false, true);
        if (!Playing(seq)) throw new Exception("Minimized shortcut failed");
        WindowState = oldState;

        for (int i = 0; i < 25; i++) { System.Threading.Thread.Sleep(40); Tick(); }
        RefreshDevices(); Tick();
        if (!Playing(seq) || !live || (phones.SelectedIndex > 0 && !monitoring)) throw new Exception("Refresh or repeat failed " + notice.Text);
        int current = tracks.Keys.First();
        TestScrub(seq, current, tracks[current].Duration / 3);
        Request("/loop", tracks.Keys.First() + " 0");
        for (int i = 0; i < 120 && tracks.Count > 0; i++) { System.Threading.Thread.Sleep(40); Tick(); }
        if (tracks.Count != 0 || notice.Text != "" || !live) throw new Exception("Playback failed " + notice.Text);
        setters[2](100); DrawPads();
    }
    void Screenshot()
    {
        var root = (FrameworkElement)Content; root.UpdateLayout();
        var image = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(root); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using (var f = File.Create(preview)) encoder.Save(f);
    }
}

