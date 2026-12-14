using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

class MemoEditor : RichTextBox
{
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr LoadLibrary(string name);
    static readonly IntPtr module = LoadLibrary("Msftedit.dll");

    protected override CreateParams CreateParams {
        get {
            if (module == IntPtr.Zero) throw new InvalidOperationException("RichEdit がありません。");
            var p = base.CreateParams;
            p.ClassName = "RICHEDIT50W";
            return p;
        }
    }

    public void InsertImage(Image image)
    {
        double ratio = Math.Min(1, 1920.0 / Math.Max(image.Width, image.Height));
        int w = Math.Max(1, (int)(image.Width * ratio));
        int h = Math.Max(1, (int)(image.Height * ratio));
        double scale = Math.Min(1, Math.Min(600.0 / w, 540.0 / h));
        using (var bmp = new Bitmap(w,h))
        using (var stream = new MemoryStream()) {
            using (var g = Graphics.FromImage(bmp)) {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(image, 0, 0, w, h);
            }
            bmp.Save(stream, ImageFormat.Png);
            string data = BitConverter.ToString(stream.ToArray()).Replace("-", "");
            string picture = @"{\rtf1\ansi{\pict\pngblip\picw" + w + @"\pich" + h
                + @"\picwgoal" + (int)(15*w*scale) + @"\pichgoal" + (int)(15*h*scale) + " " + data + "}}";
            int start = SelectionStart;
            SelectedRtf = picture;
            if (SelectionStart <= start) throw new InvalidOperationException("画像を挿入できませんでした。");
            ScrollToCaret();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x302) { PasteContent(); return; }
        base.WndProc(ref m);
    }

    public void PasteContent()
    {
        try {
            if (Clipboard.ContainsFileDropList()) {
                foreach (string file in Clipboard.GetFileDropList())
                    using (var img = Image.FromFile(file)) InsertImage(img);
            } else if (Clipboard.ContainsImage()) {
                using (var img = Clipboard.GetImage()) InsertImage(img);
            } else if (Clipboard.ContainsText()) SelectedText = Clipboard.GetText();
        } catch (Exception ex) { MessageBox.Show("貼り付けできませんでした。\n" + ex.Message); }
    }

    public static bool IsWebLink(string link)
    {
        Uri url;
        return Uri.TryCreate(link, UriKind.Absolute, out url) &&
            (url.Scheme == "https" || url.Scheme == "http") && url.Host.Length > 0;
    }

