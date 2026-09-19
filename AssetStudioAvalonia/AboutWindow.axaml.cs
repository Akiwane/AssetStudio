using Avalonia.Controls;
using Avalonia.Interactivity;
using System;
using System.Diagnostics;
using System.IO;

namespace AssetStudioAvalonia
{
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();
            var arch = Environment.Is64BitProcess ? "x64" : "x32";
            var appAssembly = typeof(Program).Assembly.GetName();
            TitleText.Text = appAssembly.Name;
            VersionText.Text = $"v{appAssembly.Version} [{arch}]";
            var licensePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LICENSE");
            LicenseBox.Text = File.Exists(licensePath) ? File.ReadAllText(licensePath) : "MIT License";
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void Releases_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo("https://github.com/aelurum/AssetStudio/releases")
            {
                UseShellExecute = true
            });
        }
    }
}
