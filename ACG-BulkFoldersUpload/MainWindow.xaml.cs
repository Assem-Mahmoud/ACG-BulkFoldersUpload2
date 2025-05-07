using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using ACG_BulkFoldersUpload.Helpers;
using ACG_BulkFoldersUpload.Models;
using ACG_BulkFoldersUpload.Services;
using ACG_BulkFoldersUpload.ViewModels;
using MessageBox = System.Windows.MessageBox;

namespace ACG_BulkFoldersUpload
{

    public partial class MainWindow : Window
    {
        public ObservableCollection<FileSystemItemModel> RootItems { get; set; } = new();
        public ApsSessionManager SessionManager { get; private set; }
        public MainViewModel MainVM { get; } = new();
        public bool isSnackBarActive { get; set; } = false;




        public MainWindow()
        {
            InitializeComponent();
            DataContext = MainVM;
            RootBorder.SizeChanged += (s, e) =>
            {
                RootBorder.Clip = new RectangleGeometry()
                {
                    RadiusX = RootBorder.CornerRadius.TopLeft,
                    RadiusY = RootBorder.CornerRadius.TopLeft,
                    Rect = new Rect(0, 0, RootBorder.ActualWidth, RootBorder.ActualHeight)
                };
            };

            Loaded += async (_, _) => await MainVM.InitializeAsync();


            SessionManager = new ApsSessionManager(new ApsAuthService());

            SnackbarService.Initialize(MainVM.SnackbarMessageQueue, GlobalSnackbar);


        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
                this.DragMove();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        private void btn_logs_Click(object sender, RoutedEventArgs e)
        {
            string path = LogPaths.GetLogFolder();

            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);

            Process.Start("explorer.exe", path);

        }

     
    }
}
