using System.Windows;

namespace MyNewsFeeder.Views
{
    public partial class DataMigrationNotice : Window
    {
        public DataMigrationNotice()
        {
            InitializeComponent();
        }

        private void OpenDataFolder_Click(object sender, RoutedEventArgs e) => App.OpenDataFolder(this);
    }
}