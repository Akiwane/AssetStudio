using Avalonia.Controls;
using Avalonia.Interactivity;
using System;

namespace AssetStudioAvalonia
{
    public partial class TimeRewindWindow : Window
    {
        public TimeRewindWindow()
        {
            InitializeComponent();
            DataContext = this;
        }

        public System.Collections.ObjectModel.ObservableCollection<SessionBackupEntry> Entries
            => SessionFileBackup.Entries;

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            if (BackupList.SelectedItem is not SessionBackupEntry entry)
                return;
            try
            {
                SessionFileBackup.Restore(entry);
                Close();
            }
            catch (Exception ex)
            {
                Title = "时间倒流 - " + ex.Message;
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
