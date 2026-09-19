using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace AssetStudioAvalonia
{
    public partial class App : Application
    {
        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
            ApplySavedTheme();
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow = new MainWindow();
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>
        /// 按用户设置切换 Fluent 明/暗主题。
        /// </summary>
        public static void ApplySavedTheme()
        {
            if (Current == null)
                return;
            Current.RequestedThemeVariant = Settings.Default.guiColorTheme switch
            {
                GuiColorTheme.Light => ThemeVariant.Light,
                GuiColorTheme.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
        }
    }
}
