using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

partial class Studio
{
    sealed class Board
    {
        public string Name;
        public List<int> Items = new List<int>();
    }
    readonly List<Board> boards = new List<Board>();
    int selected;
    List<int> Current { get { return boards[selected].Items; } }
    Button editTab;
    StackPanel tabs;
    ScrollViewer padScroll, tabScroll;
    const string DragType = "Fader.SoundId";
    int dragging;
    void LoadBoards()
    {
        var library = new Board { Name = "" }; boards.Add(library);
        foreach (string path in files) { paths[++seq] = path; library.Items.Add(seq); }
        int count; int.TryParse(Get("boards"), out count);
        for (int i = 1; i <= Math.Min(count, prefs.Count); i++)
        {
            var data = Get("board" + i).Split('\t');
            if (data[0].Length == 0) continue;
            var tab = new Board { Name = data[0] };
            foreach (string entry in data.Skip(1))
            {
                int n; if (int.TryParse(entry, out n) && n >= 0 && n < library.Items.Count && !tab.Items.Contains(library.Items[n])) tab.Items.Add(library.Items[n]);
            }
            boards.Add(tab);
        }
        foreach (var board in boards) FavoritesFirst(board);
        if (!int.TryParse(Get("selected"), out selected) || selected < 0 || selected >= boards.Count) selected = 0;
    }
    void StoreBoards()
    {
        if (boards.Count == 0) return;
        files.Clear(); files.AddRange(boards[0].Items.Select(id => paths[id]));
        var order = boards[0].Items.Select((id, i) => new { id, i }).ToDictionary(x => x.id, x => x.i);
        prefs["boards"] = (boards.Count - 1).ToString(); prefs["selected"] = selected.ToString();
        for (int i = 1; i < boards.Count; i++) prefs["board" + i] = boards[i].Name + "\t" + String.Join("\t", boards[i].Items.Select(id => order[id]));
        prefs.Remove("board" + boards.Count);
    }
    void SelectBoard(int index)
    {
        selected = index; saveNeeded = true; DrawTabs(); DrawPads(); padScroll.ScrollToTop();
        tabs.UpdateLayout(); ((FrameworkElement)tabs.Children[index]).BringIntoView();
    }
    void EditBoard(bool create)
    {
        var body = new StackPanel(); var name = Add(body, new TextBox { Height = 36, Text = create ? "" : boards[selected].Name, MaxLength = 40 });
        var error = Add(body, Gap(Txt("", 12, Pink), 0, 6));
        if (!create)
        {
            Add(body, Btn("Delete tab", () => { boards.RemoveAt(selected); CloseOverlay(); SelectBoard(0); }, "Transparent", Pink));
        }
        Action apply = () =>
        {
            var label = name.Text.Trim().Replace('\t', ' ');
            if (label == "" || boards.Where((b, i) => create || i != selected).Any(b => String.Equals(b.Name, label, StringComparison.CurrentCultureIgnoreCase))) { error.Text = L("Tab name"); return; }
            if (create) { boards.Add(new Board { Name = label }); selected = boards.Count - 1; }
            else boards[selected].Name = label;
            CloseOverlay(); SelectBoard(selected);
        };
        name.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; apply(); } };
        Add(body, Actions(apply)); ShowPanel(create ? "New tab" : "Tab name", "\uE8B7", body);
        name.Focus(); name.SelectAll();
    }
    void DrawTabs()
    {
        editTab.IsEnabled = selected != 0; tabs.Children.Clear();
        for (int i = 0; i < boards.Count; i++)
        {
            int index = i; bool active = selected == i;
            string name = i == 0 ? L("All sounds") : boards[i].Name;
            var tab = Add(tabs, Gap(Btn(name, () => SelectBoard(index), active ? "#403851" : "Transparent", active ? Lilac : Muted), 0, 0, 5));
            var tabTitle = Txt("", 12, active ? Lilac : Muted, true); tabTitle.Text = name; tab.Content = tabTitle; tab.MaxWidth = 210; tab.ToolTip = name; tab.FontSize = 12; tab.MinHeight = 26; tab.Padding = new Thickness(11, 3, 11, 3);
            tab.AllowDrop = true;
            tab.DragOver += (s, e) =>
            {
                if (dragging == 0 && !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                tab.Background = B("#544061"); e.Effects = DragDropEffects.Copy; e.Handled = true;
            };
            tab.DragLeave += (s, e) => tab.Background = B(active ? "#403851" : "Transparent");
            tab.Drop += (s, e) =>
            {
                if (dragging != 0)
                {
                    if (!boards[index].Items.Contains(dragging)) boards[index].Items.Add(dragging);
                    FavoritesFirst(boards[index]);
                    SelectBoard(index);
                }
                else if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    SelectBoard(index); ImportSounds((string[])e.Data.GetData(DataFormats.FileDrop));
                }
                e.Handled = true;
            };
            tab.MouseRightButtonUp += (s, e) => { if (index > 0) { SelectBoard(index); EditBoard(false); } };
        }
    }
    int importing;
    bool closeAfterImports;
    readonly System.Threading.SemaphoreSlim copyLock=new System.Threading.SemaphoreSlim(1,1);
    sealed class ImportResult
    {
        public readonly List<KeyValuePair<string,string>> Copies = new List<KeyValuePair<string,string>>();
        public string Error;
    }
    ImportResult CopySounds(IEnumerable<string> additions, string[] existing)
    {
        var batch = new PortableLibrary.ImportBatch(data, existing);
        var result = new ImportResult();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in additions)
        {
            try {
                var sources = Directory.Exists(entry)
                    ? Directory.EnumerateFiles(entry)
                        .Where(f => AudioExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                        .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToArray()
                    : new[] { entry };
                foreach (var source in sources)
                {
                    if (!seen.Add(source)) continue;
                    try { result.Copies.Add(new KeyValuePair<string,string>(source, batch.Copy(source))); }
                    catch (Exception ex) { result.Error = ex.Message; }
                }
            } catch (Exception ex) { result.Error = ex.Message; }
        }
        return result;
    }
    async void ImportSounds(string[] additions)
    {
        if(storageError!=null){Warn(storageError);return;}
        var board=boards[selected];
        importing++;
        await copyLock.WaitAsync();
        try {
            var existing = paths.Values.ToArray();
            var result = await System.Threading.Tasks.Task.Run(() => CopySounds(additions, existing));
            ApplySounds(board, result);
            Save();
        } catch (Exception ex) { Warn("Cannot copy sound · " + ex.Message); }
        finally {
            copyLock.Release();
            if(--importing==0&&closeAfterImports)Close();
        }
    }
