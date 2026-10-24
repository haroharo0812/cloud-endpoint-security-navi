using System.Diagnostics;

namespace CloudSecNavi.App;

internal static class Program
{
    /// <summary>
    /// 起動。引数:
    ///   (なし)                  通常起動
    ///   --shots &lt;フォルダ&gt;     全タブの画面を PNG に保存して終了 (説明書用。ネットワーク・SQL Server は使わない)
    ///   --settings &lt;パス&gt;     別の設定ファイルで起動 (検証用)
    ///   --download file|sql|both [--group sec|news|ip|page|feeds|all] [--only id,id]
    ///                           画面を開かずに手動ダウンロードする (結果は標準出力)
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var since = Stopwatch.StartNew();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetDefaultFont(new Font("Yu Gothic UI", 9f));

        string? Arg(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        var state = new AppState(Arg("--settings"));
        if (Arg("--download") is { } target) return CommandLine.Download(state, target, Arg("--only"), Arg("--group"));
        if (Arg("--shots") is { } dir)
        {
            // 画面保存では例外をダイアログにせず、そのまま落として原因を出す
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            return Shots.Run(state, dir, since);
        }

        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "予期しないエラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(new MainForm(state, since));
        return 0;
    }
}
