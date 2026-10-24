using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using CloudSecNavi.App.Controls;
using CloudSecNavi.Core.Diagram;
using CloudSecNavi.Core.Report;

namespace CloudSecNavi.App;

/// <summary>
/// 説明書用の画面を保存する (--shots &lt;フォルダ&gt;)。全タブの画面 (PrintWindow でウィンドウ自身に描かせる) と、
/// 全方式の図 (PNG・SVG) と手順書 (HTML) を書き出す。ネットワークと SQL Server には触らない。
/// </summary>
public static partial class Shots
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    public static int Run(AppState state, string dir, Stopwatch since)
    {
        Directory.CreateDirectory(dir);
        var n = 0;
        using var form = new MainForm(state, since) { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), Width = 1500, Height = 950 };
        form.Show();
        Pump();
        for (var i = 0; i < form.Tabs.TabPages.Count; i++)
        {
            Console.WriteLine($"tab {i + 1}: {form.Tabs.TabPages[i].Text}");
            form.Tabs.SelectedIndex = i;
            form.Ensure(form.Tabs.SelectedTab);
            Pump();
            if (i == 0) SelectDeviceSample(state);
            Pump();
            Capture(form, Path.Combine(dir, $"tab{i + 1:00}.png"));
            n++;
        }
        // 端末を iPad にしたときの図 (不可・条件付きの帯の見本)
        state.Select(state.Definition.Patterns.FirstOrDefault(p => p.Support("ios")?.Support is "条件付き" or "不可")?.Id ?? state.PatternId, "ios");
        form.Tabs.SelectedIndex = 0;
        Pump();
        Capture(form, Path.Combine(dir, "tab01_ios.png"));
        form.Close();
        var diagrams = Path.Combine(dir, "diagrams");
        Directory.CreateDirectory(diagrams);
        foreach (var p in state.Definition.Patterns)
        {
            var scene = DiagramLayout.Build(p, null, null, null, state.Facts.NeedsReview);
            using (var bmp = GdiRenderer.ToBitmap(scene)) bmp.Save(Path.Combine(diagrams, p.Id + ".png"), ImageFormat.Png);
            File.WriteAllText(Path.Combine(diagrams, p.Id + ".svg"), SvgWriter.Write(scene));
            var html = HtmlReport.Write(p, state.Definition, new HtmlReport.Options(null, state.CheckedOf(p.Id), state.Facts, [], DateTimeOffset.Now, state.Settings.EffectiveOperator));
            File.WriteAllText(Path.Combine(diagrams, p.Id + "_手順書.html"), html);
            n++;
        }

        Console.WriteLine($"saved {n + 1} images to {dir}");
        return 0;
    }

    private static void SelectDeviceSample(AppState state)
    {
        if (state.Definition.Patterns.Count > 0 && state.PatternId is null) state.SelectPattern(state.Definition.Patterns[0].Id);
    }

    private static void Pump()
    {
        for (var k = 0; k < 20; k++)
        {
            Application.DoEvents();
            Thread.Sleep(15);
        }
    }

    private static void Capture(Form form, string path)
    {
        using var bmp = new Bitmap(form.Width, form.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            PrintWindow(form.Handle, hdc, 2);
            g.ReleaseHdc(hdc);
        }
        bmp.Save(path, ImageFormat.Png);
    }
}