#if CHECK_UI
    void AddFiles(IEnumerable<string> additions)
    {
        ApplySounds(boards[selected], CopySounds(additions, paths.Values.ToArray()));
    }
#endif
    void ApplySounds(Board board, ImportResult result)
    {
        if (!boards.Contains(board)) board = boards[0];
        var previous = new HashSet<int>(boards[0].Items);
        var promoted = new List<int>();
        var seen = new HashSet<int>();
        foreach (var copy in result.Copies)
        {
            int id = AddPortableSound(copy.Key, copy.Value);
            if (!seen.Add(id)) continue;
            if (previous.Contains(id)) promoted.Add(id);
            else if (board != boards[0]) board.Items.Add(id);
        }
        if (promoted.Count > 0)
        {
            board.Items.RemoveAll(id => seen.Contains(id) && previous.Contains(id));
            board.Items.InsertRange(0, promoted);
            FavoritesFirst(board);
        }
        saveNeeded = true;
        ReloadShortcuts(); DrawPads();
        if (board == boards[selected] && promoted.Count > 0) padScroll.ScrollToTop();
        if (result.Error != null) Warn("Cannot copy sound · " + result.Error);
        else if (result.Copies.Count == 0) Warn(L("No audio files found"));
        else if (notice.Text == L("No audio files found")) Warn("");
    }
    int AddPortableSound(string source,string file)
    {
            int id = paths.FirstOrDefault(pair => String.Equals(pair.Value, file, StringComparison.OrdinalIgnoreCase)).Key;
            if(id==0){
                string name = Path.GetFileName(source);
                id = paths.FirstOrDefault(pair => String.Equals(Path.GetFileName(pair.Value), name,
                    StringComparison.OrdinalIgnoreCase) && !File.Exists(pair.Value)).Key;
                if(id!=0){
                    foreach(var kind in new[]{"key","repeat","layer","favorite"}){
                        var old=KeyFor(kind,id);
                        if(prefs.ContainsKey(old)){prefs[kind+":"+data.Relative(file)]=prefs[old];prefs.Remove(old);}
                    }
                    paths[id]=file;
                }
            }
            if (id == 0) { id = ++seq; paths[id] = file; boards[0].Items.Add(id); }
            return id;
    }
    void ConfirmRemoval(int id)
    {
        var board = boards[selected];
        var body = new StackPanel();
        var file = Add(body, Txt("", 16, White, true));
        file.Text = Path.GetFileName(paths[id]);
        file.ToolTip = paths[id];
        var message = Add(body, Gap(Txt("", 14, Muted), 0, 8));
        message.Text = selected == 0 ? L("Remove from all tabs? The file stays on your device.")
            : L("Remove from “{0}” only? The sound stays in All sounds.").Replace("{0}", board.Name);
        message.TextWrapping = TextWrapping.Wrap;
        var buttons = Add(body, Gap(Col(0, 10, 0), 0, 18));
        var cancel = Add(buttons, Btn("Cancel", CloseOverlay));
        Add(buttons, Btn("Remove", () =>
        {
            CloseOverlay();
            if (boards[selected] == board && board.Items.Contains(id)) RemovePad(id);
        }, Pink, Ink), 2);
        ShowPanel("Remove", "\uE74D", body);
        cancel.Focus();
    }
    void RemovePad(int id)
    {
        if (selected != 0) Current.Remove(id);
        else
        {
            StopPad(id); foreach (var board in boards) board.Items.Remove(id);
            foreach (var field in new[] { "key", "layer", "repeat", "favorite" }) prefs.Remove(KeyFor(field, id));
            paths.Remove(id); ReloadShortcuts();
        }
        saveNeeded = true; DrawPads();
    }
    bool Favorite(int id) { return Get(KeyFor("favorite", id)) == "1"; }

    // Stable grouping preserves each tab's drag order within both groups.
    void FavoritesFirst(Board board)
    {
        board.Items = board.Items.OrderByDescending(Favorite).ToList();
    }
    void ToggleFavorite(int id)
    {
        string key = KeyFor("favorite", id);
        bool marked = !Favorite(id);
        if (marked) prefs[key] = "1"; else prefs.Remove(key);
        foreach (var board in boards)
        {
            if (!board.Items.Remove(id)) continue;
            int boundary = board.Items.TakeWhile(Favorite).Count();
            board.Items.Insert(boundary, id);
        }
        saveNeeded = true;
        DrawPads();
        if (marked) cards[id].BringIntoView();
    }
    Button FavoriteButton(int id)
    {
        bool marked = Favorite(id);
        var button = IconButton("", marked ? "Remove from favorites" : "Add to favorites", () => ToggleFavorite(id));
        var gold = B(light ? "#a56600" : "#ffda65");
        button.Content = new System.Windows.Shapes.Path {
            Data = Geometry.Parse("M8 1 L10.2 5.5 15.2 6.2 11.6 9.7 12.45 14.65 8 12.3 3.55 14.65 4.4 9.7 .8 6.2 5.8 5.5 Z"),
            Stroke = marked ? gold : B(light ? "#686868" : "#adadad"),
            Fill = marked ? gold : Brushes.Transparent, StrokeThickness = 1.35,
            StrokeLineJoin = PenLineJoin.Round, Width = 16, Height = 16
        };
        System.Windows.Automation.AutomationProperties.SetName(button, button.ToolTip.ToString());
        return button;
    }
    readonly Dictionary<int, Border> cards = new Dictionary<int, Border>();
    void Move(int from, int onto)
    {
        if (from == onto || !Current.Contains(from) || !Current.Contains(onto) || Favorite(from) != Favorite(onto)) return;
        var before = cards.ToDictionary(p => p.Key, p => p.Value.TranslatePoint(new Point(), pads));
        int n = Current.IndexOf(onto); Current.Remove(from); Current.Insert(n, from);
        saveNeeded = true; DrawPads(); pads.UpdateLayout();
        foreach (var pair in cards)
        {
            var target = pair.Value; var delta = before[pair.Key] - target.TranslatePoint(new Point(), pads);
            var translate = new TranslateTransform(); target.RenderTransform = translate;
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(delta.X, 0, TimeSpan.FromMilliseconds(165)) { EasingFunction = ease });
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(delta.Y, 0, TimeSpan.FromMilliseconds(165)) { EasingFunction = ease });
        }
    }
    void Draggable(int id, Button face, Border grip, Border card)
    {
        Point origin = new Point();
        grip.MouseLeftButtonDown += (s, e) => { origin = e.GetPosition(pads); grip.CaptureMouse(); e.Handled = true; };
        grip.MouseLeftButtonUp += (s, e) => { grip.ReleaseMouseCapture(); e.Handled = true; };
        face.PreviewMouseLeftButtonDown += (s, e) => origin = e.GetPosition(pads);
        MouseEventHandler move = (s, e) =>
        {
            var source = (UIElement)s;
            if (dragging != 0 || !source.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(pads) - origin).Length < 6) return;
            dragging = id; source.ReleaseMouseCapture(); card.Opacity = .45;
            try { DragDrop.DoDragDrop(source, new DataObject(DragType, id), DragDropEffects.Move | DragDropEffects.Copy); }
            finally { dragging = 0; card.Opacity = 1; }
        };
        grip.MouseMove += move; face.PreviewMouseMove += move;
        card.AllowDrop = true;
        card.DragOver += (s, e) =>
        {
            if (dragging == 0) return;
            bool allowed = Favorite(dragging) == Favorite(id);
            card.BorderBrush = B(allowed ? Lilac : "#393349");
            e.Effects = allowed ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true;
            var y = e.GetPosition(padScroll).Y;
            if (y < 18) padScroll.ScrollToVerticalOffset(padScroll.VerticalOffset - 8);
            if (y > padScroll.ActualHeight - 18) padScroll.ScrollToVerticalOffset(padScroll.VerticalOffset + 8);
        };
        card.DragLeave += (s, e) => card.BorderBrush = B("#393349");
        card.Drop += (s, e) => { if (dragging == 0) return; card.BorderBrush = B("#393349"); Move(dragging, id); e.Handled = true; };
    }

    sealed class Track
    {
        public int Pad; public long Ms, Duration;
    }
    readonly Dictionary<int, Track> tracks = new Dictionary<int, Track>();
    int serial;
    int[] Instances(int id) { return tracks.Where(p => p.Value.Pad == id).Select(p => p.Key).OrderBy(x => x).ToArray(); }
    bool Playing(int id) { return tracks.Values.Any(t => t.Pad == id); }
    bool Layer(int id) { return Get(KeyFor("layer", id)) == "1"; }
    void ResetPads() { tracks.Clear(); DrawPads(); }
    void StopSounds() { if (live) Request("/stop", "0"); ResetPads(); }
    void Finish(int voice)
    {
        Track t; if (!tracks.TryGetValue(voice, out t)) return;
        // A short clip may finish while the user is holding its playhead.
        // Let release commit a new voice first. Explicit stops still win.
        var bar = Mouse.Captured as Scrubber;
        if (bar != null && bar.SourceTrack == t)
        {
            bar.LostMouseCapture += (s, e) => Dispatcher.BeginInvoke(new Action(() => Finish(voice)));
            return;
        }
        tracks.Remove(voice); if (Current.Contains(t.Pad)) DrawPads();
    }
    void StopVoice(int voice) { if (live) Request("/stop", voice.ToString()); tracks.Remove(voice); }
    void StopPad(int id) { foreach (int voice in Instances(id)) StopVoice(voice); DrawPads(); }
    void Launch(int id, long at = 0, long duration = 0)
    {
        int voice = ++serial;
        Request("/play/" + voice, (Looping(id) ? "1 " : "0 ") + at.ToString(Inv) + " " + paths[id]);
        tracks[voice] = new Track { Pad = id, Ms = at, Duration = duration };
    }
    void Trigger(int id)
    {
        if (!live) { Warn(L("No audio device")); return; }
        Warn("");
        if (Playing(id) && !Layer(id)) { StopPad(id); return; }
        Launch(id); DrawPads();
    }
    readonly Dictionary<int, Action<Track>> progressViews = new Dictionary<int, Action<Track>>();
    void Progress(string msg)
    {
        string[] fields = msg.Substring(1).Split(',');
        int voice = int.Parse(fields[0]); Track t;
        if (!tracks.TryGetValue(voice, out t)) return;
        t.Ms = long.Parse(fields[1]); t.Duration = long.Parse(fields[2]);
        Action<Track> update; if (progressViews.TryGetValue(voice, out update)) update(t);
    }
    static string Clock(double ms)
    {
        var s = (long)(ms / 1000); return (s / 60) + ":" + (s % 60).ToString("00");
    }
    void Seek(int voice, double ms)
    {
        Track t; if (!tracks.TryGetValue(voice, out t) || t.Duration <= 0) return;
        long target = Math.Max(0, Math.Min(t.Duration - 1, (long)ms));
        StopVoice(voice); Launch(t.Pad, target, t.Duration); DrawPads();
    }
    // A single hit surface owns capture. The playback clock cannot move the
    // preview under the pointer or change the target during mouse release.
    sealed class Scrubber : Grid
    {
        readonly Border fill, knob;
        readonly TextBlock clock;
        readonly Track track;
        public Track SourceTrack { get { return track; } }
        readonly Action<double> seek;
        public double Position { get; private set; }
        public Scrubber(Track t, TextBlock label, Action<double> commit)
        {
            track = t; clock = label; seek = commit;
            Background = Brushes.Transparent; Cursor = Cursors.Hand;
            var rail = Add(this, Gap(new Grid { Height = 4, IsHitTestVisible = false }, 6, 0, 6));
            Add(rail, new Border { Background = B("#49425b"), CornerRadius = new CornerRadius(2) });
            fill = Add(rail, new Border { Background = B(Mint), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left });
            knob = Add(this, new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = B(Mint), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false });
            SizeChanged += (s,e) => Paint(Position);
            MouseLeftButtonDown += (s,e) => { e.Handled = true; Begin(e.GetPosition(this).X); };
            MouseMove += (s,e) => { if (IsMouseCaptured) PreviewAt(e.GetPosition(this).X); };
            MouseLeftButtonUp += (s,e) => { e.Handled = true; Commit(e.GetPosition(this).X); };
            LostMouseCapture += (s,e) => Refresh();
            PreviewMouseWheel += (s,e) => { e.Handled = true; if (!IsMouseCaptured) seek(track.Ms + Math.Sign(e.Delta) * 10000.0); };
        }
        void Paint(double ms)
        {
            Position = ms; clock.Text = Clock(ms);
            double x = Math.Max(0, ActualWidth - 12) * Math.Min(1, ms / Math.Max(1, track.Duration));
            fill.Width = x; knob.Margin = new Thickness(x, 0, 0, 0);
        }
        public void Refresh() { if (!IsMouseCaptured) Paint(track.Ms); }
        public void PreviewAt(double x) { Paint(Math.Max(0, Math.Min(1, (x - 6) / Math.Max(1, ActualWidth - 12))) * track.Duration); }
        public void Begin(double x) { if (track.Duration > 0 && CaptureMouse()) PreviewAt(x); }
        public void Commit(double x)
        {
            if (!IsMouseCaptured) return;
            PreviewAt(x);
            double target = Position;
            ReleaseMouseCapture();
            seek(target);
        }
    }
    Grid Timeline(int voice)
    {
        var t = tracks[voice]; var g = Col(45, 0, 45);
        var now = Add(g, Txt("", 11, Muted)); var end = Add(g, Txt("", 11, Muted), 2); end.HorizontalAlignment = HorizontalAlignment.Right;
        var bar = Add(g, new Scrubber(t, now, ms => Seek(voice, ms)), 1);
        progressViews[voice] = track =>
        {
            bar.Refresh(); end.Text = track.Duration > 0 ? Clock(track.Duration) : "–";
        };
        progressViews[voice](t);
        return Gap(g, 6, 0, 6, 0);
    }
    bool pendingDraw;
    void DrawPads()
    {
        if (pads == null || empty == null) return;
        var scrub = Mouse.Captured as Scrubber;
        if (scrub != null)
        {
            if (!pendingDraw) scrub.LostMouseCapture += (s,e) => Dispatcher.BeginInvoke(new Action(() => { if (pendingDraw) DrawPads(); }));
            pendingDraw = true; return;
        }
        pendingDraw = false;
        pads.Children.Clear(); cards.Clear(); progressViews.Clear();
        empty.Visibility = Current.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int index = 0; Grid row = null;
        foreach (int k in Current)
        {
            int id = k, col = index % padColumns; string path = paths[id]; var voices = Instances(id);
            bool on = voices.Length > 0, looping = Looping(id), layer = Layer(id);
            if (col == 0) row = Add(pads, Gap(Col(new double[padColumns]), 0, 0, 0, 6));
            var inner = Rows(33, 25); if (!on) inner.RowDefinitions[1].Height = new GridLength(0);
            var card = Add(row, Gap(Box(inner, on ? "#544061" : "#383248", 4, 10), col == 0 ? 0 : 4, 0, col < padColumns - 1 ? 4 : 0), col); cards[id] = card;
            card.VerticalAlignment = VerticalAlignment.Top;
            int chord = Binding(id); string key = chord == 0 ? "" : Describe(chord);
            var line = Add(inner, Col(46, 0, Math.Max(29, Math.Min(83, 14 + key.Length * 6)), 28, 28, 27));
            var dots = new System.Windows.Controls.Primitives.UniformGrid { Rows = 3, Columns = 2, Width = 12, Height = 18, IsHitTestVisible = false };
            for (int i = 0; i < 6; i++) Add(dots, new Border { Width = 3, Height = 3, CornerRadius = new CornerRadius(2), Background = B(Muted) });
            var controls = Add(line, Col(20, 26));
            var grip = Add(controls, new Border { Child = dots, Background = Brushes.Transparent, Cursor = Cursors.SizeAll });
            Add(controls, FavoriteButton(id), 1);
            var content = Col(23, 0);
            Add(content, Symbol(on && !layer ? "\uE71A" : "\uE768", Palette[index % 12], 14));
            var title = Add(content, Gap(Txt("", 12.5, White, true), 4, 0, 2), 1);
            title.Text = (voices.Length > 1 ? "×" + voices.Length + "  " : "") + Path.GetFileNameWithoutExtension(path);
            var face = Add(line, Btn(content, () => Trigger(id), "Transparent"), 1);
            face.Focusable = false; face.Padding = new Thickness(2, 0, 2, 0); face.HorizontalContentAlignment = HorizontalAlignment.Stretch; face.ToolTip = path;
            Draggable(id, face, grip, card);
            var shortcut = Add(line, Btn("", () => Bind(id), "#221f30", Lilac), 2);
            var cap = Txt("", 10.5, Lilac, true); cap.Text = key;
            shortcut.Content = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = key == "" ? Symbol("\uE765", Muted, 12) : cap }; shortcut.MinHeight = 21; shortcut.Height = 22; shortcut.FontSize = 10.5; shortcut.Padding = new Thickness(2, 0, 2, 0);
            shortcut.ToolTip = L("Shortcut") + (chord == 0 ? "" : " · " + Describe(chord));
            var loop = Add(line, IconButton("", looping ? "Loop on" : "Loop off", () =>
            {
                prefs[KeyFor("repeat", id)] = looping ? "0" : "1";
                foreach (int voice in Instances(id)) Request("/loop", voice + (looping ? " 0" : " 1"));
                saveNeeded = true; DrawPads();
            }), 3);
            loop.Content = LineIcon("M2 8 V6 Q2 4 4 4 H14 M11 1 L14 4 11 7 M14 9 V11 Q14 13 12 13 H2 M5 10 L2 13 5 16", looping ? Mint : Muted);
            var layers = Add(line, IconButton("", "Overlap", () =>
            {
                prefs[KeyFor("layer", id)] = layer ? "0" : "1"; saveNeeded = true; DrawPads();
            }), 4);
            layers.Content = LineIcon("M1 6 L8 2 15 6 8 10 Z M1 10 L8 14 15 10", layer ? Pink : Muted);
            layers.ToolTip = L("Overlap") + " · " + L(layer ? "On" : "Off");
            if (on && layer) Add(line, IconButton("\uE71A", "Stop", () => StopPad(id)), 5);
            else Add(line, IconButton("\uE711", "Remove", () => ConfirmRemoval(id)), 5);
            if (on) Add(inner, Timeline(voices.Last()), 0, 1);
            index++;
        }
    }
    Button stopShortcut;
    void UpdateStopShortcut()
    {
        int chord = Binding(StopAllId);
        var key = Txt("", 12, Lilac, true);
        key.Text = Describe(chord);
        stopShortcut.Content = new Viewbox {
            Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            Child = chord == 0 ? Symbol("\uE765", Lilac, 14) : key
        };
        stopShortcut.ToolTip = L("Stop all") + " · " + L("Shortcut") + (chord == 0 ? "" : " · " + key.Text);
        System.Windows.Automation.AutomationProperties.SetName(stopShortcut, (string)stopShortcut.ToolTip);
    }
    Border Soundboard()
    {
        var g = Rows(32, 40, 0);
        var top = Add(g, Col(0, 116, 6, 106, 8, 146)); Add(top, Heading("\uECAA", "Soundboard", Pink));
        stopShortcut = Add(top, Btn("", () => Bind(StopAllId), "#403851", Lilac), 1);
        stopShortcut.HorizontalAlignment = HorizontalAlignment.Right;
        stopShortcut.MinWidth = 42; stopShortcut.MaxWidth = 116; stopShortcut.Height = 29;
        UpdateStopShortcut();
        Add(top, Btn("Stop all", StopSounds), 3); Add(top, Btn("+  " + L("Add sounds"), Browse, Pink, Ink), 5);
        var tabRow = Add(g, Col(0, 31, 31), 0, 1);
        tabs = H(); tabScroll = Add(tabRow, new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Center });
        tabScroll.PreviewMouseWheel += (s, e) => { e.Handled = true; tabScroll.ScrollToHorizontalOffset(tabScroll.HorizontalOffset - Math.Sign(e.Delta) * 110); };
        Add(tabRow, IconButton("\uE710", "New tab", () => EditBoard(true)), 1);
        editTab = Add(tabRow, IconButton("\uE70F", "Tab name", () => EditBoard(false)), 2);
        DrawTabs();
        pads = new StackPanel();
        padScroll = Add(g, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = pads }, 0, 2);
        var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var wave = Add(center, H()); wave.HorizontalAlignment = HorizontalAlignment.Center;
        int[] heights = { 7, 17, 22, 13, 27, 21, 10, 23, 15, 7 };
        for (int i = 0; i < heights.Length; i++) Add(wave, Gap(new Border { Width = 4, Height = heights[i], Background = B(Palette[i]), CornerRadius = new CornerRadius(3) }, 2, 0, 2));
        var title = Add(center, Gap(Txt("Drop sounds here", 15, White, true), 0, 6)); title.HorizontalAlignment = HorizontalAlignment.Center;
        Add(center, Gap(Txt("or click to browse your files", 12, Muted), 0, 2));
        empty = Add(g, Box(center, "#221f30", 3, 11), 0, 2);
        empty.Cursor = Cursors.Hand; empty.MouseLeftButtonUp += (s, e) => Browse();
        DrawPads(); return Box(g);
    }
}
