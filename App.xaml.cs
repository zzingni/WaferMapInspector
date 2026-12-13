using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace WaferInspector;

public static class Log
{
    private static readonly string PathFile = Path.Combine(AppContext.BaseDirectory, "crash.log");
    public static void Write(string msg)
    {
        try { File.AppendAllText(PathFile, $"{DateTime.Now:HH:mm:ss.fff}  {msg}\n"); } catch { }
    }
}

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Log.Write("=== 프로그램 시작 ===");
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Write("[오류] " + ex.Exception);
            MessageBox.Show("오류가 발생했습니다.\n\n" + ex.Exception.Message + "\n\n(자세한 내용: crash.log)",
                "오류", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;   // 프로그램이 꺼지지 않게 함
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log.Write("[치명적 오류] " + ex.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, ex) => Log.Write("[백그라운드 오류] " + ex.Exception);
    }
}
