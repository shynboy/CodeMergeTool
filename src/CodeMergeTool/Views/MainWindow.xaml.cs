using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using CodeMergeTool.ViewModels;

namespace CodeMergeTool.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = App.Services.GetRequiredService<MainViewModel>();
    }
}
