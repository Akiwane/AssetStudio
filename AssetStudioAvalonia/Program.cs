using Avalonia;
using Avalonia.Controls;
using System;
using System.IO;
using System.Text;

namespace AssetStudioAvalonia
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                WriteCrashLog(e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "unknown"));
            try
            {
                BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            catch (Exception ex)
            {
                WriteCrashLog(ex);
                throw;
            }
        }

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();

        /// <summary>
        /// Finder 启动 .app 时没有控制台，把未处理异常写到日志，避免只看到 abort。
        /// </summary>
        private static void WriteCrashLog(Exception ex)
        {
            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "AssetStudioModAvalonia");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "crash.log");
                var sb = new StringBuilder();
                sb.AppendLine(DateTime.Now.ToString("o"));
                sb.AppendLine(ex.ToString());
                File.WriteAllText(path, sb.ToString());
                File.WriteAllText("/tmp/assetstudio-crash.log", sb.ToString());
            }
            catch
            {
                // 写日志失败时仍把异常抛给运行时
            }
        }
    }
}
