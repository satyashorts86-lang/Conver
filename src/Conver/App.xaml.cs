using System.Windows.Threading;

namespace Conver;

public partial class App : Application
{
    public static JobQueue Queue;
    public static string[] StartupFiles = Array.Empty<string>();
    public static string TourDir;   // --tour <dir> [files…]: opens every page, saves screenshots, exits (UI smoke test)

    protected override void OnStartup(StartupEventArgs e)
    {
        var args = e.Args.ToList();
        int ti = args.IndexOf("--tour"); if (ti >= 0 && ti + 1 < args.Count) { TourDir = args[ti + 1]; args.RemoveRange(ti, 2); }
        StartupFiles = args.Where(a => File.Exists(a) || Directory.Exists(a)).ToArray();
        Queue = new JobQueue(a => Current.Dispatcher.BeginInvoke(a)) { MaxParallel = Store.GetInt("parallel", Math.Max(1, Math.Min(4, Environment.ProcessorCount / 4))) };
        Queue.Finished += j => Store.AddHistory(j);
        AppDomain.CurrentDomain.UnhandledException += (s, ex) => ErrorLog.Log("СБОЙ приложения", ex.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (s, ex) => { ErrorLog.Log("Ошибка фоновой задачи", ex.Exception); ex.SetObserved(); };
        DispatcherUnhandledException += (s, ex) =>
        {
            ErrorLog.Log("Ошибка интерфейса", ex.Exception);
            MessageBox.Show("Произошла ошибка: " + ex.Exception.Message + "\n\nОна записана в отчёт об ошибке (меню слева внизу).", "CONVER", MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };
        // leftovers from a crash
        try { if (Directory.Exists(Converter.TempRoot)) foreach (var d in Directory.GetDirectories(Converter.TempRoot)) try { Directory.Delete(d, true); } catch { } } catch { }
        base.OnStartup(e);
    }
}