    public Action<string> OpenUrl = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public MemoEditor()
    {
        DetectUrls = true;
        BorderStyle = BorderStyle.None;
        ScrollBars = RichTextBoxScrollBars.Vertical;
        EnableAutoDragDrop = false;
        LinkClicked += delegate(object sender, LinkClickedEventArgs e) {
            string link = e.LinkText;
            if (link.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) link = "https://" + link;
            if (!IsWebLink(link)) return;
            try { OpenUrl(new Uri(link).AbsoluteUri); }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("元に戻す", null, delegate { Undo(); });
        menu.Items.Add("やり直す", null, delegate { Redo(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("切り取り", null, delegate { Cut(); });
        menu.Items.Add("コピー", null, delegate { Copy(); });
        menu.Items.Add("貼り付け", null, delegate { PasteContent(); });
        menu.Items.Add("すべて選択", null, delegate { SelectAll(); });
        ContextMenuStrip = menu;
    }
}

class ImeTracker : NativeWindow
{
    readonly Control control;
    readonly Action ended;
    public bool Composing { get; private set; }

    public ImeTracker(Control control, Action ended)
    {
        this.control=control;
        this.ended=ended;
        control.HandleCreated += delegate { AssignHandle(control.Handle); };
        control.HandleDestroyed += delegate { Composing=false; ReleaseHandle(); };
        if(control.IsHandleCreated) AssignHandle(control.Handle);
    }

    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x010D) Composing=true; // WM_IME_STARTCOMPOSITION
        base.WndProc(ref m);
        if(m.Msg==0x010E) { // WM_IME_ENDCOMPOSITION
            Composing=false;
            if(!control.IsDisposed && control.IsHandleCreated) control.BeginInvoke(ended);
        }
    }
}

class Note
{
    public string FileName, Title = "", Body = "";
    public DateTime Updated = DateTime.Now;
    public string Caption {
        get {
            if(Title.Trim().Length>0) return Title.Trim();
            string first=Body.Substring(0,Math.Min(80,Body.Length)).Trim().Split('\n')[0].Trim();
            return first.Length==0 ? "無題のメモ" : first;
        }
    }
    public Note(string name) { FileName = name; }

    // Keep searchable text ahead of the RTF so listing notes never decodes images.
    public static Note Read(string path, MemoEditor editor)
    {
        using (var stream = File.OpenRead(path))
        using (var reader = new BinaryReader(stream)) {
            if (reader.ReadInt32() != 0x31584D) throw new InvalidDataException();
            var note = new Note(path) { Title = reader.ReadString(), Body = reader.ReadString(),
                                        Updated = File.GetLastWriteTime(path) };
            if (editor != null) {
                using (var content = new MemoryStream(reader.ReadBytes(checked((int)(stream.Length - stream.Position)))))
                    editor.LoadFile(content, RichTextBoxStreamType.RichText);
                editor.Select(0,0);
                editor.ClearUndo();
            }
            return note;
        }
    }

    public void Save(MemoEditor editor)
    {
        string temp = FileName + ".tmp";
        using (var stream = File.Create(temp))
        using (var writer = new BinaryWriter(stream)) {
            writer.Write(0x31584D);
            writer.Write(Title);
            writer.Write(Body);
            writer.Flush();
            editor.SaveFile(stream, RichTextBoxStreamType.RichText);
            stream.Flush(true);
        }
        if (File.Exists(FileName)) File.Replace(temp, FileName, null);
        else File.Move(temp, FileName);
        Updated = File.GetLastWriteTime(FileName);
    }
}

class Memox : Form
{
    readonly List<Note> notes = new List<Note>();
    readonly ListBox list = new ListBox();
    readonly TextBox search = new TextBox(), title = new TextBox();
    readonly MemoEditor edit = new MemoEditor();
    readonly Label status = new Label(), empty = new Label(), hint = new Label();
    readonly Timer timer = new Timer { Interval = 750 };
    readonly ImeTracker titleIme, editIme;
    readonly string folder;
    Note current;
    bool busy, dirty;
    readonly Color ink = Color.FromArgb(24,29,46), muted = Color.FromArgb(103,110,128),
        purple = Color.FromArgb(124,58,237), paper = Color.FromArgb(248,248,251);
    readonly Font heading = new Font("Yu Gothic UI",11,FontStyle.Bold);
    readonly Font small = new Font("Yu Gothic UI",9);

    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, string text);
    static void Cue(TextBox box,string text) { SendMessage(box.Handle,0x1501,(IntPtr)1,text); }

    Button ActionButton(Control parent,string text,int x,int width,EventHandler action)
    {
        var b = new Button { Text=text, Bounds=new Rectangle(x,12,width,34), FlatStyle=FlatStyle.Flat,
            ForeColor=ink, BackColor=parent.BackColor, Cursor=Cursors.Hand };
        b.FlatAppearance.BorderSize=0;
        b.FlatAppearance.MouseOverBackColor=Color.FromArgb(236,233,247);
        b.Click += action;
        parent.Controls.Add(b);
        return b;
    }

    public Memox(string directory)
    {
        folder=directory;
        Directory.CreateDirectory(folder);
        Text="memox";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        Font=new Font("Yu Gothic UI",10);
        ForeColor=ink;
        BackColor=Color.White;
        StartPosition=FormStartPosition.CenterScreen;
        ClientSize=new Size(960,640);
        MinimumSize=new Size(730,440);
        var side=new Panel { Dock=DockStyle.Left, Width=254, BackColor=paper };
        var main=new Panel { Dock=DockStyle.Fill, Padding=new Padding(26,0,22,10) };
        Controls.Add(main);
        Controls.Add(new Panel { Dock=DockStyle.Left,Width=1,BackColor=Color.FromArgb(228,228,235) });
        Controls.Add(side);
        var top=new Panel { Dock=DockStyle.Top,Height=112 };
        side.Controls.Add(list);
        side.Controls.Add(top);
        top.Controls.Add(new Label { Text="memox", Font=new Font("Yu Gothic UI",16,FontStyle.Bold),
            AutoSize=true, Location=new Point(15,13) });
        var add=ActionButton(top,"＋ 新規メモ",132,105,delegate { NewNote(); });
        add.BackColor=purple;
        add.ForeColor=Color.White;
        add.FlatAppearance.MouseOverBackColor=Color.FromArgb(109,40,217);
        var box=new Panel { Bounds=new Rectangle(16,62,222,34), BackColor=Color.White };
        top.Controls.Add(box);
        search.BorderStyle=BorderStyle.None;
        search.SetBounds(10,6,202,22);
        box.Controls.Add(search);
        search.TextChanged += delegate { if(!busy) RefreshList(); };
        list.Dock=DockStyle.Fill;
        list.IntegralHeight=false;
        list.BorderStyle=BorderStyle.None;
        list.BackColor=paper;
        list.DrawMode=DrawMode.OwnerDrawFixed;
        list.ItemHeight=76;
        list.DrawItem+=DrawRow;
        list.SelectedIndexChanged+=delegate {
            if(!busy && list.SelectedItem!=null) Switch((Note)list.SelectedItem);
        };
        empty.Text="該当するメモはありません";
        empty.ForeColor=muted;
        empty.TextAlign=ContentAlignment.MiddleCenter;
        empty.SetBounds(4,125,245,32);
        side.Controls.Add(empty);
        empty.BringToFront();

        var bar=new Panel { Dock=DockStyle.Top,Height=58,BackColor=Color.White };
        ActionButton(bar,"画像を挿入",0,94,Insert);
        ActionButton(bar,"元に戻す",100,83,delegate { edit.Undo(); edit.Focus(); });
        ActionButton(bar,"やり直す",188,83,delegate { edit.Redo(); edit.Focus(); });
        var remove=ActionButton(bar,"削除",bar.Width-64,64,Delete);
        remove.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        remove.ForeColor=muted;
        var header=new Panel { Dock=DockStyle.Top, Height=78 };
        title.Font=new Font("Yu Gothic UI",18,FontStyle.Bold);
        title.BorderStyle=BorderStyle.None;
        title.ForeColor=ink;
        title.SetBounds(0,18,header.Width,40);
        title.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        header.Controls.Add(title);
        edit.Dock=DockStyle.Fill;
        edit.Font=new Font("Yu Gothic UI",12);
        edit.ForeColor=ink;
        edit.MaxLength=int.MaxValue;
        status.Dock=DockStyle.Bottom;
        status.Height=32;
        status.TextAlign=ContentAlignment.MiddleRight;
        status.ForeColor=muted;
        status.Font=small;
        main.Controls.Add(edit);
        main.Controls.Add(header);
        main.Controls.Add(new Panel { Dock=DockStyle.Top,Height=1,BackColor=Color.FromArgb(232,232,238) });
        main.Controls.Add(bar);
        main.Controls.Add(status);
        hint.Text="メモを入力…";
        hint.AutoSize=true;
        hint.Font=edit.Font;
        hint.ForeColor=muted;
        hint.BackColor=Color.White;
        hint.Location=new Point(28,137);
        hint.Click+=delegate { edit.Focus(); };
        main.Controls.Add(hint);
        hint.BringToFront();
        title.TextChanged+=Changed;
        edit.TextChanged+=Changed;
        titleIme=new ImeTracker(title, CompositionEnded);
        editIme=new ImeTracker(edit, CompositionEnded);
        title.KeyDown+=delegate(object s,KeyEventArgs e) {
            if(e.KeyCode==Keys.Enter) { e.SuppressKeyPress=true; edit.Focus(); }
        };
        timer.Tick+=delegate { AutoSave(); };
        FormClosing+=delegate(object s,FormClosingEventArgs e) { e.Cancel=!SaveCurrent(); };
        Shown+=delegate {
            Cue(search,"メモを検索   Ctrl+F");
            Cue(title,"無題のメモ");
            edit.Focus();
        };
        int failed=0;
        foreach(string path in Directory.GetFiles(folder,"*.memo")) {
            try { notes.Add(Note.Read(path,null)); }
            catch(Exception) { failed++; }
        }
        if(failed>0) MessageBox.Show(failed+" 件のメモを読み込めませんでした。\n"+folder);
        notes.Sort((a,b)=>b.Updated.CompareTo(a.Updated));
        if(notes.Count==0) NewNote();
        else Switch(notes[0]);
    }

    void DrawRow(object sender,DrawItemEventArgs e)
    {
        if(e.Index<0) return;
        Note n=(Note)list.Items[e.Index];
        var r=e.Bounds;
        bool active=n==current;
        using(var background=new SolidBrush(active ? Color.FromArgb(237,232,253) : paper))
            e.Graphics.FillRectangle(background,r);
        if(active) using(var brush=new SolidBrush(purple)) e.Graphics.FillRectangle(brush,0,r.Y,3,r.Height);
        var flags=TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(e.Graphics,n.Caption,heading,new Rectangle(14,r.Y+12,r.Width-90,25),ink,flags);
        string date=n.Updated.Date==DateTime.Today?n.Updated.ToString("HH:mm"):n.Updated.ToString("MM/dd");
        TextRenderer.DrawText(e.Graphics,date,small,new Rectangle(r.Width-72,r.Y+15,57,22),muted,flags|TextFormatFlags.Right);
        string preview=n.Body.Substring(0,Math.Min(100,n.Body.Length)).Replace('\n',' ').Replace('\r',' ').Replace("\uFFFC","[画像]").Trim();
        if(n.Title.Trim().Length==0 && preview.StartsWith(n.Caption)) preview=preview.Substring(n.Caption.Length).Trim();
        if(n.Body.Length>0 && n.Body.Trim().Length==0) preview="[画像]";
        TextRenderer.DrawText(e.Graphics,preview,small,new Rectangle(14,r.Y+41,r.Width-28,24),muted,flags);
    }

    void RefreshList()
    {
        busy=true;
        list.BeginUpdate();
        list.Items.Clear();
        string q=search.Text.Trim();
        foreach(var n in notes)
            if(n.Title.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0 || n.Body.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)
                list.Items.Add(n);
        list.SelectedItem=current;
        empty.Visible=list.Items.Count==0;
        list.EndUpdate();
        busy=false;
    }

    void Changed(object sender,EventArgs e)
    {
        if(busy || current==null) return;
        hint.Visible=edit.TextLength==0;
        dirty=true;
        timer.Stop();
        timer.Start();
        status.Text="編集中";
    }

    void CompositionEnded()
    {
        if(dirty && !titleIme.Composing && !editIme.Composing) {
            timer.Stop();
            timer.Start();
        }
    }

    void AutoSave()
    {
        if(titleIme.Composing || editIme.Composing) {
            timer.Stop();
            return;
        }
        SaveCurrent();
    }

    bool SaveCurrent()
    {
        timer.Stop();
        if(!dirty) return true;
        try {
            current.Title=title.Text;
            current.Body=edit.Text;
            current.Save(edit);
            dirty=false;
            notes.Remove(current);
            notes.Insert(0,current);
            RefreshList();
            Status();
            return true;
        } catch(Exception ex) {
            status.Text="保存失敗";
            MessageBox.Show("保存できませんでした。Ctrl+S で再試行してください。\n"+ex.Message);
            return false;
        }
    }

    void Status()
    {
        status.Text=File.Exists(current.FileName) ? "保存済み    "+current.Updated.ToString("yyyy/MM/dd  HH:mm") : "入力すると自動保存されます";
    }

    void NewNote()
    {
        if(!SaveCurrent()) return;
        search.Clear();
        if(current==null || File.Exists(current.FileName))
            Switch(new Note(Path.Combine(folder,Guid.NewGuid().ToString("N")+".memo")));
        edit.Focus();
    }

    void Switch(Note next)
    {
        if(next==current) return;
        if(!SaveCurrent()) { RefreshList(); return; }
        busy=true;
        try {
            if(File.Exists(next.FileName)) Note.Read(next.FileName,edit);
            else { edit.Clear(); edit.ClearUndo(); }
            if(current!=null && !File.Exists(current.FileName)) notes.Remove(current);
            current=next;
            if(!notes.Contains(next)) notes.Insert(0,next);
            title.Text=next.Title;
            title.ClearUndo();
            hint.Visible=edit.TextLength==0;
            Status();
        } catch(Exception ex) {
            MessageBox.Show("メモを開けませんでした。\n"+ex.Message);
            if(current!=null && File.Exists(current.FileName)) Note.Read(current.FileName,edit);
            else { edit.Clear(); current=null; }
        }
        busy=false;
        if(current==null) NewNote();
        else RefreshList();
    }

    void Delete(object sender,EventArgs e)
    {
        if(MessageBox.Show(this,"このメモを削除しますか？","memox",MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        try { File.Delete(current.FileName); }
        catch(Exception ex) { MessageBox.Show(ex.Message); return; }
        timer.Stop();
        dirty=false;
        notes.Remove(current);
        current=null;
        search.Clear();
        if(notes.Count==0) NewNote();
        else Switch(notes[0]);
    }

    void Insert(object sender,EventArgs e)
    {
        using(var dialog=new OpenFileDialog { Filter="画像|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff" }) {
            if(dialog.ShowDialog(this)!=DialogResult.OK) return;
            try { using(var img=Image.FromFile(dialog.FileName)) edit.InsertImage(img); }
            catch(Exception ex) { MessageBox.Show("画像を挿入できませんでした。\n"+ex.Message); }
            edit.Focus();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg,Keys key)
    {
        if(key==(Keys.Control|Keys.N)) NewNote();
        else if(key==(Keys.Control|Keys.F)) { search.Focus(); search.SelectAll(); }
        else if(key==(Keys.Control|Keys.S)) SaveCurrent();
        else if(key==(Keys.Control|Keys.I)) Insert(this,EventArgs.Empty);
        else if(edit.Focused && (key==(Keys.Control|Keys.V) || key==(Keys.Shift|Keys.Insert))) edit.PasteContent();
        else if(search.Focused && key==Keys.Escape) { search.Clear(); edit.Focus(); }
        else if(search.Focused && key==Keys.Enter && list.Items.Count>0) { list.SelectedIndex=0; edit.Focus(); }
        else return base.ProcessCmdKey(ref msg,key);
        return true;
    }

    [STAThread]
    static void Main()
    {
        bool first;
        using(var mutex=new System.Threading.Mutex(true,@"Local\Memox.Desktop",out first)) {
            if(!first) { MessageBox.Show("memox はすでに起動しています。"); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Memox(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"memox","notes")));
        }
    }
}




