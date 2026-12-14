using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Reflection;
class Tests {
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
    static void Check(bool ok,string name) {
        if(!ok) throw new Exception(name);
        Console.WriteLine("OK "+name);
    }
    static object Call(Memox form,string method) {
        return typeof(Memox).GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(form,null);
    }
    [STAThread]
    static int Main() {
        string folder=Path.Combine(Path.GetTempPath(),"memox-test-"+Guid.NewGuid().ToString("N"));
        Application.EnableVisualStyles();
        try {
            using(var form=new Memox(folder)) {
                form.Show();
                Application.DoEvents();
                var editor=(MemoEditor)typeof(Memox).GetField("edit",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form);
                editor.Text="本文のテスト 😀\nhttps://example.com/test?q=1\n";
                editor.Select(editor.TextLength,0);
                using(var bmp=new Bitmap(160,80)) {
                    using(var g=Graphics.FromImage(bmp)) g.Clear(Color.MediumPurple);
                    editor.InsertImage(bmp);
                }
                editor.SelectedText="後ろ";
                Check(editor.Rtf.Contains("pngblip"),"PNG embedded");
                Check((bool)Call(form,"SaveCurrent"),"save");
                editor.SelectedText="追記";
                Call(form,"NewNote");
                Check(editor.TextLength==0,"new note");
                editor.Text="2件目";
                Call(form,"SaveCurrent");
                var list=(ListBox)typeof(Memox).GetField("list",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form);
                list.SelectedIndex=1;
                Application.DoEvents();
                Console.WriteLine(editor.Text);
                Check(editor.Text.Contains("本文のテスト 😀") && editor.Text.Contains("後ろ追記") && editor.Rtf.Contains("pngblip"),"round trip");
                Check(editor.Text.Contains("https://example.com/test?q=1") && editor.DetectUrls,"URL");
                string opened=null;
                editor.OpenUrl=url=>opened=url;
                var point=editor.GetPositionFromCharIndex(editor.Text.IndexOf("https")+4);
                var pos=(IntPtr)((point.Y+6)*65536+point.X);
                SendMessage(editor.Handle,0x201,(IntPtr)1,pos);
                SendMessage(editor.Handle,0x202,IntPtr.Zero,pos);
                Check(opened=="https://example.com/test?q=1","click URL");
                Check(MemoEditor.IsWebLink("https://example.com") && !MemoEditor.IsWebLink("file:///c:/test"),"scheme filter");
                var search=(TextBox)typeof(Memox).GetField("search",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form);
                search.Text="追記";
                Check(list.Items.Count==1,"search");
                search.Clear();
                if(Environment.GetEnvironmentVariable("MEMOX_CAPTURE")!=null)
                    using(var bmp=new Bitmap(form.Width,form.Height)) {
                        form.DrawToBitmap(bmp,form.ClientRectangle);
                        bmp.Save(Path.Combine(Path.GetTempPath(),"memox-test.png"));
                    }
                Call(form,"NewNote");
                using(var bmp=new Bitmap(60,60)) editor.InsertImage(bmp);
                System.Threading.Thread.Sleep(850);
                Application.DoEvents();
                Check(Directory.GetFiles(folder,"*.memo").Length==3,"image-only autosave");
                foreach(var control in new Control[] { editor, (TextBox)typeof(Memox).GetField("title",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form) }) {
                    control.Text="変換中";
                    SendMessage(control.Handle,0x010D,IntPtr.Zero,IntPtr.Zero);
                    Call(form,"AutoSave");
                    var dirty=typeof(Memox).GetField("dirty",BindingFlags.NonPublic|BindingFlags.Instance);
                    Check((bool)dirty.GetValue(form),"autosave deferred during composition");
                    SendMessage(control.Handle,0x010E,IntPtr.Zero,IntPtr.Zero);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(850);
                    Application.DoEvents();
                    Check(!(bool)dirty.GetValue(form),"autosave resumed after composition");
                }
                form.Close();
            }
            Check(Directory.GetFiles(folder,"*.memo").Length==3,"file count");
            return 0;
        } catch(Exception ex) { Console.WriteLine(ex); return 1; }
        finally { if(Directory.Exists(folder)) Directory.Delete(folder,true); }
    }
}



